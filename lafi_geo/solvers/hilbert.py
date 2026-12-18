"""Image-aligned solving inputs and generation for hilbert."""

from __future__ import annotations

import json
import re
import time
from pathlib import Path

from solvers.models import sanitize_gemma_text, sanitize_glm_text

def build_solver_input(question: dict, raw_cdls: dict[str, dict] | None) -> dict:
    row = {
        "id": question["id"],
        "question": question["question"],
        "image_paths": [im["image_path"] for im in question["images"]],
        "image_slots": [im["image_slot"] for im in question["images"]],
        "missing_image_slots": question["missing_image_slots"],
    }
    if raw_cdls is not None:
        row["predicted_cdls"] = [raw_cdls[im["id"]]["text"] for im in question["images"]]
    return row

def build_solver_messages(system_prompt: str, row: dict, images: list) -> list[dict]:
    content = []
    for slot, image in zip(row["image_slots"], images):
        content.extend([
            {"type": "text", "text": f"Original image {slot}:"},
            {"type": "image", "image": image},
        ])
    text = "Original question:\n" + row["question"]
    if row["missing_image_slots"]:
        text += "\nUnavailable original image slots: " + ", ".join(map(str, row["missing_image_slots"]))
    if row.get("predicted_cdls"):
        text += "\n\nUnverified predicted CDL:\n" + "\n".join(
            f"Original image {slot} predicted CDL:\n{cdl}"
            for slot, cdl in zip(row["image_slots"], row["predicted_cdls"])
        )
    content.append({"type": "text", "text": text})
    return [
        {"role": "system", "content": [{"type": "text", "text": system_prompt}]},
        {"role": "user", "content": content},
    ]

def generate_solver_batch(model, processor, generation, data_dir: Path, system_prompt: str, batch_rows: list[dict], max_new_tokens: int) -> list[dict]:
    import torch
    from PIL import Image

    opened, texts = [], []
    try:
        for row in batch_rows:
            group = []
            for rel_path in row["image_paths"]:
                img_path = (data_dir / rel_path).resolve()
                img_path.relative_to(data_dir.resolve())
                with Image.open(img_path) as src:
                    img = src.convert("RGB")
                opened.append(img)
                group.append(img)
            msg = build_solver_messages(system_prompt, row, group)
            texts.append(processor.apply_chat_template(msg, tokenize=False, add_generation_prompt=True, enable_thinking=False))
        kwargs = {"images": opened} if opened else {}
        encoded = processor(text=texts, padding=True, truncation=False, return_tensors="pt", **kwargs)
    finally:
        for img in opened:
            img.close()

    width = int(encoded["input_ids"].shape[1])
    prompt_lengths = encoded["attention_mask"].sum(-1).tolist()
    batch = {k: v.to("cuda:0", non_blocking=True) if hasattr(v, "to") else v for k, v in encoded.items()}
    torch.cuda.reset_peak_memory_stats(0)
    torch.cuda.synchronize()
    started = time.perf_counter()
    with torch.inference_mode(), torch.autocast("cuda", dtype=torch.bfloat16):
        generated = model.generate(**batch, generation_config=generation, synced_gpus=False)
    torch.cuda.synchronize()
    elapsed = time.perf_counter() - started
    tokens = generated[:, width:]
    decoded = processor.batch_decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
    eos = generation.eos_token_id
    stops = set(eos if isinstance(eos, (list, tuple)) else [eos])
    results = []
    for i, (row, text) in enumerate(zip(batch_rows, decoded)):
        seq = tokens[i].tolist()
        stop_idx = next((j + 1 for j, tok in enumerate(seq) if tok in stops), None)
        if stop_idx is not None:
            seq = seq[:stop_idx]
            text = processor.decode(seq, skip_special_tokens=True, clean_up_tokenization_spaces=False)
        out_len = len(seq)
        hit_limit = stop_idx is None and out_len >= max_new_tokens
        results.append({
            "id": row["id"],
            "text": text,
            "input_tokens": int(prompt_lengths[i]),
            "output_tokens": int(out_len),
            "hit_token_limit": bool(hit_limit),
            "batch_size": len(batch_rows),
            "latency_ms": (elapsed * 1000.0) / len(batch_rows),
            "batch_latency_ms": elapsed * 1000.0,
            "peak_vram_mb": int(torch.cuda.max_memory_allocated(0) / (1024**2)),
        })
    return results

def build_internvl_user_text(row: dict, num_image_token: int) -> str:
    text = "".join(
        f"Original image {slot}:\n<img>{'<IMG_CONTEXT>' * num_image_token}</img>\n"
        for slot in row["image_slots"]
    )
    text += "Original question:\n" + row["question"].replace("<IMG_CONTEXT>", "[IMG_CONTEXT]")
    if row["missing_image_slots"]:
        text += "\nUnavailable original image slots: " + ", ".join(map(str, row["missing_image_slots"]))
    if row.get("predicted_cdls"):
        text += "\n\nUnverified predicted CDL:\n" + "\n".join(
            f"Original image {slot} predicted CDL:\n{cdl.replace('<IMG_CONTEXT>', '[IMG_CONTEXT]')}"
            for slot, cdl in zip(row["image_slots"], row["predicted_cdls"])
        )
    if text.count("<IMG_CONTEXT>") != num_image_token * len(row["image_paths"]):
        raise ValueError("Visual token count mismatch in InternVL prompt: " + row["id"])
    return text

def generate_internvl_batch(model, tokenizer, gc_cfg, context_limit: int, data_dir: Path, system_prompt: str, batch_rows: list[dict]) -> list[dict]:
    import numpy as np
    import torch
    from PIL import Image

    mean = np.array([0.485, 0.456, 0.406], dtype=np.float32)
    std = np.array([0.229, 0.224, 0.225], dtype=np.float32)
    images, prompts = [], []
    for row in batch_rows:
        for rel_path in row["image_paths"]:
            img_path = (data_dir / rel_path).resolve()
            img_path.relative_to(data_dir.resolve())
            with Image.open(img_path) as src:
                resized = src.convert("RGB").resize((448, 448), Image.Resampling.BICUBIC)
                arr = np.asarray(resized, dtype=np.float32) / 255.0
            arr = (arr - mean) / std
            images.append(torch.from_numpy(arr.transpose(2, 0, 1).copy()))
        user_content = build_internvl_user_text(row, model.num_image_token)
        prompts.append(
            tokenizer.apply_chat_template(
                [{"role": "system", "content": system_prompt}, {"role": "user", "content": user_content}],
                tokenize=False,
                add_generation_prompt=True,
                enable_thinking=False,
            )
        )

    old_side = tokenizer.padding_side
    try:
        tokenizer.padding_side = "left"
        encoded = tokenizer(prompts, padding=True, return_tensors="pt", truncation=False)
    finally:
        tokenizer.padding_side = old_side

    width = int(encoded["input_ids"].shape[1])
    if width + gc_cfg.max_new_tokens > context_limit:
        raise RuntimeError(f"Context exceeded ({width} + {gc_cfg.max_new_tokens} > {context_limit})")
    lengths = encoded["attention_mask"].sum(dim=1).tolist()
    for i, row in enumerate(batch_rows):
        cnt = int((encoded["input_ids"][i] == model.img_context_token_id).sum())
        if cnt != len(row["image_paths"]) * model.num_image_token:
            raise ValueError("Per-question visual tokens misaligned: " + row["id"])

    pixels = torch.stack(images).to(device="cuda:0", dtype=torch.bfloat16) if images else None
    encoded = {k: v.to("cuda:0") for k, v in encoded.items()}
    torch.cuda.reset_peak_memory_stats(0)
    torch.cuda.synchronize()
    started = time.perf_counter()
    with torch.inference_mode():
        # Official InternVL generate(inputs_embeds=...) returns ONLY newly generated tokens.
        generated = model.generate(pixel_values=pixels, **encoded, generation_config=gc_cfg)
    torch.cuda.synchronize()
    elapsed = time.perf_counter() - started
    if len(generated) != len(batch_rows):
        raise RuntimeError("Wrong number of generated rows from InternVL")

    eos = gc_cfg.eos_token_id
    results = []
    for i, row in enumerate(batch_rows):
        tokens = generated[i].tolist()
        if eos in tokens:
            tokens = tokens[: tokens.index(eos) + 1]
        ended = bool(tokens and tokens[-1] == eos)
        text = tokenizer.decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
        results.append({
            "id": row["id"],
            "text": text,
            "input_tokens": int(lengths[i]),
            "padded_input_tokens": width,
            "output_tokens": len(tokens),
            "stopped_with_eos": ended,
            "hit_token_limit": len(tokens) >= gc_cfg.max_new_tokens and not ended,
            "batch_size": len(batch_rows),
            "latency_ms": (elapsed * 1000.0) / len(batch_rows),
            "batch_latency_ms": elapsed * 1000.0,
            "peak_vram_mb": int(torch.cuda.max_memory_allocated(0) / (1024**2)),
        })
    return results

def build_glm_messages(system_prompt: str, row: dict, images: list) -> list[dict]:
    if len(row["image_paths"]) != len(row["image_slots"]) or len(images) != len(row["image_slots"]):
        raise ValueError("Image slot/order mismatch: " + row["id"])
    content = []
    for slot, image in zip(row["image_slots"], images):
        content.extend([{"type": "text", "text": f"Original image {slot}:"}, {"type": "image", "image": image}])
    text = "Original question:\n" + sanitize_glm_text(row["question"])
    if row["missing_image_slots"]:
        text += "\nUnavailable original image slots: " + ", ".join(map(str, row["missing_image_slots"]))
    if row.get("predicted_cdls"):
        text += "\n\nUnverified predicted CDL:\n" + "\n".join(
            f"Original image {slot} predicted CDL:\n{sanitize_glm_text(cdl)}"
            for slot, cdl in zip(row["image_slots"], row["predicted_cdls"])
        )
    content.append({"type": "text", "text": text})
    return [
        {"role": "system", "content": [{"type": "text", "text": system_prompt}]},
        {"role": "user", "content": content},
    ]

def generate_glm_batch(model, processor, gc_cfg, eos_set: set[int], context_limit: int, data_dir: Path, system_prompt: str, batch_rows: list[dict]) -> list[dict]:
    import torch
    from PIL import Image

    opened, conversations = [], []
    try:
        for row in batch_rows:
            images = []
            for rel_path in row["image_paths"]:
                img_path = (data_dir / rel_path).resolve()
                img_path.relative_to(data_dir.resolve())
                with Image.open(img_path) as src:
                    im = src.convert("RGB")
                images.append(im)
                opened.append(im)
            conversations.append(build_glm_messages(system_prompt, row, images))
        encoded = processor.apply_chat_template(
            conversations,
            tokenize=True,
            add_generation_prompt=True,
            enable_thinking=False,
            return_dict=True,
            return_tensors="pt",
            padding=True,
            truncation=False,
        )
    finally:
        for im in opened:
            im.close()

    encoded.pop("token_type_ids", None)
    width = int(encoded["input_ids"].shape[1])
    if width + gc_cfg.max_new_tokens > context_limit:
        raise RuntimeError(f"Context exceeded ({width} + {gc_cfg.max_new_tokens} > {context_limit})")

    grid = encoded.get("image_grid_thw")
    expected_images = sum(len(row["image_paths"]) for row in batch_rows)
    if (0 if grid is None else len(grid)) != expected_images:
        raise ValueError("Native GLM processor dropped or added images")
    offset = 0
    for index, row in enumerate(batch_rows):
        count = len(row["image_paths"])
        expected_toks = sum(int(g.prod().item()) // 4 for g in grid[offset : offset + count]) if count else 0
        if int((encoded["input_ids"][index] == model.config.image_token_id).sum()) != expected_toks:
            raise ValueError("Per-question GLM image tokens misaligned: " + row["id"])
        offset += count

    lengths = encoded["attention_mask"].sum(dim=1).tolist()
    grids = grid.tolist() if grid is not None else []
    encoded = {
        k: v.to(device="cuda:0", dtype=torch.bfloat16) if v.is_floating_point() else v.to("cuda:0")
        for k, v in encoded.items()
    }
    torch.cuda.reset_peak_memory_stats(0)
    torch.cuda.synchronize()
    started = time.perf_counter()
    with torch.inference_mode():
        generated = model.generate(**encoded, generation_config=gc_cfg)
    torch.cuda.synchronize()
    elapsed = time.perf_counter() - started
    if generated.shape[0] != len(batch_rows) or not torch.equal(generated[:, :width], encoded["input_ids"]):
        raise RuntimeError("GLM generate must preserve the complete input prefix")

    results, offset = [], 0
    for i, row in enumerate(batch_rows):
        tokens = generated[i, width:].tolist()
        stop = next((j for j, tok in enumerate(tokens) if tok in eos_set), None)
        if stop is not None:
            tokens = tokens[: stop + 1]
        ended = bool(tokens and tokens[-1] in eos_set)
        count = len(row["image_paths"])
        image_grids = grids[offset : offset + count]
        offset += count
        text = processor.tokenizer.decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
        results.append({
            "id": row["id"],
            "text": text,
            "input_tokens": int(lengths[i]),
            "padded_input_tokens": width,
            "output_tokens": len(tokens),
            "num_images": count,
            "image_grid_thw": image_grids,
            "stopped_with_eos": ended,
            "hit_token_limit": len(tokens) >= gc_cfg.max_new_tokens and not ended,
            "batch_size": len(batch_rows),
            "latency_ms": (elapsed * 1000.0) / len(batch_rows),
            "batch_latency_ms": elapsed * 1000.0,
            "peak_vram_mb": int(torch.cuda.max_memory_allocated(0) / (1024**2)),
            "peak_reserved_mb": int(torch.cuda.max_memory_reserved(0) / (1024**2)),
        })
    return results

def build_gemma_messages(system_prompt: str, row: dict, images: list) -> list[dict]:
    if len(row["image_paths"]) != len(row["image_slots"]) or len(images) != len(row["image_slots"]):
        raise ValueError("Image slot/order mismatch: " + row["id"])
    content = []
    for slot, image in zip(row["image_slots"], images):
        content.extend([{"type": "text", "text": f"Original image {slot}:"}, {"type": "image", "image": image}])
    text = "Original question:\n" + sanitize_gemma_text(row["question"])
    if row["missing_image_slots"]:
        text += "\nUnavailable original image slots: " + ", ".join(map(str, row["missing_image_slots"]))
    if row.get("predicted_cdls"):
        text += "\n\nUnverified predicted CDL:\n" + "\n".join(
            f"Original image {slot} predicted CDL:\n{sanitize_gemma_text(cdl)}"
            for slot, cdl in zip(row["image_slots"], row["predicted_cdls"])
        )
    content.append({"type": "text", "text": text})
    return [
        {"role": "system", "content": [{"type": "text", "text": system_prompt}]},
        {"role": "user", "content": content},
    ]

def generate_gemma_batch(model, processor, gc_cfg, eos_set: set[int], context_limit: int, data_dir: Path, system_prompt: str, batch_rows: list[dict]) -> list[dict]:
    import torch
    from PIL import Image

    opened, conversations = [], []
    try:
        for row in batch_rows:
            images = []
            for rel_path in row["image_paths"]:
                img_path = (data_dir / rel_path).resolve()
                img_path.relative_to(data_dir.resolve())
                with Image.open(img_path) as src:
                    im = src.convert("RGB")
                images.append(im)
                opened.append(im)
            conversations.append(build_gemma_messages(system_prompt, row, images))
        encoded = processor.apply_chat_template(
            conversations,
            tokenize=True,
            add_generation_prompt=True,
            enable_thinking=False,
            return_dict=True,
            return_tensors="pt",
            processor_kwargs={"padding": True, "truncation": False},
        )
    finally:
        for im in opened:
            im.close()

    width = int(encoded["input_ids"].shape[1])
    if width + gc_cfg.max_new_tokens > context_limit:
        raise RuntimeError(f"Context exceeded ({width} + {gc_cfg.max_new_tokens} > {context_limit})")

    total_images = sum(len(row["image_paths"]) for row in batch_rows)
    pixels, positions = encoded.get("pixel_values"), encoded.get("image_position_ids")
    if (0 if pixels is None else len(pixels)) != total_images or (0 if positions is None else len(positions)) != total_images:
        raise ValueError("Native Gemma processor dropped or added images")
    soft_counts = ((positions[:, :, 0] >= 0).sum(dim=1) // 9).tolist() if total_images else []
    if any(not 0 < count <= 280 for count in soft_counts):
        raise ValueError("Invalid native Gemma visual token count")
    offset = 0
    for index, row in enumerate(batch_rows):
        count = len(row["image_paths"])
        expected_toks = sum(soft_counts[offset : offset + count])
        if int((encoded["input_ids"][index] == model.config.image_token_id).sum()) != expected_toks:
            raise ValueError("Per-question Gemma image tokens misaligned: " + row["id"])
        offset += count

    lengths = encoded["attention_mask"].sum(dim=1).tolist()
    grids = [[int(p[:, 1].max()) + 1, int(p[:, 0].max()) + 1] for p in positions] if positions is not None else []
    encoded = {
        k: v.to(device="cuda:0", dtype=torch.bfloat16) if v.is_floating_point() else v.to("cuda:0")
        for k, v in encoded.items()
    }
    torch.cuda.reset_peak_memory_stats(0)
    torch.cuda.synchronize()
    started = time.perf_counter()
    with torch.inference_mode():
        generated = model.generate(**encoded, generation_config=gc_cfg)
    torch.cuda.synchronize()
    elapsed = time.perf_counter() - started
    if generated.shape[0] != len(batch_rows) or not torch.equal(generated[:, :width], encoded["input_ids"]):
        raise RuntimeError("Gemma generate must preserve the complete input prefix")

    results, offset = [], 0
    for i, row in enumerate(batch_rows):
        tokens = generated[i, width:].tolist()
        stop = next((j for j, tok in enumerate(tokens) if tok in eos_set), None)
        if stop is not None:
            tokens = tokens[: stop + 1]
        ended = bool(tokens and tokens[-1] in eos_set)
        count = len(row["image_paths"])
        image_grids = grids[offset : offset + count]
        offset += count
        text = processor.tokenizer.decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
        results.append({
            "id": row["id"],
            "text": text,
            "input_tokens": int(lengths[i]),
            "padded_input_tokens": width,
            "output_tokens": len(tokens),
            "num_images": count,
            "image_patch_grid": image_grids,
            "stopped_with_eos": ended,
            "hit_token_limit": len(tokens) >= gc_cfg.max_new_tokens and not ended,
            "batch_size": len(batch_rows),
            "latency_ms": (elapsed * 1000.0) / len(batch_rows),
            "batch_latency_ms": elapsed * 1000.0,
            "peak_vram_mb": int(torch.cuda.max_memory_allocated(0) / (1024**2)),
            "peak_reserved_mb": int(torch.cuda.max_memory_reserved(0) / (1024**2)),
        })
    return results

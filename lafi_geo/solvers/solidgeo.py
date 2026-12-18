"""Image-aligned solving inputs and generation for solidgeo."""

from __future__ import annotations

import json
import re
import time
from pathlib import Path

from solvers.models import sanitize_gemma_text, sanitize_glm_text

def build_solver_input(question: dict, arm: str, cdls_by_question: dict[str, list[dict]] | None) -> dict:
    return {
        "question": question["question"],
        "choices": question["choices"],
        "image_paths": question["image_paths"],
        "predicted_cdl": cdls_by_question[question["id"]] if arm == "B" and cdls_by_question is not None else [],
    }

def build_solver_messages(config: dict, row: dict, images: list) -> list[dict]:
    content = []
    for slot, image in enumerate(images, 1):
        content += [{"type": "text", "text": f"Original image {slot}:"}, {"type": "image", "image": image}]
    options = "\n".join(f"Original text option entry {i + 1}: {x}" for i, x in enumerate(row["choices"]))
    content.append({
        "type": "text",
        "text": "Question:\n" + row["question"] + "\n\nOptions:\n" + (options or "(No textual options; read the original images.)"),
    })
    if row["predicted_cdl"]:
        raw = "\n".join(im["raw_cdl"] for im in row["predicted_cdl"])
        schema_defs = config["schema_definitions"]
        definitions = {
            name: text
            for name, text in schema_defs.items()
            if re.search(r"\b" + re.escape(name) + r"\s*\(", raw)
        }
        payload = {
            "schema": config["schema_version"],
            "notation_definitions": definitions,
            "images": [
                {"original_image_number": im["image_slot"] + 1, "raw_predicted_cdl": im["raw_cdl"]}
                for im in row["predicted_cdl"]
            ],
        }
        content.append({
            "type": "text",
            "text": (
                "Unverified auxiliary CDL. The ORIGINAL PROBLEM takes priority in every conflict.\n"
                "<untrusted_predicted_cdl>\n"
                + json.dumps(payload, ensure_ascii=False)
                + "\n</untrusted_predicted_cdl>"
            ),
        })
    return [
        {"role": "system", "content": [{"type": "text", "text": config["solver_system_prompt"]}]},
        {"role": "user", "content": content},
    ]

def generate_solver_batch(model, processor, generation, data_dir: Path, config: dict, batch_pairs: list[tuple[dict, dict]]) -> list[dict]:
    import torch
    from PIL import Image

    opened, texts = [], []
    try:
        for q, inp in batch_pairs:
            group = []
            for rel_path in inp["image_paths"]:
                img_path = (data_dir / rel_path).resolve()
                img_path.relative_to(data_dir.resolve())
                with Image.open(img_path) as src:
                    img = src.convert("RGB")
                opened.append(img)
                group.append(img)
            msg = build_solver_messages(config, inp, group)
            texts.append(processor.apply_chat_template(msg, tokenize=False, add_generation_prompt=True, enable_thinking=False))
        encoded = processor(text=texts, images=opened, padding=True, truncation=False, return_tensors="pt")
    finally:
        for img in opened:
            img.close()

    width = int(encoded["input_ids"].shape[1])
    if width > config["solver_max_input_tokens"]:
        raise ValueError(f"Input token length {width} exceeds solver_max_input_tokens {config['solver_max_input_tokens']}")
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
    eos = generation.eos_token_id
    stops = set(eos if isinstance(eos, (list, tuple)) else [eos])
    results = []
    for i, (q, inp) in enumerate(batch_pairs):
        seq = tokens[i].tolist()
        stop_idx = next((j + 1 for j, tok in enumerate(seq) if tok in stops), None)
        if stop_idx is not None:
            seq = seq[:stop_idx]
        response = processor.decode(seq, skip_special_tokens=True, clean_up_tokenization_spaces=False)
        out_len = len(seq)
        truncated = stop_idx is None and out_len >= config["solver_max_new_tokens"]
        results.append({
            "id": q["id"],
            "response": response,
            "input_tokens": int(prompt_lengths[i]),
            "padded_input_tokens": width,
            "output_tokens": int(out_len),
            "stopped_with_eos": stop_idx is not None,
            "truncated": bool(truncated),
            "seconds": elapsed / len(batch_pairs),
            "batch_seconds": elapsed,
            "actual_batch_size": len(batch_pairs),
            "peak_allocated_gib": torch.cuda.max_memory_allocated(0) / (1024**3),
            "peak_reserved_gib": torch.cuda.max_memory_reserved(0) / (1024**3),
        })
    return results

def build_internvl_user_text(config: dict, row: dict, num_image_token: int) -> str:
    parts = []
    for slot in range(1, len(row["image_paths"]) + 1):
        parts.append(f"Original image {slot}:\n<img>{'<IMG_CONTEXT>' * num_image_token}</img>\n")
    options = "\n".join(
        f"Original text option entry {i + 1}: {x.replace('<IMG_CONTEXT>', '[IMG_CONTEXT]')}"
        for i, x in enumerate(row["choices"])
    )
    q_text = row["question"].replace("<IMG_CONTEXT>", "[IMG_CONTEXT]")
    parts.append("Question:\n" + q_text + "\n\nOptions:\n" + (options or "(No textual options; read the original images.)"))
    if row["predicted_cdl"]:
        raw = "\n".join(im["raw_cdl"] for im in row["predicted_cdl"])
        schema_defs = config["schema_definitions"]
        definitions = {
            name: text
            for name, text in schema_defs.items()
            if re.search(r"\b" + re.escape(name) + r"\s*\(", raw)
        }
        payload = {
            "schema": config["schema_version"],
            "notation_definitions": definitions,
            "images": [
                {"original_image_number": im["image_slot"] + 1, "raw_predicted_cdl": im["raw_cdl"].replace("<IMG_CONTEXT>", "[IMG_CONTEXT]")}
                for im in row["predicted_cdl"]
            ],
        }
        parts.append(
            "\n\nUnverified auxiliary CDL. The ORIGINAL PROBLEM takes priority in every conflict.\n"
            "<untrusted_predicted_cdl>\n"
            + json.dumps(payload, ensure_ascii=False)
            + "\n</untrusted_predicted_cdl>"
        )
    text = "".join(parts)
    if text.count("<IMG_CONTEXT>") != num_image_token * len(row["image_paths"]):
        raise ValueError("Visual token count mismatch in SolidGeo InternVL prompt")
    return text

def generate_internvl_batch(model, tokenizer, gc_cfg, context_limit: int, data_dir: Path, config: dict, batch_pairs: list[tuple[dict, dict]]) -> list[dict]:
    import numpy as np
    import torch
    from PIL import Image

    mean = np.array([0.485, 0.456, 0.406], dtype=np.float32)
    std = np.array([0.229, 0.224, 0.225], dtype=np.float32)
    images, prompts = [], []
    for q, inp in batch_pairs:
        for rel_path in inp["image_paths"]:
            img_path = (data_dir / rel_path).resolve()
            img_path.relative_to(data_dir.resolve())
            with Image.open(img_path) as src:
                resized = src.convert("RGB").resize((448, 448), Image.Resampling.BICUBIC)
                arr = np.asarray(resized, dtype=np.float32) / 255.0
            arr = (arr - mean) / std
            images.append(torch.from_numpy(arr.transpose(2, 0, 1).copy()))
        user_content = build_internvl_user_text(config, inp, model.num_image_token)
        prompts.append(
            tokenizer.apply_chat_template(
                [{"role": "system", "content": config["solver_system_prompt"]}, {"role": "user", "content": user_content}],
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
    if width > config["solver_max_input_tokens"] or width + gc_cfg.max_new_tokens > context_limit:
        raise RuntimeError(f"Context exceeded: width={width}, max_input={config['solver_max_input_tokens']}, limit={context_limit}")
    lengths = encoded["attention_mask"].sum(dim=1).tolist()
    for i, (q, inp) in enumerate(batch_pairs):
        cnt = int((encoded["input_ids"][i] == model.img_context_token_id).sum())
        if cnt != len(inp["image_paths"]) * model.num_image_token:
            raise ValueError("Per-question visual tokens misaligned: " + q["id"])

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
    if len(generated) != len(batch_pairs):
        raise RuntimeError("Wrong number of generated rows from InternVL")

    eos = gc_cfg.eos_token_id
    results = []
    for i, (q, inp) in enumerate(batch_pairs):
        tokens = generated[i].tolist()
        if eos in tokens:
            tokens = tokens[: tokens.index(eos) + 1]
        ended = bool(tokens and tokens[-1] == eos)
        response = tokenizer.decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
        results.append({
            "id": q["id"],
            "response": response,
            "input_tokens": int(lengths[i]),
            "padded_input_tokens": width,
            "output_tokens": len(tokens),
            "stopped_with_eos": ended,
            "truncated": len(tokens) >= gc_cfg.max_new_tokens and not ended,
            "seconds": elapsed / len(batch_pairs),
            "batch_seconds": elapsed,
            "actual_batch_size": len(batch_pairs),
            "peak_allocated_gib": torch.cuda.max_memory_allocated(0) / (1024**3),
            "peak_reserved_gib": torch.cuda.max_memory_reserved(0) / (1024**3),
        })
    return results

def build_glm_messages(config: dict, row: dict, images: list) -> list[dict]:
    if len(row["image_paths"]) != len(images):
        raise ValueError("Image count mismatch in SolidGeo GLM prompt")
    content = []
    for slot, image in enumerate(images, 1):
        content.extend([{"type": "text", "text": f"Original image {slot}:"}, {"type": "image", "image": image}])
    options = "\n".join(
        f"Original text option entry {i + 1}: {sanitize_glm_text(x)}"
        for i, x in enumerate(row["choices"])
    )
    q_text = sanitize_glm_text(row["question"])
    user_text = "Question:\n" + q_text + "\n\nOptions:\n" + (options or "(No textual options; read the original images.)")
    if row["predicted_cdl"]:
        raw = "\n".join(im["raw_cdl"] for im in row["predicted_cdl"])
        schema_defs = config["schema_definitions"]
        definitions = {
            name: text
            for name, text in schema_defs.items()
            if re.search(r"\b" + re.escape(name) + r"\s*\(", raw)
        }
        payload = {
            "schema": config["schema_version"],
            "notation_definitions": definitions,
            "images": [
                {"original_image_number": im["image_slot"] + 1, "raw_predicted_cdl": sanitize_glm_text(im["raw_cdl"])}
                for im in row["predicted_cdl"]
            ],
        }
        user_text += (
            "\n\nUnverified auxiliary CDL. The ORIGINAL PROBLEM takes priority in every conflict.\n"
            "<untrusted_predicted_cdl>\n"
            + json.dumps(payload, ensure_ascii=False)
            + "\n</untrusted_predicted_cdl>"
        )
    content.append({"type": "text", "text": user_text})
    return [
        {"role": "system", "content": [{"type": "text", "text": config["solver_system_prompt"]}]},
        {"role": "user", "content": content},
    ]

def generate_glm_batch(model, processor, gc_cfg, eos_set: set[int], context_limit: int, data_dir: Path, config: dict, batch_pairs: list[tuple[dict, dict]]) -> list[dict]:
    import torch
    from PIL import Image

    opened, conversations = [], []
    try:
        for q, inp in batch_pairs:
            images = []
            for rel_path in inp["image_paths"]:
                img_path = (data_dir / rel_path).resolve()
                img_path.relative_to(data_dir.resolve())
                with Image.open(img_path) as src:
                    im = src.convert("RGB")
                images.append(im)
                opened.append(im)
            conversations.append(build_glm_messages(config, inp, images))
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
    if width > config["solver_max_input_tokens"] or width + gc_cfg.max_new_tokens > context_limit:
        raise RuntimeError(f"Context exceeded: width={width}, max_input={config['solver_max_input_tokens']}, limit={context_limit}")

    grid = encoded.get("image_grid_thw")
    expected_images = sum(len(inp["image_paths"]) for _, inp in batch_pairs)
    if (0 if grid is None else len(grid)) != expected_images:
        raise ValueError("Native GLM processor dropped or added images")
    offset = 0
    for index, (q, inp) in enumerate(batch_pairs):
        count = len(inp["image_paths"])
        expected_toks = sum(int(g.prod().item()) // 4 for g in grid[offset : offset + count]) if count else 0
        if int((encoded["input_ids"][index] == model.config.image_token_id).sum()) != expected_toks:
            raise ValueError("Per-question GLM image tokens misaligned: " + q["id"])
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
    if generated.shape[0] != len(batch_pairs) or not torch.equal(generated[:, :width], encoded["input_ids"]):
        raise RuntimeError("GLM generate must preserve the complete input prefix")

    results, offset = [], 0
    for i, (q, inp) in enumerate(batch_pairs):
        tokens = generated[i, width:].tolist()
        stop = next((j for j, tok in enumerate(tokens) if tok in eos_set), None)
        if stop is not None:
            tokens = tokens[: stop + 1]
        ended = bool(tokens and tokens[-1] in eos_set)
        count = len(inp["image_paths"])
        image_grids = grids[offset : offset + count]
        offset += count
        response = processor.tokenizer.decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
        results.append({
            "id": q["id"],
            "response": response,
            "input_tokens": int(lengths[i]),
            "padded_input_tokens": width,
            "output_tokens": len(tokens),
            "num_images": count,
            "image_grid_thw": image_grids,
            "stopped_with_eos": ended,
            "truncated": len(tokens) >= gc_cfg.max_new_tokens and not ended,
            "seconds": elapsed / len(batch_pairs),
            "batch_seconds": elapsed,
            "actual_batch_size": len(batch_pairs),
            "peak_allocated_gib": torch.cuda.max_memory_allocated(0) / (1024**3),
            "peak_reserved_gib": torch.cuda.max_memory_reserved(0) / (1024**3),
        })
    return results

def build_gemma_messages(config: dict, row: dict, images: list) -> list[dict]:
    if len(row["image_paths"]) != len(images):
        raise ValueError("Image count mismatch in SolidGeo Gemma prompt")
    content = []
    for slot, image in enumerate(images, 1):
        content.extend([{"type": "text", "text": f"Original image {slot}:"}, {"type": "image", "image": image}])
    options = "\n".join(
        f"Original text option entry {i + 1}: {sanitize_gemma_text(x)}"
        for i, x in enumerate(row["choices"])
    )
    q_text = sanitize_gemma_text(row["question"])
    user_text = "Question:\n" + q_text + "\n\nOptions:\n" + (options or "(No textual options; read the original images.)")
    if row["predicted_cdl"]:
        raw = "\n".join(im["raw_cdl"] for im in row["predicted_cdl"])
        schema_defs = config["schema_definitions"]
        definitions = {
            name: text
            for name, text in schema_defs.items()
            if re.search(r"\b" + re.escape(name) + r"\s*\(", raw)
        }
        payload = {
            "schema": config["schema_version"],
            "notation_definitions": definitions,
            "images": [
                {"original_image_number": im["image_slot"] + 1, "raw_predicted_cdl": sanitize_gemma_text(im["raw_cdl"])}
                for im in row["predicted_cdl"]
            ],
        }
        user_text += (
            "\n\nUnverified auxiliary CDL. The ORIGINAL PROBLEM takes priority in every conflict.\n"
            "<untrusted_predicted_cdl>\n"
            + json.dumps(payload, ensure_ascii=False)
            + "\n</untrusted_predicted_cdl>"
        )
    content.append({"type": "text", "text": user_text})
    return [
        {"role": "system", "content": [{"type": "text", "text": config["solver_system_prompt"]}]},
        {"role": "user", "content": content},
    ]

def generate_gemma_batch(model, processor, gc_cfg, eos_set: set[int], context_limit: int, data_dir: Path, config: dict, batch_pairs: list[tuple[dict, dict]]) -> list[dict]:
    import torch
    from PIL import Image

    opened, conversations = [], []
    try:
        for q, inp in batch_pairs:
            images = []
            for rel_path in inp["image_paths"]:
                img_path = (data_dir / rel_path).resolve()
                img_path.relative_to(data_dir.resolve())
                with Image.open(img_path) as src:
                    im = src.convert("RGB")
                images.append(im)
                opened.append(im)
            conversations.append(build_gemma_messages(config, inp, images))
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
    if width > config["solver_max_input_tokens"] or width + gc_cfg.max_new_tokens > context_limit:
        raise RuntimeError(f"Context exceeded: width={width}, max_input={config['solver_max_input_tokens']}, limit={context_limit}")

    total_images = sum(len(inp["image_paths"]) for _, inp in batch_pairs)
    pixels, positions = encoded.get("pixel_values"), encoded.get("image_position_ids")
    if (0 if pixels is None else len(pixels)) != total_images or (0 if positions is None else len(positions)) != total_images:
        raise ValueError("Native Gemma processor dropped or added images")
    soft_counts = ((positions[:, :, 0] >= 0).sum(dim=1) // 9).tolist() if total_images else []
    if any(not 0 < count <= 280 for count in soft_counts):
        raise ValueError("Invalid native Gemma visual token count")
    offset = 0
    for index, (q, inp) in enumerate(batch_pairs):
        count = len(inp["image_paths"])
        expected_toks = sum(soft_counts[offset : offset + count])
        if int((encoded["input_ids"][index] == model.config.image_token_id).sum()) != expected_toks:
            raise ValueError("Per-question Gemma image tokens misaligned: " + q["id"])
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
    if generated.shape[0] != len(batch_pairs) or not torch.equal(generated[:, :width], encoded["input_ids"]):
        raise RuntimeError("Gemma generate must preserve the complete input prefix")

    results, offset = [], 0
    for i, (q, inp) in enumerate(batch_pairs):
        tokens = generated[i, width:].tolist()
        stop = next((j for j, tok in enumerate(tokens) if tok in eos_set), None)
        if stop is not None:
            tokens = tokens[: stop + 1]
        ended = bool(tokens and tokens[-1] in eos_set)
        count = len(inp["image_paths"])
        image_grids = grids[offset : offset + count]
        offset += count
        response = processor.tokenizer.decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
        results.append({
            "id": q["id"],
            "response": response,
            "input_tokens": int(lengths[i]),
            "padded_input_tokens": width,
            "output_tokens": len(tokens),
            "num_images": count,
            "image_patch_grid": image_grids,
            "stopped_with_eos": ended,
            "truncated": len(tokens) >= gc_cfg.max_new_tokens and not ended,
            "seconds": elapsed / len(batch_pairs),
            "batch_seconds": elapsed,
            "actual_batch_size": len(batch_pairs),
            "peak_allocated_gib": torch.cuda.max_memory_allocated(0) / (1024**3),
            "peak_reserved_gib": torch.cuda.max_memory_reserved(0) / (1024**3),
        })
    return results

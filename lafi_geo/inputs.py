from __future__ import annotations

import hashlib
import re
from common import ROOT, digest, event, read, rows, safe_image, sha
from progress import progress


def select_inputs(config, dataset, splits=("train", "validation"), show_progress=False, test_authorized=False):
    from evaluation.cdl import schema
    if not splits or any(split not in ("train", "validation", "test") for split in splits):
        raise ValueError("Unknown data split")
    if "test" in splits and not test_authorized:
        raise ValueError("Test requires durable Validation checkpoint selection")
    if config["dataset_name"] == "SGDP":
        return select_sgdp_inputs(config, dataset, splits, show_progress)
    instruction = (ROOT / "prompts/parse.txt").read_text(encoding="utf-8").rstrip("\n")
    for name in ("manifest.jsonl", "protocol.json", *(f"exports/{s}.parser.jsonl" for s in splits)):
        expected = config["dataset_hashes"][name]
        if sha(dataset / name) != expected:
            raise ValueError("Dataset release changed: " + name)
    manifest = rows(dataset / "manifest.jsonl")
    index = {r["id"]: r for r in manifest}
    if len(index) != 6000 or len(manifest) != 6000:
        raise ValueError("Expected the 6000-image manifest")
    selected = {}
    for split in splits:
        full_count = 5000 if split == "train" else 500
        values = rows(dataset / "exports" / f"{split}.parser.jsonl")
        count = config[split + "_count"]
        if len(values) != full_count or len({r['id'] for r in values}) != full_count or count != full_count:
            raise ValueError("Unexpected split count: " + split)
        values.sort(key=lambda r: hashlib.sha256(f"{config['sample_seed']}:{split}:{r['id']}".encode()).hexdigest())
        selected[split] = values[:count]
        bar = progress(total=count, desc=f"Check images/labels {split}", enabled=show_progress)
        for row in selected[split]:
            if row["instruction"] != instruction:
                raise ValueError("Unexpected parsing instruction")
            meta = index[row["id"]]
            if not re.fullmatch(r"[A-Za-z0-9_-]+", row["id"]):
                raise ValueError("Unsafe sample ID")
            if meta["split"] != split or meta["image_path"] != row["image_path"]:
                raise ValueError("Split/image mismatch: " + row["id"])
            if sha(safe_image(dataset, row["image_path"])) != meta["image_sha256"]:
                raise ValueError("Image changed: " + row["id"])
            check = schema.validate(row["target_text"])
            if not check["valid"] or check["cdl"] != row["target_cdl"]:
                raise ValueError("Invalid reference: " + row["id"])
            bar.update(1)
        bar.close()
        if show_progress:
            event("input_check", split=split, count=count)
    all_ids = [r["id"] for values in selected.values() for r in values]
    if len(set(all_ids)) != len(all_ids):
        raise ValueError("Split ID overlap")
    identity = {s: [{"id": r["id"], "row_sha256": digest(r), "image_sha256": index[r["id"]]["image_sha256"]}
                    for r in values] for s, values in selected.items()}
    return selected, identity


def select_sgdp_inputs(config, dataset, splits, show_progress):
    from evaluation.sgdp_metrics import validate
    from json import loads

    pinned = read(dataset / "prepared/identity.json")
    if digest(pinned) != config["identity_sha256"]:
        raise ValueError("SGDP split identity differs from the fixed split")
    instruction = (ROOT / "prompts/sgdp_parse.txt").read_text(encoding="utf-8").rstrip("\n")
    selected, identities = {}, {}
    for split in splits:
        name = "prepared/test_inputs.jsonl" if split == "test" else f"prepared/{split}.jsonl"
        if sha(dataset / name) != config["dataset_hashes"][name]:
            raise ValueError("SGDP export changed: " + name)
        values = rows(dataset / name)
        if len(values) != config[split + "_count"] or len(values) != len(pinned[split]):
            raise ValueError("Unexpected SGDP split size")
        with progress(total=len(values), desc=f"Check SGDP {split}", enabled=show_progress) as bar:
            for row, expected in zip(values, pinned[split]):
                if row["instruction"] != instruction or row["id"] != expected["id"] or digest(row) != expected["row_sha256"]:
                    raise ValueError("SGDP export row changed: " + row["id"])
                if sha(safe_image(dataset, row["image_path"])) != expected["image_sha256"]:
                    raise ValueError("SGDP image changed: " + row["id"])
                if split == "test":
                    if set(row) != {"id", "image_path", "instruction"}:
                        raise ValueError("Test input must contain no labels")
                elif validate(row["target_cdl"]) != loads(row["target_text"]):
                    raise ValueError("SGDP target serialization differs")
                bar.update(1)
        selected[split], identities[split] = values, pinned[split]
    ids = [row["id"] for values in selected.values() for row in values]
    if len(ids) != len(set(ids)):
        raise ValueError("SGDP split ID overlap")
    return selected, identities


def sgdp_test_references(config, dataset):
    path = dataset / "prepared/test_references.jsonl"
    if sha(path) != config["test_references_sha256"]:
        raise ValueError("SGDP test references changed")
    return rows(path)


def processor_for(config, model_path, targets=True):
    from transformers import AutoProcessor
    processor = AutoProcessor.from_pretrained(str(model_path), local_files_only=True, trust_remote_code=False,
        min_pixels=config["min_pixels"], max_pixels=config["max_pixels"])
    if processor.tokenizer.pad_token_id is None:
        processor.tokenizer.pad_token = processor.tokenizer.eos_token
    processor.tokenizer.padding_side = "right" if targets else "left"
    return processor


def messages(row, target=False):
    result = [{"role": "system", "content": [{"type": "text", "text": row["instruction"]}]},
              {"role": "user", "content": [{"type": "image"}, {"type": "text", "text": "Parse the supplied image."}]}]
    if target:
        result.append({"role": "assistant", "content": [{"type": "text", "text": row["target_text"]}]})
    return result


def generation_row(row):
    return {key: row[key] for key in ("id", "image_path", "instruction")}


def encode(config, processor, dataset, values, targets=True):
    import torch
    from PIL import Image
    expected_side = "right" if targets else "left"
    if processor.tokenizer.padding_side != expected_side:
        raise ValueError("Training requires right padding; generation requires left padding")
    images = []
    try:
        for row in values:
            with Image.open(safe_image(dataset, row["image_path"])) as source:
                images.append(source.convert("RGB"))
        def render(target):
            return [processor.apply_chat_template(messages(row, target), tokenize=False,
                add_generation_prompt=not target, enable_thinking=False) for row in values]
        kwargs = dict(images=images, padding=True, truncation=False, return_tensors="pt")
        prompt = processor(text=render(False), **kwargs)
        full = processor(text=render(True), **kwargs) if targets else prompt
        lengths = full["attention_mask"].sum(-1).tolist()
        budget = config["model_max_length"] - (0 if targets else config["max_new_tokens"])
        if max(lengths) > budget:
            raise ValueError(f"Context exceeded; targets are never truncated: {list(zip([r['id'] for r in values], lengths))}")
        if targets:
            labels = full["input_ids"].clone()
            for i in range(len(values)):
                prompt_ids = prompt["input_ids"][i][prompt["attention_mask"][i].bool()]
                full_ids = full["input_ids"][i][full["attention_mask"][i].bool()]
                if not torch.equal(full_ids[:len(prompt_ids)], prompt_ids):
                    raise ValueError("Prompt template is not an exact token prefix")
                labels[i, :len(prompt_ids)] = -100
            labels.masked_fill_(full["attention_mask"] == 0, -100)
            if not (labels[:, 1:] != -100).any(-1).all():
                raise ValueError("An example has no supervised next-token targets")
            full["labels"] = labels
        return full
    finally:
        for image in images:
            image.close()


class EncodeCollator:
    """Spawn-safe: construct a CPU processor once in each loader worker."""

    def __init__(self, config, model_path, dataset, targets=True):
        self.config, self.model_path, self.dataset = config, str(model_path), dataset
        self.targets, self.processor = targets, None

    def __call__(self, values):
        if self.processor is None:
            self.processor = processor_for(self.config, self.model_path, self.targets)
        return encode(self.config, self.processor, self.dataset, values, self.targets)

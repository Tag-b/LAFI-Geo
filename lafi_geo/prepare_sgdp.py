"""Prepare the fixed SGDP split from the official GDP29K archive."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import shutil

from common import ROOT, digest, freeze, freeze_text, read, safe_image, sha
from evaluation.sgdp_metrics import target
from progress import progress
from sgdp_grouping import grouping


ANNOTATIONS = {
    "train": "090e5fd79fb152718e815fc13f50fd84c59a01a3e9c1f928b81aec37a94563f1",
    "test": "1947103c9439acb34bca7df132f1dd35eb2162eb0ddffee64d4aebc07760d188",
}


def prepare(source, dataset):
    config = read(ROOT / "configs/sgdp.json")
    original = {}
    for split, expected in ANNOTATIONS.items():
        path = source / "SGDP" / f"SGDP_{split}.json"
        if not path.exists():
            path = source / f"SGDP_{split}.json"
        if sha(path) != expected:
            raise ValueError(f"Unexpected official SGDP {split} annotation file")
        original[split] = read(path)
    train, test = original["train"], original["test"]
    if (len(train), len(test)) != (8021, 896):
        raise ValueError("Unexpected official SGDP source sizes")
    images = {}
    with progress(total=len(train) + len(test), desc="Hash SGDP images") as bar:
        for row in train + test:
            name = row["diagram"]
            images[name] = {"sha256": sha(safe_image(source, name))}
            bar.update(1)
    groups = grouping(train + test, images)
    candidates = {key: values for key, values in groups.items() if all(row["split"] == "train" for row in values)}
    count = sum(map(len, candidates.values()))
    remaining = 500 + (count - 500) % 4
    validation_groups = set()
    for key in sorted(candidates, key=lambda key: digest({"seed": 42, "group": key})):
        if len(candidates[key]) <= remaining:
            validation_groups.add(key)
            remaining -= len(candidates[key])
        if remaining == 0:
            break
    if remaining:
        raise ValueError("Unable to reconstruct the fixed validation split")
    selected = {"train": [], "validation": [], "test": test}
    for key, values in candidates.items():
        selected["validation" if key in validation_groups else "train"].extend(values)
    instruction = (ROOT / "prompts/sgdp_parse.txt").read_text(encoding="utf-8").rstrip("\n")
    exports, identity = {}, {}
    for split, values in selected.items():
        exports[split], identity[split] = [], []
        if len(values) != config[split + "_count"]:
            raise ValueError("Fixed split size differs: " + split)
        for row in sorted(values, key=lambda row: row["diagram"]):
            name = row["diagram"]
            item = {"id": "gdp_" + hashlib.sha256(name.encode()).hexdigest()[:20], "image_path": name, "instruction": instruction}
            label = target(row)
            full = {**item, "target_cdl": label, "target_text": json.dumps(label, ensure_ascii=False, separators=(",", ":"))}
            exports[split].append(full)
            identity[split].append({"id": item["id"], "row_sha256": digest(item if split == "test" else full), "image_sha256": images[name]["sha256"]})
    if digest(identity) != config["identity_sha256"]:
        raise ValueError("Reconstructed split or image hashes differ from the original experiment")
    payload = {f"prepared/{s}.jsonl": exports[s] for s in ("train", "validation")}
    payload["prepared/test_inputs.jsonl"] = [{k: row[k] for k in ("id", "image_path", "instruction")} for row in exports["test"]]
    payload["prepared/test_references.jsonl"] = exports["test"]
    for name, values in payload.items():
        content = "".join(json.dumps(row, ensure_ascii=False, separators=(",", ":")) + "\n" for row in values)
        expected = config["test_references_sha256"] if name.endswith("test_references.jsonl") else config["dataset_hashes"][name]
        if hashlib.sha256(content.encode()).hexdigest() != expected:
            raise ValueError("Prepared export differs: " + name)
        freeze_text(dataset / name, content)
    freeze(dataset / "prepared/identity.json", identity)
    selected_images = {row["image_path"] for values in exports.values() for row in values}
    with progress(total=len(selected_images), desc="Prepare SGDP images") as bar:
        for name in sorted(selected_images):
            src, dst = safe_image(source, name), safe_image(dataset, name)
            if src != dst:
                dst.parent.mkdir(parents=True, exist_ok=True)
                if not dst.exists():
                    shutil.copyfile(src, dst)
            if sha(dst) != images[name]["sha256"]:
                raise ValueError("Prepared image hash differs: " + name)
            bar.update(1)
    print(json.dumps({"counts": {split: len(values) for split, values in exports.items()}, "dataset": str(dataset)}, indent=2))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", required=True, type=Path, help="Directory containing the extracted official SGDP folder")
    parser.add_argument("--data-dir", type=Path, default=ROOT / "data/SGDP")
    args = parser.parse_args()
    prepare(args.source.resolve(), args.data_dir.resolve())


if __name__ == "__main__":
    main()

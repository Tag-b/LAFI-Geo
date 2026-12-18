"""Render SolidGeoCDL geometry images and CDL annotations with the C# generator."""
from __future__ import annotations

import argparse
from collections import Counter
import json
import os
from pathlib import Path
import re
import shutil
import subprocess

from common import ROOT, freeze, read, rows, safe_image, sha
from evaluation.cdl import schema
from progress import progress


PROJECT = ROOT / "dataset_synthesis" / "SolidGeoCDL.csproj"
TEMPLATES = 133
RELEASE_COUNTS = {"train": 5000, "validation": 500, "test": 500}


def validate_dataset(dataset, replay_from=None):
    from PIL import Image, ImageChops

    protocol = read(dataset / "protocol.json")
    instruction = (ROOT / "prompts/parse.txt").read_text(encoding="utf-8").rstrip("\n")
    if protocol["instruction"] != instruction:
        raise ValueError("Generated parsing instruction differs from the shared prompt")
    catalog = {row["id"] for row in protocol["catalog"]}
    if len(catalog) != TEMPLATES:
        raise ValueError("Generator template catalog is incomplete")
    manifest = rows(dataset / "manifest.jsonl")
    indexed = {row["id"]: row for row in manifest}
    expected_counts = protocol["expected_counts"]
    if len(indexed) != len(manifest) or Counter(row["split"] for row in manifest) != expected_counts:
        raise ValueError("Generated sample IDs or counts differ")
    for key in ("geometry_key", "parameter_group_key", "image_sha256"):
        if len({row[key] for row in manifest}) != len(manifest):
            raise ValueError("Duplicate generated " + key)
    released = {}
    if replay_from:
        released = {row["id"]: row for row in rows(replay_from / "manifest.jsonl")}
        if set(released) != set(indexed):
            raise ValueError("Replayed sample IDs differ from the published split")
    encoded_differences = pixel_differences = 0
    with progress(total=len(manifest), desc="Validate synthesized images and CDL") as bar:
        for split, count in expected_counts.items():
            split_rows = [row for row in manifest if row["split"] == split]
            quotas = Counter(row["family"] for row in split_rows)
            if set(quotas) != catalog or max(quotas.values()) - min(quotas.values()) > 1:
                raise ValueError("Template quota imbalance: " + split)
            if sum(row["has_image_text"] for row in split_rows) != round(count * 0.3):
                raise ValueError("Printed prose quota differs: " + split)
            exports = rows(dataset / "exports" / f"{split}.parser.jsonl")
            if len(exports) != count or {row["id"] for row in exports} != {row["id"] for row in split_rows}:
                raise ValueError("Parser export IDs differ: " + split)
            for row in exports:
                meta = indexed[row["id"]]
                image = safe_image(dataset, meta["image_path"])
                if row["image_path"] != meta["image_path"] or row["instruction"] != instruction or sha(image) != meta["image_sha256"]:
                    raise ValueError("Image or parsing instruction differs: " + row["id"])
                if read(safe_image(dataset, meta["cdl_path"])) != row["target_cdl"]:
                    raise ValueError("Exported annotation differs: " + row["id"])
                checked = schema.validate(row["target_text"])
                if not checked["valid"] or checked["cdl"] != row["target_cdl"]:
                    raise ValueError("Generated CDL failed validation: " + row["id"] + " " + str(checked["errors"]))
                with Image.open(image) as actual:
                    actual.load()
                    if replay_from:
                        old = released[row["id"]]
                        for key in ("family", "split", "has_image_text", "geometry_key", "parameter_group_key"):
                            if old[key] != meta[key]:
                                raise ValueError("Replayed geometry differs: " + row["id"])
                        if read(safe_image(replay_from, old["cdl_path"])) != row["target_cdl"]:
                            raise ValueError("Replayed annotation differs: " + row["id"])
                        if old["image_sha256"] != meta["image_sha256"]:
                            encoded_differences += 1
                            with Image.open(safe_image(replay_from, old["image_path"])) as reference:
                                with actual.convert("RGB") as actual_rgb, reference.convert("RGB") as reference_rgb:
                                    if actual_rgb.size != reference_rgb.size or ImageChops.difference(actual_rgb, reference_rgb).getbbox() is not None:
                                        pixel_differences += 1
                bar.update(1)
    summary = {"status": "PASS", "counts": expected_counts, "templates": len(catalog), "seed": protocol["seed"]}
    if replay_from:
        summary["replay"] = {"geometry_and_annotations_match": True, "png_hash_differences": encoded_differences,
            "pixel_differences": pixel_differences}
    freeze(dataset / "synthesis_validation.json", summary)
    print(json.dumps(summary, indent=2))
    return summary


def run_generator(args):
    if os.name != "nt":
        raise RuntimeError("The original SolidGeoCDL renderer uses Windows GDI+ and .NET 9. Run synthesis on Windows.")
    dotnet = shutil.which("dotnet")
    if dotnet is None:
        raise RuntimeError("Install the .NET 9 SDK before synthesizing images")
    subprocess.run([dotnet, "build", str(PROJECT), "-c", "Release", "--nologo"], cwd=ROOT, check=True)
    command = [dotnet, "run", "--no-build", "--project", str(PROJECT), "-c", "Release", "--"]
    if args.check:
        subprocess.run(command + ["--check"], cwd=ROOT, check=True)
        return
    output = args.output.resolve()
    if output.exists() and (not output.is_dir() or any(output.iterdir())):
        raise FileExistsError(f"Choose a new or empty output directory: {output}")
    command += ["--output", str(output)]
    if args.replay_from:
        replay = args.replay_from.resolve()
        command += ["--replay-from", str(replay)]
        total = sum(RELEASE_COUNTS.values())
    else:
        command += ["--seed", str(args.seed if args.seed is not None else 42)]
        for manifest in args.exclude_manifest:
            command += ["--exclude-manifest", str(manifest.resolve())]
        if args.smoke:
            command += ["--smoke", "--per-template", str(args.per_template)]
            total = TEMPLATES * args.per_template
        else:
            counts = {"train": args.train_count, "validation": args.validation_count, "test": args.test_count}
            for split, count in counts.items():
                command += [f"--{split}-count", str(count)]
            total = sum(counts.values())
    completed = 0
    with progress(total=total, desc="Synthesize SolidGeoCDL") as bar:
        with subprocess.Popen(command, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              text=True, encoding="utf-8", errors="replace") as process:
            for line in process.stdout:
                match = re.match(r"Generated (\d+):", line)
                if match:
                    bar.update(int(match.group(1)) - bar.n)
                else:
                    split = re.match(r"Completed \w+: (\d+)", line)
                    if split:
                        completed += int(split.group(1))
                        if completed > bar.n:
                            bar.update(completed - bar.n)
                    print(line.rstrip(), flush=True)
            code = process.wait()
            if code:
                raise subprocess.CalledProcessError(code, command)
            bar.update(total - bar.n)
    validate_dataset(output, args.replay_from.resolve() if args.replay_from else None)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="New directory for generated images, annotations and manifests")
    parser.add_argument("--seed", type=int, help="Fresh generation seed (default: 42)")
    parser.add_argument("--smoke", action="store_true", help="Generate a small example set covering all templates")
    parser.add_argument("--per-template", type=int, default=1)
    parser.add_argument("--train-count", type=int, default=5000)
    parser.add_argument("--validation-count", type=int, default=500)
    parser.add_argument("--test-count", type=int, default=500)
    parser.add_argument("--exclude-manifest", type=Path, action="append", default=[])
    parser.add_argument("--replay-from", type=Path, help="Re-render the published split from its sample records")
    parser.add_argument("--check", action="store_true", help="Run generator schedule and template checks")
    args = parser.parse_args()
    if not args.check and args.output is None:
        parser.error("--output is required for synthesis")
    if args.replay_from and (args.smoke or args.seed is not None or args.exclude_manifest):
        parser.error("--replay-from uses the published sample seeds and split schedule")
    if args.seed is not None and not -2**31 <= args.seed < 2**31:
        parser.error("--seed must fit a signed 32-bit integer")
    if args.per_template < 1 or min(args.train_count, args.validation_count, args.test_count) < TEMPLATES:
        parser.error("Every split must cover all templates")
    run_generator(args)


if __name__ == "__main__":
    main()

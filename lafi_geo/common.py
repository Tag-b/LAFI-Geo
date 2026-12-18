from __future__ import annotations

import hashlib
import json
import os
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
ROOT = HERE.parent


def read(path):
    return json.loads(Path(path).read_text("utf-8-sig"))


def rows(path):
    return [json.loads(line) for line in Path(path).read_text("utf-8-sig").splitlines() if line.strip()]


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, ensure_ascii=False, separators=(",", ":")).encode()).hexdigest()


def sha(path):
    result = hashlib.sha256()
    with Path(path).open("rb") as stream:
        for chunk in iter(lambda: stream.read(8 * 1024 * 1024), b""):
            result.update(chunk)
    return result.hexdigest()


def freeze(path, value):
    path = Path(path)
    if path.exists():
        if read(path) != value:
            raise ValueError("Existing artifact differs; choose a new work directory: " + str(path))
        return
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + f".{os.getpid()}.tmp")
    temporary.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", "utf-8")
    os.replace(temporary, path)


def event(name, **data):
    print(json.dumps({"event": name, **data}, ensure_ascii=False), flush=True)


def freeze_text(path, value):
    path = Path(path)
    if path.exists():
        if path.read_text("utf-8") != value:
            raise ValueError("Existing artifact differs: " + str(path))
        return
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + f".{os.getpid()}.tmp")
    temporary.write_text(value, "utf-8", newline="\n")
    os.replace(temporary, path)


def verify_package():
    manifest = read(ROOT / "source_manifest.json")
    for name, expected in manifest["files_sha256"].items():
        path = (ROOT / name).resolve()
        path.relative_to(ROOT)
        if sha(path) != expected:
            raise ValueError("Package file changed: " + name)
    return sha(ROOT / "source_manifest.json")


def safe_image(root, relative):
    path = (Path(root) / relative).resolve()
    path.relative_to(Path(root).resolve())
    return path


def save_proof(folder, names, **metadata):
    freeze(folder / "complete.json", {**metadata, "sha256": {name: sha(folder / name) for name in names}})


def verify_proof(folder, expected_names=None):
    proof = read(folder / "complete.json")
    if expected_names is not None and set(proof["sha256"]) != set(expected_names):
        raise ValueError("Incomplete checkpoint manifest: " + str(folder))
    for name, expected in proof["sha256"].items():
        path = (folder / name).resolve()
        path.relative_to(folder.resolve())
        if sha(path) != expected:
            raise ValueError("Artifact hash differs: " + str(path))
    return proof


def world_size(config):
    if type(config.get("gpu_count")) is not int or config["gpu_count"] != 4:
        raise ValueError("This experiment requires four distributed ranks")
    return config["gpu_count"]


def checkpoint_files(world):
    return ["adapter/adapter_model.safetensors", "adapter/adapter_config.json", "training.pt"] + [
        f"rng_rank{rank}.pt" for rank in range(world)]


def smoke_files(world):
    return ["adapter/adapter_config.json", "adapter/adapter_model.safetensors"] + [
        f"rank{rank}.json" for rank in range(world)]


def rank_shard(values, rank, world):
    if world < 1 or rank not in range(world):
        raise ValueError("Invalid distributed rank")
    return values[rank::world]


def select_smoke_ids(measurements, world):
    training = [row for row in measurements if row["split"] == "train"]
    longest = sorted(training, key=lambda r: (r["tokens"], r["visual_tokens"]), reverse=True)
    widest = sorted(training, key=lambda r: (r["visual_tokens"], r["tokens"]), reverse=True)
    selected = []
    for pair in zip(longest, widest):
        for row in pair:
            if row["id"] not in selected:
                selected.append(row["id"])
                if len(selected) == world:
                    return selected
    raise ValueError("Not enough distinct training examples for all smoke ranks")

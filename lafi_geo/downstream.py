"""Run paired solid-geometry solving with and without LAFI-Geo predicted CDL."""
from __future__ import annotations

import argparse
from collections import defaultdict
import gc
import json
from pathlib import Path

from common import ROOT, digest, freeze, freeze_text, read, rows
from progress import progress
import downstream_data


def load_dataset(args):
    return getattr(downstream_data, args.dataset)(args.source.resolve())


def export(path, values):
    freeze_text(path, "".join(json.dumps(row, ensure_ascii=False) + "\n" for row in values))


def parse_images(args):
    from evaluate import load_config, predict_rows
    _, frames = load_dataset(args)
    instruction = (ROOT / "prompts/parse.txt").read_text(encoding="utf-8").rstrip("\n")
    values = [{"id": frame["id"], "image_path": frame["image_path"], "instruction": instruction} for frame in frames]
    args.base_only = False
    args.branch = "AB"
    predictions = predict_rows(args, load_config("solidgeocdl"), args.source.resolve(), values)
    export(args.output, predictions)


def prepare_pairs(args, questions, frames):
    from solvers import hilbert, solidgeo
    cdls = None
    if args.cdl:
        values = rows(args.cdl)
        cdls = {row["id"]: row for row in values}
        if len(cdls) != len(values) or set(cdls) != {frame["id"] for frame in frames}:
            raise ValueError("Parser predictions must cover all unique images")
    if args.dataset == "hilbert":
        questions = [q for q in questions if q["reference"]["goal_cdl"].startswith("Value(")]
        return [(q, hilbert.build_solver_input(q, cdls)) for q in questions]
    mapped = None
    if cdls is not None:
        mapped = {q["id"]: [{"image_slot": slot, "raw_cdl": cdls[image_id]["text"]}
                            for slot, image_id in enumerate(q["image_ids"])] for q in questions}
    return [(q, solidgeo.build_solver_input(q, "B" if cdls else "A", mapped)) for q in questions]


def solve(args):
    import torch
    from evaluation.cdl import schema
    from solvers import models, hilbert, solidgeo

    questions, frames = load_dataset(args)
    config = read(ROOT / "configs/solvers.json")[args.dataset][args.solver]
    prompt = (ROOT / "prompts" / f"{args.dataset}_solve.txt").read_text(encoding="utf-8")
    config.update(solver_system_prompt=prompt, schema_definitions=schema.DEFINITIONS, schema_version=schema.VERSION)
    pairs = prepare_pairs(args, questions, frames)
    backend = "solver" if args.solver.startswith("qwen-") else args.solver
    loaders = {"solver": models.load_solver_model, "internvl": models.load_internvl_solver,
               "glm": models.load_glm_solver, "gemma": models.load_gemma_solver}
    if args.solver_model_path is None:
        args.solver_model_path = ROOT / "model/hub" / ("models--" + config["solver_model_id"].replace("/", "--")) / "snapshots" / config["solver_revision"]
    loaded = loaders[backend](config, args.solver_model_path)
    module = hilbert if args.dataset == "hilbert" else solidgeo
    generate = getattr(module, "generate_" + backend + "_batch")
    capacity = args.batch_size or config["solver_batch_size"]
    if capacity < 1:
        raise ValueError("Batch size must be positive")
    # SolidGeo batches preserve equal image counts, as in the paired experiment.
    if args.dataset == "solidgeo":
        pairs.sort(key=lambda pair: (len(pair[1]["image_paths"]), pair[0]["id"]))
    outputs, cursor = [], 0
    with progress(total=len(pairs), desc="Solve geometry questions") as bar:
        while cursor < len(pairs):
            batch = pairs[cursor:cursor + capacity]
            if args.dataset == "solidgeo":
                count = len(batch[0][1]["image_paths"])
                batch = [pair for pair in batch if len(pair[1]["image_paths"]) == count]
            try:
                if args.dataset == "hilbert":
                    inputs = [inp for _, inp in batch if inp["question"] or inp["image_paths"]]
                    extra = (config["solver_max_new_tokens"],) if backend == "solver" else ()
                    result = generate(*loaded, args.source.resolve(), prompt, inputs, *extra) if inputs else []
                else:
                    result = generate(*loaded, args.source.resolve(), config, batch)
            except RuntimeError as error:
                if "out of memory" not in str(error).lower() or len(batch) == 1:
                    raise
                capacity = max(1, len(batch) // 2)
                gc.collect()
                torch.cuda.empty_cache()
                continue
            by_id = {row["id"]: row for row in result}
            for question, _ in batch:
                row = by_id.get(question["id"])
                outputs.append({"id": question["id"], "text": (row.get("text", row.get("response", "")) if row else "")})
            cursor += len(batch)
            bar.update(len(batch))
    export(args.output, outputs)


def score(args):
    from evaluation import hilbert_solving as hm, solidgeo_solving as sm
    questions, _ = load_dataset(args)
    if args.dataset == "hilbert":
        questions = [q for q in questions if q["reference"]["goal_cdl"].startswith("Value(")]
    ids = {q["id"] for q in questions}
    reports, datasets = {}, {}
    for label, file in (("without_cdl", args.before), ("with_cdl", args.after)):
        values = rows(file)
        predictions = {row["id"]: row["text"] for row in values}
        if len(predictions) != len(values) or set(predictions) != ids:
            raise ValueError("Solver prediction coverage differs from the benchmark")
        if args.dataset == "hilbert":
            scored = {q["id"]: hm.match_answer_equivalent(predictions[q["id"]], q["reference"]) for q in questions}
            reports[label] = hm.summarize_stream(list(scored.values()))
        else:
            scored = {q["id"]: sm.match_answer_both(predictions[q["id"]], q) for q in questions}
            reports[label] = sm.aggregate_both(list(scored.values()))
        datasets[label] = scored
    before, after = datasets["without_cdl"], datasets["with_cdl"]
    if args.dataset == "hilbert":
        records = [{"id": q["id"], "has_images": bool(q["images"]), "image_hash_family": sorted({im["image_sha256"] for im in q["images"]}),
                    "input_coverage": q["input_coverage"]} for q in questions]
        reports["paired"] = {metric: hm.paired_comparison(records, before, after, metric, seed=42, bootstrap_samples=10000)
                             for metric in ("acc_0.001", "acc_0.01", "acc_0.1", "precision_correct")}
    else:
        pairs = [{"id": q["id"], "A": before[q["id"]]["strict_match_v2"], "B": after[q["id"]]["strict_match_v2"]} for q in questions]
        reports["paired"] = sm.paired_bootstrap(pairs, seed=42, bootstrap_samples=10000)
    freeze(args.output, reports)
    print(json.dumps(reports, ensure_ascii=False, indent=2))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("parse", "solve", "score"))
    parser.add_argument("--dataset", choices=("hilbert", "solidgeo"), required=True)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--solver", choices=("qwen-2b", "qwen-4b", "internvl", "glm", "gemma"), default="qwen-4b")
    parser.add_argument("--solver-model-path", type=Path)
    parser.add_argument("--model-path", type=Path, help="Path to the parser base model")
    parser.add_argument("--adapter", type=Path, default=ROOT / "checkpoints/LAFI-Geo")
    parser.add_argument("--batch-size", type=int)
    parser.add_argument("--cdl", type=Path, help="Image-aligned parser predictions for CDL-assisted solving")
    parser.add_argument("--before", type=Path)
    parser.add_argument("--after", type=Path)
    args = parser.parse_args()
    if args.command == "score" and (args.before is None or args.after is None):
        parser.error("score requires --before and --after")
    if args.command == "parse":
        args.batch_size = args.batch_size or 8
    {"parse": parse_images, "solve": solve, "score": score}[args.command](args)


if __name__ == "__main__":
    main()

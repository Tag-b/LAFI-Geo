"""Train LAFI-Geo, run ablations and evaluate validation-selected checkpoints."""
from __future__ import annotations

import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
from statistics import mean, stdev
import subprocess
import sys
from typing import NamedTuple


HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
DEFAULT_SEEDS = (42,)
METRICS = ("Construction F1", "Text F1", "Image F1", "Union F1", "CDL Valid")


class Stage(NamedTuple):
    label: str
    args: tuple[str, ...]
    gpu: bool = False
    proof: Path | None = None


def stages(work, epochs, scope):
    from branches import SCOPES
    yield Stage("input-check", ("check",))
    for branch in SCOPES[scope]:
        yield Stage(f"smoke-{branch}", ("smoke", "--branch", branch), True, work / "smoke" / branch)
        for epoch in range(1, epochs + 1):
            checkpoint = work / branch / f"epoch-{epoch}"
            train_proof = work / branch if epoch == epochs else checkpoint
            yield Stage(f"train-{branch}-{epoch}", ("train", "--branch", branch, "--until-epoch", str(epoch)), True, train_proof)
            yield Stage(f"validation-{branch}-{epoch}", ("evaluate", "--split", "validation", "--branch", branch, "--epoch", str(epoch)), True, work / "validation" / branch / f"epoch-{epoch}")
    yield Stage("select-best", ("select-best", "--scope", scope))
    yield Stage("test-check", ("test-check", "--scope", scope))
    for branch in SCOPES[scope]:
        yield Stage(f"test-{branch}", ("evaluate", "--split", "test", "--scope", scope, "--branch", branch), True, work / "test" / branch)
    yield Stage("report", ("report", "--scope", scope))


def run_stage(stage, command, env, repo, config, seed):
    from auto_gpu import reserve, wait_for_idle
    from common import event, verify_proof

    event("seed_stage_start", seed=seed, stage=stage.label, gpu=stage.gpu)
    if stage.proof is not None and (stage.proof / "complete.json").is_file():
        verify_proof(stage.proof)
        event("seed_stage_already_complete", seed=seed, stage=stage.label, proof=str(stage.proof))
        return
    if stage.gpu:
        # Each call owns only this stage's reservations. A fresh wait starts
        # with an empty history and the full physical pool on the next call.
        with ExitStack() as locks:
            assigned, descriptors = wait_for_idle(
                config, config["gpu_pool"], lambda idle: reserve(locks, repo, config, idle),
            )
            gpu_env = {
                **env,
                "CUDA_VISIBLE_DEVICES": ",".join(assigned.values()),
                "LAFI_GPU_INDICES": ",".join(map(str, assigned)),
            }
            event("seed_stage_gpus_selected", seed=seed, stage=stage.label, indices=list(assigned),
                  uuids=list(assigned.values()))
            launcher = [sys.executable, "-B", "-u", "-m", "torch.distributed.run", "--standalone",
                        "--nnodes=1", f"--nproc_per_node={config['gpu_count']}"]
            subprocess.run([*launcher, *command], env=gpu_env, pass_fds=tuple(descriptors), check=True)
        event("seed_stage_gpus_released", seed=seed, stage=stage.label, indices=list(assigned))
    else:
        subprocess.run([sys.executable, "-B", "-u", *command], env=env, check=True)
    event("seed_stage_complete", seed=seed, stage=stage.label)


def write_summary(work, seeds, config, scope):
    from common import freeze, freeze_text, read, sha
    from report import flat_metrics

    rows = []
    for seed in seeds:
        source = work / f"seed-{seed}" / "run"
        if scope != "all":
            source /= scope
        source /= "final_summary.json"
        result = read(source)
        if (result["seed"], result["split"], result["scope"], result["test_count"]) != (seed, "test", scope, config["test_count"]):
            raise ValueError(f"Unexpected test summary: {source}")
        metrics = flat_metrics(result["summaries"]["AB"])
        metric_names = METRICS if config["dataset_name"] == "SolidGeoCDL" else tuple(metrics)
        rows.append({
            "seed": seed, "epoch": result["selected_epochs"]["AB"],
            "metrics": {metric: metrics[metric] * 100 for metric in metric_names},
            "summary_sha256": sha(source),
        })
    aggregates = {}
    for metric in metric_names:
        values = [row["metrics"][metric] for row in rows]
        aggregates[metric] = {"mean": mean(values), "sample_std": stdev(values) if len(values) > 1 else None}
    stem = "seeds_" + "_".join(map(str, seeds))
    freeze(work / f"{stem}.json", {
        "dataset": config["dataset_name"], "branch": "AB", "units": "percent",
        "per_seed": rows, "aggregate": aggregates,
    })
    columns = ["Seed", "Selected epoch", *metric_names]
    lines = ["| " + " | ".join(columns) + " |", "| " + " | ".join(["---"] * len(columns)) + " |"]
    for row in rows:
        values = [f"{row['metrics'][metric]:.2f}" for metric in metric_names]
        lines.append("| " + " | ".join([str(row["seed"]), str(row["epoch"]), *values]) + " |")
    if len(rows) > 1:
        cells = [f"{value['mean']:.2f} ± {value['sample_std']:.2f}" for value in aggregates.values()]
        lines.append("| Mean ± sample SD | | " + " | ".join(cells) + " |")
    destination = work / f"{stem}.md"
    freeze_text(destination, "\n".join([f"# {config['dataset_name']} · AB", "", *lines, ""]))
    return destination


def run_experiment(repo, model_hub, work, base, seeds, scope):
    import fcntl

    from common import event, freeze
    from progress import progress

    env = {
        **os.environ, "CUDA_VISIBLE_DEVICES": "", "HF_HUB_OFFLINE": "1", "TRANSFORMERS_OFFLINE": "1",
        "PYTHONDONTWRITEBYTECODE": "1", "TOKENIZERS_PARALLELISM": "false",
        "OMP_NUM_THREADS": os.environ.get("OMP_NUM_THREADS", "4"),
    }
    for name in ("RANK", "LOCAL_RANK", "WORLD_SIZE", "LAFI_GPU_INDICES"):
        env.pop(name, None)
    work.mkdir(parents=True, exist_ok=True)
    with (work / "multiseed.lock").open("a") as lock:
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            raise SystemExit(f"Another seed launcher is using {work}") from None
        total = len(seeds) * len(list(stages(work, base["epochs"], scope)))
        with progress(total=total, desc="LAFI-Geo experiments", unit="stage") as bar:
            for seed in seeds:
                seed_root = work / f"seed-{seed}"
                seed_work = seed_root / "run"
                config = {**base, "seed": seed}
                config_path = seed_root / "config.json"
                freeze(config_path, config)
                event("seed_start", seed=seed, epochs=config["epochs"], work=str(seed_work),
                      train_rng="seed + rank", batch_order_rng="seed + zero-based epoch",
                      fixed_order_seed=config["sample_seed"])
                common_args = ["--repo", str(repo), "--model-hub", str(model_hub),
                               "--work", str(seed_work), "--config", str(config_path)]
                for stage in stages(seed_work, config["epochs"], scope):
                    try:
                        run_stage(stage, [str(HERE / "experiment.py"), *stage.args, *common_args],
                                  {**env, "PYTHONHASHSEED": str(seed)}, repo, config, seed)
                    except Exception as exc:
                        event("seed_stage_failed", seed=seed, stage=stage.label, error=str(exc))
                        raise
                    bar.update(1)
        event("seed_experiment_complete", seeds=seeds, report=str(write_summary(work, seeds, base, scope)))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dataset", choices=("solidgeocdl", "sgdp"), default="solidgeocdl")
    parser.add_argument("--data-dir", type=Path)
    parser.add_argument("--model-hub", type=Path, default=ROOT / "model/hub")
    parser.add_argument("--work", type=Path)
    parser.add_argument("--seeds", type=int, nargs="+", default=DEFAULT_SEEDS)
    parser.add_argument("--gpus", type=int, nargs="+", default=(0, 1, 2, 3))
    parser.add_argument("--scope", choices=("ab", "all", "b-ab"), default="ab")
    variants = json.loads((ROOT / "configs/ablations.json").read_text(encoding="utf-8"))
    parser.add_argument("--variant", choices=tuple(variants), default="default")
    parser.add_argument("--plan", action="store_true", help="Print the training and evaluation schedule")
    args = parser.parse_args()
    seeds = sorted(set(args.seeds))
    if len(seeds) != len(args.seeds) or any(not 0 <= seed < 2**32 for seed in seeds):
        parser.error("--seeds requires distinct unsigned 32-bit integers")
    if len(set(args.gpus)) != len(args.gpus) or len(args.gpus) < 4 or min(args.gpus) < 0:
        parser.error("--gpus requires at least four distinct physical GPU indices")
    if args.variant != "default" and args.scope != "ab":
        parser.error("A module ablation uses --scope ab")
    base = json.loads((ROOT / "configs" / f"{args.dataset}.json").read_text(encoding="utf-8"))
    base.update(variants[args.variant], gpu_pool=list(args.gpus))
    if args.data_dir:
        base["dataset"] = str(args.data_dir.resolve())
    scope = args.scope
    model_hub = args.model_hub.resolve()
    work = (args.work or ROOT / "outputs" / args.dataset / args.variant / scope).resolve()
    if args.plan:
        print(json.dumps({"dataset": base["dataset_name"], "seeds": seeds,
            "variant": args.variant, "work": str(work), "gpu_pool": base["gpu_pool"],
            "stages": [stage.label for stage in stages(work, base["epochs"], scope)]}, indent=2))
        return
    if sys.platform != "linux":
        parser.error("GPU training requires Linux")
    for protected in (HERE, model_hub, (ROOT / base["dataset"]).resolve()):
        if work == protected or work in protected.parents or protected in work.parents:
            parser.error(f"--work overlaps protected inputs: {protected}")
    run_experiment(ROOT, model_hub, work, base, seeds, scope)


if __name__ == "__main__":
    main()

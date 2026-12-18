from __future__ import annotations

from datetime import timedelta
import hashlib
import importlib.metadata
import inspect
import os
from pathlib import Path
import random
import sys

from common import HERE, ROOT, event, freeze, read, select_smoke_ids, sha, verify_package, world_size
from inputs import encode, generation_row, processor_for, select_inputs
from progress import progress
from branches import BRANCHES, flags, install_modules, initialization_info, adapter_counts


def paths(args):
    config = read(args.config)
    if config.get("model_id") != "Qwen/Qwen3.5-2B" or config.get("revision") != "15852e8c16360a2fea060d615a32b45270f8a8fc":
        raise ValueError("Use the pinned Qwen3.5-2B base model")
    for key in ("train_count", "validation_count", "test_count", "epochs", "batch_size", "gradient_accumulation", "bottleneck",
                "inference_batch_size", "prefetch_factor", "ds_fgi_bottleneck", "sample_seed", "gpu_count"):
        if type(config.get(key)) is not int or config[key] <= 0:
            raise ValueError(key + " must be a positive integer")
    world = world_size(config)
    if world != 4 or len(set(config["gpu_pool"])) < world:
        raise ValueError("Choose at least four distinct physical GPUs")
    expected_counts = {"SolidGeoCDL": (5000, 500, 500), "SGDP": (7052, 501, 896)}
    if (config["train_count"], config["validation_count"], config["test_count"]) != expected_counts[config["dataset_name"]]:
        raise ValueError("The fixed data split must be preserved")
    if (config.get("adapter_architecture") != "lafi_geo"
            or config["ds_fgi_bottleneck"] != 64 or config.get("ds_fgi_max_gate") != 0.5
            or config.get("test_enabled") is not True):
        raise ValueError("Invalid LAFI-Geo experiment configuration")
    if type(config.get("seed")) is not int or not 0 <= config["seed"] < 2**32:
        raise ValueError("Training seed must be an unsigned 32-bit integer")
    if config["epochs"] != 3:
        raise ValueError("This experiment fixes three epochs")
    if (config["batch_size"], config["gradient_accumulation"]) != (4, 1):
        raise ValueError("This experiment fixes per-GPU batch4, accumulation1, effective batch16")
    if config["checkpoint_selection"] != "highest_validation_union_f1_then_exact_then_earliest_epoch":
        raise ValueError("This release selects checkpoints by Validation strict Union F1, then Exact")
    if config["train_count"] % world:
        raise ValueError("Train count must be divisible by world size; no duplicated examples")
    if type(config["dataloader_workers"]) is not int or config["dataloader_workers"] < 0:
        raise ValueError("dataloader_workers must be a nonnegative integer")
    for key in ("gradient_checkpointing", "length_grouping"):
        if type(config[key]) is not bool:
            raise ValueError(key + " must be boolean")
    repo = Path(args.repo).resolve()
    dataset = (repo / config["dataset"]).resolve()
    model = Path(args.model_hub).resolve() / "models--Qwen--Qwen3.5-2B" / "snapshots" / config["revision"]
    work = Path(args.work).resolve()
    for protected in (dataset, Path(args.model_hub).resolve(), HERE):
        if work == protected or work in protected.parents or protected in work.parents:
            raise ValueError("Work directory overlaps protected inputs")
    return config, dataset, model, work


def environment(config):
    import torch
    from transformers.models.qwen3_5 import modeling_qwen3_5 as modeling
    versions = {name: importlib.metadata.version(name) for name in config["expected_versions"]}
    if versions != config["expected_versions"]:
        raise RuntimeError(f"Server dependency versions changed: {versions}; expected {config['expected_versions']}")
    source = inspect.getsource(modeling.Qwen3_5VisionModel)
    if "self.merger(" not in source or "pooler_output" not in source or any(
            name in source for name in ("window_index", "reverse_indices", "get_window_index")):
        raise RuntimeError("Unrecognized vision merger/output ordering")
    decoder_source = inspect.getsource(modeling.Qwen3_5DecoderLayer.forward)
    if "return hidden_states" not in decoder_source or "past_key_values" not in decoder_source:
        raise RuntimeError("DS-FGI requires the pinned Tensor-returning decoder API")
    # Verify the installed implementation's patch grouping on a nonsquare grid.
    # A merge block must consist of its four contiguous 2x2 patches, and blocks
    # themselves must follow row-major order before the merger projection.
    position_fn = modeling.get_vision_position_ids
    grid = torch.tensor([[1, 4, 6]], dtype=torch.long)
    positions = position_fn(grid, spatial_merge_size=2)
    expected = torch.tensor([[r * 2 + dr, c * 2 + dc]
        for r in range(2) for c in range(3) for dr in range(2) for dc in range(2)])
    if not torch.equal(positions.cpu(), expected):
        raise RuntimeError(f"Unexpected installed visual patch order/shape: {tuple(positions.shape)}")
    return {"versions": versions, "python": sys.version, "torch_cuda": torch.version.cuda,
        "modeling_sha256": sha(inspect.getsourcefile(modeling)),
        "position_helpers_sha256": sha(inspect.getsourcefile(position_fn))}


def check_gpu_memory(config):
    from auto_gpu import check_stage
    check_stage(config)


def model_identity(model, full_check):
    from safetensors import safe_open
    if not (model / "config.json").is_file():
        raise FileNotFoundError("Finish downloading the pinned Qwen3.5-2B snapshot first: " + str(model))
    config = read(model / "config.json")
    if (config["model_type"] != "qwen3_5" or config["text_config"]["hidden_size"] != 2048
            or config["vision_config"]["out_hidden_size"] != 2048
            or config["vision_config"]["spatial_merge_size"] != 2
            or config["vision_config"]["hidden_size"] != 1024
            or config["vision_config"]["depth"] != 24
            or config["vision_config"].get("deepstack_visual_indexes", [])):
        raise ValueError("Wrong 2B model configuration")
    identity = {"config_sha256": sha(model / "config.json"), "weights": {}}
    keys = set()
    for path in sorted(model.glob("*.safetensors")):
        stat = path.stat()
        identity["weights"][path.name] = {"size": stat.st_size, "mtime_ns": stat.st_mtime_ns,
            "resolved": str(path.resolve())}
        if full_check:
            with safe_open(str(path), framework="pt", device="cpu") as archive:
                keys.update(archive.keys())
            identity["weights"][path.name]["sha256"] = sha(path)
    if not identity["weights"]:
        raise FileNotFoundError("No complete safetensors weights found")
    if full_check:
        index = read(model / "model.safetensors.index.json")["weight_map"]
        if not set(index) <= keys or not set(index.values()) <= set(identity["weights"]):
            raise ValueError("Missing weight shards or tensors")
        for prefix in ("model.visual.", "model.language_model."):
            if not any(name.startswith(prefix) for name in keys):
                raise ValueError("Missing multimodal weights: " + prefix)
    # Pin processor files as well as weights: tokenization and image budgets
    # must not drift across the four branches and their validation runs.
    identity["processor"] = {p.name: sha(p) for p in sorted(model.iterdir())
        if p.is_file() and p.suffix in (".json", ".txt", ".jinja")}
    return identity


def prepare(args, full_check=False):
    config, dataset, model, work = paths(args)
    package = verify_package()
    runtime = environment(config)
    inputs, identity = select_inputs(config, dataset, show_progress=full_check)
    current_model = model_identity(model, full_check)
    model_receipt = work / "model_identity.json"
    if full_check:
        freeze(model_receipt, current_model)
    saved_model = read(model_receipt)
    if not full_check:
        compact = {**saved_model, "weights": {name: {k: v for k, v in value.items() if k != "sha256"}
            for name, value in saved_model["weights"].items()}}
        if current_model != compact:
            raise ValueError("Model or processor changed after check")
    protocol = {"config": config, "package_sha256": package, "runtime": runtime,
        "model_path": str(model), "model_identity_sha256": sha(model_receipt), "inputs": identity,
        "test_references_opened_during_selection": False}
    freeze(work / "protocol.json", protocol)
    if full_check and (work / "preflight.json").exists():
        if read(work / "preflight.json")["protocol_sha256"] != sha(work / "protocol.json"):
            raise ValueError("Input preflight belongs to a different run")
        event("check_already_complete", work=str(work))
        return config, dataset, model, work, inputs
    if full_check:
        processor = processor_for(config, model)
        generation_processor = processor_for(config, model, targets=False)
        measurements = []
        for split, values in inputs.items():
            bar = progress(total=len(values), desc=f"Token check {split}")
            for i, row in enumerate(values):
                batch = encode(config, processor, dataset, [row])
                measurements.append({"id": row["id"], "split": split,
                    "tokens": int(batch["attention_mask"].sum()),
                    "visual_tokens": int(batch["image_grid_thw"].prod(-1).sum()) // 4})
                prompt = encode(config, generation_processor, dataset, [generation_row(row)], targets=False)
                measurements[-1]["prompt_tokens"] = int(prompt["attention_mask"].sum())
                bar.update(1)
            bar.close()
            event("token_check_complete", split=split, total=len(values))
        freeze(work / "preflight.json", {"status": "CPU_INPUT_CHECK_PASS", "protocol_sha256": sha(work / "protocol.json"),
            "smoke_ids": select_smoke_ids(measurements, world_size(config)), "measurements": measurements})
        event("check_complete", model=str(model), effective_batch=world_size(config)*config["batch_size"]*config["gradient_accumulation"],
            train=config["train_count"], validation=config["validation_count"])
    elif read(work / "preflight.json")["protocol_sha256"] != sha(work / "protocol.json"):
        raise ValueError("Run check for this configuration first")
    return config, dataset, model, work, inputs




def prepare_test(args, full_check=False):
    """Freeze the Validation choice before touching the Test export."""
    from checkpoints import require_best
    config, dataset, model, work = paths(args)
    require_best(config, work, args.scope)
    config, dataset, model, work, _ = prepare(args)
    selected, identity = select_inputs(config, dataset, splits=("test",), show_progress=full_check, test_authorized=True)
    seen = {r["id"] for values in read(work / "protocol.json")["inputs"].values() for r in values}
    if seen & {r["id"] for r in selected["test"]}:
        raise ValueError("Test overlaps Train/Validation")
    test_protocol = {"run_protocol_sha256": sha(work / "protocol.json"), "inputs": identity,
        "test_used_for_checkpoint_selection": False, "gold_used_in_generation": False}
    freeze(work / "test_inputs.json", test_protocol)
    receipt = work / "test_preflight.json"
    if full_check and not receipt.exists():
        processor = processor_for(config, model, targets=False)
        measurements = []
        with progress(total=len(selected["test"]), desc="Token check test") as bar:
            for row in selected["test"]:
                prompt = encode(config, processor, dataset, [generation_row(row)], targets=False)
                measurements.append({"id": row["id"], "split": "test",
                    "prompt_tokens": int(prompt["attention_mask"].sum())})
                bar.update(1)
        freeze(receipt, {"test_inputs_sha256": sha(work / "test_inputs.json"), "measurements": measurements})
        event("test_check_complete", count=len(selected["test"]), selected_using=config["checkpoint_selection"])
    elif read(receipt)["test_inputs_sha256"] != sha(work / "test_inputs.json"):
        raise ValueError("Run test-check before Test evaluation")
    return config, dataset, model, work, selected


def distributed_setup(config):
    import torch
    expected = world_size(config)
    if sys.platform != "linux":
        raise RuntimeError("GPU stages require Linux")
    from auto_gpu import selected_gpus
    selected_gpus(config)
    world, rank, local = (int(os.environ.get(key, default)) for key, default in
                          (("WORLD_SIZE", "1"), ("RANK", "0"), ("LOCAL_RANK", "0")))
    if world != expected or rank not in range(world) or local not in range(world) or torch.cuda.device_count() != world:
        raise RuntimeError(f"Launch exactly {expected} torchrun ranks")
    torch.cuda.set_device(local)
    if not torch.cuda.is_bf16_supported():
        raise RuntimeError("BF16 is required")
    event("ddp_init", rank=rank, local_rank=local)
    torch.distributed.init_process_group("nccl", timeout=timedelta(minutes=10),
                                         device_id=torch.device("cuda", local))
    event("ddp_ready", rank=rank, local_rank=local)
    torch.backends.cuda.matmul.allow_tf32 = True
    torch.backends.cudnn.benchmark = False
    return rank, local


def barrier():
    import torch
    torch.distributed.barrier(device_ids=[torch.cuda.current_device()])


def seed_all(seed):
    import numpy as np
    import torch
    random.seed(seed)
    np.random.seed(seed % 2**32)
    torch.manual_seed(seed)
    torch.cuda.manual_seed_all(seed)


def rng_state():
    import numpy as np
    import torch
    return {"python": random.getstate(), "numpy": np.random.get_state(),
        "cpu": torch.get_rng_state(), "cuda": torch.cuda.get_rng_state()}


def restore_rng(state):
    import numpy as np
    import torch
    random.setstate(state["python"])
    np.random.set_state(state["numpy"])
    torch.set_rng_state(state["cpu"])
    torch.cuda.set_rng_state(state["cuda"])


def build_model(config, path, branch, local, adapter_path=None, inference_only=False):
    import torch
    from peft import PeftModel, get_peft_model
    from transformers import Qwen3_5ForConditionalGeneration
    from spatial import install, lora_config, trainable_report
    if int(os.environ.get("RANK", "0")) == 0:
        event("loading_model", branch=branch, model=str(path), adapter=str(adapter_path) if adapter_path else None)
    seed_all(config["seed"])
    base = Qwen3_5ForConditionalGeneration.from_pretrained(str(path), local_files_only=True,
        trust_remote_code=False, dtype=torch.bfloat16, attn_implementation="sdpa")
    enabled, ds_fgi_enabled = flags(branch)
    install_modules(base, config, branch)
    if adapter_path is None:
        model = get_peft_model(base, lora_config(config, enabled, ds_fgi_enabled))
        info = trainable_report(model, enabled, ds_fgi_enabled)
        info.update(initialization_info(model, branch))
        info["adapter_components"] = adapter_counts(config)
        if (info["adapter_parameters"] != info["adapter_components"][branch]
                or info["spatial_parameters"] != (info["adapter_components"]["A"] if enabled else 0)
                or info["ds_fgi_parameters"] != (info["adapter_components"]["B"] if ds_fgi_enabled else 0)):
            raise RuntimeError("Unexpected branch trainable parameter count")
        if not inference_only:
            base.config.use_cache = False
            if config["gradient_checkpointing"]:
                model.gradient_checkpointing_enable(gradient_checkpointing_kwargs={"use_reentrant": False})
            model.enable_input_require_grads()
            from ce_runtime import patch_corrector_model
            patch_corrector_model(model, chunk_tokens=config["loss_chunk_tokens"])
    else:
        model = PeftModel.from_pretrained(base, str(adapter_path), is_trainable=False, local_files_only=True)
        info = None
    model.to(f"cuda:{local}")
    return model, info


def move(batch, local):
    return {key: value.to(f"cuda:{local}", non_blocking=True) for key, value in batch.items()}

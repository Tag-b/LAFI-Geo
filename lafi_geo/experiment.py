"""Train and evaluate the LAFI-Geo geometry parser on four GPUs."""
from __future__ import annotations

import argparse
from contextlib import nullcontext
import gc
import math
import os
from pathlib import Path
import time

from common import (HERE, ROOT, checkpoint_files, digest, event, freeze, rank_shard, read,
                    save_proof, sha, smoke_files, verify_proof, world_size)
from inputs import encode, generation_row, processor_for
from runtime import (barrier, build_model, check_gpu_memory, distributed_setup, move,
                     paths, prepare, prepare_test, restore_rng, rng_state, seed_all)
from performance import (accumulation_step, budget, generation_config, generation_lengths,
                         inference_batches, training_loader)
from progress import PredictionProgress, progress
from branches import BRANCHES, SCOPES, flags, disabled_modules, assert_initializations

def contract_for(config, work, branch):
    return {"run_protocol_sha256": sha(work / "protocol.json"), "branch": branch, "world_size": world_size(config),
        "epochs": config["epochs"], **budget(config)}


def check_initialization(work, branch, info):
    others = {b: read(work / b / "trainable.json") for b in BRANCHES
              if (work / b / "trainable.json").exists()}
    assert_initializations({**others, branch: info})


def adapter_state(model):
    from peft import get_peft_model_state_dict
    return {name: tensor.detach().cpu().clone() for name, tensor in get_peft_model_state_dict(model).items()}


def verify_adapter_state(model, state):
    import torch
    actual = adapter_state(model)
    if actual.keys() != state.keys():
        raise RuntimeError("Saved/loaded PEFT tensor names differ")
    for name in state:
        torch.testing.assert_close(actual[name].float(), state[name].float(), rtol=0, atol=0, msg=lambda message: name + ": " + message)


def smoke(args):
    import torch
    from torch.nn.parallel import DistributedDataParallel as DDP
    from spatial import check_gradients, visual_of
    config, dataset, model_path, work, inputs = prepare(args)
    world = world_size(config)
    rank, local = distributed_setup(config)
    folder = work / "smoke" / args.branch
    if (folder / "complete.json").exists():
        proof = verify_proof(folder, smoke_files(world))
        if (proof["run_protocol_sha256"] != sha(work / "protocol.json") or proof["branch"] != args.branch
                or proof["world_size"] != world):
            raise ValueError("Smoke protocol changed")
        event("smoke_already_complete", branch=args.branch, rank=rank)
        return
    if rank == 0 and folder.exists():
        raise ValueError("Incomplete smoke output preserved; choose a new work directory: " + str(folder))
    barrier()
    model, info = build_model(config, model_path, args.branch, local)
    processor = processor_for(config, model_path)
    selected = read(work / "preflight.json")["smoke_ids"][rank]
    row = next(r for r in inputs["train"] if r["id"] == selected)
    batch = move(encode(config, processor, dataset, [row] * config["batch_size"]), local)
    features = {key: value for key, value in batch.items() if key != "labels"}
    model.eval()
    with torch.no_grad(), torch.autocast("cuda", dtype=torch.bfloat16):
        initial = model(**features, logits_to_keep=1, use_cache=False).logits.float().cpu()
        with disabled_modules(model):
            original = model(**features, logits_to_keep=1, use_cache=False).logits.float().cpu()
        torch.testing.assert_close(initial, original, rtol=0, atol=0)
    wrapped = DDP(model, device_ids=[local], find_unused_parameters=False)
    parameters = [p for p in model.parameters() if p.requires_grad]
    optimizer = torch.optim.AdamW(parameters, lr=config["learning_rate"])
    torch.cuda.reset_peak_memory_stats(local)
    for step in range(2):
        wrapped.train()
        visual_of(model).eval()
        with torch.autocast("cuda", dtype=torch.bfloat16):
            loss = wrapped(**batch).loss
        if not torch.isfinite(loss):
            raise RuntimeError("Nonfinite smoke CE")
        loss.backward()
        check_gradients(model, flags(args.branch)[0], after_update=step > 0)
        torch.nn.utils.clip_grad_norm_(parameters, config["max_grad_norm"], error_if_nonfinite=True)
        optimizer.step()
        optimizer.zero_grad(set_to_none=True)
        event("smoke_step", branch=args.branch, rank=rank, step=step+1, ce=float(loss.detach()))
    model.eval()
    with torch.no_grad(), torch.autocast("cuda", dtype=torch.bfloat16):
        expected = model(**features, logits_to_keep=1, use_cache=False).logits.float().cpu()
    state = adapter_state(model)
    if rank == 0:
        folder.mkdir(parents=True)
        model.save_pretrained(str(folder / "adapter"), safe_serialization=True)
    barrier()
    peak = torch.cuda.max_memory_allocated(local) / 1024**3
    del wrapped, parameters, optimizer, model, loss
    gc.collect()
    torch.cuda.empty_cache()
    restored, _ = build_model(config, model_path, args.branch, local, folder / "adapter")
    verify_adapter_state(restored, state)
    restored.eval()
    with torch.inference_mode(), torch.autocast("cuda", dtype=torch.bfloat16):
        actual = restored(**features, logits_to_keep=1, use_cache=False).logits.float().cpu()
    torch.testing.assert_close(actual, expected, rtol=0.01, atol=0.03)
    freeze(folder / f"rank{rank}.json", {"status": "GPU_SMOKE_PASS", "rank": rank, "example": selected,
        "trainable": info, "peak_allocated_gib": peak, "two_steps_and_upstream_gradients": True,
        "zero_init_identity": True, "reload_max_logit_difference": float((actual - expected).abs().max())})
    barrier()
    if rank == 0:
        save_proof(folder, smoke_files(world),
            run_protocol_sha256=sha(work / "protocol.json"), branch=args.branch, world_size=world)
    barrier()
    event("smoke_complete", branch=args.branch, rank=rank)


def complete_epochs(folder, contract_hash, world):
    checkpoints = sorted(folder.glob("epoch-*"), key=lambda p: int(p.name.split("-")[-1]))
    for epoch, checkpoint in enumerate(checkpoints, 1):
        proof = verify_proof(checkpoint, checkpoint_files(world))
        if (checkpoint.name != f"epoch-{epoch}" or proof["epoch"] != epoch or proof["contract_sha256"] != contract_hash
                or proof["world_size"] != world):
            raise ValueError("Invalid checkpoint sequence or contract")
    return checkpoints


def train(args):
    import torch
    from torch.nn.parallel import DistributedDataParallel as DDP
    from transformers import get_cosine_schedule_with_warmup
    from spatial import check_gradients, visual_of
    config, dataset, model_path, work, inputs = prepare(args)
    world = world_size(config)
    rank, local = distributed_setup(config)
    smoke_proof = verify_proof(work / "smoke" / args.branch, smoke_files(world))
    if (smoke_proof["run_protocol_sha256"] != sha(work / "protocol.json")
            or smoke_proof["world_size"] != world or smoke_proof["branch"] != args.branch):
        raise ValueError("Run this branch's GPU smoke first")
    folder = work / args.branch
    contract = contract_for(config, work, args.branch)
    if rank == 0:
        freeze(folder / "contract.json", contract)
    barrier()
    if read(folder / "contract.json") != contract:
        raise ValueError("Training contract changed")
    checkpoints = complete_epochs(folder, sha(folder / "contract.json"), world)
    stop_epoch = getattr(args, "until_epoch", None) or config["epochs"]
    if not 1 <= stop_epoch <= config["epochs"]:
        raise ValueError("until-epoch must be within the configured training budget")
    if (folder / "complete.json").exists():
        proof = verify_proof(folder, ["contract.json", "trainable.json"])
        if len(checkpoints) != config["epochs"] or proof["world_size"] != world or proof["epochs"] != config["epochs"]:
            raise ValueError("Training completion lacks epochs")
        event("training_already_complete", branch=args.branch, rank=rank)
        return
    if len(checkpoints) >= stop_epoch and stop_epoch < config["epochs"]:
        event("training_target_already_complete", branch=args.branch, epoch=stop_epoch, rank=rank)
        return
    model, info = build_model(config, model_path, args.branch, local)
    check_initialization(work, args.branch, info)
    if rank == 0:
        freeze(folder / "trainable.json", info)
    barrier()
    sampler, loader = training_loader(config, inputs["train"], read(work / "preflight.json")["measurements"],
        model_path, dataset, rank)
    accumulation = config["gradient_accumulation"]
    updates_per_epoch = math.ceil(len(loader) / accumulation)
    total_updates = updates_per_epoch * config["epochs"]
    parameters = [p for p in model.parameters() if p.requires_grad]
    optimizer = torch.optim.AdamW(parameters, lr=config["learning_rate"], weight_decay=config["weight_decay"])
    if {id(p) for g in optimizer.param_groups for p in g["params"]} != {id(p) for p in model.parameters() if p.requires_grad}:
        raise RuntimeError("Trainable parameters are missing from the optimizer")
    scheduler = get_cosine_schedule_with_warmup(optimizer,
        num_warmup_steps=math.ceil(total_updates * config["warmup_ratio"]), num_training_steps=total_updates)
    start_epoch, saved_rng = 0, None
    if checkpoints:
        from peft.utils.save_and_load import load_peft_weights, set_peft_model_state_dict
        checkpoint = checkpoints[-1]
        state = load_peft_weights(str(checkpoint / "adapter"), device="cpu")
        # PEFT 0.20 rewrites modules_to_save keys in its input mapping. Retain
        # the serialized names below for an exact post-load state comparison.
        set_peft_model_state_dict(model, dict(state))
        verify_adapter_state(model, state)
        saved = torch.load(checkpoint / "training.pt", map_location="cpu", weights_only=False)
        optimizer.load_state_dict(saved["optimizer"])
        scheduler.load_state_dict(saved["scheduler"])
        start_epoch = saved["completed_epochs"]
        if start_epoch != len(checkpoints):
            raise ValueError("Optimizer/checkpoint epoch mismatch")
        saved_rng = torch.load(checkpoint / f"rng_rank{rank}.pt", map_location="cpu", weights_only=False)
    wrapped = DDP(model, device_ids=[local], find_unused_parameters=False)
    seed_all(config["seed"] + rank)
    if saved_rng is not None:
        restore_rng(saved_rng)
    torch.cuda.reset_peak_memory_stats(local)
    started = time.perf_counter()
    processed_samples, processed_tokens = 0, 0
    # Scheduler always spans the full configured budget, even when the launcher
    # returns after an epoch for validation. Restore optimizer/scheduler/RNG next time.
    for epoch in range(start_epoch, stop_epoch):
        sampler.set_epoch(epoch)
        wrapped.train()
        visual_of(model).eval()
        optimizer.zero_grad(set_to_none=True)
        epoch_updates = 0
        bar = progress(total=len(loader), desc=f"Train {args.branch} epoch {epoch+1}/{config['epochs']}",
                       enabled=rank == 0, unit="batch")
        for i, cpu_batch in enumerate(loader):
            processed_samples += cpu_batch["input_ids"].shape[0]
            processed_tokens += int(cpu_batch["attention_mask"].sum())
            batch = move(cpu_batch, local)
            sync, divisor = accumulation_step(i, len(loader), accumulation)
            with (nullcontext() if sync else wrapped.no_sync()), torch.autocast("cuda", dtype=torch.bfloat16):
                loss = wrapped(**batch).loss
                if not torch.isfinite(loss):
                    raise RuntimeError("Nonfinite training CE")
                (loss / divisor).backward()
            if sync:
                if i < 2 * accumulation:
                    # A cosine warmup may give the first optimizer step lr=0;
                    # full upstream nonzero checks are covered by the smoke.
                    check_gradients(model, flags(args.branch)[0])
                torch.nn.utils.clip_grad_norm_(parameters, config["max_grad_norm"], error_if_nonfinite=True)
                optimizer.step()
                scheduler.step()
                optimizer.zero_grad(set_to_none=True)
                epoch_updates += 1
            if rank == 0:
                bar.set_postfix(ce=f"{float(loss.detach()):.4f}",
                    update=f"{epoch*updates_per_epoch+epoch_updates}/{total_updates}", refresh=False)
                bar.update(1)
            if rank == 0 and (i == 0 or (i + 1) % 10 == 0 or i + 1 == len(loader)):
                elapsed = time.perf_counter() - started
                done = (epoch - start_epoch) * updates_per_epoch + epoch_updates
                remaining = total_updates - epoch * updates_per_epoch - epoch_updates
                event("train", branch=args.branch, rank=rank, epoch=epoch+1, batch=i+1, batches=len(loader),
                    ce=float(loss.detach()), optimizer_step=epoch*updates_per_epoch+epoch_updates,
                    peak_allocated_gib=torch.cuda.max_memory_allocated(local)/1024**3,
                    rank_samples_per_second=processed_samples/elapsed, rank_input_tokens_per_second=processed_tokens/elapsed,
                    global_samples_processed=processed_samples*world, global_samples_per_second=processed_samples*world/elapsed,
                    elapsed_seconds=elapsed, optimizer_steps_total=total_updates,
                    remaining_train_seconds_estimate=elapsed/done*remaining if done >= 10 else None)
        bar.close()
        checkpoint = folder / f"epoch-{epoch+1}"
        captured = rng_state()
        if rank == 0:
            if checkpoint.exists():
                raise ValueError("Incomplete checkpoint preserved; choose a new work directory: " + str(checkpoint))
            checkpoint.mkdir(parents=True)
            model.save_pretrained(str(checkpoint / "adapter"), safe_serialization=True)
            torch.save({"optimizer": optimizer.state_dict(), "scheduler": scheduler.state_dict(),
                "completed_epochs": epoch+1}, checkpoint / "training.pt")
        barrier()
        torch.save(captured, checkpoint / f"rng_rank{rank}.pt")
        barrier()
        if rank == 0:
            save_proof(checkpoint, checkpoint_files(world), epoch=epoch+1,
                world_size=world, contract_sha256=sha(folder / "contract.json"))
        barrier()
        restore_rng(captured)
    if rank == 0 and stop_epoch == config["epochs"]:
        complete_epochs(folder, sha(folder / "contract.json"), world)
        save_proof(folder, ["contract.json", "trainable.json"], epochs=config["epochs"], world_size=world)
    barrier()
    event("training_complete" if stop_epoch == config["epochs"] else "training_epoch_saved",
          branch=args.branch, epoch=stop_epoch, rank=rank)


def prediction_part(path, row, protocol_hash):
    value = read(path)
    if (value.get("id") != row["id"] or value.get("protocol_sha256") != protocol_hash
            or value.get("input_sha256") != digest(generation_row(row))):
        raise ValueError("Prediction protocol/sample changed: " + str(path))
    payload = {k: v for k, v in value.items() if k != "payload_sha256"}
    if digest(payload) != value.get("payload_sha256"):
        raise ValueError("Prediction payload changed: " + str(path))
    return value



def evaluate(args):
    import torch
    from report import EVALUATION_FILES, export_predictions, score
    split = args.split
    if split == "test" and args.branch not in SCOPES[args.scope]:
        raise ValueError("The requested test branch is not part of the selected scope")
    config, dataset, model_path, work, inputs = (prepare_test(args) if split == "test" else prepare(args))
    world = world_size(config)
    rank, local = distributed_setup(config)
    if split == "test":
        from checkpoints import require_best
        selection = require_best(config, work, args.scope)
        epoch = selection["branches"][args.branch]["epoch"]
        checkpoint = work / "best" / args.branch
        output = work / "test" / args.branch
        measurements = read(work / "test_preflight.json")["measurements"]
    else:
        epoch = args.epoch
        if not 1 <= epoch <= config["epochs"]:
            raise ValueError("Invalid checkpoint epoch")
        branch = work / args.branch
        checkpoint = branch / f"epoch-{epoch}"
        proof = verify_proof(checkpoint, checkpoint_files(world))
        if (read(branch / "contract.json") != contract_for(config, work, args.branch)
                or proof["contract_sha256"] != sha(branch / "contract.json") or proof["world_size"] != world
                or proof["epoch"] != epoch):
            raise ValueError("Checkpoint contract changed")
        output = work / "validation" / args.branch / f"epoch-{epoch}"
        measurements = read(work / "preflight.json")["measurements"]
    protocol = {"run_protocol_sha256": sha(work / "protocol.json"), "checkpoint_sha256": sha(checkpoint / "complete.json"),
        "branch": args.branch, "epoch": epoch, "split": split, "do_sample": False, "num_beams": 1,
        "max_new_tokens": config["max_new_tokens"], "gold_used_in_generation": False, "world_size": world,
        "inference_batch_size": config["inference_batch_size"], "padding_side": "left",
        "length_grouping": config["length_grouping"]}
    if split == "test":
        protocol.update(best_branch_selection_sha256=sha(checkpoint / "selection.json"),
                        test_inputs_sha256=sha(work / "test_inputs.json"))
    if rank == 0:
        freeze(output / "protocol.json", protocol)
        event("evaluation_start", split=split, branch=args.branch, epoch=epoch,
              total=len(inputs[split]), checkpoint=str(checkpoint))
    barrier()
    if read(output / "protocol.json") != protocol:
        raise ValueError("Evaluation protocol changed")
    protocol_hash = sha(output / "protocol.json")
    pending = []
    for row in rank_shard(inputs[split], rank, world):
        path = output / "parts" / (row["id"] + ".json")
        if path.exists():
            prediction_part(path, row, protocol_hash)
        else:
            pending.append(generation_row(row))
    with PredictionProgress(output / "parts", [r["id"] for r in inputs[split]],
            f"{split} {args.branch} epoch {epoch}", enabled=rank == 0):
        if pending:
            model, _ = build_model(config, model_path, args.branch, local, checkpoint / "adapter")
            from peft.utils.save_and_load import load_peft_weights
            verify_adapter_state(model, load_peft_weights(str(checkpoint / "adapter"), device="cpu"))
            model.eval()
            processor = processor_for(config, model_path, targets=False)
            generation = generation_config(model, processor, config["max_new_tokens"])
            batches = inference_batches(pending, measurements, config["inference_batch_size"], config["length_grouping"])
            with torch.inference_mode(), torch.autocast("cuda", dtype=torch.bfloat16):
                for values in batches:
                    batch = move(encode(config, processor, dataset, values, targets=False), local)
                    generated = model.generate(**batch, generation_config=generation, synced_gpus=False)
                    tokens = generated[:, batch["input_ids"].shape[1]:]
                    texts = processor.batch_decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
                    lengths = generation_lengths(tokens, generation.eos_token_id, config["max_new_tokens"])
                    for row, text, (length, limited) in zip(values, texts, lengths):
                        value = {"id": row["id"], "input_sha256": digest(row), "protocol_sha256": protocol_hash,
                            "text": text, "output_tokens": length, "hit_token_limit": limited}
                        freeze(output / "parts" / (row["id"] + ".json"), {**value, "payload_sha256": digest(value)})
        # Keep rank 0's observer alive while other ranks finish their shards.
        barrier()
    if rank == 0:
        predictions = [prediction_part(output / "parts" / (r["id"] + ".json"), r, protocol_hash) for r in inputs[split]]
        event("scoring_start", split=split, branch=args.branch, count=len(predictions))
        references = inputs[split]
        if config["dataset_name"] == "SGDP" and split == "test":
            from inputs import sgdp_test_references
            references = sgdp_test_references(config, dataset)
        scores = score(predictions, references)
        freeze(output / "scores.json", scores)
        export_predictions(output / "predictions.jsonl", predictions)
        save_proof(output, EVALUATION_FILES, count=len(predictions),
            parts_sha256={r["id"]: sha(output / "parts" / (r["id"] + ".json")) for r in inputs[split]})
        event(split + "_complete", branch=args.branch, epoch=epoch, exact=scores["summary"]["exact_rate"])
    barrier()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("command", choices=("config-info", "check", "test-check", "gpu-check", "smoke",
                                            "train", "evaluate", "validation-report", "select-best", "report"))
    parser.add_argument("--branch", choices=BRANCHES, default="AB")
    parser.add_argument("--scope", choices=tuple(SCOPES), default="all")
    parser.add_argument("--split", choices=("validation", "test"), default="validation")
    parser.add_argument("--epoch", type=int, default=1)
    parser.add_argument("--until-epoch", type=int)
    parser.add_argument("--repo", default=str(ROOT))
    parser.add_argument("--model-hub", default=str(ROOT / "model/hub"))
    parser.add_argument("--work", default=str(ROOT / "outputs/run"))
    parser.add_argument("--config", default=str(ROOT / "configs/solidgeocdl.json"))
    args = parser.parse_args()
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1")
    if args.command == "config-info":
        from common import verify_package
        from branches import adapter_counts
        config, dataset, model, work = paths(args)
        event("experiment_settings", config=config, dataset=str(dataset), model=str(model), work=str(work),
              adapter_parameters=adapter_counts(config), package_sha256=verify_package(),
              total_updates_all_branches=budget(config)["total_updates_per_branch"] * len(BRANCHES), **budget(config))
    elif args.command == "check":
        prepare(args, full_check=True)
    elif args.command == "test-check":
        prepare_test(args, full_check=True)
    elif args.command == "gpu-check":
        config, *_ = paths(args)
        check_gpu_memory(config)
    elif args.command in ("validation-report", "select-best", "report"):
        from checkpoints import select_best
        from report import final_report, validation_report
        config, _, _, work, _ = prepare(args)
        result = {"validation-report": validation_report, "select-best": select_best,
                  "report": final_report}[args.command](config, work, args.scope)
        event(args.command + "_complete", work=str(work), status=result.get("status", "BEST_SELECTED"))
    else:
        import torch
        try:
            {"smoke": smoke, "train": train, "evaluate": evaluate}[args.command](args)
        finally:
            if torch.distributed.is_initialized():
                torch.distributed.destroy_process_group()


if __name__ == "__main__":
    main()

"""Parse geometry images and score predictions using the paper evaluation protocol."""
from __future__ import annotations

import argparse
import json
from pathlib import Path

from common import ROOT, freeze, freeze_text, read, rows, sha
from progress import progress


def load_config(dataset):
    return read(ROOT / "configs" / f"{dataset}.json")


def references_for(args, config):
    if args.references:
        values = rows(args.references)
        return [{"id": row["id"], "target_cdl": row.get("target_cdl", row.get("cdl"))} for row in values]
    dataset = args.data_dir or ROOT / config["dataset"]
    if config["dataset_name"] == "SGDP":
        if args.split == "test":
            from inputs import sgdp_test_references
            return sgdp_test_references(config, dataset)
        path = dataset / f"prepared/{args.split}.jsonl"
        key = f"prepared/{args.split}.jsonl"
    else:
        key = f"exports/{args.split}.parser.jsonl"
        path = dataset / key
    if sha(path) != config["dataset_hashes"][key]:
        raise ValueError("Reference export differs from the fixed data release")
    return rows(path)


def score(args, config):
    from report import score as score_predictions, flat_metrics
    report = score_predictions(rows(args.predictions), references_for(args, config))
    if args.output:
        freeze(args.output, report)
    for name, value in flat_metrics(report["summary"]).items():
        print(f"{name}: {value:.2%}")


def generation_inputs(args, config):
    prompt_name = "sgdp_parse.txt" if args.dataset == "sgdp" else "parse.txt"
    instruction = (ROOT / "prompts" / prompt_name).read_text(encoding="utf-8").rstrip("\n")
    if args.image:
        image = args.image.resolve()
        if not image.is_file():
            raise FileNotFoundError(image)
        return image.parent, [{"id": image.stem, "image_path": image.name, "instruction": instruction}]
    data_dir = (args.data_dir or ROOT / config["dataset"]).resolve()
    from inputs import generation_row, select_inputs
    selected, _ = select_inputs(config, data_dir, splits=(args.split,), show_progress=True, test_authorized=True)
    return data_dir, [generation_row(row) for row in selected[args.split]]


def load_parser(args, config):
    import torch
    from runtime import build_model, environment, seed_all
    from inputs import processor_for
    from experiment import verify_adapter_state
    from performance import generation_config

    environment(config)
    if not torch.cuda.is_available() or not torch.cuda.is_bf16_supported():
        raise RuntimeError("A CUDA GPU with BF16 support is required")
    model_path = args.model_path or ROOT / "model/hub/models--Qwen--Qwen3.5-2B/snapshots" / config["revision"]
    seed_all(config["seed"])
    if args.base_only:
        from transformers import Qwen3_5ForConditionalGeneration
        model = Qwen3_5ForConditionalGeneration.from_pretrained(str(model_path), local_files_only=True,
            trust_remote_code=False, dtype=torch.bfloat16, attn_implementation="sdpa").to("cuda:0")
    else:
        adapter = args.adapter.resolve()
        metadata = adapter / "lafi_config.json"
        if metadata.exists():
            info = read(metadata)
            if sha(adapter / "adapter_model.safetensors") != info["adapter_sha256"]:
                raise ValueError("Adapter weight hash differs")
            if info["base_model_revision"] != config["revision"]:
                raise ValueError("Adapter base model revision differs")
        model, _ = build_model(config, model_path, args.branch, 0, adapter_path=adapter, inference_only=True)
        from peft.utils.save_and_load import load_peft_weights
        verify_adapter_state(model, load_peft_weights(str(adapter), device="cpu"))
    model.eval()
    processor = processor_for(config, model_path, targets=False)
    return model, processor, generation_config(model, processor, config["max_new_tokens"])


def predict_rows(args, config, data_dir, values):
    import torch
    from inputs import encode
    from runtime import move

    if args.batch_size < 1:
        raise ValueError("Batch size must be positive")
    model, processor, generation = load_parser(args, config)
    predictions = []
    with progress(total=len(values), desc="Parse images") as bar:
        with torch.inference_mode(), torch.autocast("cuda", dtype=torch.bfloat16):
            for start in range(0, len(values), args.batch_size):
                batch_rows = values[start:start + args.batch_size]
                batch = move(encode(config, processor, data_dir, batch_rows, targets=False), 0)
                generated = model.generate(**batch, generation_config=generation)
                tokens = generated[:, batch["input_ids"].shape[1]:]
                texts = processor.batch_decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)
                predictions.extend({"id": row["id"], "text": text} for row, text in zip(batch_rows, texts))
                bar.update(len(batch_rows))
    return predictions


def predict(args, config):
    data_dir, values = generation_inputs(args, config)
    predictions = predict_rows(args, config, data_dir, values)
    if args.output:
        freeze_text(args.output, "".join(json.dumps(row, ensure_ascii=False) + "\n" for row in predictions))
    else:
        for row in predictions:
            print(json.dumps(row, ensure_ascii=False))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("predict", "score"))
    parser.add_argument("--dataset", choices=("solidgeocdl", "sgdp"), default="solidgeocdl")
    parser.add_argument("--data-dir", type=Path)
    parser.add_argument("--split", choices=("validation", "test"), default="test")
    parser.add_argument("--image", type=Path, help="Predict a single image")
    parser.add_argument("--adapter", type=Path, default=ROOT / "checkpoints/LAFI-Geo")
    parser.add_argument("--branch", choices=("0", "A", "B", "AB"), default="AB")
    parser.add_argument("--base-only", action="store_true", help="Evaluate the pretrained base model")
    parser.add_argument("--model-path", type=Path)
    parser.add_argument("--batch-size", type=int, default=8)
    parser.add_argument("--variant", choices=tuple(read(ROOT / "configs/ablations.json")), default="default")
    parser.add_argument("--predictions", type=Path)
    parser.add_argument("--references", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.command == "score" and args.predictions is None:
        parser.error("score requires --predictions")
    config = load_config(args.dataset)
    config.update(read(ROOT / "configs/ablations.json")[args.variant])
    {"predict": predict, "score": score}[args.command](args, config)


if __name__ == "__main__":
    main()

"""Benchmark local and API vision-language models with the fixed parsing demonstrations."""
from __future__ import annotations

import argparse
import base64
import json
import os
from pathlib import Path

from common import ROOT, freeze_text, read, rows, safe_image, sha
from inputs import select_inputs
from progress import progress


def benchmark_inputs(args, config):
    dataset = args.data_dir.resolve()
    parser_config = read(ROOT / "configs/solidgeocdl.json")
    selected, _ = select_inputs(parser_config, dataset, splits=(args.split,), show_progress=True, test_authorized=True)
    train_export = dataset / "exports/train.parser.jsonl"
    if sha(train_export) != parser_config["dataset_hashes"]["exports/train.parser.jsonl"]:
        raise ValueError("The fixed training export changed")
    training = {row["id"]: row for row in rows(train_export)}
    shots = args.shots if args.shots is not None else config["shots"]
    demos = [training[identifier] for identifier in read(ROOT / "configs/benchmark.json")["demonstrations"][:shots]]
    prompt = (ROOT / "prompts/benchmark.txt").read_text(encoding="utf-8")
    queries = [{"id": row["id"], "image_path": row["image_path"]} for row in selected[args.split]]
    return dataset, prompt, demos, queries


def image_data(root, row):
    return base64.b64encode(safe_image(root, row["image_path"]).read_bytes()).decode("ascii")


def turns(root, demos, query, style):
    values = []
    for row in [*demos, query]:
        data = image_data(root, row)
        if style == "anthropic_messages":
            content = [{"type": "image", "source": {"type": "base64", "media_type": "image/png", "data": data}},
                       {"type": "text", "text": "Parse the supplied image."}]
        elif style == "responses":
            content = [{"type": "input_image", "image_url": "data:image/png;base64," + data},
                       {"type": "input_text", "text": "Parse the supplied image."}]
        else:
            content = [{"type": "image_url", "image_url": {"url": "data:image/png;base64," + data}},
                       {"type": "text", "text": "Parse the supplied image."}]
        values.append({"role": "user", "content": content})
        if row is not query:
            answer = json.dumps(row["target_cdl"], ensure_ascii=False, separators=(",", ":"))
            values.append({"role": "assistant", "content": answer})
    return values


def api_prediction(args, config, root, prompt, demos, query):
    import requests

    style = config["backend"]
    key = os.environ["LAFI_API_KEY"]
    body = {"model": config["model"], **config.get("request_options", {})}
    messages = turns(root, demos, query, style)
    headers = {"Authorization": "Bearer " + key, "Content-Type": "application/json"}
    if style == "anthropic_messages":
        headers = {"x-api-key": key, "anthropic-version": "2023-06-01", "Content-Type": "application/json"}
        body.update(system=prompt, messages=messages, max_tokens=config["max_tokens"])
    elif style == "responses":
        body.update(instructions=prompt, input=messages, max_output_tokens=config["max_tokens"])
    else:
        if config.get("assistant_reasoning_content"):
            for message in messages:
                if message["role"] == "assistant":
                    message["reasoning_content"] = ""
        body.update(messages=[{"role": "system", "content": prompt}, *messages])
        body["max_completion_tokens" if config.get("stream") else "max_tokens"] = config["max_tokens"]
        if config.get("stream"):
            body["stream"] = True
    with requests.post(args.api_url, headers=headers, json=body, timeout=600, stream=bool(config.get("stream"))) as response:
        response.raise_for_status()
        if config.get("stream"):
            chunks = []
            for line in response.iter_lines(decode_unicode=True):
                if line and line.startswith("data: ") and line[6:] != "[DONE]":
                    choices = json.loads(line[6:]).get("choices", [])
                    for choice in choices:
                        chunks.append(choice.get("delta", {}).get("content") or "")
            return "".join(chunks)
        result = response.json()
    if style == "anthropic_messages":
        return "".join(part["text"] for part in result["content"] if part["type"] == "text")
    if style == "responses":
        return "".join(part["text"] for item in result["output"] for part in item.get("content", []) if part["type"] == "output_text")
    return result["choices"][0]["message"]["content"]


def local_predictions(args, config, root, prompt, demos, queries):
    import torch
    from PIL import Image
    from transformers import AutoProcessor, Qwen3_5ForConditionalGeneration, Gemma4ForConditionalGeneration, GenerationConfig
    from runtime import seed_all

    seed_all(config["seed"])
    model_path = args.model_path or ROOT / "model/hub" / ("models--" + config["model"].replace("/", "--")) / "snapshots" / config["revision"]
    is_qwen = config["model"].startswith("Qwen/")
    images_config = config["image_processing"]
    processor = AutoProcessor.from_pretrained(str(model_path), local_files_only=True, trust_remote_code=False,
        **({"min_pixels": images_config["min_pixels"], "max_pixels": images_config["max_pixels"]} if is_qwen else {}))
    if processor.tokenizer.pad_token_id is None:
        processor.tokenizer.pad_token = processor.tokenizer.eos_token
    processor.tokenizer.padding_side = "left"
    model_cls = Qwen3_5ForConditionalGeneration if is_qwen else Gemma4ForConditionalGeneration
    model = model_cls.from_pretrained(str(model_path), local_files_only=True, trust_remote_code=False,
        dtype=torch.bfloat16, attn_implementation="sdpa").to("cuda:0").eval()
    generation = GenerationConfig(bos_token_id=model.generation_config.bos_token_id, eos_token_id=model.generation_config.eos_token_id,
        pad_token_id=processor.tokenizer.pad_token_id, max_new_tokens=config["max_tokens"], do_sample=False, num_beams=1,
        repetition_penalty=1.0, use_cache=True)
    with progress(total=len(queries), desc="Benchmark local model") as bar, torch.inference_mode():
        for query in queries:
            messages = [{"role": "system", "content": [{"type": "text", "text": prompt}]}]
            images = []
            try:
                for row in [*demos, query]:
                    with Image.open(safe_image(root, row["image_path"])) as source:
                        images.append(source.convert("RGB"))
                    messages.append({"role": "user", "content": [{"type": "image"}, {"type": "text", "text": "Parse the supplied image."}]})
                    if row is not query:
                        messages.append({"role": "assistant", "content": [{"type": "text", "text": json.dumps(row["target_cdl"], ensure_ascii=False, separators=(",", ":"))}]})
                text = processor.apply_chat_template(messages, tokenize=False, add_generation_prompt=True, enable_thinking=False)
                encoded = processor(text=[text], images=images, return_tensors="pt", truncation=False).to("cuda:0")
                tokens = model.generate(**encoded, generation_config=generation)[:, encoded["input_ids"].shape[1]:]
                yield {"id": query["id"], "text": processor.batch_decode(tokens, skip_special_tokens=True, clean_up_tokenization_spaces=False)[0]}
            finally:
                for image in images:
                    image.close()
            bar.update(1)


def main():
    models = read(ROOT / "configs/benchmark.json")["models"]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", choices=tuple(models), required=True)
    parser.add_argument("--data-dir", type=Path, default=ROOT / "data/SolidGeoCDL")
    parser.add_argument("--split", choices=("validation", "test"), default="test")
    parser.add_argument("--shots", type=int, choices=(0, 1, 3))
    parser.add_argument("--api-url", default=os.environ.get("LAFI_API_URL"), help="Complete provider inference endpoint")
    parser.add_argument("--model-path", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    config = models[args.model]
    if args.output.exists():
        parser.error("Choose a new predictions output file")
    if config["backend"] != "local" and (not args.api_url or not os.environ.get("LAFI_API_KEY")):
        parser.error("API evaluation requires LAFI_API_KEY and the provider endpoint")
    root, prompt, demos, queries = benchmark_inputs(args, config)
    if config["backend"] == "local":
        predictions = list(local_predictions(args, config, root, prompt, demos, queries))
    else:
        predictions = []
        with progress(total=len(queries), desc="Benchmark API model") as bar:
            for query in queries:
                predictions.append({"id": query["id"], "text": api_prediction(args, config, root, prompt, demos, query)})
                bar.update(1)
    freeze_text(args.output, "".join(json.dumps(row, ensure_ascii=False) + "\n" for row in predictions))


if __name__ == "__main__":
    main()

"""Matched training batches and generation helpers for the full experiment."""
from __future__ import annotations

import argparse
from contextlib import nullcontext
import math
from pathlib import Path
import random
import time

from common import digest, event, freeze, read, sha, verify_package, world_size


class LengthBatchSampler:
    """Shuffle length windows, form global batches, then shard without padding."""

    def __init__(self, lengths, batch_size, world, rank, seed, grouped=True):
        if len(lengths) % world or rank not in range(world) or batch_size < 1:
            raise ValueError("Uneven rank population or invalid batch/rank")
        self.lengths, self.batch_size, self.world, self.rank = lengths, batch_size, world, rank
        self.seed, self.grouped, self.epoch = seed, grouped, 0

    def set_epoch(self, epoch):
        self.epoch = epoch

    def __len__(self):
        return math.ceil(len(self.lengths) / (self.world * self.batch_size))

    def __iter__(self):
        rng = random.Random(self.seed + self.epoch)
        indices = list(range(len(self.lengths)))
        rng.shuffle(indices)
        size = self.world * self.batch_size
        window = size * 32
        batches = []
        for start in range(0, len(indices), window):
            chunk = indices[start:start + window]
            if self.grouped:
                chunk.sort(key=lambda i: self.lengths[i], reverse=True)
            batches.extend(chunk[i:i + size] for i in range(0, len(chunk), size))
        tail = batches.pop() if batches and len(batches[-1]) < size else None
        rng.shuffle(batches)
        if tail is not None:
            batches.append(tail)
        for batch in batches:
            yield batch[self.rank::self.world]


def accumulation_step(index, batches, accumulation):
    start = (index // accumulation) * accumulation
    count = min(accumulation, batches - start)
    return index + 1 == start + count, count


def budget(config):
    micro = math.ceil(config["train_count"] / (world_size(config) * config["batch_size"]))
    updates = math.ceil(micro / config["gradient_accumulation"])
    return {"per_gpu_batch": config["batch_size"], "gradient_accumulation": config["gradient_accumulation"],
        "effective_batch": world_size(config) * config["batch_size"] * config["gradient_accumulation"],
        "microbatches_per_epoch": micro, "updates_per_epoch": updates,
        "total_updates_per_branch": updates * config["epochs"],
        "samples_per_branch": config["train_count"] * config["epochs"],
        "partial_final_batch_kept": True}


def training_loader(config, rows, measurements, model_path, dataset, rank, epoch=0):
    import torch
    from torch.utils.data import DataLoader
    from inputs import EncodeCollator
    lengths = {r["id"]: r["tokens"] for r in measurements}
    sampler = LengthBatchSampler([lengths[r["id"]] for r in rows], config["batch_size"],
        world_size(config), rank, config["seed"], config["length_grouping"])
    sampler.set_epoch(epoch)
    workers = config["dataloader_workers"]
    options = dict(num_workers=workers, pin_memory=True)
    if workers:
        options.update(multiprocessing_context="spawn", persistent_workers=True,
                       prefetch_factor=config["prefetch_factor"])
    loader = DataLoader(rows, batch_sampler=sampler, collate_fn=EncodeCollator(config, model_path, dataset),
        generator=torch.Generator().manual_seed(config["seed"] + rank), **options)
    return sampler, loader


def inference_batches(rows, measurements, size, grouped=True):
    lengths = {r["id"]: r["prompt_tokens"] for r in measurements}
    ordered = sorted(rows, key=lambda r: (-lengths[r["id"]], r["id"])) if grouped else list(rows)
    return [ordered[i:i + size] for i in range(0, len(ordered), size)]


def generation_lengths(tokens, eos_token_id, limit):
    """Count through first EOS, ignoring the padding added after a row finished."""
    eos = set(eos_token_id if isinstance(eos_token_id, (tuple, list)) else [eos_token_id])
    result = []
    for row in tokens.tolist():
        end = next((i + 1 for i, token in enumerate(row) if token in eos), len(row))
        ended = bool(end and row[end - 1] in eos)
        result.append((end, end >= limit and not ended))
    return result




def generation_config(model, processor, count, force_length=False):
    from transformers import GenerationConfig
    generation = GenerationConfig.from_model_config(model.get_base_model().config)
    generation.do_sample, generation.num_beams = False, 1
    generation.max_new_tokens, generation.repetition_penalty = count, 1.0
    generation.use_cache = True
    generation.pad_token_id = processor.tokenizer.pad_token_id
    if force_length:
        generation.min_new_tokens = count
    return generation

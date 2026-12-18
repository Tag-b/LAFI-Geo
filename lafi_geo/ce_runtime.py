"""Opt-in loss execution for Qwen3.5 Corrector, preserving frozen source files.

The backbone sees the complete sequence. Only supervised next-token positions
reach the frozen vocabulary projection, in checkpointed chunks. This computes
the same masked causal cross entropy without retaining full-sequence logits.
"""
from __future__ import annotations

import functools
import hashlib
import inspect
import json
from pathlib import Path
import time
import traceback
import types

VERSION = "qwen35_corrector_chunked_head_v1"


def chunked_causal_loss(hidden, labels, lm_head, *, chunk_tokens=64,
                        num_items_in_batch=None, shift_labels=None, ignore_index=-100):
    import torch
    from torch.nn import functional as F
    from torch.utils.checkpoint import checkpoint

    if type(chunk_tokens) is not int or chunk_tokens <= 0:
        raise ValueError("chunk_tokens must be a positive integer")
    if hidden.ndim != 3 or labels.shape != hidden.shape[:2]:
        raise ValueError("hidden states and labels have incompatible shapes")
    if shift_labels is None:
        shift_labels = F.pad(labels, (0, 1), value=ignore_index)[..., 1:]
    if shift_labels.shape != labels.shape:
        raise ValueError("shift_labels must match labels")
    indices = (shift_labels.reshape(-1) != ignore_index).nonzero(as_tuple=True)[0]
    if indices.numel() == 0:
        raise ValueError("Corrector batch contains no supervised next-token targets")
    selected = hidden.reshape(-1, hidden.shape[-1]).index_select(0, indices.to(hidden.device))
    targets = shift_labels.reshape(-1).index_select(0, indices).to(hidden.device)

    def project_and_loss(states, target):
        logits = lm_head(states).float()
        return F.cross_entropy(logits, target, reduction="sum")

    total = None
    for start in range(0, selected.shape[0], chunk_tokens):
        states, target = selected[start:start + chunk_tokens], targets[start:start + chunk_tokens]
        if torch.is_grad_enabled() and states.requires_grad:
            part = checkpoint(project_and_loss, states, target, use_reentrant=False)
        else:
            part = project_and_loss(states, target)
        total = part if total is None else total + part
    divisor = targets.numel() if num_items_in_batch is None else num_items_in_batch
    if torch.is_tensor(divisor):
        divisor = divisor.to(total.device)
    if float(divisor) <= 0:
        raise ValueError("causal loss divisor must be positive")
    return total / divisor


def patch_corrector_model(model, *, chunk_tokens=64):
    import torch
    from transformers.modeling_outputs import CausalLMOutputWithPast

    base = model.get_base_model() if hasattr(model, "get_base_model") else model
    if getattr(base.config, "model_type", None) != "qwen3_5":
        raise ValueError("low-VRAM Corrector requires the registered Qwen3.5 model")
    if not hasattr(base, "model") or not isinstance(getattr(base, "lm_head", None), torch.nn.Linear):
        raise ValueError("unsupported Qwen3.5 backbone or vocabulary projection")
    if any(p.requires_grad for p in base.lm_head.parameters()):
        raise ValueError("low-VRAM Corrector expects the locked frozen lm_head")
    if hasattr(base, "_corrector_low_vram_version"):
        raise ValueError("Corrector low-VRAM execution is already installed on this model")
    original = base.forward
    signature = inspect.signature(original)
    loss_name = getattr(getattr(base, "loss_function", None), "__name__", None)
    if loss_name != "ForCausalLMLoss":
        raise ValueError(f"unsupported Qwen3.5 loss function: {loss_name}")

    @functools.wraps(original.__func__)
    def forward(this, *args, **kwargs):
        bound = dict(signature.bind_partial(*args, **kwargs).arguments)
        for name, parameter in signature.parameters.items():
            if parameter.kind == inspect.Parameter.VAR_KEYWORD:
                bound.update(bound.pop(name, {}))
        labels = bound.pop("labels", None)
        if labels is None:
            return original(*args, **kwargs)
        keep = bound.pop("logits_to_keep", 0)
        if not isinstance(keep, int) or keep != 0:
            raise ValueError("training logits_to_keep overrides are unsupported")
        loss_options = {k: bound.pop(k) for k in ("num_items_in_batch", "shift_labels", "ignore_index") if k in bound}
        return_dict = bound.pop("return_dict", True)
        bound.update(use_cache=False, return_dict=True)
        phase = "backbone"
        try:
            outputs = this.model(**bound)
            hidden = outputs.last_hidden_state
            phase = "chunked_lm_head_and_loss"
            loss = chunked_causal_loss(hidden, labels, this.lm_head, chunk_tokens=chunk_tokens, **loss_options)
        except torch.cuda.OutOfMemoryError:
            info = {"event": "corrector_cuda_oom", "phase": phase,
                    "batch_size": int(labels.shape[0]), "sequence_tokens": int(labels.shape[1]),
                    "supervised_tokens": int((labels[..., 1:] != -100).sum().item()),
                    "loss_chunk_tokens": chunk_tokens}
            print(json.dumps(info), flush=True)
            traceback.print_exc()
            raise
        return (loss,) if return_dict is False else CausalLMOutputWithPast(loss=loss)

    base.forward = types.MethodType(forward, base)
    base._corrector_low_vram_version = VERSION
    return base


def install_trainer_hook(*, chunk_tokens=64):
    """Called only by the dedicated Corrector training Python entry point."""
    import transformers

    original_trainer = transformers.Trainer
    if getattr(original_trainer, "_corrector_low_vram_version", None):
        raise ValueError("Corrector low-VRAM Trainer is already enabled")

    class LowVRAMCorrectorTrainer(original_trainer):
        _corrector_low_vram_version = VERSION

        @functools.wraps(original_trainer.__init__)
        def __init__(self, *args, **kwargs):
            model = kwargs.get("model") if "model" in kwargs else args[0]
            training_args = kwargs.get("args") if "args" in kwargs else args[1]
            if training_args.per_device_train_batch_size != 1:
                raise ValueError("3090 low-VRAM entry requires training batch=1")
            if getattr(training_args, "label_smoothing_factor", 0) != 0 or kwargs.get("compute_metrics") is not None:
                raise ValueError("low-VRAM Corrector supports the existing loss-only validation")
            patch_corrector_model(model, chunk_tokens=chunk_tokens)
            training_args.prediction_loss_only = True
            super().__init__(*args, **kwargs)
            print(f"Corrector low-VRAM enabled: {VERSION}; supervised-token head chunks={chunk_tokens}", flush=True)

        def train(self, *args, **kwargs):
            from . import experiment6, template_corruption, qwen35_scg
            record = {"version": VERSION, "loss_chunk_tokens": chunk_tokens,
                      "resume_from_checkpoint": str(kwargs.get("resume_from_checkpoint") or "none"),
                      "source_sha256": {Path(m.__file__).name: hashlib.sha256(Path(m.__file__).read_bytes()).hexdigest()
                                        for m in (experiment6, template_corruption, qwen35_scg)},
                      "execution_sha256": hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                      "full_context_retained": True, "original_training_contract_preserved": True,
                      "loss_reduction_note": "same objective; chunked floating-point reduction may differ in final bits"}
            folder = Path(self.args.output_dir) / "low_vram_runtime"
            folder.mkdir(parents=True, exist_ok=True)
            path = folder / f"run_{time.time_ns()}.json"
            path.write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")
            try:
                result = super().train(*args, **kwargs)
            except Exception:
                traceback.print_exc()
                raise
            return result

    # experiment6 imports Trainer lazily inside train_experiment6_corrector.
    # This replacement exists only in the explicitly selected Python process.
    transformers.Trainer = LowVRAMCorrectorTrainer
    return LowVRAMCorrectorTrainer

"""LSConv post-merger adapter A (configurable kernel/bottleneck) and shared PEFT integration."""
from __future__ import annotations

import inspect
import torch
from torch import nn


class LocalSpatialAdapter(nn.Module):
    def __init__(self, hidden_size=2048, bottleneck=128, merge_size=2,
                 large_kernel=7, small_kernel=3):
        super().__init__()
        self.hidden_size, self.merge_size = hidden_size, merge_size
        self.bottleneck = bottleneck
        self.large_kernel = large_kernel
        self.small_kernel = small_kernel
        self.norm = nn.LayerNorm(hidden_size)
        self.down = nn.Linear(hidden_size, bottleneck)
        self.act = nn.GELU()
        from lsconv import LSConvolution
        self.depthwise = LSConvolution(
            bottleneck, large_kernel=large_kernel, small_kernel=small_kernel
        )
        self.up = nn.Linear(bottleneck, hidden_size)
        nn.init.zeros_(self.up.weight)
        nn.init.zeros_(self.up.bias)

    def image_shapes(self, hidden, grid_thw):
        return merged_image_shapes(hidden, grid_thw, self.hidden_size, self.merge_size)

    def forward(self, hidden, grid_thw):
        shapes = self.image_shapes(hidden, grid_thw)
        reduced = self.act(self.down(self.norm(hidden)))
        output, offset = [], 0
        for h, w in shapes:
            n = h * w
            image = reduced[offset:offset + n].reshape(h, w, -1).permute(2, 0, 1).unsqueeze(0)
            image = self.act(self.depthwise(image)).squeeze(0).permute(1, 2, 0).reshape(n, -1)
            output.append(self.up(image))
            offset += n
        return hidden + torch.cat(output).to(hidden.dtype)


def merged_image_shapes(hidden, grid_thw, hidden_size, merge_size):
    if hidden.ndim != 2 or hidden.shape[1] != hidden_size:
        raise ValueError(f"Wrong merged feature shape: {tuple(hidden.shape)}")
    if grid_thw is None or grid_thw.ndim != 2 or grid_thw.shape[1] != 3:
        raise ValueError("Expected grid_thw with shape [number_of_images, 3]")
    if grid_thw.dtype not in (torch.int32, torch.int64):
        raise ValueError("Image grids must contain integers")
    shapes = []
    for t, h, w in grid_thw.tolist():
        if t != 1 or min(h, w) <= 0 or h % merge_size or w % merge_size:
            raise ValueError("Requires still images and positive grids divisible by the merge size")
        shapes.append((h // merge_size, w // merge_size))
    if not shapes or sum(h * w for h, w in shapes) != hidden.shape[0]:
        raise ValueError("Merged token count differs from the image grids")
    return shapes


def unwrap(model):
    return model.get_base_model() if hasattr(model, "get_base_model") else model


def visual_of(model):
    return unwrap(model).model.visual


def install(model, bottleneck=128, expected_width=2048, large_kernel=7, small_kernel=3):
    base = unwrap(model)
    visual = visual_of(model)
    width = base.config.vision_config.out_hidden_size
    if base.config.model_type != "qwen3_5" or width != expected_width or base.config.text_config.hidden_size != width:
        raise ValueError("Wrong Qwen3.5 merged/text width for this experiment")
    if hasattr(visual, "local_spatial_adapter"):
        raise ValueError("Local adapter already installed")
    with torch.random.fork_rng(devices=[]):
        adapter = LocalSpatialAdapter(
            width, bottleneck, visual.spatial_merge_size,
            large_kernel=large_kernel, small_kernel=small_kernel,
        )
    visual.add_module("local_spatial_adapter", adapter.to(device=next(visual.parameters()).device))
    signature = inspect.signature(visual.forward)
    visual._spatial_calls = 0
    visual._spatial_enabled = True

    def after_visual(module, args, kwargs, output):
        if not module._spatial_enabled:
            return output
        grid = signature.bind_partial(*args, **kwargs).arguments.get("grid_thw")
        if not hasattr(output, "pooler_output") or not torch.is_tensor(output.pooler_output):
            raise TypeError("Pinned visual output must expose Tensor pooler_output")
        module._raw_pooler_output = output.pooler_output
        output.pooler_output = module.local_spatial_adapter(output.pooler_output, grid)
        module._spatial_calls += 1
        return output

    visual.register_forward_hook(after_visual, with_kwargs=True)
    return adapter


def trainable_report(model, local_enabled=True, ds_fgi_enabled=False):
    named = [(n, p) for n, p in model.named_parameters() if p.requires_grad]
    local = [(n, p) for n, p in named if ".local_spatial_adapter.modules_to_save." in n]
    ds_fgi = [(n, p) for n, p in named if ".ds_fgi_adapter.modules_to_save." in n]
    lora = [(n, p) for n, p in named if "lora_" in n and ".language_model." in n]
    if (not lora or bool(local) != local_enabled or bool(ds_fgi) != ds_fgi_enabled
            or len(local) + len(ds_fgi) + len(lora) != len(named)):
        raise RuntimeError("Unexpected trainable parameters or a frozen A/B adapter")
    return {
        "lora_parameters": sum(p.numel() for _, p in lora),
        "spatial_parameters": sum(p.numel() for _, p in local),
        "ds_fgi_parameters": sum(p.numel() for _, p in ds_fgi),
        "adapter_parameters": sum(p.numel() for _, p in local + ds_fgi),
        "trainable_names": [n for n, _ in named],
    }


def check_gradients(model, local_enabled=True, after_update=False):
    named = [(n, p) for n, p in model.named_parameters() if p.requires_grad]
    for name, parameter in named:
        if parameter.grad is None or not torch.isfinite(parameter.grad).all():
            raise RuntimeError("Missing/nonfinite trainable gradient: " + name)

    def nonzero(values, segment):
        return any(p.grad.count_nonzero().item() for n, p in values if segment in n)

    if not nonzero(named, "lora_"):
        raise RuntimeError("Language LoRA received only zero gradients")
    local = [(n, p) for n, p in named if ".local_spatial_adapter." in n]
    if local_enabled:
        if not visual_of(model)._spatial_calls or not nonzero(local, ".up."):
            raise RuntimeError("Local adapter was bypassed or received no up gradient")
        if after_update:
            for segment in (".down.", ".depthwise.lkp.", ".depthwise.output_norm."):
                if not nonzero(local, segment):
                    raise RuntimeError("No upstream local gradient: " + segment)
    ds_fgi = [(n, p) for n, p in named if ".ds_fgi_adapter." in n]
    if ds_fgi:
        if not visual_of(model)._ds_fgi_calls or not nonzero(ds_fgi, ".up."):
            raise RuntimeError("DS-FGI adapter was bypassed or received no output gradient")
        if after_update:
            for segment in (".projections.", ".gate."):
                if not nonzero(ds_fgi, segment):
                    raise RuntimeError("No upstream ds_fgi gradient: " + segment)


def lora_config(config, local_enabled=True, ds_fgi_enabled=False):
    import re
    from peft import LoraConfig, TaskType
    targets = r".*\.language_model\.(?:.*\.)?(?:" + "|".join(map(re.escape, config["lora_targets"])) + ")"
    saved = (["local_spatial_adapter"] if local_enabled else [])
    if ds_fgi_enabled:
        saved.append("ds_fgi_adapter")
    return LoraConfig(
        task_type=TaskType.CAUSAL_LM,
        bias="none",
        r=config["lora_rank"],
        lora_alpha=config["lora_alpha"],
        lora_dropout=config["lora_dropout"],
        target_modules=targets,
        modules_to_save=saved or None,
    )

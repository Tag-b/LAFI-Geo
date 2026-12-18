"""DeepStack Fine-Grained Shallow Visual Injection with configurable ablation modes."""
from __future__ import annotations

from dataclasses import dataclass
import inspect

import torch
from torch import nn

from spatial import merged_image_shapes, unwrap, visual_of

VALID_PACKINGS = ("lossless_2x2", "avgpool_2x2")


def ds_fgi_parameter_count(hidden_size=2048, bottleneck=64, vision_width=1024,
                           merge_size=2, level_count=2, packing="lossless_2x2"):
    if packing not in VALID_PACKINGS:
        raise ValueError(f"Unsupported DS-FGI packing mode: {packing}")
    in_width = vision_width * (merge_size**2 if packing == "lossless_2x2" else 1)
    level_proj = (
        2 * in_width                          # LayerNorm(in_width)
        + in_width * bottleneck + bottleneck  # Linear(in_width -> bottleneck)
        + bottleneck                          # BottleneckRMSNorm(bottleneck)
    )
    return (
        level_count * level_proj
        + 2 * hidden_size                         # query_norm(hidden_size)
        + hidden_size * bottleneck + bottleneck   # bounded channel gate
        + bottleneck * hidden_size + hidden_size  # zero-init up projection
    )


class BottleneckRMSNorm(nn.Module):
    def __init__(self, width, eps=1e-6):
        super().__init__()
        self.eps = eps
        self.weight = nn.Parameter(torch.ones(width))

    def forward(self, x):
        orig_dtype = x.dtype
        normed = x.float() * torch.rsqrt(x.float().pow(2).mean(dim=-1, keepdim=True) + self.eps)
        return (normed * self.weight.float()).to(orig_dtype)


class LevelProjection(nn.Module):
    def __init__(self, in_width, bottleneck):
        super().__init__()
        self.norm = nn.LayerNorm(in_width)
        self.down = nn.Linear(in_width, bottleneck)
        self.act = nn.GELU()
        self.rms_norm = BottleneckRMSNorm(bottleneck)

    def forward(self, aggregated):
        return self.rms_norm(self.act(self.down(self.norm(aggregated))))


class DSFGIAdapter(nn.Module):
    def __init__(self, hidden_size=2048, bottleneck=64, vision_width=1024,
                 merge_size=2, levels=(8, 16), inject_layers=(2, 4),
                 max_gate=0.5, packing="lossless_2x2"):
        super().__init__()
        if packing not in VALID_PACKINGS:
            raise ValueError(f"Unsupported DS-FGI packing mode: {packing}")
        self.hidden_size = hidden_size
        self.bottleneck = bottleneck
        self.vision_width = vision_width
        self.merge_size = merge_size
        self.levels = tuple(levels)
        self.inject_layers = tuple(inject_layers)
        self.max_gate = float(max_gate)
        self.packing = packing
        if (not self.levels or len(set(self.levels)) != len(self.levels)
                or any(type(k) is not int or k <= 0 for k in self.levels)):
            raise ValueError("Levels must be distinct positive one-based block indices")
        if (not self.inject_layers or len(set(self.inject_layers)) != len(self.inject_layers)
                or any(type(k) is not int or k < 0 for k in self.inject_layers)):
            raise ValueError("Inject layers must be distinct non-negative zero-based decoder indices")
        if not (0.0 < self.max_gate <= 1.0):
            raise ValueError("DS-FGI max_gate must be in (0, 1]")

        in_width = vision_width * (merge_size**2 if packing == "lossless_2x2" else 1)
        self.projections = nn.ModuleList([
            LevelProjection(in_width, bottleneck)
            for _ in self.levels
        ])
        self.query_norm = nn.LayerNorm(hidden_size)
        self.gate = nn.Linear(hidden_size, bottleneck)
        self.act = nn.GELU()
        self.up = nn.Linear(bottleneck, hidden_size)
        nn.init.normal_(self.gate.weight, std=0.02)
        nn.init.constant_(self.gate.bias, -2.0)
        nn.init.zeros_(self.up.weight)
        nn.init.zeros_(self.up.bias)

    def forward(self, hidden, features, grid_thw):
        merged_image_shapes(hidden, grid_thw, self.hidden_size, self.merge_size)
        if set(features) != set(self.levels):
            raise ValueError("Missing or stale intermediate visual levels")
        expected = (hidden.shape[0] * self.merge_size**2, self.vision_width)
        fused_bottleneck = None
        for level, projection in zip(self.levels, self.projections):
            raw = features[level]
            if not torch.is_tensor(raw) or tuple(raw.shape) != expected:
                raise ValueError(f"Wrong level-{level} patch shape; expected {expected}")
            if self.packing == "lossless_2x2":
                aggregated = raw.detach().reshape(hidden.shape[0], -1).to(hidden.dtype)
            else:
                aggregated = (
                    raw.detach()
                    .float()
                    .reshape(hidden.shape[0], self.merge_size**2, self.vision_width)
                    .mean(dim=1)
                    .to(hidden.dtype)
                )
            projected = projection(aggregated)
            fused_bottleneck = projected if fused_bottleneck is None else (fused_bottleneck + projected)
        channel_gate = self.max_gate * torch.sigmoid(self.gate(self.query_norm(hidden)))
        delta = self.up(self.act(fused_bottleneck) * channel_gate.to(fused_bottleneck.dtype))
        return delta.to(hidden.dtype)


@dataclass
class DSFGIContext:
    vis_mask: torch.Tensor | None = None
    delta: torch.Tensor | None = None
    active_prefill: bool = False
    visual_calls: int = 0
    inject_calls: int = 0
    enabled: bool = True

    def clear(self):
        self.vis_mask = None
        self.delta = None
        self.active_prefill = False


def install_ds_fgi(model, bottleneck=64, levels=(8, 16), inject_layers=(2, 4),
                   max_gate=0.5, packing="lossless_2x2", expected_width=2048):
    base = unwrap(model)
    core = base.model
    visual = visual_of(model)
    language = core.language_model
    config = base.config.vision_config
    if (base.config.model_type != "qwen3_5" or config.out_hidden_size != expected_width
            or base.config.text_config.hidden_size != expected_width):
        raise ValueError("Wrong Qwen3.5 merged/text width for DS-FGI")
    if getattr(config, "deepstack_visual_indexes", []):
        raise ValueError("Native DeepStack must be disabled in this matched experiment")
    if len(visual.blocks) != config.depth or max(levels) > config.depth or config.spatial_merge_size != 2:
        raise ValueError("Unexpected visual block depth/merge size")
    if max(inject_layers) >= len(language.layers):
        raise ValueError("DS-FGI inject_layers exceed decoder depth")
    if hasattr(visual, "ds_fgi_adapter"):
        raise ValueError("DS-FGI already installed")

    with torch.random.fork_rng(devices=[]):
        adapter = DSFGIAdapter(
            expected_width, bottleneck, config.hidden_size,
            config.spatial_merge_size, levels, inject_layers, max_gate, packing=packing,
        )
    visual.add_module("ds_fgi_adapter", adapter.to(device=next(visual.parameters()).device))

    context = DSFGIContext()
    core._ds_fgi_context = context
    visual._ds_fgi_calls = 0
    visual._ds_fgi_enabled = True

    core_sig = inspect.signature(core.forward)
    visual_sig = inspect.signature(visual.forward)
    image_token_id = base.config.image_token_id
    captured = {}
    capturing = False

    def before_multimodal(module, args, kwargs):
        nonlocal capturing
        values = core_sig.bind_partial(*args, **kwargs).arguments
        ids = values.get("input_ids")
        pixels = values.get("pixel_values")
        if pixels is not None:
            context.clear()
            captured.clear()
            if ids is None or ids.ndim != 2:
                raise ValueError("DS-FGI requires 2D input_ids during image prefill")
            context.vis_mask = (ids == image_token_id)
            context.active_prefill = bool(visual._ds_fgi_enabled and context.vis_mask.any().item())
            capturing = context.active_prefill
        else:
            context.active_prefill = False
            capturing = False

    def capture(level):
        def hook(module, args, output):
            if not capturing:
                return
            if not torch.is_tensor(output):
                raise TypeError("Expected a Tensor-returning Qwen3.5 visual block")
            captured[level] = output.detach()
        return hook

    def after_visual(module, args, kwargs, output):
        nonlocal capturing
        try:
            if not module._ds_fgi_enabled or not context.active_prefill:
                return output
            if not torch.is_tensor(getattr(output, "pooler_output", None)):
                raise TypeError("Pinned vision model must expose Tensor pooler_output")
            grid = visual_sig.bind_partial(*args, **kwargs).arguments.get("grid_thw")
            raw = getattr(module, "_raw_pooler_output", None)
            if raw is not None and getattr(module, "_spatial_enabled", False):
                query_source = 0.5 * raw.detach() + 0.5 * output.pooler_output
            else:
                query_source = output.pooler_output
            delta = module.ds_fgi_adapter(query_source, captured, grid)
            expected_tokens = int(context.vis_mask.sum().item())
            if delta.shape[0] != expected_tokens:
                raise ValueError(f"DS-FGI visual token mismatch: {delta.shape[0]} vs {expected_tokens}")
            context.delta = delta
            context.visual_calls += 1
            module._ds_fgi_calls += 1
            return output
        finally:
            capturing = False
            captured.clear()
            module._raw_pooler_output = None

    layer_scale = 1.0 / len(adapter.inject_layers)

    def make_inject_hook():
        def after_layer(module, args, kwargs, output):
            if not visual._ds_fgi_enabled or not context.active_prefill or context.delta is None:
                return output
            if not torch.is_tensor(output):
                raise TypeError("Pinned Qwen3.5 decoder layer must return a Tensor")
            mask3d = context.vis_mask.unsqueeze(-1).expand_as(output)
            scaled_delta = (context.delta * layer_scale).to(output.dtype)
            delta_full = output.new_zeros(output.shape).masked_scatter(mask3d, scaled_delta)
            context.inject_calls += 1
            return output + delta_full
        return after_layer

    core.register_forward_pre_hook(before_multimodal, with_kwargs=True)
    for level in adapter.levels:
        visual.blocks[level - 1].register_forward_hook(capture(level))
    visual.register_forward_hook(after_visual, with_kwargs=True, always_call=True)
    for layer_idx in adapter.inject_layers:
        language.layers[layer_idx].register_forward_hook(make_inject_hook(), with_kwargs=True)
    return adapter

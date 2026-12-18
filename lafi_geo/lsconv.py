"""LSNet-inspired LKP/SKA at the adapter bottleneck; no external kernels.

Independent PyTorch implementation of the published operation. BatchNorm is
replaced by per-image GroupNorm. SKA preserves the official code's interleaved
weight sharing: feature channel c uses weight group c % weight_groups.
"""
from __future__ import annotations

import math
import torch
from torch import nn
from torch.nn import functional as F


def feature_norm(channels):
    # Keep at least two channels per group, including a one-token image.
    groups = min(8, channels // 2)
    while channels % groups:
        groups -= 1
    return nn.GroupNorm(groups, channels)


class PointwiseNorm(nn.Sequential):
    def __init__(self, inputs, outputs, kernel=1, groups=1):
        super().__init__(nn.Conv2d(inputs, outputs, kernel, padding=kernel // 2,
                                  groups=groups, bias=False), feature_norm(outputs))


class LargeKernelPerception(nn.Module):
    def __init__(self, channels, large_kernel=7, small_kernel=3, channels_per_group=8):
        super().__init__()
        if (type(channels) is not int or channels < 4 or channels % 2
                or type(channels_per_group) is not int or channels_per_group <= 0
                or channels % channels_per_group):
            raise ValueError("LS channels must be even, >=4 and divisible by channels_per_group")
        for kernel in (large_kernel, small_kernel):
            if type(kernel) is not int or kernel <= 0 or kernel % 2 == 0:
                raise ValueError("LS kernels must be positive odd integers")
        half = channels // 2
        self.weight_groups = channels // channels_per_group
        self.small_kernel = small_kernel
        self.reduce = PointwiseNorm(channels, half)
        self.spatial = PointwiseNorm(half, half, large_kernel, groups=half)
        self.mix = PointwiseNorm(half, half)
        self.activation = nn.ReLU()
        weight_channels = self.weight_groups * small_kernel**2
        self.predict = nn.Conv2d(half, weight_channels, 1, bias=True)
        self.weight_norm = nn.GroupNorm(self.weight_groups, weight_channels)

    def forward(self, features):
        context = self.activation(self.reduce(features))
        context = self.activation(self.mix(self.spatial(context)))
        predicted = self.predict(context)
        if self.small_kernel == 1 and predicted.shape[-2:] == (1, 1):
            scale = self.weight_norm.weight.to(predicted.dtype)[None, :, None, None]
            bias = self.weight_norm.bias.to(predicted.dtype)[None, :, None, None]
            weights = (predicted - predicted) * scale + bias
        else:
            weights = self.weight_norm(predicted)
        batch, _, height, width = weights.shape
        return weights.reshape(batch, self.weight_groups, self.small_kernel**2, height, width)


def small_kernel_aggregation(features, weights):
    """Dynamic cross-correlation, zero padding, and official c % G sharing.

    Accumulate BF16/FP16 products in FP32. The reference PyTorch path supports
    autograd, non-reentrant checkpointing and CPU verification without Triton.
    """
    if features.ndim != 4 or weights.ndim != 5:
        raise ValueError("Expected features NCHW and weights NGKHW")
    batch, channels, height, width = features.shape
    n, groups, kernel_squared, h, w = weights.shape
    kernel = math.isqrt(kernel_squared)
    if (n != batch or (h, w) != (height, width) or groups <= 0 or channels % groups
            or kernel**2 != kernel_squared or kernel % 2 == 0):
        raise ValueError("Invalid dynamic aggregation dimensions")
    patches = F.unfold(features, kernel_size=kernel, padding=kernel // 2)
    patches = patches.reshape(batch, channels // groups, groups, kernel_squared, height, width)
    accumulator = torch.float32 if features.dtype in (torch.float16, torch.bfloat16) else features.dtype
    # Explicitly disable autocast for accumulation; gradients remain connected.
    with torch.autocast(features.device.type, enabled=False):
        result = (patches.to(accumulator) * weights[:, None].to(accumulator)).sum(dim=3)
    return result.reshape(batch, channels, height, width).to(features.dtype)


class LSConvolution(nn.Module):
    def __init__(self, channels=128, large_kernel=7, small_kernel=3, channels_per_group=8):
        super().__init__()
        self.lkp = LargeKernelPerception(channels, large_kernel, small_kernel, channels_per_group)
        self.output_norm = feature_norm(channels)

    def forward(self, features):
        return features + self.output_norm(small_kernel_aggregation(features, self.lkp(features)))


def ls_parameter_count(channels=128, large_kernel=7, small_kernel=3, channels_per_group=8):
    half = channels // 2
    groups = channels // channels_per_group
    weights = groups * small_kernel**2
    return (channels*half + 2*half + half*large_kernel**2 + 2*half
            + half*half + 2*half + half*weights + 3*weights + 2*channels)

"""The four factorial arms; all share the same language LoRA and input protocol."""
from __future__ import annotations

from contextlib import contextmanager
import hashlib

BRANCHES = ("0", "A", "B", "AB")
SCOPES = {"all": BRANCHES, "b-ab": ("B", "AB"), "ab": ("AB",)}
STRUCTURES = {"0": (False, False), "A": (True, False),
              "B": (False, True), "AB": (True, True)}
DESCRIPTIONS = {"0": "language LoRA only", "A": "LoRA + LSConv",
                "B": "LoRA + DS-FGI", "AB": "LoRA + LSConv + DS-FGI"}


def flags(branch):
    if branch not in STRUCTURES:
        raise ValueError("Choose one of 0, A, B, AB")
    return STRUCTURES[branch]


def adapter_counts(config, hidden_size=2048):
    from ds_fgi import ds_fgi_parameter_count
    from lsconv import ls_parameter_count
    width = config["bottleneck"]
    a = 2 * hidden_size * width + 3 * hidden_size + width + ls_parameter_count(width, large_kernel=config["lsconv_large_kernel"], small_kernel=config["lsconv_small_kernel"])
    b = ds_fgi_parameter_count(hidden_size, config["ds_fgi_bottleneck"], vision_width=config.get("ds_fgi_vision_width", 1024), level_count=len(config["ds_fgi_levels"]), packing=config["ds_fgi_packing"])
    return {"0": 0, "A": a, "B": b, "AB": a + b}


def install_modules(model, config, branch, expected_width=2048):
    from spatial import install
    from ds_fgi import install_ds_fgi
    a, b = flags(branch)
    # Each installer forks/restores CPU RNG, preserving shared LoRA initialization.
    if a:
        install(model, config["bottleneck"], expected_width=expected_width,
                large_kernel=config["lsconv_large_kernel"], small_kernel=config["lsconv_small_kernel"])
    if b:
        install_ds_fgi(model, config["ds_fgi_bottleneck"], levels=config["ds_fgi_levels"], inject_layers=config["ds_fgi_inject_layers"], max_gate=config["ds_fgi_max_gate"], packing=config["ds_fgi_packing"], expected_width=expected_width)


def initialization_info(model, branch):
    def tensor_hash(segment):
        result = hashlib.sha256()
        count = 0
        for name, parameter in model.named_parameters():
            if parameter.requires_grad and segment in name:
                result.update(name.encode())
                result.update(parameter.detach().float().cpu().numpy().tobytes())
                count += 1
        return result.hexdigest() if count else None
    return {"branch": branch, "initial_lora_sha256": tensor_hash("lora_"),
            "initial_shared_adapter_sha256": tensor_hash(".local_spatial_adapter."),
            "initial_ds_fgi_sha256": tensor_hash(".ds_fgi_adapter.")}


def assert_initializations(records):
    for branch, info in records.items():
        a, b = flags(branch)
        if (info.get("branch", branch) != branch or not info.get("initial_lora_sha256")
                or bool(info.get("initial_shared_adapter_sha256")) != a
                or bool(info.get("initial_ds_fgi_sha256")) != b):
            raise ValueError("Initialization record does not match branch " + branch)
    for key, members in (("initial_lora_sha256", BRANCHES),
                         ("initial_shared_adapter_sha256", ("A", "AB")),
                         ("initial_ds_fgi_sha256", ("B", "AB"))):
        hashes = {records[b][key] for b in members if b in records}
        if len(hashes) > 1:
            raise ValueError("Branches have different shared initialization: " + key)


@contextmanager
def disabled_modules(model):
    from spatial import visual_of
    visual = visual_of(model)
    spatial_enabled = getattr(visual, "_spatial_enabled", None)
    axial_enabled = getattr(visual, "_ds_fgi_enabled", None)
    try:
        if spatial_enabled is not None:
            visual._spatial_enabled = False
        if axial_enabled is not None:
            visual._ds_fgi_enabled = False
        yield
    finally:
        if spatial_enabled is not None:
            visual._spatial_enabled = spatial_enabled
        if axial_enabled is not None:
            visual._ds_fgi_enabled = axial_enabled

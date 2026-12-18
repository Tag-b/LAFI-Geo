"""Load the solver checkpoints with their original decoding settings."""
from __future__ import annotations
import importlib.metadata
from pathlib import Path
from runtime import seed_all

def load_solver_model(config: dict, model_path: Path):
    import torch
    from transformers import AutoProcessor, GenerationConfig, Qwen3_5ForConditionalGeneration

    seed_all(config["seed"])
    processor = AutoProcessor.from_pretrained(
        str(model_path),
        local_files_only=True,
        trust_remote_code=False,
        min_pixels=config["solver_min_pixels"],
        max_pixels=config["solver_max_pixels"],
    )
    if processor.tokenizer.pad_token_id is None:
        processor.tokenizer.pad_token = processor.tokenizer.eos_token
    processor.tokenizer.padding_side = "left"

    model = Qwen3_5ForConditionalGeneration.from_pretrained(
        str(model_path),
        local_files_only=True,
        trust_remote_code=False,
        dtype=torch.bfloat16,
        attn_implementation="sdpa",
    )
    if getattr(model, "peft_config", None):
        raise RuntimeError("Solver must be the pure Qwen3.5-4B base model without PEFT adapters")
    model.eval()
    model.to("cuda:0")

    base_gen = model.generation_config
    generation = GenerationConfig(
        bos_token_id=base_gen.bos_token_id,
        eos_token_id=base_gen.eos_token_id,
        pad_token_id=processor.tokenizer.pad_token_id,
        max_new_tokens=config["solver_max_new_tokens"],
        do_sample=False,
        num_beams=1,
        repetition_penalty=1.0,
        no_repeat_ngram_size=0,
        use_cache=True,
    )
    return model, processor, generation

def load_internvl_solver(config: dict, model_path: Path):
    import torch
    from transformers import AutoModel, AutoTokenizer, GenerationConfig

    tf_ver = importlib.metadata.version("transformers")
    if tf_ver != "4.57.6":
        raise RuntimeError(f"InternVL3.5-4B-Instruct requires isolated transformers==4.57.6 overlay; got {tf_ver}")
    seed_all(config["seed"])
    tokenizer = AutoTokenizer.from_pretrained(str(model_path), trust_remote_code=True, local_files_only=True, use_fast=False)
    if not tokenizer.chat_template:
        raise ValueError("InternVL3.5-4B-Instruct tokenizer must provide its official chat template")
    model = AutoModel.from_pretrained(
        str(model_path),
        trust_remote_code=True,
        local_files_only=True,
        torch_dtype=torch.bfloat16,
        low_cpu_mem_usage=True,
        device_map={"": 0},
        attn_implementation="eager",
        use_flash_attn=False,
    ).eval()
    language = model.language_model
    language.set_attn_implementation("sdpa")
    if language.config._attn_implementation != "sdpa":
        raise RuntimeError("Cannot enable SDPA on InternVL3.5-4B-Instruct language model")
    language.config.use_cache = True
    model.img_context_token_id = tokenizer.convert_tokens_to_ids("<IMG_CONTEXT>")
    if model.img_context_token_id in (None, tokenizer.unk_token_id):
        raise ValueError("Missing InternVL <IMG_CONTEXT> token")
    gc_cfg = GenerationConfig.from_model_config(language.config)
    gc_cfg.max_new_tokens = config["solver_max_new_tokens"]
    gc_cfg.do_sample = False
    gc_cfg.num_beams = 1
    gc_cfg.use_cache = True
    gc_cfg.repetition_penalty = 1.0
    gc_cfg.no_repeat_ngram_size = 0
    gc_cfg.temperature = None
    gc_cfg.top_p = None
    gc_cfg.top_k = None
    gc_cfg.pad_token_id = tokenizer.pad_token_id
    gc_cfg.eos_token_id = tokenizer.convert_tokens_to_ids(model.conv_template.sep.strip())
    if gc_cfg.eos_token_id in (None, tokenizer.unk_token_id):
        raise ValueError("Missing InternVL conversation stop token")
    limits = (language.config.max_position_embeddings, tokenizer.model_max_length)
    context_limit = min(v for v in limits if type(v) is int and v > 0)
    return model, tokenizer, gc_cfg, context_limit

GLM_SPECIAL_MARKERS = ("<|image|>", "<|begin_of_image|>", "<|end_of_image|>", "<|video|>", "<|begin_of_video|>", "<|end_of_video|>")

def sanitize_glm_text(text: str) -> str:
    cleaned = text
    for marker in GLM_SPECIAL_MARKERS:
        if marker in cleaned:
            cleaned = cleaned.replace(marker, "[" + marker.strip("<>|") + "]")
    return cleaned

def load_glm_solver(config: dict, model_path: Path):
    import torch
    from transformers import AutoProcessor, GenerationConfig, Glm4vForConditionalGeneration

    seed_all(config["seed"])
    processor = AutoProcessor.from_pretrained(str(model_path), local_files_only=True, trust_remote_code=False, use_fast=False)
    if type(processor).__name__ != "Glm46VProcessor":
        raise ValueError(f"Expected native Glm46VProcessor, got {type(processor).__name__}")
    if type(processor.image_processor).__name__ not in ("Glm46VImageProcessor", "Glm46VImageProcessorPil"):
        raise ValueError(f"Expected Glm46VImageProcessor(Pil), got {type(processor.image_processor).__name__}")
    img_cfg = config["solver_image_processing"]
    processor.image_processor.size = {"shortest_edge": img_cfg["min_pixels"], "longest_edge": img_cfg["max_pixels"]}
    processor.tokenizer.padding_side = "left"

    model = Glm4vForConditionalGeneration.from_pretrained(
        str(model_path),
        local_files_only=True,
        dtype=torch.bfloat16,
        device_map={"": 0},
        attn_implementation="sdpa",
    ).eval()

    gc_cfg = GenerationConfig.from_model_config(model.config)
    gc_cfg.max_new_tokens = config["solver_max_new_tokens"]
    gc_cfg.do_sample = False
    gc_cfg.num_beams = 1
    gc_cfg.use_cache = True
    gc_cfg.repetition_penalty = 1.0
    gc_cfg.no_repeat_ngram_size = 0
    gc_cfg.temperature = None
    gc_cfg.top_p = None
    gc_cfg.top_k = None
    gc_cfg.pad_token_id = processor.tokenizer.pad_token_id
    eos_ids = gc_cfg.eos_token_id
    if not isinstance(eos_ids, list):
        eos_ids = [eos_ids]
    if any(x is None for x in eos_ids):
        raise ValueError("Missing native GLM-4.6V-Flash EOS tokens")
    context_limit = int(model.config.text_config.max_position_embeddings)
    return model, processor, gc_cfg, set(eos_ids), context_limit

GEMMA_SPECIAL_MARKERS = (
    "<|image|>",
    "<|image_soft_token|>",
    "<|audio|>",
    "<|video|>",
    "<|turn>",
    "<turn|>",
    "<|thought>",
    "<thought|>",
)

def sanitize_gemma_text(text: str) -> str:
    cleaned = text
    for marker in GEMMA_SPECIAL_MARKERS:
        if marker in cleaned:
            cleaned = cleaned.replace(marker, "[" + marker.strip("<>|") + "]")
    return cleaned

def load_gemma_solver(config: dict, model_path: Path):
    import torch
    from transformers import AutoProcessor, Gemma4ForConditionalGeneration, GenerationConfig

    seed_all(config["seed"])
    processor = AutoProcessor.from_pretrained(str(model_path), local_files_only=True, trust_remote_code=False)
    if (
        type(processor).__name__ != "Gemma4Processor"
        or "Gemma4ImageProcessor" not in type(processor.image_processor).__name__
        or processor.image_processor.max_soft_tokens != 280
        or processor.image_processor.patch_size != 16
        or processor.image_processor.pooling_kernel_size != 3
    ):
        raise ValueError(f"Expected native Gemma4Processor/Gemma4ImageProcessor (280/16/3), got {type(processor).__name__}")
    processor.tokenizer.padding_side = "left"

    model = Gemma4ForConditionalGeneration.from_pretrained(
        str(model_path),
        local_files_only=True,
        dtype=torch.bfloat16,
        device_map={"": 0},
        attn_implementation="sdpa",
    ).eval()

    # Preserve official Gemma-4 stop tokens [1, 106, 50] from checkpoint generation_config.json.
    gc_cfg = GenerationConfig.from_pretrained(str(model_path), local_files_only=True)
    gc_cfg.max_new_tokens = config["solver_max_new_tokens"]
    gc_cfg.do_sample = False
    gc_cfg.num_beams = 1
    gc_cfg.use_cache = True
    gc_cfg.repetition_penalty = 1.0
    gc_cfg.no_repeat_ngram_size = 0
    gc_cfg.temperature = None
    gc_cfg.top_p = None
    gc_cfg.top_k = None
    gc_cfg.pad_token_id = processor.tokenizer.pad_token_id
    eos_ids = gc_cfg.eos_token_id
    if not isinstance(eos_ids, list):
        eos_ids = [eos_ids]
    if eos_ids != [1, 106, 50]:
        raise ValueError(f"Unexpected official Gemma-4 EOS tokens: {eos_ids}")
    context_limit = int(model.config.text_config.max_position_embeddings)
    return model, processor, gc_cfg, set(eos_ids), context_limit

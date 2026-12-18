# LAFI-Geo

LAFI-Geo is a multimodal geometry parser that converts solid-geometry images into structured geometric descriptions. It combines language LoRA, Local Spatial Convolution (LSConv) and DeepStack Fine-Grained Injection (DS-FGI) on Qwen3.5-2B. This repository contains the SolidGeoCDL synthetic-data generator, training, inference, ablation, baseline and downstream solving code used for the study.

## Dataset and model

| Resource | Repository |
| --- | --- |
| SolidGeoCDL dataset | [ModelScope · Tag3129/SolidGeoCDL](https://www.modelscope.cn/datasets/Tag3129/SolidGeoCDL) |
| LAFI-Geo parser adapter | [ModelScope · Tag3129/LAFI-Geo](https://www.modelscope.cn/models/Tag3129/LAFI-Geo) |
| Base model | [Qwen3.5-2B](https://huggingface.co/Qwen/Qwen3.5-2B) |

SolidGeoCDL consists of 6,000 images from 133 solid-geometry templates. The fixed splits contain 5,000 training, 500 validation and 500 test examples. Each image is paired with a JSON object containing `construction_cdl`, `text_cdl` and `image_cdl`. The parser receives the image and the task instruction. Text printed within the image is included in the parsing task.

The released adapter is the seed-42, epoch-3 LAFI-Geo checkpoint used for the downstream experiments. It contains the language LoRA and both visual modules. The ModelScope data and adapter repositories currently require an account with access.

## Setup

The training experiments use Linux, Python 3.11, four CUDA GPUs supporting BF16, and the pinned dependencies in `requirements.txt`. The released parser can run on a single compatible GPU.

```bash
git clone https://github.com/Tag-b/LAFI-Geo.git
cd LAFI-Geo
python -m venv .venv
source .venv/bin/activate
pip install -r requirements.txt
pip install modelscope-hub
```

Download the dataset and adapter from ModelScope, and the pinned base model from Hugging Face.

```bash
ms-hub login
ms-hub download Tag3129/SolidGeoCDL SolidGeoCDL.zip --repo-type dataset --local-dir downloads
python -m zipfile -e downloads/SolidGeoCDL.zip data
ms-hub download Tag3129/LAFI-Geo --repo-type model --local-dir checkpoints/LAFI-Geo
hf download Qwen/Qwen3.5-2B --revision 15852e8c16360a2fea060d615a32b45270f8a8fc --cache-dir model/hub
```

The downloaded dataset root is `data/SolidGeoCDL`. The adapter architecture is installed by the inference code before loading the PEFT parameters.

## SolidGeoCDL dataset synthesis

The original C# templates, geometric construction, diagram rendering and CDL export code are in [dataset_synthesis/](dataset_synthesis/). The generator covers all 133 templates, balances the templates across splits, samples physical parameters and produces images, three-field CDL annotations, manifests and parser JSONL exports. The common CDL validator checks generated annotations and split integrity.

Dataset synthesis requires Windows and the .NET 9 SDK because the original renderer uses System.Drawing (GDI+). It can run independently of CUDA training. In a Python environment with Pillow and tqdm, verify all templates with a small synthesis run.

```powershell
python -m pip install Pillow==10.4.0 tqdm==4.67.1
python lafi_geo/synthesize.py --smoke --output data/SolidGeoCDL-preview
```

Generate a fresh balanced dataset using the default seed 42 (5,000 training, 500 validation and 500 test images).

```powershell
python lafi_geo/synthesize.py --output data/SolidGeoCDL-generated
```

To re-render the published dataset, use its original fixed split and per-sample seeds from the downloaded ModelScope release.

```powershell
python lafi_geo/synthesize.py --replay-from data/SolidGeoCDL --output data/SolidGeoCDL-replayed
```

Replay verifies the geometry and CDL annotations against the released records and reports any image hash or RGB pixel differences. Exact raster bytes can depend on the Windows renderer and installed fonts. The ModelScope archive is the fixed benchmark used for the main experiments. Each synthesis command requires a new or empty output directory and preserves existing releases.

## Geometry parsing

Parse a single image with the released checkpoint.

```bash
python lafi_geo/evaluate.py predict --image path/to/image.png
```

Evaluate the fixed SolidGeoCDL test split using the same checkpoint and the common scorer.

```bash
python lafi_geo/evaluate.py predict --output outputs/predictions.jsonl
python lafi_geo/evaluate.py score --predictions outputs/predictions.jsonl --output outputs/scores.json
```

The scorer reports Construction, Text, Image and Union micro F1, CDL Valid and diagnostic exact/quantity scores. It accepts one prediction per sample as JSONL with an `id` and a raw model-output `text` string. Validation and test references come from the fixed dataset exports.

## Training and ablations

Train LAFI-Geo from the pinned pretrained base model with seed 42. The launcher evaluates after each of three training epochs, selects the checkpoint using validation Union F1 followed by Exact and earlier epoch, and then evaluates the held-out test split.

```bash
python lafi_geo/train.py --gpus 0 1 2 3
```

Run the matched four-arm ablation (language LoRA, LoRA + LSConv, LoRA + DS-FGI, LAFI-Geo).

```bash
python lafi_geo/train.py --scope all --gpus 0 1 2 3
```

Detailed module ablations share the same training code. The settings are listed in [configs/ablations.json](configs/ablations.json). For example:

```bash
python lafi_geo/train.py --variant large-kernel-5
python lafi_geo/train.py --variant average-pooling
python lafi_geo/train.py --seeds 42 43 44 45 46
```

Use `--plan` to inspect the schedule, `--data-dir` to point to an alternative local dataset location, and `--work` to choose a run directory. A run can be resumed with the same settings and working directory. Generated checkpoints, logs and evaluation files are written under `outputs/` by default.

## Baseline models

The baseline runner uses the fixed benchmark instruction and the fixed training demonstrations. The published models, shot counts and decoding parameters are listed in [configs/benchmark.json](configs/benchmark.json).

```bash
python lafi_geo/benchmark.py --model Qwen/Qwen3.5-2B --output outputs/qwen-baseline.jsonl
python lafi_geo/evaluate.py score --predictions outputs/qwen-baseline.jsonl
```

For API models, set `LAFI_API_KEY` in your environment and supply the compatible provider's full inference endpoint as `--api-url` (Chat Completions, Responses or Messages according to the selected model). The scorer is shared with the LAFI-Geo parser.

## SGDP transfer experiment

Use the [GDP29K public release](https://huggingface.co/datasets/PeijieWang/GDP29K/tree/1a5552df6ddd45ea5e2e249144ea4859f6d21886). Extract the `SGDP/` directory from `images.zip` and pass its parent directory to the preparation script. It reconstructs and checks the fixed 7,052/501/896 split and native six-field annotations.

```bash
python lafi_geo/prepare_sgdp.py --source downloads/GDP29K
python lafi_geo/train.py --dataset sgdp --gpus 0 1 2 3
```

The SGDP evaluation includes both strict and geometric-equivalent clause micro F1. The same module-ablation and multi-seed options apply.

## Downstream solid-geometry solving

The paired solving code supports Qwen3.5-2B, Qwen3.5-4B, InternVL3.5-4B, GLM-4.6V-Flash and Gemma-4-E4B-it as solvers. Download the public datasets at the indicated revisions and the selected solver checkpoint in [configs/solvers.json](configs/solvers.json).

- [Hilbert-Geo2K](https://huggingface.co/datasets/WendingGao/Hilbert-Geo2K/tree/5141ff601b32fbf987094b76ade0d921b75c9756)
- [SolidGeo](https://huggingface.co/datasets/SolidGeo/SolidGeo/tree/8624d30633bf458ccdbabc4ada23234cd4c03d20)

For example, after downloading Hilbert-Geo2K to `data/Hilbert-Geo2K` and the Qwen3.5-4B checkpoint to the model cache:

```bash
python lafi_geo/downstream.py parse --dataset hilbert --source data/Hilbert-Geo2K --output outputs/hilbert-cdl.jsonl
python lafi_geo/downstream.py solve --dataset hilbert --source data/Hilbert-Geo2K --solver qwen-4b --output outputs/hilbert-before.jsonl
python lafi_geo/downstream.py solve --dataset hilbert --source data/Hilbert-Geo2K --solver qwen-4b --cdl outputs/hilbert-cdl.jsonl --output outputs/hilbert-after.jsonl
python lafi_geo/downstream.py score --dataset hilbert --source data/Hilbert-Geo2K --before outputs/hilbert-before.jsonl --after outputs/hilbert-after.jsonl --output outputs/hilbert-scores.json
```

Use `--dataset solidgeo` and the corresponding source directory for SolidGeo. The parser is run once for each distinct image and the predicted CDL is aligned with all original question-image slots. To run InternVL, use a separate environment with `transformers==4.57.6`, as required by the original model implementation.

## Repository layout

- `dataset_synthesis/` — C# geometry templates, rendering and structured annotation export.
- `lafi_geo/` — synthesis launcher, model modules, training, baseline benchmarking and prediction entry points.
- `lafi_geo/evaluation/` — shared geometry parsing and downstream scoring implementations, including the CDL grammar.
- `configs/` — experiment settings and fixed data identities.
- `prompts/` — task instructions used in the experiments.

The code repository contains source code, configurations and task instructions. Datasets and trained parser weights are hosted on ModelScope. Reproduced experiment outputs are generated locally.

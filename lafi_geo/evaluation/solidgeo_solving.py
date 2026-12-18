"""SolidGeo answer matching (v1 strict & v2 normalized strict text) and paired bootstrap comparison."""
from __future__ import annotations

from collections import Counter, defaultdict
import json
import random
import re
import unicodedata

VERSION_V1 = "solidgeo_strict_answers_v1"
VERSION_V2 = "solidgeo_strict_text_v2"

ANALYSIS = re.compile(r"\[[ \t]*analysis[ \t]*\]|【[ \t]*分析[ \t]*】", re.I)
ANSWER_PREFIX = re.compile(r"^(?:answer|final answer|答案|最终答案)\s*[:：]\s*", re.I)
TRANSLATE = str.maketrans("−－＋＝（）［］，；：．０１２３４５６７８９", "--+=()[],;:.0123456789")
SUPERSCRIPT = str.maketrans("⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻", "0123456789+-")
NUM = r"[0-9]+(?:\.[0-9]+)?"
ATOM = rf"[+-]?(?:{NUM}(?:π|√\({NUM}\))?|π|√\({NUM}\))"
SCALAR_FRACTION = re.compile(
    rf"([+-]?)\s*\\[dt]?frac\s*\{{\s*({ATOM})\s*\}}\{{\s*({NUM}|π|√\({NUM}\))\s*\}}"
)
TOKENS = re.compile(r"(?<=[0-9])\s+(?=[+-][0-9])|\\[A-Za-z]+|\\[^\s]|[0-9]+(?:\.[0-9]+)?|[A-Za-z]+|[^\s]")


def extract_answer(text: str) -> str | None:
    matches = re.findall(r"<final_answer>(.*?)</final_answer>", text or "", flags=re.S)
    if len(matches) == 1:
        return matches[0].strip()
    if matches:
        return None
    candidate = (text or "").strip()
    if candidate.startswith("```json") and candidate.endswith("```"):
        candidate = candidate[7:-3].strip()
    try:
        value = json.loads(candidate)
    except (ValueError, TypeError):
        return None
    if isinstance(value, dict) and isinstance(value.get("final_answer"), str):
        return value["final_answer"].strip()
    return None


def normalize_v1(text: str) -> str:
    value = unicodedata.normalize("NFC", text).strip()
    for token in ("$", r"\(", r"\)", r"\[", r"\]", r"\left", r"\right"):
        value = value.replace(token, "")
    value = value.replace(r"\dfrac", r"\frac").replace(r"\tfrac", r"\frac")
    return re.sub(r"\s+", "", value)


def choice_label(text: str, count: int = 26) -> str | None:
    value = normalize_v1(text)
    value = re.sub(r"\\(?:mathrm|text)\{([A-Z])\}", r"\1", value)
    match = re.fullmatch(r"(?:\(?([A-Z])\)?)[.。]?", value)
    if match and 0 <= ord(match[1]) - ord("A") < count:
        return match[1]
    return None


def reference_final(text: str) -> str:
    head, *tail = ANALYSIS.split(text, maxsplit=1)
    return head.rstrip() if tail and head.strip() else text


def unwrap_box(text: str) -> str:
    opening = re.match(r"\\boxed\s*\{", text)
    if not opening:
        return text
    depth = 1
    for index in range(opening.end(), len(text)):
        if index > 0 and text[index - 1] == "\\":
            continue
        if text[index] == "{":
            depth += 1
        elif text[index] == "}":
            depth -= 1
            if depth == 0:
                return text[opening.end():index].strip() if index == len(text) - 1 else text
    return text


def normalize_v2(text: str) -> tuple[str, ...]:
    text = ANSWER_PREFIX.sub("", unicodedata.normalize("NFC", text).strip()).translate(TRANSLATE)
    text = re.sub(r"\$+|\\[()\[\]]|\\[,;:! ]|~", " ", text)
    text = re.sub(r"\\(?:left|right)(?![A-Za-z])\s*", "", text)
    text = unwrap_box(text.strip())
    text = re.sub(r"\\(?:mathrm|textrm|textnormal|text)\s*\{([^{}]*)\}", r"\1", text)
    text = re.sub(r"\\pi(?![A-Za-z])", "π", text)
    text = re.sub(r"\^\s*(?:\{\s*\\circ\s*\}|\\circ(?![A-Za-z]))", "°", text)
    text = re.sub(r"\\times(?![A-Za-z])", "×", text)
    text = re.sub(r"\\div(?![A-Za-z])", "÷", text)
    text = re.sub(r"\\approx(?![A-Za-z])", "≈", text)
    text = re.sub(rf"\\sqrt\s*\{{\s*({NUM})\s*\}}|√\s*({NUM})",
                  lambda m: f"√({m[1] or m[2]})", text)
    text = re.sub(r"\^\s*(?:\{\s*([+-]?[0-9]+)\s*\}|([+-]?[0-9]+))",
                  lambda m: f"^({m[1] or m[2]})", text)
    text = re.sub(r"[⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻]+", lambda m: f"^({m[0].translate(SUPERSCRIPT)})", text)
    fraction = SCALAR_FRACTION.fullmatch(text.strip())
    if fraction and not (fraction[1] and fraction[2][0] in "+-"):
        text = f"{fraction[1]}{fraction[2]}/{fraction[3]}"
    text = re.sub(r"\\[dt]frac(?![A-Za-z])", r"\\frac", text)
    return tuple(" " if token.isspace() else token for token in TOKENS.findall(text))


def match_answer_both(prediction: str, reference: dict) -> dict:
    extracted = extract_answer(prediction)
    is_choice = reference["answer_type"] == "choice"
    gold = reference["answer"]
    result = {
        "answer_format_valid": bool(extracted),
        "extracted_answer": extracted,
        "is_choice": is_choice,
        "choice_reference_supported": None,
        "choice_correct": None,
        "strict_match_v1": False,
        "strict_match_v2": False,
    }
    if is_choice:
        target = choice_label(gold.strip().splitlines()[0], 26)
        result["choice_reference_supported"] = target is not None
        actual = choice_label(extracted, 26) if extracted else None
        if target is not None:
            result["choice_correct"] = actual == target
            result["strict_match_v1"] = result["choice_correct"]
            result["strict_match_v2"] = result["choice_correct"]
        elif extracted:
            m = normalize_v1(extracted) == normalize_v1(gold)
            result["strict_match_v1"] = m
            result["strict_match_v2"] = m
    elif extracted:
        result["strict_match_v1"] = normalize_v1(extracted) == normalize_v1(gold)
        final = reference_final(gold)
        pred_tokens, ref_tokens = normalize_v2(extracted), normalize_v2(final)
        result["strict_match_v2"] = bool(pred_tokens and pred_tokens == ref_tokens)
    return result


def aggregate_both(rows: list[dict]) -> dict:
    count = len(rows)
    all_choices = [r for r in rows if r["is_choice"]]
    choices = [r for r in all_choices if r["choice_reference_supported"]]
    opened = [r for r in rows if not r["is_choice"]]
    return {
        "count": count,
        "answer_format_valid_count": sum(bool(r["answer_format_valid"]) for r in rows),
        "answer_format_valid_rate": sum(bool(r["answer_format_valid"]) for r in rows) / count if count else None,
        "choice_count": len(all_choices),
        "choice_evaluable_count": len(choices),
        "choice_unsupported_reference_count": len(all_choices) - len(choices),
        "choice_correct_count": sum(bool(r["choice_correct"]) for r in choices),
        "choice_accuracy": sum(bool(r["choice_correct"]) for r in choices) / len(choices) if choices else None,
        "open_count": len(opened),
        "open_strict_v1_count": sum(bool(r["strict_match_v1"]) for r in opened),
        "open_strict_v1_rate": sum(bool(r["strict_match_v1"]) for r in opened) / len(opened) if opened else None,
        "open_strict_v2_count": sum(bool(r["strict_match_v2"]) for r in opened),
        "open_strict_v2_rate": sum(bool(r["strict_match_v2"]) for r in opened) / len(opened) if opened else None,
        "overall_strict_v1_count": sum(bool(r["strict_match_v1"]) for r in rows),
        "overall_strict_v1_rate": sum(bool(r["strict_match_v1"]) for r in rows) / count if count else None,
        "overall_strict_v2_count": sum(bool(r["strict_match_v2"]) for r in rows),
        "overall_strict_v2_rate": sum(bool(r["strict_match_v2"]) for r in rows) / count if count else None,
    }


def paired_bootstrap(pairs: list[dict], seed: int = 42, bootstrap_samples: int = 10000) -> dict:
    import numpy as np
    n = len(pairs)
    if not n:
        return {}
    categories = Counter((bool(row["A"]), bool(row["B"])) for row in pairs)
    differences = [int(bool(row["B"])) - int(bool(row["A"])) for row in pairs]
    w2r_ids = [row["id"] for row in pairs if not row["A"] and row["B"]]
    r2w_ids = [row["id"] for row in pairs if row["A"] and not row["B"]]
    rng = random.Random(seed)
    generator = np.random.default_rng(rng.getrandbits(64))
    counts = generator.multinomial(
        n,
        [differences.count(-1) / n, differences.count(0) / n, differences.count(1) / n],
        size=bootstrap_samples,
    )
    samples = (counts[:, 2] - counts[:, 0]) / n
    lower, upper = np.quantile(samples, [0.025, 0.975])
    return {
        "count": n,
        "wrong_to_right": categories[(False, True)],
        "right_to_wrong": categories[(True, False)],
        "both_correct": categories[(True, True)],
        "both_incorrect": categories[(False, False)],
        "net_correct": sum(differences),
        "B_minus_A": sum(differences) / n,
        "B_minus_A_pp": (sum(differences) / n) * 100.0,
        "paired_bootstrap_95ci": [float(lower), float(upper)],
        "paired_bootstrap_95ci_pp": [float(lower * 100.0), float(upper * 100.0)],
        "wrong_to_right_ids": w2r_ids[:100],
        "right_to_wrong_ids": r2w_ids[:100],
    }

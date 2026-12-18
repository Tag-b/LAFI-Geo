"""Hilbert numeric/expression scoring (v1 & v2) and fixed-tolerance Acc@0.001 / Acc@0.01 / Acc@0.1."""
from __future__ import annotations

import ast
from decimal import Decimal
import json
import math
import re
import unicodedata

VERSION = "hilbert_value_answers_v1"
EQUIVALENCE_VERSION = "hilbert_value_answers_v2_equivalent_final_v1"
FIXED_THRESHOLDS = (0.001, 0.01, 0.1)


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


def normalize(text: str) -> str:
    value = unicodedata.normalize("NFC", text).strip()
    for token in ("$", r"\(", r"\)", r"\[", r"\]", r"\left", r"\right"):
        value = value.replace(token, "")
    value = value.replace(r"\dfrac", r"\frac").replace(r"\tfrac", r"\frac")
    return re.sub(r"\s+", "", value)


def expression(text):
    import sympy as sp
    if not isinstance(text, str) or len(text) > 600:
        raise ValueError("unsupported expression")
    text = normalize(text).replace("π", "pi").replace("^", "**")
    for _ in range(12):
        old = text
        text = re.sub(r"\\frac\{([^{}]+)\}\{([^{}]+)\}", r"((\1)/(\2))", text)
        text = re.sub(r"\\sqrt\{([^{}]+)\}", r"sqrt(\1)", text)
        if old == text:
            break
    text = text.replace(r"\pi", "pi").replace(r"\cdot", "*").replace(r"\times", "*")
    text = text.replace("{", "(").replace("}", ")")
    text = re.sub(r"pi(?=sqrt\()", "pi*", text)
    text = re.sub(r"(\d|\))(?=pi|sqrt\(|[A-Za-z])", r"\1*", text)
    text = re.sub(r"(?<=\))(?=[A-Za-z])", "*", text)
    text = re.sub(r"\)(?=\d|\()", ")*", text)
    try:
        tree = ast.parse(text, mode="eval")
    except SyntaxError as exc:
        raise ValueError("unsupported expression syntax") from exc
    if len(list(ast.walk(tree))) > 100:
        raise ValueError("expression too complex")

    def visit(node):
        if isinstance(node, ast.Constant) and type(node.value) in (int, float):
            if not math.isfinite(node.value) or abs(node.value) > 1e15:
                raise ValueError("numeric literal out of bounds")
            return sp.Rational(str(node.value))
        if isinstance(node, ast.Name) and re.fullmatch(r"[A-Za-z]{1,8}", node.id):
            return sp.pi if node.id == "pi" else sp.Symbol(node.id)
        if isinstance(node, ast.UnaryOp) and isinstance(node.op, (ast.UAdd, ast.USub)):
            value = visit(node.operand)
            return value if isinstance(node.op, ast.UAdd) else -value
        if isinstance(node, ast.Call) and isinstance(node.func, ast.Name):
            if node.func.id == "sqrt" and len(node.args) == 1 and not node.keywords:
                return sp.sqrt(visit(node.args[0]))
        if isinstance(node, ast.BinOp):
            a, b = visit(node.left), visit(node.right)
            if isinstance(node.op, ast.Add):
                return a + b
            if isinstance(node.op, ast.Sub):
                return a - b
            if isinstance(node.op, ast.Mult):
                return a * b
            if isinstance(node.op, ast.Div) and b != 0:
                return a / b
            if isinstance(node.op, ast.Pow) and b.is_Rational and abs(b) <= 12:
                return a ** b
        raise ValueError("unsupported expression node")

    result = visit(tree.body)
    if result.has(sp.zoo, sp.oo, -sp.oo, sp.nan):
        raise ValueError("nonfinite expression")
    return result


def reference_tolerance(answer):
    value = answer.strip()
    if re.fullmatch(r"[+-]?(?:\d+\.\d*|\.\d+)(?:[eE][+-]?\d+)?", value):
        return max(1e-6, float(Decimal(5).scaleb(Decimal(value).as_tuple().exponent - 1)))
    return 1e-6


def enrich_fixed_tolerances(row: dict) -> dict:
    err = row.get("abs_error")
    gradable = err is not None and math.isfinite(err)
    tol = row.get("primary_abs_tolerance", 1e-6)
    row["acc_0.001"] = bool(gradable and err <= 0.001)
    row["acc_0.01"] = bool(gradable and err <= 0.01)
    row["acc_0.1"] = bool(gradable and err <= 0.1)
    row["floor_0.01"] = bool(gradable and err <= max(tol, 0.01))
    if not gradable:
        row["error_bin"] = "ungradable"
    elif err <= 0.001:
        row["error_bin"] = "error_le_0.001"
    elif err <= 0.01:
        row["error_bin"] = "error_gt_0.001_le_0.01"
    elif err <= 0.1:
        row["error_bin"] = "error_gt_0.01_le_0.1"
    else:
        row["error_bin"] = "error_gt_0.1"
    return row


def match_answer(prediction, reference):
    import sympy as sp
    if not reference["goal_cdl"].startswith("Value("):
        raise ValueError("Relation tasks require a separate proof evaluator")
    answer = extract_answer(prediction)
    row = {
        "metric_version": VERSION,
        "extracted_answer": answer,
        "answer_format_valid": bool(answer),
        "strict_match": False,
        "reference_supported": False,
        "prediction_math_valid": False,
        "precision_correct": False,
        "public_engine_tolerance_correct": False,
        "abs_error": None,
        "primary_abs_tolerance": reference_tolerance(reference["problem_answer"]),
    }
    row["strict_match"] = bool(answer) and normalize(answer) == normalize(reference["problem_answer"])
    try:
        gold = expression(reference["problem_answer"])
        row["reference_supported"] = True
    except (ValueError, ArithmeticError, TypeError, RecursionError):
        return enrich_fixed_tolerances(row)
    if not answer:
        return enrich_fixed_tolerances(row)
    try:
        actual = expression(answer)
        row["prediction_math_valid"] = True
        if sp.simplify(actual - gold) == 0:
            row["precision_correct"] = row["public_engine_tolerance_correct"] = True
            row["abs_error"] = 0.0
        elif not actual.free_symbols and not gold.free_symbols:
            error = abs(float(sp.N(actual - gold, 30)))
            if math.isfinite(error):
                row["abs_error"] = error
                row["precision_correct"] = error <= row["primary_abs_tolerance"]
                row["public_engine_tolerance_correct"] = error < 0.5
    except (ValueError, ArithmeticError, TypeError, RecursionError):
        pass
    return enrich_fixed_tolerances(row)


def _final_answer_values(prediction):
    return [value.strip() for value in re.findall(r"<final_answer>(.*?)</final_answer>", prediction or "", flags=re.S)]


def _equivalent_duplicate_values(values):
    if not values:
        return None
    try:
        first = expression(values[0])
        import sympy as sp
        for value in values[1:]:
            if sp.simplify(expression(value) - first) != 0:
                return None
        return values[0]
    except (ValueError, ArithmeticError, TypeError, RecursionError):
        return None


def match_answer_equivalent(prediction, reference):
    import sympy as sp
    if not reference["goal_cdl"].startswith("Value("):
        raise ValueError("Relation tasks require a separate proof evaluator")
    values = _final_answer_values(prediction)
    answer = values[0] if len(values) == 1 else _equivalent_duplicate_values(values)
    row = {
        "metric_version": EQUIVALENCE_VERSION,
        "extracted_answer": answer,
        "answer_format_valid": bool(answer),
        "strict_match": False,
        "reference_supported": False,
        "prediction_math_valid": False,
        "precision_correct": False,
        "public_engine_tolerance_correct": False,
        "abs_error": None,
        "primary_abs_tolerance": reference_tolerance(reference["problem_answer"]),
        "final_answer_tag_count": len(values),
        "duplicate_final_tags_consistent": bool(values) and answer is not None,
    }
    row["strict_match"] = bool(answer) and normalize(answer) == normalize(reference["problem_answer"])
    try:
        gold = expression(reference["problem_answer"])
        row["reference_supported"] = True
    except (ValueError, ArithmeticError, TypeError, RecursionError):
        return enrich_fixed_tolerances(row)
    if not answer:
        return enrich_fixed_tolerances(row)
    try:
        actual = expression(answer)
        row["prediction_math_valid"] = True
        if sp.simplify(actual - gold) == 0:
            row["precision_correct"] = row["public_engine_tolerance_correct"] = True
            row["abs_error"] = 0.0
        elif not actual.free_symbols and not gold.free_symbols:
            error = abs(float(sp.N(actual - gold, 30)))
            if math.isfinite(error):
                row["abs_error"] = error
                row["precision_correct"] = error <= row["primary_abs_tolerance"]
                row["public_engine_tolerance_correct"] = error < 0.5
    except (ValueError, ArithmeticError, TypeError, RecursionError):
        pass
    return enrich_fixed_tolerances(row)


def summarize_stream(rows: list[dict]) -> dict:
    n = len(rows)
    if not n:
        return {"count": 0}
    bins = ("error_le_0.001", "error_gt_0.001_le_0.01", "error_gt_0.01_le_0.1", "error_gt_0.1", "ungradable")
    metrics = ("acc_0.001", "acc_0.01", "acc_0.1", "floor_0.01", "precision_correct", "public_engine_tolerance_correct", "strict_match", "answer_format_valid", "prediction_math_valid")
    out = {
        "count": n,
        "metrics": {
            m: {
                "correct": sum(bool(r.get(m)) for r in rows),
                "accuracy": sum(bool(r.get(m)) for r in rows) / n,
            }
            for m in metrics
        },
        "exclusive_error_bins": {b: sum(r.get("error_bin") == b for r in rows) for b in bins},
    }
    return out


def image_clusters(records: list[dict]) -> list[int]:
    parent = list(range(len(records)))
    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    owner = {}
    for i, r in enumerate(records):
        for im in r.get("image_hash_family", ()):
            if im in owner:
                parent[find(i)] = find(owner[im])
            else:
                owner[im] = i
    return [find(i) for i in range(len(records))]


def paired_comparison(records: list[dict], before_rows: dict[str, dict], after_rows: dict[str, dict], metric_key: str, seed: int = 42, bootstrap_samples: int = 10000) -> dict:
    import numpy as np
    n = len(records)
    if not n:
        return {}
    diffs = []
    w2r_ids, r2w_ids = [], []
    both_c, both_w = 0, 0
    for r in records:
        qid = r["id"]
        b_ok = bool(before_rows[qid].get(metric_key))
        a_ok = bool(after_rows[qid].get(metric_key))
        d = int(a_ok) - int(b_ok)
        diffs.append(d)
        if d == 1:
            w2r_ids.append(qid)
        elif d == -1:
            r2w_ids.append(qid)
        elif a_ok and b_ok:
            both_c += 1
        else:
            both_w += 1
    groups = {}
    for cluster, delta in zip(image_clusters(records), diffs):
        groups.setdefault(cluster, []).append(delta)
    sums = np.array([sum(g) for g in groups.values()])
    sizes = np.array([len(g) for g in groups.values()])
    rng = np.random.default_rng(seed)
    samples = []
    for offset in range(0, bootstrap_samples, 128):
        draws = rng.integers(len(groups), size=(min(128, bootstrap_samples - offset), len(groups)))
        samples.extend((sums[draws].sum(axis=1) / sizes[draws].sum(axis=1)).tolist())
    ci = np.quantile(samples, [0.025, 0.975]).tolist()
    return {
        "count": n,
        "metric": metric_key,
        "wrong_to_right": len(w2r_ids),
        "right_to_wrong": len(r2w_ids),
        "both_correct": both_c,
        "both_wrong": both_w,
        "net_correct": sum(diffs),
        "delta_accuracy": sum(diffs) / n,
        "delta_percentage_points": (sum(diffs) / n) * 100.0,
        "cluster_bootstrap_95ci": [float(ci[0]), float(ci[1])],
        "cluster_bootstrap_95ci_pp": [float(ci[0] * 100.0), float(ci[1] * 100.0)],
        "cluster_count": len(groups),
        "wrong_to_right_ids": w2r_ids,
        "right_to_wrong_ids": r2w_ids,
    }

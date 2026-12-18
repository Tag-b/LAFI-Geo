"""Fixed GDP native six-field clause metrics; NOT the paper's official evaluator."""
from collections import Counter
import json
import re

FIELDS = ("structure", "points", "lines", "planes", "circles", "semantics")
METRIC_VERSION = "gdp_native_six_field_multiset_micro_v1"


def target(record):
    value = {k: record[k] for k in FIELDS}
    validate(value)
    return value


def validate(value):
    if not isinstance(value, dict) or set(value) != set(FIELDS):
        raise ValueError("Expected exactly the six native GDP keys")
    if any(not isinstance(v, list) or any(not isinstance(s, str) or not s.strip() for s in v)
           for v in value.values()):
        raise ValueError("Each field must be an array of nonempty strings")
    return value


def parse(text):
    def pairs(values):
        result = {}
        for key, value in values:
            if key in result:
                raise ValueError("Repeated JSON key")
            result[key] = value
        return result
    return validate(json.loads(text, object_pairs_hook=pairs))


def clauses(values):
    # Preserve case, primes, subscript spelling, endpoints, and argument order.
    # Only surrounding/repeated whitespace is normalized. Repetitions count.
    return Counter(re.sub(r"\s+", " ", s.strip()) for s in values)


def counts(predicted, gold):
    p, g = clauses(predicted), clauses(gold)
    return {"tp": sum((p & g).values()), "pred": sum(p.values()), "gold": sum(g.values())}


def prf(value):
    tp, pred, gold = (value[k] for k in ("tp", "pred", "gold"))
    return {**value, "precision": tp / pred if pred else 0.0,
            "recall": tp / gold if gold else 0.0,
            "f1": 2 * tp / (pred + gold) if pred + gold else 0.0}


def score(predictions, references):
    refs = {r["id"]: r for r in references}
    if len(refs) != len(references) or not refs:
        raise ValueError("Empty or duplicated references")
    if len(predictions) != len(refs) or {r["id"] for r in predictions} != set(refs):
        raise ValueError("Missing, duplicated or extra prediction IDs")
    details = []
    for row in predictions:
        ref = refs[row["id"]]
        gold = validate(ref["target_cdl"])
        try:
            value = parse(row["text"])
            valid, error = True, None
        except (ValueError, TypeError):
            value = {f: [] for f in FIELDS}
            valid, error = False, "invalid_native_json"
        field = {f: counts(value[f], gold[f]) for f in FIELDS}
        union = {k: sum(v[k] for v in field.values()) for k in ("tp", "pred", "gold")}
        details.append({"id": row["id"], "valid": valid, "error": error, "fields": field, "union": union,
            "strict_exact": valid and all(clauses(value[f]) == clauses(gold[f]) for f in FIELDS)})
    fields = {f: prf({k: sum(r["fields"][f][k] for r in details) for k in ("tp", "pred", "gold")}) for f in FIELDS}
    union = prf({k: sum(r["union"][k] for r in details) for k in ("tp", "pred", "gold")})
    summary = {"count": len(details), "fields": fields, "union": union,
        "valid_rate": sum(r["valid"] for r in details) / len(details),
        "exact_rate": sum(r["strict_exact"] for r in details) / len(details),
        "metric_version": METRIC_VERSION, "official_gdp_paper_metric": False}
    return {"summary": summary, "details": details}

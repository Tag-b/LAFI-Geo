"""Strict micro-averaged CDL scoring for SolidGeoCDL."""
from __future__ import annotations
import re
from collections import Counter
from decimal import Decimal
from evaluation.cdl import schema as schema
from evaluation.output_format import parse_output
from progress import progress
FIELDS=tuple(schema.FIELDS)
METRIC_VERSION="three-field-and-union-lexical-micro-f1-json-fence-v3"
class Progress:
    def __init__(self, total, desc):
        self.bar=progress(total=total, desc=desc)
    def update(self, current):
        self.bar.update(1)
    def close(self):
        self.bar.close()

def index_rows(values):
    result = {}
    for value in values:
        key = value.get("id")
        if not isinstance(key, str) or not key or key in result:
            raise ValueError("Missing, non-string, or duplicate sample ID: " + str(key))
        result[key] = value
    return result


def check_cdl(value):
    if not isinstance(value, dict) or set(value) != set(FIELDS):
        raise ValueError("Expected exactly the three CDL fields")
    if any(not isinstance(value[f], list) or any(
            not isinstance(c, str) or not c.strip() for c in value[f]) for f in FIELDS):
        raise ValueError("CDL fields must contain nonempty clause strings")
    return value


def clauses(values):
    # No point renaming, radius/diameter conversion, or movement between fields.
    return {re.sub(r"\s+", "", clause) for clause in values}


def count_match(predicted, gold):
    p, g = clauses(predicted), clauses(gold)
    return {"tp": len(p & g), "pred": len(p), "gold": len(g), "exact": p == g}


def union_match(predicted, gold):
    # Merge only within one problem; do not rename points or change predicates.
    return count_match([c for f in FIELDS for c in predicted[f]],
                       [c for f in FIELDS for c in gold[f]])


def summarize_counts(values):
    tp, pred, gold = (sum(row[key] for row in values) for key in ("tp", "pred", "gold"))
    return {"tp": tp, "pred": pred, "gold": gold,
            "precision": tp / pred if pred else (1.0 if not gold else 0.0),
            "recall": tp / gold if gold else 1.0,
            "f1": 2 * tp / (pred + gold) if pred + gold else 1.0}


def score_rows(predictions, references, *, show_progress=True):
    predicted, gold = index_rows(predictions), index_rows(references)
    if not gold or set(predicted) != set(gold):
        raise ValueError("Predictions must cover every reference ID exactly once")
    details = []
    progress = Progress(len(gold), "score predictions") if show_progress else None
    try:
        for key, reference in gold.items():
            target = check_cdl(reference["cdl"])
            text = predicted[key].get("text")
            if not isinstance(text, str):
                raise ValueError("Prediction text must be a string: " + key)
            decoded = parse_output(text)
            report, raw_report = decoded["report"], decoded["raw_report"]
            parsed = report["cdl"]
            # A wrong JSON shape loses all field credit; parseable but invalid CDL
            # retains lexical partial credit. Neither case is removed from N.
            try:
                check_cdl(parsed)
            except ValueError:
                parsed = {field: [] for field in FIELDS}
            raw_parsed = raw_report["cdl"]
            try:
                check_cdl(raw_parsed)
            except ValueError:
                raw_parsed = {field: [] for field in FIELDS}
            raw_fields = {field: count_match(raw_parsed[field], target[field]) for field in FIELDS}
            fields = {field: count_match(parsed[field], target[field]) for field in FIELDS}
            exact = all(value["exact"] for value in fields.values())
            details.append({"id": key, "valid": report["valid"],
                            "set_exact": exact, "strict_exact": exact and report["valid"],
                            "fields": fields, "errors": report["errors"],
                            "union":union_match(parsed,target),
                            "raw_union":union_match(raw_parsed,target),
                            "raw_fields":raw_fields, "raw_valid":raw_report["valid"],
                            "raw_json_shape_valid":raw_report["cdl"] is not None,
                            "json_shape_valid":report["cdl"] is not None,
                            "raw_strict_exact":all(v["exact"] for v in raw_fields.values()) and raw_report["valid"],
                            "output_wrapper":decoded["wrapper"], "raw_errors":raw_report["errors"]})
            if progress:
                progress.update(current=key)
    finally:
        if progress:
            progress.close()
    fields = {field: summarize_counts([r["fields"][field] for r in details]) for field in FIELDS}
    count = len(details)
    return {"count": count, "fields": fields,
            "union":summarize_counts([r["union"] for r in details]),
            "raw_union":summarize_counts([r["raw_union"] for r in details]),
            "raw_fields":{field:summarize_counts([r["raw_fields"][field] for r in details]) for field in FIELDS},
            "raw_valid_rate":sum(r["raw_valid"] for r in details)/count,
            "raw_json_shape_rate":sum(r["raw_json_shape_valid"] for r in details)/count,
            "json_shape_rate":sum(r["json_shape_valid"] for r in details)/count,
            "fence_removed_rate":sum(r["output_wrapper"]=="json_fence" for r in details)/count,
            "raw_strict_exact_rate":sum(r["raw_strict_exact"] for r in details)/count,
            "fact": summarize_counts([value for row in details for value in row["fields"].values()]),
            "valid_rate": sum(r["valid"] for r in details) / count,
            "set_exact_rate": sum(r["set_exact"] for r in details) / count,
            "strict_exact_rate": sum(r["strict_exact"] for r in details) / count,
            "details": details}




def canonical(node):
    if isinstance(node,str):
        if re.fullmatch(r'-?\d+(?:\.\d+)?',node):return format(Decimal(node).normalize(),'f')
        return node
    n,args=node
    if n=='LengthOfLine':args=[min(args[0],args[0][::-1])]
    if n=='MeasureOfAngle':args=[min(args[0],args[0][::-1])]
    return n+'('+','.join(canonical(a) for a in args)+')'


def aggregate(items):
    c=Counter()
    for r in items:c.update({k:int(v) for k,v in r.items() if isinstance(v,(bool,int))})
    out=dict(c);out['count']=len(items)
    for prefix in ('','quantity_'):
        tp,p,g=(c[prefix+k] for k in ('tp','pred','gold'))
        out[prefix+'precision']=tp/p if p else (1.0 if not g else 0.0)
        out[prefix+'recall']=tp/g if g else 1.0
        out[prefix+'f1']=2*tp/(p+g) if p+g else 1.0
    out['exact_rate']=c['exact']/len(items) if items else None
    for prefix in ('drawn_','exclusive_drawn_'):
        out[prefix+'recall']=c[prefix+'tp']/c[prefix+'gold'] if c[prefix+'gold'] else None
    return out


def test_quantities(cdl, schema=schema):
    result=set()
    for section in schema.FIELDS:
        for clause in cdl[section]:
            try:
                name,args=schema.expression(clause)
                if name=='Equal' and isinstance(args[0],tuple) and args[0][0] not in ('Add','Sub','Mul','Div','Pow','Sqrt'):
                    result.add((canonical(args[0]),canonical(args[1])))
            except (ValueError,TypeError,IndexError,RecursionError):pass
    return result


def assess_test(text,gold,schema=schema):
    checked=schema.validate(text);pred=checked['cdl'] or {f:[] for f in schema.FIELDS}
    facts=lambda c:{(f,re.sub(r'\s+','',s)) for f in schema.FIELDS for s in c[f]}
    p,g=facts(pred),facts(gold);qp,qg=test_quantities(pred,schema),test_quantities(gold,schema)
    return {'valid':checked['valid'],'schema_valid':checked['schema_valid'],
        'exact':checked['valid'] and p==g,'tp':len(p&g),'pred':len(p),'gold':len(g),
        'quantity_tp':len(qp&qg),'quantity_pred':len(qp),'quantity_gold':len(qg),
        'missing_facts':[list(f) for f in sorted(g-p)],
        'extra_facts':[list(f) for f in sorted(p-g)],'errors':checked['errors']}

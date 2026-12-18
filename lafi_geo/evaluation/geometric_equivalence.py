"""Rescore saved GDP predictions with strict and geometric-equivalence matching."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import re
import sys


POINT = re.compile(r"[A-Za-z](?:_\{[0-9]+\})?['′]*")
PREFIXES = {"lines": ("line", 2), "planes": ("plane", 3)}
METRIC_VERSION = "gdp_native_six_field_geometric_equivalence_micro_v1"


def equivalent_clause(field, clause):
    if field in PREFIXES:
        prefix, minimum = PREFIXES[field]
        head, *points = clause.split()
        if head != prefix or len(points) < minimum or not all(POINT.fullmatch(point) for point in points):
            return clause
        ordered = min(points, points[::-1]) if field == "lines" else sorted(points)
        return " ".join([head, *ordered])
    if field == "circles":
        operator, *arguments = clause.split()
        if operator != r"\odot" or len(arguments) < 3:
            return clause
        centre, relation, *points = arguments
        if (relation != "lieson" or (centre != "#" and not POINT.fullmatch(centre))
                or not all(POINT.fullmatch(point) for point in points)):
            return clause
        return " ".join([operator, centre, relation, *sorted(points)])
    return clause


def normalize(value):
    return {field: [equivalent_clause(field, clause) for clause in clauses] for field, clauses in value.items()}


def normalized_prediction(row, parse):
    try:
        value = parse(row["text"])
    except (TypeError, ValueError):
        return row
    return {**row, "text": json.dumps(normalize(value), ensure_ascii=False)}


def score_equivalent(predictions, references):
    from evaluation.sgdp_metrics import parse, score, validate

    normalized_refs = [{**row, "target_cdl": normalize(validate(row["target_cdl"]))} for row in references]
    normalized_predictions = [normalized_prediction(row, parse) for row in predictions]
    summary = score(normalized_predictions, normalized_refs)["summary"]
    summary["metric_version"] = METRIC_VERSION
    return summary

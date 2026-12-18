"""Reference-independent transport parsing; no CDL clause repair."""
from __future__ import annotations

import re
from evaluation.cdl import schema as schema

POLICY = "raw-json-or-one-complete-json-fence-v1"
FENCE = re.compile(r"```(?:json)?[ \t]*\r?\n([\s\S]*?)\r?\n```", re.IGNORECASE)


def parse_output(text):
    if not isinstance(text, str):
        raise ValueError("Prediction text must be a string")
    raw = schema.validate(text)
    match = FENCE.fullmatch(text.strip())
    candidate = match.group(1) if match else text
    return {"wrapper": "json_fence" if match else "none",
            "report": schema.validate(candidate) if match else raw,
            "raw_report": raw}

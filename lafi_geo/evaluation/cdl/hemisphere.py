"""Native three-field CDL plus explicit Hemisphere(A), with native export.

Signature checks cannot establish that an image really depicts a hemisphere.
"""
from __future__ import annotations
import re
from evaluation.cdl import base as native

FIELDS = native.FIELDS
compact = native.compact
expression = native.expression
parse_json = native.parse_json
EXTENSION = re.compile(r'Hemisphere\(([A-Z])\)')


def validate(text):
    try:
        value = parse_json(text)
    except (ValueError, TypeError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': False, 'errors': [str(exc)[:240]], 'cdl': None}
    stripped = {s: [] for s in FIELDS}
    errors = []
    facts = {re.sub(r'\s+', '', c) for s in ('text_cdl', 'image_cdl') for c in value[s]}
    for section in FIELDS:
        seen = set()
        for clause in value[section]:
            normalized = re.sub(r'\s+', '', clause)
            match = EXTENSION.fullmatch(normalized)
            if match:
                if section != 'image_cdl':
                    errors.append(section + ': Hemisphere belongs in image_cdl')
                if normalized in seen:
                    errors.append(section + ': Duplicate clause')
                if f'Sphere({match[1]})' not in facts:
                    errors.append(section + ': Hemisphere needs supporting Sphere(' + match[1] + ')')
            else:
                # Malformed/nested extensions remain in the native validation
                # path and fail as unknown predicates. Nothing is swallowed.
                stripped[section].append(clause)
            seen.add(normalized)
    report = native.validate(compact(stripped))
    errors.extend(report['errors'])
    return {'valid': not errors, 'schema_valid': True, 'errors': errors[:12], 'cdl': value}


def guard(text):
    candidate = text.strip()
    match = re.fullmatch(r'```(?:json)?\s*([\s\S]*?)\s*```', candidate)
    if match:
        candidate = match[1].strip()
    try:
        value = parse_json(candidate)
        normalized = compact({s: list(dict.fromkeys(re.sub(r'\s+', '', c) for c in value[s])) for s in FIELDS})
    except (ValueError, TypeError, RecursionError):
        normalized = text
    report = validate(normalized)
    return {'text': normalized if report['valid'] else text, 'valid': report['valid'],
            'changed': report['valid'] and normalized != text, 'errors': report['errors']}


def to_hilbert(text):
    """Drop only Hemisphere clauses; native output loses the explicit half type."""
    report = validate(text)
    if not report['valid']:
        raise ValueError('; '.join(report['errors']))
    value = {s: [c for c in report['cdl'][s] if not EXTENSION.fullmatch(re.sub(r'\s+', '', c))] for s in FIELDS}
    assert native.validate(compact(value))['valid']
    return value

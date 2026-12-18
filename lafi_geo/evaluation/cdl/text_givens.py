"""Preserve unrestricted text_cdl; validate construction/image geometry with v12."""
from __future__ import annotations

import re

from evaluation.cdl import liquid_roles as previous

FIELDS = previous.FIELDS
compact = previous.compact
parse_json = previous.parse_json
expression = previous.expression
_walk = previous._walk
DEFINITIONS = previous.DEFINITIONS
SYMBOL_POLICY = previous.SYMBOL_POLICY
VERSION = 'taskgeocdl-open-text-13'
TEXT_CDL_POLICY = 'open-text-givens-v1'
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS + (
    ' text_cdl is an unrestricted list of nonempty strings for textual givens. '
    'It may contain custom predicates or natural language, including units. '
    'Its syntax, signatures, references, consistency and truth are not enforced. '
    'Preserve every text string as written; unknown names have no implicit '
    'schema definition. Geometry declarations and checked geometric facts '
    'belong in construction_cdl/image_cdl. Text conditions require human '
    'review and a downstream consumer that understands open text.')


def _geometry(value):
    return {field: [] if field == 'text_cdl' else value[field] for field in FIELDS}


def validate(text):
    value = None
    try:
        value = parse_json(text)
        report = previous.validate(compact(_geometry(value)))
        # Retain the former strict check as advisory evidence only. Text must
        # never determine acceptance, even when it is not a CDL expression.
        strict = previous.validate(compact(value))
        return {**report, 'cdl': value, 'schema_version': VERSION,
                'validation_parent': previous.VERSION,
                'text_cdl_policy': TEXT_CDL_POLICY, 'text_cdl_checked': False,
                'strict_checker_schema_version': previous.VERSION,
                'strict_checker_valid': strict['valid'],
                'strict_checker_feedback': strict['errors'],
                'warnings': ['text_cdl 已保留，内容由人工核对；文本规则未作为确认条件。']
                            if value['text_cdl'] else []}
    except (ValueError, TypeError, KeyError, IndexError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': False, 'cdl': value,
                'errors': [str(exc)[:280]], 'schema_version': VERSION,
                'validation_parent': previous.VERSION,
                'text_cdl_policy': TEXT_CDL_POLICY, 'text_cdl_checked': False,
                'warnings': [], 'symbol_policy': SYMBOL_POLICY}


def guard(text):
    candidate = text.strip()
    match = re.fullmatch(r'```(?:json)?\s*([\s\S]*?)\s*```', candidate)
    if match:
        candidate = match[1].strip()
    report = validate(candidate)
    normalized = compact(report['cdl']) if report['valid'] else text
    return {'text': normalized, 'valid': report['valid'],
            'changed': normalized != text, 'errors': report['errors']}


def solver_payload(text):
    report = validate(text)
    if not report['valid']:
        raise ValueError('; '.join(report['errors']))
    value = report['cdl']
    payload = previous.solver_payload(compact(_geometry(value)))
    # Known extension names in text still receive their existing definitions;
    # natural language and custom names are preserved without inventing any.
    definitions = dict(payload['extension_definitions'])
    for clause in value['text_cdl']:
        try:
            for name, _ in _walk(expression(clause)):
                if name in DEFINITIONS:
                    definitions[name] = DEFINITIONS[name]
        except (ValueError, TypeError, RecursionError):
            continue
    return {**payload, 'cdl': value, 'schema_version': VERSION,
            'extension_definitions': definitions, 'role_conventions': ROLE_CONVENTIONS,
            'text_cdl_policy': TEXT_CDL_POLICY, 'text_cdl_checked': False,
            'scalar_symbols_scope': ['construction_cdl', 'image_cdl'],
            'unit_policy': ('Geometric scalars use one implicit common base unit. '
                            'Units written in open text_cdl must be interpreted '
                            'explicitly by the downstream consumer.')}

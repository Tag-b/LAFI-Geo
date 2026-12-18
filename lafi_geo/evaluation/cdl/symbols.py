"""Preserve printed scalar symbols, including uppercase R/L and lowercase r.

Only scalar leaves inside Equal/arithmetic expressions are variables. Predicate
arguments such as RadiusOfCircle(R) remain geometric identifiers. The frozen v9
checker receives a validation-only, injective renaming into unused lowercase
letters. Returned CDL and exported labels always contain the original symbols.
"""
from __future__ import annotations

import re
import string

from evaluation.cdl import base as native
from evaluation.cdl import standalone_solids as previous

FIELDS = previous.FIELDS
compact = previous.compact
parse_json = previous.parse_json
expression = previous.expression
DEFINITIONS = previous.DEFINITIONS
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS
VERSION = 'taskgeocdl-case-sensitive-scalars-10'
SYMBOL_POLICY = ('Single English letters in scalar positions are case-sensitive variables; '
                 'R and r are distinct. Geometric identifiers retain their own predicate roles. '
                 'Preserve printed symbols in returned CDL and training labels.')


def _visit(node, leaf, *, scalar=False):
    if isinstance(node, str):
        return leaf(node, scalar)
    name, args = node
    children_are_scalars = name == 'Equal' or name in native.OPS
    return name, [_visit(a, leaf, scalar=children_are_scalars) for a in args]


def _validation_proxy(value):
    nodes = {s: [expression(c) for c in value[s]] for s in FIELDS}
    symbols = set()

    def collect(token, scalar):
        if scalar and re.fullmatch('[A-Za-z]', token):
            symbols.add(token)
        return token

    for section in FIELDS:
        for node in nodes[section]:
            _visit(node, collect)
    upper = sorted(s for s in symbols if s.isupper())
    free = [s for s in string.ascii_lowercase if s not in symbols]
    if len(upper) > len(free):
        raise ValueError('Too many distinct scalar symbols for the legacy validation proxy')
    aliases = dict(zip(upper, free))

    def replace(token, scalar):
        return aliases.get(token, token) if scalar else token

    proxy = {s: [previous._render(_visit(n, replace)) for n in nodes[s]] for s in FIELDS}
    return proxy, sorted(symbols)


def validate(text):
    value = None
    try:
        value = parse_json(text)
        proxy, symbols = _validation_proxy(value)
        report = previous.validate(compact(proxy))
        return {**report, 'cdl': value, 'schema_version': VERSION,
            'validation_parent': previous.VERSION, 'scalar_symbols': symbols,
            'symbol_policy': SYMBOL_POLICY}
    except (ValueError, TypeError, KeyError, IndexError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': value is not None, 'cdl': value,
            'errors': [str(exc)[:280]], 'schema_version': VERSION,
            'validation_parent': previous.VERSION, 'symbol_policy': SYMBOL_POLICY}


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
    used = {n for s in FIELDS for c in report['cdl'][s] for n, _ in previous._walk(expression(c))}
    return {'cdl': report['cdl'], 'schema_version': VERSION,
        'extension_definitions': {n: DEFINITIONS[n] for n in sorted(used & DEFINITIONS.keys())},
        'quantity_units': {}, 'unit_policy': 'Native Hilbert scalars in one implicit common base unit.',
        'role_conventions': ROLE_CONVENTIONS, 'scalar_symbols': report['scalar_symbols'],
        'symbol_policy': SYMBOL_POLICY}

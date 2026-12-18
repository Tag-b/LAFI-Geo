"""Version 4 adds a cylinder with a retained three-quarter cross-section.

Validation checks the representation, not whether pixels show the asserted cut.
"""
from __future__ import annotations

import re

from evaluation.cdl import structural_relations as previous

FIELDS = previous.FIELDS
compact = previous.compact
expression = previous.expression
parse_json = previous.parse_json
VERSION = 'taskgeocdl-review-extensions-4'
PREDICATE = 'ThreeQuarterCylinder'
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS
DEFINITIONS = dict(previous.DEFINITIONS, **{
    PREDICATE: (
        'ThreeQuarterCylinder(A,B) qualifies supporting Cylinder(A,B): remove '
        'one 90-degree radial wedge along the entire axis AB, retaining one '
        'connected 270-degree (three-quarter) circular cross-section. Cylinder '
        'is parent geometry, not an additional full solid. Radius, diameter and '
        'HeightOfCylinder refer to the parent. Volume is three quarters of the '
        'parent volume. The boundary includes two three-quarter circular ends, '
        'three quarters of the curved lateral surface, and two rectangular '
        'radial cut faces, each of area radius times axis height. Total surface '
        'area is not three quarters of the parent total surface area. Cut '
        'orientation relative to other objects needs further geometric facts.'
    ),
})


def _walk(node):
    if isinstance(node, tuple):
        yield node
        for arg in node[1]:
            yield from _walk(arg)


def _prepare(value):
    facts = {re.sub(r'\s+', '', c) for s in FIELDS[1:] for c in value[s]}
    stripped = {s: [] for s in FIELDS}
    for section in FIELDS:
        seen = set()
        for raw in value[section]:
            clause = re.sub(r'\s+', '', raw)
            if clause in seen:
                raise ValueError(section + ': Duplicate clause')
            seen.add(clause)
            node = expression(clause)
            name, args = node
            if name == PREDICATE:
                if (section != 'image_cdl' or len(args) != 2 or any(
                    not isinstance(a, str) or not re.fullmatch('[A-Z]', a)
                    for a in args
                ) or args[0] == args[1]):
                    raise ValueError('Wrong signature or field: ' + PREDICATE)
                a, b = args
                if f'Cylinder({a},{b})' not in facts:
                    raise ValueError(PREDICATE + ' needs supporting Cylinder with the same identifiers')
                for other in ('HalfCylinder', 'QuarterCylinder'):
                    if f'{other}({a},{b})' in facts or f'{other}({b},{a})' in facts:
                        raise ValueError('Conflicting retained fractions on the same cylinder')
                continue
            if any(n == PREDICATE for n, _ in _walk(node)):
                raise ValueError(PREDICATE + ' cannot be nested in an expression')
            stripped[section].append(clause)
    return stripped


def validate(text):
    value = None
    try:
        value = parse_json(text)
        report = previous.validate(compact(_prepare(value)))
        return {**report, 'cdl': value, 'schema_version': VERSION}
    except (ValueError, TypeError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': value is not None,
                'errors': [str(exc)[:260]], 'cdl': value, 'schema_version': VERSION}


def guard(text):
    candidate = text.strip()
    match = re.fullmatch(r'```(?:json)?\s*([\s\S]*?)\s*```', candidate)
    if match:
        candidate = match[1].strip()
    try:
        value = parse_json(candidate)
        candidate = compact({s: list(dict.fromkeys(re.sub(r'\s+', '', c) for c in value[s]))
                             for s in FIELDS})
    except (ValueError, TypeError, RecursionError):
        candidate = text
    report = validate(candidate)
    return {'text': candidate if report['valid'] else text, 'valid': report['valid'],
            'changed': report['valid'] and candidate != text, 'errors': report['errors']}


def solver_payload(text):
    report = validate(text)
    if not report['valid']:
        raise ValueError('; '.join(report['errors']))
    used = {name for s in FIELDS for c in report['cdl'][s]
            for name, _ in _walk(expression(c))}
    partials = []
    for clause in report['cdl']['image_cdl']:
        name, args = expression(clause)
        if name == PREDICATE:
            partials.append({
                'predicate': name, 'parent': {'predicate': 'Cylinder', 'args': args},
                'retained_fraction': {'numerator': 3, 'denominator': 4},
                'retained_angle_degrees': 270, 'removed_angle_degrees': 90,
                'radial_cut_face_count': 2,
            })
    return {'cdl': report['cdl'], 'schema_version': VERSION,
            'extension_definitions': {k: v for k, v in DEFINITIONS.items() if k in used},
            'partial_solid_semantics': partials, 'role_conventions': ROLE_CONVENTIONS}


def to_hilbert(text, *, allow_lossy=False):
    report = validate(text)
    if not report['valid']:
        raise ValueError('; '.join(report['errors']))
    losses = []
    value = {s: [] for s in FIELDS}
    for section in FIELDS:
        for clause in report['cdl'][section]:
            if any(name in DEFINITIONS for name, _ in _walk(expression(clause))):
                losses.append({'section': section, 'removed_clause': clause})
            else:
                value[section].append(clause)
    if losses and not allow_lossy:
        raise ValueError('Native export loses explicit partial-solid semantics')
    return {'cdl': value, 'losses': losses, 'semantics_preserved': not losses}

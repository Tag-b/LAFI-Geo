"""V13 partial-solid extensions and stronger structural checks.

This validator checks CDL, not image agreement. Geometry/evidence audits are
separate and must never be supplied to a prediction-time validator.
"""
from __future__ import annotations
import re
from evaluation.cdl import partial_solids as previous

FIELDS = previous.FIELDS
compact = previous.compact
expression = previous.expression
parse_json = previous.parse_json
VERSION = 'taskgeocdl-review-v13-extensions-3'
DEFINITIONS = dict(previous.DEFINITIONS, **{
    'HalfCone': 'HalfCone(O,P) is one half of the right circular Cone(O,P), cut by a plane through axis OP. Cone is supporting geometry, not an extra full cone. Cone height, base radius/diameter and BusbarOfCone refer to that parent cone. Solid volume is one half of the parent volume.',
    'OppositeHemispherePair': 'OppositeHemispherePair(A,B) joins the two qualified hemispheres along one common flat plane with coincident flat-face centres. Their curved halves lie on opposite sides of this plane. Their radii need not be equal; the exposed flat annulus remains part of the boundary.',
})
ROLE_CONVENTIONS = (
    'Water-height diagrams use distinct container and liquid geometries. In an '
    'unlabelled single-cylinder water-rise diagram, A is the bottom centre, B '
    'the original surface centre, C the final surface centre and D the rim '
    'centre: AD container, AB old liquid, AC final liquid, BC added layer. '
    'h labels AB and x labels BC. A right-hand cuboid in that diagram denotes '
    'the source liquid region EFGHIJKL, not an implicitly full container. '
    'No volume conservation or equality follows from shading alone; the image '
    'must state the transfer or equal-volume condition.'
)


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
            name, args = expression(clause)
            if name in ('HalfCone', 'OppositeHemispherePair'):
                if section != 'image_cdl' or len(args) != 2 or any(
                    not isinstance(a, str) or not re.fullmatch('[A-Z]', a) for a in args
                ) or args[0] == args[1]:
                    raise ValueError('Wrong signature or field: ' + name)
                a, b = args
                if name == 'HalfCone' and f'Cone({a},{b})' not in facts:
                    raise ValueError('HalfCone needs supporting Cone with the same identifiers')
                if name == 'OppositeHemispherePair' and any(
                    f'Hemisphere({x})' not in facts for x in args
                ):
                    raise ValueError('OppositeHemispherePair needs two supporting hemispheres')
                continue
            if name in ('Cuboid', 'Cube'):
                if len(args) == 1 and isinstance(args[0], str) and len(set(args[0])) != 8:
                    raise ValueError(name + ' needs eight distinct vertices')
            if name in ('RightTriangularPrism', 'TriangularPrism'):
                if all(isinstance(a, str) for a in args) and len(set(''.join(args))) != 6:
                    raise ValueError(name + ' needs six distinct vertices')
            if name == 'Shape' and len(args) >= 3 and all(isinstance(a, str) for a in args):
                if len(set(a[0] for a in args)) != len(args):
                    raise ValueError('Polygon Shape repeats a vertex')
            stripped[section].append(clause)
    return stripped


def validate(text):
    value = None
    try:
        value = parse_json(text)
        result = previous.validate(compact(_prepare(value)))
        return {**result, 'cdl': value, 'schema_version': VERSION}
    except (ValueError, TypeError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': value is not None, 'cdl': value,
                'errors': [str(exc)[:260]], 'schema_version': VERSION}


def guard(text):
    candidate = text.strip()
    match = re.fullmatch(r'\x60\x60\x60(?:json)?\s*([\s\S]*?)\s*\x60\x60\x60', candidate)
    if match:
        candidate = match[1].strip()
    try:
        value = parse_json(candidate)
        candidate = compact({s: list(dict.fromkeys(re.sub(r'\s+', '', c) for c in value[s])) for s in FIELDS})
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
            for name, _ in previous._walk(expression(c))}
    return {'cdl': report['cdl'], 'schema_version': VERSION,
            'extension_definitions': {k: v for k, v in DEFINITIONS.items() if k in used},
            'role_conventions': ROLE_CONVENTIONS}


def to_hilbert(text, *, allow_lossy=False):
    result = validate(text)
    if not result['valid']:
        raise ValueError('; '.join(result['errors']))
    losses = []
    value = {s: [] for s in FIELDS}
    for s in FIELDS:
        for clause in result['cdl'][s]:
            if any(name in DEFINITIONS for name, _ in previous._walk(expression(clause))):
                losses.append({'section': s, 'removed_clause': clause})
            else:
                value[s].append(clause)
    if losses and not allow_lossy:
        raise ValueError('Native export loses explicit partial-solid semantics')
    return {'cdl': value, 'losses': losses, 'semantics_preserved': not losses}

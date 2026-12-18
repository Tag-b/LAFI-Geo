"""Standalone partial cylinders/cones; legacy parents exist only during checking."""
from __future__ import annotations

import re

from evaluation.cdl import text_givens as previous

FIELDS = previous.FIELDS
compact = previous.compact
parse_json = previous.parse_json
expression = previous.expression
_walk = previous._walk
SYMBOL_POLICY = previous.SYMBOL_POLICY
TEXT_CDL_POLICY = previous.TEXT_CDL_POLICY
VERSION = 'taskgeocdl-standalone-partial-solids-14'
PARTIALS = {'HalfCylinder': 'Cylinder', 'QuarterCylinder': 'Cylinder',
            'ThreeQuarterCylinder': 'Cylinder', 'HalfCone': 'Cone'}
DEFINITIONS = {**previous.DEFINITIONS,
    'HalfCylinder': 'HalfCylinder(O,P) directly declares one solid semicylinder cut through its axis OP. Do not also declare Cylinder(O,P) or Cylinder(P,O). RadiusOfCircle, DiameterOfCircle and HeightOfCylinder retain their signatures. Volume is half the corresponding full circular cylinder; surface area includes the rectangular cut face.',
    'QuarterCylinder': 'QuarterCylinder(O,P) directly declares the retained 90-degree quarter cylinder bounded by two perpendicular axial cut planes. Do not also declare its full Cylinder. RadiusOfCircle, DiameterOfCircle and HeightOfCylinder retain their signatures. Volume is one quarter of the corresponding full cylinder; surface area includes both radial cut faces.',
    'ThreeQuarterCylinder': 'ThreeQuarterCylinder(O,P) directly declares a retained 270-degree cylinder after removing one 90-degree quadrant. Do not also declare its full Cylinder. RadiusOfCircle, DiameterOfCircle and HeightOfCylinder retain their signatures. Volume is three quarters of the corresponding full cylinder; surface area includes both exposed radial cut faces.',
    'HalfCone': 'HalfCone(O,P) directly declares a solid half cone cut through its axis, with base centre O and apex P. Do not also declare Cone(O,P). RadiusOfCircle, DiameterOfCircle, HeightOfCone and BusbarOfCone retain their signatures. Volume is half the corresponding full cone; surface area includes the triangular cut face.'}
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS + (
    ' HalfCylinder, QuarterCylinder, ThreeQuarterCylinder and HalfCone are '
    'standalone entities. A full solid with the same physical axis is forbidden. '
    'An unrelated full solid with different identifiers is retained. Fractions '
    'name the retained material, not the removed part. Geometry attributes keep '
    'their existing names; volume/surface interpretation uses the partial type.')


def _key(parent, args):
    return (parent, tuple(sorted(args)) if parent == 'Cylinder' else tuple(args))


def _validation_proxy(value):
    nodes = {field: [expression(c) for c in value[field]]
             for field in ('construction_cdl', 'image_cdl')}
    if any(not isinstance(node, tuple) for clauses in nodes.values() for node in clauses):
        raise ValueError('Geometric clauses must be predicate expressions')
    full = {_key(name, args) for field in nodes for name, args in nodes[field]
            if name in ('Cylinder', 'Cone') and len(args) == 2
            and all(isinstance(a, str) for a in args)}
    partials = {}
    added = []
    for field, clauses in nodes.items():
        for name, args in clauses:
            if name in PARTIALS:
                if (field != 'image_cdl' or len(args) != 2 or any(
                        not isinstance(a, str) or not re.fullmatch('[A-Z]', a) for a in args)
                        or args[0] == args[1]):
                    raise ValueError(name + ' needs two distinct uppercase identifiers in image_cdl')
                parent = PARTIALS[name]
                key = _key(parent, args)
                if key in full:
                    raise ValueError('Use only ' + name + '(' + ','.join(args) +
                                     '); the same-axis ' + parent + ' declaration is redundant')
                if key in partials:
                    raise ValueError('Duplicate or conflicting partial solids on the same axis')
                partials[key] = name
                added.append(parent + '(' + ','.join(args) + ')')
            elif any(n in PARTIALS for n, _ in _walk((name, args))):
                raise ValueError('Partial solids cannot be nested in expressions')
    proxy = {field: list(value[field]) for field in FIELDS}
    proxy['image_cdl'] += added
    return proxy


def validate(text):
    value = None
    try:
        value = parse_json(text)
        report = previous.validate(compact(_validation_proxy(value)))
        return {**report, 'cdl': value, 'schema_version': VERSION,
                'validation_parent': previous.VERSION}
    except (ValueError, TypeError, KeyError, IndexError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': value is not None, 'cdl': value,
                'errors': [str(exc)[:280]], 'schema_version': VERSION,
                'validation_parent': previous.VERSION, 'symbol_policy': SYMBOL_POLICY,
                'text_cdl_policy': TEXT_CDL_POLICY, 'text_cdl_checked': False, 'warnings': []}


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
    payload = previous.solver_payload(compact(_validation_proxy(report['cdl'])))
    return {**payload, 'cdl': report['cdl'], 'schema_version': VERSION,
            'extension_definitions': {name: DEFINITIONS[name] for name in payload['extension_definitions']},
            'role_conventions': ROLE_CONVENTIONS}

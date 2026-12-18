"""Standalone Hemisphere entities, without a redundant same-name Sphere.

The legacy parent is constructed in memory for v8 validation only. It never
appears in returned CDL, training exports, guard output or solver payloads.
"""
from __future__ import annotations

import re
from evaluation.cdl import scalar_notation as previous

FIELDS = previous.FIELDS
compact = previous.compact
expression = previous.expression
parse_json = previous.parse_json
UNITS = previous.UNITS
_walk = previous._walk
_render = previous._render
VERSION = 'taskgeocdl-standalone-hemisphere-9'
DEFINITIONS = {**previous.DEFINITIONS,
    'Hemisphere': 'Hemisphere(O) directly declares one solid half ball, with its centre on its flat circular boundary. Do not also declare Sphere(O). RadiusOfSphere(O), DiameterOfSphere(O), IsCentreOfSphere and Cospherical retain their existing signatures for this spherical region; the solid is a hemisphere, not a complete ball. Cut orientation needs the image or further relations.',
    'OppositeHemispherePair': 'OppositeHemispherePair(A,B) joins two directly declared Hemisphere entities at a common flat plane with coincident flat-face centres and opposite curved halves. Their radii need not be equal. No Sphere parent declarations are needed.',
    'RemovedSphereFromCube': 'RemovedSphereFromCube(ABCDEFGH,O) subtracts the declared Sphere(O) or Hemisphere(O) region from the cube. When O is a Hemisphere, subtract only that half ball and do not add a Sphere(O) declaration. Cut placement and orientation need the image or further relations.'}
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS + ' Hemisphere is a standalone solid. A same-name Sphere and Hemisphere pair is forbidden; unrelated complete spheres remain Sphere.'


def standalone_hemispheres(value):
    """Explicit migration of legacy labels; validation itself never repairs them."""
    halves = {m[1] for s in FIELDS for c in value[s]
              if (m := re.fullmatch(r'Hemisphere\(([A-Z])\)', re.sub(r'\s+', '', c)))}
    parents = {f'Sphere({n})' for n in halves}
    return {s: [c for c in value[s] if re.sub(r'\s+', '', c) not in parents] for s in FIELDS}


def _validation_proxy(value):
    halves = set()
    facts = {re.sub(r'\s+', '', c) for s in FIELDS for c in value[s]}
    for s in FIELDS:
        for c in value[s]:
            name, args = expression(c)
            if name == 'Hemisphere':
                if s != 'image_cdl' or len(args) != 1 or not isinstance(args[0], str) or not re.fullmatch('[A-Z]', args[0]):
                    raise ValueError('Hemisphere needs one uppercase identifier in image_cdl')
                if f'Sphere({args[0]})' in facts:
                    raise ValueError('Use only Hemisphere('+args[0]+'); same-name Sphere is redundant')
                halves.add(args[0])
    proxy = {s: list(value[s]) for s in FIELDS}
    proxy['image_cdl'].extend(f'Sphere({n})' for n in sorted(halves))
    return proxy


def validate(text):
    value = None
    try:
        value = parse_json(text)
        report = previous.validate(compact(_validation_proxy(value)))
        return {**report, 'cdl': value, 'schema_version': VERSION}
    except (ValueError, TypeError, KeyError, IndexError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': value is not None, 'errors': [str(exc)[:280]],
                'cdl': value, 'schema_version': VERSION}


def guard(text):
    candidate = text.strip()
    match = re.fullmatch(r'```(?:json)?\s*([\s\S]*?)\s*```', candidate)
    if match:
        candidate = match[1].strip()
    report = validate(candidate)
    normalized = compact(report['cdl']) if report['valid'] else text
    return {'text': normalized, 'valid': report['valid'], 'changed': normalized != text, 'errors': report['errors']}


def solver_payload(text):
    report = validate(text)
    if not report['valid']:
        raise ValueError('; '.join(report['errors']))
    used = {n for s in FIELDS for c in report['cdl'][s] for n, _ in _walk(expression(c))}
    return {'cdl': report['cdl'], 'schema_version': VERSION,
            'extension_definitions': {n: DEFINITIONS[n] for n in sorted(used & DEFINITIONS.keys())},
            'quantity_units': {}, 'unit_policy': 'Native Hilbert scalars in one implicit common base unit; printed units remain outside CDL.',
            'role_conventions': ROLE_CONVENTIONS}


def to_hilbert(text, *, allow_lossy=False):
    report = validate(text)
    if not report['valid']:
        raise ValueError('; '.join(report['errors']))
    if any(n == 'Hemisphere' for s in FIELDS for c in report['cdl'][s] for n, _ in _walk(expression(c))):
        raise ValueError('Standalone Hemisphere needs the extension solver payload; native Hilbert cannot preserve this solid type')
    return previous.to_hilbert(text, allow_lossy=allow_lossy)

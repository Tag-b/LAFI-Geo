"""Add spherical wedges without changing the frozen v9/v10 contracts.

Sphere declarations used by the parent checker exist only in a validation
proxy. Returned labels and solver payloads retain the declared quarter solid.
"""
from __future__ import annotations

import re

from evaluation.cdl import symbols as previous

FIELDS = previous.FIELDS
compact = previous.compact
parse_json = previous.parse_json
expression = previous.expression
SYMBOL_POLICY = previous.SYMBOL_POLICY
VERSION = 'taskgeocdl-standalone-quarter-sphere-11'
DEFINITIONS = {**previous.DEFINITIONS,
    'QuarterSphere': (
        'QuarterSphere(O) directly declares one solid quarter ball: the part '
        'between two perpendicular planes through its centre O, with a '
        '90-degree dihedral angle. Do not also declare Sphere(O) or '
        'Hemisphere(O). RadiusOfSphere(O), DiameterOfSphere(O), '
        'IsCentreOfSphere and Cospherical keep their existing signatures for '
        'this spherical region. Volume is pi*r^3/3; curved surface area is '
        'pi*r^2. Its two flat faces are semicircles, whose combined area is '
        'pi*r^2. Cut placement and orientation need the image or further '
        'relations; the fraction alone gives no radius or host dimensions.'),
    'RemovedSphereFromCuboid': (
        'RemovedSphereFromCuboid(ABCDEFGH,O) denotes the declared Cube or '
        'Cuboid minus its intersection with the declared Sphere(O), '
        'Hemisphere(O) or QuarterSphere(O) solid. Subtract only that declared '
        'region, not a whole ball when a partial ball is declared. Both the '
        'host and cutter must be declared separately. The cutter is removed '
        'material, not an additional remaining solid. Placement, orientation '
        'and exposed surface areas need the image or further relations. '
        'Host edges do not imply a sphere radius or diameter.'),
    'RemovedSphereFromCube': (
        'RemovedSphereFromCube(ABCDEFGH,O) subtracts the declared Sphere(O), '
        'Hemisphere(O) or QuarterSphere(O) region from the declared Cube. '
        'Subtract only that declared spherical region. Cut placement and '
        'orientation need the image or further relations.')}
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS + (
    ' QuarterSphere is a standalone quarter ball in image_cdl. Same-name '
    'Sphere/Hemisphere declarations are forbidden. RemovedSphereFromCuboid '
    'is an image_cdl subtraction role, with a declared Cube/Cuboid host and '
    'a separately declared complete or partial spherical cutter.')
_ROOTS = {'QuarterSphere', 'RemovedSphereFromCuboid'}


def _walk(node):
    if isinstance(node, tuple):
        yield node
        for arg in node[1]:
            yield from _walk(arg)


def _validation_proxy(value):
    normalized = {s: [re.sub(r'\s+', '', c) for c in value[s]] for s in FIELDS}
    facts = set(normalized['image_cdl'])
    all_facts = {c for s in FIELDS for c in normalized[s]}
    proxy = {s: [] for s in FIELDS}
    for section in FIELDS:
        seen = set()
        for clause in normalized[section]:
            if clause in seen:
                raise ValueError(section + ': Duplicate clause')
            seen.add(clause)
            node = expression(clause)
            if isinstance(node, tuple) and node[0] in _ROOTS:
                name, args = node
                lengths = [1] if name == 'QuarterSphere' else [8, 1]
                if (section != 'image_cdl' or len(args) != len(lengths)
                        or any(not isinstance(a, str) or not re.fullmatch('[A-Z]+', a)
                               for a in args) or [len(a) for a in args] != lengths):
                    raise ValueError(name + ' has wrong signature or field; use image_cdl')
                if name == 'QuarterSphere':
                    centre = args[0]
                    if any(f'{kind}({centre})' in all_facts
                           for kind in ('Sphere', 'Hemisphere')):
                        raise ValueError('Use only QuarterSphere(' + centre
                                         + '); same-name Sphere/Hemisphere conflicts')
                    proxy[section].append(f'Sphere({centre})')
                else:
                    host, centre = args
                    if len(set(host)) != 8 or not any(
                            f'{kind}({host})' in facts for kind in ('Cube', 'Cuboid')):
                        raise ValueError(name + ' needs its declared Cube/Cuboid host')
                    if not any(f'{kind}({centre})' in facts
                               for kind in ('Sphere', 'Hemisphere', 'QuarterSphere')):
                        raise ValueError(name + ' needs its declared spherical cutter')
                continue
            if any(name in _ROOTS for name, _ in _walk(node)):
                raise ValueError('QuarterSphere/subtraction cannot be nested in an expression')
            proxy[section].append(clause)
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
    used = {n for s in FIELDS for c in report['cdl'][s] for n, _ in _walk(expression(c))}
    return {'cdl': report['cdl'], 'schema_version': VERSION,
            'extension_definitions': {n: DEFINITIONS[n] for n in sorted(used & DEFINITIONS.keys())},
            'quantity_units': {}, 'unit_policy': 'Native Hilbert scalars in one implicit common base unit.',
            'role_conventions': ROLE_CONVENTIONS, 'scalar_symbols': report['scalar_symbols'],
            'symbol_policy': SYMBOL_POLICY}

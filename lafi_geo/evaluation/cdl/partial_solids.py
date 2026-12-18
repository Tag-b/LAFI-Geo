"""Versioned partial-solid/area extensions with explicit lossy native export.

This validates declarations and roles, never agreement with pixels or answers.
"""
from __future__ import annotations

import re
from evaluation.cdl import hemisphere as previous

FIELDS = previous.FIELDS
compact = previous.compact
expression = previous.expression
parse_json = previous.parse_json
VERSION = 'taskgeocdl-review-v10-extensions-2'
DEFINITIONS = {
    'Hemisphere': 'Hemisphere(O) is the solid half ball with centre O on its flat circular boundary; Sphere(O) supplies the parent ball, not an additional full ball.',
    'HalfCylinder': 'HalfCylinder(O,P) is one half of the right circular Cylinder(O,P), cut by a plane through its axis OP; supporting Cylinder is its parent, not an extra solid.',
    'QuarterCylinder': 'QuarterCylinder(O,P) is one quarter of the right circular Cylinder(O,P), cut by two perpendicular planes through OP; supporting Cylinder is its parent, not an extra solid.',
    'SimilarBetweenSphere': 'SimilarBetweenSphere(A,B) explicitly records stated similarity of the two supporting Sphere entities. It is not a length equality or an additional object.',
    'AreaOfPolygon': 'AreaOfPolygon(ABCDE) is the area of the simple planar polygon whose ordered boundary ABCDE is declared by Shape. Use native triangle/quadrilateral attributes for 3/4 vertices. It is not surface area of the prism.',
    'RemovedSphereFromCube': 'RemovedSphereFromCube(ABCDEFGH,O) denotes the cube minus its intersection with the named spherical solid. A Hemisphere(O) qualifier restricts the cutter to the specified half ball. Cube+Sphere alone does not imply subtraction. Positions/cut orientation still require the image or further relations.',
}
_ROOTS = {'HalfCylinder': [1, 1], 'QuarterCylinder': [1, 1],
          'SimilarBetweenSphere': [1, 1], 'RemovedSphereFromCube': [8, 1]}


def _cycle(vertices):
    return min(vertices[i:] + vertices[:i] for vertices in (vertices, vertices[::-1]) for i in range(len(vertices)))


def _walk(node):
    if isinstance(node, tuple):
        yield node
        for item in node[1]:
            yield from _walk(item)


def _prepare(value):
    normalized = {s: [re.sub(r'\s+', '', c) for c in value[s]] for s in FIELDS}
    facts = {c for section in ('text_cdl', 'image_cdl') for c in normalized[section]}
    boundaries = set()
    for clause in normalized['construction_cdl']:
        node = expression(clause)
        if isinstance(node, tuple) and node[0] == 'Shape':
            edges = node[1]
            if all(isinstance(e, str) and re.fullmatch('[A-Z]{2}', e) for e in edges):
                if len(edges) >= 3 and all(a[1] == b[0] for a, b in zip(edges, edges[1:] + edges[:1])):
                    vertices = ''.join(e[0] for e in edges)
                    if len(set(vertices)) == len(vertices):
                        boundaries.add(_cycle(vertices))
    partials = {}
    for fact in facts:
        match = re.fullmatch(r'(HalfCylinder|QuarterCylinder)\(([A-Z]),([A-Z])\)', fact)
        if match:
            key = (match[2], match[3])
            other = partials.setdefault(key, match[1])
            if other != match[1]:
                raise ValueError('Conflicting half/quarter qualifiers on the same cylinder')

    def rewrite(node, *, scalar=False):
        if not isinstance(node, tuple):
            return node
        name, args = node
        if name == 'AreaOfPolygon':
            if not scalar or len(args) != 1 or not isinstance(args[0], str):
                raise ValueError('AreaOfPolygon must be a scalar with one ordered vertex string')
            vertices = args[0]
            if not re.fullmatch('[A-Z]{5,26}', vertices) or len(set(vertices)) != len(vertices):
                raise ValueError('AreaOfPolygon needs 5..26 distinct uppercase vertices')
            if _cycle(vertices) not in boundaries:
                raise ValueError('AreaOfPolygon needs a matching closed ordered Shape boundary')
            # Temporary validation proxy only; never exported or used as a target.
            return ('AreaOfQuadrilateral', [vertices[:4]])
        if name in _ROOTS:
            raise ValueError('Extension relation/entity cannot be nested in an expression')
        return name, [rewrite(a, scalar=(name == 'Equal' or name in previous.native.OPS)) for a in args]

    def render(node):
        return node if isinstance(node, str) else node[0] + '(' + ','.join(render(x) for x in node[1]) + ')'

    stripped = {s: [] for s in FIELDS}
    for section in FIELDS:
        seen = set()
        for clause in normalized[section]:
            if clause in seen:
                raise ValueError(section + ': Duplicate clause')
            seen.add(clause)
            node = expression(clause)
            if isinstance(node, tuple) and node[0] in _ROOTS:
                name, args = node
                if section == 'construction_cdl':
                    raise ValueError(name + ' is not a construction predicate')
                if not all(isinstance(a, str) and re.fullmatch('[A-Z]+', a) for a in args) or [len(a) for a in args] != _ROOTS[name]:
                    raise ValueError('Wrong extension signature: ' + name)
                if name in ('HalfCylinder', 'QuarterCylinder'):
                    a, b = args
                    if section != 'image_cdl' or a == b or f'Cylinder({a},{b})' not in facts:
                        raise ValueError(name + ' needs distinct centres, supporting Cylinder, and image_cdl role')
                elif name == 'SimilarBetweenSphere':
                    a, b = args
                    if a == b or any(f'Sphere({x})' not in facts for x in args):
                        raise ValueError('SimilarBetweenSphere needs two distinct supporting Sphere entities')
                else:
                    cube, sphere = args
                    if len(set(cube)) != 8 or sphere in cube or f'Cube({cube})' not in facts or f'Sphere({sphere})' not in facts:
                        raise ValueError('RemovedSphereFromCube needs disjoint identifiers and supporting Cube/Sphere')
                continue
            stripped[section].append(render(rewrite(node)))
    return stripped


def validate(text):
    value = None
    try:
        value = parse_json(text)
        report = previous.validate(compact(_prepare(value)))
        return {**report, 'cdl': value, 'schema_version': VERSION}
    except (ValueError, TypeError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': value is not None, 'errors': [str(exc)[:260]],
                'cdl': value, 'schema_version': VERSION}


def guard(text):
    candidate = text.strip()
    match = re.fullmatch(r'```(?:json)?\s*([\s\S]*?)\s*```', candidate)
    if match:
        candidate = match[1].strip()
    try:
        value = parse_json(candidate)
        candidate = compact({s: list(dict.fromkeys(re.sub(r'\s+', '', c) for c in value[s])) for s in FIELDS})
    except (ValueError, TypeError, RecursionError):
        candidate = text
    result = validate(candidate)
    return {'text': candidate if result['valid'] else text, 'valid': result['valid'],
            'changed': result['valid'] and candidate != text, 'errors': result['errors']}


def to_hilbert(text, *, allow_lossy=False):
    report = validate(text)
    if not report['valid']:
        raise ValueError('; '.join(report['errors']))
    value = {s: [] for s in FIELDS}
    losses = []
    for section in FIELDS:
        for clause in report['cdl'][section]:
            if any(name in DEFINITIONS for name, _ in _walk(expression(clause))):
                losses.append({'section': section, 'removed_clause': clause})
            else:
                value[section].append(clause)
    if losses and not allow_lossy:
        raise ValueError('Native export loses explicit semantics; pass allow_lossy=True and retain the losses report')
    assert previous.native.validate(compact(value))['valid']
    return {'cdl': value, 'losses': losses, 'semantics_preserved': not losses}


def solver_payload(text):
    report = validate(text)
    if not report['valid']:
        raise ValueError('; '.join(report['errors']))
    used = {name for section in FIELDS for clause in report['cdl'][section] for name, _ in _walk(expression(clause))}
    return {'cdl': report['cdl'], 'schema_version': VERSION,
            'extension_definitions': {name: meaning for name, meaning in DEFINITIONS.items() if name in used}}

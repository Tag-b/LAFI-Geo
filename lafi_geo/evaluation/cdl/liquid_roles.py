"""Add LiquidInCylinder without rewriting frozen training schemas or labels."""
from __future__ import annotations

import math
import re

from evaluation.cdl import spherical_wedges as previous
from evaluation.cdl import liquid_units as numeric

FIELDS = previous.FIELDS
compact = previous.compact
parse_json = previous.parse_json
expression = previous.expression
_walk = previous._walk
SYMBOL_POLICY = previous.SYMBOL_POLICY
VERSION = 'taskgeocdl-liquid-in-cylinder-12'
PREDICATE = 'LiquidInCylinder'
DEFINITIONS = {**previous.DEFINITIONS, PREDICATE: (
    'LiquidInCylinder(A,B,A,D) identifies liquid Cylinder(A,B) inside its '
    'upright right circular container Cylinder(A,D). Parameters are '
    '(liquid bottom centre, liquid surface centre, container bottom centre, '
    'container rim centre), with the same actual bottom identifier. Both '
    'supporting cylinders must be declared in image_cdl. The liquid occupies '
    'the full common circular cross-section from the shared bottom to its '
    'surface; the centres are coaxial and ordered bottom, surface, rim. '
    'Its depth cannot exceed the container height. Full fill may use the '
    'same surface and rim identifier, as LiquidInCylinder(A,D,A,D). These '
    'are liquid/container roles, not two disjoint physical containers. '
    'Several such facts may describe different depicted liquid states of '
    'one container. LiquidLevelRise separately relates old and new states; '
    'this role alone asserts neither a rise, a transfer, nor equal volumes '
    'between different containers. Unprinted dimensions stay unknown.')}
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS + (
    ' LiquidInCylinder is an image_cdl role with four single uppercase '
    'identifiers, liquid endpoints first and container endpoints second. '
    'Bottom identifiers must match. For a partial fill, explicitly declare '
    'the ordered collinear bottom/surface/rim axis. Full fill may reuse the '
    'container cylinder; never duplicate its declaration.')


def _validation_proxy(value):
    normalized = {s: [re.sub(r'\s+', '', c) for c in value[s]] for s in FIELDS}
    facts = set(normalized['image_cdl'])
    axes = [args[0] for clause in normalized['construction_cdl']
            for name, args in _walk(expression(clause))
            if name == 'Collinear' and len(args) == 1 and isinstance(args[0], str)]
    proxy = {s: [] for s in FIELDS}
    for section in FIELDS:
        seen = set()
        for clause in normalized[section]:
            if clause in seen:
                raise ValueError(section + ': Duplicate clause')
            seen.add(clause)
            node = expression(clause)
            if isinstance(node, tuple) and node[0] == PREDICATE:
                args = node[1]
                if (section != 'image_cdl' or len(args) != 4 or any(
                        not isinstance(a, str) or not re.fullmatch('[A-Z]', a) for a in args)):
                    raise ValueError(PREDICATE + ' needs four uppercase identifiers in image_cdl')
                bottom, surface, base, rim = args
                if bottom != base or bottom in (surface, rim):
                    raise ValueError(PREDICATE + ' needs the same actual bottom and nondegenerate cylinders')
                if any(f'Cylinder({a},{b})' not in facts
                       for a, b in ((bottom, surface), (base, rim))):
                    raise ValueError(PREDICATE + ' needs its declared liquid and container cylinders')
                if any(f'{kind}({a},{b})' in facts or f'{kind}({b},{a})' in facts
                       for kind in ('HalfCylinder', 'QuarterCylinder', 'ThreeQuarterCylinder')
                       for a, b in ((bottom, surface), (base, rim))):
                    raise ValueError(PREDICATE + ' currently requires full circular cross-sections')
                if surface != rim:
                    if not any(all(k in axis for k in (bottom, surface, rim)) and
                               (axis.index(bottom) < axis.index(surface) < axis.index(rim) or
                                axis.index(bottom) > axis.index(surface) > axis.index(rim))
                               for axis in axes):
                        raise ValueError(PREDICATE + ' needs an ordered collinear bottom/surface/rim axis')
                continue
            if any(name == PREDICATE for name, _ in _walk(node)):
                raise ValueError(PREDICATE + ' cannot be nested in an expression')
            proxy[section].append(clause)
    return proxy


def _check_depths(value):
    """Compare known depths using native attribute aliases and scalar arithmetic.

    Unknown symbolic dimensions remain unknown. Parent validation has already
    checked numeric consistency, units, positive dimensions and geometry roles.
    """
    nodes = [expression(c) for s in FIELDS[1:] for c in value[s]]
    if not any(name == PREDICATE for name, _ in nodes):
        return
    classes = numeric._Classes()
    equalities = [args for name, args in nodes if name == 'Equal']
    for left, right in equalities:
        a, b = numeric._measure(left), numeric._measure(right)
        if a and b and a[1] == b[1]:
            classes.union(a[0], b[0])
    known = {}

    def evaluate(node):
        if isinstance(node, str):
            if node == 'pi':
                return math.pi
            try:
                return float(node)
            except ValueError:
                return known.get('scalar:' + node)
        measure = numeric._measure(node)
        if measure:
            v = known.get(classes.find(measure[0]))
            return None if v is None else v * measure[1]
        name, args = node
        values = [evaluate(a) for a in args]
        if any(v is None for v in values):
            return None
        if name == 'Add': return values[0] + values[1]
        if name == 'Sub': return values[0] - values[1]
        if name == 'Mul': return values[0] * values[1]
        if name == 'Div': return values[0] / values[1]
        if name == 'Pow': return values[0] ** values[1]
        if name == 'Sqrt': return math.sqrt(values[0])
        return None

    for _ in range(len(equalities) + 1):
        before = len(known)
        for left, right in equalities:
            for target, source in ((left, right), (right, left)):
                number = evaluate(source)
                if number is None:
                    continue
                measure = numeric._measure(target)
                if measure:
                    known[classes.find(measure[0])] = number / measure[1]
                elif isinstance(target, str) and re.fullmatch('[A-Za-z]', target):
                    known['scalar:' + target] = number
        if len(known) == before:
            break
    for name, args in nodes:
        if name != PREDICATE:
            continue
        liquid = evaluate(('HeightOfCylinder', args[:2]))
        container = evaluate(('HeightOfCylinder', args[2:]))
        if liquid is not None and container is not None and liquid > container and not math.isclose(
                liquid, container, rel_tol=1e-6, abs_tol=1e-6):
            raise ValueError('Liquid depth exceeds its cylinder container height')


def validate(text):
    value = None
    try:
        value = parse_json(text)
        report = previous.validate(compact(_validation_proxy(value)))
        if report['valid']:
            _check_depths(value)
        return {**report, 'cdl': value, 'schema_version': VERSION,
                'validation_parent': previous.VERSION}
    except (ValueError, TypeError, KeyError, IndexError, OverflowError, ZeroDivisionError, RecursionError) as exc:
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

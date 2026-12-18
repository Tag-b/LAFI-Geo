"""Hilbert three-field JSON/GDL checks without reference answers or coordinates.

Checks syntax, signatures and declared identifiers. Passing these checks does
not establish that a prediction agrees with the image or solves the problem.
"""
from __future__ import annotations

from functools import lru_cache
import json
from pathlib import Path
import re

FIELDS = ('construction_cdl', 'text_cdl', 'image_cdl')
GDL = Path(__file__).resolve().parent / 'predicate_GDL.json'
OPS = {'Add': 2, 'Sub': 2, 'Mul': 2, 'Div': 2, 'Pow': 2, 'Sqrt': 1}
CONSTRUCTION = {'Shape', 'Collinear', 'Coplanar', 'Cocircular', 'Cospherical'}


def compact(value):
    return json.dumps(value, ensure_ascii=False, separators=(',', ':'))


def _pairs(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('Duplicate JSON key: ' + key)
        result[key] = value
    return result


def parse_json(text):
    value = json.loads(text, object_pairs_hook=_pairs,
                       parse_constant=lambda s: (_ for _ in ()).throw(ValueError('Invalid JSON constant: ' + s)))
    if not isinstance(value, dict) or set(value) != set(FIELDS):
        raise ValueError('Return exactly construction_cdl, text_cdl, image_cdl')
    for section in FIELDS:
        if not isinstance(value[section], list) or not all(isinstance(c, str) and c.strip() for c in value[section]):
            raise ValueError(section + ' must be a list of nonempty CDL strings')
    return {s: value[s] for s in FIELDS}


def expression(text):
    text = re.sub(r'\s+', '', text)
    if len(text) > 16000:
        raise ValueError('CDL clause is too long')

    def parse(pos, depth=0):
        if depth > 40:
            raise ValueError('CDL nesting is too deep')
        match = re.match(r'(?:[A-Za-z][A-Za-z0-9_]*|-?\d+(?:\.\d+)?)', text[pos:])
        if not match:
            raise ValueError('Invalid CDL token at ' + str(pos))
        name = match[0]; pos += len(name)
        if pos == len(text) or text[pos] != '(':
            return name, pos
        pos += 1; args = []
        while True:
            child, pos = parse(pos, depth + 1); args.append(child)
            if pos >= len(text):
                raise ValueError('Unclosed CDL expression')
            if text[pos] == ')':
                return (name, args), pos + 1
            if text[pos] != ',':
                raise ValueError('Expected comma or closing parenthesis')
            pos += 1
    node, end = parse(0)
    if end != len(text):
        raise ValueError('Trailing CDL tokens')
    return node


@lru_cache(maxsize=1)
def signatures():
    data = json.loads(GDL.read_text('utf-8'))
    result = {}; entities = set(); attributes = set()
    for section in ('Entity', 'Relation', 'Attribution'):
        for sig in data[section]:
            name, args = expression(sig)
            result[name] = [len(a) for a in args]
            if section == 'Entity': entities.add(name)
            if section == 'Attribution': attributes.add(name)
    for name, count in {'Point': 1, 'Line': 2, 'Plane': 1, 'Arc': 3, 'Angle': 3, 'Circle': 1, 'Sphere': 1}.items():
        result[name] = [count]; entities.add(name)
    return result, entities, attributes


def _names(args):
    return all(isinstance(a, str) and re.fullmatch('[A-Z]+', a) for a in args)


def check_node(node, *, scalar=False):
    sigs, _, attributes = signatures()
    if isinstance(node, str):
        if not scalar or not re.fullmatch(r'(?:-?\d+(?:\.\d+)?|pi|x|y|z|r|h|t|l)', node):
            raise ValueError('Invalid scalar or bare predicate: ' + node)
        return
    name, args = node
    if name == 'Equal' or name in OPS:
        if (name == 'Equal' and scalar) or (name in OPS and not scalar):
            raise ValueError('Wrong equation/arithmetic role: ' + name)
        expected = 2 if name == 'Equal' else OPS[name]
        if len(args) != expected or (name == 'Equal' and not isinstance(args[0], tuple)):
            raise ValueError('Invalid arithmetic arity: ' + name)
        for a in args: check_node(a, scalar=True)
    elif name in CONSTRUCTION or name in ('Polygon', 'Polyhedron'):
        if scalar or not _names(args): raise ValueError('Invalid construction arguments: ' + name)
        if name == 'Shape':
            if len(args) < 2 or any(len(a) != 2 for a in args) or any(a[1] != b[0] for a, b in zip(args, args[1:]+args[:1])):
                raise ValueError('Shape edges must form a closed boundary')
        elif name in ('Collinear', 'Polygon'):
            if len(args) != 1 or len(args[0]) < (3 if name == 'Polygon' else 2): raise ValueError('Invalid ' + name)
        elif name == 'Coplanar':
            if len(args) != 2 or len(args[0]) != 1 or len(args[1]) < 3: raise ValueError('Invalid Coplanar')
        elif name in ('Cocircular', 'Cospherical'):
            if len(args) not in (1, 2) or len(args[0]) != 1: raise ValueError('Invalid ' + name)
    else:
        if name not in sigs or not _names(args) or [len(a) for a in args] != sigs[name]:
            raise ValueError('Unknown predicate or wrong signature: ' + name)
        if scalar != (name in attributes):
            raise ValueError('Wrong predicate/expression role: ' + name)


def _walk(node):
    if isinstance(node, tuple):
        yield node
        for a in node[1]: yield from _walk(a)


def validate(text):
    errors = []; value = None
    try:
        value = parse_json(text)
    except (ValueError, TypeError, RecursionError) as e:
        return {'valid': False, 'schema_valid': False, 'errors': [str(e)[:240]], 'cdl': None}
    nodes = []; declared = set(); _, entities, _ = signatures()
    for section in FIELDS:
        seen = set()
        for clause in value[section]:
            try:
                normalized = re.sub(r'\s+', '', clause)
                if normalized in seen: raise ValueError('Duplicate clause')
                seen.add(normalized)
                node = expression(clause); check_node(node)
                if section == 'construction_cdl' and node[0] not in CONSTRUCTION:
                    raise ValueError('Non-construction predicate in construction_cdl')
                if section != 'construction_cdl' and node[0] in CONSTRUCTION:
                    raise ValueError('Construction predicate in wrong field')
                nodes.append((section, node))
                if node[0] in CONSTRUCTION | entities | {'Polygon', 'Polyhedron'}:
                    for a in node[1]:
                        if isinstance(a, str): declared.update(a)
            except (ValueError, RecursionError) as e:
                errors.append(section + ': ' + str(e))
    for section, node in nodes:
        for name, args in _walk(node):
            for a in args:
                if isinstance(a, str) and re.fullmatch('[A-Z]+', a) and not set(a) <= declared:
                    errors.append(section + ': Undeclared identifier in ' + name + '(' + a + ')')
    return {'valid': not errors, 'schema_valid': True, 'errors': errors[:12], 'cdl': value}


def guard(text):
    """Remove a single JSON fence/whitespace/duplicates, never invent facts."""
    candidate = text.strip()
    match = re.fullmatch(r'```(?:json)?\s*([\s\S]*?)\s*```', candidate)
    if match: candidate = match[1].strip()
    try:
        value = parse_json(candidate)
        value = {s: list(dict.fromkeys(re.sub(r'\s+', '', c) for c in value[s])) for s in FIELDS}
        normalized = compact(value)
    except (ValueError, TypeError, RecursionError):
        normalized = text
    report = validate(normalized)
    return {'text': normalized if report['valid'] else text, 'changed': report['valid'] and normalized != text,
            'valid': report['valid'], 'errors': report['errors']}


def select_correction(baseline, correction):
    corrected = guard(correction)
    if corrected['valid']:
        return {'text': corrected['text'], 'source': 'corrector', 'valid': True}
    original = guard(baseline)
    return {'text': original['text'], 'source': 'parser_fallback', 'valid': original['valid']}

"""Compact inventory for supported stacks that exceed the A-Z vertex budget.

This represents a count, not the complete arrangement or its surface area.
Detailed occupied cells belong to generator audits, never the model target.
"""
import re

from evaluation.cdl import liquid_units as previous

FIELDS = previous.FIELDS
compact = previous.compact
expression = previous.expression
parse_json = previous.parse_json
VERSION = 'taskgeocdl-review-cube-assemblies-6'
DEFINITIONS = dict(previous.DEFINITIONS, **{
    'CubeAssembly': 'CubeAssembly(U) identifies one connected stack of congruent, '
        'axis-aligned cubes with disjoint interiors and complete vertical columns '
        'down to a common base. U is an assembly identifier, not a vertex. This is '
        'a compact component inventory, not an extra cube or a complete boundary '
        'representation. Arrangement, contacts and surface area are not determined '
        'by this declaration and its count.',
    'NumberOfCubes': 'Equal(NumberOfCubes(U),n) records the positive integer number '
        'of physical unit cubes in CubeAssembly(U), including cubes occluded in '
        'its supported columns. It is dimensionless, is not a mass or volume '
        'answer, and must be checked against the source scene independently.'
})
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS + (
    ' Unlabelled cube assemblies use U, then V in reading order. '
    'Both the assembly declaration and its inventory count occur once in '
    'image_cdl. Do not also enumerate its members as extra independent solids. '
    'Do not infer unshown rear rows, gaps or arbitrary hidden cubes.'
)
_NEW = {'CubeAssembly', 'NumberOfCubes'}


def validate(text):
    value = None
    try:
        value = parse_json(text)
        stripped = {s: [] for s in FIELDS}
        assemblies, counts = set(), {}
        for section in FIELDS:
            seen = set()
            for raw in value[section]:
                clause = re.sub(r'\s+', '', raw)
                if clause in seen:
                    raise ValueError(section + ': Duplicate clause')
                seen.add(clause)
                used = {n for n, _ in previous._walk(expression(clause))}
                if not used & _NEW:
                    stripped[section].append(clause)
                    continue
                if section != 'image_cdl':
                    raise ValueError('Cube assembly inventory belongs in image_cdl')
                entity = re.fullmatch(r'CubeAssembly\(([A-Z])\)', clause)
                count = re.fullmatch(r'Equal\(NumberOfCubes\(([A-Z])\),([1-9][0-9]*)\)', clause)
                if entity:
                    assemblies.add(entity[1])
                elif count:
                    if count[1] in counts:
                        raise ValueError('Conflicting cube counts for ' + count[1])
                    counts[count[1]] = int(count[2])
                else:
                    raise ValueError('Invalid cube assembly signature or positive integer count')
        if assemblies != set(counts):
            raise ValueError('Each cube count needs its assembly and each assembly needs one count')
        # Assembly IDs must not alias ordinary geometric vertices or circles.
        native_ids = set(''.join(re.findall(r'\b[A-Z]+\b', compact(stripped))))
        if assemblies & native_ids:
            raise ValueError('Assembly identifier aliases a native geometric identifier')
        result = previous.validate(compact(stripped))
        return {**result, 'cdl': value, 'schema_version': VERSION}
    except (ValueError, TypeError, IndexError, KeyError, RecursionError) as exc:
        return {'valid': False, 'schema_valid': value is not None, 'cdl': value,
                'errors': [str(exc)[:280]], 'schema_version': VERSION}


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


def solver_payload(text):
    result = validate(text)
    if not result['valid']:
        raise ValueError('; '.join(result['errors']))
    used = {n for s in FIELDS for c in result['cdl'][s] for n, _ in previous._walk(expression(c))}
    return {'cdl': result['cdl'], 'schema_version': VERSION,
            'extension_definitions': {k: v for k, v in DEFINITIONS.items() if k in used},
            'quantity_units': previous.UNITS if 'Quantity' in used else {},
            'role_conventions': ROLE_CONVENTIONS}


def to_hilbert(text, *, allow_lossy=False):
    result = validate(text)
    if not result['valid']:
        raise ValueError('; '.join(result['errors']))
    losses, value = [], {s: [] for s in FIELDS}
    for s in FIELDS:
        for clause in result['cdl'][s]:
            if any(n in DEFINITIONS for n, _ in previous._walk(expression(clause))):
                losses.append({'section': s, 'removed_clause': clause})
            else:
                value[s].append(clause)
    if losses and not allow_lossy:
        raise ValueError('Native export loses cube inventory or other extension semantics')
    return {'cdl': value, 'losses': losses, 'semantics_preserved': not losses}

"""V15: explicit quantity units, liquid roles and structural consistency.

Checks are independent of images, targets and generator coordinates. A valid
prediction can still bind a visible number to the wrong physical object.
"""
from __future__ import annotations

import json
import math
import re

from evaluation.cdl import quarter_sections as previous

FIELDS = previous.FIELDS
compact = previous.compact
expression = previous.expression
parse_json = previous.parse_json
VERSION = 'taskgeocdl-review-v15-extensions-5'
UNITS = {name+suffix: {'dimension': power, 'scale_to_cm': scale**power}
         for name, scale in [('mm', .1), ('cm', 1.), ('m', 100.), ('ft', 30.48)]
         for suffix, power in [('', 1), ('2', 2), ('3', 3)]}
DEFINITIONS = dict(previous.DEFINITIONS, **{
    'Quantity': 'Quantity(value,unit) preserves a printed dimensional value or scalar expression. Units mm/cm/m/ft, their square suffix 2 and cube suffix 3 are supported. Lengths, areas and volumes remain in their printed units; comparisons may convert them internally but returned CDL is never silently converted. Angles retain the native degree convention.',
    'LiquidLevelRise': 'LiquidLevelRise(A,B,C,D) names bottom, original liquid surface, final liquid surface and container rim centres on one ordered axis, with A<B<C<D. Supporting Cylinder(A,D), Cylinder(A,B), Cylinder(A,C), Cylinder(B,C) represent container, original state, final state and added layer, not four separate containers. This relation does not assert a source transfer or volume equality.',
    'LiquidInCuboid': 'LiquidInCuboid(ABCDEFGH,ABCDQRST) distinguishes the liquid region from its supporting container. Both have supporting Cuboid/Cube declarations; shared bottom vertices are intentional. No transfer or conservation between different tanks is implied.',
    'LiquidInCone': 'LiquidInCone(B,P,A,P) distinguishes liquid Cone(B,P) from container Cone(A,P), sharing their actual apex P. The liquid surface is circle B and the container mouth is A. Separate cups must have separate apices; no equality of their liquid volumes is implied.',
    'ReorientedCuboid': 'ReorientedCuboid(ABCDQRST,IJKLUVWX) states that two depicted cuboid container frames are views/states of the same reoriented container, as explicitly stated by prose. Dimension correspondences and no-loss liquid conservation must be given separately. It is not a fourth physical tank.',
    'RemovedCylinderFromCuboid': 'RemovedCylinderFromCuboid(ABCDEFGH,O,P) denotes the cuboid minus the specified cylindrical region Cylinder(O,P). Parent Cylinder supplies hole geometry, not an added physical cylinder. A through-hole axial height follows the containing solid only when the depicted geometry supports it; an unnumbered hole has no invented radius/diameter.',
})
ROLE_CONVENTIONS = previous.ROLE_CONVENTIONS + ' V15 encodes liquid roles explicitly. Different view/state frames keep their distinct identifiers; actual shared polyhedral vertices within one frame reuse identifiers.'
_ROLES = {'LiquidLevelRise': [1, 1, 1, 1], 'LiquidInCuboid': [8, 8],
          'LiquidInCone': [1, 1, 1, 1], 'ReorientedCuboid': [8, 8],
          'RemovedCylinderFromCuboid': [8, 1, 1]}
_OPS = {'Add', 'Sub', 'Mul', 'Div', 'Pow', 'Sqrt'}


def _walk(node):
    if isinstance(node, tuple):
        yield node
        for arg in node[1]:
            yield from _walk(arg)


def _render(node):
    return node if isinstance(node, str) else node[0]+'('+','.join(_render(a) for a in node[1])+')'


def _cycle(s):
    return min(t[i:]+t[:i] for t in (s, s[::-1]) for i in range(len(t)))


def _dimension(node):
    if isinstance(node, str):
        return 0
    name, args = node
    if name == 'Quantity':
        return UNITS[args[1]]['dimension']
    if name in ('Add', 'Sub'):
        ds = [_dimension(a) for a in args]
        if len(set(ds)) != 1:
            raise ValueError('Incompatible dimensions in '+name)
        return ds[0]
    if name == 'Mul':
        return sum(_dimension(a) for a in args)
    if name == 'Div':
        return _dimension(args[0])-_dimension(args[1])
    if name == 'Sqrt':
        return _dimension(args[0])/2
    if name == 'Pow':
        base = _dimension(args[0])
        return base*float(args[1]) if base else 0
    lower = name.lower()
    if 'volume' in lower:
        return 3
    if 'area' in lower:
        return 2
    if any(lower.startswith(s) for s in ('length', 'height', 'radius', 'diameter', 'busbar', 'perimeter', 'sidelength')):
        return 1
    return 0


def _prepare(value):
    facts = {re.sub(r'\s+', '', c) for s in FIELDS[1:] for c in value[s]}
    stripped = {s: [] for s in FIELDS}
    def proxy(node):
        if isinstance(node, str):
            return 'x' if re.fullmatch('[a-z]', node) else node
        name, args = node
        if name == 'Quantity':
            if len(args) != 2 or not isinstance(args[1], str) or args[1] not in UNITS:
                raise ValueError('Invalid Quantity unit or signature')
            if any(n not in _OPS for n, _ in _walk(args[0])):
                raise ValueError('Quantity value must be a numeric/symbolic scalar expression')
            return proxy(args[0])
        if name in _ROLES:
            raise ValueError('Role predicates cannot be nested')
        return name, [proxy(a) for a in args]
    for section in FIELDS:
        seen = set()
        for raw in value[section]:
            clause = re.sub(r'\s+', '', raw)
            if clause in seen:
                raise ValueError(section+': Duplicate clause')
            seen.add(clause)
            name, args = node = expression(clause)
            if name == 'Polygon':
                if len(args) == 1 and isinstance(args[0], str) and len(set(args[0])) != len(args[0]):
                    raise ValueError('Polygon repeats a vertex')
                raise ValueError('V15 face style uses Shape without duplicate generic Polygon')
            if name in _ROLES:
                if (len(args) != len(_ROLES[name]) or any(not isinstance(a, str) or not re.fullmatch('[A-Z]+', a) for a in args)
                    or [len(a) for a in args] != _ROLES[name]):
                    raise ValueError('Wrong role signature: '+name)
                expected_field = 'text_cdl' if name == 'ReorientedCuboid' else 'image_cdl'
                if section != expected_field:
                    raise ValueError(name+' belongs in '+expected_field)
                if name == 'LiquidLevelRise':
                    a,b,c,d=args
                    if len(set(args)) != 4 or any(f'Cylinder({x},{y})' not in facts for x,y in ((a,d),(a,b),(a,c),(b,c))):
                        raise ValueError('LiquidLevelRise needs four distinct levels and its four supporting cylinders')
                    axes = [expression(f)[1][0] for f in value['construction_cdl'] if re.sub(r'\s+','',f).startswith('Collinear(')]
                    if not any(all(k in axis for k in args) and
                               (sorted(axis.index(k) for k in args) == [axis.index(k) for k in args] or
                                sorted((axis.index(k) for k in args), reverse=True) == [axis.index(k) for k in args]) for axis in axes):
                        raise ValueError('LiquidLevelRise needs an ordered collinear axis')
                elif name in ('LiquidInCuboid', 'ReorientedCuboid'):
                    if args[0] == args[1] or any(len(set(a)) != 8 for a in args) or any(
                        not any(f'{kind}({a})' in facts for kind in ('Cuboid','Cube')) for a in args):
                        raise ValueError(name+' needs two distinct supporting cuboid regions')
                elif name == 'LiquidInCone':
                    a,p,b,q=args
                    if p != q or len({a,b,p}) != 3 or any(f'Cone({x},{y})' not in facts for x,y in ((a,p),(b,q))):
                        raise ValueError('LiquidInCone needs distinct surfaces and its actual common apex')
                else:
                    cube,a,b=args
                    if len(set(cube)) != 8 or a==b or not any(f'{k}({cube})' in facts for k in ('Cube','Cuboid')) or f'Cylinder({a},{b})' not in facts:
                        raise ValueError('RemovedCylinderFromCuboid needs its supporting cuboid and cylinder')
                continue
            for n, aa in _walk(node):
                if n in ('Cylinder','Cone','HeightOfCylinder','HeightOfCone','BusbarOfCone') and len(aa)==2 and aa[0]==aa[1]:
                    raise ValueError('Degenerate axis in '+n)
                if n == 'LengthOfLine' and len(aa)==1 and isinstance(aa[0],str) and len(set(aa[0]))!=2:
                    raise ValueError('Degenerate line length')
                if n == 'Equal' and len(aa)==2 and any(nn=='Quantity' for nn,_ in _walk(aa[1])):
                    # Check wrapper syntax before interpreting its dimension.
                    proxy(aa[1])
                    if _dimension(aa[0]) != _dimension(aa[1]):
                        raise ValueError('Quantity unit has the wrong dimension for its attribute')
                elif n == 'Equal' and len(aa)==2 and _dimension(aa[0])>0:
                    if not any(nn not in _OPS for nn,_ in _walk(aa[1])):
                        raise ValueError('Dimensional givens must preserve their unit with Quantity')
                    if _dimension(aa[0]) != _dimension(aa[1]):
                        raise ValueError('Incompatible dimensions in equality')
            stripped[section].append(_render(proxy(node)))
    return stripped


def _face_checks(value):
    faces = []
    planes={}
    for raw in value['construction_cdl']:
        name,args=expression(raw)
        if name=='Coplanar':planes.setdefault(args[0],set()).update(args[1])
        if name=='Shape' and len(args)>=3:
            vertices=''.join(e[0] for e in args)
            if len(set(vertices))!=len(vertices) or any(e[0]==e[1] for e in args):
                raise ValueError('Face repeats a vertex or has a zero-length edge')
            faces.append(vertices)
    keys={_cycle(f) for f in faces}
    for field in FIELDS[1:]:
        for raw in value[field]:
            name,args=expression(raw)
            expected=[]
            if name in ('Cube','Cuboid'):
                a,b,c,d,e,f,g,h=args[0]
                expected=[a+b+c+d,e+f+g+h,a+b+f+e,b+c+g+f,c+d+h+g,d+a+e+h]
            elif name in ('RightTriangularPrism','TriangularPrism','RightQuadrangularPrism'):
                front,back=args
                expected=[front,back]+[front[i]+front[(i+1)%len(front)]+back[(i+1)%len(back)]+back[i] for i in range(len(front))]
            elif name=='RegularQuadrangularPyramid':
                base,apex=args
                expected=[base]+[base[i]+base[(i+1)%len(base)]+apex for i in range(len(base))]
            elif name=='Prism':
                bases=[]
                for plane in args:
                    choices=[f for f in faces if set(f)<=planes.get(plane,set())]
                    if not choices:raise ValueError('Prism is missing its declared base boundary')
                    bases.append(max(choices,key=len))
                if len(bases[0])!=len(bases[1]) or set(bases[0])&set(bases[1]):
                    raise ValueError('Prism needs two distinct corresponding bases')
                vertices=set(''.join(bases))
                relevant={_cycle(f) for f in faces if set(f)<=vertices}
                if len(relevant)!=len(bases[0])+2:
                    raise ValueError('Prism is missing or has inconsistent lateral face boundaries')
                edge_counts={}
                for face in relevant:
                    for i in range(len(face)):
                        edge=''.join(sorted(face[i]+face[(i+1)%len(face)]))
                        edge_counts[edge]=edge_counts.get(edge,0)+1
                if any(n!=2 for n in edge_counts.values()):
                    raise ValueError('Prism lateral faces do not form a closed boundary')
            missing=[f for f in expected if _cycle(f) not in keys]
            if missing:
                raise ValueError(name+' is missing required face boundaries: '+','.join(missing))


class _Classes:
    def __init__(self): self.parent={}
    def find(self,x):
        self.parent.setdefault(x,x)
        if self.parent[x]!=x:self.parent[x]=self.find(self.parent[x])
        return self.parent[x]
    def union(self,a,b):self.parent[self.find(a)]=self.find(b)


def _measure(node):
    if not isinstance(node,tuple):return None
    name,args=node
    if name=='LengthOfLine':return ('line:'+''.join(sorted(args[0])),1.)
    if name in ('RadiusOfCircle','DiameterOfCircle','RadiusOfSphere','DiameterOfSphere'):
        return ('radius:'+('circle:' if 'Circle' in name else 'sphere:')+args[0],2. if name.startswith('Diameter') else 1.)
    if name.startswith('HeightOfCylinder'):
        return ('line:'+''.join(sorted(args)),1.)
    return (_render(node),1.) if name not in _OPS and name!='Quantity' else None


def _numeric_checks(value):
    nodes=[expression(c) for s in FIELDS[1:] for c in value[s]]
    classes=_Classes()
    for name,args in nodes:
        groups=[]
        if name in ('Cube','Cuboid'):
            v=args[0]
            groups=[[(v[i]+v[j]) for i,j in axes] for axes in
                    ([(0,1),(3,2),(4,5),(7,6)],[(0,3),(1,2),(4,7),(5,6)],[(0,4),(1,5),(2,6),(3,7)])]
            if name=='Cube':groups=[sum(groups,[])]
        elif name in ('RightTriangularPrism','RightQuadrangularPrism'):
            lo,hi=args
            groups=[[lo[i]+lo[(i+1)%len(lo)],hi[i]+hi[(i+1)%len(hi)]] for i in range(len(lo))]
            groups.append([a+b for a,b in zip(lo,hi)])
        elif name=='RegularQuadrangularPyramid':
            lo,p=args;groups=[[lo[i]+lo[(i+1)%len(lo)] for i in range(len(lo))],[a+p for a in lo]]
        elif name=='Cylinder':
            classes.union('radius:circle:'+args[0],'radius:circle:'+args[1])
        for group in groups:
            for edge in group[1:]:classes.union('line:'+''.join(sorted(group[0])),'line:'+''.join(sorted(edge)))
    for name,args in nodes:
        if name=='Equal':
            a,b=map(_measure,args)
            if a and b and a[1]==b[1]:classes.union(a[0],b[0])
    bindings={}
    def evaluate(node):
        if isinstance(node,str):
            if node=='pi':return math.pi
            try:return float(node)
            except ValueError:return None
        name,args=node
        if name=='Quantity':
            v=evaluate(args[0]);return None if v is None else v*UNITS[args[1]]['scale_to_cm']
        m=_measure(node)
        if m:
            v=bindings.get(classes.find(m[0]));return None if v is None else v*m[1]
        values=[evaluate(a) for a in args]
        if any(v is None for v in values):return None
        if name=='Add':return values[0]+values[1]
        if name=='Sub':return values[0]-values[1]
        if name=='Mul':return values[0]*values[1]
        if name=='Div':return values[0]/values[1]
        if name=='Pow':return values[0]**values[1]
        if name=='Sqrt':return math.sqrt(values[0])
        return None
    for _ in range(3):
        for name,args in nodes:
            if name!='Equal':continue
            for left,right in (args,args[::-1]):
                m=_measure(left)
                number=evaluate(right)
                if not m or number is None:continue
                if not math.isfinite(number):raise ValueError('Nonfinite dimensional value')
                if _dimension(left)>0 and number<=0:raise ValueError('Nonpositive physical quantity')
                key=classes.find(m[0]);number/=m[1]
                if key in bindings and not math.isclose(bindings[key],number,rel_tol=1e-6,abs_tol=1e-6):
                    raise ValueError('Contradictory dimensions on equivalent quantities: '+_render(left))
                bindings[key]=number
    for name,args in nodes:
        if name=='Equal':
            a,b=map(evaluate,args)
            if a is not None and b is not None and not math.isclose(a,b,rel_tol=1e-6,abs_tol=1e-6):
                raise ValueError('Numerically inconsistent equality: '+_render((name,args)))
        elif name=='LiquidInCuboid':
            liquid,container=args
            a=evaluate(('LengthOfLine',[liquid[0]+liquid[4]]))
            b=evaluate(('LengthOfLine',[container[0]+container[4]]))
            if a is not None and b is not None and a>b+1e-6:
                raise ValueError('Liquid depth exceeds its container height')
        elif name=='LiquidInCone':
            for attr,aa,bb in [('RadiusOfCircle',[args[0]],[args[2]]),('HeightOfCone',args[:2],args[2:])]:
                a=evaluate((attr,aa));b=evaluate((attr,bb))
                if a is not None and b is not None and a>b+1e-6:
                    raise ValueError('Liquid cone exceeds its container')
        elif name=='LiquidLevelRise':
            a,b,c,d=args
            initial=evaluate(('HeightOfCylinder',[a,b]));final=evaluate(('HeightOfCylinder',[a,c]))
            added=evaluate(('HeightOfCylinder',[b,c]));container=evaluate(('HeightOfCylinder',[a,d]))
            if final is not None and container is not None and final>container+1e-6:
                raise ValueError('Final liquid level exceeds its container')
            if initial is not None and final is not None and final<=initial:
                raise ValueError('LiquidLevelRise has non-increasing levels')
            if all(v is not None for v in (initial,final,added)) and not math.isclose(initial+added,final,rel_tol=1e-6,abs_tol=1e-6):
                raise ValueError('LiquidLevelRise has inconsistent original, added and final depths')


def validate(text):
    value=None
    try:
        value=parse_json(text)
        proxy=_prepare(value)
        result=previous.validate(compact(proxy))
        if not result['valid']:return {**result,'cdl':value,'schema_version':VERSION}
        _face_checks(value)
        _numeric_checks(value)
        return {'valid':True,'schema_valid':True,'errors':[],'cdl':value,'schema_version':VERSION}
    except (ValueError,TypeError,IndexError,KeyError,OverflowError,ZeroDivisionError,RecursionError) as exc:
        return {'valid':False,'schema_valid':value is not None,'errors':[str(exc)[:280]],'cdl':value,'schema_version':VERSION}


def guard(text):
    candidate=text.strip()
    match=re.fullmatch(r'```(?:json)?\s*([\s\S]*?)\s*```',candidate)
    if match:candidate=match[1].strip()
    try:
        value=parse_json(candidate)
        candidate=compact({s:list(dict.fromkeys(re.sub(r'\s+','',c) for c in value[s])) for s in FIELDS})
    except (ValueError,TypeError,RecursionError):candidate=text
    result=validate(candidate)
    return {'text':candidate if result['valid'] else text,'valid':result['valid'],
            'changed':result['valid'] and candidate!=text,'errors':result['errors']}


def solver_payload(text):
    result=validate(text)
    if not result['valid']:raise ValueError('; '.join(result['errors']))
    used={n for s in FIELDS for c in result['cdl'][s] for n,_ in _walk(expression(c))}
    return {'cdl':result['cdl'],'schema_version':VERSION,
            'extension_definitions':{k:v for k,v in DEFINITIONS.items() if k in used},
            'quantity_units':UNITS if 'Quantity' in used else {},'role_conventions':ROLE_CONVENTIONS}


def to_hilbert(text,*,allow_lossy=False):
    result=validate(text)
    if not result['valid']:raise ValueError('; '.join(result['errors']))
    losses=[];value={s:[] for s in FIELDS}
    for s in FIELDS:
        for c in result['cdl'][s]:
            if any(n in DEFINITIONS for n,_ in _walk(expression(c))):losses.append({'section':s,'removed_clause':c})
            else:value[s].append(c)
    if losses and not allow_lossy:raise ValueError('Native export loses explicit units, roles or partial-solid semantics')
    return {'cdl':value,'losses':losses,'semantics_preserved':not losses}

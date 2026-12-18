"""Review-completion contract: frustums, inventories and explicitly unknown units.

The adapters below only validate signatures/dimensions; returned CDL always
preserves its original units. No pixel interpretation or auto-correction occurs.
"""
from __future__ import annotations
import re
from evaluation.cdl import assemblies as previous
from evaluation.cdl import liquid_units as core
FIELDS=previous.FIELDS
compact=previous.compact
expression=previous.expression
parse_json=previous.parse_json
VERSION='taskgeocdl-review-completion-7'
UNITS={**core.UNITS, **{u:{'dimension':d,'scale_to_cm':None,'abstract':True} for u,d in [('unit',1),('unit2',2),('unit3',3)]}}
DEFINITIONS={**previous.DEFINITIONS,
 'ConicalFrustum':'ConicalFrustum(O,P) is one right circular conical frustum, bounded by the larger base circle O and smaller parallel base circle P, with a common perpendicular axis OP. Both radii are positive and different. The first argument denotes the larger base regardless of image orientation. It is not a pointed Cone(O,P).',
 'HeightOfFrustum':'HeightOfFrustum(O,P) is the perpendicular distance OP between the centres of the supporting ConicalFrustum(O,P). It is not a parent-cone height or slant height.',
 'FrustumFromCones':'FrustumFromCones(O,P,Q) assigns common virtual apex Q to supporting Cone(O,Q) and Cone(P,Q). The retained solid is ConicalFrustum(O,P), the larger cone minus the smaller cone. These support declarations are not two added physical components.',
 'BlockAssembly':'BlockAssembly(U) identifies one connected assembly of non-overlapping cubes and non-cube rectangular cuboids. NumberOfCubes(U) and NumberOfCuboids(U) state its separate component inventory. They do not encode arrangement, contacts, surface area or individual vertices.',
 'NumberOfCubes':'NumberOfCubes(U) counts physical cube components in CubeAssembly(U), or the cube members of BlockAssembly(U), without double-counting them as non-cube cuboids.',
 'NumberOfCuboids':'NumberOfCuboids(U) counts only non-cube rectangular cuboids in BlockAssembly(U). Cubes are counted by NumberOfCubes(U), so they are not counted twice.',
 'Quantity':core.DEFINITIONS['Quantity']+' The units unit/unit2/unit3 mean an unspecified common length/area/volume unit, with no conversion to metric. Do not infer cm when no unit was printed. Abstract and physical units cannot be mixed within one sample without an explicit scale relation.'}
ROLE_CONVENTIONS=previous.ROLE_CONVENTIONS+' FrustumFromCones supplies auxiliary geometry, not added components. BlockAssembly supplies inventory, not full arrangement.'

def _walk(n):return core._walk(n)
def _render(n):return core._render(n)
def _atom(n):return isinstance(n,str) and re.fullmatch('[A-Z]',n) is not None

def _prepare(value):
    proxy={s:[] for s in FIELDS};facts={re.sub(r'\s+','',c) for s in FIELDS[1:] for c in value[s]}
    assemblies={};counts={};frustums=set();unit_kinds=set()
    for section in FIELDS:
        for raw in value[section]:
            name,args=expression(raw)
            if name=='ConicalFrustum':
                if section!='image_cdl' or len(args)!=2 or not all(map(_atom,args)) or args[0]==args[1]:raise ValueError('Invalid ConicalFrustum signature/field')
                a,b=args
                circles={aa[0] for nn,aa in (expression(c) for c in value['construction_cdl']) if nn=='Cocircular'}
                if a not in circles or b not in circles:raise ValueError('Frustum needs two supporting base circles')
                if f'Cone({a},{b})' in facts or f'Cylinder({a},{b})' in facts:raise ValueError('Frustum cannot also be its pointed cone or cylinder')
                frustums.add(tuple(args));continue
            if name=='FrustumFromCones':
                if section!='image_cdl' or len(args)!=3 or not all(map(_atom,args)) or len(set(args))!=3:raise ValueError('Invalid FrustumFromCones signature/field')
                a,b,q=args
                if not {f'ConicalFrustum({a},{b})',f'Cone({a},{q})',f'Cone({b},{q})'}<=facts:raise ValueError('FrustumFromCones needs its frustum and both actual support cones')
                continue
            if name=='BlockAssembly':
                if section!='image_cdl' or len(args)!=1 or not _atom(args[0]):raise ValueError('Invalid BlockAssembly signature/field')
                if args[0] in assemblies:raise ValueError('Duplicate BlockAssembly')
                assemblies[args[0]]=True;continue
            if name=='Equal' and len(args)==2 and isinstance(args[0],tuple) and args[0][0] in ('NumberOfCubes','NumberOfCuboids'):
                attr,ids=args[0]
                if ids and f'BlockAssembly({ids[0]})' in facts:
                    if section!='image_cdl' or len(ids)!=1 or not _atom(ids[0]) or not isinstance(args[1],str) or not re.fullmatch('0|[1-9][0-9]*',args[1]):raise ValueError('Invalid block component count')
                    key=(ids[0],attr)
                    if key in counts:raise ValueError('Duplicate block component count')
                    counts[key]=int(args[1]);continue
                if attr=='NumberOfCuboids':raise ValueError('NumberOfCuboids needs BlockAssembly')
            for n,aa in _walk((name,args)):
                if n=='Quantity' and len(aa)==2:unit_kinds.add('abstract' if aa[1] in ('unit','unit2','unit3') else 'physical')
            proxy[section].append(raw)
    if len(unit_kinds)>1:raise ValueError('Unknown abstract units cannot be converted to physical units')
    for a in assemblies:
        if any((a,k) not in counts for k in ('NumberOfCubes','NumberOfCuboids')) or sum(counts.get((a,k),0) for k in ('NumberOfCubes','NumberOfCuboids'))<1:raise ValueError('BlockAssembly needs a complete nonempty component inventory')
    native_ids=set(''.join(re.findall(r'\b[A-Z]+\b',compact(proxy))))
    if assemblies.keys() & native_ids:raise ValueError('Assembly identifier aliases a geometric identifier')
    def rewrite(n):
        if isinstance(n,str):return n
        name,args=n
        if name in ('ConicalFrustum','FrustumFromCones','BlockAssembly','NumberOfCuboids'):raise ValueError('Entity/role cannot be nested')
        if name=='HeightOfFrustum':
            if len(args)!=2 or tuple(args) not in frustums:raise ValueError('HeightOfFrustum needs its supporting frustum')
            return 'LengthOfLine',[''.join(args)]
        if name=='Quantity' and len(args)==2 and args[1] in ('unit','unit2','unit3'):
            return name,[rewrite(args[0]),{'unit':'cm','unit2':'cm2','unit3':'cm3'}[args[1]]]
        return name,[rewrite(a) for a in args]
    proxy={s:[_render(rewrite(expression(c))) for c in cs] for s,cs in proxy.items()}
    return proxy

def _semantic_checks(value):
    nodes=[expression(c) for s in FIELDS[1:] for c in value[s]]
    facts={_render(n) for n in nodes}
    classes={}
    def find(x):
        classes.setdefault(x,x)
        if classes[x]!=x:classes[x]=find(classes[x])
        return classes[x]
    def attr(n):return isinstance(n,tuple) and re.match(r'^(Height|Length|Radius|Diameter|Busbar|SideLength)Of',n[0])
    for name,args in nodes:
        if name=='Equal' and len(args)==2 and attr(args[0]) and attr(args[1]):classes[find(_render(args[0]))]=find(_render(args[1]))
    def linear(n):
        if isinstance(n,str):
            try:return {},float(n)
            except ValueError:return None
        name,args=n
        if attr(n):return {find(_render(n)):1.},0.
        if name=='Quantity':
            v=linear(args[0]);scale=UNITS.get(args[1],{}).get('scale_to_cm')
            return None if v is None else ({k:x*(scale or 1) for k,x in v[0].items()},v[1]*(scale or 1))
        if name in ('Add','Sub'):
            vs=[linear(a) for a in args]
            if any(v is None for v in vs):return None
            out={};constant=0.
            for i,(cs,c) in enumerate(vs):
                sign=-1 if name=='Sub' and i else 1
                for k,v in cs.items():out[k]=out.get(k,0)+sign*v
                constant+=sign*c
            return out,constant
        if name in ('Mul','Div'):
            a,b=map(linear,args)
            if a is None or b is None:return None
            if name=='Div':
                if b[0] or abs(b[1])<1e-12:return None
                factor=1/b[1];return {k:v*factor for k,v in a[0].items()},a[1]*factor
            if not b[0]:return {k:v*b[1] for k,v in a[0].items()},a[1]*b[1]
            if not a[0]:return {k:v*a[1] for k,v in b[0].items()},b[1]*a[1]
        return None
    for name,args in nodes:
        if name=='Equal':
            lin=linear(('Sub',args))
            if lin is not None:
                cs,constant=lin;cs=[v for v in cs.values() if abs(v)>1e-9]
                if not cs and abs(constant)>1e-7:raise ValueError('Contradictory length equality')
                if cs and ((all(x>0 for x in cs) and constant>=-1e-9) or (all(x<0 for x in cs) and constant<=1e-9)):raise ValueError('Equalities force a nonpositive geometric length')
        if name=='EquilateralTriangle':
            vertices=set(args[0])
            for n,aa in nodes:
                if n=='Equal' and isinstance(aa[0],tuple) and aa[0][0]=='MeasureOfAngle' and set(aa[0][1][0])==vertices:
                    try:angle=float(aa[1])
                    except (TypeError,ValueError):continue
                    if abs(angle-60)>1e-7:raise ValueError('Equilateral triangle has a non-60-degree angle')
    for n,args in nodes:
        if n=='ConicalFrustum':
            radii={}
            for nn,aa in nodes:
                if nn=='Equal' and isinstance(aa[0],tuple) and aa[0][0]=='RadiusOfCircle' and aa[0][1][0] in args:
                    rhs=aa[1]
                    scale=1
                    if isinstance(rhs,tuple) and rhs[0]=='Quantity':scale=UNITS[rhs[1][1]]['scale_to_cm'] or 1;rhs=rhs[1][0]
                    try:radii[aa[0][1][0]]=float(rhs)*scale
                    except (TypeError,ValueError):pass
            if len(radii)==2 and radii[args[0]]<=radii[args[1]]:raise ValueError('Frustum first base must have the larger radius')

def validate(text):
    value=None
    try:
        value=parse_json(text)
        for section in FIELDS:
            clauses=[re.sub(r'\s+','',c) for c in value[section]]
            if len(clauses)!=len(set(clauses)):raise ValueError(section+': Duplicate clause')
        overlap={re.sub(r'\s+','',c) for c in value['text_cdl']} & {re.sub(r'\s+','',c) for c in value['image_cdl']}
        if overlap:raise ValueError('Duplicate fact across text_cdl and image_cdl')
        result=previous.validate(compact(_prepare(value)))
        if not result['valid']:return {**result,'cdl':value,'schema_version':VERSION}
        _semantic_checks(value)
        return {'valid':True,'schema_valid':True,'errors':[],'cdl':value,'schema_version':VERSION}
    except (ValueError,TypeError,KeyError,IndexError,RecursionError) as exc:
        return {'valid':False,'schema_valid':value is not None,'errors':[str(exc)[:280]],'cdl':value,'schema_version':VERSION}

def guard(text):
    candidate=text.strip();match=re.fullmatch(r'```(?:json)?\s*([\s\S]*?)\s*```',candidate)
    if match:candidate=match[1].strip()
    result=validate(candidate)
    return {'text':compact(result['cdl']) if result['valid'] else text,'valid':result['valid'],'changed':result['valid'] and compact(result['cdl'])!=text,'errors':result['errors']}

def solver_payload(text):
    result=validate(text)
    if not result['valid']:raise ValueError('; '.join(result['errors']))
    used={n for s in FIELDS for c in result['cdl'][s] for n,_ in _walk(expression(c))}
    return {'cdl':result['cdl'],'schema_version':VERSION,'extension_definitions':{k:v for k,v in DEFINITIONS.items() if k in used},'quantity_units':UNITS if 'Quantity' in used else {},'role_conventions':ROLE_CONVENTIONS}

def to_hilbert(text,*,allow_lossy=False):
    result=validate(text)
    if not result['valid']:raise ValueError('; '.join(result['errors']))
    losses=[];out={s:[] for s in FIELDS}
    for s in FIELDS:
        for c in result['cdl'][s]:
            if any(n in DEFINITIONS for n,_ in _walk(expression(c))):losses.append({'section':s,'removed_clause':c})
            else:out[s].append(c)
    if losses and not allow_lossy:raise ValueError('Native export loses frustum, inventory, unit or other extension semantics')
    return {'cdl':out,'losses':losses,'semantics_preserved':not losses}

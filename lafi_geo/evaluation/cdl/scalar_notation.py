"""Review contract with native Hilbert numeric/symbolic scalar notation.

Printed units belong to the image and offline metadata. CDL assumes one common
base unit per sample. Validation-only proxies retain prior structural checks;
no wrapper or unit token is returned, exported, or added to model input.
"""
from __future__ import annotations
import re
from evaluation.cdl import frustums as previous
from evaluation.cdl import liquid_units as core
FIELDS=previous.FIELDS
compact=previous.compact
expression=previous.expression
parse_json=previous.parse_json
VERSION='taskgeocdl-review-completion-8'
DEFINITIONS={k:v for k,v in previous.DEFINITIONS.items() if k!='Quantity'}
ROLE_CONVENTIONS=previous.ROLE_CONVENTIONS+' Numeric and symbolic givens use native Hilbert scalars, in one implicit common base unit per sample.'
# For offline geometric auditing only; never emitted in training/solver CDL.
UNITS=previous.UNITS
_walk=core._walk
_render=core._render

def _validation_proxy(value):
    def visit(node):
        if isinstance(node,str):return node
        name,args=node
        if name=='Quantity':raise ValueError('Native Hilbert scalar contract forbids Quantity wrappers')
        args=[visit(a) for a in args]
        if name=='Equal' and len(args)==2:
            dimension=core._dimension(args[0])
            if dimension>0 and all(n in core._OPS for n,_ in _walk(args[1])):
                if dimension not in (1,2,3):raise ValueError('Unsupported dimensional scalar')
                args[1]=('Quantity',[args[1],{1:'unit',2:'unit2',3:'unit3'}[dimension]])
        return name,args
    return {s:[_render(visit(expression(c))) for c in value[s]] for s in FIELDS}

def validate(text):
    value=None
    try:
        value=parse_json(text)
        result=previous.validate(compact(_validation_proxy(value)))
        return {**result,'cdl':value,'schema_version':VERSION}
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
    return {'cdl':result['cdl'],'schema_version':VERSION,'extension_definitions':{k:v for k,v in DEFINITIONS.items() if k in used},'quantity_units':{},'unit_policy':'Native Hilbert scalars in one implicit common base unit; printed units remain outside CDL.','role_conventions':ROLE_CONVENTIONS}

def to_hilbert(text,*,allow_lossy=False):
    result=validate(text)
    if not result['valid']:raise ValueError('; '.join(result['errors']))
    losses=[];out={s:[] for s in FIELDS}
    for s in FIELDS:
        for c in result['cdl'][s]:
            if any(n in DEFINITIONS for n,_ in _walk(expression(c))):losses.append({'section':s,'removed_clause':c})
            else:out[s].append(c)
    if losses and not allow_lossy:raise ValueError('Native export loses frustum, inventory or other project extension semantics')
    return {'cdl':out,'losses':losses,'semantics_preserved':not losses}

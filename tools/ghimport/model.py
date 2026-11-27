# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

import sys, zlib, json, collections
sys.path.insert(0, __file__.rsplit('/',1)[0])
from ghio import R, chunk
def items(c): 
    d={}
    for n,i,t,v in c['items']:
        d[n if i<0 else f'{n}[{i}]']=v
    return d
def sub(c,name): return [x for x in c['chunks'] if x['name']==name]
def first(c,name):
    s=sub(c,name); return s[0] if s else None
def pdata(c):
    """persistent data -> list of branches"""
    pd=first(c,'PersistentData')
    if not pd: return None
    out=[]
    for br in pd['chunks']:
        bi=items(br); vals=[]
        for it in br['chunks']:
            ii=items(it)
            v={k:(val if not isinstance(val,dict) else '<bytes>') for k,val in ii.items() if k not in ('TypeName',)}
            v['_type']=ii.get('TypeName')
            for sc in it['chunks']: v['_'+sc['name']]=items(sc)
            vals.append(v)
        out.append({'path':bi.get('Path') or bi.get('Name'),'items':vals,'info':{k:v for k,v in bi.items()}})
    return out
def pos(ai):
    """position of an object: pivot, else the corner of its bounds"""
    if ai.get('Pivot'): return ai['Pivot']
    b = ai.get('Bounds')
    return list(b[:2]) if b and len(b) >= 2 else None
def param(c):
    it=items(c)
    srcs=[it[f'Source[{k}]'] for k in range(it.get('SourceCount',0)) if f'Source[{k}]' in it]
    a=first(c,'Attributes'); ai=items(a) if a else {}
    return {'name':it.get('Name'),'nick':it.get('NickName'),'guid':it.get('InstanceGuid'),'sources':srcs,'access':it.get('Access'),
            'mapping':it.get('Mapping'),'wiredisplay':it.get('WireDisplay'),'reverse':it.get('ReverseData') or it.get('Reverse'),'simplify':it.get('SimplifyData') or it.get('Simplify'),'optional':it.get('Optional'),'expr':it.get('InternalExpression'),'invert':it.get('InvertBooleans'),
            'pdata':pdata(c),'pivot':pos(ai),'raw':{k:v for k,v in it.items() if not k.startswith('Source') and not isinstance(v,dict)}}
def doc_from_bytes(b):
    raw=zlib.decompress(b,-15)
    return chunk(R(raw))
def objects(defn):
    res=[]
    objs=first(defn,'DefinitionObjects')
    for o in objs['chunks']:
        oi=items(o); cont=first(o,'Container')
        if cont is None: continue
        ci=items(cont)
        a=first(cont,'Attributes'); ai=items(a) if a else {}
        obj={'type':oi.get('Name'),'cguid':oi.get('GUID'),'lib':oi.get('Lib'),'nick':ci.get('NickName'),'name':ci.get('Name'),'guid':ci.get('InstanceGuid'),
             'pivot':pos(ai),'bounds':ai.get('Bounds'),'locked':ci.get('Locked',False),
             'inputs':[param(p) for p in sub(cont,'param_input')],'outputs':[param(p) for p in sub(cont,'param_output')],
             'items':{k:v for k,v in ci.items() if not isinstance(v,dict) and k not in ('Description',)},
             'chunks':{x['name']:items(x) for x in cont['chunks'] if x['name'] not in ('param_input','param_output','Attributes')}}
        pdc=first(cont,'ParameterData')
        if pdc is not None and not obj['inputs'] and not obj['outputs']:
            obj['inputs']=[param(p) for p in sub(pdc,'InputParam')]
            obj['outputs']=[param(p) for p in sub(pdc,'OutputParam')]
            obj['vardata']=True
        # floating parameter (Panel, Number, ...) : the container itself is the param
        if pdc is None and not obj['inputs'] and not obj['outputs'] and ('SourceCount' in ci or 'InstanceGuid' in ci):
            obj['self']=param(cont)
        # extra chunks for some types
        for nm in ('ListItems','Slider','PersistentData','ScriptSource'):
            pass
        if 'ClusterDocument' in ci and isinstance(ci['ClusterDocument'],dict):
            inner=doc_from_bytes(ci['ClusterDocument']['data'])
            idef=first(inner,'Definition') or inner
            obj['cluster']=objects(idef)
            pd=first(cont,'ParameterData')
            obj['cin']=[param(p) for p in sub(pd,'InputParam')] if pd else []
            obj['cout']=[param(p) for p in sub(pd,'OutputParam')] if pd else []
            pm=first(cont,'ParamMap'); pmi=items(pm) if pm else {}
            obj['parammap']={pmi[f'Key[{k}]']:pmi[f'Value[{k}]'] for k in range(pmi.get('Count',0))}
            obj['_rawcont']=cont
        obj['_cont']=cont
        res.append(obj)
    return res
def load(path):
    d=zlib.decompress(open(path,'rb').read(),-15)
    root=chunk(R(d))
    return objects(first(root,'Definition'))
if __name__=='__main__':
    objs=load(sys.argv[1])
    cnt=collections.Counter(); clus=collections.Counter()
    def walk(os,depth=0):
        for o in os:
            cnt[(o['type'],o['lib'])]+=1
            if 'cluster' in o:
                clus[o['nick']]+=1
                walk(o['cluster'],depth+1)
    walk(objs)
    for (k,l),v in sorted(cnt.items(),key=lambda x:-x[1]): print(v,k)
    print('--- clusters'); 
    for k,v in clus.most_common(): print(v,k)

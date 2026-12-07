# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
"""Builds GhImport.Lib/GhCatalog.cs (object types, port names, plugin libraries) from one or more .gh files.

Only identifiers are taken over (type ids, parameter names, simple settings), never geometry or content.
Usage: python gen_catalog.py out.cs file1.gh [file2.gh ...]
"""
import sys, zlib, collections, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ghio
from decimal import Decimal

_val = ghio.val
def _val_dec(r, t):
    # decimals (type 7) are needed as values here: lo, mid, hi (int32 each), flags (scale in bits 16-23, sign in bit 31)
    if t != 7: return _val(r, t)
    lo, mid, hi, fl = (int.from_bytes(r.take(4), 'little', signed=False) for _ in range(4))
    v = Decimal(lo | (mid << 32) | (hi << 64)).scaleb(-((fl >> 16) & 0xFF))
    return -v if fl & 0x80000000 else v
ghio.val = _val_dec

SPECIAL = {'f31d8d7a-7536-4ac8-9c96-fde6ecda4d0a', '448de216-3a12-43cf-a135-e3bfafc87744',
           'a4b285fe-2e13-4204-b65c-189aa6704da5', 'c552a431-af5b-46a9-a8a4-0fcbc27ef596'}
PSKIP = {'Description', 'InstanceGuid', 'Name', 'NickName', 'Optional', 'SourceCount', 'Source', 'Mapping', 'WireDisplay',
         'ReverseData', 'SimplifyData', 'InvertBooleans', 'InternalExpression', 'UserText', 'Expression'}
SKIP = {'Description', 'InstanceGuid', 'Name', 'NickName', 'Hidden', 'Locked', 'Optional', 'SourceCount', 'Mapping',
        'WireDisplay', 'UserText', 'Expression', 'ClusterDocument', 'PreviewDocument', 'ID_Count', 'ListCount',
        'ToggleValue', 'ReverseData', 'SimplifyData', 'InvertBooleans', 'InternalExpression'}

def load(b):
    try: b = zlib.decompress(b, -15)
    except zlib.error: pass
    return ghio.chunk(ghio.R(b))

def items(c): return {(i[0] if i[1] < 0 else '%s[%d]' % (i[0], i[1])): (i[2], i[3]) for i in c['items']}
def sub(c, n): return [x for x in c['chunks'] if x['name'] == n]

types = {}
libs = collections.OrderedDict()

def doc(root):
    d = sub(root, 'Definition')
    d = d[0] if d else root
    for gl in sub(d, 'GHALibraries'):
        for l in gl['chunks']:
            it = {k: v[1] for k, v in items(l).items()}
            if it.get('Id') and it['Id'] != '00000000-0000-0000-0000-000000000000': libs.setdefault(it['Id'], it)
    for oc in sub(d, 'DefinitionObjects'):
        for o in oc['chunks']:
            oi = {k: v[1] for k, v in items(o).items()}
            c = o['chunks'][0]
            ci = items(c)
            if 'ClusterDocument' in ci: doc(load(ci['ClusterDocument'][1]['data']))
            g = oi.get('GUID')
            if g in SPECIAL: continue
            e = types.setdefault(g, {'names': collections.Counter(), 'lib': oi.get('Lib'), 'sigs': collections.Counter(), 'style': None, 'extras': {}})
            e['names'][oi.get('Name')] += 1
            pd = sub(c, 'ParameterData')
            if pd:
                e['style'] = 'pdata'
                pi = items(pd[0])
                ins = tuple(port(p, pi.get('InputId[%d]' % k, (0, ''))[1]) for k, p in enumerate(sub(pd[0], 'InputParam')))
                outs = tuple(port(p, pi.get('OutputId[%d]' % k, (0, ''))[1]) for k, p in enumerate(sub(pd[0], 'OutputParam')))
                e['sigs'][(ins, outs)] += 1
            elif sub(c, 'param_input') or sub(c, 'param_output'):
                e['style'] = 'params'
                ins = tuple(port(p, '') for p in sub(c, 'param_input'))
                outs = tuple(port(p, '') for p in sub(c, 'param_output'))
                e['sigs'][(ins, outs)] += 1
            elif e['style'] is None:
                e['style'] = 'floating'
            for k, (t, v) in ci.items():
                if k in SKIP or '[' in k or t not in (1, 3, 6, 7, 10): continue
                e['extras'].setdefault(k, collections.Counter())[(t, v)] += 1

def pext(p):
    return frozenset((k, t, v) for k, (t, v) in items(p).items() if k not in PSKIP and '[' not in k and t in (1, 3, 6, 7, 10))

def port(p, tid):
    it = items(p)
    return (it['Name'][1], it['NickName'][1], tid, pext(p))

def merge(sigs):
    # most common signature; port extras = items with the same value in every instance of that signature
    best = sigs.most_common(1)[0][0]
    key = lambda s: (tuple(x[:3] for x in s[0]), tuple(x[:3] for x in s[1]))
    same = [s for s in sigs if key(s) == key(best)]
    def common(sets):
        # settings present in every instance; the most frequent value wins
        names = set.intersection(*[{x[0] for x in st} for st in sets])
        cnt = collections.Counter(x for st in sets for x in st if x[0] in names)
        return frozenset(max((x for x in cnt if x[0] == n), key=lambda x: (cnt[x], str(x[2]))) for n in names)
    def side(i):
        return tuple(best[i][k][:3] + (common([s[i][k][3] for s in same for _ in range(sigs[s])]),) for k in range(len(best[i])))
    return side(0), side(1)

def cs(s): return '"' + str(s).replace('\\', '\\\\').replace('"', '\\"') + '"'

def main():
    out = sys.argv[1]
    for f in sys.argv[2:]: doc(load(open(f, 'rb').read()))
    # one name, several ids (e.g. two kinds of Rotate): the most used keeps the name, the others get the id appended
    names = {g: e['names'].most_common(1)[0][0] for g, e in types.items()}
    for nm in set(names.values()):
        gs = sorted((g for g in names if names[g] == nm), key=lambda g: -sum(types[g]['names'].values()))
        for g in gs[1:]: names[g] = '%s [%s]' % (nm, g[:8])
    L = []
    for g, e in sorted(types.items(), key=lambda x: names[x[0]].lower()):
        name = names[g]
        ins, outs = merge(e['sigs']) if e['sigs'] else ((), ())
        V = lambda t, v: ('true' if v else 'false') if t == 1 else (repr(float(v)) if t == 6 else (str(v) if t == 3 else (str(v) + 'm' if t == 7 else cs(v))))
        X = lambda ex: 'new (string, int, object)[] { ' + ', '.join('(%s, %d, %s)' % (cs(k), t, V(t, v)) for k, (t, v) in sorted(ex.items())) + ' }'
        PX = lambda ex: '' if not ex else ', ' + X({k: (t, v) for k, t, v in ex})
        P = lambda ps: 'new GhPort[] { ' + ', '.join('new GhPort(%s, %s, %s%s)' % (cs(a), cs(b), cs(c), PX(d)) for a, b, c, d in ps) + ' }'
        L.append('            new GhType(%s, %s, %s, GhStyle.%s, %s, %s, %s),' % (cs(name), cs(g), cs(e['lib']) if e['lib'] else 'null',
                 {'pdata': 'ParameterData', 'params': 'Params', 'floating': 'Floating'}[e['style']], P(ins), P(outs), X({k: max(c, key=lambda tv: (c[tv], str(tv[1]))) for k, c in e['extras'].items()})))
    LL = []
    for i, l in libs.items():
        LL.append('            new GhLibrary(%s, %s, %s, %s, %s, %s),' % (cs(i), cs(l.get('Name', '')), cs(l.get('Author', '')), cs(l.get('Version', '')),
                  cs(l.get('AssemblyFullName', '')), cs(l.get('AssemblyVersion', ''))))
    src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'GhCatalog.template.cs')).read()
    src = src.replace('/*TYPES*/', '\n'.join(L)).replace('/*LIBS*/', '\n'.join(LL))
    open(out, 'w', newline='\n').write(src)
    print(len(L), 'types,', len(LL), 'libraries')

if __name__ == '__main__': main()

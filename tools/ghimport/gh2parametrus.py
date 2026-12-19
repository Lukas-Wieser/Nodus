#!/usr/bin/env python3
# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""
gh2parametrus – developer tool: converts a .gh definition into a .prmtrs graph.

    python3 tools/ghimport/gh2parametrus.py input.gh output.prmtrs [--report report.md]

Reads the binary .gh container with an own parser (ghio.py / model.py), maps every object to
Parametrus nodes and writes a graph file. Clusters become embedded custom components. Functions without
a Parametrus counterpart become 'core.import.placeholder' nodes (ports and wires are kept).

The tool is not part of the application. Input files and generated graphs of customers are not
committed to the repository.
"""
import sys, os, json, uuid, hashlib, collections, argparse, re

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from model import load, first, items, sub  # noqa: E402

SX, SY = 2.2, 1.8           # layout scale (Parametrus nodes are larger)
NS = uuid.UUID('5f1e7c53-0b7e-4a39-9a43-6a0c4e1d2b11')
HOOK_GUID = '448de216-3a12-43cf-a135-e3bfafc87744'

stats = collections.Counter()
placeholders = collections.Counter()
approx = collections.Counter()
problems = []


def nid(*parts):
    return str(uuid.uuid5(NS, '/'.join(str(p) for p in parts)))


# ---------------------------------------------------------------- values
def value_json(it):
    if 'Coordinate' in it:
        return {'t': 'pt', 'v': ';'.join(repr(float(c)) for c in it['Coordinate'])}
    if 'vector' in it:
        return {'t': 'vec', 'v': ';'.join(repr(float(c)) for c in it['vector'])}
    if 'Interval' in it:
        return {'t': 'iv', 'v': ';'.join(repr(float(c)) for c in it['Interval'])}
    if 'boolean' in it:
        return {'t': 'bool', 'v': '1' if it['boolean'] else '0'}
    if 'number' in it:
        v = it['number']
        if isinstance(v, int) and not isinstance(v, bool):
            return {'t': 'int', 'v': str(v)}
        return {'t': 'num', 'v': repr(float(v))}
    if 'string' in it:
        return None if it.get('null_string') else {'t': 'str', 'v': it['string']}
    if 'path' in it:
        return {'t': 'str', 'v': it['path']}
    return 'skip'


def pdata_json(pd):
    if not pd:
        return None
    out = {}
    for br in pd:
        path = br['path'] or '{0}'
        vals = []
        for it in br['items']:
            v = value_json(it)
            if v == 'skip':
                continue
            vals.append(v)
        out[path] = vals
    return out if any(out.values()) else None


def modifier(p):
    m = []
    if p.get('mapping') == 1: m.append('Collapse')
    if p.get('mapping') == 2: m.append('Separate')
    if p.get('simplify'): m.append('Compact')
    if p.get('reverse'): m.append('Reverse')
    return ', '.join(m) or None


def colour(c):
    # stored as Int32 ARGB, little endian: bytes 'bbggrraa' -> '#RRGGBB'
    if isinstance(c, str) and len(c) == 8:
        return '#' + (c[4:6] + c[2:4] + c[0:2]).upper()
    return '#5B8DEF'


# ---------------------------------------------------------------- graph context
class Ctx:
    def __init__(self, key, defs):
        self.key = key
        self.defs = defs
        self.nodes = []
        self.byid = {}
        self.wires = []
        self.src = {}          # gh output guid -> (node id, output index)
        self.pending = []      # (gh source guid, node id, input index)
        self.members = collections.defaultdict(list)   # gh object guid -> node ids
        self.groups = []

    def node(self, o, type_, suffix='', label=None, dx=0, dy=0, state=None, inputCount=None, collapse=None):
        p = o.get('pivot') or [0, 0]
        n = {'id': nid(self.key, o['guid'], suffix), 'type': type_,
             'x': round(p[0] * SX + dx, 1), 'y': round(p[1] * SY + dy, 1)}
        lab = label if label is not None else o.get('nick')
        if lab and (label is not None or lab != o.get('type')):
            n['label'] = lab
        if o.get('locked'):
            n['enabled'] = False
        if (o.get('items') or {}).get('Hidden'):
            n['preview'] = False         # preview switched off in the original
        if state:
            n['state'] = {k: str(v) for k, v in state.items()}
        if inputCount is not None:
            n['inputCount'] = inputCount
        if collapse:
            n['collapse'] = collapse     # editor display size: 1 = compact (symbol and name)
        n['inputs'] = []
        self.nodes.append(n)
        self.byid[n['id']] = n
        self.members[o['guid']].append(n['id'])
        return n['id']

    def inp(self, node_id, idx):
        ins = self.byid[node_id]['inputs']
        while len(ins) <= idx:
            ins.append({})
        return ins[idx]

    def set_data(self, node_id, idx, data):
        if data is not None:
            self.inp(node_id, idx)['data'] = data

    def set_mod(self, node_id, idx, mod):
        if mod:
            self.inp(node_id, idx)['modifier'] = mod

    def wire(self, a, ao, b, bi):
        self.wires.append({'from': a, 'output': ao, 'to': b, 'input': bi})

    def value_chain(self, p, tag):
        """Boolean inversion of a GH param as extra node (expressions go on the port): [(node, input)] first, last node."""
        chain = []
        anchor = {'guid': p['guid'], 'pivot': p.get('pivot'), 'nick': None, 'type': None}
        if p.get('invert'):
            m = self.node(anchor, 'std.logic.not', suffix=tag + 'inv', label='Invert', dx=-90 if tag == 'in' else 90)
            chain.append((m, 0))
            stats['inverted boolean params'] += 1
        return chain

    def connect_param(self, p, targets):
        """GH input param -> Parametrus inputs: wires, modifier, persistent data."""
        chain = self.value_chain(p, 'in')
        if chain:
            for (a, ai), (b, bi) in zip(chain, chain[1:]):
                self.wire(a, 0, b, bi)
            for (n, i) in targets:
                self.wire(chain[-1][0], 0, n, i)
            targets = [chain[0]]
        for (n, i) in targets:
            self.set_mod(n, i, modifier(p))
            if p.get('expr'):
                self.inp(n, i)['expression'] = p['expr']
                stats['param expressions'] += 1
            if p['sources'] and p.get('wiredisplay') in (1, 2):
                self.inp(n, i)['wires'] = 'hidden' if p['wiredisplay'] == 2 else 'faint'
            if p['sources']:
                for s in p['sources']:
                    self.pending.append((s, n, i))
            else:
                self.set_data(n, i, pdata_json(p.get('pdata')))

    def output(self, o, p, n, idx):
        """Registers a GH output; output flags become the modifier of the node output (same order: mapping, simplify, reverse)."""
        cur = (n, idx)
        for (m, mi) in self.value_chain(p, 'out'):
            self.wire(cur[0], cur[1], m, mi)
            cur = (m, 0)
        mod = modifier(p)
        if mod or p.get('expr'):
            outs = self.byid[cur[0]].setdefault('outputs', [])
            while len(outs) <= cur[1]:
                outs.append({})
            if mod:
                outs[cur[1]]['modifier'] = mod
                stats['output modifiers'] += 1
            if p.get('expr'):
                outs[cur[1]]['expression'] = p['expr']
                stats['param expressions'] += 1
        self.src[p['guid']] = cur

    def resolve(self):
        for (s, n, i) in self.pending:
            if s in self.src:
                a, ao = self.src[s]
                self.wire(a, ao, n, i)
            else:
                problems.append(f'{self.key}: source {s} not found (wire dropped)')

    def graph_json(self, meta=None):
        g = {'format': 'parametrus-graph', 'version': 1, 'meta': meta or {}, 'nodes': self.nodes, 'wires': self.wires}
        if self.groups:
            g['groups'] = self.groups
        return g


CHAIN_OPS = {'Subtraction': ('std.math.subtract', '-'), 'Multiplication': ('std.math.multiply', '×'), 'Division': ('std.math.divide', '÷')}

# ---------------------------------------------------------------- mapping table
# name: (type, gh input -> parametrus input (None = drop), gh output -> parametrus output, extra data, kwargs)
I = lambda n: list(range(n))
SPEC = {
    # math
    'Subtraction': ('std.math.subtract', I(2), I(1)),
    'Multiplication': ('std.math.multiply', I(2), I(1)),
    'Division': ('std.math.divide', I(2), I(1)),
    'Negative': ('std.math.negate', I(1), I(1)),
    'Absolute': ('std.math.abs', I(1), I(1)),
    'Modulus': ('std.math.modulo', I(2), I(1)),
    'Radians': ('std.math.toradians', I(1), I(1)),
    'Tangent': ('std.math.tan', I(1), I(1)),
    'Mass Addition': ('std.math.total', I(1), I(2)),
    'Round To Decimal Place': ('std.math.rounddecimals', I(3), I(2)),
    'Series': ('std.math.sequence', I(3), I(1)),
    'Range': ('std.math.dividedomain', I(2), I(1)),
    'Construct Domain': ('std.math.domain', I(2), I(1)),
    'Deconstruct Domain': ('std.math.domainbounds', I(1), I(2)),
    'Bounds': ('std.math.statistics', I(1), [6]),
    # logic
    'Equality': ('std.logic.compare', I(2), [0, 1]),
    'Larger Than': ('std.logic.compare', I(2), [2, 4]),
    'Smaller Than': ('std.logic.compare', I(2), [3, 5]),
    'Gate And': ('std.logic.and', I(2), I(1)),
    'Gate Or': ('std.logic.or', I(2), I(1)),
    'Gate Not': ('std.logic.not', I(1), I(1)),
    'Null Item': ('std.logic.nullcheck', I(1), I(3)),
    'Dispatch': ('std.list.filter', I(2), I(2)),
    'Tree Branch': ('std.tree.getbranch', I(2), I(1)),
    'Data Dam': ('core.param.data', I(1), I(1)),
    'Cull Pattern': ('std.list.filter', I(2), [0]),
    # lists
    'List Length': ('std.list.count', I(1), I(1)),
    'Split List': ('std.list.splitat', I(2), I(2)),
    'Sort List': ('std.list.sortitems', I(2), I(2)),
    'Cull Index': ('std.list.removeat', I(3), [0]),
    'Item Index': ('std.list.indexof', I(2), [1]),
    'Member Index': ('std.list.indexof', I(2), [0, None]),
    'Replace Items': ('std.list.replaceat', I(4), I(1)),
    'Insert Items': ('std.list.insertat', [0, 1, 2, None], I(1)),
    'Partition List': ('std.list.chunk', I(2), I(1)),
    'Repeat Data': ('std.list.repeatto', I(2), I(1)),
    'Duplicate Data': ('std.list.repeateach', I(3), I(1)),
    'Remove List Ends': ('std.list.firstlast', I(1), [2]),
    'First/Last': ('std.list.firstlast', I(1), I(2)),
    'Replace Nulls': ('std.list.replacenulls', I(2), I(2)),
    'Replace Members': ('std.list.replacevalues', I(3), I(1)),
    'Delete Consecutive': ('std.list.removeconsecutive', I(2), I(2)),
    'Create Set': ('std.set.distinct', I(1), I(2)),
    'Set Union': ('std.set.union', I(2), I(1)),
    'Cull Duplicates': ('std.geo.uniquepoints', I(2), [0, 1, None]),
    'Sort Duplicate Points': ('std.geo.uniquepoints', [0], I(2)),
    # trees
    'Trim Tree': ('std.tree.droplast', I(2), I(1)),
    'Flatten Tree': ('std.tree.collapse', I(2), I(1)),
    'Graft Tree': ('std.tree.separate', I(1), I(1)),
    # GH 'Front' only: removes shared leading indices (confirmed against GH)
    'Simplify Tree': ('std.tree.stripprefix', [0, 1], I(1)),
    'Unflatten Tree': ('std.tree.reshape', I(2), I(1)),
    'Flip Matrix': ('std.tree.transpose', I(1), I(1)),
    'Flip Last': ('std.tree.swaplast', I(1), I(1)),
    'Split Tree': ('std.tree.filterpaths', I(2), I(2)),
    'Tree Statistics': ('std.tree.structure', I(1), I(3)),
    'Shift Paths': ('std.tree.droplevels', I(2), I(1)),
    'Renumber Paths': ('std.tree.renumber', I(1), I(1)),
    'Replace Paths': ('std.tree.replacepaths', I(3), I(1)),
    'Construct Path': ('std.tree.makepath', I(1), I(1)),
    'Deconstruct Path': ('std.tree.pathindices', I(1), I(1)),
    # text
    'Text Split': ('std.text.split', I(2), I(1)),
    'Text Length': ('std.text.info', I(1), [0]),
    'Text Join': ('std.text.join', I(2), I(1)),
    'Replace Text': ('std.text.replace', I(3), I(1)),
    'Match Text': ('std.text.matches', I(4), I(1)),
    # geometry
    'Move': ('std.geo.move', I(2), [0, None]),
    'Dot Product': ('std.geo.vectorops', [0, 1, None], [2]),
    'Curve Middle': ('std.geo.lineprops', I(1), [4]),
    'End Points': ('std.geo.lineprops', I(1), I(2)),
    'Length': ('std.geo.lineprops', I(1), [3]),
    'Unit Vector': ('std.geo.vectorops', I(1), [0]),
    'Vector Length': ('std.geo.vectorops', I(1), [1]),
    'Vector 2Pt': ('std.geo.vectorbetween', I(3), I(2)),
    'Vector XYZ': ('std.geo.vectorxyz', I(3), I(2)),
    'Deconstruct Vector': ('std.geo.pointcoords', I(1), I(3)),
    'PolyLine': ('std.geo.polyline', I(2), [0]),
    'Explode': ('std.geo.polylineparts', [0, None], [1, 0]),
    'Curve | Curve': ('std.geo.curveintersect', I(2), I(3)),
    # cluster without embedded document (only known by its name)
    'Divide Distance Sequence': ('std.geo.dividedistances', I(3), I(1)),
    'Sort Duplicate Curves': ('std.geo.uniquecurves', I(1), I(2)),
    'removeDuplicateLines': ('std.geo.uniquecurves', I(2), I(1)),
    'Shatter': ('std.geo.splitatparams', I(2), I(1)),
    'Flip Curve': ('std.geo.flipline', I(2), I(2)),
    'Extend Curve': ('std.geo.extendline', [0, None, 1, 2], I(1)),
    # tekla
    'Part Attributes': ('tekla.part.attributes', I(7), I(1)),
    'Position': ('tekla.part.positionsettings', I(6), I(1)),
    # standard components (ids from Standard-Components.gh)
    'Construct Point': ('std.geo.pointxyz', I(3), I(1)),
    'Distance': ('std.geo.distance', I(2), I(1)),
    'Curve Closest Point': ('std.geo.closestpoint', I(2), [0, None, 2]),
    'Divide Curve': ('std.geo.dividecount', [0, 1, None], [0, None, None]),
    'Line SDL': ('std.geo.linedir', I(3), I(1)),
    'Line | Line': ('std.geo.lineline', I(2), [None, None, 0, 1]),
    'Construct Plane': ('std.geo.planeaxes', I(3), I(1)),
    'Deconstruct Plane': ('std.geo.planeprops', I(1), I(4)),
    'Amplitude': ('std.geo.scalevector', I(2), I(1)),
    'Reverse List': ('std.list.reverseorder', I(1), I(1)),
    'Shift List': ('std.list.rotate', I(3), I(1)),
    'Gate Xor': ('std.logic.xor', I(2), I(1)),
    'Minimum': ('std.math.minimum', I(2), I(1)),
    'Maximum': ('std.math.maximum', I(2), I(1)),
    'Sine': ('std.math.sin', I(1), I(1)),
    'Cosine': ('std.math.cos', I(1), I(1)),
    'Square Root': ('std.math.sqrt', I(1), I(1)),
    'Power': ('std.math.power', I(2), I(1)),
    'Random': ('std.math.random', I(3), I(1)),
    'Remap Numbers': ('std.math.mapvalue', I(3), [0, None]),
    'Integer Division': ('std.math.integerdivide', I(2), I(1)),
    'Degrees': ('std.math.todegrees', I(1), I(1)),
    'Pi': ('std.math.constant', I(1), [0]),
    'Set Intersection': ('std.set.intersection', I(2), I(1)),
    'Set Difference': ('std.set.difference', I(2), I(1)),
    'Set Difference (S)': ('std.set.symdifference', I(2), I(1)),
    'Text Fragment': ('std.text.substring', I(3), I(1)),
    'Tree Item': ('std.tree.itemat', I(4), I(1)),
}
# clusters without an embedded document, recognised by name
DOCLESS = {'Divide Distance Sequence'}
APPROX = {'Stack Trees', 'Sort Duplicate Curves', 'Sort Duplicate Points', 'Cull Duplicates', 'Divide Distance Sequence', 'Insert Items', 'Dot Product', 'Flip Last'}

# component types whose ports are variable: (type, first fixed inputs)
VARIN = {
    'Merge': ('std.tree.combine', 0), 'Easy Merge': ('std.tree.combine', 0),
    'Concatenate': ('std.text.combine', 0), 'Stream Filter': ('std.flow.pickstream', 0),
    "Pick'n'Choose": ('std.flow.pickpattern', 0), 'Weave': ('std.list.interleave', 0),
    'Entwine': ('std.tree.branchesbyinput', 0), 'Stack Trees': ('std.tree.branchesbyinput', 0),
}
VAROUT = {'Stream Gate': 'std.flow.routestream', 'Sift Pattern': 'std.list.sift', 'Explode Tree': 'std.tree.branchoutputs', 'Unweave': 'std.list.deinterleave'}

PARAMS = {
    'Number': 'core.param.number', 'Integer': 'core.param.integer', 'Text': 'core.param.text',
    'Boolean': 'core.param.boolean', 'Point': 'core.param.point', 'Vector': 'core.param.vector',
    'Data': 'core.param.data', 'Relay': 'core.param.data', 'Tree': 'core.param.data',
    'Geometry': 'core.param.data', 'Line': 'core.param.data', 'Domain': 'core.param.interval',
}


# ---------------------------------------------------------------- converters
def generic(ctx, o, type_, ins, outs, **kw):
    n = ctx.node(o, type_, **kw)
    for k, p in enumerate(o['inputs']):
        if k < len(ins) and ins[k] is not None:
            ctx.connect_param(p, [(n, ins[k])])
        elif p['sources']:
            problems.append(f'{o["type"]} "{o["nick"]}": input {p["name"]} has no Parametrus counterpart (wire dropped)')
    for k, p in enumerate(o['outputs']):
        if k < len(outs) and outs[k] is not None:
            ctx.output(o, p, n, outs[k])
    return n


# quick switch of the Tekla Position component ("Left, Top"): Plane and Depth when the input has no wire and no stored value
SWITCH_PLANE = {'Left': 'LEFT', 'Center': 'MIDDLE', 'Right': 'RIGHT'}
SWITCH_DEPTH = {'Top': 'FRONT', 'Mid': 'MIDDLE', 'Bottom': 'BEHIND'}


def tekla_position_switch(ctx, o, n):
    sw = [x.strip() for x in str(o['items'].get('Position') or '').split(',')]
    if len(sw) != 2:
        return
    for k, table, v in ((0, SWITCH_PLANE, sw[0]), (4, SWITCH_DEPTH, sw[1])):
        p = o['inputs'][k] if k < len(o['inputs']) else None
        if p is not None and not p['sources'] and not pdata_json(p.get('pdata')) and v in table:
            ctx.set_data(n, k, {'{0}': [{'t': 'str', 'v': table[v]}]})


def placeholder(ctx, o, reason='no counterpart'):
    placeholders[o['type']] += 1
    ins = [p['name'] for p in o['inputs']] if 'self' not in o else ['In']
    outs = [p['name'] for p in o['outputs']] if 'self' not in o else ['Out']
    st = {'original': o['type'], 'inputs': '|'.join(ins), 'outputs': '|'.join(outs)}
    if o.get('cguid') is not None: st['id'] = o['cguid']
    n = ctx.node(o, 'core.import.placeholder', label=o['nick'] or o['type'], state=st)
    if 'self' in o:
        ctx.connect_param(o['self'], [(n, 0)])
        ctx.src[o['self']['guid']] = (n, 0)
    else:
        for k, p in enumerate(o['inputs']): ctx.connect_param(p, [(n, k)])
        for k, p in enumerate(o['outputs']): ctx.output(o, p, n, k)
    return n


def panel_size(text, connected, bounds):
    """Text box size fitted to its content (Consolas 11: ~6.1 px per character, 13 px per line); viewers keep their size."""
    if text and not connected:
        lines = text.split('\n')
        w = max(len(l) for l in lines) * 6.1 + 18
        h = len(lines) * 13 + 8
    elif bounds and len(bounds) >= 4:
        w, h = bounds[2], bounds[3]
    else:
        w, h = 140, 80
    return str(int(round(min(400, max(80, w))))), str(int(round(min(300, max(22, h)))))


def conv_floating(ctx, o):
    t = o['type']
    sp = o['self']
    if t == 'Panel':
        pp = o['chunks'].get('PanelProperties', {})
        text = (o['items'].get('UserText') or '').replace('\r\n', '\n')
        w, h = panel_size(text, sp['sources'], o.get('bounds'))
        n = ctx.node(o, 'core.input.textbox', state={'text': text, 'multiline': '1' if pp.get('Multiline') else '0', 'w': w, 'h': h})
        ctx.connect_param(sp, [(n, 0)])
        ctx.src[sp['guid']] = (n, 0)
        return
    if t == 'Number Slider':
        s = o['chunks'].get('Slider', {})
        n = ctx.node(o, 'core.input.slider', state={'min': repr(float(s.get('Min', 0))), 'max': repr(float(s.get('Max', 1))),
                                                     'decimals': s.get('Digits', 0), 'value': repr(float(s.get('Value', 0)))})
        ctx.output(o, sp, n, 0)
        return
    if t == 'Boolean Toggle':
        n = ctx.node(o, 'core.input.toggle', state={'value': '1' if o['items'].get('ToggleValue') else '0'})
        ctx.output(o, sp, n, 0)
        return
    if t in ('Value List', 'Direction-List', 'Auto Value List'):
        lis = [items(c) for c in sub(o['_cont'], 'ListItem')]
        lines, sel = [], 0
        for k, li in enumerate(lis):
            e = str(li.get('Expression', ''))
            if len(e) >= 2 and e[0] == '"' and e[-1] == '"': e = e[1:-1]
            lines.append(f'{li.get("Name", e)}={e}')
            if li.get('Selected'): sel = k
        n = ctx.node(o, 'core.input.valuepicker', state={'items': '\n'.join(lines), 'selected': sel})
        ctx.output(o, sp, n, 0)
        return
    if t == 'Remote Sender':
        n = ctx.node(o, 'core.remote.sender', state={'key': o['nick'] or 'A', 'auto': '0'}, collapse=1)
        ctx.connect_param(sp, [(n, 0)])
        ctx.src[sp['guid']] = (n, 0)
        stats['remote'] += 1
        return
    if t == 'Remote Receiver':
        n = ctx.node(o, 'core.remote.receiver', state={'key': o['nick'] or 'A', 'auto': '0'}, collapse=1)
        ctx.output(o, sp, n, 0)
        stats['remote'] += 1
        return
    if t == 'Tekla Point':
        n = ctx.node(o, 'core.param.point', collapse=1)
        pts = [o['items'][k] for k in sorted(o['items']) if k.startswith('TeklaPoints[')]
        ctx.set_data(n, 0, {'{0}': [{'t': 'pt', 'v': p} for p in pts]} if pts else None)
        ctx.connect_param(dict(sp, pdata=None), [(n, 0)]) if sp['sources'] else None
        ctx.src[sp['guid']] = (n, 0)
        return
    if t == 'Path Mapper':
        lx = first(o['_cont'], 'lexers')
        it = items(lx) if lx else {}
        cnt = it.get('lexer_count', 1)
        srcs = [it.get(f'source[{k}]', it.get('source')) for k in range(cnt)]
        tgts = [it.get(f'target[{k}]', it.get('target')) for k in range(cnt)]
        n = ctx.node(o, 'std.tree.mappaths')
        ctx.byid[n]['preview'] = False      # no geometry of its own (like the original)
        ctx.connect_param(sp, [(n, 0)])
        ctx.set_data(n, 1, {'{0}': [{'t': 'str', 'v': s or '{A}'} for s in srcs]})
        ctx.set_data(n, 2, {'{0}': [{'t': 'str', 'v': s or '{A}'} for s in tgts]})
        ctx.src[sp['guid']] = (n, 0)
        stats['mapped'] += 1
        return
    if t == 'Relative Differences':
        # GH starts the result with a zero (same count as the input)
        n = generic(ctx, o, 'std.math.differences', I(1), I(1))
        ctx.set_data(n, 1, {'{0}': [{'t': 'bool', 'v': '1'}]})
        return
    if t == 'Null Placeholder':
        pass
    if t in PARAMS:
        n = ctx.node(o, PARAMS[t], collapse=1)   # primitive params: compact
        ctx.connect_param(sp, [(n, 0)])
        ctx.src[sp['guid']] = (n, 0)
        stats['params'] += 1
        return
    placeholder(ctx, o)


def script_text(o):
    import base64
    for ch in o['chunks'].values():
        v = ch.get('Text')
        if isinstance(v, str):
            try:
                return base64.b64decode(v).decode('utf-8', 'replace')
            except Exception:
                return v
    return ''


def conv_component(ctx, o):
    t = o['type']
    ins, outs = o['inputs'], o['outputs']
    stats['mapped'] += 1
    if t in SPEC and not (t in CHAIN_OPS and len(ins) > 2):
        if t in APPROX: approx[t] += 1
        type_, im, om = SPEC[t]
        n = generic(ctx, o, type_, im, om)
        if t == 'Position':
            tekla_position_switch(ctx, o, n)
        return
    if t in VARIN:
        type_, _ = VARIN[t]
        if t in APPROX: approx[t] += 1
        generic(ctx, o, type_, I(len(ins)), I(len(outs)), inputCount=len(ins))
        return
    if t in VAROUT:
        generic(ctx, o, VAROUT[t], I(len(ins)), I(len(outs)), state={'outputs': len(outs)})
        return
    if t == 'C# Script' and 'sum + value > MaxLen' in script_text(o):
        # known script: groups values by a maximum running sum
        approx['C# Script (Group By Max Sum)'] += 1
        generic(ctx, o, 'std.list.groupbysum', [{'L': 0, 'MaxLen': 1}.get(p['name']) for p in ins],
                [None if p['name'] == 'out' else 0 for p in outs])
        return
    if t == 'Relative Differences':
        # GH starts the result with a zero (same count as the input)
        n = generic(ctx, o, 'std.math.differences', I(1), I(1))
        ctx.set_data(n, 1, {'{0}': [{'t': 'bool', 'v': '1'}]})
        return
    if t == 'Null Placeholder':
        n = ctx.node(o, 'core.param.data', collapse=1)
        ctx.set_data(n, 0, {'{0}': [None]})
        ctx.output(o, outs[0], n, 0)
        return
    if t == 'Addition' or (t in CHAIN_OPS and len(ins) > 2):
        # GH's operators take any number of inputs: chain binary nodes left to right ((A op B) op C) ...
        nid, sym = ('std.math.add', '+') if t == 'Addition' else CHAIN_OPS[t]
        sfx = nid.rsplit('.', 1)[1][:3]
        prev = None
        for k in range(1, len(ins)):
            n = ctx.node(o, nid, suffix=f'{sfx}{k}', label=o['nick'] if k == len(ins) - 1 else sym, dx=(k - 1) * 170)
            if prev is None:
                ctx.connect_param(ins[0], [(n, 0)])
            else:
                ctx.wire(prev, 0, n, 0)
            ctx.connect_param(ins[k], [(n, 1)])
            prev = n
        ctx.output(o, outs[0], prev, 0)
        return
    if t == 'Expression':
        e = o['items'].get('Expression', 'x')
        m = re.fullmatch(r'\s*Contains\(\s*x\s*,\s*"(.*)"\s*\)\s*', e)
        if m:
            n = ctx.node(o, 'std.text.info')
            ctx.connect_param(ins[0], [(n, 0)])
            ctx.set_data(n, 1, {'{0}': [{'t': 'str', 'v': m.group(1)}]})
            ctx.output(o, outs[0], n, 1)
            return
        n = ctx.node(o, 'std.math.formula', label=o['nick'] if o['nick'] != 'Expression' else e, inputCount=max(3, 1 + len(ins)))
        ctx.set_data(n, 0, {'{0}': [{'t': 'str', 'v': e}]})
        for k, p in enumerate(ins): ctx.connect_param(p, [(n, k + 1)])
        ctx.output(o, outs[0], n, 0)
        return
    if t == 'List Item':
        # extra outputs are named by their offset: 'Item -1', 'Item +1', 'Item +2' ...
        def offset(q):
            m = re.search(r'([+-]\s*\d+)\s*$', q['name'] or '')
            return int(m.group(1).replace(' ', '')) if m else 0
        n = ctx.node(o, 'std.list.getitem')
        targets = {0: [(n, 0)], 1: [(n, 1)], 2: [(n, 2)]}
        main = None
        for k, q in enumerate(outs):
            d = offset(q)
            if d == 0 and main is None:
                main = q; continue
            sign = '+' if d > 0 else '-'
            a = ctx.node(o, 'std.math.add', suffix=f'idx{k}', label=f'Index {sign}{abs(d)}', dy=140 * k, dx=-200)
            ctx.set_data(a, 1, {'{0}': [{'t': 'int', 'v': str(d)}]})
            g = ctx.node(o, 'std.list.getitem', suffix=f'get{k}', label=f'Item {sign}{abs(d)}', dy=140 * k)
            ctx.wire(a, 0, g, 1)
            targets[0].append((g, 0)); targets[1].append((a, 0)); targets[2].append((g, 2))
            ctx.output(o, q, g, 0)
        for k, p in enumerate(ins): ctx.connect_param(p, targets[k])
        ctx.output(o, main if main is not None else outs[0], n, 0)
        return
    if t == 'Clean Tree':
        names = {'Tree': 0, 'Remove Nulls': 1, 'Remove Empty': 2}
        n = ctx.node(o, 'std.tree.removeempty')
        for p in ins:
            if p['name'] in names: ctx.connect_param(p, [(n, names[p['name']])])
            elif p['sources']: approx['Clean Tree (Remove Invalid)'] += 1
        ctx.output(o, outs[0], n, 0)
        return
    if t == 'Round':
        for k, mode in enumerate(['Nearest', 'Down', 'Up']):
            n = ctx.node(o, 'std.math.round', suffix=mode, label=['Nearest', 'Floor', 'Ceiling'][k], dy=120 * k)
            ctx.set_data(n, 2, {'{0}': [{'t': 'str', 'v': mode}]})
            ctx.connect_param(ins[0], [(n, 0)])
            ctx.output(o, outs[k], n, 0)
        return
    if t == 'Unit Z':
        n = ctx.node(o, 'std.geo.vectorxyz')
        ctx.set_data(n, 0, {'{0}': [{'t': 'num', 'v': '0.0'}]})
        ctx.set_data(n, 1, {'{0}': [{'t': 'num', 'v': '0.0'}]})
        ctx.connect_param(ins[0], [(n, 2)])
        if not ins[0]['sources'] and not ins[0]['pdata']:
            ctx.set_data(n, 2, {'{0}': [{'t': 'num', 'v': '1.0'}]})
        ctx.output(o, outs[0], n, 0)
        return
    if t == 'Reverse':
        n = ctx.node(o, 'std.math.multiply')
        ctx.connect_param(ins[0], [(n, 0)])
        ctx.set_data(n, 1, {'{0}': [{'t': 'num', 'v': '-1.0'}]})
        ctx.output(o, outs[0], n, 0)
        return
    if t == 'Rotate' and o.get('cguid') == 'b6d7ba20-cf74-4191-a756-2216a36e30a7':  # vector, axis, angle [rad]; geometry rotation has another id
        n = ctx.node(o, 'std.geo.rotate')
        d = ctx.node(o, 'std.math.todegrees', suffix='deg', label='rad → °', dx=-200, dy=80)
        ctx.wire(d, 0, n, 1)
        ctx.connect_param(ins[0], [(n, 0)])
        ctx.connect_param(ins[1], [(n, 2)])
        ctx.connect_param(ins[2], [(d, 0)])
        ctx.output(o, outs[0], n, 0)
        return
    if t == 'Line' and len(ins) == 2:
        generic(ctx, o, 'std.geo.line', I(2), I(1))
        return
    if t in ('Beam', 'Column') and len(ins) >= 4 and ins[0]['name'] == 'Curve':  # steel or concrete; a column becomes a beam along the curve
        n = ctx.node(o, 'tekla.model.beamfromline')
        for k in range(4): ctx.connect_param(ins[k], [(n, k)])
        for k in (4, 5):
            if k < len(ins) and ins[k]['sources']: approx[t + ' (Numbering/Deforming)'] += 1
        if t == 'Column': approx['Column (created as beam)'] += 1
        ctx.output(o, outs[0], n, 0)
        return
    if t == 'Beam 2Pt' and len(ins) >= 5:
        n = ctx.node(o, 'tekla.model.beamfromline')
        l = ctx.node(o, 'std.geo.line', suffix='axis', label='Axis', dx=-200, dy=0)
        ctx.wire(l, 0, n, 0)
        ctx.connect_param(ins[0], [(l, 0)])
        ctx.connect_param(ins[1], [(l, 1)])
        for k in range(2, 5): ctx.connect_param(ins[k], [(n, k - 1)])
        for k in (5, 6):
            if k < len(ins) and ins[k]['sources']: approx[t + ' (Numbering/Deforming)'] += 1
        ctx.output(o, outs[0], n, 0)
        return
    if t == 'Cluster' and 'cluster' in o:
        if restore_node(ctx, o):
            return
        conv_cluster(ctx, o)
        return
    stats['mapped'] -= 1
    placeholder(ctx, o)


def placeholder_json(o):
    """Marker JSON of a node that an export wrote as placeholder cluster (panel text 'parametrus-node:{...}'), else None."""
    for io in o.get('cluster') or []:
        text = (io.get('items') or {}).get('UserText')
        if io.get('type') != 'Panel' or not isinstance(text, str):
            continue
        text = text.replace('\r\n', '\n')
        if text.startswith('parametrus-node:'):
            return text[len('parametrus-node:'):].split('\n')[0]
    return None


def restore_node(ctx, o):
    """Placeholder cluster of an export: the original node again, its ports in the order of the cluster's params."""
    js = placeholder_json(o)
    if js is None:
        return False
    try:
        info = json.loads(js)
    except ValueError:
        return False
    type_ = info.get('type') if isinstance(info, dict) else None
    if not isinstance(type_, str):
        return False
    st = info.get('state')
    key = st['original'] if type_ == 'core.import.placeholder' and isinstance(st, dict) and isinstance(st.get('original'), str) else type_
    n = ctx.node(o, type_, state={k: v if isinstance(v, str) else str(v) for k, v in st.items()} if st else None,
                 inputCount=int(info['inputCount']) if isinstance(info.get('inputCount'), (int, float)) else None,
                 collapse=int(info['collapse']) if isinstance(info.get('collapse'), (int, float)) else None)
    nd = ctx.byid[n]
    # import placeholders always carry the name (see placeholder); other nodes only a name of their own
    if not o.get('nick') or (o.get('nick') == key and type_ != 'core.import.placeholder'):
        nd.pop('label', None)
    else:
        nd['label'] = o['nick']
    if isinstance(info.get('lacing'), str):
        nd['lacing'] = info['lacing']
    if isinstance(info.get('outputs'), list):
        nd['outputs'] = info['outputs']
    for k, p in enumerate(o['cin']):
        ctx.connect_param(p, [(n, k)])
    for k, p in enumerate(o['cout']):
        ctx.output(o, p, n, k)
    stats['restored nodes'] += 1
    return True


def conv_cluster(ctx, o):
    d = cluster_def(o, ctx.defs)
    n = ctx.node(o, d['id'], label=o['nick'] if o['nick'] != 'Cluster' else d['name'])
    for k, p in enumerate(o['cin']):
        port = d['_inorder'].get(o['parammap'].get(p['guid']))
        if port is None:
            if p['sources']: problems.append(f'cluster "{o["nick"]}": input {p["name"]} without hook')
            continue
        ctx.connect_param(p, [(n, port)])
    for k, p in enumerate(o['cout']):
        port = d['_outorder'].get(o['parammap'].get(p['guid']))
        if port is None:
            problems.append(f'cluster "{o["nick"]}": output {p["name"]} without hook')
            continue
        ctx.output(o, p, n, port)
    stats['cluster instances'] += 1


def cluster_def(o, defs):
    raw = items(o['_rawcont'])['ClusterDocument']['data']
    h = hashlib.sha1(raw).hexdigest()[:8]
    # input/output hooks are identified per instance via parammap; the definition is shared by content
    if h in defs:
        return defs[h]
    name = o['nick'] if o['nick'] and o['nick'] != 'Cluster' else (o['name'] or 'Cluster')
    inner = Ctx('c' + h, defs)
    in_hooks = {o['parammap'].get(p['guid']): p for p in o['cin']}
    out_hooks = {o['parammap'].get(p['guid']): p for p in o['cout']}
    hooks = []
    for io in o['cluster']:
        if 'self' in io and 'cluster' not in io:
            sp = io['self']
            if sp['guid'] in in_hooks:
                outer = in_hooks[sp['guid']]
                nn = inner.node(io, 'core.component.input', label=sp['nick'] or outer['nick'] or outer['name'] or 'In', state={'optional': '1'})
                inner.set_data(nn, 0, pdata_json(sp.get('pdata')))
                inner.src[sp['guid']] = (nn, 0)
                hooks.append(('in', sp['guid'], nn))
                continue
            if sp['guid'] in out_hooks:
                outer = out_hooks[sp['guid']]
                nn = inner.node(io, 'core.component.output', label=sp['nick'] or outer['nick'] or outer['name'] or 'Out')
                inner.connect_param(sp, [(nn, 0)])
                hooks.append(('out', sp['guid'], nn))
                continue
        convert_obj(inner, io)
    inner.resolve()
    add_groups(inner, o['cluster'])
    place_hooks(inner, hooks, o['cluster'])
    # port order = order of the cluster's own parameter list; the component node sorts its ports by (y, x),
    # so the hook positions are made strictly increasing in that order
    order = {}
    for kind, params in (('in', o['cin']), ('out', o['cout'])):
        hk = {g: nn for kd, g, nn in hooks if kd == kind}
        seq = []
        for p in params:
            g = o['parammap'].get(p['guid'])
            if g in hk and g not in seq: seq.append(g)
        seq += sorted((g for g in hk if g not in seq), key=lambda g: (inner.byid[hk[g]]['y'], inner.byid[hk[g]]['x']))
        prev = None
        for g in seq:
            nd = inner.byid[hk[g]]
            if prev is not None and (nd['y'], nd['x']) <= prev:
                nd['y'] = round(prev[0] + 1.0, 1)
            prev = (nd['y'], nd['x'])
        order[kind] = {g: k for k, g in enumerate(seq)}
    slug = re.sub(r'[^a-z0-9]+', '-', name.lower()).strip('-') or 'cluster'
    # the id follows the converted content: a changed conversion never collides with an older definition
    # of the same cluster that is already known (library, other open file)
    # identical content (ids and hook labels aside) = one shared definition, also for copies of a cluster with other inner GUIDs
    # hook labels are left out: GH names them per copy (e.g. 'S(0)'/'S(1)'), the first copy's labels win
    hl = [(n, n.get('label')) for n in inner.nodes if 'label' in n and n['type'] in ('core.component.input', 'core.component.output')]
    for n, _ in hl:
        n['label'] = ''
    text = json.dumps(inner.graph_json(), ensure_ascii=False, indent=1)
    for n, lab in hl:
        n['label'] = lab
    for k, i in enumerate([n['id'] for n in inner.nodes] + [g['id'] for g in inner.groups]):
        text = text.replace(i, f'#{k}')
    ch = hashlib.sha1(text.encode('utf-8')).hexdigest()[:8]
    if ch in BYCONTENT:
        d = dict(BYCONTENT[ch], _inorder=order['in'], _outorder=order['out'])
        defs[h] = d
        stats['shared cluster copies'] += 1
        return d
    d = {'format': 'parametrus-component', 'id': f'custom.{slug}.{ch}', 'name': name, 'category': 'Imported',
         'subcategory': 'Clusters', 'description': f'Imported cluster "{name}".', 'keywords': 'imported cluster',
         'symbol': '', 'revision': 1, 'kind': 'component', 'graph': inner.graph_json(),
         '_inorder': order['in'], '_outorder': order['out']}
    defs[h] = d
    BYCONTENT[ch] = d
    stats['cluster definitions'] += 1
    return d


def place_hooks(inner, hooks, objs):
    """Hook params without a stored position: inputs left of the first connected node, outputs right of it."""
    nopos = {io['self']['guid'] for io in objs if 'self' in io and not io.get('pivot')}
    for kind, guid, nn in hooks:
        if guid not in nopos:
            continue
        if kind == 'in':
            other = next((w['to'] for w in inner.wires if w['from'] == nn), None)
            dx = -260
        else:
            other = next((w['from'] for w in inner.wires if w['to'] == nn), None)
            dx = 260
        if other is None or other not in inner.byid:
            continue
        nd, od = inner.byid[nn], inner.byid[other]
        nd['x'], nd['y'] = round(od['x'] + dx, 1), od['y']


BYCONTENT = {}   # content hash -> definition
CANON = {}   # component guid -> most frequent name in the file (params can carry custom names)


def build_canon(objs):
    cnt = collections.defaultdict(collections.Counter)
    def walk(os_):
        for o in os_:
            cnt[o['cguid']][o['type']] += 1
            if 'cluster' in o: walk(o['cluster'])
    walk(objs)
    for g, c in cnt.items(): CANON[g] = c.most_common(1)[0][0]


def convert_obj(ctx, o):
    stats['objects'] += 1
    if 'cluster' in o:
        o['type'] = 'Cluster'
    elif o['cguid'] in CANON and o['type'] not in DOCLESS:
        o['type'] = CANON[o['cguid']]
    if o['type'] == 'Group':
        return
    if 'self' in o and o['type'] != 'Cluster':
        conv_floating(ctx, o)
    else:
        conv_component(ctx, o)


def add_groups(ctx, objs):
    for o in objs:
        if o['type'] != 'Group':
            continue
        it = o['items']
        ids = [it.get(f'ID[{k}]') for k in range(it.get('ID_Count', 0))]
        members = [m for g in ids for m in ctx.members.get(g, [])]
        if members:
            ctx.groups.append({'id': nid(ctx.key, o['guid']), 'name': o['nick'] or 'Group',
                               'color': colour(it.get('Colour')), 'members': members})


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('input')
    ap.add_argument('output')
    ap.add_argument('--report')
    a = ap.parse_args()
    objs = load(a.input)
    build_canon(objs)
    defs = {}
    top = Ctx('root', defs)
    for o in objs:
        convert_obj(top, o)
    top.resolve()
    add_groups(top, objs)
    comps = []
    seen = set()
    for d in defs.values():
        if d['id'] in seen:
            continue
        seen.add(d['id'])
        d = dict(d); d.pop('_inorder'); d.pop('_outorder')
        comps.append(d)
    g = top.graph_json({'description': f'Imported from {os.path.basename(a.input)} with gh2parametrus. Tekla parts are created when "Run" is on (default).'})
    g['components'] = comps
    with open(a.output, 'w', encoding='utf-8') as f:
        json.dump(g, f, ensure_ascii=False, indent=1)
    lines = [f'# Import report: {os.path.basename(a.input)}', '',
             f'- objects read: {stats["objects"]}', f'- top-level nodes: {len(top.nodes)}, wires: {len(top.wires)}, groups: {len(top.groups)}',
             f'- cluster definitions: {stats["cluster definitions"]}, cluster instances: {stats["cluster instances"]}',
             f'- remote nodes: {stats["remote"]}, output modifiers: {stats["output modifiers"]}', '',
             '## Placeholders (no Parametrus counterpart)'] + [f'- {k}: {v}' for k, v in placeholders.most_common()] + \
            ['', '## Approximations (check results)'] + [f'- {k}: {v}' for k, v in approx.most_common()] + \
            ['', f'## Problems ({len(problems)})'] + [f'- {p}' for p in problems[:200]]
    rep = '\n'.join(lines) + '\n'
    if a.report:
        open(a.report, 'w', encoding='utf-8').write(rep)
    print(rep)


if __name__ == '__main__':
    main()

"""Model -> bytes. Every size, count, offset, padding, jump, function address and string position is worked out here; the original bytes are never consulted."""
import struct
from .exceptions import AssembleError
from .models import *
from .disassembler import entries, owners
from .uib import Writer, write_value, builtin
from .reader import LISTEN, SMALL, ATTR, NODES, short

WIDTH = {'T': 2, 'K': 2, 'S': 2, 'P': 2, 'M': 2, 'C': 2, 'G': 2, 'Y': 2, 'n': 1, 'o': 1, 'b': 1, 'J': 4}
class Layout:
    """Gives each instruction its offset, then turns references into addresses."""
    def __init__(s, code):
        s.at = {}; p = 0
        for i in code:
            if id(i) in s.at: raise AssembleError('the same instruction is listed twice at %#x' % p)
            if i.op not in OPCODE: raise AssembleError('unknown instruction %r' % i.op)
            f = OPS[OPCODE[i.op]][1]
            if len(f) != len(i.args): raise AssembleError('%s takes %d operands, got %d' % (i.op, len(f), len(i.args)))
            s.at[id(i)] = p; i.at = p; p += 1 + sum(struct.calcsize(LISTEN[OPCODE[i.op], 3 if a.kind == 3 else 0]) if k == 'L' else WIDTH[k] for k, a in zip(f, i.args))
        s.at[id(END)] = s.size = p
    def ref(s, i):
        if i is None: return NONE
        if id(i) not in s.at: raise AssembleError('reference to an instruction that is not in the page (%s)' % getattr(i, 'op', i))
        return s.at[id(i)]
    def deep(s, i, depth): return NONE if i is None else depth << 27 | 2 * s.ref(i)
def code(w, L, items, again):
    for i in items:
        o = OPCODE[i.op]; w.u8(o)
        for k, a in zip(OPS[o][1], i.args):
            if k == 'J':
                if a is None: raise AssembleError('jump without a target at %#x' % i.at)
                w.u32(L.ref(a))
            elif k == 'L':
                v = [a.slot, a.kind, a.member, L.deep(a.handler, a.depth) | (id(a.handler) in again)] + ([L.deep(a.refresh, a.depth) | (id(a.refresh) in again)] if o == 52 else []) + ([a.of] if a.kind == 3 else [])
                try: w.raw(struct.pack(LISTEN[o, 3 if a.kind == 3 else 0], *v))
                except (struct.error, KeyError) as e: raise AssembleError('listener at %#x: %s' % (i.at, e)) from e
            else: (w.u16 if WIDTH[k] == 2 else w.u8)(a)

def listeners(p):
    """The number of listener slots of each class is the span its own code uses; it is written in the record and in ConstructListenerStorage."""
    ok = {id(y) for y in p.code}
    if any(id(x) not in ok for r in p.records for _, x, _ in entries(r)): raise AssembleError('a record points to an instruction that is not in the page')
    G = [[] for _ in p.records]; I = [[] for _ in p.records]
    for c, _, f in owners(p)[0]:
        if c is not None:
            for x in f:
                if x.op == 'ConstructListenerStorage': I[c].append(x)
                G[c] += [a.slot for a in x.args if isinstance(a, Listener)]
    for r, g, i in zip(p.records, G, I):
        if isinstance(r, ClassRecord): r.listeners = max(g) - min(g) + 1 if g else 0
        for x in i: x.args[0] = r.listeners
def build_page(p, types=None):
    L = Layout(p.code); listeners(p); w = Writer(); w.raw(MAGIC); w.u32(REVISION); w.u8(0); a, z = w.hole(), w.hole(); w.u32(p.line_index); w.text(p.table)
    words = [0] * (max(p.deps) // 32 + 1) if p.deps else []
    for d in p.deps: words[d // 32] |= 1 << d % 32
    w.u16(len(words)); [w.u32(x) for x in words]; w.u16(len(p.exports))
    if len(p.exports) != len(p.records): raise AssembleError('%d exports, %d records' % (len(p.exports), len(p.records)))
    for n, k, f, h in p.exports: w.u32(n); w.u8(k); w.u8(f); w.u32(h)
    if p.aliases:
        with Sized(w):
            w.u16(len(p.aliases))
            for n, d, m, f in p.aliases: w.u32(n); w.u16(d); w.u32(m); w.u8(f)
    else: w.u32(0)
    for e, r in zip(p.exports, p.records):
        if e[1] != r.kind: raise AssembleError('export kind %d, record kind %d' % (e[1], r.kind))
        record(w, r, L, types)
    w.raw(bytes(10)); w.fill(a, w.p); w.fill(z, w.p + L.size); code(w, L, p.code, {id(x) for r in p.records if isinstance(r, ClassRecord) for x in r.refresh}); return bytes(w.b)
class Sized:
    """u32 size in front of what is written inside the with."""
    def __init__(s, w): s.w = w
    def __enter__(s): s.h = s.w.hole()
    def __exit__(s, *e): s.w.fill(s.h, s.w.p - s.h - 4)
def record(w, r, L, types):
    k = r.kind
    if k == 6: w.u32(r.tag); w.u8(r.flag); w.u32(len(r.values)); [(w.u32(v), w.text(n)) for v, n in r.values]; return
    if k == 9:
        with Sized(w):
            w.u16(len(r.rules))
            for n, b, x, base, vs in r.rules: w.text(n); w.u8(b); w.raw(struct.pack('<d', x)); w.u16(base); w.u16(len(vs)); [(w.u32(a), w.text(t)) for a, t in vs]
        return
    if k == 10: return constants(w, r, types)
    w.u8(r.flag); w.u16(r.depth)
    if (r.depth > 1) != (r.base is not None): raise AssembleError('base type and depth disagree')
    if r.base: w.u16(r.base[0]); w.u32(r.base[1])
    [w.u32(L.ref(x)) for x in r.init]; w.array([NONE if v is None else 1 << 31 | L.ref(v) if isinstance(v, Ins) else v for v in r.defaults]); w.array([L.ref(x) for x in r.evaluate]); w.array([L.ref(x) for x in r.final])
    w.array(notify(r, L)); w.array([L.ref(x) for x in r.refresh]); w.u32(r.listeners); w.pad(); n = len(r.symbols); w.u32(n); [(w.u16(x[3]), w.u16(x[4])) for x in r.symbols]
    if n: w.u32(6 * n); [(w.u32(x[0]), w.u8(x[1]), w.u8(x[2])) for x in r.symbols]
    with Sized(w):
        if r.members is not None: w.u32(len(r.members)); [(w.u32(m[0]), w.u8(m[1]), w.u16(m[2]), w.u16(m[3]), w.u16(m[4])) for m in r.members]
    w.u16(r.slots)
    if k == 1:
        u = r.ui; w.u16(u['content_slots']); w.u16(len(u['named'])); [(w.u32(n), w.u32(L.ref(a))) for n, a in u['named']]
        w.u8(u['string'] is not None); u['string'] is not None and w.u32(u['string'])
        w.u8(u['peer'] is not None); u['peer'] and (w.u16(u['peer'][0]), w.u32(u['peer'][1])); w.u16(len(u['parts'])); [(w.u32(a), w.u16(b)) for a, b in u['parts']]
    else:
        w.u8(r.flags[0]); w.u8(r.flags[1])
        if k == 3:
            e = r.effect; w.array([L.ref(x) for x in e['a']]); w.array([L.ref(x) for x in e['b']]); w.u32(len(e['names'])); [w.u32(x) for x in e['names']]; w.u32(e['main']); w.u32(e['renderer'])
            if e['renderer']:
                with Sized(w):
                    if e['payload']:
                        with Sized(w): effect(w, e['payload'])
        elif k == 7: a, b, c, f, x, y = r.peer; w.u16(a); w.u32(b); w.u32(c); w.u8(f); w.pairs(x); w.pairs(y)
        elif k == 5: w.u32(r.query[0]); w.u16(r.query[1])
    with Sized(w):
        base = w.p; h = [w.hole() for _ in range(3)]; w.u16(len(r.properties)); [prop(w, p, k, types) for p in r.properties]
        if r.listened is not None: w.fill(h[0], w.p - base); w.u32(len(r.listened)); [w.u32(x) for x in r.listened]
        for q, ms in ((h[1], r.methods), (h[2], r.virtuals)):
            if ms is not None: w.fill(q, w.p - base); w.u16(len(ms)); [method(w, m, L) for m in ms]
    for v in (r.exported, r.overrides): w.pairs([(L.deep(c, d), x) for c, d, x in v])
def node(w, n):
    c, cls, m = NODES.get(n.kind, (None,) * 3)
    if c is None or len(n.inputs) != m or len(n.choices) != c + (n.kind == 5): raise AssembleError('effect operation %r' % n.kind)
    w.raw(bytes((3, 0, n.kind))); [w.raw(bytes((3, cls, x))) for x in n.choices[:c]]; [node(w, x) for x in n.inputs]; [w.raw(bytes((3, 1, x))) for x in n.choices[c:]]
    for o, t, v in n.attrs: w.raw(bytes((o, 3, t, 0)) + struct.pack(ATTR[t], *v))
def effect(w, e):
    [w.u32(x) for x in e['head'][:4]]; w.u8(e['head'][4]); w.u32(len(e['props']))
    for t, i, k, f, v in e['props']: w.text(t); w.u8(i); w.u8(k | 128); w.u32(f); [w.u32(x) for x in v]
    
    with Sized(w): node(w, e['tree'])
    w.u32(len(e['vars']))
    for q in e['vars']:
        w.u32(q[0][0]); w.u8(q[0][1]); w.u32(q[1]); w.text(q[2])
        for j, x in enumerate(q[3:]): [w.u32(y) for y in x] if isinstance(x, tuple) else w.text(x) if x is None or isinstance(x, str) else w.u8(x) if q[1] == 6 and j == 7 else w.u32(x)
    w.u32(len(e['textures']))
    for q in e['textures']: [(w.text if i in (1, 2, 3, 4, 6, 8, 10) else w.u32)(x) for i, x in enumerate(q)]
    a, b, c = e['after']; w.u32(a); w.u32(b); w.u8(c); w.u32(len(e['passes']))
    for f, *parts in e['passes']:
        w.u32(f)
        with Sized(w):
            w.u32(sum(2 << i for i, x in enumerate(parts) if x)); w.u32(0); w.u32(0); pos = 36
            for x in parts: w.u32(len(x)); w.u32(pos if x else 0); pos += len(x)
            [w.raw(x) for x in parts]
def notify(r, L):
    if r.notify is None: return []
    n = len(r.notify)
    if n % 2: raise AssembleError('odd number of notify slots')
    again = {id(x) for x in r.refresh}   # bit 0 = this function is one of the refresh functions
    ix = []; body = []; p = 1 + (n + 1) // 2
    for s in r.notify:
        if s is None: ix.append(0); continue
        ix.append(p + len(body)); body += [L.deep(c, d) | (id(c) in again) for c, d in s] + [NONE]
    if ix and max(ix) > 0xffff: raise AssembleError('notify table too large')
    return [n] + list(struct.unpack('<%dI' % (n // 2), struct.pack('<%dH' % n, *ix))) + body
def prop(w, p, kind, types):
    w.u32(p.name); w.u8(p.b1); w.u8(p.b2); w.u8(p.required_text is not None); p.required_text is not None and w.u32(p.required_text); w.u8(p.b4)
    w.u8(p.limits is not None); p.limits is not None and [w.u16(x) for x in p.limits]; w.u16(p.type); [w.u16(x) for x in p.ident]
    if kind == 4: w.u16(p.overrides)
    if kind == 5:
        w.u8(p.default is not None); p.default is not None and write_value(w, builtin(types, p.type) if types else None, p.default); w.u8(p.b5); w.u16(p.convert)
def method(w, m, L):
    w.u8((m.ret is not None) | (m.params is not None) << 1 | m.bit4 << 2 | (m.owner is not None) << 3 | m.shown_as_itself << 4 | (m.shown_as is not None) << 5 | (m.marks is not None) << 6); w.u32(m.name); w.u32(L.deep(m.code, m.depth)); w.u32(m.ident)
    if m.ret is not None: w.u16(m.ret)
    if m.params is not None:
        k = len(m.params)
        if m.param_names is None or len(m.param_names) != k: raise AssembleError('%d parameters without the same number of names' % k)
        w.u8(k); [w.u16(x) for x in m.params]; w.u32(k); [w.u32(x) for x in m.param_names]
    if m.shown_as is not None: w.u32(len(m.shown_as)); [w.u32(x) for x in m.shown_as]
    if m.owner is not None: w.u32(m.owner)
    if m.marks is not None: w.text(m.marks[0]); w.u32(len(m.marks[1])); [w.u32(x) for x in m.marks[1]]
def constants(w, r, types):
    with Sized(w):
        A, B, C = w.hole(), w.hole(), w.hole(); k = len(r.types); w.u32(k); w.u8(r.wide); w.u16(r.ruleset); w.pad(2); [w.u16(t) for t in r.types]
        if len(r.names) != k or any(len(s) != k for s in r.sets): raise AssembleError('constants: names, types and sets differ in length')
        v = Writer(); v.u8(0xff); off = []
        for t, x in r.values: off.append(v.p); write_value(v, t, x)
        if not r.wide and off and off[-1] > 0xffff: raise AssembleError('constants need wide offsets')
        at = []
        for s in r.sets: w.pad(); at.append(w.p); [(w.u32 if r.wide else w.u16)(off[i]) for i in s]
        if r.ruleset == NONE & 0xffff: w.fill(A, at[0])
        else: w.fill(A, w.p); w.u16(len(at)); [(w.u32(off[q]), w.u32(a)) for q, a in zip(r.keys, at)]
        w.fill(C, w.p); w.raw(v.b); w.fill(B, w.p); [w.text(n) for n in r.names]

def blob(w, items, put):
    with Sized(w):
        q = w.p; w.u16(len(items)); h = [w.hole() for _ in items]
        for i, x in zip(h, items): w.fill(i, w.p - q); put(x)
def build_table(t):
    w = Writer(); w.raw(MAGIC); w.u32(REVISION); w.u8(1); h = [w.hole() for _ in range(3)]; w.text(None); sp = w.hole(); w.u16(len(t.deps)); [w.u32(x) for x in t.deps]; w.raw(bytes(6)); w.u16(len(t.types))
    for k, v in t.types: w.u16(0xfffe if k is None else k); (w.u16 if k is None else w.u32)(v)
    if [len(x) for x in t.ids] != [len(x) for x in (t.ctors, t.props, t.events, t.methods)] or len(t.hashes) != len(t.types): raise AssembleError('members without identity')
    [w.pairs(x) for x in t.ids]; V = lambda a: (w.u16(len(a)), [w.u16(x) for x in a])
    def names(a): w.pad(); w.u32(len(a)); [(w.u16(x), w.u32(y)) for x, y in a]
    blob(w, t.ctors, lambda x: (w.u16(x[0]), V(x[1]))); names(t.props); blob(w, t.methods, lambda x: (w.u16(x[0]), w.u8(x[1]), w.u32(x[2]), None if x[1] else V(x[3]))); names(t.events)
    [w.u32(x) for x in t.hashes]; w.u16(0); w.u16(len(t.consts)); q = w.p; o = [w.hole() for _ in range(len(t.consts) + bool(t.consts))]
    for i, (ty, m, v) in zip(o, t.consts): w.fill(i, w.p - q); w.u16(ty); w.u8(m); w.u32(v[0]) if m else write_value(w, builtin(t.types, ty), v)
    if o: w.fill(o[-1], w.p - q)
    V32 = t.listed; w.u16(len(V32)); [w.u32(x) for x in V32]; w.u32(0); w.fill(sp, w.p); z = w.hole(); w.u32(len(t.strings)); b = w.p; o = [w.hole() for _ in range(len(t.strings) + 1)]
    for i, s in zip(o, t.strings): w.fill(i, w.p - b); w.text(s)
    w.fill(o[-1], w.p - b); w.fill(z, w.p - b); [w.fill(x, w.p) for x in h]; w.u32(len(t.lines)); o = [w.hole() for _ in t.lines]
    for i, L in zip(o, t.lines): w.fill(i, w.p); lines(w, L)
    return bytes(w.b)
def lines(w, L):
    with Sized(w):
        pos = line = col = 0
        for o, l, c, f in L:
            o = o.at if isinstance(o, Ins) else o
            if f == 8: s = None; line, col = l, c
            else:
                s = o - pos; line += l; col += c; f = f or short(s, l, c)
                if s < 1: raise AssembleError('line entries out of order at %#x' % o)
                if f == 8 or short(s, l, c) > f and not (c == l == 0 and s <= 8): f = 8; s = None   # the step no longer fits: write the running position
            pos = o
            if s is None: w.raw(((o << 39 | (line & 0xfffff) << 19 | col & 0x7ffff) << 3 | 7).to_bytes(8, 'little')); continue
            lb, cb, ob = SMALL[f]; v = (s - 1) << ob | (l & (1 << lb) - 1) << cb | c & (1 << cb) - 1; w.raw((v << {1: 1, 2: 2, 4: 3}[f] | {1: 0, 2: 1, 4: 3}[f]).to_bytes(f, 'little'))
def link_lines(t, pages):
    """Ties the line entries of the given pages to their instructions, so that they follow an edit."""
    for p in pages:
        if p.line_index >> 31:
            i = p.line_index & 0x7fffffff; at = {x.at: x for x in p.code}; t.lines[i] = [(at[o] if o in at else o, l, c, f) for o, l, c, f in t.lines[i]]
def insert(p, before, items, first=False):
    """Puts new instructions in front of one instruction. first=True also moves every reference to it (a function start, a jump target) to the new code."""
    i = next((n for n, x in enumerate(p.code) if x is before), None)
    if i is None: raise AssembleError('that instruction is not in the page')
    if not items: return
    if first: retarget(p, before, items[0])     # before the new code goes in: a jump of its own to `before` must keep its target
    p.code[i:i] = items
def retarget(p, old, new):
    """Makes every reference to one instruction, in code and records, point to another."""
    def f(x):
        if x is old: return new
        if isinstance(x, list): return [f(y) for y in x]
        if isinstance(x, tuple): return tuple(f(y) for y in x)
        if isinstance(x, dict): return {k: f(v) for k, v in x.items()}
        return x
    for x in p.code:
        x.args = [f(a) for a in x.args]
        for a in x.args:
            if isinstance(a, Listener): a.handler = f(a.handler); a.refresh = f(a.refresh)
    for r in p.records:
        if not isinstance(r, ClassRecord): continue
        for n in ('init', 'defaults', 'evaluate', 'final', 'notify', 'refresh', 'ui', 'effect', 'exported', 'overrides'): setattr(r, n, f(getattr(r, n)))
        for m in (r.methods or []) + (r.virtuals or []): m.code = f(m.code)

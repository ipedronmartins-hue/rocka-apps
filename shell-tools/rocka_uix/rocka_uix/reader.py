"""Bytes -> model. The order of every field is the order in which uixn.dll reads it; see docs/CLASS_REGISTRY.md."""
import functools, struct
from .exceptions import FormatError
from .models import *
from .uib import Reader, read_value, builtin
LISTEN = {(50, 0): '<HBHI', (50, 3): '<HBHIH', (52, 0): '<HBHII', (52, 3): '<HBHIIH'}

def guarded(f):
    """Bytes that lead the reader out of its bounds are a format error, whatever Python calls it."""
    @functools.wraps(f)
    def g(*a, **k):
        try: return f(*a, **k)
        except (struct.error, IndexError, KeyError, OverflowError) as e: raise FormatError('broken data: %s' % e) from e
    return g
def header(r):
    if r.take(4) != MAGIC or r.u32() != REVISION: raise FormatError('not UIB revision 1292')
    return r.boolean()
class Code:
    """Decodes the code first, so that every address in the records can become a reference."""
    def __init__(s, r, a, z):
        q = Reader(r.d, a, z); s.at = {}; s.list = []; fix = []; s.bits = []
        while q.p < z:
            st = q.p - a; o = q.u8()
            if o not in OPS: raise FormatError('opcode %#x at %#x' % (o, st))
            n, f = OPS[o]; i = Ins(n, [], st)
            for k in f:
                if k == 'J': i.args.append(q.u32('calc')); fix.append((i, len(i.args) - 1))
                elif k == 'L':
                    y = q.d[q.p + 2] if q.p + 2 < z else 0
                    v = struct.unpack(LISTEN[o, 3 if y == 3 else 0], q.take(struct.calcsize(LISTEN[o, 3 if y == 3 else 0]))); q.cov['data'] -= 4 * (o == 52) + 4; q.cov['calc'] += 4 * (o == 52) + 4
                    if y > 3: raise FormatError('listener kind %d at %#x' % (y, st))
                    i.args.append(Listener(v[0], y, v[2], v[3], 0, v[4] if o == 52 else None, v[-1] if y == 3 else None)); fix.append((i, len(i.args) - 1))
                else: i.args.append(q.u16('calc' if o == 49 else 'data') if k in 'TKSPMCGY' else q.u8())
            s.at[st] = i; s.list.append(i)
        s.at[z - a] = END; r.cov.update(q.cov)
        for i, n in fix:
            v = i.args[n]
            if isinstance(v, Listener):
                v.handler, v.depth, odd = s.deep(v.handler); s.bits.append((v.handler, odd, i.at)); v.has_refresh = v.refresh is not None
                if v.has_refresh:
                    v.refresh, dp, odd = s.deep(v.refresh); s.bits.append((v.refresh, odd, i.at))
                    if v.handler is None: v.depth = dp
                    if v.refresh and dp != v.depth: raise FormatError('listener with two depths at %#x' % i.at)
            else: i.args[n] = s.ref(v)
    def ref(s, v):
        if v == NONE: return None
        if v not in s.at: raise FormatError('address %#x is not the start of an instruction' % v)
        return s.at[v]
    def deep(s, v):
        if v == NONE: return None, 0, 0
        return s.ref((v & 0x7ffffff) >> 1), v >> 27, v & 1

@guarded
def read_page(d, name='', types=None):
    r = Reader(bytes(d)); shared = header(r); a, z = r.u32('calc'), r.u32('calc'); line = r.u32(); table = r.text()
    if shared or table is None: raise FormatError('this is a shared table, not a page')
    if not r.p < a <= z == len(d): raise FormatError('code %#x-%#x in %#x bytes' % (a, z, len(d)))
    code = Code(r, a, z); words = [r.u32() for _ in range(r.count())]
    deps = [32 * i + b for i, w in enumerate(words) for b in range(32) if w >> b & 1]
    if words and not words[-1]: raise FormatError('dependency map with an empty last word')
    ex = [(r.u32(), r.u8(), r.boolean(), r.u32()) for _ in range(r.count())]; n = r.u32('calc'); e = r.p + n; al = []
    if n: al = [(r.u32(), r.u16(), r.u32(), r.boolean()) for _ in range(r.count())]
    r.at(e, 'end of aliases'); recs = [record(r, k, code, types) for _, k, _, _ in ex]
    known = {id(x) for q in recs if isinstance(q, ClassRecord) for x in q.refresh}
    for h, odd, at in code.bits:
        if h and (id(h) in known) != bool(odd): raise FormatError('listener bit at %#x' % at)
    if r.u16('calc') or r.u16('calc') or r.u16('calc') or r.u32('calc'): raise FormatError('a page with a shared table has mappings, constants or an identity')
    r.at(a, 'code'); total = sum(r.cov.values())
    if total != len(d): raise FormatError('%d of %d bytes accounted for' % (total, len(d)))
    return Page(name, table, line, deps, ex, al, recs, code.list, bytes(d), dict(r.cov))

def record(r, kind, code, types):
    if kind == 6: tag = r.u32(); return EnumRecord(r.boolean(), tag, [(r.u32(), r.text()) for _ in range(r.count(4))])
    if kind == 9:
        n = r.u32('calc'); e = r.p + n; o = [(r.text(), r.boolean(), struct.unpack('<d', r.take(8))[0], r.u16(), [(r.u32(), r.text()) for _ in range(r.count())]) for _ in range(r.count())]
        r.at(e, 'end of rules'); return RulesRecord(o)
    if kind == 10: return constants(r, types)
    if kind not in (1, 2, 3, 4, 5, 7): raise FormatError('export kind %d' % kind)
    flag, depth = r.boolean(), r.u16(); base = (r.u16(), r.u32()) if depth > 1 else None; init = [code.ref(r.u32('calc')) for _ in range(3)]
    dv = [None if v == NONE else code.ref(v & 0x7fffffff) if v >> 31 else v for v in r.array()]
    m = 4 * sum(isinstance(v, Ins) for v in dv); r.cov['data'] -= m; r.cov['calc'] += m   # bit 31: not a constant but the function that makes the value
    F = lambda: [code.ref(v) for v in r32calc(r)]
    ev, fi = F(), F(); no = notify(r, code, depth); rf = F(); known = {id(x) for x in rf}
    if any((id(x) in known) != bool(o) for q in no or [] for x, _, o in q or []): raise FormatError('notify bit does not say refresh')
    no = no and [q and [(x, y) for x, y, _ in q] for q in no]; nl = r.u32('calc'); r.pad(); n = r.count(4); sy = [(r.u16(), r.u16()) for _ in range(n)]
    if n:
        if r.u32('calc') != 6 * n: raise FormatError('symbol size')
        sy = [(r.u32(), r.u8(), r.u8()) + sy[i] for i in range(n)]
    n = r.u32('calc'); e = r.p + n; mb = [(r.u32(), r.u8(), r.u16(), r.u16(), r.u16()) for _ in range(r.count(4))] if n else None; r.at(e, 'end of members'); slots = r.u16()
    ui = fl = ef = pe = qu = None
    if kind == 1:
        ui = {'content_slots': r.u16(), 'named': [(r.u32(), code.ref(r.u32('calc'))) for _ in range(r.count())]}
        ui['string'] = r.u32() if r.boolean('calc') else None; ui['peer'] = (r.u16(), r.u32()) if r.boolean('calc') else None; ui['parts'] = [(r.u32(), r.u16()) for _ in range(r.count())]
    else:
        fl = (r.boolean(), r.boolean())
        if kind == 3:
            ef = {'a': [code.ref(v) for v in r32calc(r)], 'b': [code.ref(v) for v in r32calc(r)], 'names': [r.u32() for _ in range(r.count(4))], 'main': r.u32(), 'renderer': r.u32()}
            if ef['renderer']: ef['payload'] = effect(r)
        elif kind == 7: pe = (r.u16(), r.u32(), r.u32(), r.boolean(), r.pairs(), r.pairs())
        elif kind == 5: qu = (r.u32(), r.u16())
    n = r.u32('calc'); q = Reader(r.d, r.p, r.p + n); base_at = r.p; r.p += n; o = [q.u32('calc') for _ in range(3)]
    if r.p > r.end: raise FormatError('members past the end')
    pr = [prop(q, kind, types) for _ in range(q.count())]; li = me = vi = None
    if o[0]: q.at(base_at + o[0], 'listened names'); li = [q.u32() for _ in range(q.count(4))]
    if o[1]: q.at(base_at + o[1], 'methods'); me = methods(q, code)
    if o[2]: q.at(base_at + o[2], 'virtual methods'); vi = methods(q, code)
    q.at(r.p, 'end of members'); r.cov.update(q.cov)
    A = lambda: [code.deep(x)[:2] + (y,) if not x & 1 or x == NONE else odd_address(x) for x, y in calcpairs(r)]
    return ClassRecord(kind, flag, depth, base, init, dv, ev, fi, no, rf, nl, sy, mb, slots, ui, fl, ef, pe, qu, pr, li, me, vi, A(), A())
def odd_address(x): raise FormatError('odd method address %#x' % x)
def r32calc(r): r.pad(); return [r.u32('calc') for _ in range(r.count(4))]
def calcpairs(r): r.pad(); return [(r.u32('calc'), r.u32()) for _ in range(r.count(4))]
def notify(r, code, depth):
    """Which functions run when a property changes: number of slots, one u16 start index per slot (0 = nobody), then lists closed by -1."""
    v = r32calc(r)
    if not v: return None
    n = v[0]; h = (n + 1) // 2
    if 1 + h > len(v): raise FormatError('notify table of %d slots in %d words' % (n, len(v)))
    ix = struct.unpack('<%dH' % (2 * h), struct.pack('<%dI' % h, *v[1:1 + h])); p = 1 + h; out = []
    if n % 2: raise FormatError('odd number of notify slots')
    for i in ix:
        if not i: out.append(None); continue
        if i != p: raise FormatError('notify list at %d, expected %d' % (i, p))
        L = []
        while v[p] != NONE:
            c, dp, odd = code.deep(v[p]); L.append((c, dp, odd)); p += 1
            if p >= len(v): raise FormatError('open notify list')
        p += 1; out.append(L)
    if p != len(v): raise FormatError('notify table has %d words left' % (len(v) - p))
    return out
def prop(q, kind, types):
    p = Property(q.u32(), q.boolean(), q.boolean()); p.required_text = q.u32() if q.boolean('calc') else None; p.b4 = q.boolean()
    p.limits = (q.u16(), q.u16()) if q.boolean('calc') else None; p.type = q.u16(); p.ident = (q.u16(), q.u16())
    if kind == 4: p.overrides = q.u16()
    if kind == 5:
        if q.boolean('calc'): p.default = read_value(q, builtin(types, p.type) if types else None)
        p.b5 = q.boolean(); p.convert = q.u16()
    return p
def methods(q, code):
    out = []
    for _ in range(q.count()):
        f = q.u8()
        if f & 0x80: raise FormatError('method flags %#x' % f)
        q.cov['data'] -= 1; q.cov['calc'] += 1
        n = q.u32(); c, dp, odd = code.deep(q.u32('calc')); m = Method(n, c, dp, q.u32(), bit4=bool(f & 4), shown_as_itself=bool(f & 16))
        if f & 1: m.ret = q.u16()
        if f & 2:
            k = q.u8('calc'); m.params = [q.u16() for _ in range(k)]
            if q.u32('calc') != k: raise FormatError('parameter count')
            m.param_names = [q.u32() for _ in range(k)]
        if f & 48 == 48: raise FormatError('method flags 0x10 and 0x20 together')
        if f & 32: m.shown_as = [q.u32() for _ in range(q.count(4))]
        if f & 8: m.owner = q.u32()
        if f & 64: m.marks = [q.text(), [q.u32() for _ in range(q.count(4))]]
        if odd: raise FormatError('odd method address')
        out.append(m)
    return out
def constants(r, types):
    n = r.u32('calc'); end = r.p + n; A, B, C, k = r.u32('calc'), r.u32('calc'), r.u32('calc'), r.u32('calc'); w = r.boolean(); rs = r.u16(); r.pad(2); T = [r.u16() for _ in range(k)]
    if k > 200000 or not r.p <= A <= C <= B <= end <= len(r.d): raise FormatError('constants layout')
    ns = 1 if rs == 0xffff else struct.unpack_from('<H', r.d, A)[0]; at = []; sets = []
    for _ in range(ns): r.pad(); at.append(r.p); sets.append([(r.u32 if w else r.u16)('calc') for _ in range(k)])
    if rs == 0xffff: keys = None; r_ok = at == [A]
    else:
        r.pad(4 if r.p != A else 1); r.at(A, 'rule index'); r.u16('calc'); ky = [(r.u32('calc'), r.u32('calc')) for _ in range(ns)]; keys = [x[0] for x in ky]; r_ok = [x[1] for x in ky] == at
    if not r_ok: raise FormatError('constants sets')
    r.at(C, 'values')
    if r.u8('calc') != 0xff: raise FormatError('values do not start with ff')
    use = {}
    for o, t in [(o, None) for o in keys or []] + [(o, t) for s in sets for o, t in zip(s, T)]:
        t = 209 if t is None else t   # here a type is a built-in id, not an index of the table
        if use.setdefault(o, t) != t and VALUE.get(t, t) != VALUE.get(use[o], use[o]): raise FormatError('one value at %d for types %s and %s' % (o, use[o], t))
    O = sorted(use); vals = []; ix = {}
    for o, nx in zip(O, O[1:] + [B - C]):
        r.at(C + o, 'value'); ix[o] = len(vals); vals.append((use[o], read_value(r, use[o], nx - o))); r.at(C + nx, 'end of value')
    r.at(B, 'names'); names = [r.text() for _ in range(k)]; r.at(end, 'end of constants')
    return ConstantsRecord(rs, bool(w), T, names, vals, [[ix[o] for o in s] for s in sets], [ix[o] for o in keys] if keys else None)
PROP_BYTES = {0: 4, 1: 4, 2: 8, 3: 12, 4: 16, 5: 0, 6: 4, 7: 0, 8: 0, 9: 0, 11: 0}   # effect property types (uixn 0x11b9a0): integer, float, vectors, 5 image, 6 colour, 7 image array, 8 surface, 9 matrix, 11 visual
ATTR = {0: '<i', 1: '<f', 2: '<2f', 3: '<3f', 4: '<4f', 10: '<B'}; NODES = {1: (0, None, 0), 2: (0, None, 0), 3: (2, 2, 2), 5: (0, None, 1), 6: (0, None, 0), 7: (0, None, 0), 11: (0, None, 0)}   # choices before the inputs, their class, inputs
def node(r, end):
    if r.u8('calc') != 3 or r.u8('calc'): raise FormatError('operation at %#x' % (r.p - 1))
    k = r.u8(); ch = []; at = []; inp = []
    if k not in NODES: raise FormatError('operation kind %d' % k)
    def choice(c):
        if r.u8('calc') != 3 or r.u8('calc') != c: raise FormatError('operation choice at %#x' % (r.p - 1))
        ch.append(r.u8())
    n, c, m = NODES[k]
    for _ in range(n): choice(c)
    for _ in range(m): inp.append(node(r, end))
    if k == 5: choice(1)
    while r.p < end and r.d[r.p] in (5, 8, 12, 16):
        o = r.u8()
        if r.u8('calc') != 3: raise FormatError('operation attribute')
        t = r.u8()
        if t not in ATTR or r.u8('calc'): raise FormatError('operation attribute type %d' % t)
        at.append((o, t, struct.unpack(ATTR[t], r.take(struct.calcsize(ATTR[t])))))
    return EffectNode(k, ch, at, inp)
def effect(r):
    """Renderer payload: the properties the page may set, the operation tree the shaders were made from, the variables, the textures and two passes of
    DirectX shaders. Engine code: properties 0x10e19c and 0x11b9a0, variables 0x11c0f0, 0x11c330 and 0x11c3c4, textures 0x11bbe4, passes 0x126fe4."""
    n = r.u32('calc'); end = r.p + n
    if not n: return None
    if r.u32('calc') != n - 4: raise FormatError('payload size')
    e = {'head': (r.u32(), r.u32(), r.u32(), r.u32(), r.u8())}; P = e['props'] = []; V = e['vars'] = []; X = e['textures'] = []; e['passes'] = []
    if e['head'][4] not in (0, 1, 255): raise FormatError('effect flag')   # any value but 0 means yes; the engine's own effects have 255
    for _ in range(r.count(4)):
        t = r.text(); i = r.u8(); k = r.u8(); f = r.u32()
        if not k & 128 or k & 127 not in PROP_BYTES: raise FormatError('effect property type %#x' % k)
        P.append((t, i, k & 127, f, struct.unpack('<%dI' % (PROP_BYTES[k & 127] // 4), r.take(PROP_BYTES[k & 127]))))
    q = r.u32('calc') + r.p; e['tree'] = node(r, q); r.at(q, 'end of operation tree')
    for _ in range(r.count(4)):
        k = (r.u32(), r.boolean()); t = r.u32(); q = [k, t, r.text(), r.u32(), r.u32(), r.u32()]   # (key, flag), type, HLSL name, stage, offset or register, extra
        if t == 5: q += [r.text(), r.text(), r.text(), r.u32(), r.u32()]   # sampler, filters
        elif t < 5: q.append(struct.unpack('<%dI' % (t or 1), r.take(4 * (t or 1))))
        elif t == 6: q += [r.u32(), r.u32(), r.u32(), r.u32(), r.boolean()]   # keys of the variables a matrix is made from
        elif t != 7: raise FormatError('effect variable type %d' % t)
        V.append(q)
    for _ in range(r.count(4)): X.append([r.u32()] + [r.text() for _ in range(4)] + [r.u32(), r.text(), r.u32(), r.text(), r.u32(), r.text(), r.u32(), r.u32(), r.u32()])
    e['after'] = (r.u32(), r.u32(), r.boolean())
    for _ in range(r.count(4)):
        f = r.u32(); size = r.u32('calc'); b = r.p; mask = r.u32('calc'); z = [r.u32('calc') for _ in range(8)]; pos = 36; parts = []
        if z[:2] != [0, 0]: raise FormatError('effect pass')
        for a, o in ((z[2], z[3]), (z[4], z[5]), (z[6], z[7])):
            if a and o != pos: raise FormatError('effect pass offsets')
            parts.append(r.take(a, 'opaque')); pos += a   # compiled DirectX shaders: carried whole, the engine only passes them on
        if pos != size or mask != 2 * bool(z[2]) + 4 * bool(z[4]) + 8 * bool(z[6]) or b + size > end: raise FormatError('effect pass size')
        for q in parts[:2]:
            if q[:4] != b'DXBC' or struct.unpack_from('<I', q, 24)[0] != len(q): raise FormatError('not a shader')
        e['passes'].append((f, *parts))
    r.at(end, 'end of payload'); return e

def blob(r):
    """u32 size, u16 n, n offsets from the u16, items that follow each other."""
    z = r.u32('calc'); q = r.p; n = r.count(); o = [r.u32('calc') for _ in range(n)] + [z]
    if q + z > r.end: raise FormatError('block of %d bytes' % z)
    for i in range(n): r.at(q + o[i], 'item %d' % i); yield q + o[i + 1]
    r.at(q + z, 'end of block')
def names(r, k='data'): r.pad(); return [(r.u16(k), r.u32()) for _ in range(r.count(4))]
@guarded
def read_table(d):
    r = Reader(bytes(d)); shared = header(r); end = [r.u32('calc') for _ in range(3)]
    if not shared or len(set(end)) != 1 or r.text() is not None: raise FormatError('not a shared table')
    t = r.u32('calc')
    deps = [r.u32() for _ in range(r.count())]
    if any(r.u16('calc') for _ in range(3)): raise FormatError('table with exports or aliases')
    types = [(None, r.u16()) if k == 0xfffe else (k, r.u32()) for k in (r.u16() for _ in range(r.count()))]
    if any(k is not None and k >= len(deps) for k, _ in types): raise FormatError('type of a module that is not listed')
    ids = []
    for _ in range(4): ids.append(r.pairs())
    ct = []; pr = []; me = []
    for e in blob(r): ct.append((r.u16(), [r.u16() for _ in range(r.count())])); r.at(e, 'end of constructor')
    pr = names(r)
    for e in blob(r): me.append((lambda a, v, i: (a, v, i, [] if v else [r.u16() for _ in range(r.count())]))(r.u16(), r.boolean(), r.u32())); r.at(e, 'end of method')
    ev = names(r)
    if [len(x) for x in ids] != [len(x) for x in (ct, pr, ev, me)]: raise FormatError('identity lists do not match the members')
    hs = [r.u32() for _ in types]
    if r.u16('calc'): raise FormatError('table with mappings')
    n = r.count(); q = r.p; o = [r.u32('calc') for _ in range(n + 1 if n else 0)] or [0]; cs = []
    for i in range(n):
        r.at(q + o[i], 'constant %d' % i); ty, m = r.u16(), r.u8()
        if ty >= len(types) or m > 2: raise FormatError('constant %d' % i)
        cs.append((ty, m, (r.u32(),) if m else read_value(r, builtin(types, ty), q + o[i + 1] - r.p))); r.at(q + o[i + 1], 'end of constant')
    r.at(q + o[n], 'end of constants')
    listed = [r.u32() for _ in range(r.count())]
    if r.u32('calc'): raise FormatError('table with an identity')
    r.at(t, 'strings'); size = r.u32('calc'); n = r.count(4); b = r.p; o = [r.u32('calc') for _ in range(n + 1)]
    if o[n] != size: raise FormatError('string size')
    st = []
    for i in range(n): r.at(b + o[i], 'string %d' % i); st.append(r.text())
    r.at(b + size, 'end of strings'); r.at(end[0], 'line section'); return Table(deps, types, ids, ct, pr, me, ev, hs, cs, st, lines(r), bytes(d), dict(r.cov), listed)
SMALL = {1: (0, 4, 4), 2: (3, 7, 10), 4: (10, 10, 20)}   # bytes: bits of line, bits of column, first bit of the offset
def short(o, l, c):
    """Bytes of the shortest entry that holds an offset step, a line step and a column step."""
    return 1 if 0 < o <= 8 and l == 0 and 0 < c < 16 else 2 if 0 < o <= 16 and 0 <= l < 8 and -64 < c < 64 else 4 if 0 < o <= 512 and -512 < l < 512 and -512 < c < 512 else 8
def lines(r):
    """Source positions. One record per page; an entry is (offset, line, column, form): form 8 = absolute position, else steps from the entry before.
    form is None when the shortest one was used."""
    n = r.u32('calc'); o = [r.u32('calc') for _ in range(n)] + [r.end]; out = []
    if n > 100000: raise FormatError('line records')
    for i in range(n):
        r.at(o[i], 'line record'); z = r.u32('calc'); L = []; pos = 0
        if r.p + z != o[i + 1]: raise FormatError('line record size')
        while r.p < o[i + 1]:
            x = r.d[r.p]; k = 1 if not x & 1 else 2 if not x & 2 else 4 if not x & 4 else 8; v = int.from_bytes(r.take(k), 'little') >> {1: 1, 2: 2, 4: 3, 8: 3}[k]
            if k == 8: pos = v >> 39; L.append((pos, v >> 19 & 0xfffff, v & 0x7ffff, 8)); continue
            lb, cb, ob = SMALL[k]; c = v & (1 << cb) - 1; l = v >> cb & (1 << lb) - 1; s = (v >> ob) + 1; pos += s
            if k > 1 and c >> cb - 1: c -= 1 << cb
            if k == 4 and l >> 9: l -= 1024
            L.append((pos, l, c, None if short(s, l, c) == k else k))
        r.at(o[i + 1], 'end of line record'); out.append(L)
    return out

def raw_pages(path):
    """[(name, bytes)] of the compiled pages held in the resources of a DLL. The DLL is only read."""
    try: import pefile
    except ImportError as e: raise FormatError('pefile is needed to open a DLL') from e
    pe = pefile.PE(path, fast_load=True); pe.parse_data_directories([2]); out = []
    for t in getattr(pe, 'DIRECTORY_ENTRY_RESOURCE', type('x', (), {'entries': []})).entries:
        for n in t.directory.entries:
            for l in n.directory.entries:
                d = pe.get_data(l.data.struct.OffsetToData, l.data.struct.Size)
                if d[:4] == MAGIC: out.append((str(n.name or n.id), d))
    pe.close(); return out
def load_module(path):
    """(Table, pages) of a DLL."""
    P = raw_pages(path); T = [d for n, d in P if d[8]]
    if len(T) != 1: raise FormatError('%d shared tables in %s' % (len(T), path))
    T = read_table(T[0]); return T, [read_page(d, n, T.types) for n, d in P if not d[8]]

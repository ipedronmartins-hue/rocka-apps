"""Reader for the compiled Iris UI of Windows 10 Mobile (UIB revision 1292). Read only.
  python uix.py check DLL...            decode every page of each DLL and report how much of it is understood
  python uix.py dis   DLL PAGE          readable listing of one page
  python uix.py const DLL               shared constants with their file offsets
  python uix.py find  DLL TEXT          instructions that mention a property, method, type or constant
"""
import sys, os, struct, collections, functools
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pe_res import resources
OPS = {1: ('ConstructObject', 'T'), 2: ('ConstructObjectIndirect', 'T'), 3: ('ConstructObjectParam', 'TKn'), 4: ('ConstructFromString', 'TC'),
       6: ('InitializeInstance', 'T'), 7: ('InitializeInstanceIndirect', ''), 8: ('LookupSymbol', 'S'), 9: ('WriteSymbol', 'S'), 10: ('WriteSymbolPeek', 'S'),
       11: ('StoreSymbol', 'S'), 12: ('PropertyInitialize', 'P'), 13: ('PropertyInitializeIndirect', 'P'), 14: ('PropertyListAdd', 'P'),
       15: ('PropertyDictionaryAdd', 'PC'), 16: ('PropertyAssign', 'P'), 17: ('PropertyAssignStatic', 'P'), 18: ('op12', 'P'), 19: ('op13', 'P'),
       20: ('PropertyGet', 'P'), 21: ('PropertyGetPeek', 'P'), 22: ('PropertyGetStatic', 'P'), 23: ('op17', 'uuu'), 24: ('MethodInvoke', 'Mn'), 25: ('MethodInvokePeek', 'Mn'),
       26: ('MethodInvokeStatic', 'Mn'), 27: ('MethodInvokePushLastParam', 'Mn'), 28: ('MethodInvokeStaticPushLastParam', 'Mn'), 29: ('op1d', 'T'),
       30: ('VerifyTypeCast', 'T'), 31: ('ConvertType', 'TT'), 32: ('Operation', 'To'), 33: ('IsCheck', 'T'), 34: ('As', 'T'), 35: ('TypeOf', 'T'),
       36: ('PushNull', ''), 37: ('PushConstant', 'C'), 38: ('PushThis', ''), 39: ('DiscardValue', ''), 40: ('ReturnValue', ''), 41: ('ReturnVoid', ''),
       42: ('JumpIfFalse', 'J'), 43: ('op2b', 'J'), 44: ('JumpIfFalsePeek', 'J'), 45: ('JumpIfTruePeek', 'J'), 46: ('JumpIfSymbolReady', 'SJ'),
       47: ('JumpIfNullPeek', 'J'), 48: ('Jump', 'J'), 49: ('ConstructListenerStorage', 'u'), 50: ('Listen', 'L'), 51: ('ResetListeners', 'uu'), 52: ('DestructiveListen', 'LH'), 54: ('op36', 'u'), 55: ('op37', 'u'), 56: ('JumpIfTraceOff', 'bJ'), 58: ('TraceMessage', ''), 59: ('LookupSymbolProperty', 'PS'), 60: ('WriteSymbolProperty', 'PS'), 61: ('StepSymbol', 'TSo')}
SIZE = {'T': 2, 'K': 2, 'S': 2, 'P': 2, 'M': 2, 'C': 2, 'u': 2, 'n': 1, 'o': 1, 'J': 4, 'H': 4, 'b': 1, 'L': 9}
OPER = {1: '+', 2: '-', 3: '*', 4: '/', 5: '%', 6: '&&', 7: '||', 8: '==', 9: '!=', 10: '<', 11: '>', 12: '<=', 13: '>=', 14: 'is', 15: '!', 16: 'neg', 17: '++', 18: '--'}
# built-in type ids whose meaning was fixed by their members and by the shape of their constants
BUILTIN = {5: 'AnchorEdge', 8: 'Animation', 17: 'Boolean', 32: 'Class', 37: 'Color', 40: 'Command', 121: 'Inset', 122: 'Int32', 127: 'Interpolation', 199: 'Single', 200: 'Size', 209: 'String', 233: 'Vector2', 234: 'Vector3'}

class Table:
    """The _DATATABLE.UIB of a DLL: strings, modules, types, members and constants shared by its pages."""
    def __init__(s, d, off=0):
        s.d, s.off = d, off; U, I = s.U, s.I
        if d[:8] != b'UIB\x1a\x0c\x05\0\0': raise ValueError('not UIB 1292')
        s.t = I(23); s.b = s.t + 8; s.nstr = I(s.t + 4)
        p = 27; n = U(p); p += 2; s.deps = [s.s(I(p + 4 * i)) for i in range(n)]; p += 4 * n
        s.head = tuple(U(p + 2 * i) for i in range(3)); p += 6
        n = U(p); p += 2; s.types = []
        for _ in range(n):
            k = U(p)
            if k == 0xfffe: v = U(p + 2); s.types.append('#%d%s' % (v, ':' + BUILTIN[v] if v in BUILTIN else '')); p += 4
            else: s.types.append((s.deps[k].split('!')[-1].replace('.uix', '') if k < n else str(k)) .replace('dll://', '') + '.' + str(s.s(I(p + 2)))); p += 6
        s.ids = []
        for _ in range(4):
            p = (p + 3) & ~3
            n = I(p); p += 4
            if n > 60000: raise ValueError('member id table at %#x' % p)
            s.ids.append([(I(p + 8 * i), I(p + 8 * i + 4)) for i in range(n)]); p += 8 * n
        def blob(p):
            z = I(p); q = p + 4; n = U(q); o = [I(q + 2 + 4 * i) for i in range(n)] + [z]
            return [d[q + o[i]:q + o[i + 1]] for i in range(n)], q + z
        s.ctors, p = blob(p)
        p = (p + 3) & ~3; n = I(p); p += 4; s.props = [(s.T(U(p + 6 * i)), s.s(I(p + 6 * i + 2))) for i in range(n)]; p += 6 * n
        m, p = blob(p); s.methods = []
        for r in m:
            t = s.T(struct.unpack_from('<H', r)[0]); s.methods.append((t, s.s(struct.unpack_from('<I', r, 3)[0])) if not r[2] else (t, 'virtual#%d' % struct.unpack_from('<I', r, 3)[0]))
        p = (p + 3) & ~3; n = I(p); p += 4; s.events = [(s.T(U(p + 6 * i)), s.s(I(p + 6 * i + 2))) for i in range(n)]; p += 6 * n
        s.hashes = p; p += 4 * len(s.types)
        s.maps = U(p); p += 2; n = U(p); p += 2; o = [p + I(p + 4 * i) for i in range(n)] + [s.t]; s.consts = []; s.coff = o
        for i in range(n): s.consts.append((U(o[i]), d[o[i] + 2], d[o[i] + 3:o[i + 1]]))
    def U(s, p): return struct.unpack_from('<H', s.d, p)[0]
    def I(s, p): return struct.unpack_from('<I', s.d, p)[0]
    def T(s, i): return s.types[i] if i < len(s.types) else 'type?%d' % i
    def s(s, i):
        if i >= s.nstr: return '?str%d' % i
        p = s.b + s.I(s.b + 4 * i); n = s.U(p)
        if n == 0xffff: return None
        return s.d[p + 2:p + 2 + (n & 0x7fff)].decode('latin1') if n & 0x8000 else s.d[p + 2:p + 2 + 2 * n].decode('utf-16le', 'replace')
    def C(s, i):
        if i >= len(s.consts): return 'const?%d' % i
        t, m, v = s.consts[i]; T = s.T(t)
        if m: return '%s(%r)' % (T, s.s(struct.unpack_from('<I', v)[0]))
        if T.endswith(':String'): return repr(v)
        if len(v) == 1: return '%s(%d)' % (T, v[0])
        fl = len(v) % 4 == 0 and [round(x, 4) for x in struct.unpack('<%df' % (len(v) // 4), v)]; it = len(v) % 4 == 0 and struct.unpack('<%di' % (len(v) // 4), v)
        if it and all(abs(x) < 70000 for x in it) and not T.endswith(('Single', 'Size', 'Vector3', 'Vector2')): return '%s%s' % (T, it)
        if fl and all(x == x and abs(x) < 1e7 for x in fl): return '%s%s' % (T, tuple(fl))
        return '%s[%s]' % (T, v.hex(' '))

class Page:
    def __init__(s, name, d, tab, off=0):
        s.name, s.d, s.tab, s.off = name, d, tab, off
        s.a, s.z = struct.unpack_from('<II', d, 9); s.code = d[s.a:s.z]
        s.exports = s._exports(); s.syms = s._syms()
    def _exports(s):
        d = s.d; best = (0, [])
        for p in range(23, min(s.a - 2, 900)):
            n = struct.unpack_from('<H', d, p)[0]
            if not 0 < n < 2000 or p + 2 + 10 * n > s.a: continue
            r = [struct.unpack_from('<IBBI', d, p + 2 + 10 * i) for i in range(n)]
            if all(x[0] < s.tab.nstr and 1 <= x[1] <= 9 and x[2] < 2 and x[3] for x in r) and n > len(best[1]): best = (p, [(s.tab.s(x[0]), x[1]) for x in r])
        s.exp_at = best[0]; return best[1]
    def _syms(s):
        d, r, p = s.d, [], s.exp_at + 2 + 10 * len(s.exports)
        while p < s.a - 12:
            c = struct.unpack_from('<I', d, p)[0]; q = p + 4 + 4 * c
            if 0 < c < 3000 and q + 4 + 6 * c <= s.a and struct.unpack_from('<I', d, q)[0] == 6 * c:
                e = [struct.unpack_from('<IBB', d, q + 4 + 6 * i) for i in range(c)]
                if all(x[0] < s.tab.nstr and x[2] <= 15 for x in e): r.append((p, [(s.tab.s(x[0]), x[2]) for x in e])); p = q + 4 + 6 * c; continue
            p += 1
        return r
    def walk(s):
        c, p = s.code, 0
        while p < len(c):
            o = c[p]; st = p; p += 1
            if o == 5:
                t = struct.unpack_from('<H', c, p)[0]; z = {x[2].__len__() for x in s.tab.consts if x[0] == t and not x[1]}
                raise ValueError('ConstructFromBinary at %#x type %s sizes %s' % (st, s.tab.T(t), z))
            if o not in OPS: raise ValueError('opcode %#x at %#x after %s' % (o, st, c[max(0, st - 12):st + 12].hex(' ')))
            n, f = OPS[o]; a = []
            if o == 52 and c[p + 2] == 3: f = 'L'
            for k in f:
                z = SIZE[k]; v = c[p:p + z]
                if len(v) < z: raise ValueError('cut at %#x' % st)
                if k == 'L' and v[2] == 3: z = 11 if o == 50 else 15; v = c[p:p + z]
                a.append((k, struct.unpack({9: '<HBHI', 11: '<HBHIH', 15: '<HBHIIH'}[z], v) if k == 'L' else int.from_bytes(v, 'little'))); p += z
            yield st, n, a
    def owners(s):
        """Which class each function belongs to. Not stored in a form we decode yet: inferred. Functions follow the order of the classes; the choice
        must fit the symbol counts and origins, and prefers classes whose own methods are called on 'this'."""
        L = list(s.walk()); F, cur = [], []
        for i, x in enumerate(L):
            cur.append(x); nxt = L[i + 1][0] if i + 1 < len(L) else len(s.code)
            if x[1].startswith('Return') and not any(v >= nxt for y in cur for k, v in y[2] if k == 'J'): F.append(cur); cur = []
        if cur: F.append(cur)
        # A class record holds: depth, [base type, hash], three init offsets, listeners, symbols, properties, methods. Method and handler addresses are
        # depth << 27 | 2 * offset; init offsets are plain. The functions of a class end with its init functions, and classes keep their order.
        d, n = s.d, len(s.syms); ent = {f[0][0]: i for i, f in enumerate(F)}; ex = [e for e in s.exports if e[1] != 6]; ex = ex if len(ex) == n else None
        lo = s.exp_at + 2 + 10 * len(s.exports); W = [None] * len(F); s.heads = []; done = -1
        for c, (p, y) in enumerate(s.syms):
            hit = None
            for q in range(lo, p - 12):
                dep = struct.unpack_from('<H', d, q)[0]
                if not 1 <= dep <= 12: continue
                o = q + 2 + (6 if dep > 1 else 0); v = struct.unpack_from('<III', d, o)
                if all(x == 0xffffffff or (x in ent and ent[x] > done) for x in v) and any(x != 0xffffffff for x in v):
                    fit = all(sv < len(y) for x in v if x != 0xffffffff for z in F[ent[x]] for kk, sv in z[2] if kk == 'S'); k = 10 * fit + sum(x != 0xffffffff for x in v) + (d[q - 1] == 0) * .5
                    if hit is None or k > hit[0]: hit = (k, dep, struct.unpack_from('<H', d, q + 2)[0] if dep > 1 else None, v)
            lo = p + 8 + 10 * len(y)
            if hit:
                last = max(ent[x] for x in hit[3] if x != 0xffffffff)
                for i in range(done + 1, last + 1): W[i] = c
                done = last; s.heads.append((c, hit[1], hit[2], hit[3]))
        return [(c, (ex[c][0] if ex else 'class%d' % c) if c is not None else None, f) for c, f in zip(W, F)]
    def text(s, a, sym=None):
        t = s.tab; r = []
        for k, v in a:
            if k in 'TK': r.append(t.T(v) if k == 'T' else 'ctor%d' % v)
            elif k == 'P': r.append('.'.join(map(str, t.props[v])) if v < len(t.props) else 'null' if v == 0xffff else 'prop?%d' % v)
            elif k == 'M': r.append('.'.join(map(str, t.methods[v])) + '()' if v < len(t.methods) else 'meth?%d' % v)
            elif k == 'C': r.append('c%d=%s' % (v, t.C(v)))
            elif k == 'S': r.append('$%s' % (sym[v][0] if sym and v < len(sym) else v))
            elif k == 'n': r.append('args=%d%s' % (v & 127, ' drop' if v & 128 else ''))
            elif k == 'o': r.append(OPER.get(v, 'op%d' % v))
            elif k == 'H': r.append('cleanup %08x' % v)
            elif k == 'J': r.append('-> %04x' % v)
            elif k == 'L':
                i, ty, m, h = v[:4]; w = '.'.join(map(str, (t.props if ty == 0 else t.events)[m])) if ty < 2 and m < len((t.props, t.events)[ty]) else '$%d' % m
                r.append('#%d %s %s -> handler %08x' % (i, ('property', 'event', 'symbol', 'symbol+property')[ty], w + ('.' + '.'.join(map(str, t.props[v[-1]])) if ty == 3 and v[-1] < len(t.props) else ''), h))
            else: r.append(str(v))
        return '  '.join(r)
def listing(g, f):
    f.write('%s  file %#x  code %#x\nexports %s\n' % (g.name, g.off, g.off + g.a, g.exports)); [f.write('symbols %d: %s\n' % (i, x[1])) for i, x in enumerate(g.syms)]
    last = 0
    for c, nm, fn in g.owners():
        if c != last or fn[0][0] == 0: f.write('\n######## %s\n' % nm); last = c
        f.write('--\n')
        for st, n, a in fn: f.write('%04x %-22s %s\n' % (st, n, g.text(a, g.syms[c][1] if c is not None else None)))
def load(path):
    r = [x for x in resources(path) if x[4][:4] == b'UIB\x1a']; t = [x for x in r if x[1].upper() == '_DATATABLE.UIB']
    if not t: raise ValueError('no data table')
    tab = Table(t[0][4], t[0][3]); return tab, [Page(x[1], x[4], tab, x[3]) for x in r if x[1].upper() != '_DATATABLE.UIB']
if __name__ == '__main__':
    cmd = sys.argv[1]
    if cmd == 'check':
        tot = collections.Counter()
        for f in sys.argv[2:]:
            try: tab, pages = load(f)
            except Exception as e: print('%-34s FAIL table: %s' % (os.path.basename(f), e)); tot['tabfail'] += 1; continue
            ok = bad = 0; err = []
            for g in pages:
                try:
                    L = list(g.walk()); st = {x[0] for x in L} | {len(g.code)}; J = [v for x in L for k, v in x[2] if k == 'J']
                    lim = {'T': len(tab.types), 'P': len(tab.props), 'M': len(tab.methods), 'C': len(tab.consts)}
                    B = [(k, v) for x in L for k, v in x[2] if k in lim and v >= lim[k] and v != 0xffff]
                    if B: raise ValueError('index out of range %s' % B[:3])
                    if any(j not in st for j in J): raise ValueError('jump into the middle of an instruction')
                    ok += 1; tot['ins'] += len(L); tot['jumps'] += len(J)
                except ValueError as e: bad += 1; err.append('%s: %s' % (g.name, e))
            tot['ok'] += ok; tot['bad'] += bad; print('%-34s pages %3d ok %3d bad %3d  types %d props %d methods %d consts %d' % (os.path.basename(f), len(pages), ok, bad, len(tab.types), len(tab.props), len(tab.methods), len(tab.consts)))
            for e in err[:6]: print('      ', e[:230])
        print(dict(tot))
    elif cmd == 'dis':
        tab, pages = load(sys.argv[2]); listing([x for x in pages if x.name.upper() == sys.argv[3].upper()][0], sys.stdout)
    elif cmd == 'disall':
        tab, pages = load(sys.argv[2]); os.makedirs(sys.argv[3], exist_ok=True)
        for g in pages:
            with open(os.path.join(sys.argv[3], g.name + '.txt'), 'w', encoding='utf-8') as f: listing(g, f)
        with open(os.path.join(sys.argv[3], '_CONST.txt'), 'w', encoding='utf-8') as f: [f.write('c%d file %#x %s\n' % (i, tab.off + tab.coff[i], tab.C(i))) for i in range(len(tab.consts))]
    elif cmd == 'const':
        tab, _ = load(sys.argv[2]); [print(i, 'file %#x' % (tab.off + tab.coff[i]), tab.C(i)) for i in range(len(tab.consts))]
    elif cmd == 'find':
        tab, pages = load(sys.argv[2]); w = sys.argv[3].lower()
        for g in pages:
            for st, n, a in g.walk():
                x = g.text(a)
                if w in x.lower(): print('%-28s %04x %-22s %s' % (g.name, st, n, x[:200]))

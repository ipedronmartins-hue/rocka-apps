"""Rejects pages that can be written but would be wrong: indexes that do not exist, references that lead nowhere, a stack that does not balance."""
from .models import *
from .exceptions import UixError, ValidationError
from .disassembler import functions, owners, entries
from .uib import builtin, value_format
from .reader import read_page, read_table
def validate_page(p, t):
    E = []; n = {'T': len(t.types), 'K': len(t.ctors), 'P': len(t.props), 'M': len(t.methods), 'C': len(t.consts)}; S = len(t.strings); code = {id(x) for x in p.code} | {id(END)}
    def bad(m, *a): E.append(m % a if a else m)
    def text(i, what):
        if not 0 <= i < S: bad('%s: string %d does not exist', what, i)
    def typ(i, what):
        if i != 0xffff and not 0 <= i < n['T']: bad('%s: type %d does not exist', what, i)
    for d in p.deps:
        if not 0 <= d < len(t.deps): bad('dependency %d does not exist', d)
    if p.deps != sorted(set(p.deps)): bad('dependencies out of order or repeated')
    if p.line_index >> 31 and (p.line_index & 0x7fffffff) >= len(t.lines): bad('line record %d does not exist', p.line_index & 0x7fffffff)
    if len(p.exports) != len(p.records): bad('%d exports for %d records', len(p.exports), len(p.records))
    if len({e[0] for e in p.exports}) != len(p.exports): bad('two exports with the same name')
    for a in p.aliases or []:
        text(a[0], 'alias'); text(a[2], 'alias target')
        if a[1] >= len(t.deps) and a[1] != 0xfffe: bad('alias of module %d, which does not exist', a[1])
    for e, r in zip(p.exports, p.records):
        text(e[0], 'export'); 
        if e[1] != r.kind: bad('export %d is kind %d but its record is kind %d', e[0], e[1], r.kind)
        if e[1] not in KIND: bad('export kind %d', e[1])
    for x in p.code:
        if x.op not in OPCODE: bad('unknown instruction %r', x.op); continue
        f = OPS[OPCODE[x.op]][1]
        if len(f) != len(x.args): bad('%s at %#x has %d operands instead of %d', x.op, x.at, len(x.args), len(f)); continue
        for k, a in zip(f, x.args):
            if k in n and not (isinstance(a, int) and (0 <= a < n[k] or a == 0xffff and k == 'P')): bad('%s at %#x: %s %s does not exist', x.op, x.at, {'T': 'type', 'K': 'constructor', 'P': 'property', 'M': 'method', 'C': 'constant'}[k], a)
            elif k == 'J' and id(a) not in code: bad('%s at %#x jumps outside the page', x.op, x.at)
            elif k == 'o' and not 1 <= a <= 18: bad('operation %d at %#x', a, x.at)
            elif k == 'L':
                for h, w in ((a.handler, 'handler'), (a.refresh, 'refresh')):
                    if h is not None and id(h) not in code: bad('listener at %#x: %s outside the page', x.at, w)
                if a.kind not in (0, 1, 2, 3): bad('listener kind %d at %#x', a.kind, x.at)
                if a.kind == 0 and a.member >= n['P'] or a.kind == 1 and a.member >= len(t.events) or a.kind == 3 and not (isinstance(a.of, int) and a.of < n['T']): bad('listener at %#x: member %d does not exist', x.at, a.member)
        if x.op == 'ConstructObjectParam' and x.args[1] < n['K'] and len(t.ctors[x.args[1]][1]) != x.args[2] & 127: bad('constructor at %#x gets %d arguments', x.at, x.args[2] & 127)
        if x.op.startswith('MethodInvoke') and x.args[0] < n['M'] and not t.methods[x.args[0]][1] and len(t.methods[x.args[0]][3]) != x.args[1] & 127: bad('%s at %#x passes %d arguments, the method takes %d', x.op, x.at, x.args[1] & 127, len(t.methods[x.args[0]][3]))
    if E and any('operands' in e or 'unknown' in e or 'jumps' in e for e in E): raise ValidationError(E)
    if p.code and p.code[-1].op not in ('ReturnValue', 'ReturnVoid', 'Jump'): bad('the code runs past its end')
    M = [d for d, _ in t.types]; U = {'T': M, 'K': [M[x[0]] for x in t.ctors], 'P': [M[x[0]] for x in t.props], 'M': [M[x[0]] for x in t.methods]}; slots, asked, made = ([[] for _ in p.records] for _ in range(3))
    O, loose = owners(p); heads = {id(f[0]) for _, _, f in O}
    for c, w, x in loose: bad('%s of record %d is %s', w, c, 'outside the page' if id(x) not in code else 'not the start of a function (%#x)' % x.at)
    for c, roles, f in O:
        if c is None and f: bad('the function at %#x belongs to no record', f[0].at)
        r = p.records[c] if c is not None else None; inside = {id(x) for x in f}; m = len(r.symbols) if r else None
        for x in f:
            for k, a in zip(OPS[OPCODE[x.op]][1], x.args):
                if k == 'J' and id(a) not in inside: bad('jump at %#x leaves its function', x.at)
                if k == 'S' and m is not None and a >= m: bad('%s at %#x: symbol %d of %d', x.op, x.at, a, m)
                if k == 'L':
                    if m is not None and a.kind == 2 and a.member >= m: bad('listener at %#x: symbol %d of %d', x.at, a.member, m)
                    if a.handler and id(a.handler) not in heads: bad('listener at %#x: the handler is not the start of a function', x.at)
                    if r and a.depth != r.depth and a.handler: bad('listener at %#x has depth %d in a class of depth %d', x.at, a.depth, r.depth)
                other = (x.args[0], a) if k == 'Y' else (a.of, a.member) if k == 'L' and a.kind == 3 else None
                if other and isinstance(other[0], int) and other[0] < n['T']:
                    d, v = t.types[other[0]]; q = next((r2 for e, r2 in zip(p.exports, p.records) if e[0] == v), None) if d is not None and p.name and t.strings[t.deps[d]].upper().endswith('!' + p.name.upper()) else None
                    if isinstance(q, ClassRecord) and other[1] >= len(q.symbols): bad('%s at %#x: symbol %d of %d in the other class', x.op, x.at, other[1], len(q.symbols))
                    if k == 'L' and d is not None and d not in p.deps: bad('listener at %#x uses module %d, which the page does not declare', x.at, d)
                if k in 'TKPM' and a < len(U[k]) and U[k][a] is not None and U[k][a] not in p.deps: bad('%s at %#x uses module %d, which the page does not declare', x.op, x.at, U[k][a])
        flow(f, bad)
        if r:
            slots[c] += [a.slot for x in f for a in x.args if isinstance(a, Listener)]; asked[c] += [q for x in f if x.op == 'ResetListeners' for q in x.args]; made[c] += [x.args[0] for x in f if x.op == 'ConstructListenerStorage']
    for c, r in enumerate(p.records):
        if not isinstance(r, ClassRecord): continue
        g = slots[c]; lo = min(g, default=0)
        if g and max(g) - lo + 1 != r.listeners or not g and r.listeners: bad('record %d has %d listener slots, its code uses %s', c, r.listeners, '%d to %d' % (lo, max(g)) if g else 'none')
        if g and r.depth == 1 and lo: bad('record %d has no base class but its listeners start at %d', c, lo)
        if made[c] not in ([], [r.listeners]) or g and not made[c]: bad('record %d builds storage for %s listeners, it has %d', c, made[c], r.listeners)
        if any(not lo <= q < lo + r.listeners for q in asked[c]): bad('record %d resets listeners it does not have', c)
    for i, r in enumerate(p.records): record(p, t, i, r, text, typ, bad)
    if E: raise ValidationError(E)
def flow(f, bad):
    """Follows every path of a function with the number of values on the stack. A return or a break inside a loop leaves the enumerator behind; the
    real pages do it, so functions with a loop are only checked for taking values that are not there."""
    pos = {id(x): i for i, x in enumerate(f)}; loop = any(k == 'J' and pos.get(id(a), 1 << 30) <= i for i, x in enumerate(f) for k, a in zip(OPS[OPCODE[x.op]][1], x.args)); seen = {}; todo = [(0, 0)]
    while todo:
        i, h = todo.pop()
        while i < len(f):
            x = f[i]
            if i in seen:
                if seen[i] != h and not loop: bad('%s at %#x: %d or %d values on the stack depending on the path', x.op, x.at, seen[i], h)
                break
            seen[i] = h; n, d = stack(x)
            if h < n: bad('%s at %#x needs %d values, the stack has %d', x.op, x.at, n, h); break
            h += d
            if x.op in ('ReturnVoid', 'ReturnValue'):
                if h and not loop: bad('%s at %#x leaves %d values on the stack', x.op, x.at, h)
                break
            for k, a in zip(OPS[OPCODE[x.op]][1], x.args):
                if k == 'J' and id(a) in pos: todo.append((pos[id(a)], h))
            if x.op == 'Jump': break
            i += 1
def record(p, t, i, r, text, typ, bad):
    w = 'record %d' % i
    if isinstance(r, ConstantsRecord):
        k = len(r.types)
        if len(r.names) != k or any(len(s) != k for s in r.sets): bad('%s: names, types and sets differ in length', w)
        for s in r.sets:
            for q, ty in zip(s, r.types):
                if not 0 <= q < len(r.values) or VALUE.get(r.values[q][0], r.values[q][0]) != VALUE.get(ty, ty): bad('%s: value %s for type %s', w, q, ty)
        if len(r.values) and {q for s in r.sets for q in s} | set(r.keys or []) != set(range(len(r.values))): bad('%s: a value nobody uses', w)
        return
    if isinstance(r, EnumRecord): return
    if not isinstance(r, ClassRecord): return
    if (r.depth > 1) != (r.base is not None) or not 1 <= r.depth <= 31: bad('%s: depth %d', w, r.depth)
    if r.base: typ(r.base[0], w + ' base')
    for s in r.symbols: text(s[0], w + ' symbol')
    for m in r.members or []: text(m[0], w + ' member'); typ(m[2], w + ' member')
    for v in r.defaults:
        if isinstance(v, int) and v >= len(t.consts): bad('%s: default constant %d does not exist', w, v)
    for q in r.properties:
        text(q.name, w + ' property'); typ(q.type, w + ' property')
    for m in (r.methods or []) + (r.virtuals or []):
        text(m.name, w + ' method'); [typ(x, w + ' method') for x in m.params or []]; [text(x, w + ' parameter') for x in m.param_names or []]
        if m.ret is not None: typ(m.ret, w + ' method')
        if m.code is not None and m.depth != r.depth: bad('%s: method %d has depth %d in a class of depth %d', w, m.name, m.depth, r.depth)
        if len(m.params or []) != len(m.param_names or []): bad('%s: method %d has %d parameters and %d names', w, m.name, len(m.params or []), len(m.param_names or []))
    for q in r.properties:
        if q.required_text is not None: text(q.required_text, w + ' required text')
    for q in r.listened or []: text(q, w + ' listened name')
    for m in (r.methods or []) + (r.virtuals or []): [text(x, w + ' method shown as') for x in (m.shown_as or []) + (m.marks[1] if m.marks else [])]
    if r.ui:
        for x in r.ui['named']: text(x[0], w + ' named content')
        for x in r.ui['parts']: text(x[0], w + ' part')
        if r.ui['string'] is not None: text(r.ui['string'], w + ' text')
        if r.ui['peer']: typ(r.ui['peer'][0], w + ' peer')
    if r.peer: typ(r.peer[0], w + ' peer')
    if r.query: text(r.query[0], w + ' query'); typ(r.query[1], w + ' query')
    if r.effect:
        for x in r.effect['names']: text(x, w + ' effect name')
    if r.notify is not None and len(r.notify) % 2: bad('%s: odd number of notify slots', w)
def validate_table(t):
    E = []; S, T, D = len(t.strings), len(t.types), len(t.deps)
    for d in t.deps: d < S or E.append('module name %d' % d)
    for k, v in t.types: k is None or (k < D and v < S) or E.append('type (%s, %s)' % (k, v))
    for n, L in (('constructor', t.ctors), ('method', t.methods)):
        for x in L:
            if x[0] >= T or any(a >= T for a in x[-1]): E.append('%s with a type that does not exist' % n)
    for n, L in (('property', t.props), ('event', t.events)):
        for a, b in L: a < T and b < S or E.append('%s (%d, %d)' % (n, a, b))
    for i, (a, m, v) in enumerate(t.consts):
        if a >= T or m and v[0] >= S: E.append('constant %d' % i)
    if [len(x) for x in t.ids] != [len(x) for x in (t.ctors, t.props, t.events, t.methods)] or len(t.hashes) != T: E.append('members without identity')
    if E: raise ValidationError(E)
def check(page_bytes, table_bytes, name=''):
    """Reads and validates. With the name of the page, uses of its own classes are checked too. Returns the list of problems, empty when the page is sound."""
    try: t = read_table(table_bytes); validate_table(t); validate_page(read_page(page_bytes, name, t.types), t); return []
    except ValidationError as e: return e.problems
    except UixError as e: return [str(e)]

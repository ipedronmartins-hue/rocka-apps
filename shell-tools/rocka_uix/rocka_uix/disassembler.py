"""Readable listing, and the exact owner of every function, taken from the class records instead of guessed."""
from .models import *
from .symbols import Names
from .exceptions import UixError
OPER = {1: '+', 2: '-', 3: '*', 4: '/', 5: '%', 6: '&&', 7: '||', 8: '==', 9: '!=', 10: '<', 11: '>', 12: '<=', 13: '>=', 14: 'is', 15: '!', 16: 'neg', 17: '++', 18: '--'}
def entries(r):
    """(role, instruction, depth or None) for every code address held by a record. Members that repeat a method are included."""
    if not isinstance(r, ClassRecord): return
    for n, x in zip(('initProperties', 'initLocals', 'initContent'), r.init):
        if x: yield n, x, None
    for n, v in (('initialEvaluate', r.evaluate), ('finalEvaluate', r.final), ('refresh', r.refresh)):
        for i, x in enumerate(v): yield '%s[%d]' % (n, i), x, None
    for i, x in enumerate(r.defaults):
        if isinstance(x, Ins): yield 'initial value[%d]' % i, x, None
    for i, v in enumerate(r.notify or []):
        for x, d in v or []: yield 'changed[%d]' % i, x, d
    for n, x in (r.ui or {}).get('named', []): yield 'content', x, None
    for n in 'ab':
        for i, x in enumerate((r.effect or {}).get(n, [])): yield 'effect %s[%d]' % (n, i), x, None
    for n, v in (('method', r.methods), ('virtual', r.virtuals)):
        for m in v or []:
            if m.code: yield '%s %d' % (n, m.name), m.code, m.depth
    for n, v in (('exported', r.exported), ('override', r.overrides)):
        for x, d, y in v:
            if x: yield n, x, d
def functions(p):
    """Splits the code into functions: a function ends at a return that no earlier jump goes past."""
    out = []; cur = []; far = -1; pos = {id(x): i for i, x in enumerate(p.code)}; pos[id(END)] = len(p.code)
    for i, x in enumerate(p.code):
        cur.append(x)
        for k, a in zip(OPS[OPCODE[x.op]][1], x.args):
            if k == 'J':
                if id(a) not in pos: raise UixError('%s at %#x jumps to an instruction that is not in the page' % (x.op, x.at))
                far = max(far, pos[id(a)])
        if x.op in ('ReturnValue', 'ReturnVoid') and far <= i: out.append(cur); cur = []
    if cur: out.append(cur)
    return out
def owners(p):
    """[(record index or None, [roles], function)]. A function owned by a record through a listener inherits the owner of the code that listens."""
    F = functions(p); at = {id(f[0]): i for i, f in enumerate(F)}; inside = {id(x): i for i, f in enumerate(F) for x in f}; W = [None] * len(F); roles = [[] for _ in F]; loose = []
    for c, r in enumerate(p.records):
        for n, x, d in entries(r):
            i = at.get(id(x))
            if i is None: loose.append((c, n, x)); i = inside.get(id(x))
            if i is None: continue
            W[i] = c if W[i] is None else W[i]; roles[i].append(n)
    again = True
    while again:
        again = False
        for i, f in enumerate(F):
            if W[i] is None: continue
            for x in f:
                for a in x.args:
                    if isinstance(a, Listener):
                        for h in (a.handler, a.refresh):
                            j = inside.get(id(h)) if h else None
                            if j is not None and W[j] is None: W[j] = W[i]; roles[j].append('listener'); again = True
    return list(zip(W, roles, F)), loose
def operand(N, k, a, sy):
    if k in 'TK': return N.type(a) if k == 'T' else N.ctor(a)
    if k == 'P': return N.prop(a)
    if k == 'M': return N.method(a)
    if k == 'C': return N.const(a)
    if k == 'S': return '$' + (N.text(sy[a][0]) if sy and a < len(sy) else str(a))
    if k == 'n': return 'args=%d%s' % (a & 127, ' drop' if a & 128 else '')
    if k == 'o': return OPER.get(a, 'op%d' % a)
    if k == 'J': return '-> %04x' % a.at if a is not END else '-> end'
    if k == 'L':
        w = N.prop(a.member) if a.kind == 0 else N.event(a.member) if a.kind == 1 else '$%s' % (N.text(sy[a.member][0]) if sy and a.member < len(sy) else a.member)
        return '#%d %s %s%s => %s%s' % (a.slot, ('property', 'event', 'symbol', 'symbol of')[a.kind], w if a.of is None else '%s.%d' % (N.type(a.of), a.member), '', '%04x' % a.handler.at if a.handler else 'none', '' if a.refresh is None else ' refresh %04x' % a.refresh.at)
    return str(a)
def listing(p, t):
    N = Names(t); o = ['page %s  %d exports  %d instructions' % (p.name, len(p.exports), len(p.code))]
    for i in p.deps: o.append('uses %s' % (N.text(t.deps[i]) if i < len(t.deps) else '?%d' % i))
    for i, (e, r) in enumerate(zip(p.exports, p.records)):
        o.append('\n[%d] %s %s' % (i, KIND.get(e[1], e[1]), N.text(e[0])) + (' : ' + N.type(r.base[0]) if getattr(r, 'base', None) else ''))
        if isinstance(r, ClassRecord):
            for q in r.properties: o.append('    property %s %s%s' % (N.type(q.type), N.text(q.name), ' required' if q.required_text is not None else ''))
            for q in (r.methods or []) + (r.virtuals or []): o.append('    method %s(%s)%s' % (N.text(q.name), ', '.join('%s %s' % (N.type(x), N.text(y)) for x, y in zip(q.params or [], q.param_names or [])), ' -> ' + N.type(q.ret) if q.ret is not None else ''))
            o.append('    symbols ' + ' '.join('%s/%d' % x for x in N.symbols(r)))
        elif isinstance(r, EnumRecord): o += ['    %s = %d' % (n, v) for v, n in r.values]
        elif isinstance(r, ConstantsRecord): o += ['    %s %s = %s' % (BUILTIN.get(y, 'builtin%d' % y), n, ' | '.join(str(r.values[s[j]][1]) for s in r.sets)) for j, (n, y) in enumerate(zip(r.names, r.types))]
        elif isinstance(r, RulesRecord): o += ['    rule %s %s' % (n, vs) for n, b, x, base, vs in r.rules]
    last = -1
    for c, roles, f in owners(p)[0]:
        if c != last: o.append('\n######## %s' % (N.text(p.exports[c][0]) if c is not None else '(no owner)')); last = c
        o.append('-- ' + ', '.join('%s %s' % (x.split()[0], N.text(int(x.split()[1]))) if x[:7] in ('method ', 'virtual') else x for x in roles)); sy = p.records[c].symbols if c is not None else None
        for x in f: o.append('%04x %-26s %s' % (x.at, x.op, '  '.join(operand(N, k, a, sy) for k, a in zip(OPS[OPCODE[x.op]][1], x.args))))
    return '\n'.join(o) + '\n'

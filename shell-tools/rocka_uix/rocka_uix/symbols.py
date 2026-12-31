"""Names for the indexes a page uses, resolved through the shared table."""
from .models import BUILTIN
from .exceptions import UixError
class Names:
    def __init__(s, t): s.t = t
    def text(s, i): return s.t.strings[i] if i < len(s.t.strings) else '?str%d' % i
    def type(s, i):
        if i >= len(s.t.types): return '?type%d' % i
        d, v = s.t.types[i]; return BUILTIN.get(v, 'builtin%d' % v) if d is None else '%s.%s' % ((s.text(s.t.deps[d]).split('!')[-1] if d < len(s.t.deps) else '?').replace('dll://', '').removesuffix('.uix'), s.text(v))
    def member(s, L, i, what):
        if i == 0xffff: return 'null'
        return '%s.%s' % (s.type(L[i][0]), s.text(L[i][1])) if i < len(L) else '?%s%d' % (what, i)
    def prop(s, i): return s.member(s.t.props, i, 'prop')
    def event(s, i): return s.member(s.t.events, i, 'event')
    def method(s, i):
        if i >= len(s.t.methods): return '?method%d' % i
        t, virtual, n, args = s.t.methods[i]; return '%s.%s' % (s.type(t), 'virtual%d' % n if virtual else '%s(%s)' % (s.text(n), ', '.join(map(s.type, args))))
    def ctor(s, i): return '%s(%s)' % (s.type(s.t.ctors[i][0]), ', '.join(map(s.type, s.t.ctors[i][1]))) if i < len(s.t.ctors) else '?ctor%d' % i
    def const(s, i):
        if i >= len(s.t.consts): return '?const%d' % i
        t, m, v = s.t.consts[i]; return '%s %r' % (s.type(t), s.text(v[0]) if m else v if isinstance(v, bytes) else v[0] if len(v) == 1 else v)
    def symbols(s, c): return [(s.text(x[0]), x[2]) for x in c.symbols]
    def export(s, p, name):
        for e, r in zip(p.exports, p.records):
            if s.text(e[0]) == name: return r
        raise UixError('no export %s in %s' % (name, p.name))

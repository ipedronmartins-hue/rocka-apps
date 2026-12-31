"""Controlled changes. The result is checked with uix.py, an older reader that shares no code with the package."""
from base import *
import uix, struct
from rocka_uix.disassembler import owners, functions
T = have and uix.Table(table()); cache = {}
NEW = lambda: [Ins('PushNull'), Ins('DiscardValue')]
def addresses(k, v): return [v] if k == 'J' else [x >> 1 & 0x3ffffff for x in v[3:5 if len(v) > 4 and v[-1] > 0xffff else 4] if x != NONE] if k == 'L' else []
class Assembler(Case):
    def moved(s, name, pick, first=False):
        """Inserts two instructions and proves that nothing else changed: same instructions, every address moved by the right amount."""
        t, p = fresh(name); x = pick(p); old_at = x.at; items = NEW(); insert(p, x, items, first); b = build_page(p, t.types); O = uix.Page(name, pagebytes(name), T); A = list(O.walk()); q = uix.Page(name, b, T); B = list(q.walk()); i = next(i for i, y in enumerate(A) if y[0] == old_at)
        s.assertEqual([y[1] for y in B[i:i + 2]], ['PushNull', 'DiscardValue']); s.assertEqual(len(B), len(A) + 2); C = B[:i] + B[i + 2:]
        at = {y[0]: z[0] for y, z in zip(A, C)}; at[len(O.code)] = len(q.code); go = dict(at)
        if first: go[old_at] = B[i][0]
        J = L = 0
        for y, z in zip(A, C):
            s.assertEqual(z[0], y[0] + (2 if y[0] >= old_at else 0)); s.assertEqual(y[1], z[1])
            for (k, v), (k2, w) in zip(y[2], z[2]):
                if k == 'J': J += 1; s.assertEqual(w, go[v])
                elif k in 'LH':
                    V, W = (v, w) if k == 'L' else ((v,), (w,)); n = 3 if k == 'L' else 0; s.assertEqual(V[:n], W[:n])
                    for c, e in zip(V[n:], W[n:]):
                        if c == NONE or c < 0x8000000: s.assertEqual(c, e)
                        else: L += 1; s.assertEqual((e >> 27, e & 1, (e & 0x7ffffff) >> 1), (c >> 27, c & 1, go[(c & 0x7ffffff) >> 1]))
                else: s.assertEqual(v, w)
        r = read_page(b, name, t.types); validate_page(r, t)     # every function start in the records leads to a function
        return t, p, b, r, J, L
    def test_A_B_insert_in_the_middle(s): s.moved('STARTPAGE.UIX', lambda p: p.code[1])
    def test_C_jumps(s):
        _, p, _, _, J, _ = s.moved('STARTPAGE.UIX', lambda p: next(x for x in p.code[9:] if x.op.startswith('Jump'))); s.assertGreater(J, 100)
    def test_D_function_start(s):
        t, q = fresh(); want = [(c, len(f)) for c, _, f in owners(q)[0]]
        for first in (True, False):   # new start of a function, and a place inside the first one
            pick = (lambda p: next(x for r in p.records if isinstance(r, ClassRecord) for x in r.init if x)) if first else (lambda p: p.code[1])
            r = s.moved('STARTPAGE.UIX', pick, first)[3]; got = [(c, len(f)) for c, _, f in owners(r)[0]]
            s.assertEqual([c for c, _ in got], [c for c, _ in want]); s.assertEqual(sorted(b[1] - a[1] for a, b in zip(want, got)), [0] * (len(want) - 1) + [2])
    def test_E_listeners(s):
        def handler(p): return next(a.handler for x in p.code for a in x.args if isinstance(a, Listener) and a.handler)
        *_, L = s.moved('STARTPAGE.UIX', handler, True); s.assertGreater(L, 50)
    def test_F_every_page_of_start(s):
        def middle(p): f = max(functions(p), key=len); return f[len(f) // 2]
        for n in names():
            if not fresh(n)[1].code: continue
            with s.subTest(n): s.moved(n, middle); s.moved(n, lambda p: p.code[0], True)
    def test_the_validator_sees_a_bad_place(s):
        """Code put after a return and before a function start, without moving the start, belongs to nobody."""
        t, p = fresh(); f = functions(p)[3]; insert(p, f[0], NEW()); s.assertTrue(check(build_page(p, t.types), table()))
    def test_new_code_may_jump_to_the_old_start(s):
        t, p = fresh(); x = next(q for r in p.records if isinstance(r, ClassRecord) for q in r.init if q); j = Ins('JumpIfNullPeek', [x]); items = [Ins('PushNull'), j, Ins('Jump', [x])]; insert(p, x, items, True)
        s.assertIs(j.args[0], x); s.assertIs(items[2].args[0], x); s.assertTrue(any(q is items[0] for r in p.records if isinstance(r, ClassRecord) for q in r.init))
    def test_effect_variable_flag_is_kept(s):
        from rocka_uix.assembler import Writer, effect as put
        from rocka_uix.reader import Reader as R, effect as get
        b = Writer(); body = Writer(); e = {'head': (0, 0, 0, 0, 1), 'props': [], 'tree': EffectNode(1, [], [], []), 'vars': [[(7, 0), 7, 'x', 1, 2, 3]], 'textures': [], 'after': (0, 0, 1), 'passes': []}
        put(body, e); b.u32(len(body.b) + 4); b.u32(len(body.b)); b.raw(bytes(body.b))
        for d in (bytes(b.b), bytes(body.b)):
            try: g = get(R(d))
            except UixError: continue
            s.assertEqual(g['vars'][0][0], (7, 0)); return
        s.fail('the payload could not be read back')
    def test_line_table_follows(s):
        t0, p0 = fresh(); i = p0.line_index & 0x7fffffff; t, p = fresh(own=True); link_lines(t, [p]); x = p.code[1]; insert(p, x, NEW()); build_page(p, t.types); q = read_table(build_table(t))
        s.assertEqual([(o + (2 if o >= x.at - 2 else 0), l) for o, l, _, _ in t0.lines[i]], [(o, l) for o, l, _, _ in q.lines[i]]); s.assertEqual([y for j, y in enumerate(t0.lines) if j != i], [y for j, y in enumerate(q.lines) if j != i])
        s.assertEqual(q.strings, t0.strings); s.assertEqual(q.consts, t0.consts)
    def test_undo_gives_the_original(s):
        t, p = fresh(); insert(p, p.code[0], NEW(), True); build_page(p, t.types); a, b = p.code[:2]; retarget(p, a, p.code[2]); del p.code[:2]; s.assertEqual(build_page(p, t.types), pagebytes('STARTPAGE.UIX'))
    def test_new_shared_string(s):
        t, p = fresh(own=True); n = len(t.strings); t.strings.append('Olá'); q = read_table(build_table(t)); s.assertEqual((len(q.strings), q.strings[n], q.strings[:n]), (n + 1, 'Olá', t.strings[:n])); s.assertEqual(uix.Table(build_table(t)).s(n), 'Olá')
    def test_refuses_what_it_cannot_write(s):
        def drop(p): del p.code[5]; x = p.code[0]; p.code.append(x)
        for f in (drop, lambda p: setattr(p.code[0], 'op', 'Nope'), lambda p: p.code[0].args.append(1), lambda p: p.exports.pop(), lambda p: next(x for x in p.code if x.op == 'Jump').args.__setitem__(0, Ins('PushNull')), lambda p: next(x for x in p.code if x.op == 'PushConstant').args.__setitem__(0, 70000), lambda p: p.records[0].init.__setitem__(2, Ins('PushNull'))):
            t, p = fresh(); f(p)
            with s.assertRaises(UixError): build_page(p, t.types)
if __name__ == '__main__': unittest.main()

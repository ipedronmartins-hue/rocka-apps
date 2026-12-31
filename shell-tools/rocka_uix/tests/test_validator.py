from base import *
import random
def problems(b, n='startmenu'):
    try: t = shared(n); validate_page(read_page(b, '', t.types), t); return []
    except ValidationError as e: return e.problems
    except UixError as e: return [str(e)]
def first(p, op): return next(x for x in p.code if x.op == op)
def put(op, i, v): return lambda t, p: first(p, op).args.__setitem__(i, v)
def listener(**k): return lambda t, p: [setattr(first(p, 'Listen').args[0], a, v) for a, v in k.items()]
def cls(p): return next(r for r in p.records if isinstance(r, ClassRecord) and r.methods and r.symbols)
WRONG = {   # each change writes a page that can still be read, but that would fail or misbehave
    'constant that does not exist': put('PushConstant', 0, 60000), 'type that does not exist': put('ConstructObject', 0, 60000), 'property that does not exist': put('PropertyGet', 0, 60000),
    'method that does not exist': put('MethodInvoke', 0, 60000), 'symbol that does not exist': put('LookupSymbol', 0, 5000), 'constructor arguments': lambda t, p: first(p, 'ConstructObjectParam').args.__setitem__(2, 9),
    'method arguments': lambda t, p: next(x for x in p.code if x.op.startswith('MethodInvoke') and not t.methods[x.args[0]][1]).args.__setitem__(1, 77), 'unknown operation': put('Operation', 1, 40),
    'value never pushed': lambda t, p: p.code.__setitem__(slice(1, 1), [Ins('DiscardValue')] * 1 + [Ins('DiscardValue')]), 'value left on the stack': lambda t, p: insert(p, first(p, 'ReturnVoid'), [Ins('PushNull')], True),
    'jump into another function': lambda t, p: first(p, 'Jump').args.__setitem__(0, p.code[-1]), 'method in the middle of a function': lambda t, p: setattr(next(m for m in cls(p).methods if m.code), 'code', p.code[1]),
    'handler in the middle of a function': lambda t, p: setattr(first(p, 'Listen').args[0], 'handler', p.code[1]), 'listener for a missing property': listener(kind=0, member=60000, of=None), 'listener with another depth': listener(depth=9),
    'method with another depth': lambda t, p: setattr(next(m for m in cls(p).methods if m.code), 'depth', 7), 'missing symbol name': lambda t, p: cls(p).symbols.__setitem__(0, (10 ** 6,) + cls(p).symbols[0][1:]),
    'missing export name': lambda t, p: p.exports.__setitem__(0, (10 ** 6,) + p.exports[0][1:]), 'same export twice': lambda t, p: p.exports.__setitem__(1, (p.exports[0][0],) + p.exports[1][1:]), 'module not declared': lambda t, p: p.deps.pop(),
    'module that does not exist': lambda t, p: p.deps.append(500), 'line record that does not exist': lambda t, p: setattr(p, 'line_index', 0x80000000 | 9999), 'no return at the end': lambda t, p: p.code.append(Ins('PushNull')),
    'listener for a missing symbol': listener(kind=2, member=60000, of=None), 'missing required text': lambda t, p: setattr(next(q for r in p.records if isinstance(r, ClassRecord) for q in r.properties), 'required_text', 10 ** 6),
    'listener for a symbol the other class lacks': lambda t, p: [setattr(a, 'member', 60000) for a in [next(a for x in p.code for a in x.args if isinstance(a, Listener) and a.kind == 3)]],
    'missing part name': lambda t, p: next(r for r in p.records if isinstance(r, ClassRecord) and r.ui and r.ui['parts']).ui['parts'].__setitem__(0, (10 ** 6, 0)),
    'reset of listeners it does not have': put('ResetListeners', 1, 5000)}
class Validator(Case):
    def test_originals_are_valid(s):
        for n in ('startmenu', 'ShellControls'):
            for m, d in raw(n):
                if not d[8]: s.assertEqual(problems(d, n), [], m)
    def test_G_wrong_pages_are_refused(s):
        for name, f in WRONG.items():
            with s.subTest(name):
                t, p = fresh(); f(t, p); b = build_page(p, t.types); s.assertNotEqual(b, pagebytes('STARTPAGE.UIX')); s.assertTrue(check(b, table(), 'STARTPAGE.UIX'), 'accepted: ' + name)
    def test_G_wrong_listener_storage(s):
        """The assembler works this count out, so the mistake has to be made in the finished bytes."""
        t, p = fresh(); x = first(p, 'ConstructListenerStorage'); b = bytearray(pagebytes('STARTPAGE.UIX')); a = int.from_bytes(b[9:13], 'little') + x.at + 1; b[a] += 1; s.assertTrue(problems(bytes(b)))
    def test_page_with_the_wrong_table(s): s.assertTrue(check(pagebytes('STARTPAGE.UIX'), table('ShellControls')))
    def test_bad_tables(s):
        for f in (lambda t: t.deps.append(10 ** 6), lambda t: t.types.append((900, 0)), lambda t: t.props.append((60000, 0)), lambda t: t.hashes.pop()):
            t = read_table(table()); f(t)
            with s.assertRaises(UixError): validate_table(t); validate_table(read_table(build_table(t)))
    def test_damage_never_crashes(s):
        """Random damage must end in a list of problems or in a page that is still well formed, never in another exception."""
        r = random.Random(3); d = pagebytes('GRIDCELL.UIX'); t = shared()
        for _ in range(300):
            b = bytearray(d); b[r.randrange(len(b))] ^= 1 << r.randrange(8)
            try: validate_page(read_page(bytes(b), 'GRIDCELL.UIX', t.types), t)
            except UixError: pass
if __name__ == '__main__': unittest.main()

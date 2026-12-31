from base import *
from rocka_uix.disassembler import functions, owners
class Disassembler(Case):
    def test_every_function_has_an_owner(s):
        for n, d in raw():
            if d[8]: continue
            p = read_page(d, n, shared().types); O, loose = owners(p); s.assertEqual(loose, [], n); s.assertNotIn(None, [c for c, _, _ in O], n)
            s.assertEqual([c for c, _, _ in O], sorted(c for c, _, _ in O), n); s.assertEqual(sum(len(f) for _, _, f in O), len(p.code))
    def test_listing(s):
        t, p = fresh(); L = listing(p, t); s.assertIn('page STARTPAGE.UIX', L); s.assertNotIn('?', ''.join(x for x in L.split('\n') if x.startswith('uses'))); s.assertNotIn('(no owner)', L)
        s.assertEqual(sum(1 for x in L.split('\n') if x[:4].strip() and x[4:5] == ' ' and all(c in '0123456789abcdef' for c in x[:4])), len(p.code))
if __name__ == '__main__': unittest.main()

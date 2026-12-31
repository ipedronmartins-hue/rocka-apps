from base import *
class RoundTrip(Case):
    def test_start_is_rebuilt_byte_for_byte(s):
        for n, d in raw():
            t = shared(); m = t if d[8] else read_page(d, n, t.types); m.raw = b''; m.coverage = None
            for x in getattr(m, 'code', []): x.at = -1          # offsets must be worked out again
            for r in getattr(m, 'records', []):
                if hasattr(r, 'listeners'): r.listeners = -1     # and so must this count
            s.assertEqual(build_table(m) if d[8] else build_page(m, t.types), d, n)
    def test_twice(s):
        t, p = fresh(); b = build_page(p, t.types); s.assertEqual(build_page(read_page(b, p.name, t.types), t.types), b)
if __name__ == '__main__': unittest.main()

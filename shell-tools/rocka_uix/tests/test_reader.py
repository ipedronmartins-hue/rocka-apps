from base import *
class Reader(Case):
    def test_every_byte_has_a_field(s):
        for n, d in raw():
            m = read_table(d) if d[8] else read_page(d, n, shared().types)
            s.assertEqual(sum(m.coverage.values()), len(d), n); s.assertEqual(m.coverage.get('pending', 0), 0, n)
    def test_known_page(s):
        t, p = fresh(); s.assertEqual((len(p.exports), len(p.code)), (12, 2867)); s.assertIn('res://StartMenu!Styles.uix', [t.strings[t.deps[i]] for i in p.deps])
    def test_same_instructions_as_the_older_reader(s):
        import uix; T = uix.Table(table())
        for n, d in raw():
            if d[8]: continue
            t = shared(); a = [(x.at, len(x.args)) for x in read_page(d, n, t.types).code]; b = [x[0] for x in uix.Page(n, d, T).walk()]
            s.assertEqual([x[0] for x in a], b, n)
    def test_broken_files_are_refused(s):
        d = pagebytes('STARTPAGE.UIX'); t = shared()
        for b in (d[:40], d[:-1], d + b'\0', b'UIC' + d[3:], d[:4] + b'\x0d' + d[5:], b'', d[:9] + b'\xff\xff\xff\xff' + d[13:]):
            with s.assertRaises(UixError): read_page(b, 'x', t.types)
        for b in (table()[:200], table()[:-1], table() + b'\0'):
            with s.assertRaises(UixError): read_table(b)
    def test_notify_table_longer_than_its_words(s):
        from rocka_uix.reader import notify
        from rocka_uix.uib import Reader as R
        import struct
        with s.assertRaises(UixError): notify(R(struct.pack('<4I', 3, 0x0ffffff0, 0, 0)), None, 1)
if __name__ == '__main__': unittest.main()

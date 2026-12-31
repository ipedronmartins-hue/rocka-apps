"""Validate the pages of a DLL, or a raw page against a raw table.  python validate_page.py DLL [PAGE]   |   python validate_page.py PAGE.uib TABLE.uib"""
from _common import *
def main():
    a = sys.argv[1:]
    if not a: print(__doc__); return 2
    if open(a[0], 'rb').read(4) == b'UIB\x1a':
        if len(a) < 2: sys.exit('a raw page needs its table')
        E = check(open(a[0], 'rb').read(), open(a[1], 'rb').read()); print('\n'.join(E) or 'valid'); return bool(E)
    t, P = load_module(a[0]); bad = 0
    for f, x in [(validate_table, (t,))] + [(validate_page, (p, t)) for p in ([page(t, P, a[1])] if len(a) > 1 else P)]:
        try: f(*x)
        except ValidationError as e: bad += 1; print('%s:\n  %s' % (x[0].name if f is validate_page else 'table', '\n  '.join(e.problems)))
    print('%d with problems' % bad if bad else 'all valid'); return bool(bad)
run(main)

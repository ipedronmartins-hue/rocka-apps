"""List the pages of a DLL, or print one page.  python inspect_page.py DLL [PAGE] [--stats]"""
from _common import *
def main():
    a = [x for x in sys.argv[1:] if x != '--stats']
    if not a: print(__doc__); return 2
    t, P = load_module(a[0])
    if len(a) < 2:
        for p in P: print('%-44s %7d bytes %3d exports %6d instructions' % (p.name, len(p.raw), len(p.exports), len(p.code)))
        return 0
    p = page(t, P, a[1])
    if '--stats' in sys.argv: print(p.name, len(p.raw), 'bytes:', ', '.join('%s %d' % x for x in p.coverage.items())); return 0
    sys.stdout.reconfigure(encoding='utf-8'); print(listing(p, t))
run(main)

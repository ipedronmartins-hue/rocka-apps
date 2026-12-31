"""Compare one page of two DLLs instruction by instruction, or two raw pages byte by byte.
  python compare_pages.py DLL_A DLL_B PAGE   |   python compare_pages.py A.uib B.uib"""
from _common import *
import difflib, re
def main():
    a = sys.argv[1:]; sys.stdout.reconfigure(encoding='utf-8')
    if len(a) == 2:
        x, y = (open(f, 'rb').read() for f in a); n = next((i for i, (p, q) in enumerate(zip(x, y)) if p != q), min(len(x), len(y)))
        print('identical' if x == y else 'first difference at %#x (%d and %d bytes)' % (n, len(x), len(y))); return x != y
    if len(a) != 3: print(__doc__); return 2
    L = []
    for f in a[:2]: t, P = load_module(f); L.append(re.sub(r'(?m)^[0-9a-f]{4,} |\b(?<=-> )[0-9a-f]{4,}', '', listing(page(t, P, a[2]), t)).split('\n'))
    d = list(difflib.unified_diff(*L, a[0], a[1], lineterm='', n=2)); print('\n'.join(d) or 'same instructions'); return bool(d)
run(main)

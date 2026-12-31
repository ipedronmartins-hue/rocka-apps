"""Rebuild every page and table of the given DLLs from the model and compare byte by byte.
  python roundtrip.py [--csv FILE] [--jobs 4] DLL...   or   --list FILE --root DIR"""
import sys, os, csv, hashlib, argparse, collections, concurrent.futures as cf
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
from rocka_uix.reader import raw_pages, read_page, read_table
from rocka_uix.assembler import build_page, build_table
sha = lambda b: hashlib.sha256(b).hexdigest()
def one(path):
    out = []
    try: P = raw_pages(path); T = read_table([d for n, d in P if d[8]][0]); types = T.types
    except Exception as e: T = None; types = None; out.append((path, '_DATATABLE.UIB', 0, 'FAIL ' + repr(e)[:150], '', '', 0, 0, 0, 0)); P = P if 'P' in locals() else []
    for n, d in P:
        try:
            if d[8] and T is None: continue
            m = T if d[8] else read_page(d, n, types); cov = dict(m.coverage); m.raw = b''; m.coverage = None   # nothing of the original is left for the assembler
            if m is None: continue
            b = build_table(m) if d[8] else build_page(m, types); at = next((i for i, (x, y) in enumerate(zip(b, d)) if x != y), min(len(b), len(d)))
            out.append((path, n, len(d), 'exact' if b == d else 'DIFFERS at %#x (%d/%d bytes)' % (at, len(b), len(d)), sha(d), sha(b), cov.get('data', 0), cov.get('calc', 0), cov.get('pending', 0), cov.get('opaque', 0)))
        except Exception as e: out.append((path, n, len(d), 'FAIL ' + repr(e)[:150], sha(d), '', 0, 0, 0, 0))
    return out
if __name__ == '__main__':
    a = argparse.ArgumentParser(); a.add_argument('--csv'); a.add_argument('--jobs', type=int, default=4); a.add_argument('--list'); a.add_argument('--root', default=''); a.add_argument('dll', nargs='*'); a = a.parse_args()
    if a.csv and not a.csv.lower().endswith('.csv'): sys.exit('--csv needs a name that ends in .csv; nothing was written')
    F = a.dll + ([os.path.join(a.root, x.strip().replace('\\', '/')) for x in open(a.list) if x.strip()] if a.list else [])
    with cf.ProcessPoolExecutor(a.jobs) as ex: R = [r for q in ex.map(one, F, chunksize=2) for r in q]
    if a.csv:
        with open(a.csv, 'w', newline='', encoding='utf-8') as f: w = csv.writer(f); w.writerow('file,page,bytes,result,sha256_original,sha256_rebuilt,data,computed,pending,opaque'.split(',')); w.writerows([os.path.relpath(r[0], a.root).replace('\\', '/') if a.root else r[0], *r[1:]] for r in R)
    for k in ('page', 'table'):
        q = [r for r in R if (r[1].upper() == '_DATATABLE.UIB') == (k == 'table')]; n = sum(r[2] for r in q) or 1; c = [sum(r[i] for r in q) for i in (6, 7, 8, 9)]
        print('%ss %d  exact %d  bytes %d  data %d  computed %d (%.1f%%)  pending %d (%.3f%%)  shaders carried whole %d' % (k, len(q), sum(r[3] == 'exact' for r in q), sum(r[2] for r in q), c[0], c[1], 100 * c[1] / n, c[2], 100 * c[2] / n, c[3]))
    B = [r for r in R if r[3] != 'exact']; [print(' ', os.path.basename(r[0]), r[1], r[3]) for r in B[:25]]; sys.exit(bool(B))

"""The tests need the laboratory copies of the phone's DLLs (never part of this repository). Set ROCKA_UIX_LAB to the folder that holds Windows/System32."""
import os, sys, unittest, functools
H = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [os.path.join(H, '..'), H]
from rocka_uix import *; from rocka_uix.models import *; from rocka_uix.exceptions import *; from rocka_uix.reader import raw_pages
LAB = os.environ.get('ROCKA_UIX_LAB') or os.path.join(H, 'lab')
def dll(n): return os.path.join(LAB, 'Windows', 'System32', n + '.dll')
have = os.path.exists(dll('startmenu'))
@functools.lru_cache(None)
def raw(n='startmenu'): return raw_pages(dll(n))
def table(n='startmenu'): return next(d for _, d in raw(n) if d[8])
def pagebytes(name, n='startmenu'): return next(d for m, d in raw(n) if m == name)
def fresh(name='STARTPAGE.UIX', n='startmenu', own=False): t = read_table(table(n)) if own else shared(n); return t, read_page(pagebytes(name, n), name, t.types)
class Case(unittest.TestCase):
    def setUp(s):
        if not have: s.skipTest('no laboratory copies')
@functools.lru_cache(None)
def shared(n='startmenu'): return read_table(table(n))   # for tests that do not change it
def names(n='startmenu'): return [m for m, d in raw(n) if not d[8]]

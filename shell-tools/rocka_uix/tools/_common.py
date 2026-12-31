import sys, os
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
from rocka_uix import *
from rocka_uix.exceptions import *
def page(t, P, name):
    q = [p for p in P if p.name.upper() == name.upper()] or [p for p in P if name.upper() in p.name.upper()]
    if len(q) != 1: sys.exit('%s: %s' % (name, 'several pages: ' + ' '.join(p.name for p in q) if q else 'no such page'))
    return q[0]
def run(main):
    try: sys.exit(main())
    except (UixError, OSError) as e: sys.exit('error: %s' % e)

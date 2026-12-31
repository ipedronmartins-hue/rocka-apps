# Page format

The code is the description: `reader.read_page` reads the fields in the engine's order, `assembler.build_page` writes them.

```python
from rocka_uix import load_module, read_page, build_page, listing, insert, validate_page
from rocka_uix.models import Ins
table, pages = load_module('copy/startmenu.dll')      # the DLL is only read
p = next(p for p in pages if p.name == 'STARTPAGE.UIX')
assert build_page(p, table.types) == p.raw             # byte for byte
print(listing(p, table))
insert(p, p.code[1], [Ins('PushNull'), Ins('DiscardValue')])
data = build_page(p, table.types)                      # build first: it recounts the listeners
validate_page(read_page(data, p.name, table.types), table)
```

`page.coverage` counts bytes read as `data` and as `calc`; compiled shaders are `opaque`; a byte nobody reads is an error, never a silent copy.

# Shell tools for Windows 10 Mobile

Tools to read and change the original Windows 10 Mobile shell: Start, app list, Action Center, volume and navigation bar.

The shell is not XAML. It is made of compiled UIX pages kept inside `startmenu.dll`, `ShellChrome.dll` and others. These tools
turn a page into a readable listing, let you change it, and put it back together.

**Tested on:** Lumia 950 (RM-1104), Windows 10 Mobile 1709, build 15254.603. Other models and builds: not tested.

| Tool | What it does |
| --- | --- |
| `rocka_uix` | Python package and commands: list, compare, check and rebuild pages |
| `set_color.py` | lists the fixed colours of a DLL and changes one |
| `phone_reg.py` | reads or changes one registry value, from a PC (Windows only) |
| [`navbar_icons.py`](../navbar_icons.py) | changes the navigation bar icons, see [NAVBAR.md](../NAVBAR.md) |

## Before you start

- The bootloader must be **unlocked** (WPinternals). A locked phone does not accept changed system files.
- A wrong file can leave the phone without its shell or in a boot loop. Keep every original, change one thing at a time, and do it at
  your own risk.
- Start with `startmenu.dll`: if it fails, only Start closes. `ShellChrome.dll` runs in the process that draws the whole screen.
- Put the originals back before a system update.
- **No Microsoft file is here.** Take the DLLs from your own phone and do not share them, changed or not. Share the steps.

You need Python 3 (we use 3.14):

```powershell
pip install pefile
```

`navbar_icons.py` also needs `fonttools`.

## Read a page

Copy the DLL from the phone (Mass Storage mode) to a folder named `original`. List its pages:

```powershell
python rocka_uix\tools\inspect_page.py original\startmenu.dll
```

Read one:

```powershell
python rocka_uix\tools\inspect_page.py original\startmenu.dll APPLICATIONSPAGE
```

Other commands in `rocka_uix\tools`: `compare_pages.py` (two versions of a page), `validate_page.py` (looks for mistakes) and
`roundtrip.py` (rebuilds every page and compares it with the original, byte by byte).

## Change a colour

```powershell
python set_color.py original\startmenu.dll
```

```powershell
python set_color.py original\startmenu.dll 621 FF162938 new\startmenu.dll
```

The number comes from the list. The new file has the same size as the original. How to put it on the phone and go back:
steps 1, 2 and 4 of [NAVBAR.md](../NAVBAR.md), with the name of your DLL.

## Change code

```python
import sys; sys.path.insert(0, 'rocka_uix')
from rocka_uix import *
from rocka_uix.models import Ins

table, pages = load_module('original/startmenu.dll')           # only read
p = next(p for p in pages if p.name == 'APPLICATIONSPAGE.UIX')
link_lines(table, [p])                                         # always before a change
insert(p, p.code[1], [Ins('PushNull'), Ins('DiscardValue')])   # does nothing; a first test
data = build_page(p, table.types)                              # jumps and offsets are worked out again
validate_page(read_page(data, p.name, table.types), table)
```

To write it into the DLL, use `replace_resource` and the checksum lines of `set_color.py`. A new page or table must not be longer than
the old one. Add to the end of the shared table, never change its order.

## What is known to work

- All 952 pages and 184 tables of the test phone were rebuilt identical, byte by byte.
- Pages changed with this package run on that phone: Start, app list, Action Center, volume and notifications.
- The validator finds many mistakes, not all. A page it accepts can still fail: a text where the engine wanted an image passed, and
  Start closed. It also cannot tell whether a page looks right.
- `phone_reg.py` was tested on a copy of a phone's registry, not yet straight on a phone. It keeps a copy of the hive first.

The tests need DLLs from your own phone. Set `ROCKA_UIX_LAB` to the folder that holds `Windows\System32`, then run
`python -m unittest` in `rocka_uix\tests`. Without the DLLs, the tests are skipped.

## Licence

MIT, see [LICENSE](LICENSE). It covers these tools only, not the files of Microsoft you use them on. Not affiliated with Microsoft.

Rocka

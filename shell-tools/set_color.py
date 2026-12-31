"""Lists the fixed colours in the compiled pages of a shell DLL, or changes one. The original file is only read.

    python set_color.py startmenu.dll                                 list the colours and where they are used
    python set_color.py startmenu.dll 621 FF162938 new\\startmenu.dll   change colour number 621 (AARRGGBB, AA = opacity)

The numbers belong to that exact file: list them again for another model or build.
"""
import os
import struct
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), 'rocka_uix'))
import pefile
from rocka_uix import build_table, load_module, validate_page
from rocka_uix.models import OPCODE, OPS

COLOR = (None, 37)      # built-in type 37


def replace_resource(data, old, new):
    """Writes `new` over the only resource equal to `old`. Never longer: the file keeps its size."""
    pe = pefile.PE(data=bytes(data))
    hits = [lang.data.struct
            for kind in pe.DIRECTORY_ENTRY_RESOURCE.entries
            for name in kind.directory.entries
            for lang in name.directory.entries
            if pe.get_data(lang.data.struct.OffsetToData, lang.data.struct.Size) == old]
    if len(hits) != 1 or len(new) > len(old):
        sys.exit('It does not fit, or the resource is not unique. Nothing was written.')
    s = hits[0]
    at = pe.get_offset_from_rva(s.OffsetToData)
    data[at:at + s.Size] = new + bytes(s.Size - len(new))
    struct.pack_into('<I', data, s.get_file_offset() + 4, len(new))


def uses(pages, number):
    return ['%s %04x' % (p.name, x.at) for p in pages for x in p.code
            if any(k == 'C' and v == number for k, v in zip(OPS[OPCODE[x.op]][1], x.args))]


def main():
    args = sys.argv[1:]
    if len(args) not in (1, 4):
        sys.exit(__doc__)
    table, pages = load_module(args[0])
    if len(args) == 1:
        for i, c in enumerate(table.consts):
            if table.types[c[0]] == COLOR:
                found = uses(pages, i)
                print('%5d  %08X  used %3d times  %s' % (i, c[2][0], len(found), ', '.join(found[:3])))
        return
    try:
        number, value = int(args[1]), int(args[2], 16)
    except ValueError:
        sys.exit(__doc__)
    if not 0 <= number < len(table.consts) or table.types[table.consts[number][0]] != COLOR or not 0 <= value <= 0xFFFFFFFF:
        sys.exit('That number is not a colour of this file. Nothing was written.')
    if os.path.exists(args[3]):
        sys.exit('The destination already exists. Nothing was written.')
    old, before = build_table(table), table.consts[number][2][0]
    table.consts[number] = (*table.consts[number][:2], (value,))
    data = bytearray(open(args[0], 'rb').read())
    size = len(data)
    replace_resource(data, old, build_table(table))
    pe = pefile.PE(data=bytes(data))
    pe.OPTIONAL_HEADER.CheckSum = pe.generate_checksum()
    out = bytes(pe.write())
    if len(out) != size:
        sys.exit('The size changed. Nothing was written.')
    os.makedirs(os.path.dirname(os.path.abspath(args[3])), exist_ok=True)
    with open(args[3], 'wb') as f:
        f.write(out)
    table, pages = load_module(args[3])
    for p in pages:
        validate_page(p, table)
    print('colour %d: %08X -> %08X, %d pages valid, same size' % (number, before, value, len(pages)))


main()

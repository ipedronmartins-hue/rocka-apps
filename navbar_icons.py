"""Changes the three icons of the Lumia's on-screen navigation bar (Windows 10 Mobile).

They are glyphs of a small font kept INSIDE Windows\\System32\\ShellChrome.dll. This puts a changed font of at most the same
size back in the same place, so nothing else in the file moves.

    pip install fonttools
    python navbar_icons.py ShellChrome.dll                       -> ShellChrome_new.dll (Windows logo: four squares)
    python navbar_icons.py ShellChrome.dll --icons SomeFont.ttf  -> back and search are taken from that font too

It only reads the file you give it and writes a new one. Use your own phone's file; do not share the result: it is Microsoft's.
"""
import io, struct, sys
from fontTools.ttLib import TTFont
from fontTools.pens.ttGlyphPen import TTGlyphPen

LOGO, BACK, SEARCH = 0xE782, 0xE72B, 0xE721


def fonts_inside(data):
    """(offset, size) of every TrueType font found in the file."""
    at = data.find(b'\x00\x01\x00\x00')
    while at >= 0:
        try:
            n = struct.unpack_from('>H', data, at + 4)[0]
            if 6 <= n <= 30:
                end, tags = 0, []
                for i in range(n):
                    tag, _, off, length = struct.unpack_from('>4sIII', data, at + 12 + 16 * i)
                    tags.append(tag)
                    end = max(end, off + length)
                if b'cmap' in tags and b'glyf' in tags and 0 < end <= len(data) - at:
                    yield at, (end + 3) & ~3
        except struct.error:
            pass
        at = data.find(b'\x00\x01\x00\x00', at + 4)


def box(pen, x0, y0, x1, y1):
    pen.moveTo((x0, y0)); pen.lineTo((x0, y1)); pen.lineTo((x1, y1)); pen.lineTo((x1, y0)); pen.closePath()


def put(font, code, glyph):
    name = font.getBestCmap()[code]
    width = font['hmtx'][name][0]
    font['glyf'][name] = glyph
    glyph.recalcBounds(font['glyf'])
    font['hmtx'][name] = (width, getattr(glyph, 'xMin', 0))


def logo(font):
    """Four squares, as large as the logo that was there."""
    g = font['glyf'][font.getBestCmap()[LOGO]]
    g.recalcBounds(font['glyf'])
    side = max(g.xMax - g.xMin, g.yMax - g.yMin)
    cx, cy = (g.xMin + g.xMax) // 2, (g.yMin + g.yMax) // 2
    gap = max(2, side // 14)
    x0, y0 = cx - side // 2, cy - side // 2
    one = (side - gap) // 2
    pen = TTGlyphPen(None)
    for x in (x0, x0 + one + gap):
        for y in (y0, y0 + one + gap):
            box(pen, x, y, x + one, y + one)
    return pen.glyph()


def borrowed(font, other, code):
    """The same icon from another font, scaled to this font's grid."""
    from fontTools.pens.transformPen import TransformPen
    from fontTools.pens.cu2quPen import Cu2QuPen
    k = font['head'].unitsPerEm / other['head'].unitsPerEm
    pen = TTGlyphPen(None)
    shapes = other.getGlyphSet()
    shapes[other.getBestCmap()[code]].draw(TransformPen(Cu2QuPen(pen, 1.0, reverse_direction=False), (k, 0, 0, k, 0, 0)))
    return pen.glyph()


def main():
    args = sys.argv[1:]
    icons = None
    if '--icons' in args:
        i = args.index('--icons'); icons = TTFont(args[i + 1]); del args[i:i + 2]
    if len(args) != 1:
        sys.exit(__doc__)
    data = open(args[0], 'rb').read()
    found = []
    for at, size in fonts_inside(data):
        f = TTFont(io.BytesIO(data[at:at + size]), recalcTimestamp=False)
        cmap = f.getBestCmap() or {}
        if all(c in cmap for c in (LOGO, BACK, SEARCH)):
            found.append((at, size, f))
    if not found:
        sys.exit('No navigation bar font in this file. Nothing was written.')
    at, size, font = min(found, key=lambda x: x[1])
    print('font found at %d, %d bytes' % (at, size))
    put(font, LOGO, logo(font))
    if icons:
        for code in (BACK, SEARCH):
            put(font, code, borrowed(font, icons, code))
    for table in ('fpgm', 'prep', 'cvt ', 'DSIG'):   # hinting and signature: not needed, and it saves room
        if table in font:
            del font[table]
    for name in font.getGlyphOrder():
        g = font['glyf'][name]
        if hasattr(g, 'program'):
            g.removeHinting()
    out = io.BytesIO()
    font.save(out)
    new = out.getvalue()
    if len(new) > size:
        sys.exit('The new font is %d bytes and there is room for %d. Use simpler icons. Nothing was written.' % (len(new), size))
    result = data[:at] + new + b'\x00' * (size - len(new)) + data[at + size:]
    assert len(result) == len(data)
    open('ShellChrome_new.dll', 'wb').write(result)
    print('ShellChrome_new.dll written (new font: %d bytes)' % len(new))


main()

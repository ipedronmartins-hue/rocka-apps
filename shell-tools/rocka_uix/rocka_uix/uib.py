"""Primitive reading and writing shared by pages and tables. Every read says what the bytes are: 'data' cannot be computed, 'calc' the assembler
must compute, 'opaque' is a compiled shader carried whole, 'pending' is carried but its meaning is not proven."""
import struct, collections
from .exceptions import FormatError, AssembleError
from .models import VALUE, INTERPOLATION
PAD = b'\x4a'
ENUMS = range(246, 322)   # built-in enumerations: uixn 0x6f372 builds them from the table at 0x192050; all 897 constants match it
class Reader:
    def __init__(s, d, p=0, end=None): s.d, s.p, s.end, s.cov = d, p, len(d) if end is None else end, collections.Counter()
    def take(s, n, k='data'):
        if n < 0 or s.p + n > s.end: raise FormatError('%d bytes wanted at %#x, %d left' % (n, s.p, s.end - s.p))
        v = s.d[s.p:s.p + n]; s.p += n; s.cov[k] += n; return v
    def u8(s, k='data'): return s.take(1, k)[0]
    def u16(s, k='data'): return struct.unpack('<H', s.take(2, k))[0]
    def u32(s, k='data'): return struct.unpack('<I', s.take(4, k))[0]
    def count(s, w=2, most=200000):
        n = {1: s.u8, 2: s.u16, 4: s.u32}[w]('calc')
        if n > most: raise FormatError('count %d at %#x' % (n, s.p))
        return n
    def boolean(s, k='data'):
        v = s.u8(k)
        if v > 1: raise FormatError("flag %d at %#x" % (v, s.p - 1))
        return v
    def pad(s, a=4):
        v = s.take(-s.p % a, 'calc')
        if v.strip(PAD): raise FormatError('padding %s at %#x' % (v.hex(), s.p))
    def text(s):
        n = s.u16('calc')
        if n == 0xffff: return None
        return s.take(n & 0x7fff).decode('latin1') if n & 0x8000 else s.take(2 * n).decode('utf-16le', 'surrogatepass')
    def array(s): s.pad(); return [s.u32() for _ in range(s.count(4))]
    def pairs(s): s.pad(); return [(s.u32(), s.u32()) for _ in range(s.count(4))]
    def at(s, p, what):
        if s.p != p: raise FormatError('%s expected at %#x, reader is at %#x' % (what, p, s.p))
class Writer:
    def __init__(s): s.b = bytearray()
    @property
    def p(s): return len(s.b)
    def raw(s, v): s.b += v
    def _put(s, f, v):
        try: s.b += struct.pack(f, v)
        except struct.error as e: raise AssembleError('%r does not fit %s' % (v, f)) from e
    def u8(s, v): s._put('<B', v)
    def u16(s, v): s._put('<H', v)
    def u32(s, v): s._put('<I', v)
    def pad(s, a=4): s.b += PAD * (-s.p % a)
    def text(s, v):
        if v is None: return s.u16(0xffff)
        try: q = v.encode('latin1')
        except UnicodeEncodeError: q = None
        if q is not None: n = 0x8000 | len(q)
        else: q = v.encode('utf-16le', 'surrogatepass'); n = len(q) // 2
        if len(v) > 0x7ffe: raise AssembleError('text of %d characters' % len(v))
        s.u16(n); s.b += q
    def array(s, v):
        s.pad(); s.u32(len(v)); [s.u32(x) for x in v]
    def pairs(s, v):
        s.pad(); s.u32(len(v)); [(s.u32(a), s.u32(b)) for a, b in v]
    def hole(s): s.u32(0); return s.p - 4
    def fill(s, at, v): struct.pack_into('<I', s.b, at, v)
def builtin(types, i): return types[i][1] if i < len(types) and types[i][0] is None else None
def value_format(types, i, size):
    """Layout of a constant of type i. A type that is not built in and takes four bytes is an enumeration."""
    b = builtin(types, i)
    return VALUE.get(b) or ('<i' if size in (4, None) and b not in (127, 209) else None)
def read_value(r, b, size=None):
    """b = built-in type id (None = a type of a module). Returns a tuple; bytes when the layout is not proven."""
    if b == 209: return (r.text(),)
    if b == 127:
        k = r.u32()
        if k not in INTERPOLATION: raise FormatError('interpolation %d' % k)
        f = INTERPOLATION[k]; v = r.take(struct.calcsize(f) if f else 0); return (k,) + (struct.unpack(f, v) if f and all_exact(f, v) else (v,) if v else ())
    f = VALUE.get(b) or ('<i' if size in (4, None) else None)
    if f is None or size is not None and struct.calcsize(f) != size: return r.take(size, 'pending')
    if b is not None and b not in VALUE and b not in ENUMS: v = r.take(4, 'pending'); return struct.unpack(f, v)   # built-in type without a proven layout
    v = r.take(struct.calcsize(f)); return struct.unpack(f, v) if all_exact(f, v) else v
def all_exact(f, v): return struct.pack(f, *struct.unpack(f, v)) == v   # a NaN with a payload would not survive
def write_value(w, b, v):
    if isinstance(v, bytes): return w.raw(v)
    if b == 209: return w.text(v[0])
    if b == 127:
        w.u32(v[0]); f = INTERPOLATION[v[0]]; rest = v[1:]
        if rest and isinstance(rest[0], bytes): return w.raw(rest[0])
    else: f, rest = VALUE.get(b, '<i'), v
    try: w.raw(struct.pack(f, *rest) if f else b'')
    except struct.error as e: raise AssembleError('value %r for type %s' % (v, b)) from e

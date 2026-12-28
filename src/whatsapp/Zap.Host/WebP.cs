using System;

namespace Zap.Host
{
    /// <summary>
    /// A WebP picture as BGRA pixels, in plain C#: Windows 10 Mobile cannot open WebP, which is what WhatsApp's stickers are.
    /// Both kinds (lossy VP8, RFC 6386; lossless, RFC 9649), with transparency; of an animated one, the first frame.
    /// The bytes come from other people: every size is checked, and anything wrong is an InvalidDataException, never a bad read.
    /// tests/Zap.Engine.Tests compares it with libwebp.
    /// </summary>
    public sealed class WebP
    {
        private const int MaxSide = 2048;

        public int Width { get; private set; }
        public int Height { get; private set; }
        /// <summary>Blue, green, red, alpha (not premultiplied), row by row.</summary>
        public byte[] Pixels { get; private set; }

        private static Exception Bad(string why) { return new System.IO.InvalidDataException("WebP: " + why); }

        public static WebP Decode(byte[] d)
        {
            if (d == null || d.Length < 20 || Tag(d, 0) != "RIFF" || Tag(d, 8) != "WEBP") throw Bad("not one");
            try { return Read(d, 12, d.Length, 0, 0, false); }
            catch (IndexOutOfRangeException) { throw Bad("damaged"); }
        }

        private static string Tag(byte[] d, int at) { return new string(new[] { (char)d[at], (char)d[at + 1], (char)d[at + 2], (char)d[at + 3] }); }
        private static int U24(byte[] d, int at) { return d[at] | d[at + 1] << 8 | d[at + 2] << 16; }

        // the chunks between two places: the whole file, or one frame of an animation
        private static WebP Read(byte[] d, int at, int end, int canvasW, int canvasH, bool inFrame)
        {
            int alphaAt = -1, alphaLen = 0;
            while (at + 8 <= end)
            {
                string tag = Tag(d, at);
                long size = (uint)(d[at + 4] | d[at + 5] << 8 | d[at + 6] << 16 | d[at + 7] << 24);
                int body = at + 8;
                if (size > end - body) size = end - body;   // a cut file: what there is
                int len = (int)size;
                if (tag == "VP8X" && !inFrame && len >= 10) { canvasW = U24(d, body + 4) + 1; canvasH = U24(d, body + 7) + 1; }
                else if (tag == "ALPH") { alphaAt = body; alphaLen = len; }
                else if (tag == "VP8L") return new Lossless(d, body, body + len).Whole();
                else if (tag == "VP8 ")
                {
                    WebP p = new Lossy(d, body, body + len).Whole();
                    if (alphaAt >= 0) p.PutAlpha(d, alphaAt, alphaLen);
                    return p;
                }
                else if (tag == "ANMF" && !inFrame && len >= 16)
                {
                    WebP f = Read(d, body + 16, body + len, 0, 0, true);
                    int x = U24(d, body) * 2, y = U24(d, body + 3) * 2;
                    if (canvasW <= 0 || canvasH <= 0 || (x == 0 && y == 0 && f.Width == canvasW && f.Height == canvasH)) return f;
                    if (canvasW > MaxSide || canvasH > MaxSide || x + f.Width > canvasW || y + f.Height > canvasH) throw Bad("frame outside");
                    byte[] all = new byte[canvasW * canvasH * 4];
                    for (int r = 0; r < f.Height; r++) Buffer.BlockCopy(f.Pixels, r * f.Width * 4, all, ((y + r) * canvasW + x) * 4, f.Width * 4);
                    return new WebP { Width = canvasW, Height = canvasH, Pixels = all };
                }
                at = body + len + (len & 1);
            }
            throw Bad("no picture");
        }

        private static void CheckSize(int w, int h) { if (w <= 0 || h <= 0 || w > MaxSide || h > MaxSide) throw Bad("size"); }

        // the transparency of a lossy picture travels apart
        private void PutAlpha(byte[] d, int at, int len)
        {
            if (len < 1) return;
            int w = Width, h = Height, how = d[at] & 3, filter = d[at] >> 2 & 3;
            byte[] a = new byte[w * h];
            if (how == 0)
            {
                if (len - 1 < a.Length) throw Bad("alpha");
                Buffer.BlockCopy(d, at + 1, a, 0, a.Length);
            }
            else if (how == 1)
            {
                uint[] p = new Lossless(d, at + 1, at + len).Bare(w, h);
                for (int i = 0; i < a.Length; i++) a[i] = (byte)(p[i] >> 8);
            }
            else throw Bad("alpha");
            if (filter != 0)
                for (int y = 0, i = 0; y < h; y++)
                    for (int x = 0; x < w; x++, i++)
                    {
                        int guess;
                        if (y == 0) guess = x == 0 ? 0 : a[i - 1];
                        else if (x == 0) guess = a[i - w];
                        else if (filter == 1) guess = a[i - 1];
                        else if (filter == 2) guess = a[i - w];
                        else { guess = a[i - 1] + a[i - w] - a[i - w - 1]; guess = guess < 0 ? 0 : guess > 255 ? 255 : guess; }
                        a[i] = (byte)(a[i] + guess);
                    }
            for (int i = 0; i < a.Length; i++) Pixels[i * 4 + 3] = a[i];
        }

        // ---- lossless (VP8L) ----

        private sealed class Lossless
        {
            private static readonly byte[] Near = Convert.FromBase64String("GAcXGSgGJykWGiYqOAU3ORUbNjolK0gER0kUHDU7RkokLFhFSzQ8A1dZEx1WWiMtRExVWzM9aAJnaRIeZmoiLlRcQ01lazI+eAF3eVNdER9kbEJOdnohL3V7MT9jbVJeAHR8QU8QIGJu" +
            "MHN9UV9Acn5hb1Bxf2Bw");
            private static readonly byte[] LengthOrder = { 17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

            private readonly byte[] _d;
            private readonly int _end;
            private int _at, _have, _over;
            private ulong _bits;

            public Lossless(byte[] d, int at, int end) { _d = d; _at = at; _end = end; }

            public WebP Whole()
            {
                if (Take(8) != 0x2f) throw Bad("lossless mark");
                int w = Take(14) + 1, h = Take(14) + 1;
                bool alpha = Take(1) != 0;
                if (Take(3) != 0) throw Bad("lossless version");
                uint[] p = Bare(w, h);
                byte[] o = new byte[w * h * 4];
                for (int i = 0, j = 0; i < w * h; i++, j += 4)
                {
                    uint c = p[i];
                    o[j] = (byte)c; o[j + 1] = (byte)(c >> 8); o[j + 2] = (byte)(c >> 16); o[j + 3] = alpha ? (byte)(c >> 24) : (byte)255;
                }
                return new WebP { Width = w, Height = h, Pixels = o };
            }

            private void Fill()
            {
                while (_have <= 56)
                {
                    if (_at < _end) _bits |= (ulong)_d[_at++] << _have;
                    else if (++_over > 64) throw Bad("ends early");
                    _have += 8;
                }
            }

            private int Take(int n)
            {
                if (n == 0) return 0;
                if (_have < n) Fill();
                int v = (int)(_bits & (1UL << n) - 1);
                _bits >>= n;
                _have -= n;
                return v;
            }

            private struct Change { public int Kind, Bits, Width; public uint[] Data; }

            private static int Blocks(int size, int bits) { return size + (1 << bits) - 1 >> bits; }

            /// <summary>The pixels of a stream whose size is known, all its transforms undone.</summary>
            public uint[] Bare(int w, int h)
            {
                CheckSize(w, h);
                Change[] done = new Change[4];
                int n = 0, seen = 0, width = w;
                while (Take(1) != 0)
                {
                    Change c = new Change { Kind = Take(2), Width = width };
                    if ((seen & 1 << c.Kind) != 0) throw Bad("transform twice");
                    seen |= 1 << c.Kind;
                    if (c.Kind < 2) { c.Bits = Take(3) + 2; c.Data = Image(Blocks(width, c.Bits), Blocks(h, c.Bits), false); }
                    else if (c.Kind == 3)
                    {
                        int colours = Take(8) + 1;
                        c.Bits = colours > 16 ? 0 : colours > 4 ? 1 : colours > 2 ? 2 : 3;
                        c.Data = Image(colours, 1, false);
                        for (int i = 1; i < colours; i++) c.Data[i] = Add(c.Data[i], c.Data[i - 1]);
                        width = Blocks(width, c.Bits);
                    }
                    done[n++] = c;
                }
                uint[] p = Image(width, h, true);
                while (n > 0)
                {
                    Change c = done[--n];
                    if (c.Kind == 0) Unpredict(p, c, h);
                    else if (c.Kind == 1) Uncross(p, c, h);
                    else if (c.Kind == 2)
                        for (int i = 0; i < p.Length; i++) { uint v = p[i], g = v >> 8 & 255; p[i] = v & 0xff00ff00 | (v & 0x00ff00ff) + (g << 16 | g) & 0x00ff00ff; }
                    else p = Unindex(p, c, h);
                }
                return p;
            }

            private static uint Add(uint a, uint b) { return (a & 0xff00ff00) + (b & 0xff00ff00) & 0xff00ff00 | (a & 0x00ff00ff) + (b & 0x00ff00ff) & 0x00ff00ff; }
            private static int Clip(int v) { return v < 0 ? 0 : v > 255 ? 255 : v; }

            private static uint Half(uint a, uint b) { return ((a ^ b) & 0xfefefefeu) / 2 + (a & b); }

            private static uint Pick(uint t, uint l, uint c)
            {
                int s = 0;
                for (int k = 0; k < 32; k += 8)
                {
                    int a = (int)(t >> k & 255), b = (int)(l >> k & 255), m = (int)(c >> k & 255);
                    s += Math.Abs(b - m) - Math.Abs(a - m);
                }
                return s <= 0 ? t : l;
            }

            private static uint Full(uint a, uint b, uint c)
            {
                uint r = 0;
                for (int k = 0; k < 32; k += 8) r |= (uint)Clip((int)(a >> k & 255) + (int)(b >> k & 255) - (int)(c >> k & 255)) << k;
                return r;
            }

            private static uint Halfway(uint a, uint b)
            {
                uint r = 0;
                for (int k = 0; k < 32; k += 8) { int x = (int)(a >> k & 255), y = (int)(b >> k & 255); r |= (uint)Clip(x + (x - y) / 2) << k; }
                return r;
            }

            private static void Unpredict(uint[] p, Change c, int h)
            {
                int w = c.Width, across = Blocks(w, c.Bits);
                p[0] = Add(p[0], 0xff000000);
                for (int x = 1; x < w; x++) p[x] = Add(p[x], p[x - 1]);
                for (int y = 1; y < h; y++)
                {
                    int i = y * w, row = (y >> c.Bits) * across;
                    p[i] = Add(p[i], p[i - w]);
                    for (int x = 1; x < w; x++)
                    {
                        int k = i + x;
                        uint l = p[k - 1], t = p[k - w], tr = p[k - w + 1], tl = p[k - w - 1], g;
                        switch (c.Data[row + (x >> c.Bits)] >> 8 & 15)
                        {
                            case 1: g = l; break;
                            case 2: g = t; break;
                            case 3: g = tr; break;
                            case 4: g = tl; break;
                            case 5: g = Half(Half(l, tr), t); break;
                            case 6: g = Half(l, tl); break;
                            case 7: g = Half(l, t); break;
                            case 8: g = Half(tl, t); break;
                            case 9: g = Half(t, tr); break;
                            case 10: g = Half(Half(l, tl), Half(t, tr)); break;
                            case 11: g = Pick(t, l, tl); break;
                            case 12: g = Full(l, t, tl); break;
                            case 13: g = Halfway(Half(l, t), tl); break;
                            default: g = 0xff000000; break;
                        }
                        p[k] = Add(p[k], g);
                    }
                }
            }

            private static int Slide(uint t, int c) { return (sbyte)(byte)t * (sbyte)(byte)c >> 5; }

            private static void Uncross(uint[] p, Change c, int h)
            {
                int w = c.Width, across = Blocks(w, c.Bits);
                for (int y = 0, i = 0; y < h; y++)
                    for (int x = 0; x < w; x++, i++)
                    {
                        uint m = c.Data[(y >> c.Bits) * across + (x >> c.Bits)], v = p[i];
                        int green = (int)(v >> 8 & 255), red = (int)(v >> 16 & 255), blue = (int)(v & 255);
                        red = red + Slide(m, green) & 255;
                        blue = blue + Slide(m >> 8, green) + Slide(m >> 16, red) & 255;
                        p[i] = v & 0xff00ff00 | (uint)red << 16 | (uint)blue;
                    }
            }

            private static uint[] Unindex(uint[] p, Change c, int h)
            {
                int w = c.Width, across = Blocks(w, c.Bits), each = 8 >> c.Bits, inside = (1 << c.Bits) - 1, mask = (1 << each) - 1;
                uint[] o = new uint[w * h];
                for (int y = 0, i = 0; y < h; y++)
                    for (int x = 0; x < w; x++, i++)
                    {
                        int k = (int)(p[y * across + (x >> c.Bits)] >> 8 & 255) >> (x & inside) * each & mask;
                        o[i] = k < c.Data.Length ? c.Data[k] : 0;
                    }
                return o;
            }

            // ---- prefix codes ----

            private sealed class Code
            {
                private const int Quick = 9;
                private readonly int[] _quick = new int[1 << Quick];   // length << 16 | symbol; 0: longer than Quick
                private readonly int[] _count = new int[16], _symbols;
                private readonly int _only = -1;

                public Code(int[] lengths, int n)
                {
                    int used = 0, last = 0;
                    for (int i = 0; i < n; i++) if (lengths[i] != 0) { _count[lengths[i]]++; used++; last = i; }
                    if (used == 0) throw Bad("empty code");
                    if (used == 1) { _only = last; return; }   // one symbol takes no bits
                    int left = 1;
                    for (int l = 1; l < 16; l++) { left = left * 2 - _count[l]; if (left < 0) throw Bad("code"); }
                    if (left != 0) throw Bad("code");
                    int[] start = new int[17], next = new int[17];
                    for (int l = 1, code = 0; l < 16; l++) { start[l + 1] = start[l] + _count[l]; next[l] = code; code = code + _count[l] << 1; }
                    _symbols = new int[used];
                    for (int i = 0; i < n; i++)
                    {
                        int l = lengths[i];
                        if (l == 0) continue;
                        _symbols[start[l]++] = i;
                        int code = next[l]++;
                        if (l > Quick) continue;
                        int back = 0;
                        for (int b = 0; b < l; b++) back |= (code >> b & 1) << l - 1 - b;
                        for (int k = back; k < 1 << Quick; k += 1 << l) _quick[k] = l << 16 | i;
                    }
                }

                public int Next(Lossless s)
                {
                    if (_only >= 0) return _only;
                    if (s._have < 16) s.Fill();
                    int q = _quick[(int)s._bits & (1 << Quick) - 1];
                    if (q != 0) { s._bits >>= q >> 16; s._have -= q >> 16; return q & 0xffff; }
                    int code = 0, first = 0, index = 0;
                    ulong bits = s._bits;
                    for (int l = 1; l < 16; l++)
                    {
                        code |= (int)bits & 1;
                        bits >>= 1;
                        int c = _count[l];
                        if (code - first < c) { s._bits = bits; s._have -= l; return _symbols[index + code - first]; }
                        index += c;
                        first = first + c << 1;
                        code <<= 1;
                    }
                    throw Bad("code");
                }
            }

            private Code ReadCode(int symbols)
            {
                int[] lengths = new int[Math.Max(symbols, 256)];
                if (Take(1) != 0)
                {
                    bool two = Take(1) != 0;
                    lengths[Take(Take(1) != 0 ? 8 : 1)] = 1;
                    if (two) lengths[Take(8)] = 1;
                    return new Code(lengths, lengths.Length);
                }
                int[] small = new int[19];
                for (int i = 0, n = Take(4) + 4; i < n; i++) small[LengthOrder[i]] = Take(3);
                Code code = new Code(small, 19);
                int most = symbols;
                if (Take(1) != 0) { most = 2 + Take(2 + 2 * Take(3)); if (most > symbols) throw Bad("code size"); }
                for (int at = 0, before = 8; at < symbols && most-- > 0;)
                {
                    int l = code.Next(this);
                    if (l < 16) { lengths[at++] = l; if (l != 0) before = l; continue; }
                    int times = l == 16 ? 3 + Take(2) : l == 17 ? 3 + Take(3) : 11 + Take(7);
                    if (at + times > symbols) throw Bad("code run");
                    while (times-- > 0) lengths[at++] = l == 16 ? before : 0;
                }
                return new Code(lengths, symbols);
            }

            private int Far(int symbol)
            {
                if (symbol < 4) return symbol + 1;
                int more = symbol - 2 >> 1;
                return (2 + (symbol & 1) << more) + Take(more) + 1;
            }

            private uint[] Image(int w, int h, bool main)
            {
                int cacheBits = 0, groupBits = 0, groups = 1;
                if (Take(1) != 0) { cacheBits = Take(4); if (cacheBits < 1 || cacheBits > 11) throw Bad("cache"); }
                uint[] which = null;
                if (main && Take(1) != 0)
                {
                    groupBits = Take(3) + 2;
                    which = Image(Blocks(w, groupBits), Blocks(h, groupBits), false);
                    for (int i = 0; i < which.Length; i++) { which[i] = which[i] >> 8 & 0xffff; groups = Math.Max(groups, (int)which[i] + 1); }
                    if (groups > which.Length) throw Bad("groups");
                }
                Code[] codes = new Code[groups * 5];
                for (int g = 0; g < groups; g++)
                {
                    codes[g * 5] = ReadCode(256 + 24 + (cacheBits > 0 ? 1 << cacheBits : 0));
                    for (int k = 1; k < 4; k++) codes[g * 5 + k] = ReadCode(256);
                    codes[g * 5 + 4] = ReadCode(40);
                }
                uint[] p = new uint[w * h], cache = cacheBits > 0 ? new uint[1 << cacheBits] : null;
                int across = which == null ? 0 : Blocks(w, groupBits), inBlock = which == null ? -1 : (1 << groupBits) - 1;
                int at = 0, x = 0, y = 0, group = 0;
                while (at < p.Length)
                {
                    if (which != null) group = (int)which[(y >> groupBits) * across + (x >> groupBits)] * 5;
                    int s = codes[group].Next(this);
                    if (s < 256)
                    {
                        uint red = (uint)codes[group + 1].Next(this), blue = (uint)codes[group + 2].Next(this), alpha = (uint)codes[group + 3].Next(this);
                        uint v = alpha << 24 | red << 16 | (uint)s << 8 | blue;
                        p[at++] = v;
                        if (cache != null) cache[0x1e35a7bdu * v >> 32 - cacheBits] = v;
                        if (++x == w) { x = 0; y++; }
                    }
                    else if (s < 280)
                    {
                        int length = Far(s - 256), code = Far(codes[group + 4].Next(this)), back;
                        if (code > 120) back = code - 120;
                        else { int near = Near[code - 1]; back = Math.Max(1, (near >> 4) * w + 8 - (near & 15)); }
                        if (back > at || length > p.Length - at) throw Bad("copy");
                        for (int k = 0; k < length; k++, at++)
                        {
                            uint v = p[at] = p[at - back];
                            if (cache != null) cache[0x1e35a7bdu * v >> 32 - cacheBits] = v;
                        }
                        x += length;
                        y += x / w;
                        x %= w;
                    }
                    else
                    {
                        if (cache == null || s - 280 >= cache.Length) throw Bad("cache");
                        uint v = p[at++] = cache[s - 280];
                        cache[0x1e35a7bdu * v >> 32 - cacheBits] = v;
                        if (++x == w) { x = 0; y++; }
                    }
                }
                return p;
            }
        }

        // ---- lossy (one VP8 key frame) ----

        private sealed class Bools
        {
            private readonly byte[] _d;
            private readonly int _end;
            private int _at, _range = 255, _bits = -8;   // _bits: how many bits past the first eight are loaded
            private uint _value;

            public Bools(byte[] d, int at, int end)
            {
                if (at > end) throw Bad("part");
                _d = d; _at = at; _end = end;
            }

            public int Bit(int prob)
            {
                while (_bits < 0) { _value = _value << 8 | (_at < _end ? _d[_at++] : 0u); _bits += 8; }   // past the end: zeros, as the norm says
                int split = 1 + ((_range - 1) * prob >> 8);
                uint big = (uint)split << _bits;
                int bit;
                if (_value >= big) { _value -= big; _range -= split; bit = 1; }
                else { _range = split; bit = 0; }
                while (_range < 128) { _range <<= 1; _bits--; }
                return bit;
            }

            public int Take(int n) { int v = 0; while (n-- > 0) v = v << 1 | Bit(128); return v; }
            public int Signed(int n) { int v = Take(n); return Bit(128) != 0 ? -v : v; }
            public int Maybe(int n) { return Bit(128) != 0 ? Signed(n) : 0; }
        }

        private sealed class Lossy
        {
            private static readonly byte[] FirstProbs = Convert.FromBase64String("gICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICA/Yj+/+TbgICAgIC9gfL/49X/24CAgGp+4/zW0f//gICAAWL4/+zi//+AgIC1he7+3er/moCAgE6GyvfGtP/bgICAAbn5//P/" +
            "gICAgIC4lvf/7OCAgICAgE1u2P/s5oCAgICAAWX7//H/gICAgICqi/H87NH//4CAgCV0xPPk////gICAAcz+//X/gICAgIDPoPr/7oCAgICAgGZn5//Tq4CAgICAAZj8//D/gICAgICx" +
            "h/P/6uGAgICAgFCB0//C4ICAgICAAQH/gICAgICAgID2Af+AgICAgICAgP+AgICAgICAgICAxiPt38G7oqCRmz6DLcbdrLDcnfzdAUQvktCVp92i/9+AAZXx/93g//+AgIC4jer93tz/" +
            "x4CAgFFjtfKwvvnK//+AAYHo/dbF8sT//4BjedL6ycb/yoCAgBdbo/Kqu/fS//+AAcj2/+r/gICAgIBtsvH/5/X//4CAgCyCyf3NwP//gICAAYTv+9vR/6WAgIBeiOH72r7//4CAgBZk" +
            "rvW6of/HgICAAbb5/+jrgICAgIB8j/H/4+qAgICAgCNNtfvB0//NgICAAZ33/+zn//+AgIB5jev/4eP//4CAgC1jvPvD2f/ggICAAQH7/9X/gICAgIDLAfj//4CAgICAgIkBsf/g/4CA" +
            "gICA/Qn4+8/Q/8CAgICvDeDzwbn5xv//gEkRq92hs+yn/+qAAV/3/dS3//+AgIDvWvT609H//4CAgJtNw/i8w///gICAARjv+9rb/82AgIDJM9v/xLqAgICAgEUuvu/J2v/kgICAAb/7" +
            "//+AgICAgIDfpfn/1f+AgICAgI18+P//gICAgICAARD4//+AgICAgIC+JOb/7P+AgICAgJUB/4CAgICAgICAAeL/gICAgICAgID3wP+AgICAgICAgPCA/4CAgICAgICAAYb8//+AgICA" +
            "gIDVPvr//4CAgICAgDdd/4CAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAyhjV67q/3KDwr/9+Jrboqbjkrv+7gD0uituXsvCq/9iAAXDm+se/95///4CmbeT8" +
            "09f/roCAgCdNouistPWy//+AATTc9sbH+dz//4B8Sr/zt8H63f//gBhHgtuaqvO2//+AAbbh+dvw/+CAgICVluL82M3/q4CAgBxsqvK3wv7f//+AAVHm/MzL/8CAgIB7ZtH3vMT/6YCA" +
            "gBRfmfOkrf/LgICAAd74/9jVgICAgICor/b8683//4CAgC901//T1P//gICAAXns/dTW//+AgICNVNX8ycr/24CAgCpQoPCiuf/NgICAAQH/gICAgICAgID0Af+AgICAgICAgO4B/4CA" +
            "gICAgICA");
            private static readonly byte[] NewProbs = Convert.FromBase64String("////////////////////////////////////////////sPb////////////f8fz///////////n9/f////////////T8///////////q/v7///////////3///////////////b+////" +
            "///////v/f7///////////7//v////////////j+///////////7//7///////////////////////////3+///////////7/v7///////////7//v////////////79//7////////6" +
            "//7//v////////7/////////////////////////////////////////////////////////2f/////////////h/PH9///+/////+r68fr9//3+//////7////////////f/v7/////" +
            "/////+79/v7///////////j+///////////5/v////////////////////////////3////////////3/v////////////////////////////3+///////////8////////////////" +
            "//////////////7+///////////9//////////////////////////////79///////////6//////////////7/////////////////////////////////////////////////////" +
            "////uvv6///////////q+/T+//////////v78/3+//7///////3+///////////s/f7///////////v9/f7+//////////7+///////////+/v7///////////////////////////7/" +
            "///////////+/v////////////7////////////////////////////+////////////////////////////////////////////////////////////////////////////////////" +
            "////////////////////////////////////////////////////////////////////////////+P/////////////6/vz+//////////j++f3///////////39///////////2/f3/" +
            "//////////z++/7+//////////78///////////4/v3///////////3//v7///////////v+///////////1+/7///////////39/v////////////v9///////////8/f7/////////" +
            "///+//////////////z////////////5//7//////////////v/////////////9///////////6///////////////////////////////////////////+////////////////////" +
            "////////");
            private static readonly byte[] ModeProbs = Convert.FromBase64String("53gwWXNxeJhwmLNAfqp2LkZfr0WPUFVSSJtnODoKq9q9EQ2YchoRoyzDFQqteRhQwxo+LEBVkEcKJqvVkCIaqi43E4igIc5HPxQIcnLQDAniUSgLYLZUHRAkhrdZiWJlaqWUSLtkgp1v" +
            "IEtQQmanY0o+KOqAKTUJsvGNGghrSisakkmmMRedQSZpoDM0H3OAaE8MG9n/VxEHV0RHLHIzD7oXLykObra3FRHCQi0ZZsW9FxIWWFiTliouLcTNK2G3dVUmI7M9JzXIVxoVK+irOCIz" +
            "aHJmHV1NJxxVqzqlWmJAIhZ0zhciK6ZJazYgGjMBUSsfRBlqFkCrJOFyIhMVZoS8EEx8PhJOX1U5MjAzwWUjn9dvWS5vPJQfrNvkFRJvcHFNVbP/JnhyKCoBxPXRChltWCsdjKbVJSua" +
            "PT8em0MtRAHRZFAIK5oBMxpHjk5OEP+AIsWrKSgFZtO3BAHdMzIRqNHAFxlSih8kqxumJizlQ1c6qVJzGjuzPztatDumXUmaKCgVdI/RIievLw8QtyLfMS23LhEhtwZiDyC3OS4WGIAB" +
            "NhElQSBJcxyAF4DNKAMJczPAEgbfVyUJcztNQBUvaDcs2gk2NYLiQFpGzSgpFxo5NjlwuAUpJqbVHiIahZh0CiCGJxM13RpyIEn/HwlB6gIPAXZJSyAMM8D/oCszWB8jQ2ZVN7pVOBUX" +
            "bzvNLSXANyZGfElmASJifWIqWGhVda9SX1Q1WYBkcWUtS097LzOAUasBOREFR2Y5NSkxJiENeTlJGgFVKQpDik1uWi9ycxUCCmb/phcGZR0QClWAZcQaORIKZmbVIhQrdRQPJKOARAEa" +
            "Zj1HJSI1H/PARTxHJkl3HN4lRC2AIgEvC/WrPhETRpJVNz5GJSslmmSjVaABPwlciBxAIMlVSw8JCUD/uHcQVgYcBUD/GfgBOAgRhIn/N3SAOg8UUoc5GnkopDIfiZqFGSPaM2csg4N7" +
            "HwaeVihAh5TgLbeAFhoRg/CaDgHRLRAVW0DeBwHFOBUnmzyKF2bVUwwNNsD/RC8cVRpVVYCAIJKrEgsHP5CrBAT2IxsKkq6rDBqAvlAjY7RQfjYtVX4vV7AzKRQgZUuAi3aSdIBVOCkP" +
            "sOxVJQk+Rx4Rd3b/ERKKZSY8ijdGKxqOkiQTHqv/YRsUii09PtsBUbxAICkUdZeOFBWjcBMMPcOAMAQY");
            private static readonly byte[] DcSteps = Convert.FromBase64String("BAUGBwgJCgoLDA0ODxARERITFBQVFRYWFxcYGRkaGxwdHh8gISIjJCUlJicoKSorLC0uLi8wMTIzNDU2Nzg5Ojs8PT4/QEFCQ0RFRkdISUpLTExNTk9QUVJTVFVWV1hZW11fYGJkZWZo" +
            "amxucHJ0dnp8foCChIaIioyPkZSXmp0=");
            private static readonly byte[] AcSteps = Convert.FromBase64String("BAAFAAYABwAIAAkACgALAAwADQAOAA8AEAARABIAEwAUABUAFgAXABgAGQAaABsAHAAdAB4AHwAgACEAIgAjACQAJQAmACcAKAApACoAKwAsAC0ALgAvADAAMQAyADMANAA1ADYANwA4" +
            "ADkAOgA8AD4AQABCAEQARgBIAEoATABOAFAAUgBUAFYAWABaAFwAXgBgAGIAZABmAGgAagBsAG4AcAByAHQAdwB6AH0AgACDAIYAiQCMAI8AkgCVAJgAmwCeAKEApACnAKoArQCxALUA" +
            "uQC9AMEAxQDJAM0A0QDVANkA3QDhAOUA6gDvAPUA+QD+AAMBCAENARIBFwEcAQ==");   // 16 bits each
            private static readonly byte[] Bands = { 0, 1, 2, 3, 6, 4, 5, 6, 6, 6, 6, 6, 6, 6, 6, 7, 0 };
            private static readonly byte[] Zigzag = { 0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15 };
            private static readonly byte[][] Large =
            {
                new byte[] { 173, 148, 140 }, new byte[] { 176, 155, 140, 135 }, new byte[] { 180, 157, 141, 134, 130 },
                new byte[] { 254, 254, 243, 230, 196, 177, 153, 140, 133, 130, 129 }
            };
            private const int DC = 0, TM = 1, V = 2, H = 3, RD = 4, VR = 5, LD = 6, VL = 7, HD = 8, HU = 9;
            private static readonly sbyte[] ModeTree = { -DC, 1, -TM, 2, -V, 3, 4, 6, -H, 5, -RD, -VR, -LD, 7, -VL, 8, -HD, -HU };

            private readonly byte[] _d;
            private readonly int _at, _end;
            private readonly byte[] _probs = (byte[])FirstProbs.Clone();
            private int _w, _h, _mbW, _mbH, _ys, _cs;   // strides with a border of one on the left, one above, and four to the right
            private byte[] _y, _u, _v;
            private readonly short[] _c = new short[25 * 16];

            public Lossy(byte[] d, int at, int end) { _d = d; _at = at; _end = end; }

            private static int Clip(int v, int most) { return v < 0 ? 0 : v > most ? most : v; }
            private static byte Byte(int v) { return (byte)((v & ~255) == 0 ? v : v < 0 ? 0 : 255); }
            private static int Dc(int q) { return DcSteps[Clip(q, 127)]; }
            private static int Ac(int q) { q = Clip(q, 127) * 2; return AcSteps[q] | AcSteps[q + 1] << 8; }

            public WebP Whole()
            {
                byte[] d = _d;
                int at = _at;
                if (_end - at < 10) throw Bad("short");
                int tag = U24(d, at), first = tag >> 5;
                if ((tag & 1) != 0 || (tag >> 1 & 7) > 3) throw Bad("not a whole frame");
                if (d[at + 3] != 0x9d || d[at + 4] != 1 || d[at + 5] != 0x2a) throw Bad("frame mark");
                _w = (d[at + 6] | d[at + 7] << 8) & 0x3fff;
                _h = (d[at + 8] | d[at + 9] << 8) & 0x3fff;
                CheckSize(_w, _h);
                at += 10;
                if (first > _end - at) throw Bad("first part");
                Bools b = new Bools(d, at, at + first);
                at += first;
                _mbW = _w + 15 >> 4;
                _mbH = _h + 15 >> 4;

                b.Take(2);   // colour space, clamping: nothing changes here
                bool segments = b.Take(1) != 0, map = false, absolute = false;
                int[] quant = new int[4], strength = new int[4], pick = { 255, 255, 255 };
                if (segments)
                {
                    map = b.Take(1) != 0;
                    if (b.Take(1) != 0)
                    {
                        absolute = b.Take(1) != 0;
                        for (int i = 0; i < 4; i++) quant[i] = b.Maybe(7);
                        for (int i = 0; i < 4; i++) strength[i] = b.Maybe(6);
                    }
                    if (map) for (int i = 0; i < 3; i++) pick[i] = b.Take(1) != 0 ? b.Take(8) : 255;
                }
                bool simple = b.Take(1) != 0;
                int level = b.Take(6), sharp = b.Take(3), forIntra = 0, forFour = 0;
                bool deltas = b.Take(1) != 0;
                if (deltas && b.Take(1) != 0)
                    for (int i = 0; i < 8; i++)
                    {
                        if (b.Take(1) == 0) continue;
                        int v = b.Signed(6);
                        if (i == 0) forIntra = v; else if (i == 4) forFour = v;
                    }

                int parts = 1 << b.Take(2), table = at;
                at += 3 * (parts - 1);
                if (at > _end) throw Bad("parts");
                Bools[] tokens = new Bools[parts];
                for (int i = 0; i < parts; i++)
                {
                    int size = i == parts - 1 ? _end - at : Math.Min(U24(d, table + 3 * i), _end - at);
                    tokens[i] = new Bools(d, at, at + size);
                    at += size;
                }

                int q0 = b.Take(7), dy1 = b.Maybe(4), dy2 = b.Maybe(4), ay2 = b.Maybe(4), duv = b.Maybe(4), auv = b.Maybe(4);
                int[][] steps = new int[4][];
                for (int i = 0; i < 4; i++)
                {
                    int q = segments ? quant[i] + (absolute ? 0 : q0) : q0;
                    steps[i] = new[] { Dc(q + dy1), Ac(q), Dc(q + dy2) * 2, Math.Max(8, Ac(q + ay2) * 101581 >> 16), Dc(Math.Min(q + duv, 117)), Ac(q + auv) };
                }
                b.Take(1);
                for (int i = 0; i < _probs.Length; i++) if (b.Bit(NewProbs[i]) != 0) _probs[i] = (byte)b.Take(8);
                bool skips = b.Take(1) != 0;
                int skipProb = skips ? b.Take(8) : 0;

                _ys = _mbW * 16 + 5;
                _cs = _mbW * 8 + 1;
                _y = Plane(_ys, _mbH * 16 + 1);
                _u = Plane(_cs, _mbH * 8 + 1);
                _v = Plane(_cs, _mbH * 8 + 1);

                byte[] above = new byte[_mbW * 4], left = new byte[4], modes = new byte[16];
                byte[] nzAbove = new byte[_mbW * 9], nzLeft = new byte[9];
                byte[] edge = new byte[_mbW * _mbH];   // segment, four-by-four and "has anything inside", for the smoothing afterwards
                for (int my = 0; my < _mbH; my++)
                {
                    Bools t = tokens[my & parts - 1];
                    Array.Clear(left, 0, 4);
                    Array.Clear(nzLeft, 0, 9);
                    for (int mx = 0; mx < _mbW; mx++)
                    {
                        int segment = !map ? 0 : b.Bit(pick[0]) == 0 ? b.Bit(pick[1]) : 2 + b.Bit(pick[2]);
                        bool skip = skips && b.Bit(skipProb) != 0;
                        bool four = b.Bit(145) == 0;
                        int whole = DC;
                        if (!four)
                        {
                            whole = b.Bit(156) != 0 ? (b.Bit(128) != 0 ? TM : H) : (b.Bit(163) != 0 ? V : DC);
                            for (int i = 0; i < 4; i++) above[mx * 4 + i] = left[i] = (byte)whole;
                        }
                        else
                            for (int y = 0; y < 4; y++)
                            {
                                int m = left[y];
                                for (int x = 0; x < 4; x++)
                                {
                                    int row = (above[mx * 4 + x] * 10 + m) * 9, i = ModeTree[b.Bit(ModeProbs[row])];
                                    while (i > 0) i = ModeTree[2 * i + b.Bit(ModeProbs[row + i])];
                                    m = -i;
                                    above[mx * 4 + x] = modes[y * 4 + x] = (byte)m;
                                }
                                left[y] = (byte)m;
                            }
                        int colour = b.Bit(142) == 0 ? DC : b.Bit(114) == 0 ? V : b.Bit(183) != 0 ? TM : H;

                        bool any = false;
                        Array.Clear(_c, 0, _c.Length);
                        if (!skip) any = Residuals(t, four, steps[segment], nzAbove, mx * 9, nzLeft);
                        else
                        {
                            for (int i = 0; i < 8; i++) nzAbove[mx * 9 + i] = nzLeft[i] = 0;
                            if (!four) nzAbove[mx * 9 + 8] = nzLeft[8] = 0;
                        }
                        Rebuild(mx, my, four, whole, modes, colour);
                        edge[my * _mbW + mx] = (byte)(segment | (four ? 4 : 0) | (four || any ? 8 : 0));
                    }
                }
                if (level > 0) Smooth(edge, simple, level, sharp, segments, absolute, strength, deltas ? forIntra : 0, deltas ? forFour : 0);
                return Colours();
            }

            // everything above the picture is 127, everything to its left 129
            private static byte[] Plane(int stride, int rows)
            {
                byte[] p = new byte[stride * rows];
                for (int i = 0; i < stride; i++) p[i] = 127;
                for (int y = 1; y < rows; y++) p[y * stride] = 129;
                return p;
            }

            // ---- coefficients ----

            private bool Residuals(Bools t, bool four, int[] step, byte[] above, int ab, byte[] left)
            {
                bool any = false;
                int type = 3, first = 0;
                if (!four)
                {
                    int n = Coefficients(t, 1, above[ab + 8] + left[8], step[2], step[3], 0, 384);
                    above[ab + 8] = left[8] = (byte)(n > 0 ? 1 : 0);
                    if (n > 0) Spread();
                    type = 0;
                    first = 1;
                }
                for (int k = 0; k < 24; k++)
                {
                    int x, y;
                    if (k < 16) { x = k & 3; y = k >> 2; } else { x = 4 + (k - 16 >> 2) * 2 + (k & 1); y = 4 + (k - 16 >> 2) * 2 + (k >> 1 & 1); }
                    int n = k < 16 ? Coefficients(t, type, above[ab + x] + left[y], step[0], step[1], first, k * 16)
                                   : Coefficients(t, 2, above[ab + x] + left[y], step[4], step[5], 0, k * 16);
                    above[ab + x] = left[y] = (byte)(n > (k < 16 ? first : 0) ? 1 : 0);
                    if (n > 1 || _c[k * 16] != 0) any = true;
                }
                return any;
            }

            private int Coefficients(Bools t, int type, int context, int dc, int ac, int n, int o)
            {
                byte[] all = _probs;
                int p = (type * 8 + Bands[n]) * 33 + context * 11;
                for (; n < 16; n++)
                {
                    if (t.Bit(all[p]) == 0) return n;
                    while (t.Bit(all[p + 1]) == 0)
                    {
                        if (++n == 16) return 16;
                        p = (type * 8 + Bands[n]) * 33;
                    }
                    int next = (type * 8 + Bands[n + 1]) * 33, v;
                    if (t.Bit(all[p + 2]) == 0) { v = 1; next += 11; }
                    else { v = Value(t, all, p); next += 22; }
                    if (t.Bit(128) != 0) v = -v;
                    _c[o + Zigzag[n]] = (short)(v * (n > 0 ? ac : dc));
                    p = next;
                }
                return 16;
            }

            private static int Value(Bools t, byte[] all, int p)
            {
                if (t.Bit(all[p + 3]) == 0) return t.Bit(all[p + 4]) == 0 ? 2 : 3 + t.Bit(all[p + 5]);
                if (t.Bit(all[p + 6]) == 0)
                {
                    if (t.Bit(all[p + 7]) == 0) return 5 + t.Bit(159);
                    int s = 7 + 2 * t.Bit(165);
                    return s + t.Bit(145);
                }
                int one = t.Bit(all[p + 8]), group = 2 * one + t.Bit(all[p + 9 + one]), v = 0;
                foreach (byte prob in Large[group]) v = v + v + t.Bit(prob);
                return v + 3 + (8 << group);
            }

            // the second-order block: the first coefficient of the sixteen
            private void Spread()
            {
                short[] c = _c;
                int[] m = new int[16];
                for (int i = 0; i < 4; i++)
                {
                    int a0 = c[384 + i] + c[396 + i], a1 = c[388 + i] + c[392 + i], a2 = c[388 + i] - c[392 + i], a3 = c[384 + i] - c[396 + i];
                    m[i] = a0 + a1; m[8 + i] = a0 - a1; m[4 + i] = a3 + a2; m[12 + i] = a3 - a2;
                }
                for (int i = 0; i < 4; i++)
                {
                    int dc = m[i * 4] + 3, a0 = dc + m[i * 4 + 3], a1 = m[i * 4 + 1] + m[i * 4 + 2], a2 = m[i * 4 + 1] - m[i * 4 + 2], a3 = dc - m[i * 4 + 3], o = i * 64;
                    c[o] = (short)(a0 + a1 >> 3); c[o + 16] = (short)(a3 + a2 >> 3); c[o + 32] = (short)(a0 - a1 >> 3); c[o + 48] = (short)(a3 - a2 >> 3);
                }
            }

            // ---- prediction and the difference on top ----

            private void Rebuild(int mx, int my, bool four, int whole, byte[] modes, int colour)
            {
                int o = (my * 16 + 1) * _ys + mx * 16 + 1;
                if (four)
                {
                    // the four pixels up and to the right: from the row above the whole block, also for its lower rows
                    int[] right = new int[4];
                    int up = o - _ys + 16;
                    for (int i = 0; i < 4; i++) right[i] = my == 0 ? 127 : _y[mx == _mbW - 1 ? up - 1 : up + i];
                    for (int k = 0; k < 16; k++)
                    {
                        int at = o + (k >> 2) * 4 * _ys + (k & 3) * 4;
                        Small(at, modes[k], (k & 3) == 3 ? right : null);
                        Lift(_y, at, _ys, k * 16);
                    }
                }
                else
                {
                    Square(_y, o, _ys, 16, whole, mx, my);
                    for (int k = 0; k < 16; k++) Lift(_y, o + (k >> 2) * 4 * _ys + (k & 3) * 4, _ys, k * 16);
                }
                int co = (my * 8 + 1) * _cs + mx * 8 + 1;
                for (int plane = 0; plane < 2; plane++)
                {
                    byte[] p = plane == 0 ? _u : _v;
                    Square(p, co, _cs, 8, colour, mx, my);
                    for (int k = 0; k < 4; k++) Lift(p, co + (k >> 1) * 4 * _cs + (k & 1) * 4, _cs, (16 + plane * 4 + k) * 16);
                }
            }

            private static void Square(byte[] p, int o, int s, int n, int mode, int mx, int my)
            {
                if (mode == DC)
                {
                    int sum = 0, count = 0;
                    if (my > 0) { for (int i = 0; i < n; i++) sum += p[o - s + i]; count += n; }
                    if (mx > 0) { for (int i = 0; i < n; i++) sum += p[o + i * s - 1]; count += n; }
                    byte v = count == 0 ? (byte)128 : (byte)((sum + count / 2) / count);
                    for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) p[o + y * s + x] = v;
                    return;
                }
                // the corner: 127 along the top edge, 129 along the left one
                int corner = my > 0 && mx == 0 ? 129 : p[o - s - 1];
                for (int y = 0; y < n; y++)
                {
                    int l = p[o + y * s - 1];
                    for (int x = 0; x < n; x++)
                        p[o + y * s + x] = mode == V ? p[o - s + x] : mode == H ? (byte)l : Byte(l + p[o - s + x] - corner);
                }
            }

            private void Small(int o, int mode, int[] right)
            {
                byte[] p = _y;
                int s = _ys;
                int X = p[o - s - 1], A = p[o - s], B = p[o - s + 1], C = p[o - s + 2], D = p[o - s + 3];
                int E = right == null ? p[o - s + 4] : right[0], F = right == null ? p[o - s + 5] : right[1], G = right == null ? p[o - s + 6] : right[2], K8 = right == null ? p[o - s + 7] : right[3];
                int I = p[o - 1], J = p[o + s - 1], K = p[o + 2 * s - 1], L = p[o + 3 * s - 1];
                int r1 = o + s, r2 = r1 + s, r3 = r2 + s;
                switch (mode)
                {
                    case DC:
                        byte v = (byte)(A + B + C + D + I + J + K + L + 4 >> 3);
                        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) p[o + y * s + x] = v;
                        break;
                    case TM:
                        for (int y = 0; y < 4; y++) { int l = p[o + y * s - 1] - X; for (int x = 0; x < 4; x++) p[o + y * s + x] = Byte(l + p[o - s + x]); }
                        break;
                    case V:
                        byte v0 = T(X, A, B), v1 = T(A, B, C), v2 = T(B, C, D), v3 = T(C, D, E);
                        for (int y = o; y <= r3; y += s) { p[y] = v0; p[y + 1] = v1; p[y + 2] = v2; p[y + 3] = v3; }
                        break;
                    case H:
                        byte h0 = T(X, I, J), h1 = T(I, J, K), h2 = T(J, K, L), h3 = T(K, L, L);
                        for (int x = 0; x < 4; x++) { p[o + x] = h0; p[r1 + x] = h1; p[r2 + x] = h2; p[r3 + x] = h3; }
                        break;
                    case RD:
                        p[r3] = T(J, K, L); p[r3 + 1] = p[r2] = T(I, J, K); p[r3 + 2] = p[r2 + 1] = p[r1] = T(X, I, J);
                        p[r3 + 3] = p[r2 + 2] = p[r1 + 1] = p[o] = T(A, X, I); p[r2 + 3] = p[r1 + 2] = p[o + 1] = T(B, A, X);
                        p[r1 + 3] = p[o + 2] = T(C, B, A); p[o + 3] = T(D, C, B);
                        break;
                    case LD:
                        p[o] = T(A, B, C); p[o + 1] = p[r1] = T(B, C, D); p[o + 2] = p[r1 + 1] = p[r2] = T(C, D, E);
                        p[o + 3] = p[r1 + 2] = p[r2 + 1] = p[r3] = T(D, E, F); p[r1 + 3] = p[r2 + 2] = p[r3 + 1] = T(E, F, G);
                        p[r2 + 3] = p[r3 + 2] = T(F, G, K8); p[r3 + 3] = T(G, K8, K8);
                        break;
                    case VR:
                        p[o] = p[r2 + 1] = W(X, A); p[o + 1] = p[r2 + 2] = W(A, B); p[o + 2] = p[r2 + 3] = W(B, C); p[o + 3] = W(C, D);
                        p[r3] = T(K, J, I); p[r2] = T(J, I, X); p[r1] = p[r3 + 1] = T(I, X, A); p[r1 + 1] = p[r3 + 2] = T(X, A, B);
                        p[r1 + 2] = p[r3 + 3] = T(A, B, C); p[r1 + 3] = T(B, C, D);
                        break;
                    case VL:
                        p[o] = W(A, B); p[o + 1] = p[r2] = W(B, C); p[o + 2] = p[r2 + 1] = W(C, D); p[o + 3] = p[r2 + 2] = W(D, E);
                        p[r1] = T(A, B, C); p[r1 + 1] = p[r3] = T(B, C, D); p[r1 + 2] = p[r3 + 1] = T(C, D, E); p[r1 + 3] = p[r3 + 2] = T(D, E, F);
                        p[r2 + 3] = T(E, F, G); p[r3 + 3] = T(F, G, K8);
                        break;
                    case HD:
                        p[o] = p[r1 + 2] = W(I, X); p[r1] = p[r2 + 2] = W(J, I); p[r2] = p[r3 + 2] = W(K, J); p[r3] = W(L, K);
                        p[o + 3] = T(A, B, C); p[o + 2] = T(X, A, B); p[o + 1] = p[r1 + 3] = T(I, X, A); p[r1 + 1] = p[r2 + 3] = T(J, I, X);
                        p[r2 + 1] = p[r3 + 3] = T(K, J, I); p[r3 + 1] = T(L, K, J);
                        break;
                    default:   // HU
                        p[o] = W(I, J); p[o + 2] = p[r1] = W(J, K); p[r1 + 2] = p[r2] = W(K, L); p[o + 1] = T(I, J, K);
                        p[o + 3] = p[r1 + 1] = T(J, K, L); p[r1 + 3] = p[r2 + 1] = T(K, L, L);
                        p[r2 + 3] = p[r2 + 2] = p[r3] = p[r3 + 1] = p[r3 + 2] = p[r3 + 3] = (byte)L;
                        break;
                }
            }

            private static byte T(int a, int b, int c) { return (byte)(a + 2 * b + c + 2 >> 2); }
            private static byte W(int a, int b) { return (byte)(a + b + 1 >> 1); }
            private static int M1(int a) { return (a * 20091 >> 16) + a; }
            private static int M2(int a) { return a * 35468 >> 16; }

            private readonly int[] _m = new int[16];

            private void Lift(byte[] p, int o, int s, int from)
            {
                short[] c = _c;
                bool some = false;
                for (int i = 0; i < 16; i++) if (c[from + i] != 0) { some = true; break; }
                if (!some) return;
                int[] m = _m;
                for (int i = 0; i < 4; i++)
                {
                    int f = from + i, a = c[f] + c[f + 8], b = c[f] - c[f + 8], x = M2(c[f + 4]) - M1(c[f + 12]), y = M1(c[f + 4]) + M2(c[f + 12]);
                    m[i * 4] = a + y; m[i * 4 + 1] = b + x; m[i * 4 + 2] = b - x; m[i * 4 + 3] = a - y;
                }
                for (int i = 0; i < 4; i++, o += s)
                {
                    int dc = m[i] + 4, a = dc + m[8 + i], b = dc - m[8 + i], x = M2(m[4 + i]) - M1(m[12 + i]), y = M1(m[4 + i]) + M2(m[12 + i]);
                    p[o] = Byte(p[o] + (a + y >> 3)); p[o + 1] = Byte(p[o + 1] + (b + x >> 3)); p[o + 2] = Byte(p[o + 2] + (b - x >> 3)); p[o + 3] = Byte(p[o + 3] + (a - y >> 3));
                }
            }

            // ---- smoothing between blocks ----

            private void Smooth(byte[] edge, bool simple, int level, int sharp, bool segments, bool absolute, int[] strength, int forIntra, int forFour)
            {
                int[] limits = new int[8], insides = new int[8], ripples = new int[8];
                for (int k = 0; k < 8; k++)
                {
                    int l = segments ? strength[k & 3] + (absolute ? 0 : level) : level;
                    l = Clip(l + forIntra + (k > 3 ? forFour : 0), 63);
                    if (l == 0) continue;
                    int inside = l;
                    if (sharp > 0) { inside >>= sharp > 4 ? 2 : 1; if (inside > 9 - sharp) inside = 9 - sharp; }
                    insides[k] = Math.Max(1, inside);
                    limits[k] = 2 * l + insides[k];
                    ripples[k] = l >= 40 ? 2 : l >= 15 ? 1 : 0;
                }
                for (int my = 0; my < _mbH; my++)
                    for (int mx = 0; mx < _mbW; mx++)
                    {
                        int e = edge[my * _mbW + mx], limit = limits[e & 7], inside = insides[e & 7], ripple = ripples[e & 7];
                        if (limit == 0) continue;
                        bool within = (e & 8) != 0;
                        int o = (my * 16 + 1) * _ys + mx * 16 + 1, co = (my * 8 + 1) * _cs + mx * 8 + 1;
                        if (simple)
                        {
                            if (mx > 0) Plain(_y, o, 1, _ys, limit + 4);
                            if (within) for (int k = 4; k < 16; k += 4) Plain(_y, o + k, 1, _ys, limit);
                            if (my > 0) Plain(_y, o, _ys, 1, limit + 4);
                            if (within) for (int k = 4; k < 16; k += 4) Plain(_y, o + k * _ys, _ys, 1, limit);
                            continue;
                        }
                        if (mx > 0) { Wide(_y, o, 1, _ys, 16, limit + 4, inside, ripple, true); Wide(_u, co, 1, _cs, 8, limit + 4, inside, ripple, true); Wide(_v, co, 1, _cs, 8, limit + 4, inside, ripple, true); }
                        if (within)
                        {
                            for (int k = 4; k < 16; k += 4) Wide(_y, o + k, 1, _ys, 16, limit, inside, ripple, false);
                            Wide(_u, co + 4, 1, _cs, 8, limit, inside, ripple, false); Wide(_v, co + 4, 1, _cs, 8, limit, inside, ripple, false);
                        }
                        if (my > 0) { Wide(_y, o, _ys, 1, 16, limit + 4, inside, ripple, true); Wide(_u, co, _cs, 1, 8, limit + 4, inside, ripple, true); Wide(_v, co, _cs, 1, 8, limit + 4, inside, ripple, true); }
                        if (within)
                        {
                            for (int k = 4; k < 16; k += 4) Wide(_y, o + k * _ys, _ys, 1, 16, limit, inside, ripple, false);
                            Wide(_u, co + 4 * _cs, _cs, 1, 8, limit, inside, ripple, false); Wide(_v, co + 4 * _cs, _cs, 1, 8, limit, inside, ripple, false);
                        }
                    }
            }

            private static int Signed8(int v) { return v < -128 ? -128 : v > 127 ? 127 : v; }
            private static int Signed5(int v) { return v < -16 ? -16 : v > 15 ? 15 : v; }

            private static void Two(byte[] p, int o, int s)
            {
                int p1 = p[o - 2 * s], p0 = p[o - s], q0 = p[o], q1 = p[o + s], a = 3 * (q0 - p0) + Signed8(p1 - q1);
                p[o - s] = Byte(p0 + Signed5(a + 3 >> 3));
                p[o] = Byte(q0 - Signed5(a + 4 >> 3));
            }

            private static void Plain(byte[] p, int o, int s, int along, int limit)
            {
                int most = 2 * limit + 1;
                for (int i = 0; i < 16; i++, o += along)
                    if (4 * Math.Abs(p[o - s] - p[o]) + Math.Abs(p[o - 2 * s] - p[o + s]) <= most) Two(p, o, s);
            }

            private static void Wide(byte[] p, int o, int s, int along, int n, int limit, int inside, int ripple, bool outer)
            {
                int most = 2 * limit + 1;
                for (int i = 0; i < n; i++, o += along)
                {
                    int p3 = p[o - 4 * s], p2 = p[o - 3 * s], p1 = p[o - 2 * s], p0 = p[o - s], q0 = p[o], q1 = p[o + s], q2 = p[o + 2 * s], q3 = p[o + 3 * s];
                    if (4 * Math.Abs(p0 - q0) + Math.Abs(p1 - q1) > most) continue;
                    if (Math.Abs(p3 - p2) > inside || Math.Abs(p2 - p1) > inside || Math.Abs(p1 - p0) > inside || Math.Abs(q3 - q2) > inside || Math.Abs(q2 - q1) > inside || Math.Abs(q1 - q0) > inside) continue;
                    if (Math.Abs(p1 - p0) > ripple || Math.Abs(q1 - q0) > ripple) { Two(p, o, s); continue; }
                    if (outer)
                    {
                        int a = Signed8(3 * (q0 - p0) + Signed8(p1 - q1)), a1 = 27 * a + 63 >> 7, a2 = 18 * a + 63 >> 7, a3 = 9 * a + 63 >> 7;
                        p[o - 3 * s] = Byte(p2 + a3); p[o - 2 * s] = Byte(p1 + a2); p[o - s] = Byte(p0 + a1);
                        p[o] = Byte(q0 - a1); p[o + s] = Byte(q1 - a2); p[o + 2 * s] = Byte(q2 - a3);
                    }
                    else
                    {
                        int a = 3 * (q0 - p0), a1 = Signed5(a + 4 >> 3), a2 = Signed5(a + 3 >> 3), a3 = a1 + 1 >> 1;
                        p[o - 2 * s] = Byte(p1 + a3); p[o - s] = Byte(p0 + a2); p[o] = Byte(q0 - a1); p[o + s] = Byte(q1 - a3);
                    }
                }
            }

            // ---- to colours, the colour planes stretched softly to full size ----

            private static byte Tone(int v) { return (byte)((v & ~16383) == 0 ? v >> 6 : v < 0 ? 0 : 255); }

            private WebP Colours()
            {
                byte[] o = new byte[_w * _h * 4];
                int cw = _w + 1 >> 1, ch = _h + 1 >> 1;
                for (int y = 0, j = 0; y < _h; y++)
                {
                    int near = y >> 1, far = Clip((y & 1) != 0 ? near + 1 : near - 1, ch - 1);
                    int n = (near + 1) * _cs + 1, f = (far + 1) * _cs + 1, l = (y + 1) * _ys + 1;
                    for (int x = 0; x < _w; x++, j += 4)
                    {
                        int a = x >> 1, b = Clip((x & 1) != 0 ? a + 1 : a - 1, cw - 1);
                        int u = 9 * _u[n + a] + 3 * _u[n + b] + 3 * _u[f + a] + _u[f + b] + 8 >> 4;
                        int v = 9 * _v[n + a] + 3 * _v[n + b] + 3 * _v[f + a] + _v[f + b] + 8 >> 4;
                        int light = _y[l + x] * 19077 >> 8;
                        o[j] = Tone(light + (u * 33050 >> 8) - 17685);
                        o[j + 1] = Tone(light - (u * 6419 >> 8) - (v * 13320 >> 8) + 8708);
                        o[j + 2] = Tone(light + (v * 26149 >> 8) - 14234);
                        o[j + 3] = 255;
                    }
                }
                return new WebP { Width = _w, Height = _h, Pixels = o };
            }
        }
    }
}

using System;
using System.Threading.Tasks;

namespace Camara
{
    /// <summary>One picture as the camera gives it before any compression: brightness, and colour at half the size (NV12), with no padding.</summary>
    public sealed class Quadro
    {
        public int W, H;
        public byte[] Y, UV;
        public Quadro(int w, int h) { W = w; H = h; Y = new byte[w * h]; UV = new byte[w * h / 2]; }
    }

    /// <summary>
    /// Several pictures of the same thing made into one with less noise: each is lined up with the sharpest, in tiles, and averaged only
    /// where it shows the same (what moved keeps the sharpest picture alone, so nothing is seen twice). No UWP in here: tests/Camara.Tests.
    /// </summary>
    public static class Juntar
    {
        // one core is left for the picture on the screen and for the moment before the next photograph
        private static readonly ParallelOptions Quase = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        private const int Tile = 128, Cell = 8, Full = 16;   // sizes in pixels of the whole picture; Full: weight of a picture that agrees

        public static Quadro Merge(Quadro[] all, out string how) { int best; return Merge(all, out how, out best); }

        public static Quadro Merge(Quadro[] all, out string how, out int best)
        {
            best = 0; double top = -1;
            for (int i = 0; i < all.Length; i++) { double s = Sharpness(all[i]); if (s > top) { top = s; best = i; } }
            Quadro r = all[best];
            int w = r.W, h = r.H, cw = (w + Cell - 1) / Cell, ch = (h + Cell - 1) / Cell;
            byte[] r4 = Down(r.Y, w, h), r16 = Down(r4, w / 4, h / 4);
            ushort[] y = new ushort[w * h], uv = new ushort[w * h / 2];
            byte[] sum = new byte[cw * ch];
            for (int i = 0; i < y.Length; i++) y[i] = (ushort)(r.Y[i] * Full);
            for (int i = 0; i < uv.Length; i++) uv[i] = (ushort)(r.UV[i] * Full);
            for (int i = 0; i < sum.Length; i++) sum[i] = Full;
            System.Text.StringBuilder log = new System.Text.StringBuilder("base " + (best + 1));
            int used = 1;
            for (int k = 0; k < all.Length && used < 12; k++)   // twelve: what a byte of weights and 16 bits of sums hold
            {
                if (k == best) continue;
                Quadro q = all[k];
                if (q.W != w || q.H != h) continue;
                int gx, gy; bool lost;
                short[] move = Align(r, r4, r16, q, out gx, out gy, out lost);
                if (lost) { log.Append("; " + (k + 1) + ": mexeu demais, fora"); continue; }
                double agree = Add(r, q, move, y, uv, sum, cw, ch);
                log.Append("; " + (k + 1) + ": " + gx + "," + gy + " px, " + Math.Round(agree * 100) + "%");
                used++;
            }
            Quadro o = new Quadro(w, h);
            Parallel.For(0, h, Quase, row =>
            {
                int c = row / Cell * cw, at = row * w;
                for (int x = 0; x < w; x++) { int s = sum[c + x / Cell]; o.Y[at + x] = (byte)((y[at + x] + s / 2) / s); }
            });
            Parallel.For(0, h / 2, Quase, row =>
            {
                int c = row * 2 / Cell * cw, at = row * w;
                for (int x = 0; x < w; x++) { int s = sum[c + x / Cell]; o.UV[at + x] = (byte)((uv[at + x] + s / 2) / s); }
            });
            how = log.ToString();
            return o;
        }

        /// <summary>A quarter of the size each way, by averages.</summary>
        private static byte[] Down(byte[] s, int w, int h)
        {
            int dw = w / 4, dh = h / 4;
            byte[] d = new byte[dw * dh];
            Parallel.For(0, dh, Quase, y =>
            {
                for (int x = 0; x < dw; x++)
                {
                    int t = 8;
                    for (int j = 0; j < 4; j++) { int a = (y * 4 + j) * w + x * 4; t += s[a] + s[a + 1] + s[a + 2] + s[a + 3]; }
                    d[y * dw + x] = (byte)(t >> 4);
                }
            });
            return d;
        }

        // for each tile, how far the same thing is in q (x, y): the whole picture at a sixteenth, then the tiles at a quarter and at full size
        private static short[] Align(Quadro r, byte[] r4, byte[] r16, Quadro q, out int gx, out int gy, out bool lost)
        {
            int w = r.W, h = r.H, w4 = w / 4, h4 = h / 4, w16 = w4 / 4, h16 = h4 / 4;
            byte[] q4 = Down(q.Y, w, h), q16 = Down(q4, w4, h4);
            int bx = 0, by = 0; double low = double.MaxValue;
            lost = false;
            // up to 384 px: held in the hand, two seconds move the picture more than 128 (Mi 4, 22/12/2026)
            int R = Math.Min(24, Math.Min(w16, h16) / 5);
            if (R >= 2)
                for (int dy = -R; dy <= R; dy++)
                    for (int dx = -R; dx <= R; dx++)
                    {
                        double s = Sad(r16, q16, w16, h16, R, R, w16 - 2 * R, h16 - 2 * R, dx, dy, 2);
                        if (s < low) { low = s; bx = dx; by = dy; }
                    }
            gx = bx * 16; gy = by * 16;
            // the best place is the last one looked at: the true one is further away, and what is averaged would be another thing
            lost = R >= 2 && (Math.Abs(bx) == R || Math.Abs(by) == R);
            int tw = (w + Tile - 1) / Tile, th = (h + Tile - 1) / Tile, x0 = bx * 4, y0 = by * 4;
            short[] m = new short[tw * th * 2];
            Parallel.For(0, th, Quase, ty =>
            {
                for (int tx = 0; tx < tw; tx++)
                {
                    int sx = x0, sy = y0;
                    Search(r4, q4, w4, h4, tx * Tile / 4, ty * Tile / 4, Tile / 4, 5, 1, ref sx, ref sy);
                    sx *= 4; sy *= 4;
                    Search(r.Y, q.Y, w, h, tx * Tile, ty * Tile, Tile, 3, 4, ref sx, ref sy);
                    m[(ty * tw + tx) * 2] = (short)sx; m[(ty * tw + tx) * 2 + 1] = (short)sy;
                }
            });
            return m;
        }

        // the best place near (sx, sy); one that is hardly better than staying is noise, on a plain wall for example, and is not taken
        private static void Search(byte[] r, byte[] q, int w, int h, int x, int y, int size, int range, int step, ref int sx, ref int sy)
        {
            int tw = Math.Min(size, w - x), th = Math.Min(size, h - y), bx = sx, by = sy;
            double stay = Sad(r, q, w, h, x, y, tw, th, sx, sy, step), low = stay * 0.97;
            for (int dy = -range; dy <= range; dy++)
                for (int dx = -range; dx <= range; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    double s = Sad(r, q, w, h, x, y, tw, th, sx + dx, sy + dy, step);
                    if (s < low) { low = s; bx = sx + dx; by = sy + dy; }
                }
            sx = bx; sy = by;
        }

        // mean difference between a piece of r and the same piece of q moved by (dx, dy), over what is inside both
        private static double Sad(byte[] r, byte[] q, int w, int h, int x, int y, int tw, int th, int dx, int dy, int step)
        {
            int xa = Math.Max(x, -dx), xb = Math.Min(x + tw, w - dx), ya = Math.Max(y, -dy), yb = Math.Min(y + th, h - dy);
            if ((xb - xa) * 2 < tw || (yb - ya) * 2 < th) return double.MaxValue;
            long s = 0; int n = 0;
            for (int j = ya; j < yb; j += step)
            {
                int a = j * w + xa, b = (j + dy) * w + xa + dx;
                for (int i = xb - xa; i > 0; i--) { int d = r[a++] - q[b++]; s += d < 0 ? -d : d; }
                n += xb - xa;
            }
            return (double)s / n;
        }

        // adds q to the sums, cell by cell, by how much it agrees with r there; returns the share of the picture that was used
        private static double Add(Quadro r, Quadro q, short[] move, ushort[] sy, ushort[] suv, byte[] sum, int cw, int ch)
        {
            int w = r.W, h = r.H, tw = (w + Tile - 1) / Tile;
            const int Out = 10000;
            int[] diff = new int[cw * ch];   // mean difference of a cell, times 16
            Parallel.For(0, ch, Quase, cy =>
            {
                for (int cx = 0; cx < cw; cx++)
                {
                    int t = (cy * Cell / Tile * tw + cx * Cell / Tile) * 2, dx = move[t], dy = move[t + 1];
                    int x = cx * Cell, y = cy * Cell, x2 = Math.Min(w, x + Cell), y2 = Math.Min(h, y + Cell), s = 0;
                    if (x + dx < 0 || y + dy < 0 || x2 + dx > w - 1 || y2 + dy > h - 1) { diff[cy * cw + cx] = Out; continue; }
                    for (int j = y; j < y2; j++) for (int a = j * w + x, b = (j + dy) * w + x + dx, i = x; i < x2; i++) s += q.Y[b++] - r.Y[a++];
                    diff[cy * cw + cx] = s * 16 / ((x2 - x) * (y2 - y));
                }
            });
            // the light may have changed a little between the two: that much, the same everywhere, is not movement
            int shift = Median(diff, 0, false, Out), spread = Math.Max(16, Median(diff, shift, true, Out));
            byte[] wt = new byte[cw * ch];
            for (int i = 0; i < wt.Length; i++)
            {
                int d = diff[i] == Out ? Out : Math.Abs(diff[i] - shift);
                wt[i] = d <= 4 * spread ? (byte)Full : d >= 9 * spread ? (byte)0 : (byte)(Full * (9 * spread - d) / (5 * spread));
            }
            int add = shift >= 0 ? (shift + 8) / 16 : -((8 - shift) / 16);
            long used = 0; object gate = new object();
            Parallel.For(0, ch, Quase, cy =>
            {
                long mine = 0;
                for (int cx = 0; cx < cw; cx++)
                {
                    // the edge of what moved is left out too
                    int k = Full;
                    for (int j = Math.Max(0, cy - 1); j <= Math.Min(ch - 1, cy + 1); j++) for (int i = Math.Max(0, cx - 1); i <= Math.Min(cw - 1, cx + 1); i++) if (diff[j * cw + i] != Out || (i == cx && j == cy)) k = Math.Min(k, wt[j * cw + i]);
                    if (k == 0) continue;
                    mine += k;
                    sum[cy * cw + cx] += (byte)k;
                    int t = (cy * Cell / Tile * tw + cx * Cell / Tile) * 2, dx = move[t], dy = move[t + 1];
                    int x = cx * Cell, y = cy * Cell, x2 = Math.Min(w, x + Cell), y2 = Math.Min(h, y + Cell);
                    for (int j = y; j < y2; j++)
                        for (int a = j * w + x, b = (j + dy) * w + x + dx, i = x; i < x2; i++)
                        {
                            int v = q.Y[b++] - add;
                            sy[a++] += (ushort)((v < 0 ? 0 : v > 255 ? 255 : v) * k);
                        }
                    int ux = dx >> 1, uy = dy >> 1;   // the colour is at half the size: the nearest whole step
                    for (int j = y / 2; j < y2 / 2; j++)
                        for (int a = j * w + x, b = (j + uy) * w + x + ux * 2, i = x; i < x2; i++) suv[a++] += (ushort)(q.UV[b++] * k);
                }
                lock (gate) used += mine;
            });
            return (double)used / Full / wt.Length;
        }

        // the middle value of the differences, or of how far they are from "from"
        private static int Median(int[] v, int from, bool distance, int skip)
        {
            const int Half = 4096;
            int[] n = new int[2 * Half + 1]; int all = 0;
            foreach (int d in v) if (d != skip) { int k = distance ? Math.Abs(d - from) : d; n[Math.Max(-Half, Math.Min(Half, k)) + Half]++; all++; }
            return Middle(n, all, Half);
        }

        private static int Middle(int[] n, int all, int half)
        {
            for (int i = 0, c = 0; i < n.Length; i++) { c += n[i]; if (c * 2 >= all) return i - half; }
            return 0;
        }

        /// <summary>
        /// The fine texture that averaging took away, back from the sharpest picture: only where that picture has clearly more going on than on its
        /// quietest parts (cloth and leaves, not walls), so the noise the joining removed stays out.
        /// </summary>
        public static Quadro Texture(Quadro m, Quadro r, double amount = 0.7)
        {
            const int C = 16;
            int w = m.W, h = m.H, cw = (w + C - 1) / C, ch = (h + C - 1) / C;
            float[] rms = new float[cw * ch];
            Parallel.For(0, ch, Quase, cy =>
            {
                for (int cx = 0; cx < cw; cx++)
                {
                    int s = 0, n = 0;
                    for (int y = Math.Max(1, cy * C); y < Math.Min(h - 1, cy * C + C); y += 2)
                        for (int x = Math.Max(1, cx * C); x < Math.Min(w - 1, cx * C + C); x++) { int d = High(r.Y, y * w + x, w); s += d * d; n++; }
                    rms[cy * cw + cx] = n == 0 ? 0 : (float)Math.Sqrt((double)s / n);
                }
            });
            float[] by = (float[])rms.Clone(); Array.Sort(by);
            float quiet = Math.Max(4f, by[by.Length / 5]);   // sixteenths of a step: how lively the calm fifth of the picture is, which is its noise
            int[] k = new int[cw * ch];
            for (int i = 0; i < k.Length; i++) k[i] = (int)(256 * amount * Math.Max(0, Math.Min(1, (rms[i] / quiet - 1.8f) / 1.5f)));
            Quadro o = new Quadro(w, h);
            Array.Copy(m.UV, o.UV, m.UV.Length);
            Parallel.For(0, h, Quase, y =>
            {
                int at = y * w;
                if (y == 0 || y == h - 1) { Array.Copy(m.Y, at, o.Y, at, w); return; }
                // between the middles of the cells the amount goes over smoothly: no squares are seen
                int gy = Math.Max(0, y - C / 2), c0 = Math.Min(ch - 1, gy / C), c1 = y < C / 2 ? c0 : Math.Min(ch - 1, c0 + 1), fy = y < C / 2 ? 0 : gy % C;
                for (int x = 0; x < w; x++)
                {
                    int i = at + x, v = m.Y[i];
                    if (x > 0 && x < w - 1)
                    {
                        int gx = Math.Max(0, x - C / 2), d0 = Math.Min(cw - 1, gx / C), d1 = x < C / 2 ? d0 : Math.Min(cw - 1, d0 + 1), fx = x < C / 2 ? 0 : gx % C;
                        int t = ((k[c0 * cw + d0] * (C - fx) + k[c0 * cw + d1] * fx) * (C - fy) + (k[c1 * cw + d0] * (C - fx) + k[c1 * cw + d1] * fx) * fy) / (C * C);
                        if (t > 0) v += (r.Y[i] - v) * t / 256;   // the sharpest one alone counts more here: its noise does not show among the detail
                    }
                    o.Y[i] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                }
            });
            return o;
        }

        // how much a point differs from those around it, in sixteenths
        private static int High(byte[] s, int i, int w) { return 12 * s[i] - 2 * (s[i - 1] + s[i + 1] + s[i - w] + s[i + w]) - (s[i - w - 1] + s[i - w + 1] + s[i + w - 1] + s[i + w + 1]); }

        /// <summary>A little edge back, only where it is stronger than what is left of the noise.</summary>
        public static Quadro Sharpen(Quadro q, double amount)
        {
            int w = q.W, h = q.H, core = (int)Math.Ceiling(Noise(q) * 1.5), k = (int)(amount * 256);
            Quadro o = new Quadro(w, h);
            Array.Copy(q.UV, o.UV, q.UV.Length);
            byte[] s = q.Y;
            Parallel.For(0, h, Quase, y =>
            {
                int at = y * w;
                if (y < 2 || y >= h - 2) { Array.Copy(s, at, o.Y, at, w); return; }
                for (int x = 0; x < w; x++)
                {
                    int i = at + x, v = s[i];
                    if (x >= 2 && x < w - 2)
                    {
                        int soft = (4 * v + 2 * (s[i - 1] + s[i + 1] + s[i - w] + s[i + w]) + s[i - w - 1] + s[i - w + 1] + s[i + w - 1] + s[i + w + 1] + s[i - 2] + s[i + 2] + s[i - 2 * w] + s[i + 2 * w] + 10) / 20;
                        int d = v - soft;
                        d = d > core ? d - core : d < -core ? d + core : 0;
                        v += d * k / 256;
                    }
                    o.Y[i] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                }
            });
            return o;
        }

        /// <summary>How noisy the picture is (standard deviation, in steps of 255), after Immerkaer: what is left once edges are taken out.</summary>
        public static double Noise(Quadro q)
        {
            int w = q.W; byte[] s = q.Y; int[] n = new int[2048]; int all = 0;
            for (int y = 1; y < q.H - 1; y += 5)
                for (int x = 1; x < w - 1; x += 3)
                {
                    int i = y * w + x;
                    if (s[i] < 8 || s[i] > 247) continue;   // cut off at black or white: no noise is seen there
                    int d = Math.Abs(s[i - w - 1] + s[i - w + 1] + s[i + w - 1] + s[i + w + 1] - 2 * (s[i - w] + s[i + w] + s[i - 1] + s[i + 1]) + 4 * s[i]);
                    n[Math.Min(2047, d)]++; all++;
                }
            if (all == 0) return 0;
            return Middle(n, all, 0) * 1.4826 / 6;   // the middle one, not the mean: edges do not count as noise
        }

        /// <summary>Strength of the fine detail, to choose the sharpest of a few pictures of the same thing.</summary>
        public static double Sharpness(Quadro q)
        {
            long s = 0; int n = 0, w = q.W;
            for (int y = 2; y < q.H - 2; y += 4)
                for (int x = 2; x < w - 2; x += 2) { int i = y * w + x, a = q.Y[i + 2] - q.Y[i - 2], b = q.Y[i + 2 * w] - q.Y[i - 2 * w]; s += a * a + b * b; n++; }
            return n == 0 ? 0 : (double)s / n;
        }

        /// <summary>Does the brightness go from 0 to 255, or from 16 to 235 as in video?</summary>
        public static bool FullRange(Quadro q)
        {
            int n = 0, all = 0;
            for (int i = 0; i < q.Y.Length; i += 7) { all++; if (q.Y[i] < 13 || q.Y[i] > 239) n++; }
            return n * 2000L > all;
        }

        /// <summary>To the colours of a screen (BGRA, 8 bits each).</summary>
        public static byte[] ToBgra(Quadro q, bool full)
        {
            int w = q.W; byte[] o = new byte[w * q.H * 4];
            int ky = full ? 65536 : 76309, off = full ? 0 : 16;
            double c = full ? 1 : 255.0 / 224;
            int rv = (int)(1.402 * c * 65536), gu = (int)(0.344136 * c * 65536), gv = (int)(0.714136 * c * 65536), bu = (int)(1.772 * c * 65536);
            Parallel.For(0, q.H, Quase, y =>
            {
                int a = y * w, p = a * 4, uvAt = Math.Min(y / 2, q.H / 2 - 1) * w;
                for (int x = 0; x < w; x++, p += 4)
                {
                    int l = (q.Y[a + x] - off) * ky + 32768, u = q.UV[uvAt + (x & ~1)] - 128, v = q.UV[uvAt + (x | 1)] - 128;
                    int b = (l + bu * u) >> 16, g = (l - gu * u - gv * v) >> 16, r = (l + rv * v) >> 16;
                    o[p] = (byte)(b < 0 ? 0 : b > 255 ? 255 : b); o[p + 1] = (byte)(g < 0 ? 0 : g > 255 ? 255 : g); o[p + 2] = (byte)(r < 0 ? 0 : r > 255 ? 255 : r); o[p + 3] = 255;
                }
            });
            return o;
        }
    }
}

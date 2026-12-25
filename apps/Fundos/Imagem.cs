using System;

namespace Fundos
{
    /// <summary>A picture in memory: 4 bytes a pixel, blue first, never see-through.</summary>
    public sealed class Pixeis { public readonly int W, H; public readonly byte[] B; public Pixeis(int w, int h, byte[] b = null) { if (w < 1 || h < 1) throw new ArgumentException("size"); W = w; H = h; B = b ?? new byte[w * h * 4]; if (B.Length != w * h * 4) throw new ArgumentException("bytes"); } }

    /// <summary>Which part of a photo fills the screen. The photo always covers it all: no zoom out below that, no edge in sight.</summary>
    public sealed class Corte
    {
        public const double Maximo = 6; private readonly double _pw, _ph, _sw, _sh;
        /// <summary>1 = the photo just covers the screen.</summary>
        public double Zoom { get; private set; }
        /// <summary>The middle of the screen, in the photo (0 to 1).</summary>
        public double X { get; private set; } public double Y { get; private set; }
        public Corte(double photoW, double photoH, double screenW, double screenH) { _pw = photoW; _ph = photoH; _sw = screenW; _sh = screenH; Zoom = 1; X = Y = .5; }
        private double Cover { get { return Math.Max(_sw / _pw, _sh / _ph); } }
        /// <summary>Screen points for each photo pixel.</summary>
        public double Escala { get { return Cover * Zoom; } }
        /// <summary>The part of the photo in use, in its pixels.</summary>
        public double Largura { get { return _sw / Escala; } } public double Altura { get { return _sh / Escala; } } public double Esquerda { get { return X * _pw - Largura / 2; } } public double Topo { get { return Y * _ph - Altura / 2; } }
        private void Fit() { double hw = Largura / _pw / 2, hh = Altura / _ph / 2; X = hw >= .5 ? .5 : Math.Min(1 - hw, Math.Max(hw, X)); Y = hh >= .5 ? .5 : Math.Min(1 - hh, Math.Max(hh, Y)); }
        /// <summary>The finger moved by dx, dy and the two fingers opened by `scale` around a point of the screen.</summary>
        public void Mexer(double dx, double dy, double scale, double atX, double atY)
        {
            double px = Esquerda + atX / Escala, py = Topo + atY / Escala; Zoom = Math.Min(Maximo, Math.Max(1, Zoom * (scale > 0 ? scale : 1)));
            X = (px - (atX + dx) / Escala + Largura / 2) / _pw; Y = (py - (atY + dy) / Escala + Altura / 2) / _ph; Fit();   // what was under the fingers stays under them
        }
    }

    public enum Forma { Liso, Degrade, Ondas, Circulos }

    public static class Imagem
    {
        /// <summary>A part of a picture (in its pixels, fractions allowed) at another size.</summary>
        public static Pixeis Cortar(Pixeis p, double left, double top, double width, double height, int w, int h)
        {
            Pixeis o = new Pixeis(w, h); int[] x0 = new int[w], x1 = new int[w], fx = new int[w];
            for (int x = 0; x < w; x++) Place(left + (x + .5) * width / w - .5, p.W, out x0[x], out x1[x], out fx[x]);
            for (int y = 0, at = 0; y < h; y++)
            {
                int a, b, fy; Place(top + (y + .5) * height / h - .5, p.H, out a, out b, out fy); a *= p.W * 4; b *= p.W * 4;
                for (int x = 0; x < w; x++, at += 4)
                {
                    int l = x0[x] * 4, r = x1[x] * 4, f = fx[x];
                    for (int c = 0; c < 3; c++) { int up = p.B[a + l + c] * (256 - f) + p.B[a + r + c] * f, down = p.B[b + l + c] * (256 - f) + p.B[b + r + c] * f; o.B[at + c] = (byte)((up * (256 - fy) + down * fy + 32768) >> 16); }
                    o.B[at + 3] = 255;
                }
            }
            return o;
        }
        private static void Place(double v, int size, out int a, out int b, out int f) { v = Math.Max(0, Math.Min(size - 1, v)); a = (int)v; b = Math.Min(size - 1, a + 1); f = (int)((v - a) * 256); }

        /// <summary>Blur in the same measure at any size: `amount` 0 to 1, against the width. Big blurs are made small and stretched back, which looks the same and is far quicker.</summary>
        public static Pixeis Desfocar(Pixeis p, double amount)
        {
            double r = amount * p.W * .035; if (r < .6) return p; int k = 1; while (r / k > 6 && p.W / k > 60 && p.H / k > 60) k *= 2;
            if (k == 1) { Pixeis same = new Pixeis(p.W, p.H, (byte[])p.B.Clone()); Boxes(same, (int)Math.Max(1, Math.Round(r))); return same; }
            Pixeis s = p; for (int i = k; i > 1; i /= 2) s = Half(s); Boxes(s, (int)Math.Max(1, Math.Round(r / k))); return Cortar(s, 0, 0, s.W, s.H, p.W, p.H);
        }
        private static Pixeis Half(Pixeis p)
        {
            int w = Math.Max(1, p.W / 2), h = Math.Max(1, p.H / 2); Pixeis o = new Pixeis(w, h);
            for (int y = 0, at = 0; y < h; y++) { int a = Math.Min(p.H - 1, y * 2) * p.W * 4, b = Math.Min(p.H - 1, y * 2 + 1) * p.W * 4; for (int x = 0; x < w; x++, at += 4) { int l = Math.Min(p.W - 1, x * 2) * 4, r = Math.Min(p.W - 1, x * 2 + 1) * 4; for (int c = 0; c < 3; c++) o.B[at + c] = (byte)((p.B[a + l + c] + p.B[a + r + c] + p.B[b + l + c] + p.B[b + r + c] + 2) / 4); o.B[at + 3] = 255; } }
            return o;
        }
        private static void Boxes(Pixeis p, int r) { byte[] t = new byte[p.B.Length]; for (int i = 0; i < 3; i++) { Line(p.B, t, p.H, p.W * 4, p.W, 4, r); Line(t, p.B, p.W, 4, p.H, p.W * 4, r); } }
        private static void Line(byte[] from, byte[] to, int lines, int lineStep, int size, int step, int r)
        {
            int n = 2 * r + 1; long mul = (1L << 24) / n + 1;
            for (int l = 0; l < lines; l++) for (int c = 0; c < 4; c++)
                {
                    int at = l * lineStep + c, last = at + (size - 1) * step, sum = from[at] * (r + 1); for (int i = 1; i <= r; i++) sum += from[Math.Min(last, at + i * step)];
                    for (int i = 0, o = at; i < size; i++, o += step) { to[o] = (byte)((sum * mul) >> 24); sum += from[Math.Min(last, o + (r + 1) * step)] - from[Math.Max(at, o - r * step)]; }
                }
        }

        /// <summary>Darker, 0 to 1.</summary>
        public static void Escurecer(Pixeis p, double amount) { int m = (int)Math.Round((1 - Math.Max(0, Math.Min(1, amount))) * 256); if (m == 256) return; byte[] t = new byte[256]; for (int i = 0; i < 256; i++) t[i] = (byte)(i * m >> 8); for (int i = 0; i < p.B.Length; i += 4) { p.B[i] = t[p.B[i]]; p.B[i + 1] = t[p.B[i + 1]]; p.B[i + 2] = t[p.B[i + 2]]; } }

        // ---- drawings ----

        /// <summary>A drawing from two colours (0xRRGGBB). The same seed gives the same drawing at any size. A little grain keeps the soft passages from showing steps.</summary>
        public static Pixeis Desenhar(Forma f, uint one, uint two, int seed, int w, int h)
        {
            Pixeis p = new Pixeis(w, h); Random r = new Random(seed); double[] a = Rgb(one), b = Rgb(two); double k = 1.0 / w, tall = (double)h / w;
            double angle = (r.NextDouble() - .5) * 1.6, dx = Math.Sin(angle), dy = Math.Cos(angle), reach = Math.Abs(dx) + Math.Abs(dy) * tall;
            const int N = 5; double[,] wave = new double[N, 5]; for (int i = 0; i < N; i++) { wave[i, 0] = tall * (.36 + .14 * i); wave[i, 1] = .03 + r.NextDouble() * .05; wave[i, 2] = 2 + r.NextDouble() * 4; wave[i, 3] = r.NextDouble() * 6.28; wave[i, 4] = r.NextDouble() * 6.28; }
            const int C = 14; double[,] ring = new double[C, 4]; for (int i = 0; i < C; i++) { ring[i, 0] = r.NextDouble(); ring[i, 1] = r.NextDouble() * tall; ring[i, 2] = .06 + r.NextDouble() * .24; ring[i, 3] = .1 + r.NextDouble() * .25; }
            uint noise = 2463534242; double[,] edge = new double[N, w]; if (f == Forma.Ondas) for (int i = 0; i < N; i++) for (int x = 0; x < w; x++) edge[i, x] = wave[i, 0] + wave[i, 1] * (Math.Sin(x * k * wave[i, 2] + wave[i, 3]) + .5 * Math.Sin(x * k * wave[i, 2] * 2.3 + wave[i, 4]));
            for (int y = 0, at = 0; y < h; y++)
            {
                double v = (y + .5) * k;
                for (int x = 0; x < w; x++, at += 4)
                {
                    double u = (x + .5) * k, t = 0;
                    if (f == Forma.Degrade) t = .5 + ((u - .5) * dx + (v - tall / 2) * dy) / reach;
                    else if (f == Forma.Ondas) { t = 0; for (int i = 0; i < N; i++) { double c = Math.Max(0, Math.Min(1, (v - edge[i, x]) / k + .5)); t += (((i + 1.0) / N) - t) * c; } }
                    else if (f == Forma.Circulos) { t = v / tall * .45; for (int i = 0; i < C; i++) { double ex = u - ring[i, 0], ey = v - ring[i, 1], q = ring[i, 2], d2 = ex * ex + ey * ey; if (d2 < (q + k) * (q + k)) t += (1 - t) * ring[i, 3] * Math.Max(0, Math.Min(1, (q - Math.Sqrt(d2)) / k + .5)); } }
                    t = Math.Max(0, Math.Min(1, t)); noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5; double grain = f == Forma.Liso ? .5 : (noise & 1023) / 1024.0;
                    for (int c = 0; c < 3; c++) p.B[at + 2 - c] = (byte)Math.Min(255, a[c] + (b[c] - a[c]) * t + grain); p.B[at + 3] = 255;
                }
            }
            return p;
        }
        private static double[] Rgb(uint c) { return new double[] { c >> 16 & 255, c >> 8 & 255, c & 255 }; }
    }
}

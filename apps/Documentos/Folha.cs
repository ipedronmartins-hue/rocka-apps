using System;
using System.Collections.Generic;

namespace Documentos
{
    /// <summary>A picture in memory: four bytes a dot (blue, green, red, nothing).</summary>
    internal sealed class Imagem
    {
        public readonly int L, A; public readonly byte[] Px;
        public Imagem(int l, int a, byte[] px) { if (l < 1 || a < 1 || px.Length < (long)l * a * 4) throw new ArgumentException("px"); L = l; A = a; Px = px; }
    }

    internal enum Modo { Limpa, Cor, Cinza, Preto }

    /// <summary>From the photograph of a sheet to the sheet: its corners, straight, and clean. Corners go round from the top left, each from 0 to 1 of the picture.</summary>
    internal static class Folha
    {
        public static double[] Toda() { return new[] { .04, .04, .96, .04, .96, .96, .04, .96 }; }

        // ---- the corners ----

        /// <summary>Where the sheet seems to be; almost the whole picture when it cannot be told.</summary>
        public static double[] Achar(Imagem m)
        {
            // small and grey: enough for a sheet, and it blurs away the writing
            double k = Math.Max(1, Math.Max(m.L, m.A) / 240.0); int w = Math.Max(1, (int)(m.L / k)), h = Math.Max(1, (int)(m.A / k)); int[] g = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int x0 = (int)(x * k), x1 = Math.Min(m.L, Math.Max(x0 + 1, (int)((x + 1) * k))), y0 = (int)(y * k), y1 = Math.Min(m.A, Math.Max(y0 + 1, (int)((y + 1) * k))), sx = Math.Max(1, (x1 - x0) / 4), sy = Math.Max(1, (y1 - y0) / 4), n = 0, t = 0;
                    for (int b = y0; b < y1; b += sy) for (int a = x0; a < x1; a += sx) { t += Luz(m.Px, (b * m.L + a) * 4); n++; }
                    g[y * w + x] = t / n;
                }
            int cut = Otsu(g); if (cut < 0) return Toda();
            // the largest bright patch, a little closed so that lines of text do not break it
            bool[] on = new bool[w * h]; for (int i = 0; i < on.Length; i++) on[i] = g[i] > cut;
            on = Cresce(on, w, h, true, 3); on = Cresce(on, w, h, false, 3);
            int[] mark = new int[w * h]; int best = 0, most = 0, id = 0; Stack<int> todo = new Stack<int>();
            for (int i = 0; i < on.Length; i++)
            {
                if (!on[i] || mark[i] != 0) continue;
                id++; int size = 0; todo.Push(i); mark[i] = id;
                while (todo.Count > 0)
                {
                    int p = todo.Pop(), px = p % w, py = p / w; size++;
                    if (px > 0) Junta(p - 1, on, mark, id, todo); if (px < w - 1) Junta(p + 1, on, mark, id, todo); if (py > 0) Junta(p - w, on, mark, id, todo); if (py < h - 1) Junta(p + w, on, mark, id, todo);
                }
                if (size > most) { most = size; best = id; }
            }
            if (most < w * h * .15 || most > w * h * .97) return Toda();
            int tl = -1, tr = -1, br = -1, bl = -1; int a1 = int.MaxValue, a2 = int.MinValue, a3 = int.MinValue, a4 = int.MaxValue;
            for (int i = 0; i < mark.Length; i++)
            {
                if (mark[i] != best) continue;
                int x = i % w, y = i / w;
                if (x + y < a1) { a1 = x + y; tl = i; } if (x - y > a2) { a2 = x - y; tr = i; } if (x + y > a3) { a3 = x + y; br = i; } if (x - y < a4) { a4 = x - y; bl = i; }
            }
            double[] q = new double[8]; int[] c = { tl, tr, br, bl };
            for (int i = 0; i < 4; i++) { q[i * 2] = Math.Min(1, (c[i] % w + (i == 1 || i == 2 ? 1.0 : 0)) / w); q[i * 2 + 1] = Math.Min(1, (c[i] / w + (i > 1 ? 1.0 : 0)) / h); }
            // a sheet fills its four corners; a lamp or a wall does not
            double area = Area(q) * w * h; return Serve(q) && most > area * .85 && most < area * 1.18 ? q : Toda();
        }

        private static void Junta(int p, bool[] on, int[] mark, int id, Stack<int> todo) { if (on[p] && mark[p] == 0) { mark[p] = id; todo.Push(p); } }
        private static int Luz(byte[] p, int i) { return (p[i] * 29 + p[i + 1] * 150 + p[i + 2] * 77) >> 8; }

        // the grey that best parts the dark from the bright; -1 when there is only one kind
        private static int Otsu(int[] g)
        {
            int[] n = new int[256]; long sum = 0; foreach (int v in g) { n[v]++; sum += v; }
            long low = 0, lowSum = 0; double top = 0; int first = 0, last = 0; double apart = 0;
            for (int t = 0; t < 255; t++)
            {
                low += n[t]; lowSum += (long)t * n[t]; long high = g.Length - low; if (low == 0) continue; if (high == 0) break;
                double a = (double)lowSum / low, b = (double)(sum - lowSum) / high, s = (double)low * high * (a - b) * (a - b);
                if (s > top * 1.000001) { top = s; first = last = t; apart = b - a; } else if (s >= top * .999999) last = t;
            }
            return apart < 25 ? -1 : (first + last) / 2;
        }

        private static bool[] Cresce(bool[] a, int w, int h, bool grow, int times)
        {
            for (int k = 0; k < times; k++)
            {
                bool[] b = new bool[a.Length];
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int i = y * w + x; bool v = a[i];
                    if (grow) v = v || (x > 0 && a[i - 1]) || (x < w - 1 && a[i + 1]) || (y > 0 && a[i - w]) || (y < h - 1 && a[i + w]);
                    // the picture's edge does not eat the sheet
                    else v = v && (x == 0 || a[i - 1]) && (x == w - 1 || a[i + 1]) && (y == 0 || a[i - w]) && (y == h - 1 || a[i + w]);
                    b[i] = v;
                }
                a = b;
            }
            return a;
        }

        private static double Area(double[] q) { double s = 0; for (int i = 0; i < 4; i++) { int j = (i + 1) % 4; s += q[i * 2] * q[j * 2 + 1] - q[j * 2] * q[i * 2 + 1]; } return s / 2; }

        /// <summary>Four corners that turn always the same way and hold something.</summary>
        public static bool Serve(double[] q)
        {
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4, k = (i + 2) % 4;
                if ((q[j * 2] - q[i * 2]) * (q[k * 2 + 1] - q[j * 2 + 1]) - (q[j * 2 + 1] - q[i * 2 + 1]) * (q[k * 2] - q[j * 2]) <= 0.0005) return false;
            }
            return Area(q) > .01;
        }

        // ---- straight ----

        /// <summary>What is inside the corners, as a straight sheet. "most" is its longest side.</summary>
        public static Imagem Endireitar(Imagem m, double[] corners, int most)
        {
            if (!Serve(corners)) throw new ArgumentException("corners");
            double[] x = new double[4], y = new double[4]; for (int i = 0; i < 4; i++) { x[i] = corners[i * 2] * m.L; y[i] = corners[i * 2 + 1] * m.A; }
            Func<int, int, double> side = (a, b) => Math.Sqrt((x[a] - x[b]) * (x[a] - x[b]) + (y[a] - y[b]) * (y[a] - y[b]));
            double w = Math.Max(side(0, 1), side(3, 2)), h = Math.Max(side(1, 2), side(0, 3)), shape = Math.Max(w, h) / Math.Min(w, h);
            // photographed at an angle an A4 comes out a little short or long: put right
            if (shape > 1.27 && shape < 1.56) { if (h > w) h = w * 1.41421; else w = h * 1.41421; }
            double scale = Math.Min(1, most / Math.Max(w, h)); int W = Math.Max(1, (int)Math.Round(w * scale)), H = Math.Max(1, (int)Math.Round(h * scale));
            double d1x = x[1] - x[2], d2x = x[3] - x[2], sx = x[0] - x[1] + x[2] - x[3], d1y = y[1] - y[2], d2y = y[3] - y[2], sy = y[0] - y[1] + y[2] - y[3], den = d1x * d2y - d2x * d1y;
            double g = (sx * d2y - d2x * sy) / den, k = (d1x * sy - sx * d1y) / den, a0 = x[1] - x[0] + g * x[1], b0 = x[3] - x[0] + k * x[3], a1 = y[1] - y[0] + g * y[1], b1 = y[3] - y[0] + k * y[3];
            byte[] o = new byte[W * H * 4], p = m.Px;
            for (int r = 0; r < H; r++)
            {
                double v = (r + .5) / H; int at = r * W * 4;
                for (int c = 0; c < W; c++, at += 4)
                {
                    double u = (c + .5) / W, z = g * u + k * v + 1, fx = (a0 * u + b0 * v + x[0]) / z - .5, fy = (a1 * u + b1 * v + y[0]) / z - .5;
                    fx = fx < 0 ? 0 : fx > m.L - 1 ? m.L - 1 : fx; fy = fy < 0 ? 0 : fy > m.A - 1 ? m.A - 1 : fy;
                    int ix = (int)fx, iy = (int)fy, wx = (int)((fx - ix) * 256), wy = (int)((fy - iy) * 256), i = (iy * m.L + ix) * 4, right = ix < m.L - 1 ? 4 : 0, down = iy < m.A - 1 ? m.L * 4 : 0;
                    for (int n = 0; n < 3; n++) o[at + n] = (byte)(((p[i + n] * (256 - wx) + p[i + right + n] * wx) * (256 - wy) + (p[i + down + n] * (256 - wx) + p[i + down + right + n] * wx) * wy) >> 16);
                    o[at + 3] = 255;
                }
            }
            return new Imagem(W, H, o);
        }

        /// <summary>A quarter turn to the right.</summary>
        public static Imagem Rodar(Imagem m)
        {
            byte[] o = new byte[m.L * m.A * 4];
            for (int y = 0; y < m.A; y++) for (int x = 0; x < m.L; x++) { int i = (y * m.L + x) * 4, j = (x * m.A + m.A - 1 - y) * 4; o[j] = m.Px[i]; o[j + 1] = m.Px[i + 1]; o[j + 2] = m.Px[i + 2]; o[j + 3] = 255; }
            return new Imagem(m.A, m.L, o);
        }

        // ---- clean ----

        /// <summary>The paper goes white and the shadows go away; the writing stays. The picture is changed where it is.</summary>
        public static void Limpar(Imagem m, Modo how)
        {
            if (how == Modo.Cor) return;
            byte[] p = m.Px;
            // how bright the paper is here: the bright part of each square of 1/24 of the sheet, and in between by distance
            int cell = Math.Max(8, Math.Max(m.L, m.A) / 24), cw = (m.L + cell - 1) / cell, ch = (m.A + cell - 1) / cell; double[] paper = new double[cw * ch]; int[] n = new int[256];
            for (int cy = 0; cy < ch; cy++) for (int cx = 0; cx < cw; cx++)
            {
                Array.Clear(n, 0, 256); int all = 0;
                for (int y = cy * cell; y < Math.Min(m.A, (cy + 1) * cell); y += 2) for (int x = cx * cell; x < Math.Min(m.L, (cx + 1) * cell); x += 2) { n[Luz(p, (y * m.L + x) * 4)]++; all++; }
                int left = all / 6, v = 255; while (v > 0 && (left -= n[v]) >= 0) v--;
                paper[cy * cw + cx] = v;
            }
            // a square full of ink (a photograph, a black band) takes the paper of the squares around it, but not all of it
            double[] near = new double[paper.Length];
            for (int cy = 0; cy < ch; cy++) for (int cx = 0; cx < cw; cx++) { double top = 0; for (int y = Math.Max(0, cy - 5); y <= Math.Min(ch - 1, cy + 5); y++) for (int x = Math.Max(0, cx - 5); x <= Math.Min(cw - 1, cx + 5); x++) top = Math.Max(top, paper[y * cw + x]); near[cy * cw + cx] = Math.Max(40, Math.Max(paper[cy * cw + cx], top * .8)); }
            double[] soft = new double[paper.Length];
            for (int cy = 0; cy < ch; cy++) for (int cx = 0; cx < cw; cx++) { double t = 0; int k = 0; for (int y = Math.Max(0, cy - 1); y <= Math.Min(ch - 1, cy + 1); y++) for (int x = Math.Max(0, cx - 1); x <= Math.Min(cw - 1, cx + 1); x++) { t += near[y * cw + x]; k++; } soft[cy * cw + cx] = t / k; }
            for (int y = 0; y < m.A; y++)
            {
                double fy = Math.Max(0, Math.Min(ch - 1, (y + .5) / cell - .5)); int y0 = (int)fy, y1 = Math.Min(ch - 1, y0 + 1); double ty = fy - y0;
                for (int x = 0; x < m.L; x++)
                {
                    double fx = Math.Max(0, Math.Min(cw - 1, (x + .5) / cell - .5)); int x0 = (int)fx, x1 = Math.Min(cw - 1, x0 + 1); double tx = fx - x0;
                    double white = (soft[y0 * cw + x0] * (1 - tx) + soft[y0 * cw + x1] * tx) * (1 - ty) + (soft[y1 * cw + x0] * (1 - tx) + soft[y1 * cw + x1] * tx) * ty, by = 262 / white; int i = (y * m.L + x) * 4;
                    if (how == Modo.Limpa) { for (int k = 0; k < 3; k++) { double v = p[i + k] * by; p[i + k] = v > 255 ? (byte)255 : (byte)v; } continue; }
                    double g = Math.Min(255, Luz(p, i) * by);
                    if (how == Modo.Preto) g = g < 120 ? 0 : g > 200 ? 255 : (g - 120) * 255 / 80;
                    p[i] = p[i + 1] = p[i + 2] = (byte)g;
                }
            }
        }
    }
}

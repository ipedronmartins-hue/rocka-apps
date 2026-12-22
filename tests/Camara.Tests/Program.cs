// The joining of pictures (apps/Camara/Juntar.cs) against made-up ones whose true picture is known: hand shake, a turn of the wrist, noise,
// a ball that moves, a light that changes. dotnet run -c Release --project tests/Camara.Tests
using System;
using System.Diagnostics;
using Camara;

static class Program
{
    static int bad;
    static void Check(string what, bool ok, string more) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what + "  " + more); if (!ok) bad++; }

    // the true scene at any point: soft light, fine texture on the left, lines and "letters", a plain wall on the right
    static double Scene(double x, double y, int w, int h)
    {
        double v = 60 + 90 * x / w + 30 * Math.Sin(y / 190);
        if (x < w * 0.35) v += 22 * Math.Sin(x * 0.9 + y * 0.23) * Math.Sin(y * 0.7) + 14 * Math.Sin(x * 0.11) * Math.Sin(y * 0.09);
        else if (x < w * 0.7) { int a = (int)Math.Floor(x / 23), b = (int)Math.Floor(y / 31); if (((a * 7349 ^ b * 9151) & 3) == 0) v += 70; if ((int)Math.Floor(y) % 97 < 3) v -= 45; }
        return Math.Max(4, Math.Min(250, v));
    }

    static Quadro Shot(int w, int h, double dx, double dy, double deg, double noise, int seed, double light = 0, double ball = -1)
    {
        Quadro q = new Quadro(w, h); double c = Math.Cos(deg * Math.PI / 180), s = Math.Sin(deg * Math.PI / 180);
        System.Threading.Tasks.Parallel.For(0, h, y =>
        {
            Random r = new Random(seed * 100003 + y);
            for (int x = 0; x < w; x++)
            {
                double ux = x - w / 2.0, uy = y - h / 2.0, sx = c * ux - s * uy + w / 2.0 - dx, sy = s * ux + c * uy + h / 2.0 - dy;
                double v = Scene(sx, sy, w, h) + light;
                if (ball >= 0) { double bx = sx - ball, by = sy - h * 0.5; if (bx * bx + by * by < 60 * 60) v = 235; }
                double g = Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
                q.Y[y * w + x] = (byte)Math.Max(0, Math.Min(255, Math.Round(v + g * noise)));
            }
            if (y < h / 2) for (int x = 0; x < w; x++) q.UV[y * w + x] = (byte)Math.Max(0, Math.Min(255, 128 + ((x & 1) == 0 ? -20 : 25) + (r.NextDouble() - .5) * noise * 3));
        });
        return q;
    }

    static double Err(Quadro a, Quadro b, double x0 = 0.05, double x1 = 0.95, double y0 = 0.05, double y1 = 0.95)
    {
        double s = 0; long n = 0;
        for (int y = (int)(a.H * y0); y < a.H * y1; y++) for (int x = (int)(a.W * x0); x < a.W * x1; x++) { double d = a.Y[y * a.W + x] - b.Y[y * a.W + x]; s += d * d; n++; }
        return Math.Sqrt(s / n);
    }

    static int Main()
    {
        const int W = 2104, H = 1560; string how;
        double[,] hand = { { 0, 0, 0 }, { 9, -14, .1 }, { -31, 22, -.15 }, { 55, 40, .2 }, { -70, -11, .05 }, { 18, 90, -.25 } };
        Quadro truth = Shot(W, H, 0, 0, 0, 0, 0);

        // same place exactly, noise only: the noise must fall as the theory says (about 1/sqrt(6) = 0.41)
        Quadro[] f = new Quadro[6];
        for (int i = 0; i < 6; i++) f[i] = Shot(W, H, 0, 0, 0, 8, i + 1);
        Quadro m = Juntar.Merge(f, out how);
        double one = Err(f[0], truth), six = Err(m, truth);
        Check("parada: ruido", six < one * 0.5, one.ToString("0.00") + " -> " + six.ToString("0.00"));
        double est = Juntar.Noise(f[0]); Check("medida do ruido", Math.Abs(est - 8) < 2, est.ToString("0.00") + " (era 8)");

        // held in the hand: the base may be any of them, so each is judged against its own truth
        for (int i = 0; i < 6; i++) f[i] = Shot(W, H, hand[i, 0], hand[i, 1], hand[i, 2], 8, i + 1);
        Stopwatch t = Stopwatch.StartNew(); m = Juntar.Merge(f, out how); long ms = t.ElapsedMilliseconds;
        int b = int.Parse(how.Substring(5, how.IndexOf(';') - 5)) - 1;
        Quadro own = Shot(W, H, hand[b, 0], hand[b, 1], hand[b, 2], 0, 0);
        one = Err(f[b], own); six = Err(m, own);
        Check("na mao: ruido", six < one * 0.7, one.ToString("0.00") + " -> " + six.ToString("0.00") + "  " + how + "  " + ms + " ms");
        double tex1 = Err(f[b], own, .06, .33), tex6 = Err(m, own, .06, .33); Check("na mao: textura fina", tex6 < tex1 * 0.95, tex1.ToString("0.00") + " -> " + tex6.ToString("0.00"));
        double wall1 = Err(f[b], own, .72, .94), wall6 = Err(m, own, .72, .94); Check("na mao: parede lisa", wall6 < wall1 * 0.5, wall1.ToString("0.00") + " -> " + wall6.ToString("0.00"));
        Quadro sharp = Juntar.Sharpen(m, 0.8);
        Check("nitidez sem trazer o ruido", Juntar.Sharpness(sharp) > Juntar.Sharpness(m) && Err(sharp, own, .72, .94) < wall1 * 0.6, Err(sharp, own, .72, .94).ToString("0.00"));

        // a ball that crosses the picture: never seen twice
        for (int i = 0; i < 6; i++) f[i] = Shot(W, H, hand[i, 0] / 3, hand[i, 1] / 3, 0, 6, i + 1, 0, 500 + i * 180);
        m = Juntar.Merge(f, out how); b = int.Parse(how.Substring(5, how.IndexOf(';') - 5)) - 1;
        own = Shot(W, H, hand[b, 0] / 3, hand[b, 1] / 3, 0, 0, 0, 0, 500 + b * 180);
        int ghosts = 0; for (int i = 0; i < m.Y.Length; i++) if (Math.Abs(m.Y[i] - own.Y[i]) > 45) ghosts++;
        Check("bola que se mexe: sem fantasmas", ghosts < m.Y.Length / 5000, ghosts + " pontos maus");

        // the hand moved a lot between two of them: still lined up; further than that, left out and not mixed in
        f = new[] { Shot(W, H, 0, 0, 0, 8, 1), Shot(W, H, -250, 180, .1, 8, 2) };
        m = Juntar.Merge(f, out how); b = int.Parse(how.Substring(5, how.IndexOf(';') - 5)) - 1;
        own = b == 0 ? truth : Shot(W, H, -250, 180, .1, 0, 0); one = Err(f[b], own, .2, .8, .2, .8); six = Err(m, own, .2, .8, .2, .8);
        Check("mexeu muito", six < one * 0.9, one.ToString("0.00") + " -> " + six.ToString("0.00") + "  " + how);
        f = new[] { Shot(W, H, 0, 0, 0, 8, 1), Shot(W, H, -700, 0, 0, 8, 2) };
        m = Juntar.Merge(f, out how); b = int.Parse(how.Substring(5, how.IndexOf(';') - 5)) - 1;
        Check("mexeu demais: fora ou igual", Err(m, f[b]) < 6, Err(m, f[b]).ToString("0.00") + "  " + how);

        // the light went up a little in some of them
        f = new Quadro[6];
        for (int i = 0; i < 6; i++) f[i] = Shot(W, H, 0, 0, 0, 8, i + 1, i * 2);
        m = Juntar.Merge(f, out how); b = int.Parse(how.Substring(5, how.IndexOf(';') - 5)) - 1;
        six = Err(m, Shot(W, H, 0, 0, 0, 0, 0, b * 2)); Check("luz que muda", six < 5, six.ToString("0.00"));

        // odd sizes, few pictures, tiny ones: no crash
        m = Juntar.Merge(new[] { Shot(1000, 750, 0, 0, 0, 5, 1), Shot(1000, 750, 5, -3, 0, 5, 2) }, out how); Check("duas pequenas", m.W == 1000, how);
        m = Juntar.Merge(new[] { Shot(64, 48, 0, 0, 0, 5, 1), Shot(64, 48, 1, 0, 0, 5, 2) }, out how); Check("minusculas", m.H == 48, how);

        // colours: grey stays grey, in both ranges
        Quadro g = new Quadro(16, 16); for (int i = 0; i < 256; i++) g.Y[i] = 235; for (int i = 0; i < 128; i++) g.UV[i] = 128;
        byte[] v1 = Juntar.ToBgra(g, false), v2 = Juntar.ToBgra(g, true);
        Check("cores", v1[0] >= 254 && v1[1] >= 254 && v1[2] >= 254 && v2[0] == 235 && v2[2] == 235, v1[0] + " " + v2[0]);
        Console.WriteLine(bad == 0 ? "TUDO CERTO" : bad + " FALHAS");
        return bad;
    }
}

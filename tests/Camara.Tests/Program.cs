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

        // moved by parts of a point, as a real hand does: averaging softens the cloth; what comes back must help it and leave the wall alone
        for (int i = 0; i < 6; i++) f[i] = Shot(W, H, hand[i, 0] + i * .37, hand[i, 1] - i * .29, hand[i, 2], 1, i + 1);   // noise of 1: the Mi 4's own pictures measure 0.5 to 0.75
        int bs; m = Juntar.Merge(f, out how, out bs);
        own = Shot(W, H, hand[bs, 0] + bs * .37, hand[bs, 1] - bs * .29, hand[bs, 2], 0, 0);
        t = Stopwatch.StartNew(); Quadro tx = Juntar.Texture(m, f[bs]); ms = t.ElapsedMilliseconds;
        double c0 = Err(m, own, .06, .33), c1 = Err(tx, own, .06, .33);
        // how much of the true texture's contrast is still there (1: all of it)
        Func<Quadro, double> kept = q => { double a = 0, d = 0; for (int y = H / 10; y < H * 9 / 10; y++) for (int x = W * 6 / 100; x < W * 33 / 100; x++) { int i = y * W + x; double u = 4 * own.Y[i] - own.Y[i - 1] - own.Y[i + 1] - own.Y[i - W] - own.Y[i + W], z = 4 * q.Y[i] - q.Y[i - 1] - q.Y[i + 1] - q.Y[i - W] - q.Y[i + W]; a += u * z; d += u * u; } return a / d; };
        Console.WriteLine("     contraste da textura: juntas " + kept(m).ToString("0.000") + ", de volta " + kept(tx).ToString("0.000") + ", uma so " + kept(f[bs]).ToString("0.000"));
        Check("textura de volta", c1 < c0 * 0.75, c0.ToString("0.00") + " -> " + c1.ToString("0.00") + "  " + ms + " ms");
        for (int i = 0; i < 6; i++) f[i] = Shot(W, H, hand[i, 0] + i * .37, hand[i, 1] - i * .29, hand[i, 2], 4, i + 1);
        m = Juntar.Merge(f, out how, out bs); tx = Juntar.Texture(m, f[bs]); own = Shot(W, H, hand[bs, 0] + bs * .37, hand[bs, 1] - bs * .29, hand[bs, 2], 0, 0);
        double p0 = Err(m, own, .72, .94), p1 = Err(tx, own, .72, .94), pn = Err(f[bs], own, .72, .94);
        Check("parede continua limpa", p1 < p0 * 1.1 && p1 < pn * 0.6, p0.ToString("0.00") + " -> " + p1.ToString("0.00") + " (uma so " + pn.ToString("0.00") + ")");
        tx = Juntar.Texture(Shot(60, 44, 0, 0, 0, 1, 1), Shot(60, 44, 0, 0, 0, 4, 2)); Check("textura em minusculas", tx.W == 60, "");

        // small copies and turns: a mark in the top left corner goes where it should, in light and in colour
        Quadro mk = new Quadro(64, 48); for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) mk.Y[y * 64 + x] = 200; for (int i = 0; i < mk.UV.Length; i++) mk.UV[i] = (byte)((i & 1) == 0 ? 90 : 170);
        mk.UV[0] = 10; mk.UV[1] = 20;
        Quadro a9 = Viva.Turn(mk, 90), a18 = Viva.Turn(mk, 180), a27 = Viva.Turn(mk, 270);
        Check("virar 90", a9.W == 48 && a9.H == 64 && a9.Y[47] == 200 && a9.Y[0] == 0 && a9.UV[46] == 10 && a9.UV[47] == 20, "");
        Check("virar 180", a18.Y[a18.Y.Length - 1] == 200 && a18.Y[0] == 0 && a18.UV[a18.UV.Length - 2] == 10 && a18.UV[a18.UV.Length - 1] == 20, "");
        Check("virar 270", a27.W == 48 && a27.Y[63 * 48] == 200 && a27.Y[0] == 0 && a27.UV[31 * 48] == 10 && a27.UV[31 * 48 + 1] == 20, "");
        Check("quatro quartos de volta", System.Linq.Enumerable.SequenceEqual(Viva.Turn(Viva.Turn(a18, 90), 90).Y, mk.Y), "");
        Quadro sm = Viva.Shrink(Shot(4208 / 4, 3156 / 4, 0, 0, 0, 0, 0), 320, 240); Check("encolher", sm.W == 320 && Math.Abs(sm.UV[100] - 108) < 3 && Math.Abs(sm.UV[101] - 153) < 3, sm.UV[100] + " " + sm.UV[101]);

        Quadro vd = new Quadro(16, 2); for (int i = 0; i < 16; i++) vd.Y[i] = (byte)(i * 17); vd.UV[0] = 0; vd.UV[1] = 128; vd.UV[2] = 255; Quadro vo = Viva.ToVideo(vd);
        Check("luz de video", vo.Y[0] == 16 && vo.Y[15] == 235 && vo.UV[0] == 16 && vo.UV[1] == 128 && vo.UV[2] == 239, vo.UV[2] + "");
        // the living picture: the parts come back out byte for byte, and the note is where a reader looks for it
        Func<byte, string, byte[]> seg = (k, txt) => { byte[] d = System.Text.Encoding.ASCII.GetBytes(txt), r = new byte[d.Length + 4]; r[0] = 0xFF; r[1] = k; r[2] = (byte)((d.Length + 2) >> 8); r[3] = (byte)(d.Length + 2); d.CopyTo(r, 4); return r; };
        System.Collections.Generic.List<byte> jp = new System.Collections.Generic.List<byte> { 0xFF, 0xD8 };
        jp.AddRange(seg(0xE0, "JFIF")); jp.AddRange(seg(0xE1, "Exif\0\0 MicroVideo")); jp.AddRange(seg(0xE1, "http://ns.adobe.com/xap/1.0/\0 old MicroVideoOffset=\"7\"")); jp.AddRange(seg(0xDB, "table")); jp.AddRange(new byte[] { 0xFF, 0xDA, 0, 3, 9, 8, 7, 0xFF, 0xD9 });
        byte[] mp = System.Text.Encoding.ASCII.GetBytes("\0\0\0\u0018ftypmp42 and the rest of the video");
        byte[] li = Viva.Join(jp.ToArray(), mp, TimeSpan.FromMilliseconds(1450)); string ls = System.Text.Encoding.Latin1.GetString(li);
        Check("viva: tamanho do video", Viva.VideoLength(li, li.Length) == mp.Length, Viva.VideoLength(li, li.Length) + "");
        Check("viva: video no fim", Viva.IsMp4(li[(li.Length - mp.Length)..]) && System.Linq.Enumerable.SequenceEqual(li[(li.Length - mp.Length)..], mp), "");
        Check("viva: nota depois do Exif, a velha fora", ls.IndexOf("Exif") < ls.IndexOf("adobe") && ls.IndexOf("adobe") < ls.IndexOf("table") && !ls.Contains("old Micro") && ls.Contains("TimestampUs=\"1450000\""), "");
        Check("fotografia normal: sem video", Viva.VideoLength(jp.ToArray()[..14], 14) == 0, "");
        bool said = false; try { Viva.Join(new byte[] { 1, 2, 3, 4 }, mp, TimeSpan.Zero); } catch (System.IO.InvalidDataException) { said = true; } Check("viva: recusa o que nao e JPEG", said, "");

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

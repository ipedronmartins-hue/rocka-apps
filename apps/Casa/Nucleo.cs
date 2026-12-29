using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Casa
{
    /// <summary>What the home decides, with nothing of Windows in it: the tiles and their order, the search, the lines of news. Tested on the PC (tests/Casa.Tests).</summary>
    public sealed class Mosaico
    {
        public string Chave, Nome; public char Tam; public List<string> Dentro, Largos;   // the size it had when the start was made of tiles: kept as written, drawn no more
        public bool Pasta { get { return Dentro != null; } }   // a folder: Chave is '#n', what is in it is Dentro; Largos, those that were wide, only while the app runs
    }

    public sealed class Linha { public string Quem, Que; }

    public static class Nucleo
    {
        // what is touched most in the two rows that are seen without moving anything; the rest goes on below
        public const string Primeiros = "agora:x,telefone:m,relay:l,gmail:m,metro:m,@Rocka.Camara_dq4cmwdyh1fdt!0:m,fotos:m,stream:m,mapas:m,mensagens:m,pessoas:l,shutter:m,short:l,aura:m,agenda:l,transportes:m,reddit:m,flock:m,ping:m,notas:m,definicoes:m";
        public const int Colunas = 4;

        /// <summary>The part of the day the land is drawn in: 0 morning, 1 afternoon, 2 night.</summary>
        public static int Parte(int hour) { return hour >= 6 && hour < 11 ? 0 : hour >= 11 && hour < 18 ? 1 : 2; }

        /// <summary>Where the sun or the moon is over the land (360 wide): it comes from the hill, is highest in the middle of its time and goes back to it.</summary>
        public static double[] Astro(int hour) { double q = Parte(hour) == 2 ? ((hour + 6) % 24 + .5) / 12 : (hour - 6 + .5) / 12; return new[] { 206 + q * 90, 118 - Math.Sin(q * Math.PI) * 52 }; }

        // the apps by what one wants to do, in this order; an app that is in none goes to the last group, with the rest of the phone
        private static readonly string[] Intencoes =
        {
            "relay telefone mensagens pessoas gmail correio ping contactos", "stream short fotos camara noticias shutter flock reddit bluesky mastodon galeria clipe musicaw filmes podcasts fotosw camaraw gravador",
            "mapas transportes tempo agenda mapasw tempow calendario", "metro notas documentos aura cofre codigos ferramentas calculadora alarme nuvem passar hub fundos definicoes word excel diapositivos caderno pasta"
        };
        /// <summary>Whether black is read better than white on a colour (relative luminance, as WCAG counts it).</summary>
        public static bool Claro(byte r, byte g, byte b) { Func<byte, double> l = v => { double x = v / 255.0; return x <= .03928 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); }; return l(r) * .2126 + l(g) * .7152 + l(b) * .0722 > .25; }

        // sky above, sky below, sun or moon, the far hill, the near hill, the words over the sky
        internal static readonly uint[][] Cores =
        {
            new uint[] { 0xF7C9A6, 0xDFE6E4, 0xFFF3CF, 0x668F74, 0x4B7D5E, 0x23392F },
            new uint[] { 0x3F93CF, 0xCFE8F2, 0xFFF7D8, 0x5B9A55, 0x3D8845, 0x0C2733 },
            new uint[] { 0x0A1430, 0x2B3C6A, 0xEEF0E4, 0x2C4A55, 0x1D3843, 0xEEF3F8 }
        };

        public const int Grupos = 5;
        /// <summary>The group of an app and its place there. The key is the one of its icon where the phone gave the app.</summary>
        public static int[] Grupo(string key) { for (int i = 0; i < Intencoes.Length; i++) { int at = Array.IndexOf(Intencoes[i].Split(' '), key); if (at >= 0) return new[] { i, at }; } return new[] { Grupos - 1, 0 }; }

        /// <summary>The letter an app is under in the list: a to z, and # for the rest.</summary>
        public static char Letra(string nome) { string s = Simples(nome); return s.Length > 0 && s[0] >= 'a' && s[0] <= 'z' ? s[0] : '#'; }

        /// <summary>The last ones opened, the newest first.</summary>
        public static string Ultima(string antes, string chave, int quantas) { return string.Join(",", new[] { chave }.Concat((antes ?? string.Empty).Split(',').Where(x => x.Length > 0 && x != chave)).Take(quantas)); }

        /// <summary>The tiles kept as text; an app that is not of the set (@family!n) is kept even before the phone has answered; what is not known (a broken piece) or comes twice is left out.
        /// A folder is "#n=one+two=name:m"; one left with a single app is that app again.</summary>
        public static List<Mosaico> Ler(string texto, ICollection<string> conhecidas)
        {
            List<Mosaico> l = new List<Mosaico>(); HashSet<string> had = new HashSet<string>();
            Func<string, bool> known = k => (conhecidas.Contains(k) || k.StartsWith("@", StringComparison.Ordinal)) && had.Add(k);
            foreach (string p in (texto ?? string.Empty).Split(','))
            {
                string[] x = p.Split(':'); if (x.Length != 2 || x[1].Length != 1 || "slmx".IndexOf(x[1][0]) < 0) continue;
                if (!x[0].StartsWith("#", StringComparison.Ordinal)) { if (known(x[0])) l.Add(new Mosaico { Chave = x[0], Tam = x[1][0] }); continue; }
                string[] f = x[0].Split('='); if (f.Length != 3) continue; List<string> held = f[1].Split('+').Where(k => k != "agora" && known(k)).ToList(); if (held.Count == 0) continue;
                if (held.Count == 1) { l.Add(new Mosaico { Chave = held[0], Tam = 'm' }); continue; }
                string name; try { name = Uri.UnescapeDataString(f[2]); } catch (Exception) { name = string.Empty; }
                l.Add(new Mosaico { Chave = Nova(l), Nome = name, Dentro = held, Largos = new List<string>(), Tam = x[1][0] == 'l' ? 'l' : 'm' });
            }
            return l;
        }
        public static string Escrever(IEnumerable<Mosaico> l) { return string.Join(",", l.Select(m => (m.Pasta ? m.Chave + "=" + string.Join("+", m.Dentro) + "=" + Uri.EscapeDataString(m.Nome ?? string.Empty) : m.Chave) + ":" + m.Tam)); }

        private static string Nova(List<Mosaico> l) { int n = 1; while (l.Any(m => m.Chave == "#" + n)) n++; return "#" + n; }

        /// <summary>One let go on top of another: a folder where the other was, or one more in the folder that is there. A folder does not go into a folder, nor the "now" into any.</summary>
        public static Mosaico Juntar(List<Mosaico> l, string chave, string sobre)
        {
            Mosaico a = l.Find(m => m.Chave == chave), b = l.Find(m => m.Chave == sobre); if (a == null || b == null || a == b || a.Pasta || a.Chave == "agora" || b.Chave == "agora") return null;
            if (b.Pasta) { b.Dentro.Add(a.Chave); if (a.Tam == 'l') b.Largos.Add(a.Chave); l.Remove(a); return b; }
            Mosaico f = new Mosaico { Chave = Nova(l), Nome = string.Empty, Tam = b.Tam == 'l' ? 'l' : 'm', Dentro = new List<string> { b.Chave, a.Chave }, Largos = new[] { b, a }.Where(m => m.Tam == 'l').Select(m => m.Chave).ToList() }; l[l.IndexOf(b)] = f; l.Remove(a); return f;
        }

        /// <summary>Out of the start, wherever it is: a tile, or in a folder. A folder with one app left is that app again.</summary>
        public static bool Tirar(List<Mosaico> l, string chave)
        {
            if (l.RemoveAll(m => m.Chave == chave) > 0) return true;
            Mosaico f = l.Find(m => m.Pasta && m.Dentro.Contains(chave)); if (f == null) return false; f.Dentro.Remove(chave);
            if (f.Dentro.Count == 1) { f.Chave = f.Dentro[0]; f.Dentro = f.Largos = null; f.Nome = null; }
            return true;
        }

        /// <summary>Out of the folder and on the start, right after it.</summary>
        public static bool Soltar(List<Mosaico> l, string chave)
        {
            Mosaico f = l.Find(m => m.Pasta && m.Dentro.Contains(chave)); if (f == null) return false; int i = l.IndexOf(f); char size = f.Largos.Contains(chave) ? 'l' : 'm'; Tirar(l, chave); l.Insert(i + 1, new Mosaico { Chave = chave, Tam = size }); return true;
        }

        /// <summary>Off the start; the apps of a folder stay on it, one by one, as they were.</summary>
        public static void Desfazer(List<Mosaico> l, Mosaico m)
        {
            int i = l.IndexOf(m); if (i < 0) return; l.RemoveAt(i); if (m.Pasta) l.InsertRange(i, m.Dentro.Select(k => new Mosaico { Chave = k, Tam = m.Largos.Contains(k) ? 'l' : 'm' }));
        }

        /// <summary>The name of a folder as it can be kept: half of a symbol made of two characters, left by the limit of the box, would stop the whole start from being written.</summary>
        public static string Nome(string s) { StringBuilder b = new StringBuilder(); s = (s ?? string.Empty).Trim(); for (int i = 0; i < s.Length; i++) { if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { b.Append(s[i]).Append(s[++i]); } else if (!char.IsSurrogate(s[i])) b.Append(s[i]); } return b.ToString(); }

        public static bool Mover(List<Mosaico> l, string chave, int passo)
        {
            int i = l.FindIndex(m => m.Chave == chave), j = i + passo;
            if (i < 0 || j < 0 || j >= l.Count) return false;
            Mosaico t = l[i]; l.RemoveAt(i); l.Insert(j, t); return true;
        }

        /// <summary>Dragged over another: it takes that place, and the ones between make room.</summary>
        public static bool Levar(List<Mosaico> l, string chave, string sobre) { int i = l.FindIndex(m => m.Chave == chave), j = l.FindIndex(m => m.Chave == sobre); return i >= 0 && j >= 0 && Mover(l, chave, j - i); }

        /// <summary>Whether a finger let go right on top (in the middle of the tile) and not on its way past it.</summary>
        public static bool EmCima(double x, double y, double left, double top, double width, double height) { return Math.Abs(x - left - width / 2) < width * .2 && Math.Abs(y - top - height / 2) < height * .2; }
        /// <summary>Left, top, width and height of what is drawn in a picture (BGRA), or null when nothing is or when there is hardly any empty edge to take off.</summary>
        public static int[] Desenhado(byte[] px, int w, int h)
        {
            int l = w, t = h, r = -1, b = -1;
            for (int y = 0, i = 3; y < h; y++) for (int x = 0; x < w; x++, i += 4) if (px[i] > 24) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; b = y; }
            if (r < 0 || Math.Max(r - l + 1, b - t + 1) > Math.Max(w, h) * 9 / 10) return null; return new[] { l, t, r - l + 1, b - t + 1 };
        }
        public static string Simples(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in (s ?? string.Empty).Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.ToLowerInvariant(c));
            return b.ToString().Trim();
        }

        /// <summary>How well a name answers what was typed: 0 not at all, 3 the name begins with it, 2 a word of it does, 1 it is somewhere, or in the other words it goes by.</summary>
        public static int Nota(string nome, string outras, string pedido)
        {
            string n = Simples(nome), q = Simples(pedido); if (q.Length == 0) return 1;
            if (n.StartsWith(q, StringComparison.Ordinal)) return 3;
            if (n.Contains(" " + q)) return 2;
            if (q.Length > 1 && n.Contains(q)) return 1;
            foreach (string o in Simples(outras).Split(' ')) if (o.Length > 0 && o.StartsWith(q, StringComparison.Ordinal)) return 1;
            return 0;
        }

        /// <summary>"Ana: até já" is who and what; a colon far on, or in an hour (10:30), is part of the sentence.</summary>
        public static Linha Partir(string s)
        {
            s = (s ?? string.Empty).Replace('\n', ' ').Trim(); int c = s.IndexOf(": ", StringComparison.Ordinal);
            return c > 0 && c <= 40 ? new Linha { Quem = s.Substring(0, c), Que = s.Substring(c + 2).Trim() } : new Linha { Quem = s, Que = string.Empty };
        }

        /// <summary>The weather as the Aura leaves it, "14|glyph|chuva fraca|9|15|60": degrees, words, chance of rain. Null when it is not that.</summary>
        public static string[] Tempo(string s)
        {
            string[] p = (s ?? string.Empty).Split('|'); int g, r;
            if (p.Length < 6 || !int.TryParse(p[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out g)) return null;
            return new[] { g + "°", p[2].Trim(), int.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out r) && r >= 40 ? r.ToString(CultureInfo.InvariantCulture) : string.Empty };
        }

        /// <summary>A mark of what an app said, the same in every run, that does not hold the words: "seen" is about them, not about when the file was written.</summary>
        public static long Marca(int count, IEnumerable<string> lines)
        {
            ulong h = 14695981039346656037UL; foreach (char c in count + "\n" + string.Join("\n", lines)) h = unchecked((h ^ c) * 1099511628211UL);
            return unchecked((long)h);
        }

        /// <summary>What the Aura said of the weather holds six hours; of the next appointment, two and only on the same day.</summary>
        public static bool Vale(DateTimeOffset said, DateTimeOffset now, bool appointment) { double h = (now - said).TotalHours; return appointment ? h < 2 && said.LocalDateTime.Date == now.LocalDateTime.Date : h < 6; }

        public static string Ha(DateTimeOffset quando, DateTimeOffset agora)
        {
            TimeSpan t = agora - quando;
            if (t.TotalSeconds < 0 || t.TotalMinutes < 1) return "agora";
            return t.TotalMinutes < 60 ? (int)t.TotalMinutes + " min" : t.TotalHours < 24 ? (int)t.TotalHours + " h" : (int)t.TotalDays + " d";
        }

        /// <summary>The address that hands a question to the Aura. Long ones are cut: an address has a limit.</summary>
        public static string Pergunta(string s) { s = (s ?? string.Empty).Trim(); return "rocka-aura:?q=" + Uri.EscapeDataString(s.Length > 300 ? s.Substring(0, char.IsHighSurrogate(s[299]) ? 299 : 300) : s); }
    }
}

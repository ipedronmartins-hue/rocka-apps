using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Rocka
{
    /// <summary>One thing found: what it is, the words around what was asked, when it is from (Unix seconds, 0 for never) and the address that opens it.</summary>
    public sealed class Achado { public string Titulo = string.Empty, Diz = string.Empty, Abre = string.Empty; public long Quando; }

    /// <summary>
    /// How the one search reads a text (docs/pesquisa-resposta-video.md): every word asked has to be there, in any order, whatever the
    /// capitals and accents. The same in every app. Nothing of Windows in it (tests/Procura.Tests).
    /// </summary>
    public static class Achar
    {
        public const int Most = 20;

        // letter by letter, so that a place in the folded text is the same place in the original
        private static readonly char[] Table = MakeTable();
        private static char[] MakeTable()
        {
            char[] t = new char[0x250];
            for (int i = 0; i < t.Length; i++)
            {
                char c = char.ToLowerInvariant((char)i);
                if (i >= 0xC0 && char.IsLetter(c)) { string d = c.ToString().Normalize(NormalizationForm.FormD); if (d.Length > 1 && char.IsLetter(d[0])) c = d[0]; }
                t[i] = c;
            }
            return t;
        }

        public static string Simples(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            char[] r = new char[s.Length];
            for (int i = 0; i < r.Length; i++) { char c = s[i]; r[i] = c < Table.Length ? Table[c] : char.ToLowerInvariant(c); }
            return new string(r);
        }

        /// <summary>The words asked; none when there is too little to look for (one letter would find everything).</summary>
        public static string[] Palavras(string asked)
        {
            string[] w = Simples((asked ?? string.Empty).Normalize(NormalizationForm.FormC)).Split(new[] { ' ', '\t', '\r', '\n', ',', ';', '"', '“', '”', '?', '!' }, StringSplitOptions.RemoveEmptyEntries).Distinct().Take(8).ToArray();
            return w.Sum(x => x.Length) < 2 ? new string[0] : w;
        }

        public static bool Tem(string text, string[] words)
        {
            if (words.Length == 0 || string.IsNullOrEmpty(text)) return false;
            string s = Simples(text);
            foreach (string w in words) if (s.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        /// <summary>One line with the first word found in sight. The whole text when it is short.</summary>
        public static string Excerto(string text, string[] words, int most = 110)
        {
            string flat = (text ?? string.Empty).Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
            if (flat.Length <= most) return flat;
            string s = Simples(flat); int at = -1;
            foreach (string w in words) { int i = s.IndexOf(w, StringComparison.Ordinal); if (i >= 0 && (at < 0 || i < at)) at = i; }
            int from = at <= most / 3 ? 0 : at - most / 3;
            if (from > 0) { int gap = flat.IndexOf(' ', from); if (gap >= 0 && gap < at) from = gap + 1; }
            // never half of a symbol made of two characters
            if (from > 0 && char.IsLowSurrogate(flat[from])) from--;
            int to = Math.Min(flat.Length, from + most); if (to < flat.Length && char.IsLowSurrogate(flat[to])) to--;
            return (from > 0 ? "…" : string.Empty) + flat.Substring(from, to - from).Trim() + (to < flat.Length ? "…" : string.Empty);
        }

        private static readonly string[] Questions = { "quem", "como", "quando", "quanto", "quantos", "quantas", "quanta", "qual", "quais", "porque", "onde", "what", "who", "how", "when", "why", "where", "which", "que", "o" };

        /// <summary>Whether it reads as a question for the Internet and not as something kept in the phone: long, or beginning as a question does.</summary>
        public static bool Pergunta(string asked)
        {
            string raw = (asked ?? string.Empty).Trim(); string[] w = Palavras(raw);
            if (w.Length == 0) return true;
            return raw.EndsWith("?", StringComparison.Ordinal) || w.Length > 4 || w.Length > 2 && Questions.Contains(w[0]);
        }
    }
}

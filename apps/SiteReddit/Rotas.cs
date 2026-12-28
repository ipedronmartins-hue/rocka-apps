using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Navegador
{
    /// <summary>The pages of Reddit's site this app is asked for from outside. No Windows here: tests/Reddit.Tests runs it on the PC.</summary>
    internal static class Rotas
    {
        internal const string Site = "https://www.reddit.com/";

        /// <summary>rocka-reddit:?post=id (the Social app and the Aura) and ?sub=name; anything else is no page, and the app just opens.</summary>
        internal static string DaLigacao(string link)
        {
            int at = (link ?? string.Empty).IndexOf('?');
            if (at < 0) return string.Empty;
            foreach (string part in link.Substring(at + 1).Split('&'))
            {
                string v = part.Substring(part.IndexOf('=') + 1);
                if (part.StartsWith("post=", StringComparison.Ordinal) && Regex.IsMatch(v, "^[A-Za-z0-9]{4,12}$")) return Site + "comments/" + v + "/";
                if (part.StartsWith("sub=", StringComparison.Ordinal) && Regex.IsMatch(v, "^[A-Za-z0-9_]{2,21}$")) return Site + "r/" + v + "/";
            }
            return string.Empty;
        }

        /// <summary>The page to write a post, with what was shared already in it. Nothing is posted by opening it.</summary>
        internal static string Publicar(string title, string link, string text)
        {
            List<string> q = new List<string>();
            string web = Endereco(link) ?? Endereco(text);
            if (web != null) { q.Add("type=LINK"); q.Add("url=" + Uri.EscapeDataString(web)); }
            else if (!string.IsNullOrWhiteSpace(text)) { q.Add("type=TEXT"); q.Add("text=" + Corta(text.Trim(), 4000)); }
            if (!string.IsNullOrWhiteSpace(title)) q.Add("title=" + Corta(title.Trim(), 1800, 300));
            return Site + "submit" + (q.Count == 0 ? string.Empty : "?" + string.Join("&", q));
        }

        // a text that is only an address is a link; an address among words stays in the text
        private static string Endereco(string s)
        {
            Uri u;
            s = (s ?? string.Empty).Trim();
            return s.IndexOfAny(new[] { ' ', '\n', '\r', '\t' }) < 0 && Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") ? u.AbsoluteUri : null;
        }

        // written for an address and never longer than it can take: a Cyrillic letter is six characters there, an emoji twelve and never cut in half
        private static string Corta(string s, int most, int letters = int.MaxValue)
        {
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length;)
            {
                int n = char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
                if (i + n > letters) break;
                string e = n == 1 && char.IsSurrogate(s[i]) ? string.Empty : Uri.EscapeDataString(s.Substring(i, n));   // half an emoji is left out
                if (b.Length + e.Length > most) break;
                b.Append(e);
                i += n;
            }
            return b.ToString();
        }
    }
}

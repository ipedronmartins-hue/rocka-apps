using System;
using System.Collections.Generic;
using System.Globalization;

namespace Rocka
{
    /// <summary>The addresses the system's own apps answered to (mailto:, bingmaps:, ms-drive-to:…), read for our apps. No Windows types: tests/Enderecos.Tests runs it on the PC.</summary>
    public static class Enderecos
    {
        /// <summary>{to, cc, bcc, subject, body} of a mailto: address (RFC 6068). Null when it is not one. Any page can write one, so it only fills the form.</summary>
        public static string[] Correio(string link)
        {
            if (link == null || !link.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return null;
            string rest = link.Substring(7); int h = rest.IndexOf('#'); if (h >= 0) rest = rest.Substring(0, h);
            int q = rest.IndexOf('?'); string[] r = { Line(Open(q < 0 ? rest : rest.Substring(0, q))), "", "", "", "" };
            if (q < 0) return r;
            foreach (string part in rest.Substring(q + 1).Replace("&amp;", "&").Split('&'))
            {
                int e = part.IndexOf('='); if (e <= 0) continue;
                string v = Open(part.Substring(e + 1));
                switch (part.Substring(0, e).ToLowerInvariant())
                {
                    case "to": r[0] = r[0].Length == 0 ? Line(v) : r[0] + ", " + Line(v); break;
                    case "cc": r[1] = Line(v); break;
                    case "bcc": r[2] = Line(v); break;
                    case "subject": r[3] = Line(v); break;
                    case "body": v = v.Replace("\r\n", "\n"); r[4] = v.Length > 20000 ? v.Substring(0, 20000) : v; break;
                }
            }
            return r;
        }

        /// <summary>The same place as a geo: address, which the Mapas reads: from bingmaps:, maps:, ms-drive-to: and ms-walk-to:. "geo:0,0" when there is no place in it.</summary>
        public static string Mapa(string link)
        {
            if (string.IsNullOrEmpty(link)) return "geo:0,0";
            if (link.StartsWith("geo:", StringComparison.OrdinalIgnoreCase)) return link;
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); int q = link.IndexOf('?');
            if (q >= 0) foreach (string part in link.Substring(q + 1).Split('&')) { int e = part.IndexOf('='); if (e > 0) d[part.Substring(0, e)] = Open(part.Substring(e + 1).Replace('+', ' ')); }
            string a, b, name;
            if (d.TryGetValue("destination.latitude", out a) && d.TryGetValue("destination.longitude", out b)) { d.TryGetValue("destination.name", out name); string g = Geo(a, b, name); if (g != null) return g; }
            // collection=point.<lat>_<lon>_<name> ; rtp=<from>~<to>, each pos.<lat>_<lon>_<name> or adr.<address>
            if (d.TryGetValue("collection", out a)) { string g = Point(a.Split('~')[0]); if (g != null) return g; }
            if (d.TryGetValue("rtp", out a)) { string[] w = a.Split('~'); string g = Point(w[w.Length - 1]); if (g != null) return g; }
            foreach (string k in new[] { "where", "q" }) if (d.TryGetValue(k, out a) && a.Trim().Length > 0) return "geo:0,0?q=" + Uri.EscapeDataString(a.Trim());
            if (d.TryGetValue("cp", out a)) { string[] c = a.Split('~'); string g = c.Length == 2 ? Geo(c[0], c[1], null) : null; if (g != null) return g; }
            return "geo:0,0";
        }

        private static string Point(string s)
        {
            if (s.StartsWith("adr.", StringComparison.OrdinalIgnoreCase)) return s.Length > 4 ? "geo:0,0?q=" + Uri.EscapeDataString(s.Substring(4)) : null;
            if (s.StartsWith("point.", StringComparison.OrdinalIgnoreCase)) s = s.Substring(6); else if (s.StartsWith("pos.", StringComparison.OrdinalIgnoreCase)) s = s.Substring(4); else return null;
            string[] p = s.Split('_'); return p.Length < 2 ? null : Geo(p[0], p[1], p.Length > 2 ? p[2] : null);
        }

        private static string Geo(string lat, string lon, string name)
        {
            double a, b; CultureInfo i = CultureInfo.InvariantCulture;
            if (!double.TryParse(lat, NumberStyles.Float, i, out a) || !double.TryParse(lon, NumberStyles.Float, i, out b) || !(Math.Abs(a) <= 90) || !(Math.Abs(b) <= 180)) return null;
            string at = a.ToString("0.######", i) + "," + b.ToString("0.######", i);
            return string.IsNullOrWhiteSpace(name) ? "geo:" + at : "geo:0,0?q=" + at + "(" + Uri.EscapeDataString(name.Trim()) + ")";
        }

        private static string Open(string s) { try { return Uri.UnescapeDataString(s); } catch (Exception) { return s; } }
        private static string Line(string s) { s = s.Replace('\r', ' ').Replace('\n', ' ').Trim(); return s.Length > 1000 ? s.Substring(0, 1000) : s; }
    }
}

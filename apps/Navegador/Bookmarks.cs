using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Navegador
{
    /// <summary>
    /// The favourites as the file every browser reads and writes (Firefox, Chrome, Edge, Opera: "bookmarks.html"). Here there is one level
    /// of folders: one inside another comes in as "Outer / Inner".
    /// </summary>
    internal static class Bookmarks
    {
        internal sealed class Row { public string Folder = string.Empty, Title = string.Empty, Url; public long Seconds; }   // no Url: the folder itself

        private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.Singleline;
        private static readonly Regex Parts = new Regex(@"<h3\b([^>]*)>(.*?)</h3\s*>|<(/?)dl\b[^>]*>|<a\b([^>]*)>(.*?)</a\s*>", Loose);
        private static readonly Regex Href = new Regex(@"\bhref\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", Loose);
        private static readonly Regex Added = new Regex(@"\badd_date\s*=\s*[""']?(\d{9,11})\b", Loose);
        private static readonly Regex Bar = new Regex(@"\bpersonal_toolbar_folder\s*=\s*[""']?true", Loose);

        public static List<Row> Read(string html)
        {
            List<Row> all = new List<Row>();
            List<string> inside = new List<string>();   // one per open <DL>; empty for the outer one and the favourites bar
            string next = string.Empty;
            foreach (Match m in Parts.Matches(html ?? string.Empty))
            {
                if (m.Value.StartsWith("<h3", StringComparison.OrdinalIgnoreCase))
                {
                    next = Bar.IsMatch(m.Groups[1].Value) ? string.Empty : Words(m.Groups[2].Value);
                    string whole = Path(inside, next);
                    if (next.Length > 0 && !all.Any(r => r.Url == null && r.Folder == whole)) all.Add(new Row { Folder = whole });
                }
                else if (m.Value.StartsWith("<a", StringComparison.OrdinalIgnoreCase))
                {
                    Match h = Href.Match(m.Groups[4].Value);
                    string url = h.Success ? WebUtility.HtmlDecode(h.Groups[1].Value + h.Groups[2].Value + h.Groups[3].Value).Trim() : string.Empty;
                    if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;   // scripts, places inside the other browser
                    Match d = Added.Match(m.Groups[4].Value);
                    all.Add(new Row { Folder = Path(inside, string.Empty), Title = Words(m.Groups[5].Value), Url = url, Seconds = d.Success ? long.Parse(d.Groups[1].Value) : 0 });
                }
                else if (m.Groups[3].Value.Length == 0) { inside.Add(next); next = string.Empty; }
                else if (inside.Count > 0) inside.RemoveAt(inside.Count - 1);
            }
            return all;
        }

        private static string Path(List<string> inside, string last) { return string.Join(" / ", inside.Concat(new[] { last }).Where(s => s.Length > 0)); }

        private static string Words(string html) { return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", string.Empty)), @"\s+", " ").Trim(); }

        public static string Write(IEnumerable<Row> rows)
        {
            List<Row> all = rows.ToList();
            StringBuilder b = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1>\r\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\r\n<TITLE>Bookmarks</TITLE>\r\n<H1>Bookmarks</H1>\r\n<DL><p>\r\n");
            foreach (Row f in all.Where(r => r.Url == null))
            {
                b.Append("    <DT><H3>").Append(Esc(f.Folder)).Append("</H3>\r\n    <DL><p>\r\n");
                foreach (Row r in all.Where(r => r.Url != null && r.Folder == f.Folder)) Link(b, "        ", r);
                b.Append("    </DL><p>\r\n");
            }
            HashSet<string> known = new HashSet<string>(all.Where(r => r.Url == null).Select(r => r.Folder));
            foreach (Row r in all.Where(r => r.Url != null && !known.Contains(r.Folder))) Link(b, "    ", r);
            return b.Append("</DL><p>\r\n").ToString();
        }

        private static void Link(StringBuilder b, string pad, Row r)
        {
            b.Append(pad).Append("<DT><A HREF=\"").Append(Esc(r.Url)).Append('"');
            if (r.Seconds > 0) b.Append(" ADD_DATE=\"").Append(r.Seconds).Append('"');
            b.Append('>').Append(Esc(r.Title)).Append("</A>\r\n");
        }

        private static string Esc(string s) { return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }
    }
}

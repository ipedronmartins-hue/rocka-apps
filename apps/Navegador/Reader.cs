using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Web.Http;

namespace Navegador
{
    // one piece of an article: a paragraph, a heading, a quotation, a list item or a picture
    internal sealed class Piece
    {
        public string Kind;     // p, h, q, li, img
        public string Text;     // the words, or the address of the picture
        public string Alt;

        // how it looks on the page, for the PDF (page.js: pieces)
        public double Size, Wide;     // in the page's own units; a picture's share of the width
        public bool Bold, Italic, Under, GoesOn;
        public string Ink, Behind, Side, Mark;
        public System.Collections.Generic.List<string> Cells;
        public System.Collections.Generic.List<Piece> Runs;
    }

    internal sealed class Article
    {
        public string Title, Site, Url;
        public List<Piece> Pieces = new List<Piece>();
        public int Minutes { get { int words = Pieces.Where(p => p.Kind != "img").Sum(p => p.Text.Split(' ').Length); return Math.Max(1, (words + 199) / 200); } }
    }

    // The reading mode: the page is fetched as plain HTML (no scripts, no pictures but the article's own), the article is picked out of it
    // and handed to the screen as text. Nothing here draws a web page, so it costs a few megabytes where a page costs hundreds.
    internal static class Reader
    {
        private static readonly HttpClient Http = MakeClient();

        private static HttpClient MakeClient()
        {
            HttpClient c = new HttpClient();
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 10; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Mobile Safari/537.36");
            string l = "pt-PT";
            try { l = Windows.System.UserProfile.GlobalizationPreferences.Languages[0]; } catch (Exception) { }
            try { c.DefaultRequestHeaders.AcceptLanguage.ParseAdd(l + "," + l.Substring(0, 2) + ";q=0.9,en;q=0.7"); } catch (Exception) { }
            return c;
        }

        public static async Task<Article> LoadAsync(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return null;
            string html;
            using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20)))
            {
                HttpResponseMessage r = await Http.GetAsync(uri).AsTask(cts.Token);
                r.EnsureSuccessStatusCode();
                Windows.Storage.Streams.IBuffer body = await r.Content.ReadAsBufferAsync().AsTask(cts.Token);
                var type = r.Content.Headers.ContentType;
                html = Rocka.Letras.Ler(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(body), type == null ? null : type.CharSet);
            }
            if (html.Length > 3000000) html = html.Substring(0, 3000000);
            return await Task.Run(() => Extract(html, uri));   // a newspaper page is half a megabyte: read away from the screen
        }

        // ---- picking the article out of the page ----

        private static readonly Regex Junk = new Regex(@"<(script|style|noscript|svg|iframe|form|nav|aside|footer|button|select|template|dialog)\b[^>]*>.*?</\1\s*>|<!--.*?-->", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Block = new Regex(@"<(h[1-4]|p|blockquote|li)\b[^>]*>(.*?)</\1\s*>|<img\b([^>]*)>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Tags = new Regex(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex Space = new Regex(@"\s+", RegexOptions.Compiled);
        private static readonly Regex Anchor = new Regex(@"<a\b[^>]*>(.*?)</a\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // what the sites say about themselves in the middle of a story, not a part of it
        private static readonly Regex Noise = new Regex(@"^(?:Partilhar? (?:o )?artigo|Siga o (?:tópico|programa|autor)\b|Para poder usar esta funcionalidade\b|Vê mais .{2,30} no teu Discover|\d+ newsletters\b|Uma newsletter\b|As novidades da advocacia\b|O autor escreve segundo o Acordo\b|(?:Subscreva|Assine|Subscribe to|Sign up (?:for|to)) .{0,60}newsletter|Subscreva a newsletter|Gostou deste artigo\?|Precisa (?:de )?fazer login para|Veja todos os planos\b|Receba o melhor d|\{\s*(?:const|let|var|if)\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Breaks = new Regex(@"(?:<br\s*/?>\s*){1,}|</?(?:div|p|section|h[1-6]|li|ul|blockquote|figure|figcaption)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // a page that writes its story without paragraphs, only with line breaks (RTP): the long lines, in order
        private static void Loose(Article a, string region)
        {
            List<Piece> lines = new List<Piece>();
            foreach (string raw in Breaks.Split(region))
            {
                string text = Clean(raw);
                if (text.Length < 60 || Noise.IsMatch(text) || text == a.Title) continue;
                int linked = Anchor.Matches(raw).Cast<Match>().Sum(x => Clean(x.Groups[1].Value).Length);
                if (linked * 10 > text.Length * 6) continue;
                if (lines.Any(p => p.Text == text)) continue;
                lines.Add(new Piece { Kind = "p", Text = text });
            }
            if (lines.Sum(p => p.Text.Length) <= Words(a)) return;
            a.Pieces.RemoveAll(p => p.Kind != "img");
            a.Pieces.AddRange(lines);
        }

        private static int Words(Article a) { return a.Pieces.Where(p => p.Kind == "p" || p.Kind == "q" || p.Kind == "li").Sum(p => p.Text.Length); }

        private static string Clean(string html)
        {
            string s = Tags.Replace(Regex.Replace(html, @"<br\s*/?>", " ", RegexOptions.IgnoreCase), string.Empty);
            return Space.Replace(WebUtility.HtmlDecode(s), " ").Trim();
        }

        private static string Meta(string html, string key)
        {
            // closed by the same mark that opened it: a title often has the other one inside
            Match m = Regex.Match(html, "<meta\\b[^>]*(?:property|name)\\s*=\\s*[\"']" + Regex.Escape(key) + "[\"'][^>]*content\\s*=\\s*(?<q>[\"'])(?<v>.*?)\\k<q>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) m = Regex.Match(html, "<meta\\b[^>]*content\\s*=\\s*(?<q>[\"'])(?<v>(?:(?!\\k<q>).)*)\\k<q>[^>]*(?:property|name)\\s*=\\s*[\"']" + Regex.Escape(key) + "[\"']", RegexOptions.IgnoreCase);
            return m.Success ? WebUtility.HtmlDecode(m.Groups["v"].Value).Trim() : string.Empty;
        }

        private static string Attr(string tag, string name)
        {
            Match m = Regex.Match(tag, "\\b" + name + "\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)')", RegexOptions.IgnoreCase);
            return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim() : string.Empty;
        }

        // the longest <article> if there is one, else <main>, else the whole body
        private static string Region(string html, out bool narrowed)
        {
            narrowed = true;
            foreach (string tag in new[] { "article", "main" })
            {
                string best = null;
                foreach (Match m in Regex.Matches(html, "<" + tag + "\\b[^>]*>(.*?)</" + tag + "\\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
                    if (best == null || m.Groups[1].Length > best.Length) best = m.Groups[1].Value;
                if (best != null && Clean(best).Length > 600) return best;
            }
            narrowed = false;
            Match body = Regex.Match(html, @"<body\b[^>]*>(.*)</body\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            return body.Success ? body.Groups[1].Value : html;
        }

        public static Article Extract(string html, Uri baseUri)
        {
            Article a = new Article { Url = baseUri.AbsoluteUri };
            string titleTag = Regex.Match(html, @"<title\b[^>]*>(.*?)</title\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Groups[1].Value;
            a.Title = Meta(html, "og:title");
            if (a.Title.Length == 0) a.Title = Clean(titleTag);
            a.Site = Meta(html, "og:site_name");
            if (a.Site.Length == 0) a.Site = baseUri.Host.StartsWith("www.", StringComparison.Ordinal) ? baseUri.Host.Substring(4) : baseUri.Host;

            string cleaned = Junk.Replace(html, " ");
            bool narrowed;
            string region = Region(cleaned, out narrowed);
            string lead = Meta(html, "og:image");
            foreach (Match m in Block.Matches(region))
            {
                if (m.Groups[3].Success)
                {
                    if (a.Pieces.Count(p => p.Kind == "img") >= 8) continue;
                    string tag = m.Groups[3].Value;
                    string src = Attr(tag, "data-src");
                    if (src.Length == 0) src = Attr(tag, "src");
                    if (src.Length == 0 || src.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                    string low = src.ToLowerInvariant();
                    if (low.Contains("logo") || low.Contains("emoji") || low.Contains("icon") || low.Contains("sprite") || low.Contains("pixel") || low.Contains("avatar") || low.Contains("blank") || low.EndsWith(".svg", StringComparison.Ordinal) || low.EndsWith(".gif", StringComparison.Ordinal)) continue;
                    int width;
                    if (int.TryParse(Attr(tag, "width"), out width) && width < 200) continue;
                    Uri abs;
                    if (!Uri.TryCreate(baseUri, src, out abs)) continue;
                    a.Pieces.Add(new Piece { Kind = "img", Text = abs.AbsoluteUri, Alt = Attr(tag, "alt") });
                    continue;
                }
                string kind = m.Groups[1].Value.ToLowerInvariant();
                string inner = m.Groups[2].Value;
                string text = Clean(inner);
                if (text.Length == 0) continue;
                if (kind.StartsWith("h", StringComparison.Ordinal))
                {
                    if (text.Length > 160 || Noise.IsMatch(text)) continue;
                    // the title is shown at the top, so the page's own main heading is not repeated
                    if (kind == "h1") { if (a.Title.Length == 0) a.Title = text; continue; }
                    if (text.Length > 20 && a.Title.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    a.Pieces.Add(new Piece { Kind = "h", Text = text });
                    continue;
                }
                // a paragraph that is mostly links is a menu or a "read also", not the article
                int linked = Anchor.Matches(inner).Cast<Match>().Sum(x => Clean(x.Groups[1].Value).Length);
                if (text.Length > 0 && linked * 10 > text.Length * 6 && text.Length < 200) continue;
                int minimum = kind == "li" ? 25 : narrowed ? 40 : 90;
                if (text.Length < minimum || Noise.IsMatch(text) || text == a.Title) continue;
                a.Pieces.Add(new Piece { Kind = kind == "blockquote" ? "q" : kind, Text = text });
            }
            if (narrowed && Words(a) < 500) Loose(a, region);
            // the same sentence twice in a row (a pull quote) is shown once
            for (int i = a.Pieces.Count - 1; i > 0; i--)
                if (a.Pieces[i].Kind != "img" && a.Pieces[i].Text == a.Pieces[i - 1].Text) a.Pieces.RemoveAt(i);
            // after the last words come the headings of the site's own lists, the faces of who wrote it and the pictures of other stories
            while (a.Pieces.Count > 0 && (a.Pieces[a.Pieces.Count - 1].Kind == "h" || a.Pieces[a.Pieces.Count - 1].Kind == "img" && (lead.Length > 0 || a.Pieces.Count(p => p.Kind == "img") > 1))) a.Pieces.RemoveAt(a.Pieces.Count - 1);
            if (lead.Length > 0 && !a.Pieces.Any(p => p.Kind == "img"))
            {
                Uri abs;
                if (Uri.TryCreate(baseUri, lead, out abs)) a.Pieces.Insert(0, new Piece { Kind = "img", Text = abs.AbsoluteUri, Alt = string.Empty });
            }
            return Words(a) >= (narrowed ? 300 : 500) ? a : null;
        }
    }
}

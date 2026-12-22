using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.Web.Http;

namespace Reddit
{
    // Uma publicacao (ou um comentario) lida do feed Atom do Reddit. Sem login: o Reddit bloqueia a API normal
    // a clientes nao registados, mas os feeds .rss estao abertos.
    public class Post : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        private void Changed(params string[] names)
        {
            System.ComponentModel.PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) foreach (string n in names) h(this, new System.ComponentModel.PropertyChangedEventArgs(n));
        }

        /// <summary>When a touch last opened or closed a post in the list: the list's own touch, which opens the page, ignores that one.</summary>
        public static DateTime ToggledAt = DateTime.MinValue;

        private bool _open;
        private string _replies = "ver respostas";

        // in the list: the whole text and the picture, without leaving the list
        public bool Open
        {
            get { return _open; }
            set { _open = value; Changed("Preview", "PreviewLines", "MoreText", "BigVisibility", "ThumbVisibility"); }
        }

        public int PreviewLines { get { return _open ? 0 : 2; } }
        public bool CanOpen { get { return (Text ?? string.Empty).Length > 160 || !string.IsNullOrEmpty(ImageUrl); } }
        public string MoreText { get { return !CanOpen ? string.Empty : (_open ? "menos" : "mais"); } }
        public Visibility MoreVisibility { get { return CanOpen ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility BigVisibility { get { return _open && !string.IsNullOrEmpty(ImageUrl) ? Visibility.Visible : Visibility.Collapsed; } }

        // made when the opened row asks for it, at the width of the screen
        public Windows.UI.Xaml.Media.ImageSource BigImage
        {
            get
            {
                Uri u;
                if (!_open || string.IsNullOrEmpty(ImageUrl) || !Uri.TryCreate(ImageUrl, UriKind.Absolute, out u)) return null;
                return new Windows.UI.Xaml.Media.Imaging.BitmapImage(u) { DecodePixelWidth = 360, DecodePixelType = Windows.UI.Xaml.Media.Imaging.DecodePixelType.Logical };
            }
        }

        // in a list of comments: how deep the comment is, and what the line under it says about its replies
        public int Depth { get; set; }
        public bool RepliesShown { get; set; }
        public Thickness Indent { get { return new Thickness(Math.Min(Depth, 5) * 14, 6, 0, 6); } }
        public string RepliesText { get { return _replies; } set { _replies = value; Changed("RepliesText"); } }

        public string Id { get; set; }
        public string Sub { get; set; }
        public string Title { get; set; }
        public string Author { get; set; }
        public DateTimeOffset Updated { get; set; }
        public string ThumbUrl { get; set; }
        public string ImageUrl { get; set; }
        public string Text { get; set; }
        public string LinkUrl { get; set; }       // ligacao externa (vazia nas publicacoes so de texto)
        public string CommentsUrl { get; set; }

        public string Meta
        {
            get { return (string.IsNullOrEmpty(Sub) ? string.Empty : "r/" + Sub + " · ") + Author + " · " + RedditData.Age(Updated); }
        }

        public string Preview
        {
            get
            {
                if (string.IsNullOrEmpty(Text)) return string.Empty;
                if (_open) return Text.Trim();
                string flat = Regex.Replace(Text, @"\s+", " ").Trim();
                return flat.Length <= 160 ? flat : flat.Substring(0, 160) + "…";
            }
        }

        public Visibility PreviewVisibility { get { return Preview.Length == 0 ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ThumbVisibility { get { return string.IsNullOrEmpty(ThumbUrl) || (_open && !string.IsNullOrEmpty(ImageUrl)) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ImageVisibility { get { return string.IsNullOrEmpty(ImageUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility LinkVisibility { get { return string.IsNullOrEmpty(LinkUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility TextVisibility { get { return string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    public sealed class RedditException : Exception
    {
        public RedditException(string message) : base(message) { }
    }

    public static class RedditData
    {
        private const string UserAgent = "Mozilla/5.0 (compatible; WP81Reddit/1.0)";
        private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
        private static readonly XNamespace Media = "http://search.yahoo.com/mrss/";

        // ---------- subreddits guardados ----------

        private static readonly string[] Defaults =
        {
            "windowsphone", "Symbian", "LegacyJailbreak", "UBports", "portugal", "worldnews", "technology", "soccer", "cycling"
        };

        public static List<string> Subs()
        {
            object v;
            string stored = ApplicationData.Current.LocalSettings.Values.TryGetValue("subs", out v) ? v as string : null;
            if (string.IsNullOrEmpty(stored)) return new List<string>(Defaults);
            return stored.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        public static void SaveSubs(List<string> subs)
        {
            ApplicationData.Current.LocalSettings.Values["subs"] = string.Join("|", subs.ToArray());
        }

        /// <summary>"r/Windowsphone/" ou "/r/windowsphone" ou "windowsphone" dao sempre "windowsphone".</summary>
        public static string CleanSub(string raw)
        {
            string s = (raw ?? string.Empty).Trim().Trim('/');
            if (s.StartsWith("r/", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            return Regex.IsMatch(s, @"^[A-Za-z0-9_]{2,21}$") ? s : null;
        }

        // ---------- ordem ----------

        public static readonly string[] SortLabels = { "quente", "nova", "melhor da semana", "melhor do mês" };

        public static int Sort
        {
            get
            {
                object v;
                return ApplicationData.Current.LocalSettings.Values.TryGetValue("sort", out v) && v is int ? (int)v : 0;
            }
            set { ApplicationData.Current.LocalSettings.Values["sort"] = value; }
        }

        private static string SortPath()
        {
            switch (Sort)
            {
                case 1: return "new/.rss?";
                case 2: return "top/.rss?t=week&";
                case 3: return "top/.rss?t=month&";
                default: return ".rss?";
            }
        }

        // ---------- rede ----------

        private static Task<string> GetAsync(string url)
        {
            return FetchAsync(url, UserAgent, "o Reddit", true);
        }

        private static async Task<string> FetchAsync(string url, string userAgent, string who, bool retryWhenBusy)
        {
            using (HttpClient http = new HttpClient())
            using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
                for (int attempt = 0; ; attempt++)
                {
                    HttpResponseMessage resp;
                    try
                    {
                        resp = await http.GetAsync(new Uri(url)).AsTask(cts.Token);
                    }
                    catch (TaskCanceledException)
                    {
                        throw new RedditException(who + " não respondeu a tempo");
                    }
                    using (resp)
                    {
                        int code = (int)resp.StatusCode;
                        // o Reddit limita pedidos seguidos: espera um pouco e tenta outra vez antes de desistir
                        if (code == 429 && retryWhenBusy && attempt < 2) { await Task.Delay(3000); continue; }
                        if (code == 429) throw new RedditException(who + " pediu para esperar (demasiados pedidos); tenta daqui a um minuto");
                        if (code == 404 || code == 403) throw new RedditException("esta página não existe, é privada ou não deixa ler");
                        if (!resp.IsSuccessStatusCode) throw new RedditException(who + " respondeu com o erro " + code);
                        return await resp.Content.ReadAsStringAsync();
                    }
                }
            }
        }

        // ---------- respostas a um comentario ----------

        /// <summary>O feed de um comentario traz a publicacao, o comentario e as respostas a esse comentario.
        /// Devolve o comentario (primeiro) seguido das respostas.</summary>
        public static async Task<List<Post>> LoadThreadAsync(string commentUrl)
        {
            string xml = await GetAsync(commentUrl.TrimEnd('/') + "/.rss?limit=100");
            return ParseFeed(xml, null).Where(p => p.Id != null && p.Id.StartsWith("t1_", StringComparison.Ordinal)).ToList();
        }

        // ---------- modo de leitura: o artigo da ligacao, so com o texto ----------

        public sealed class Article
        {
            public string Title;
            public List<string> Paragraphs = new List<string>();
        }

        public static async Task<Article> ReadArticleAsync(string url)
        {
            string html = await FetchAsync(url, "Mozilla/5.0 (Linux; Android 10; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Mobile Safari/537.36", "o site", false);
            Article a = new Article();

            Match title = Regex.Match(html, "<meta[^>]+property=[\"']og:title[\"'][^>]+content=[\"']([^\"']+)", RegexOptions.IgnoreCase);
            if (!title.Success) title = Regex.Match(html, "<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            a.Title = title.Success ? System.Net.WebUtility.HtmlDecode(Regex.Replace(title.Groups[1].Value, @"\s+", " ")).Trim() : url;

            // fora o que nao e conteudo
            string h = Regex.Replace(html, @"<(script|style|noscript|nav|header|footer|aside|form|svg|iframe|button)\b[^>]*>.*?</\1>", string.Empty, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            h = Regex.Replace(h, @"<!--.*?-->", string.Empty, RegexOptions.Singleline);

            // o maior bloco <article> (ou <main>, ou a pagina toda)
            string region = null;
            foreach (Match m in Regex.Matches(h, @"<(article|main)\b[^>]*>(.*?)</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
                if (region == null || m.Groups[2].Length > region.Length) region = m.Groups[2].Value;
            if (region == null) region = h;

            int total = 0;
            foreach (Match m in Regex.Matches(region, @"<(p|h1|h2|h3|li|blockquote)\b[^>]*>(.*?)</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            {
                string tag = m.Groups[1].Value.ToLowerInvariant();
                string text = System.Net.WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, @"<[^>]+>", string.Empty));
                text = Regex.Replace(text.Replace("​", string.Empty), @"\s+", " ").Trim();
                bool heading = tag.StartsWith("h", StringComparison.Ordinal);
                if (text.Length < (heading ? 3 : 40)) continue;
                if (tag == "li") text = "• " + text;
                a.Paragraphs.Add(text);
                total += text.Length;
                if (total > 40000) break;
            }
            if (a.Paragraphs.Count == 0) throw new RedditException("não encontrei texto para ler nesta página (usa 'abrir ligação')");
            return a;
        }

        public static async Task<List<Post>> LoadSubAsync(string sub)
        {
            string xml = await GetAsync("https://www.reddit.com/r/" + sub + "/" + SortPath() + "limit=30");
            return ParseFeed(xml, sub);
        }

        /// <summary>Os comentarios de uma publicacao (o primeiro item do feed e a propria publicacao e salta-se).</summary>
        public static async Task<List<Post>> LoadCommentsAsync(string commentsUrl)
        {
            string url = commentsUrl.TrimEnd('/') + "/.rss?sort=top&limit=100";   // os melhores primeiro
            string xml = await GetAsync(url);
            List<Post> all = ParseFeed(xml, null);
            return all.Where(p => p.Id != null && p.Id.StartsWith("t1_", StringComparison.Ordinal)).ToList();
        }

        // ---------- leitura do Atom ----------

        private static List<Post> ParseFeed(string xml, string sub)
        {
            XDocument doc;
            try { doc = XDocument.Parse(xml); }
            catch (Exception) { throw new RedditException("resposta inesperada do Reddit (talvez um portal de rede)"); }

            List<Post> list = new List<Post>();
            foreach (XElement e in doc.Descendants(Atom + "entry"))
            {
                Post p = new Post();
                p.Id = (string)e.Element(Atom + "id");
                p.Sub = sub;
                p.Title = WebUtilityDecode((string)e.Element(Atom + "title"));
                XElement author = e.Element(Atom + "author");
                string name = author == null ? null : (string)author.Element(Atom + "name");
                p.Author = string.IsNullOrEmpty(name) ? "?" : name.TrimStart('/');
                DateTimeOffset when;
                p.Updated = DateTimeOffset.TryParse((string)e.Element(Atom + "updated"), out when) ? when : DateTimeOffset.Now;

                XElement link = e.Elements(Atom + "link").FirstOrDefault();
                p.CommentsUrl = link == null ? null : (string)link.Attribute("href");

                XElement thumb = e.Element(Media + "thumbnail");
                p.ThumbUrl = thumb == null ? null : (string)thumb.Attribute("url");

                string html = (string)e.Element(Atom + "content") ?? string.Empty;
                p.Text = HtmlToText(html);
                p.LinkUrl = ExternalLink(html, p.CommentsUrl);
                p.ImageUrl = ImageOf(p.LinkUrl);
                list.Add(p);
            }
            return list;
        }

        private static string ExternalLink(string html, string commentsUrl)
        {
            Match m = Regex.Match(html, "<span><a href=\"([^\"]+)\">\\[link\\]</a></span>");
            if (!m.Success) return null;
            string url = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
            return url == commentsUrl ? null : url;
        }

        private static string ImageOf(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            // so formatos que o 8.1 mostra (nada de WebP nem GIF animado)
            return Regex.IsMatch(url, @"\.(jpe?g|png)(\?.*)?$", RegexOptions.IgnoreCase) ? url : null;
        }

        private static string WebUtilityDecode(string s)
        {
            return s == null ? string.Empty : System.Net.WebUtility.HtmlDecode(s);
        }

        public static string HtmlToText(string html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string h = Regex.Replace(html, @"<!--.*?-->", string.Empty, RegexOptions.Singleline);
            Match md = Regex.Match(h, "<div class=\"md\">(.*?)</div>", RegexOptions.Singleline);
            if (!md.Success) return string.Empty;   // sem corpo (publicacao so com ligacao ou imagem)
            h = md.Groups[1].Value;
            h = Regex.Replace(h, @"<li[^>]*>", "\n• ", RegexOptions.IgnoreCase);
            h = Regex.Replace(h, @"</(p|h\d|li|blockquote|pre|ul|ol)>|<br\s*/?>", "\n", RegexOptions.IgnoreCase);
            h = Regex.Replace(h, @"<[^>]+>", string.Empty);
            h = System.Net.WebUtility.HtmlDecode(h).Replace("​", string.Empty);
            h = Regex.Replace(h, @"[ \t]+\n", "\n");
            h = Regex.Replace(h, @"\n{3,}", "\n\n");
            return h.Trim();
        }

        // ---------- tempo ----------

        public static string Age(DateTimeOffset when)
        {
            TimeSpan d = DateTimeOffset.Now - when;
            if (d.TotalMinutes < 1) return Rocka.Lang.L("agora");
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " min";
            if (d.TotalHours < 24) return (int)d.TotalHours + " h";
            if (d.TotalDays < 30) return (int)d.TotalDays + " d";
            if (d.TotalDays < 365) return (int)(d.TotalDays / 30) + " m";
            return (int)(d.TotalDays / 365) + " a";
        }
    }
}

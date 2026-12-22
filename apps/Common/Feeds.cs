using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Rocka
{
    /// <summary>One headline of a news feed, as the apps keep and show it.</summary>
    public sealed class Noticia
    {
        public string Title = string.Empty;
        public string Source = string.Empty;
        public string Link = string.Empty;
        public DateTimeOffset Date;
        public string Summary = string.Empty;
        public string Thumb = string.Empty;

        /// <summary>A Google News address leads to a page of Google's that only a browser can follow: the story cannot be read inside the app.</summary>
        public bool Outside { get { return Link.StartsWith("https://news.google.com/", StringComparison.OrdinalIgnoreCase); } }

        internal JsonObject ToJson()
        {
            JsonObject o = new JsonObject();
            o["t"] = JsonValue.CreateStringValue(Title);
            o["s"] = JsonValue.CreateStringValue(Source);
            o["l"] = JsonValue.CreateStringValue(Link);
            o["d"] = JsonValue.CreateNumberValue(Date.ToUnixTimeSeconds());
            o["m"] = JsonValue.CreateStringValue(Summary);
            o["i"] = JsonValue.CreateStringValue(Thumb);
            return o;
        }

        internal static Noticia FromJson(JsonObject o)
        {
            return new Noticia
            {
                Title = o.GetNamedString("t", string.Empty), Source = o.GetNamedString("s", string.Empty), Link = o.GetNamedString("l", string.Empty),
                Date = DateTimeOffset.FromUnixTimeSeconds((long)o.GetNamedNumber("d", 0)), Summary = o.GetNamedString("m", string.Empty), Thumb = o.GetNamedString("i", string.Empty),
            };
        }
    }

    /// <summary>
    /// RSS and Atom feeds read the way the Cortana reads them (same clean-up of titles, summaries and pictures), for the apps that show
    /// news. Each feed is { source, address }; an empty source means Google News, whose titles end in " - Publisher".
    /// </summary>
    public static class Feeds
    {
        private static readonly HttpClient Http = MakeClient();

        private static HttpClient MakeClient()
        {
            HttpClient c = new HttpClient();
            c.DefaultRequestHeaders.UserAgent.TryParseAdd("Mozilla/5.0 (Windows Phone 10.0; Android 6.0.1; Microsoft; Lumia 950) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/52.0.2743.116 Mobile Safari/537.36 Edge/15.15063");
            return c;
        }

        /// <summary>A Google News search in Portuguese of Portugal: what the papers say about one club or one name.</summary>
        public static string Google(string words)
        {
            return "https://news.google.com/rss/search?q=" + Uri.EscapeDataString(words) + "&hl=pt-PT&gl=PT&ceid=PT:pt-150";
        }

        // Only papers whose stories open as text inside the app (checked 22/12/2026, over TLS 1.2 as the phone does). Not here: Google News
        // (its links only open in a browser), JN and O Jogo (their feeds are gone), Notícias ao Minuto (3 MB each time), Expresso (no text).
        public static readonly string[][] Portugal =
        {
            new[] { "Observador", "https://observador.pt/feed/" },
            new[] { "Público", "https://feeds.feedburner.com/PublicoRSS" },
            new[] { "RTP Notícias", "https://www.rtp.pt/noticias/rss" },
            new[] { "CNN Portugal", "https://cnnportugal.iol.pt/rss" },
            new[] { "ECO", "https://eco.sapo.pt/feed/" },
        };

        public static readonly string[][] Desporto =
        {
            new[] { "Record", "https://www.record.pt/rss" },
            new[] { "Maisfutebol", "https://maisfutebol.iol.pt/rss" },
            new[] { "A Bola", "https://www.abola.pt/rss-articles.xml" },
            new[] { "zerozero", "https://www.zerozero.pt/rss/noticias.php" },
            new[] { "RTP Desporto", "https://www.rtp.pt/noticias/rss/desporto" },
            new[] { "Bola na Rede", "https://bolanarede.pt/feed/" },
        };

        /// <summary>Every feed at once; what has come after eight seconds is what is shown. Newest first, the same story once.</summary>
        /// <param name="perFeed">How many of each feed count: its newest. A search among them wants more than a page does.</param>
        public static async Task<List<Noticia>> ReadAsync(string[][] feeds, int max, int perFeed = 20)
        {
            Task<List<Noticia>>[] tasks = feeds.Select(f => OneAsync(f[0], f[1], perFeed)).ToArray();
            await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(8000));
            List<Noticia> merged = new List<Noticia>();
            HashSet<string> seen = new HashSet<string>();
            foreach (Noticia n in tasks.Where(t => t.Status == TaskStatus.RanToCompletion).SelectMany(t => t.Result).OrderByDescending(n => n.Date))
            {
                string key = Regex.Replace(n.Title.ToLowerInvariant(), @"[^a-z0-9]", string.Empty);
                if (key.Length > 28) key = key.Substring(0, 28);
                if (seen.Add(key)) merged.Add(n);
                if (merged.Count >= max) break;
            }
            return merged;
        }

        public static string Pack(IEnumerable<Noticia> list)
        {
            JsonArray a = new JsonArray();
            foreach (Noticia n in list) a.Add(n.ToJson());
            return a.Stringify();
        }

        public static List<Noticia> Unpack(string json)
        {
            List<Noticia> list = new List<Noticia>();
            JsonArray a;
            if (string.IsNullOrEmpty(json) || !JsonArray.TryParse(json, out a)) return list;
            foreach (IJsonValue v in a) if (v.ValueType == JsonValueType.Object) list.Add(Noticia.FromJson(v.GetObject()));
            return list;
        }

        /// <summary>The text of an address, with a deadline (a feed that hangs does not hold the page).</summary>
        public static async Task<string> GetAsync(string url, int seconds = 10)
        {
            using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds)))
            {
                HttpResponseMessage r = await Http.GetAsync(new Uri(url)).AsTask(cts.Token);
                r.EnsureSuccessStatusCode();
                Windows.Storage.Streams.IBuffer body = await r.Content.ReadAsBufferAsync();
                var type = r.Content.Headers.ContentType;
                return Letras.Ler(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(body), type == null ? null : type.CharSet);
            }
        }

        private static async Task<List<Noticia>> OneAsync(string source, string url, int count)
        {
            try
            {
                string xml = await GetAsync(url);
                return await Task.Run(() => Parse(source, xml).OrderByDescending(n => n.Date).Take(count).ToList());
            }
            catch (Exception) { return new List<Noticia>(); }
        }

        private static List<Noticia> Parse(string source, string xml)
        {
            List<Noticia> found = new List<Noticia>();
            XDocument doc = XDocument.Parse(xml);
            foreach (XElement item in doc.Descendants().Where(x => x.Name.LocalName == "item" || x.Name.LocalName == "entry").Take(400))
            {
                string title = Child(item, "title");
                string from = source;
                bool google = source.Length == 0;
                if (google)
                {
                    int cut = title.LastIndexOf(" - ", StringComparison.Ordinal);
                    if (cut > 0) { from = title.Substring(cut + 3).Trim(); title = title.Substring(0, cut).Trim(); }
                    else from = "Google Notícias";
                }
                DateTimeOffset date;
                string pub = Child(item, "pubDate", "published", "updated", "date");
                if (string.IsNullOrEmpty(pub) || !DateTimeOffset.TryParse(pub, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) date = DateTimeOffset.Now;
                string link = Child(item, "link");
                if (link.Length == 0)
                {
                    XElement l = item.Elements().FirstOrDefault(x => x.Name.LocalName == "link" && (string)x.Attribute("href") != null && ((string)x.Attribute("rel") == null || (string)x.Attribute("rel") == "alternate"));
                    if (l != null) link = (string)l.Attribute("href");
                }
                string html = Child(item, "encoded", "description", "summary", "content");
                string clean = Decode(title);
                if (clean.Length == 0 || Regex.IsMatch(link, @"^https://www\.(?:rtp\.pt/.*_v\d+$|abola\.pt/video/)")) continue;   // videos listed among the news: nothing to read
                found.Add(new Noticia
                {
                    Title = clean, Source = from, Link = link, Date = date,
                    Summary = google ? string.Empty : SummaryOf(Child(item, "description", "summary", "encoded", "content"), clean),
                    Thumb = google ? string.Empty : ThumbOf(item, html),
                });
            }
            return found;
        }

        private static string Child(XElement item, params string[] names)
        {
            foreach (string n in names)
            {
                XElement e = item.Elements().FirstOrDefault(x => x.Name.LocalName == n);
                if (e != null && e.Value.Trim().Length > 0) return e.Value.Trim();
            }
            return string.Empty;
        }

        private static readonly Regex ImgSrc = new Regex("<img\\b[^>]*?(?:data-src|src)\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex Tags = new Regex("<[^>]+>");

        private static bool Picture(string url, string type, string medium)
        {
            if (string.IsNullOrEmpty(url)) return false;
            string low = url.ToLowerInvariant();
            if (low.Contains("logo") || low.Contains("emoji") || low.Contains("icon") || low.Contains("pixel") || low.EndsWith(".svg", StringComparison.Ordinal) || low.EndsWith(".gif", StringComparison.Ordinal)) return false;
            if ((type ?? string.Empty).StartsWith("image", StringComparison.OrdinalIgnoreCase) || medium == "image") return true;
            return Regex.IsMatch(low, @"\.(jpe?g|png|webp)(\?|$)");
        }

        private static string ThumbOf(XElement item, string html)
        {
            foreach (XElement e in item.Descendants())
            {
                string n = e.Name.LocalName;
                if (n != "thumbnail" && n != "content" && n != "enclosure" && n != "image") continue;
                string url = (string)e.Attribute("url") ?? (string)e.Attribute("href");
                if (n == "image" && string.IsNullOrEmpty(url) && e.Value.StartsWith("http", StringComparison.Ordinal)) url = e.Value.Trim();
                if (n == "thumbnail" ? !string.IsNullOrEmpty(url) : Picture(url, (string)e.Attribute("type"), (string)e.Attribute("medium"))) return url;
            }
            Match m = ImgSrc.Match(html ?? string.Empty);
            return m.Success && Picture(m.Groups[1].Value, null, null) ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) : string.Empty;
        }

        private static string SummaryOf(string html, string title)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string s = Decode(Tags.Replace(Decode(html), " "));
            foreach (string tail in new[] { "The post ", "Continuar a ler", "Continue a ler", "Leia mais", "Read more", "Ler mais", "[…]", "[&#8230;]", "Saiba mais" })
            {
                int cut = s.IndexOf(tail, StringComparison.OrdinalIgnoreCase);
                if (cut > 40) s = s.Substring(0, cut);
            }
            s = s.Trim();
            if (s.Length > 400) s = s.Substring(0, 400).TrimEnd() + "\u2026";
            string a = Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]", string.Empty);
            string b = Regex.Replace((title ?? string.Empty).ToLowerInvariant(), @"[^a-z0-9]", string.Empty);
            return s.Length < 25 || a.StartsWith(b, StringComparison.Ordinal) && a.Length < b.Length + 20 ? string.Empty : s;
        }

        private static string Decode(string s)
        {
            s = Regex.Replace(s ?? string.Empty, @"<!\[CDATA\[|\]\]>", string.Empty);
            return Regex.Replace(System.Net.WebUtility.HtmlDecode(s), @"\s+", " ").Trim();
        }
    }
}

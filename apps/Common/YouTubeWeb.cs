using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Rocka
{
    /// <summary>One video or song as the YouTube site lists it.</summary>
    public sealed class YtItem
    {
        public string Id, Title, Channel, ChannelId, Thumb, Length, Album;
        public long Views = -1;
        public DateTimeOffset When;
    }

    /// <summary>
    /// YouTube without a key or an account: what the site itself asks for when nobody is signed in (its internal "youtubei" calls),
    /// and each channel's public feed. Only lists are read here; videos are played by YouTube's own embedded player.
    /// It is not a published API: when YouTube changes it, these lists come back empty and the error says so.
    /// </summary>
    public static class YouTubeWeb
    {
        private static readonly HttpClient Http = new HttpClient();
        private const string WebVersion = "2.20250101.00.00";
        private const string MusicVersion = "1.20250101.01.00";

        /// <summary>The phone's first language, two letters. Not the current culture: the apps only declare Portuguese, so that is always "pt".</summary>
        private static string Language
        {
            get
            {
                try { string l = Windows.System.UserProfile.GlobalizationPreferences.Languages[0]; return l.Length >= 2 ? l.Substring(0, 2).ToLowerInvariant() : "en"; }
                catch (Exception) { return "pt"; }
            }
        }

        /// <summary>The country the phone says it is in, two letters.</summary>
        public static string Region
        {
            get { try { string r = new Windows.Globalization.GeographicRegion().CodeTwoLetter; return r.Length == 2 ? r : "PT"; } catch (Exception) { return "PT"; } }
        }

        private static async Task<JsonObject> PostAsync(bool music, string call, JsonObject extra)
        {
            JsonObject client = new JsonObject();
            client["clientName"] = JsonValue.CreateStringValue(music ? "WEB_REMIX" : "WEB");
            client["clientVersion"] = JsonValue.CreateStringValue(music ? MusicVersion : WebVersion);
            client["hl"] = JsonValue.CreateStringValue(music ? (Language == "pt" ? "pt" : "en") : Language);
            client["gl"] = JsonValue.CreateStringValue(Region);
            JsonObject context = new JsonObject();
            context["client"] = client;
            extra["context"] = context;
            string host = music ? "https://music.youtube.com" : "https://www.youtube.com";
            HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Post, new Uri(host + "/youtubei/v1/" + call + "?prettyPrint=false"));
            r.Content = new HttpStringContent(extra.Stringify(), Windows.Storage.Streams.UnicodeEncoding.Utf8, "application/json");
            r.Headers.TryAppendWithoutValidation("Origin", host);
            HttpResponseMessage res;
            using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                res = await Http.SendRequestAsync(r).AsTask(limit.Token).ConfigureAwait(false);
            string body = await res.Content.ReadAsStringAsync().AsTask().ConfigureAwait(false);
            JsonObject root;
            if (!res.IsSuccessStatusCode || !JsonObject.TryParse(body, out root)) throw new Exception("O YouTube não respondeu como esperado (" + (int)res.StatusCode + ").");
            return root;
        }

        // ---- reading the answers: they are deep trees; the pieces we want are found by name wherever they are ----

        private static void Find(IJsonValue v, string key, List<JsonObject> found, int max)
        {
            if (found.Count >= max || v == null) return;
            if (v.ValueType == JsonValueType.Object)
            {
                JsonObject o = v.GetObject();
                foreach (KeyValuePair<string, IJsonValue> kv in o)
                {
                    if (kv.Key == key && kv.Value.ValueType == JsonValueType.Object) { found.Add(kv.Value.GetObject()); if (found.Count >= max) return; }
                    else Find(kv.Value, key, found, max);
                }
            }
            else if (v.ValueType == JsonValueType.Array)
                foreach (IJsonValue x in v.GetArray()) { Find(x, key, found, max); if (found.Count >= max) return; }
        }

        private static JsonObject O(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Object ? o.GetNamedObject(k) : null; }
        private static JsonArray A(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Array ? o.GetNamedArray(k) : new JsonArray(); }
        private static string S(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.String ? o.GetNamedString(k) : string.Empty; }

        // a text is either {"simpleText": ...} or {"runs": [{"text": ...}, ...]}
        private static string Text(JsonObject t)
        {
            if (t == null) return string.Empty;
            string s = S(t, "simpleText");
            if (s.Length > 0) return s;
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (IJsonValue r in A(t, "runs")) if (r.ValueType == JsonValueType.Object) b.Append(S(r.GetObject(), "text"));
            return b.ToString();
        }

        private static string LastThumb(JsonObject holder)
        {
            JsonArray t = A(holder, "thumbnails");
            string url = string.Empty;
            foreach (IJsonValue x in t) if (x.ValueType == JsonValueType.Object) { JsonObject t0 = x.GetObject(); url = S(t0, "url"); if (t0.ContainsKey("width") && t0["width"].ValueType == JsonValueType.Number && t0.GetNamedNumber("width") >= 300) break; }
            if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;
            return url;
        }

        private static long ViewsOf(string s)
        {
            string digits = string.Empty;
            foreach (char c in s ?? string.Empty) if (char.IsDigit(c)) digits += c;
            long n;
            return long.TryParse(digits, out n) ? n : -1;
        }

        private static List<YtItem> Videos(JsonObject root, int max)
        {
            List<JsonObject> found = new List<JsonObject>();
            Find(root, "videoRenderer", found, max);
            List<YtItem> list = new List<YtItem>();
            foreach (JsonObject v in found)
            {
                string id = S(v, "videoId");
                if (id.Length == 0) continue;
                JsonObject owner = O(v, "ownerText") ?? O(v, "longBylineText");
                string channelId = string.Empty;
                foreach (IJsonValue r in A(owner, "runs"))
                    if (r.ValueType == JsonValueType.Object) { channelId = S(O(O(r.GetObject(), "navigationEndpoint"), "browseEndpoint"), "browseId"); if (channelId.Length > 0) break; }
                list.Add(new YtItem
                {
                    Id = id,
                    Title = Text(O(v, "title")),
                    Channel = Text(owner),
                    ChannelId = channelId,
                    Thumb = "https://i.ytimg.com/vi/" + id + "/mqdefault.jpg",
                    Length = Text(O(v, "lengthText")),
                    Views = ViewsOf(Text(O(v, "viewCountText")))
                });
            }
            return list;
        }

        /// <summary>Videos for some words. "params" is the site's own filter (null: by relevance).</summary>
        public static async Task<List<YtItem>> SearchAsync(string words, string filter = null)
        {
            JsonObject body = new JsonObject();
            body["query"] = JsonValue.CreateStringValue(words);
            if (filter != null) body["params"] = JsonValue.CreateStringValue(filter);
            return Videos(await PostAsync(false, "search", body), 30);
        }

        /// <summary>The most watched of this week in the phone's country (a search sorted by views, uploaded this week).</summary>
        public static Task<List<YtItem>> PopularAsync()
        {
            string country = "portugal";
            if (Region != "PT") try { country = new Windows.Globalization.GeographicRegion().NativeName; } catch (Exception) { }
            return SearchAsync(country, "CAMSBAgDEAE=");
        }

        /// <summary>A channel's newest videos, from its public feed (no key, 15 at most).</summary>
        public static async Task<List<YtItem>> ChannelFeedAsync(string channelId, bool shorts = false)
        {
            List<YtItem> list = new List<YtItem>();
            string xml = await Rocka.Prazo.Within(Http.GetStringAsync(new Uri("https://www.youtube.com/feeds/videos.xml?channel_id=" + Uri.EscapeDataString(channelId))), 20);
            Windows.Data.Xml.Dom.XmlDocument d = new Windows.Data.Xml.Dom.XmlDocument();
            d.LoadXml(xml);
            foreach (Windows.Data.Xml.Dom.IXmlNode e in d.GetElementsByTagName("entry"))
            {
                YtItem it = new YtItem { ChannelId = channelId };
                foreach (Windows.Data.Xml.Dom.IXmlNode c in e.ChildNodes)
                {
                    string name = c.NodeName;
                    if (name == "yt:videoId") it.Id = c.InnerText;
                    else if (name == "title") it.Title = c.InnerText;
                    else if (name == "published") { DateTimeOffset w; if (DateTimeOffset.TryParse(c.InnerText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out w)) it.When = w; }
                    else if (name == "author") foreach (Windows.Data.Xml.Dom.IXmlNode a in c.ChildNodes) if (a.NodeName == "name") it.Channel = a.InnerText;
                }
                if (string.IsNullOrEmpty(it.Id)) continue;
                it.Thumb = "https://i.ytimg.com/vi/" + it.Id + "/mqdefault.jpg";
                // the Shorts come in the feed too, told apart by their link
                bool isShort = false;
                foreach (Windows.Data.Xml.Dom.IXmlNode c in e.ChildNodes)
                    if (c.NodeName == "link") { Windows.Data.Xml.Dom.IXmlNode href = c.Attributes.GetNamedItem("href"); isShort = href != null && href.InnerText.Contains("/shorts/"); }
                if (isShort != shorts) continue;
                list.Add(it);
            }
            return list;
        }

        /// <summary>A video's title and channel (the public oEmbed answer), when only its id is known.</summary>
        public static async Task<YtItem> AboutAsync(string id)
        {
            string body = await Rocka.Prazo.Within(Http.GetStringAsync(new Uri("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString("https://www.youtube.com/watch?v=" + id))), 20);
            JsonObject o = JsonObject.Parse(body);
            string author = S(o, "author_url");
            int at = author.IndexOf("/channel/", StringComparison.Ordinal);
            return new YtItem
            {
                Id = id,
                Title = S(o, "title"),
                Channel = S(o, "author_name"),
                ChannelId = at >= 0 ? author.Substring(at + 9) : string.Empty,
                Thumb = "https://i.ytimg.com/vi/" + id + "/mqdefault.jpg"
            };
        }

        // ---- YouTube Music ----

        /// <summary>Songs for some words, from YouTube Music (title, artist, album, length, cover).</summary>
        public static async Task<List<YtItem>> SongsAsync(string words)
        {
            JsonObject body = new JsonObject();
            body["query"] = JsonValue.CreateStringValue(words);
            body["params"] = JsonValue.CreateStringValue("EgWKAQIIAWoKEAkQBRAKEAMQBA==");   // the site's "songs" filter
            return Songs(await PostAsync(true, "search", body), 40);
        }

        private static List<YtItem> Songs(JsonObject root, int max)
        {
            List<JsonObject> found = new List<JsonObject>();
            Find(root, "musicResponsiveListItemRenderer", found, max);
            List<YtItem> list = new List<YtItem>();
            foreach (JsonObject r in found)
            {
                string id = S(O(r, "playlistItemData"), "videoId");
                if (id.Length == 0) continue;
                JsonArray cols = A(r, "flexColumns");
                string title = cols.Count > 0 && cols[0].ValueType == JsonValueType.Object ? Text(O(O(cols[0].GetObject(), "musicResponsiveListItemFlexColumnRenderer"), "text")) : string.Empty;
                string second = cols.Count > 1 && cols[1].ValueType == JsonValueType.Object ? Text(O(O(cols[1].GetObject(), "musicResponsiveListItemFlexColumnRenderer"), "text")) : string.Empty;
                string[] parts = second.Split(new[] { " • " }, StringSplitOptions.None);
                YtItem it = new YtItem
                {
                    Id = id,
                    Title = title,
                    Channel = parts.Length > 0 ? parts[0] : string.Empty,
                    Album = parts.Length > 2 ? parts[1] : string.Empty,
                    Length = parts.Length > 1 ? parts[parts.Length - 1] : string.Empty,
                    Thumb = LastThumb(O(O(O(r, "thumbnail"), "musicThumbnailRenderer"), "thumbnail"))
                };
                if (string.IsNullOrEmpty(it.Thumb)) it.Thumb = "https://i.ytimg.com/vi/" + id + "/mqdefault.jpg";
                list.Add(it);
            }
            return list;
        }

        /// <summary>What plays after a song (YouTube Music's own "radio" of it): the queue of a mix.</summary>
        public static async Task<List<YtItem>> MixAsync(string videoId)
        {
            JsonObject body = new JsonObject();
            body["videoId"] = JsonValue.CreateStringValue(videoId);
            body["playlistId"] = JsonValue.CreateStringValue("RDAMVM" + videoId);
            JsonObject root = await PostAsync(true, "next", body);
            List<JsonObject> found = new List<JsonObject>();
            Find(root, "playlistPanelVideoRenderer", found, 40);
            List<YtItem> list = new List<YtItem>();
            foreach (JsonObject v in found)
            {
                string id = S(v, "videoId");
                if (id.Length == 0) continue;
                list.Add(new YtItem
                {
                    Id = id,
                    Title = Text(O(v, "title")),
                    Channel = Text(O(v, "shortBylineText")),
                    Length = Text(O(v, "lengthText")),
                    Thumb = LastThumb(O(v, "thumbnail"))
                });
            }
            return list;
        }
    }
}

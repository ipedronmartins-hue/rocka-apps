using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Web.Http;

namespace Tubo
{
    public sealed class Video
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Channel { get; set; }
        public string ChannelId { get; set; }
        public string ThumbUrl { get; set; }
        public string Length { get; set; }
        public string Description { get; set; }
        public long Views = -1;
        public DateTimeOffset When;
        public int Start;   // the second to begin at, when it comes from the lock screen; never kept

        // made anew each time a row asks, at the width it is drawn: a list of pictures kept decoded is what ends an app on a phone with 1 GB
        public ImageSource Thumb
        {
            get
            {
                Uri u;
                if (string.IsNullOrEmpty(ThumbUrl) || !Uri.TryCreate(ThumbUrl, UriKind.Absolute, out u)) return null;
                return new BitmapImage(u) { DecodePixelWidth = 360, DecodePixelType = DecodePixelType.Logical };
            }
        }

        public double ThumbHeight { get { Windows.Foundation.Rect w = Window.Current.Bounds; return Math.Round(Math.Min(w.Width, w.Height) * 9 / 16); } }   // the short side: a list drawn with the phone lying down does not keep giant pictures
        public Visibility LengthVisibility { get { return string.IsNullOrEmpty(Length) ? Visibility.Collapsed : Visibility.Visible; } }
        public string ChannelInitial { get { return string.IsNullOrEmpty(Channel) ? "?" : Channel.Substring(0, 1).ToUpperInvariant(); } }
        public string Link { get { return "https://m.youtube.com/watch?v=" + Id; } }

        public string Meta
        {
            get
            {
                string s = Channel ?? string.Empty;
                if (Views >= 0) s += " · " + Api.Count(Views) + Rocka.Lang.L(" visualizações");
                if (When.Year > 2000) s += " · " + Api.Ago(When);
                return s;
            }
        }
    }

    public sealed class ApiException : Exception
    {
        public bool NoKey;
        public ApiException(string message, bool noKey = false) : base(message) { NoKey = noKey; }
    }

    // The official YouTube Data API, with a key the person makes in their own Google Cloud project (free, 10 000 units a day: a search
    // costs 100, every other request here costs 1). Nothing is read from the website and no account is signed in.
    internal static partial class Api
    {
        private const string Root = "https://www.googleapis.com/youtube/v3/";
        private const string Vault = "RockaTubo";
        private static readonly CultureInfo InPt = new CultureInfo("pt-PT");
        /// <summary>Dates and decimals as the app speaks: English on a phone that is not in Portuguese (list rows are bound, so Lang never reaches them).</summary>
        private static CultureInfo Pt { get { return Rocka.Lang.English ? CultureInfo.InvariantCulture : InPt; } }
        private static readonly HttpClient Http = new HttpClient();

        public static string Key
        {
            get
            {
                try { PasswordCredential c = new PasswordVault().Retrieve(Vault, "key"); c.RetrievePassword(); return c.Password; }
                catch (Exception) { return null; }
            }
            set
            {
                PasswordVault vault = new PasswordVault();
                try { vault.Remove(vault.Retrieve(Vault, "key")); } catch (Exception) { }
                if (!string.IsNullOrWhiteSpace(value)) vault.Add(new PasswordCredential(Vault, "key", value.Trim()));
            }
        }

        private static async Task<JsonObject> GetAsync(string pathAndQuery, HttpMethod method = null, bool again = false, bool account = false)
        {
            // signed in: the person's own token (their subscriptions and likes); otherwise the plain key, as before
            bool mine = account || method != null || pathAndQuery.Contains("mine=true");   // only the account can do these
            // comments ask more of a token than our sign-in has: the key, when there is one, reads them
            string token = !mine && pathAndQuery.StartsWith("commentThreads", StringComparison.Ordinal) && !string.IsNullOrEmpty(Key) ? null : mine || !_off ? await TokenAsync() : null;
            string key = Key;
            if (token == null && mine) throw new ApiException("Entra primeiro com a Google e deixa a permissão do YouTube marcada.");
            if (token == null && string.IsNullOrEmpty(key) && pathAndQuery.StartsWith("commentThreads", StringComparison.Ordinal))
                throw new ApiException("Para ver comentários, põe a tua chave da Google em \"...\" no ecrã principal.");
            if (token == null && string.IsNullOrEmpty(key)) throw new ApiException("Falta a chave da Google. Toca em \"...\" e em \"chave da Google\".", true);
            Uri uri = new Uri(Root + pathAndQuery + (token == null ? "&key=" + Uri.EscapeDataString(key) : string.Empty));
            HttpRequestMessage request = new HttpRequestMessage(method ?? HttpMethod.Get, uri);
            if (token != null) request.Headers.Authorization = new Windows.Web.Http.Headers.HttpCredentialsHeaderValue("Bearer", token);
            HttpResponseMessage response;
            try
            {
                using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    response = await Http.SendRequestAsync(request).AsTask(limit.Token);
            }
            catch (TaskCanceledException) { throw new ApiException("A Google demorou demasiado a responder. Tenta outra vez."); }
            if (response.StatusCode == HttpStatusCode.Unauthorized && token != null && !again)
            {
                Rocka.ContaGoogle.Stale();   // ended before its time: a new one, once
                return await GetAsync(pathAndQuery, method, true, account);
            }
            if (response.StatusCode == HttpStatusCode.NoContent) return new JsonObject();   // a like answers with nothing
            string body = await response.Content.ReadAsStringAsync();
            JsonObject root;
            if (!JsonObject.TryParse(body, out root)) throw new ApiException("A Google respondeu com algo que não é o esperado (" + (int)response.StatusCode + ").");
            if (!response.IsSuccessStatusCode)
            {
                string why = root.GetNamedObject("error", new JsonObject()).GetNamedString("message", string.Empty);
                string low = why.ToLowerInvariant();
                if (pathAndQuery.StartsWith("commentThreads", StringComparison.Ordinal))
                {
                    if (low.Contains("disabled comments")) throw new ApiException("Este vídeo não aceita comentários.");
                    if (low.Contains("insufficient")) throw new ApiException("Para ver comentários, põe a tua chave da Google em \"...\" no ecrã principal.");
                }
                if (low.Contains("quota")) throw new ApiException("O limite diário da tua chave acabou. Volta amanhã (o contador repõe-se às 8h de Lisboa).");
                if (low.Contains("api key not valid") || low.Contains("api_key_invalid")) throw new ApiException("A chave não é válida. Confirma-a em \"chave da Google\".", true);
                if (token != null && (low.Contains("has not been used") || low.Contains("disabled")))
                {
                    _off = true;   // the person's project has no YouTube API: from here on as without an account
                    if (!mine && !string.IsNullOrEmpty(key)) return await GetAsync(pathAndQuery, method, true);
                    throw new ApiException("Falta ativar a \"YouTube Data API v3\" no teu projeto da Google. Até lá, toca em atualizar: mostro o que o YouTube dá sem conta.");
                }
                if (low.Contains("has not been used") || low.Contains("disabled")) throw new ApiException("A \"YouTube Data API v3\" não está ativada no projeto dessa chave. Ativa-a na consola da Google Cloud.");
                throw new ApiException("A Google recusou o pedido (" + (int)response.StatusCode + "): " + (why.Length > 160 ? why.Substring(0, 160) : why));
            }
            return root;
        }

        private static string Str(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.String ? o.GetNamedString(k) : string.Empty; }
        private static JsonObject Obj(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Object ? o.GetNamedObject(k) : null; }

        private static string ThumbOf(JsonObject snippet)
        {
            JsonObject t = Obj(snippet, "thumbnails");
            foreach (string size in new[] { "medium", "high", "default" })
            {
                string url = Str(Obj(t, size), "url");
                if (url.Length > 0) return url;
            }
            return null;
        }

        private static Video FromSnippet(string id, JsonObject snippet)
        {
            DateTimeOffset when;
            DateTimeOffset.TryParse(Str(snippet, "publishedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out when);
            return new Video
            {
                Id = id,
                Title = System.Net.WebUtility.HtmlDecode(Str(snippet, "title")),
                Channel = System.Net.WebUtility.HtmlDecode(Str(snippet, "channelTitle")),
                ChannelId = Str(snippet, "channelId"),
                ThumbUrl = ThumbOf(snippet),
                When = when
            };
        }

        /// <summary>With a key or the account the Google API is used; with neither, what the site gives to anyone (YouTubeWeb).</summary>
        // the account may have come or gone in another of our apps since: it is looked at each time
        private static async Task<bool> OfficialAsync()
        {
            if (!string.IsNullOrEmpty(Key)) return true;
            try { return !_off && await TokenAsync() != null; }
            catch (Exception) { return false; }   // no token now: the site still answers
        }

        private static bool _off;

        // null when nobody is signed in, or the YouTube permission was left out
        private static async Task<string> TokenAsync()
        {
            await Rocka.ContaGoogle.ReadAsync();
            return Rocka.ContaGoogle.Can(Rocka.ContaGoogle.YouTube) ? await Rocka.ContaGoogle.TokenAsync() : null;
        }

        private static Video Of(Rocka.YtItem y)
        {
            return new Video { Id = y.Id, Title = y.Title, Channel = y.Channel, ChannelId = y.ChannelId, ThumbUrl = y.Thumb, Length = y.Length, Views = y.Views, When = y.When };
        }

        private static async Task<List<Video>> WebAsync(Func<Task<List<Rocka.YtItem>>> ask)
        {
            try { return (await ask()).Select(Of).ToList(); }
            catch (Exception ex) { throw new ApiException("O YouTube não respondeu: " + Rocka.Falhas.Say(ex)); }
        }

        /// <summary>What is most watched in Portugal now. One unit.</summary>
#if DEBUG
        // on the PC: invented videos, so the lists can be seen and photographed. Never in a Release build
        private static List<Video> Demo()
        {
            var list = new List<Video>();
            var rows = new[]
            {
                new[] { "A week on foot along the coast", "Slow Miles", "18:24", "214000", "20", "2" }, new[] { "Fixing a phone from 2015, one screw at a time", "Second Life Lab", "24:10", "88000", "52", "1" },
                new[] { "Bread with four ingredients and no machine", "Kitchen Table", "9:41", "1300000", "300", "4" }, new[] { "What fog does to light", "North Light", "12:05", "46000", "75", "3" }
            };
            foreach (string[] r in rows)
                list.Add(new Video { Id = "demo" + r[5], Title = r[0], Channel = r[1], ChannelId = "demo", Length = r[2], Views = long.Parse(r[3]), When = DateTimeOffset.UtcNow.AddHours(-int.Parse(r[4])), ThumbUrl = "ms-appdata:///local/demo/" + r[5] + ".jpg", Description = string.Empty });
            return list;
        }
#endif

        public static async Task<List<Video>> TrendingAsync()
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Demo());
#else
            if (!await OfficialAsync()) return await WebAsync(() => Rocka.YouTubeWeb.PopularAsync());
            JsonObject root = await GetAsync("videos?part=snippet,contentDetails,statistics&chart=mostPopular&regionCode=" + Rocka.YouTubeWeb.Region + "&maxResults=25");
            List<Video> list = new List<Video>();
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
            {
                JsonObject o = v.GetObject();
                Video video = FromSnippet(Str(o, "id"), Obj(o, "snippet"));
                video.Length = LengthOf(Str(Obj(o, "contentDetails"), "duration"));
                long views;
                if (long.TryParse(Str(Obj(o, "statistics"), "viewCount"), out views)) video.Views = views;
                if (!string.IsNullOrEmpty(video.Id)) list.Add(video);
            }
            return list;
#endif
        }

        /// <summary>One video's title, channel, picture, views and description. One unit.</summary>
        public static async Task<Video> DetailsAsync(string id)
        {
            if (!await OfficialAsync()) { try { return Of(await Rocka.YouTubeWeb.AboutAsync(id)); } catch (Exception) { return null; } }
            JsonObject root = await GetAsync("videos?part=snippet,statistics&id=" + Uri.EscapeDataString(id));
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
            {
                JsonObject o = v.GetObject();
                JsonObject snippet = Obj(o, "snippet");
                Video video = FromSnippet(Str(o, "id"), snippet);
                video.Description = System.Net.WebUtility.HtmlDecode(Str(snippet, "description"));
                long views;
                if (long.TryParse(Str(Obj(o, "statistics"), "viewCount"), out views)) video.Views = views;
                return video;
            }
            return null;
        }

        /// <summary>Videos for some words. A hundred units: the dear one.</summary>
        public static async Task<List<Video>> SearchAsync(string text)
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Demo());
#else
            if (!await OfficialAsync()) return await WebAsync(() => Rocka.YouTubeWeb.SearchAsync(text));
            JsonObject root = await GetAsync("search?part=snippet&type=video&maxResults=20&regionCode=" + Rocka.YouTubeWeb.Region + "&safeSearch=none&q=" + Uri.EscapeDataString(text));
            List<Video> list = new List<Video>();
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
            {
                JsonObject o = v.GetObject();
                Video video = FromSnippet(Str(Obj(o, "id"), "videoId"), Obj(o, "snippet"));
                if (!string.IsNullOrEmpty(video.Id)) list.Add(video);
            }
            return list;
#endif
        }

        /// <summary>The newest videos of the followed channels, newest first. One unit a channel: a channel's uploads are a playlist of their own.</summary>
        public static async Task<List<Video>> FollowedAsync()
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Demo());
#else
            List<Video> all = new List<Video>();
            if (!await OfficialAsync())
            {
                // the public feeds, six at a time (a few hundred channels from Takeout must not take minutes)
                System.Threading.SemaphoreSlim six = new System.Threading.SemaphoreSlim(6);
                List<Task<List<Rocka.YtItem>>> asks = Channels.Keys.Where(c => c.StartsWith("UC", StringComparison.Ordinal)).Select(async c =>
                {
                    await six.WaitAsync();
                    try { return await Rocka.YouTubeWeb.ChannelFeedAsync(c); }
                    catch (Exception) { return new List<Rocka.YtItem>(); }
                    finally { six.Release(); }
                }).ToList();
                foreach (List<Rocka.YtItem> got in await Task.WhenAll(asks)) all.AddRange(got.Take(6).Select(Of));
                return all.OrderByDescending(v => v.When).Take(150).ToList();
            }
            // six at a time here too: an account may follow two hundred
            System.Threading.SemaphoreSlim turn = new System.Threading.SemaphoreSlim(6);
            await Task.WhenAll(Channels.Keys.Where(c => c.StartsWith("UC", StringComparison.Ordinal)).ToList().Select(async channel =>
            {
                await turn.WaitAsync();
                try
                {
                    JsonObject root = await GetAsync("playlistItems?part=snippet&maxResults=6&playlistId=UU" + Uri.EscapeDataString(channel.Substring(2)));
                    foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
                    {
                        JsonObject snippet = Obj(v.GetObject(), "snippet");
                        Video video = FromSnippet(Str(Obj(snippet, "resourceId"), "videoId"), snippet);
                        if (!string.IsNullOrEmpty(video.Id)) lock (all) all.Add(video);
                    }
                }
                catch (ApiException ex) { if (ex.NoKey) throw; }   // one channel that fails does not take the others with it
                finally { turn.Release(); }
            }));
            return all.OrderByDescending(v => v.When).ToList();
#endif
        }

        // ---- with the account ----

        private const string AccountFile = "canais-da-conta.json";

        /// <summary>
        /// The account may have come, gone or changed in another of our apps: the channels it brought go with it, and those of a new one come.
        /// Returns how many came, or -1 when nothing changed.
        /// </summary>
        public static async Task<int> FollowAccountAsync()
        {
            await _following.WaitAsync();
            try { return await FollowOnceAsync(); }
            finally { _following.Release(); }
        }

        private static readonly System.Threading.SemaphoreSlim _following = new System.Threading.SemaphoreSlim(1, 1);

        private static async Task<int> FollowOnceAsync()
        {
            await Rocka.ContaGoogle.ReadAsync();
            string now = Rocka.ContaGoogle.Can(Rocka.ContaGoogle.YouTube) ? Rocka.ContaGoogle.Which : string.Empty;
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            string was = settings.ContainsKey("conta") ? settings["conta"] as string ?? string.Empty : string.Empty;
            if (now == was) return -1;
            Windows.Storage.StorageFolder home = Windows.Storage.ApplicationData.Current.LocalFolder;
            Windows.Storage.StorageFile kept = await home.TryGetItemAsync(AccountFile) as Windows.Storage.StorageFile;
            JsonArray old;
            if (kept != null && JsonArray.TryParse(await Windows.Storage.FileIO.ReadTextAsync(kept), out old))
                ChangeChannels(new KeyValuePair<string, string>[0], old.Select(v => v.GetString()).ToList());
            if (kept != null) await kept.DeleteAsync();
            if (was.Length > 0) { settings["conta"] = string.Empty; await Rocka.Formatos.ForgetAsync("tubo"); }
            if (now.Length == 0) return 0;
            List<KeyValuePair<string, string>> subs = await SubscriptionsAsync();
            JsonArray brought = new JsonArray();
            foreach (var s in subs.Where(s => !Follows(s.Key))) brought.Add(JsonValue.CreateStringValue(s.Key));
            await Windows.Storage.FileIO.WriteTextAsync(await home.CreateFileAsync(AccountFile, Windows.Storage.CreationCollisionOption.ReplaceExisting), brought.Stringify());
            foreach (var s in subs.Where(s => !Follows(s.Key)).ToList()) SetFollow(s.Key, s.Value, true);
            settings["conta"] = now;
            return subs.Count;
        }

        /// <summary>The channels the account subscribes to, id and name (a unit a page of 50).</summary>
        private static async Task<List<KeyValuePair<string, string>>> SubscriptionsAsync()
        {
            var all = new List<KeyValuePair<string, string>>();
            string page = string.Empty;
            do
            {
                JsonObject root = await GetAsync("subscriptions?part=snippet&mine=true&maxResults=50&order=relevance" + (page.Length > 0 ? "&pageToken=" + Uri.EscapeDataString(page) : string.Empty));
                foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
                {
                    JsonObject snippet = Obj(v.GetObject(), "snippet");
                    string id = Str(Obj(snippet, "resourceId"), "channelId");
                    if (id.Length == 0) continue;
                    if (!all.Any(a => a.Key == id)) all.Add(new KeyValuePair<string, string>(id, System.Net.WebUtility.HtmlDecode(Str(snippet, "title"))));
                }
                page = Str(root, "nextPageToken");
            } while (page.Length > 0 && all.Count < 200);
            return all;
        }

        /// <summary>
        /// The channels of a Google Takeout file (YouTube > subscricoes > subscriptions.csv: "Channel Id,Channel Url,Channel Title"):
        /// no account in the app, once. Returns how many were added.
        /// </summary>
        public static int ImportCsv(string csv)
        {
            int n = 0;
            foreach (string raw in (csv ?? string.Empty).Replace("\r", string.Empty).Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("UC", StringComparison.Ordinal)) continue;   // the header and empty lines
                int a = line.IndexOf(',');
                int b = a < 0 ? -1 : line.IndexOf(',', a + 1);
                if (a < 0 || b < 0) continue;
                string id = line.Substring(0, a);
                string name = line.Substring(b + 1).Trim().Trim('"').Replace("\"\"", "\"");
                if (!Follows(id)) { Channels[id] = name; n++; }
            }
            if (n > 0) SaveChannels();
            return n;
        }

        // ---- watch later: only on this phone ----

        /// <summary>Throws when the list is there and could not be read.</summary>
        public static Task<List<Video>> LaterAsync() { return Rocka.Guarda.ListAsync("later.json", FromJson); }

        public static async Task SetLaterAsync(Video v, bool keep)
        {
            List<Video> list = await LaterAsync();
            list.RemoveAll(x => x.Id == v.Id);
            if (keep) list.Insert(0, v);
            await Rocka.Guarda.WriteAsync("later.json", Pack(list));
        }

        /// <summary>A like (or taking it back) on the account. Fifty units.</summary>
        public static async Task RateAsync(string videoId, bool like)
        {
            await Rocka.ContaGoogle.ReadAsync();
            if (!Rocka.ContaGoogle.SignedIn) throw new ApiException("Para dar gosto, entra com a conta Google (\"...\" > entrar com QR).");
            await GetAsync("videos/rate?id=" + Uri.EscapeDataString(videoId) + "&rating=" + (like ? "like" : "none"), HttpMethod.Post);
        }

        /// <summary>The account's liked videos, newest first. One unit.</summary>
        public static async Task<List<Video>> LikedAsync()
        {
            JsonObject root = await GetAsync("videos?part=snippet,contentDetails&myRating=like&maxResults=30");
            List<Video> list = new List<Video>();
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
            {
                JsonObject o = v.GetObject();
                Video video = FromSnippet(Str(o, "id"), Obj(o, "snippet"));
                video.Length = LengthOf(Str(Obj(o, "contentDetails"), "duration"));
                if (!string.IsNullOrEmpty(video.Id)) list.Add(video);
            }
            return list;
        }

        // ---- followed channels, kept on the phone (and filled from the account's subscriptions when signed in) ----

        private static Dictionary<string, string> _channels;

        public static Dictionary<string, string> Channels
        {
            get
            {
                if (_channels != null) return _channels;
                _channels = new Dictionary<string, string>();
                try
                {
                    object raw;
                    JsonObject o;
                    // kept in pieces: one setting holds 8 KB at most, and an imported list is longer
                    string all = string.Empty;
                    if (ApplicationData.Current.LocalSettings.Values.TryGetValue("channels", out raw)) all = raw as string ?? string.Empty;
                    for (int i = 1; ApplicationData.Current.LocalSettings.Values.TryGetValue("channels" + i, out raw); i++) all += raw as string ?? string.Empty;
                    if (all.Length > 0 && !JsonObject.TryParse(all, out o)) _channelsBroken = true;
                    if (JsonObject.TryParse(all, out o))
                        foreach (var pair in o) if (pair.Value.ValueType == JsonValueType.String) _channels[pair.Key] = pair.Value.GetString();
                }
                catch (Exception) { _channelsBroken = true; }
                return _channels;
            }
        }

        public static bool Follows(string channelId) { return !string.IsNullOrEmpty(channelId) && Channels.ContainsKey(channelId); }

        public static bool ChannelsBroken { get { return _channelsBroken; } }

        /// <summary>Several at once (a backup put back).</summary>
        public static void ChangeChannels(IEnumerable<KeyValuePair<string, string>> put, IEnumerable<string> gone)
        {
            foreach (string id in gone) Channels.Remove(id);
            foreach (var c in put) Channels[c.Key] = c.Value;
            SaveChannels();
        }

        public static void SetFollow(string channelId, string name, bool follow)
        {
            if (string.IsNullOrEmpty(channelId)) return;
            if (follow) Channels[channelId] = name ?? string.Empty; else Channels.Remove(channelId);
            SaveChannels();
        }

        private static bool _channelsBroken;   // the kept list could not be read: never written over with an empty one

        private static void SaveChannels()
        {
            if (_channelsBroken) return;
            JsonObject o = new JsonObject();
            foreach (var pair in Channels) o[pair.Key] = JsonValue.CreateStringValue(pair.Value);
            string s = o.Stringify();
            var values = ApplicationData.Current.LocalSettings.Values;
            const int Piece = 3000;   // characters; stored as UTF-16, so under 8 KB
            // the new pieces first, then the old ones beyond them: a stop halfway leaves the list whole, not cut
            int count = 1;
            for (int i = 1; i * Piece < s.Length; i++, count++) values["channels" + i] = s.Substring(i * Piece, Math.Min(Piece, s.Length - i * Piece));
            values["channels"] = s.Length > Piece ? s.Substring(0, Piece) : s;
            for (int i = count; values.ContainsKey("channels" + i); i++) values.Remove("channels" + i);
        }

        // ---- words ----

        // "PT1H2M3S" is 1:02:03
        private static string LengthOf(string iso)
        {
            try
            {
                if (string.IsNullOrEmpty(iso)) return null;
                TimeSpan t = System.Xml.XmlConvert.ToTimeSpan(iso);
                if (t.TotalSeconds < 1) return null;
                return t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes + ":" + t.Seconds.ToString("00");
            }
            catch (Exception) { return null; }
        }

        // ---- kept on the phone: what was watched, and the last lists, so that opening the app shows something at once ----

        private static JsonObject ToJson(Video v)
        {
            JsonObject o = new JsonObject();
            o["id"] = JsonValue.CreateStringValue(v.Id ?? string.Empty);
            o["t"] = JsonValue.CreateStringValue(v.Title ?? string.Empty);
            o["c"] = JsonValue.CreateStringValue(v.Channel ?? string.Empty);
            o["ci"] = JsonValue.CreateStringValue(v.ChannelId ?? string.Empty);
            o["th"] = JsonValue.CreateStringValue(v.ThumbUrl ?? string.Empty);
            o["l"] = JsonValue.CreateStringValue(v.Length ?? string.Empty);
            o["v"] = JsonValue.CreateNumberValue(v.Views);
            o["w"] = JsonValue.CreateNumberValue(v.When.ToUnixTimeSeconds());
            return o;
        }

        private static Video FromJson(JsonObject o)
        {
            Video v = new Video { Id = Str(o, "id"), Title = Str(o, "t"), Channel = Str(o, "c"), ChannelId = Str(o, "ci"), ThumbUrl = Str(o, "th"), Length = Str(o, "l") };
            if (v.ThumbUrl.Length == 0) v.ThumbUrl = null;
            if (v.Length.Length == 0) v.Length = null;
            if (v.ChannelId.Length == 0) v.ChannelId = null;
            v.Views = (long)o.GetNamedNumber("v", -1);
            double w = o.GetNamedNumber("w", 0);
            if (w > 0) v.When = DateTimeOffset.FromUnixTimeSeconds((long)w);
            return v;
        }

        private static string Pack(IEnumerable<Video> list)
        {
            JsonArray a = new JsonArray();
            foreach (Video v in list) a.Add(ToJson(v));
            return a.Stringify();
        }

        // for lists that can be made again (what the net gave last, what was watched): a failure is quiet
        public static async Task SaveListAsync(string name, IEnumerable<Video> list)
        {
            try { await Rocka.Guarda.WriteAsync(name + ".json", Pack(list)); }
            catch (Exception) { }
        }

        public static async Task<List<Video>> LoadListAsync(string name)
        {
            List<Video> list = new List<Video>();
            try
            {
                IStorageItem item = await ApplicationData.Current.LocalFolder.TryGetItemAsync(name + ".json");
                StorageFile f = item as StorageFile;
                if (f == null) return list;
                JsonArray a;
                if (!JsonArray.TryParse(await FileIO.ReadTextAsync(f), out a)) return list;
                foreach (IJsonValue x in a) if (x.ValueType == JsonValueType.Object) list.Add(FromJson(x.GetObject()));
            }
            catch (Exception) { }
            return list;
        }

        private static List<Video> _history;

        /// <summary>The videos opened here, newest first; only on this phone.</summary>
        public static async Task<List<Video>> HistoryAsync()
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Demo());
#else
            if (_history == null) _history = await Rocka.Guarda.ListAsync("history.json", FromJson);
            return new List<Video>(_history);
#endif
        }

        public static async Task AddToHistoryAsync(Video v)
        {
            if (v == null || string.IsNullOrEmpty(v.Id)) return;
            if (_history == null)
            {
                try { _history = await Rocka.Guarda.ListAsync("history.json", FromJson); }
                catch (Exception) { return; }   // not read: not written over either
            }
            _history.RemoveAll(x => x.Id == v.Id);
            _history.Insert(0, v);
            if (_history.Count > 60) _history.RemoveRange(60, _history.Count - 60);
            await SaveListAsync("history", _history);
        }

        public static async Task ClearHistoryAsync()
        {
            _history = new List<Video>();
            await SaveListAsync("history", _history);
        }

        public static string Count(long n)
        {
            if (n < 1000) return n.ToString(Pt);
            if (n < 1000000) return (n / 1000.0).ToString(n < 10000 ? "0.#" : "0", Pt) + Rocka.Lang.L(" mil");
            return (n / 1000000.0).ToString(n < 10000000 ? "0.#" : "0", Pt) + " M";
        }

        public static string Ago(DateTimeOffset when)
        {
            TimeSpan t = DateTimeOffset.UtcNow - when;
            int n = Math.Max(1, (int)(t.TotalMinutes < 60 ? t.TotalMinutes : t.TotalHours < 24 ? t.TotalHours : t.TotalDays < 30 ? t.TotalDays : t.TotalDays < 365 ? t.TotalDays / 30 : t.TotalDays / 365));
            string said = t.TotalMinutes < 60 ? (n == 1 ? Rocka.Lingua.T("há {0} min", "{0} minute ago") : Rocka.Lingua.T("há {0} min", "{0} minutes ago"))
                : t.TotalHours < 24 ? (n == 1 ? Rocka.Lingua.T("há {0} h", "{0} hour ago") : Rocka.Lingua.T("há {0} h", "{0} hours ago"))
                : t.TotalDays < 30 ? (n == 1 ? Rocka.Lingua.T("há {0} dia", "{0} day ago") : Rocka.Lingua.T("há {0} dias", "{0} days ago"))
                : t.TotalDays < 365 ? (n == 1 ? Rocka.Lingua.T("há {0} mês", "{0} month ago") : Rocka.Lingua.T("há {0} meses", "{0} months ago"))
                : n == 1 ? Rocka.Lingua.T("há {0} ano", "{0} year ago") : Rocka.Lingua.T("há {0} anos", "{0} years ago");
            return string.Format(said, n);
        }
    }
}

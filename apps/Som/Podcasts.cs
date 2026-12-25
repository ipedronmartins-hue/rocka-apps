using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Windows.Data.Json;
using Windows.Networking.BackgroundTransfer;
using Windows.Storage;
using Windows.Web.Http;

namespace Som
{
    /// <summary>
    /// Podcasts, from the open feeds their authors publish: found in Apple's public directory (no key, no account), read as RSS, followed
    /// in a list kept on the phone, and saved to hear without the network (over Wi-Fi only, going on with the app closed).
    /// </summary>
    internal static class Podcasts
    {
        private const string ShowsFile = "podcasts.json", Folder = "episodios";
        private static readonly HttpClient Http = new HttpClient();

        // ---- finding ----

        public static async Task<List<Track>> SearchAsync(string words)
        {
            string country = new Windows.Globalization.GeographicRegion().CodeTwoLetter;
            string url = "https://itunes.apple.com/search?media=podcast&limit=40&term=" + Uri.EscapeDataString(words.Trim()) + (country.Length == 2 ? "&country=" + country : string.Empty);
            string body;
            using (CancellationTokenSource limit = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
            using (HttpResponseMessage res = await Http.GetAsync(new Uri(url)).AsTask(limit.Token))
            {
                if (!res.IsSuccessStatusCode) throw new Exception(Rocka.Lang.L("O diretório de podcasts não respondeu") + " (" + (int)res.StatusCode + ").");
                body = await res.Content.ReadAsStringAsync().AsTask(limit.Token);
            }
            List<Track> list = new List<Track>();
            JsonObject o;
            if (!JsonObject.TryParse(body, out o)) throw new Exception(Rocka.Lang.L("O diretório de podcasts não respondeu") + ".");
            foreach (IJsonValue v in o.GetNamedArray("results", new JsonArray()))
            {
                JsonObject p = v.GetObject();
                string feed = S(p, "feedUrl");
                if (feed.Length == 0) continue;   // not published openly: only inside its own app
                list.Add(new Track { Kind = Kind.Show, Id = feed, Feed = feed, Title = S(p, "collectionName"), Artist = S(p, "artistName"), Cover = S(p, "artworkUrl100").Replace("100x100bb", "200x200bb") });
            }
            return list;
        }

        private static string S(JsonObject o, string k) { return o.ContainsKey(k) && o[k].ValueType == JsonValueType.String ? o.GetNamedString(k) : string.Empty; }

        // ---- one feed ----

        /// <summary>The newest episodes. The feed is read as it arrives and left as soon as there are enough (some have thousands).</summary>
        public static async Task<List<Track>> EpisodesAsync(Track show, int most)
        {
            List<Track> list = new List<Track>();
            using (CancellationTokenSource limit = new CancellationTokenSource(TimeSpan.FromSeconds(40)))
            using (HttpRequestMessage ask = new HttpRequestMessage(HttpMethod.Get, new Uri(show.Feed)))
            {
                ask.Headers.TryAppendWithoutValidation("User-Agent", "RockaStream/1.1 (podcasts)");
                using (HttpResponseMessage res = await Http.SendRequestAsync(ask, HttpCompletionOption.ResponseHeadersRead).AsTask(limit.Token))
                {
                    if (!res.IsSuccessStatusCode) throw new Exception(Rocka.Lang.L("O podcast não respondeu") + " (" + (int)res.StatusCode + ").");
                    using (Stream s = (await res.Content.ReadAsInputStreamAsync().AsTask(limit.Token)).AsStreamForRead())
                    using (limit.Token.Register(s.Dispose))   // a server that stops in the middle does not hold the page
                    using (XmlReader x = XmlReader.Create(s, new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true, IgnoreWhitespace = true, CheckCharacters = false }))
                    {
                        try { await ReadAsync(x, show, list, most); }
                        catch (Exception)
                        {
                            if (limit.IsCancellationRequested && list.Count == 0) throw new Exception(Rocka.Lang.L("O podcast demorou demais a responder."));
                            if (list.Count == 0) throw new Exception(Rocka.Lang.L("Este podcast não se consegue ler."));
                        }   // a fault further down: what was read is used
                    }
                }
            }
            return list;
        }

        private static async Task ReadAsync(XmlReader x, Track show, List<Track> list, int most)
        {
            Track e = null;
            string guid = null;
            while (await x.ReadAsync())
            {
                if (x.NodeType == XmlNodeType.EndElement && x.LocalName == "item" && e != null)
                {
                    e.Id = show.Feed + "|" + (string.IsNullOrEmpty(guid) ? e.Url : guid);   // two podcasts may both have a "12"
                    if (!string.IsNullOrEmpty(e.Url)) list.Add(e);
                    e = null; guid = null;
                    if (list.Count >= most) return;
                    continue;
                }
                if (x.NodeType != XmlNodeType.Element) continue;
                string name = x.LocalName;
                if (name == "item") { e = new Track { Kind = Kind.Episode, Artist = show.Title, Cover = show.Cover, Feed = show.Feed }; continue; }
                if (e == null) continue;
                if (name == "enclosure")
                {
                    string type = x.GetAttribute("type") ?? string.Empty, url = x.GetAttribute("url") ?? string.Empty;
                    Uri u;
                    if (string.IsNullOrEmpty(e.Url) && !type.StartsWith("video", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https")) e.Url = u.AbsoluteUri;
                }
                else if (name == "image" && x.GetAttribute("href") != null) e.Cover = x.GetAttribute("href");
                else if (!x.IsEmptyElement && (name == "title" || name == "guid" || name == "pubDate" || name == "duration"))
                {
                    string text = await TextAsync(x);
                    if (name == "title") { if (string.IsNullOrEmpty(e.Title)) e.Title = System.Net.WebUtility.HtmlDecode(text); }
                    else if (name == "guid") guid = text;
                    else if (name == "pubDate") e.Date = When(text);
                    else { e.Seconds = Secs(text); e.Length = Clock(e.Seconds); }
                }
            }
        }

        // the words inside an element, leaving the reader on its end (ReadElementContent would step over the next one)
        private static async Task<string> TextAsync(XmlReader x)
        {
            int depth = x.Depth;
            string t = string.Empty;
            while (await x.ReadAsync())
            {
                if (x.NodeType == XmlNodeType.EndElement && x.Depth == depth) break;
                if (x.NodeType == XmlNodeType.Text || x.NodeType == XmlNodeType.CDATA) t += await x.GetValueAsync();
            }
            return t.Trim();
        }

        public static long When(string text)
        {
            // "Tue, 02 Dec 2026 06:00:00 PST": .NET knows GMT and +0000, not the American letters
            string s = Regex.Replace(text ?? string.Empty, @"\s+(UT|UTC|Z)$", " GMT");
            s = Regex.Replace(s, @"\s+([ECMP])([SD])T$", m => " -0" + ("ECMP".IndexOf(m.Groups[1].Value[0]) + 5 - (m.Groups[2].Value == "D" ? 1 : 0)) + ":00");
            s = Regex.Replace(s, @"^[A-Za-z]+,\s*", string.Empty);   // the day of the week, sometimes wrong
            DateTimeOffset d;
            return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out d) ? d.ToUnixTimeSeconds() : 0;
        }

        public static int Secs(string text)
        {
            double all = 0;
            foreach (string part in (text ?? string.Empty).Trim().Split(':'))
            {
                double n;
                if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out n) || n < 0) return 0;
                all = all * 60 + n;
            }
            return all > 0 && all < 360000 ? (int)all : 0;
        }

        public static string Clock(double seconds)
        {
            if (!(seconds > 0)) return string.Empty;
            int s = (int)seconds;
            return s >= 3600 ? s / 3600 + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00") : s / 60 + ":" + (s % 60).ToString("00");
        }

        // ---- the ones followed ----

        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        public static Task<List<Track>> FollowedAsync() { return Rocka.Guarda.ListAsync(ShowsFile, Track.FromJson); }

        public static async Task FollowAsync(Track show, bool on)
        {
            await Gate.WaitAsync();
            try
            {
                List<Track> now = await FollowedAsync();
                now.RemoveAll(x => x.Id == show.Id);
                if (on) now.Insert(0, show);
                JsonArray a = new JsonArray();
                foreach (Track t in now) a.Add(t.ToJson());
                await Rocka.Guarda.WriteAsync(ShowsFile, a.Stringify());
                _freshAt = DateTime.MinValue;
                _follows++;
            }
            finally { Gate.Release(); }
        }

        private static List<Track> _fresh = new List<Track>();
        private static DateTime _freshAt = DateTime.MinValue;
        private static int _follows;   // changed while a refresh was going: that refresh does not count as the last word

        /// <summary>What came out in the last two weeks in the followed podcasts, newest first; asked again after half an hour.</summary>
        public static async Task<List<Track>> FreshAsync(bool again = false)
        {
            if (!again && (DateTime.UtcNow - _freshAt).TotalMinutes < 30) return _fresh;
            int follows = _follows;
            List<Track> shows = (await FollowedAsync()).Take(30).ToList();
            long since = DateTimeOffset.UtcNow.AddDays(-14).ToUnixTimeSeconds();
            List<Track> found = new List<Track>();
            int failed = 0;
            using (SemaphoreSlim four = new SemaphoreSlim(4))
                await Task.WhenAll(shows.Select(async show =>
                {
                    await four.WaitAsync();
                    try { List<Track> e = await EpisodesAsync(show, 3); lock (found) found.AddRange(e.Where(t => t.Date >= since)); }
                    catch (Exception) { Interlocked.Increment(ref failed); }   // one podcast that is down does not hide the others
                    finally { four.Release(); }
                }));
            if (shows.Count > 0 && failed == shows.Count) return _fresh;   // no network: what was known stays, and it is asked again next time
            _fresh = found.OrderByDescending(t => t.Date).Take(20).ToList();
            if (follows == _follows) _freshAt = DateTime.UtcNow;
            return _fresh;
        }

        // ---- saved on the phone ----

        private static string FileName(string url)
        {
            var sha = Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm(Windows.Security.Cryptography.Core.HashAlgorithmNames.Sha1);
            return Windows.Security.Cryptography.CryptographicBuffer.EncodeToHexString(sha.HashData(Windows.Security.Cryptography.CryptographicBuffer.ConvertStringToBinary(url, Windows.Security.Cryptography.BinaryStringEncoding.Utf8)));
        }

        private static string PathOf(Track t) { return Path.Combine(ApplicationData.Current.LocalFolder.Path, Folder, FileName(t.Url) + Ending(t.Url)); }

        // the player goes by the ending
        private static string Ending(string url)
        {
            Uri u;
            string e = Uri.TryCreate(url, UriKind.Absolute, out u) ? Path.GetExtension(u.AbsolutePath).ToLowerInvariant() : string.Empty;
            return e == ".m4a" || e == ".aac" || e == ".mp4" ? ".m4a" : ".mp3";
        }

        public static bool Saved(Track t) { return t.Kind == Kind.Episode && !string.IsNullOrEmpty(t.Url) && File.Exists(PathOf(t)); }

        public static async Task<StorageFile> FileAsync(Track t) { return Saved(t) ? await StorageFile.GetFileFromPathAsync(PathOf(t)) : null; }

        // the episodes asked for, so that they are found without the network whatever happens to the podcast; only those whose file is there show
        private const string SavedFile = "guardados.json";

        public static async Task<List<Track>> SavedAsync() { return (await Rocka.Guarda.ListAsync(SavedFile, Track.FromJson)).Where(Saved).ToList(); }

        private static async Task IndexAsync(Track t, bool on)
        {
            await Gate.WaitAsync();
            try
            {
                List<Track> now = await Rocka.Guarda.ListAsync(SavedFile, Track.FromJson);
                now.RemoveAll(x => x.Url == t.Url);
                if (on) now.Insert(0, t);
                JsonArray a = new JsonArray();
                foreach (Track x in now) a.Add(x.ToJson());
                await Rocka.Guarda.WriteAsync(SavedFile, a.Stringify());
            }
            finally { Gate.Release(); }
        }

        public static async Task ForgetAsync(Track t)
        {
            if (Saved(t)) File.Delete(PathOf(t));
            await IndexAsync(t, false);
        }

        /// <summary>A download went on, ended or failed: the episode's address and the words to show (raised off the UI thread).</summary>
        public static event Action<string, string> Told;

        private static readonly HashSet<string> Going = new HashSet<string>();
        public static bool AnySaving { get { lock (Going) return Going.Count > 0; } }
        public static bool Saving(Track t) { lock (Going) return Going.Contains(new Uri(t.Url).AbsoluteUri); }

        /// <summary>Asks the system to bring the episode, over Wi-Fi only; it goes on with the app closed.</summary>
        public static async Task SaveAsync(Track t)
        {
            if (Saved(t) || Saving(t)) return;
            await IndexAsync(t, true);
            StorageFolder dir = await ApplicationData.Current.LocalFolder.CreateFolderAsync(Folder, CreationCollisionOption.OpenIfExists);
            StorageFile part = await dir.CreateFileAsync(FileName(t.Url) + ".part", CreationCollisionOption.ReplaceExisting);
            BackgroundDownloader d = new BackgroundDownloader { CostPolicy = BackgroundTransferCostPolicy.UnrestrictedOnly };
            Task follow = FollowDownloadAsync(d.CreateDownload(new Uri(t.Url), part), true);
        }

        private static bool _resumed;

        /// <summary>Once, when the app opens: the downloads left going are taken up again, or finished.</summary>
        public static async Task ResumeAsync()
        {
            if (_resumed) return;
            _resumed = true;
            try { foreach (DownloadOperation op in await BackgroundDownloader.GetCurrentDownloadsAsync()) { Task follow = FollowDownloadAsync(op, false); } }
            catch (Exception ex) { Rocka.Falhas.Write("podcasts", ex, null); }
        }

        private static async Task FollowDownloadAsync(DownloadOperation op, bool start)
        {
            string key = op.RequestedUri.AbsoluteUri;
            lock (Going) if (!Going.Add(key)) return;
            string says;
            try
            {
                int last = -1;
                Progress<DownloadOperation> step = new Progress<DownloadOperation>(o =>
                {
                    BackgroundDownloadProgress p = o.Progress;
                    if (p.Status == BackgroundTransferStatus.PausedCostedNetwork) { Told?.Invoke(key, Rocka.Lang.L("à espera do Wi-Fi")); return; }
                    int now = p.TotalBytesToReceive > 0 ? (int)(p.BytesReceived * 100 / p.TotalBytesToReceive) : 0;
                    if (now == last) return;
                    last = now;
                    Told?.Invoke(key, Rocka.Lang.L("A descarregar... ") + now + "%");
                });
                Told?.Invoke(key, Rocka.Lang.L("A descarregar... "));
                if (start) await op.StartAsync().AsTask(step); else await op.AttachAsync().AsTask(step);
                ResponseInformation r = op.GetResponseInformation();
                string type;
                if (r == null || r.StatusCode < 200 || r.StatusCode > 299) throw new Exception(Rocka.Lang.L("O podcast não respondeu") + (r != null ? " (" + r.StatusCode + ")." : "."));
                if (r.Headers.TryGetValue("Content-Type", out type) && type.StartsWith("text/", StringComparison.OrdinalIgnoreCase)) throw new Exception(Rocka.Lang.L("Veio uma página em vez do episódio. A rede pode pedir que entres nela primeiro."));
                await ((StorageFile)op.ResultFile).RenameAsync(Path.GetFileNameWithoutExtension(op.ResultFile.Name) + Ending(key), NameCollisionOption.ReplaceExisting);
                says = Rocka.Lang.L("guardado no telemóvel");
            }
            catch (Exception ex)
            {
                try { await op.ResultFile.DeleteAsync(); } catch (Exception) { }
                says = Rocka.Lang.L("Não descarreguei: ") + Rocka.Falhas.Say(ex);
            }
            lock (Going) Going.Remove(key);
            Told?.Invoke(key, says);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Web.Http;

namespace Som
{
    public enum Kind { Radio, Archive, Local, YouTube, Episode, Show }   // kept as numbers in the files: new ones go last

    /// <summary>One thing that plays: a station, a song file (from the Internet Archive or the phone) or a YouTube song.</summary>
    public sealed class Track
    {
        public Kind Kind;
        public string Id;        // station uuid, archive "item/file", file path, or YouTube video id
        public string Url;       // what the player opens (empty for YouTube)
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Cover;
        public string Length { get; set; }
        public StorageFile File;  // a song of the phone
        public string Feed;       // the podcast's own address (a podcast, or one of its episodes)
        public long Date;         // when an episode came out
        public int Seconds;       // how long an episode says it is
        public string Note;       // said before the rest of the second line ("faltam 12 min")

        public string Sub { get
            {
                string day = Kind == Kind.Episode && Date > 0 ? DateTimeOffset.FromUnixTimeSeconds(Date).ToLocalTime().ToString("dd/MM") : null;
                return string.Join(" · ", new[] { Note, day, Length, Artist == Title ? null : Artist }.Where(x => !string.IsNullOrEmpty(x)));
            } }
        public ImageSource Picture
        {
            get
            {
                Uri u;
                if (string.IsNullOrEmpty(Cover) || !Uri.TryCreate(Cover, UriKind.Absolute, out u)) return null;
                return new BitmapImage(u) { DecodePixelWidth = 96, DecodePixelType = DecodePixelType.Logical };
            }
        }
        public Visibility PictureVisibility { get { return string.IsNullOrEmpty(Cover) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Glyph { get { return Kind == Kind.Episode || Kind == Kind.Show ? "\uE720" : Kind == Kind.Radio ? "" : Kind == Kind.Local ? "" : Kind == Kind.Archive ? "" : ""; } }

        public JsonObject ToJson()
        {
            JsonObject o = new JsonObject();
            o["k"] = JsonValue.CreateNumberValue((int)Kind);
            o["id"] = JsonValue.CreateStringValue(Id ?? string.Empty);
            o["u"] = JsonValue.CreateStringValue(Url ?? string.Empty);
            o["t"] = JsonValue.CreateStringValue(Title ?? string.Empty);
            o["a"] = JsonValue.CreateStringValue(Artist ?? string.Empty);
            o["c"] = JsonValue.CreateStringValue(Cover ?? string.Empty);
            o["l"] = JsonValue.CreateStringValue(Length ?? string.Empty);
            if (!string.IsNullOrEmpty(Feed)) o["f"] = JsonValue.CreateStringValue(Feed);
            if (Date > 0) o["d"] = JsonValue.CreateNumberValue(Date);
            if (Seconds > 0) o["s"] = JsonValue.CreateNumberValue(Seconds);
            return o;
        }

        public static Track FromJson(JsonObject o)
        {
            return new Track
            {
                Kind = (Kind)(int)o.GetNamedNumber("k", 0),
                Id = o.GetNamedString("id", string.Empty),
                Url = o.GetNamedString("u", string.Empty),
                Title = o.GetNamedString("t", string.Empty),
                Artist = o.GetNamedString("a", string.Empty),
                Cover = o.GetNamedString("c", string.Empty),
                Length = o.GetNamedString("l", string.Empty),
                Feed = o.GetNamedString("f", string.Empty),
                Date = (long)o.GetNamedNumber("d", 0),
                Seconds = (int)o.GetNamedNumber("s", 0)
            };
        }
    }

    /// <summary>Where the music comes from: radio stations (radio-browser.info), the Internet Archive's free audio, and the phone's Music folder.</summary>
    internal static class Sources
    {
        private static readonly HttpClient Http = new HttpClient();

        private static async Task<IJsonValue> GetJsonAsync(string url)
        {
            HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
            r.Headers.TryAppendWithoutValidation("User-Agent", "RockaSom/1.0");
            HttpResponseMessage res;
            using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(25)))
                res = await Http.SendRequestAsync(r).AsTask(limit.Token);
            string body = await res.Content.ReadAsStringAsync();
            JsonValue v;
            if (!res.IsSuccessStatusCode || !JsonValue.TryParse(body, out v)) throw new Exception("O serviço não respondeu (" + (int)res.StatusCode + ").");
            return v;
        }

        private static string S(JsonObject o, string k) { return o.ContainsKey(k) && o[k].ValueType == JsonValueType.String ? o.GetNamedString(k) : string.Empty; }

        // ---- radio ----

        /// <summary>Stations by name (or the most listened in Portugal when the words are empty).</summary>
        public static async Task<List<Track>> RadiosAsync(string words)
        {
            string q = string.IsNullOrWhiteSpace(words)
                ? "countrycode=PT&order=clickcount&reverse=true&limit=60"
                : "name=" + Uri.EscapeDataString(words.Trim()) + "&order=clickcount&reverse=true&limit=60";
            IJsonValue v = await GetJsonAsync("https://all.api.radio-browser.info/json/stations/search?hidebroken=true&" + q);
            List<Track> list = new List<Track>();
            foreach (IJsonValue x in v.GetArray())
            {
                JsonObject o = x.GetObject();
                string url = S(o, "url_resolved");
                if (url.Length == 0) url = S(o, "url");
                if (url.Length == 0) continue;
                string where = S(o, "state");
                string tags = S(o, "tags");
                if (tags.Length > 40) tags = tags.Substring(0, 40);
                list.Add(new Track
                {
                    Kind = Kind.Radio,
                    Id = S(o, "stationuuid"),
                    Url = url,
                    Title = S(o, "name").Trim(),
                    Artist = string.Join(" · ", new[] { S(o, "country"), where, tags }.Where(t => t.Length > 0)),
                    Cover = S(o, "favicon")
                });
            }
            return list;
        }

        // ---- the Internet Archive: free music (netlabels, live concerts, public domain) ----

        /// <summary>Albums and recordings for some words.</summary>
        public static async Task<List<Track>> ArchiveSearchAsync(string words)
        {
            string q = "(" + (string.IsNullOrWhiteSpace(words) ? "collection:netlabels" : words.Trim()) + ") AND mediatype:audio";
            IJsonValue v = await GetJsonAsync("https://archive.org/advancedsearch.php?q=" + Uri.EscapeDataString(q)
                + "&fl[]=identifier&fl[]=title&fl[]=creator&sort[]=downloads+desc&rows=40&output=json");
            List<Track> list = new List<Track>();
            foreach (IJsonValue x in v.GetObject().GetNamedObject("response").GetNamedArray("docs"))
            {
                JsonObject o = x.GetObject();
                string id = S(o, "identifier");
                if (id.Length == 0) continue;
                string creator = o.ContainsKey("creator") && o["creator"].ValueType == JsonValueType.Array ? string.Join(", ", o.GetNamedArray("creator").Select(c => c.ValueType == JsonValueType.String ? c.GetString() : string.Empty)) : S(o, "creator");
                list.Add(new Track { Kind = Kind.Archive, Id = id, Title = S(o, "title"), Artist = creator, Cover = "https://archive.org/services/img/" + id });
            }
            return list;
        }

        /// <summary>The songs of one archive item (its MP3 files, in order).</summary>
        public static async Task<List<Track>> ArchiveItemAsync(Track album)
        {
            JsonObject o = (await GetJsonAsync("https://archive.org/metadata/" + Uri.EscapeDataString(album.Id))).GetObject();
            List<Track> list = new List<Track>();
            if (!o.ContainsKey("files")) return list;
            foreach (IJsonValue x in o.GetNamedArray("files"))
            {
                JsonObject f = x.GetObject();
                string name = S(f, "name");
                string format = S(f, "format");
                if (!name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) || format.IndexOf("MP3", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (format.IndexOf("64Kbps", StringComparison.OrdinalIgnoreCase) >= 0 && list.Count > 0) continue;   // the small copies, when the full ones exist
                string title = S(f, "title");
                double secs;
                string length = double.TryParse(S(f, "length"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out secs)
                    ? ((int)secs / 60) + ":" + ((int)secs % 60).ToString("00") : string.Empty;
                list.Add(new Track
                {
                    Kind = Kind.Archive,
                    Id = album.Id + "/" + name,
                    Url = "https://archive.org/download/" + Uri.EscapeDataString(album.Id) + "/" + string.Join("/", name.Split('/').Select(Uri.EscapeDataString)),
                    Title = title.Length > 0 ? title : System.IO.Path.GetFileNameWithoutExtension(name),
                    Artist = S(f, "creator").Length > 0 ? S(f, "creator") : album.Artist,
                    Cover = album.Cover,
                    Length = length
                });
            }
            // the 64 kbps copies only when there was nothing better
            return list.GroupBy(t => t.Title).Select(g => g.First()).ToList();
        }

        /// <summary>Saves an archive song in Music\Som, so it plays without the network (allowed: these are free to download).</summary>
        public static async Task<StorageFile> DownloadAsync(Track t, IProgress<double> progress)
        {
            StorageFolder music = KnownFolders.MusicLibrary;
            StorageFolder dir = await music.CreateFolderAsync("Som", CreationCollisionOption.OpenIfExists);
            string name = Safe(t.Artist) + " - " + Safe(t.Title) + ".mp3";
            StorageFile file = await dir.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
            try
            {
                using (HttpResponseMessage res = await Http.GetAsync(new Uri(t.Url), HttpCompletionOption.ResponseHeadersRead))
                {
                res.EnsureSuccessStatusCode();
                ulong total = res.Content.Headers.ContentLength ?? 0;
                using (var input = (await res.Content.ReadAsInputStreamAsync()).AsStreamForRead())
                using (var output = await file.OpenStreamForWriteAsync())
                {
                    byte[] buffer = new byte[64 * 1024];
                    long done = 0;
                    int n;
                    while ((n = await input.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        await output.WriteAsync(buffer, 0, n);
                        done += n;
                        if (total > 0 && progress != null) progress.Report((double)done / total);
                    }
                }
                }
                return file;
            }
            catch (Exception)
            {
                try { await file.DeleteAsync(); } catch (Exception) { }
                throw;
            }
        }

        private static string Safe(string s)
        {
            s = (s ?? string.Empty).Trim();
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            if (s.Length > 60) s = s.Substring(0, 60);
            return s.Length == 0 ? "som" : s;
        }

        // ---- the phone's own music ----

        public static async Task<List<Track>> LocalAsync()
        {
            List<Track> list = new List<Track>();
            Windows.Storage.Search.QueryOptions q = new Windows.Storage.Search.QueryOptions(Windows.Storage.Search.CommonFileQuery.OrderByMusicProperties, new[] { ".mp3", ".m4a", ".wma", ".aac", ".flac", ".wav" });
            q.FolderDepth = Windows.Storage.Search.FolderDepth.Deep;
            q.SetPropertyPrefetch(Windows.Storage.FileProperties.PropertyPrefetchOptions.MusicProperties, null);
            IReadOnlyList<StorageFile> files = await KnownFolders.MusicLibrary.CreateFileQueryWithOptions(q).GetFilesAsync(0, 2000);
            foreach (StorageFile f in files) list.Add(await TrackAsync(f));
            return list;
        }

        /// <summary>A song file, with the name, the artist and the length written in it.</summary>
        public static async Task<Track> TrackAsync(StorageFile f)
        {
            string title = f.DisplayName, artist = string.Empty, length = string.Empty;
            try
            {
                Windows.Storage.FileProperties.MusicProperties m = await f.Properties.GetMusicPropertiesAsync();
                if (!string.IsNullOrWhiteSpace(m.Title)) title = m.Title;
                artist = !string.IsNullOrWhiteSpace(m.Artist) ? m.Artist : m.AlbumArtist ?? string.Empty;
                if (m.Duration.TotalSeconds > 0) length = (int)m.Duration.TotalMinutes + ":" + m.Duration.Seconds.ToString("00");
            }
            catch (Exception) { }
            return new Track { Kind = Kind.Local, Id = f.Path, Title = title, Artist = artist, Length = length, File = f };
        }

        // ---- favourites and playlists, kept on the phone ----

        /// <summary>Throws when the list is there and could not be read (never an empty list in its place).</summary>
        public static Task<List<Track>> LoadAsync(string name) { return Rocka.Guarda.ListAsync(name + ".json", Track.FromJson); }

        public static async Task SaveAsync(string name, IEnumerable<Track> list)
        {
            JsonArray a = new JsonArray();
            foreach (Track t in list) a.Add(t.ToJson());
            await Rocka.Guarda.WriteAsync(name + ".json", a.Stringify());
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Controls.Maps;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Mapas
{
    // The pieces of OpenStreetMap that were on the screen, kept as a browser keeps them: used until the time the server gave, asked again
    // only "if changed", and still shown when the network fails. OpenStreetMap's servers do not allow fetching areas for later, so nothing
    // is ever asked for that the map is not showing. One file per piece; its date is the time it is good until, its ETag is after the picture.
    internal static class Tiles
    {
        private const long Limit = 150L * 1024 * 1024;
        private static readonly byte[] Mark = Encoding.UTF8.GetBytes("RKTAG");
        private static readonly SemaphoreSlim Lanes = new SemaphoreSlim(4, 4);
        private static readonly Dictionary<string, Task<bool>> Coming = new Dictionary<string, Task<bool>>();
        private static readonly string Root = Path.Combine(ApplicationData.Current.LocalFolder.Path, "mapa");
        private static HttpClient _http;
        private static DateTime _quiet = DateTime.MinValue;   // the server refused, or did not answer: not asked again before this

        public static MapTileDataSource Source(string agent)
        {
            if (_http == null)
            {
                HttpBaseProtocolFilter filter = new HttpBaseProtocolFilter();
                filter.CacheControl.WriteBehavior = HttpCacheWriteBehavior.NoCache;   // kept here, not twice
                _http = new HttpClient(filter);
                _http.DefaultRequestHeaders.UserAgent.TryParseAdd(agent);
                Task tidy = Task.Run(() => Tidy());
            }
            LocalMapTileDataSource source = new LocalMapTileDataSource();
            source.UriRequested += async (s, a) =>
            {
                MapTileUriRequestDeferral wait = a.Request.GetDeferral();
                try
                {
                    int z = a.ZoomLevel, n = 1 << z, x = ((a.X % n) + n) % n, y = a.Y;
                    if (y >= 0 && y < n && await HaveAsync(z, x, y)) a.Request.Uri = new Uri("ms-appdata:///local/mapa/" + z + "/" + x + "_" + y + ".png");
                    else if (y >= 0 && y < n && Online) TellMissed();
                }
                catch (Exception) { }   // that piece stays empty
                finally { wait.Complete(); }
            };
            return source;
        }

        public static bool Online
        {
            get
            {
                try
                {
                    ConnectionProfile p = NetworkInformation.GetInternetConnectionProfile();
                    return p != null && p.GetNetworkConnectivityLevel() >= NetworkConnectivityLevel.InternetAccess;
                }
                catch (Exception) { return true; }
            }
        }

        /// <summary>Pieces the map asked for did not come and the network may give them now: the map is to be drawn again (once).</summary>
        public static event Action Missed;
        private static int _telling, _tries;

        // a weak network leaves holes: asked again after 8 s, then 16, 32 and 64, and no more until something comes
        private static async void TellMissed()
        {
            if (_tries >= 4 || Interlocked.Exchange(ref _telling, 1) == 1) return;
            int wait = 8 << _tries++;
            await Task.Delay(TimeSpan.FromSeconds(wait));
            Interlocked.Exchange(ref _telling, 0);
            Action missed = Missed;
            if (missed != null && Online) missed();
        }

        private static string FileOf(int z, int x, int y) { return Path.Combine(Root, z.ToString(), x + "_" + y + ".png"); }

        private static async Task<bool> HaveAsync(int z, int x, int y)
        {
            string file = FileOf(z, x, y);
            bool kept = File.Exists(file);
            if (kept && File.GetLastWriteTimeUtc(file) > DateTime.UtcNow) return true;
            if (DateTime.UtcNow < _quiet || !Online) return kept;
            Task<bool> coming;
            lock (Coming)
            {
                string key = z + "/" + x + "/" + y;
                if (!Coming.TryGetValue(key, out coming))
                {
                    coming = Coming[key] = Task.Run(() => FetchAsync(z, x, y, file));
                    Task done = coming.ContinueWith(t => { lock (Coming) Coming.Remove(key); });
                }
            }
            if (kept) return true;   // the old one now; the new one the next time
            return await coming;
        }

        private static async Task<bool> FetchAsync(int z, int x, int y, string file)
        {
            await Lanes.WaitAsync();
            try
            {
                if (DateTime.UtcNow < _quiet) return File.Exists(file);
                using (HttpRequestMessage ask = new HttpRequestMessage(HttpMethod.Get, new Uri("https://tile.openstreetmap.org/" + z + "/" + x + "/" + y + ".png")))
                {
                    string tag = File.Exists(file) ? TagOf(File.ReadAllBytes(file)) : null;
                    if (tag != null) ask.Headers.TryAppendWithoutValidation("If-None-Match", tag);
                    using (HttpResponseMessage got = await Rocka.Prazo.Within(_http.SendRequestAsync(ask), 20))
                    {
                        DateTime until = Until(got);
                        if (got.StatusCode == HttpStatusCode.NotModified) { File.SetLastWriteTimeUtc(file, until); return true; }
                        if (!got.IsSuccessStatusCode)
                        {
                            if (got.StatusCode == HttpStatusCode.Forbidden || (int)got.StatusCode == 429 || (int)got.StatusCode >= 500) _quiet = DateTime.UtcNow.AddMinutes(1);
                            return File.Exists(file);
                        }
                        IBuffer body = await Rocka.Prazo.Within(got.Content.ReadAsBufferAsync(), 20);
                        byte[] png = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(body);
                        if (png.Length < 8 || png[0] != 0x89 || png[1] != 0x50) return File.Exists(file);   // a sign-in page of a public network, not a map
                        string newTag;
                        got.Headers.TryGetValue("ETag", out newTag);
                        Write(file, png, newTag, until);
                        _tries = 0;
                        return true;
                    }
                }
            }
            catch (IOException) { return File.Exists(file); }            // a full phone, or the piece in use: nothing wrong with the network
            catch (UnauthorizedAccessException) { return File.Exists(file); }
            catch (Exception) { _quiet = DateTime.UtcNow.AddSeconds(5); return File.Exists(file); }
            finally { Lanes.Release(); }
        }

        // the time the server gives it; a week when it gives none
        private static DateTime Until(HttpResponseMessage got)
        {
            TimeSpan? age = got.Headers.CacheControl.MaxAge;
            if (age.HasValue) return DateTime.UtcNow + age.Value;
            if (got.Content != null && got.Content.Headers.Expires.HasValue && got.Content.Headers.Expires.Value > DateTimeOffset.UtcNow) return got.Content.Headers.Expires.Value.UtcDateTime;
            return DateTime.UtcNow.AddDays(7);
        }

        private static void Write(string file, byte[] png, string tag, DateTime until)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (FileStream s = File.Create(tmp))
            {
                s.Write(png, 0, png.Length);
                byte[] t = string.IsNullOrEmpty(tag) ? null : Encoding.UTF8.GetBytes(tag);
                if (t != null && t.Length < 200) { s.Write(Mark, 0, Mark.Length); s.Write(t, 0, t.Length); s.WriteByte((byte)t.Length); }   // readers of PNG stop at its end
            }
            File.SetLastWriteTimeUtc(tmp, until);
            try { if (File.Exists(file)) File.Delete(file); File.Move(tmp, file); }
            catch (Exception) { try { File.Delete(tmp); } catch (Exception) { } }   // being drawn right now: the old one stays
        }

        private static string TagOf(byte[] b)
        {
            int n = b.Length == 0 ? 0 : b[b.Length - 1], at = b.Length - 1 - n - Mark.Length;
            if (n == 0 || at < 8) return null;
            for (int i = 0; i < Mark.Length; i++) if (b[at + i] != Mark[i]) return null;
            return Encoding.UTF8.GetString(b, at + Mark.Length, n);
        }

        private static List<FileInfo> Files()
        {
            DirectoryInfo dir = new DirectoryInfo(Root);
            return dir.Exists ? dir.GetFiles("*", SearchOption.AllDirectories).ToList() : new List<FileInfo>();
        }

        public static long Size() { try { return Files().Sum(f => f.Length); } catch (Exception) { return 0; } }

        public static void Clear() { foreach (FileInfo f in Files()) try { f.Delete(); } catch (Exception) { } }

        // at the start: over the limit, those fetched longest ago go, down to four fifths of it
        private static void Tidy()
        {
            try
            {
                List<FileInfo> all = Files();
                foreach (FileInfo f in all.Where(f => f.Extension == ".tmp" && f.CreationTimeUtc < DateTime.UtcNow.AddHours(-1))) try { f.Delete(); } catch (Exception) { }
                long size = all.Sum(f => f.Length);
                if (size <= Limit) return;
                foreach (FileInfo f in all.OrderBy(f => f.LastWriteTimeUtc))
                {
                    if (size <= Limit * 4 / 5) break;
                    long n = f.Length;
                    try { f.Delete(); size -= n; } catch (Exception) { }
                }
            }
            catch (Exception) { }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Web.Http;

namespace Gram
{
    /// <summary>How much may be fetched before it is asked for, by the network the phone is on.</summary>
    internal static class Net
    {
        public static readonly HttpClient Web = new HttpClient();

        /// <summary>For videos kept as files: not a second time in the system's own cache.</summary>
        public static readonly HttpClient Plain = MakePlain();

        private static HttpClient MakePlain()
        {
            var f = new Windows.Web.Http.Filters.HttpBaseProtocolFilter();
            f.CacheControl.WriteBehavior = Windows.Web.Http.Filters.HttpCacheWriteBehavior.NoCache;
            return new HttpClient(f);
        }

        private static int _room = -1;

        static Net() { try { NetworkInformation.NetworkStatusChanged += s => _room = -1; } catch (Exception) { } }

        /// <summary>2: nobody counts the bytes; 1: mobile data; 0: abroad, over the limit or no network.</summary>
        public static int Room { get { int r = _room; if (r < 0) _room = r = Ask; return r; } }   // asked once per network: the feed looks at it for every row

        private static int Ask
        {
            get
            {
                try
                {
                    ConnectionProfile p = NetworkInformation.GetInternetConnectionProfile();
                    if (p == null) return 0;
                    ConnectionCost c = p.GetConnectionCost();
                    if (c.Roaming || c.OverDataLimit || c.ApproachingDataLimit) return 0;
                    return c.NetworkCostType == NetworkCostType.Unrestricted ? 2 : 1;
                }
                catch (Exception) { return 0; }
            }
        }
    }

    /// <summary>
    /// The next reels, whole, in the temporary folder: a swipe then plays from the phone. One download at a time, and only once the reel on
    /// screen has opened. Everything here runs on the screen's thread but the download itself.
    /// </summary>
    internal static class ReelAhead
    {
        private const ulong MostBytes = 30 * 1024 * 1024;
        private static readonly Dictionary<string, StorageFile> Ready = new Dictionary<string, StorageFile>();
        private static readonly HashSet<string> Failed = new HashSet<string>();
        private static readonly List<string> Order = new List<string>();   // the oldest first
        private static List<Post> _wanted = new List<Post>();
        private static CancellationTokenSource _stop;
        private static string _now;
        private static bool _busy, _go, _ours;
        private static Task _sweep;
        private static readonly List<StorageFile> Stuck = new List<StorageFile>();   // still held by the player when they were to go
        private static int _name;

        public static int Many { get { int room = Net.Room; return Ui.LowMemory ? Math.Min(room, 1) : room; } }

        public static StorageFile Get(Post p)
        {
            StorageFile f;
            return p != null && p.Pk != null && Ready.TryGetValue(p.Pk, out f) ? f : null;
        }

        /// <summary>It did not play: not used again.</summary>
        public static void Drop(Post p)
        {
            if (p == null || p.Pk == null) return;
            Failed.Add(p.Pk);
            Remove(p.Pk);
        }

        /// <param name="start">False: what is no longer wanted stops, but nothing new begins (the reel on screen has the network for itself).</param>
        /// <param name="shown">The one on screen: its file stays.</param>
        public static void Want(IEnumerable<Post> next, bool start, Post shown = null)
        {
            _wanted = next.Where(p => p != null && !string.IsNullOrEmpty(p.Pk) && p.Slides != null && p.Slides.Count > 0 && p.First.IsVideo).ToList();
            _go = start;
            if (_now != null && _stop != null && !_wanted.Any(p => p.Pk == _now)) { _ours = true; _stop.Cancel(); }
            // six at most: the ones to come, the one on screen and a few already seen
            while (Order.Count > 6)
            {
                string old = Order.FirstOrDefault(k => (shown == null || shown.Pk != k) && !_wanted.Any(p => p.Pk == k));
                if (old == null) break;
                Remove(old);
            }
            if (start) Pump();
        }

        public static void Clear()
        {
            Want(new Post[0], false);
            foreach (string k in Order.ToList()) Remove(k);
            Failed.Clear();
        }

        private static void Remove(string key)
        {
            StorageFile f;
            Order.Remove(key);
            if (!Ready.TryGetValue(key, out f)) return;
            Ready.Remove(key);
            Delete(f);
        }

        // one the player still holds is tried again with the next one, and the start of the app takes whatever is left
        private static async void Delete(StorageFile f)
        {
            List<StorageFile> all = new List<StorageFile>(Stuck) { f };
            Stuck.Clear();
            foreach (StorageFile x in all) try { await x.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (FileNotFoundException) { } catch (Exception) { Stuck.Add(x); }
        }

        /// <summary>At the start of the app: the reels of the last time go.</summary>
        public static void Sweep()
        {
            if (_sweep != null) return;
            _sweep = Task.Run(async () =>
            {
                try
                {
                    StorageFolder dir = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("reels", CreationCollisionOption.OpenIfExists);
                    foreach (StorageFile old in await dir.GetFilesAsync()) try { await old.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
                }
                catch (Exception) { }
            });
        }

        private static async void Pump()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                while (_go)
                {
                    Post p = _wanted.FirstOrDefault(x => !Ready.ContainsKey(x.Pk) && !Failed.Contains(x.Pk));
                    if (p == null) break;
                    string key = p.Pk, url = p.First.VideoUrl, name = "reel" + (++_name) + ".mp4";
                    Sweep();
                    ulong most = Net.Room > 1 ? MostBytes : MostBytes / 3;
                    _ours = false;
                    StorageFile f = null;
                    using (CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
                    {
                        _stop = stop;
                        _now = key;
                        try { f = await Task.Run(() => FetchAsync(url, name, most, stop.Token)); }
                        catch (Exception ex) { if (!(ex is OperationCanceledException)) Ui.Trace("reel adiante: " + ex.GetType().Name + " " + ex.HResult.ToString("X8") + " " + ex.Message); }
                        _stop = null;
                        _now = null;
                    }
                    if (f != null) { Ready[key] = f; Order.Add(key); }
                    else if (!_ours) Failed.Add(key);   // not stopped by us: it plays from the network instead
                }
            }
            finally { _busy = false; }
        }

        private static async Task<StorageFile> FetchAsync(string url, string name, ulong most, CancellationToken stop)
        {
            await _sweep.ConfigureAwait(false);
            StorageFolder dir = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("reels", CreationCollisionOption.OpenIfExists);
            StorageFile file = null;
            bool whole = false;
            try
            {
                using (HttpRequestMessage ask = new HttpRequestMessage(HttpMethod.Get, new Uri(url)))
                using (HttpResponseMessage r = await Net.Plain.SendRequestAsync(ask, HttpCompletionOption.ResponseHeadersRead).AsTask(stop).ConfigureAwait(false))
                {
                    r.EnsureSuccessStatusCode();
                    ulong? size = r.Content.Headers.ContentLength;
                    if (size > most) throw new IOException("grande demais: " + size);
                    file = await dir.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                    ulong got = 0;
                    using (IInputStream from = await r.Content.ReadAsInputStreamAsync().AsTask(stop).ConfigureAwait(false))
                    using (IRandomAccessStream to = await file.OpenAsync(FileAccessMode.ReadWrite))
                    {
                        IBuffer part = new Windows.Storage.Streams.Buffer(65536);
                        while (true)
                        {
                            IBuffer have = await from.ReadAsync(part, part.Capacity, InputStreamOptions.Partial).AsTask(stop).ConfigureAwait(false);
                            if (have.Length == 0) break;
                            got += have.Length;
                            if (got > most) throw new IOException("grande demais");
                            await to.WriteAsync(have).AsTask(stop).ConfigureAwait(false);
                        }
                        await to.FlushAsync();
                    }
                    if (got == 0 || (size != null && got != size.Value)) throw new IOException("incompleto: " + got);
                }
                stop.ThrowIfCancellationRequested();
                whole = true;
                return file;
            }
            finally { if (!whole && file != null) try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { } }
        }
    }

    /// <summary>
    /// The pictures of the posts just below the rows the list has made ready, decoded at the size the feed shows them. The row then has its
    /// picture and its true height at once. A handful only: a decoded picture is about 2 MB. On the screen's thread.
    /// </summary>
    internal static class FeedAhead
    {
        private static readonly Dictionary<string, BitmapImage> Ready = new Dictionary<string, BitmapImage>();
        private static readonly List<string> Order = new List<string>();
        private static readonly HashSet<string> Tried = new HashSet<string>();
        private static List<Slide> _wanted = new List<Slide>();
        private static int _last;
        private static bool _busy;
        private static string _now;
        private static CancellationTokenSource _stop;

        public static BitmapImage Get(string url) { BitmapImage b; return url != null && Ready.TryGetValue(url, out b) ? b : null; }

        /// <summary>The row came first and asks for the picture itself: not twice.</summary>
        public static void Asked(string url)
        {
            Tried.Add(url);
            if (url == _now && _stop != null) _stop.Cancel();
        }

        /// <summary>The list made the row at this place ready; going down, the pictures after it are fetched.</summary>
        public static void At(IList<Post> feed, int index)
        {
            bool down = index > _last || index == 0;
            _last = index;
            if (!down) return;
            int many = Net.Room * (Ui.LowMemory ? 1 : 2);
            _wanted = feed.Skip(index + 1).Take(many).Where(p => p.Slides != null && p.Slides.Count > 0 && !string.IsNullOrEmpty(p.First.ImageUrl)).Select(p => p.First).ToList();
            Pump();
        }

        private static async void Pump()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                await Task.Delay(250);   // the rows being made now ask for their own pictures first
                while (true)
                {
                    Slide s = _wanted.FirstOrDefault(x => !Tried.Contains(x.ImageUrl));
                    if (s == null) break;
                    string url = s.ImageUrl;
                    if (Tried.Count > 400) Tried.Clear();
                    Tried.Add(url);
                    try
                    {
                        using (CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                        {
                            _stop = stop;
                            _now = url;
                            IBuffer bytes = await Net.Web.GetBufferAsync(new Uri(url)).AsTask(stop.Token);
                            _stop = null;
                            BitmapImage b = Ui.Image(url, (int)s.FeedWidth, Ui.LowMemory ? 480 : 720);
                            BitmapImage image = new BitmapImage { DecodePixelType = b.DecodePixelType, DecodePixelWidth = b.DecodePixelWidth };
                            using (InMemoryRandomAccessStream m = new InMemoryRandomAccessStream())
                            {
                                await m.WriteAsync(bytes);
                                m.Seek(0);
                                await image.SetSourceAsync(m);
                            }
                            s.Shape(image.PixelWidth, image.PixelHeight);
                            Ready[url] = image;
                            Order.Add(url);
                        }
                    }
                    catch (Exception) { }   // the row asks for it itself, as always
                    finally { _stop = null; _now = null; }
                    int most = Ui.LowMemory ? 3 : 7;
                    while (Order.Count > most) { Ready.Remove(Order[0]); Tried.Remove(Order[0]); Order.RemoveAt(0); }
                }
            }
            finally { _busy = false; }
        }

        /// <summary>The app left the screen: the memory is given back.</summary>
        public static void Clear() { _wanted = new List<Slide>(); Ready.Clear(); Order.Clear(); Tried.Clear(); }
    }
}

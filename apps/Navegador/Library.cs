using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml.Media;

namespace Navegador
{
    // one row of the favourites, the history or the downloads
    public sealed class Entry
    {
        public string Title { get; set; }
        public string Url { get; set; }     // a page, or the file's path for a download
        public long Ticks { get; set; }
        public string Host { get { return Browser.Host(Url); } }
        public string Shown { get { return string.IsNullOrWhiteSpace(Title) ? Host : Title; } }
        public string Sub { get; set; }
        public string Letter { get { string s = Shown ?? string.Empty; return s.Length == 0 ? "?" : s.Substring(0, 1).ToUpperInvariant(); } }
        public Brush Fill { get { return new SolidColorBrush(Browser.ColorForHost(Host.Length > 0 ? Host : Shown ?? "?")); } }
        public DateTime When { get { return new DateTime(Ticks, DateTimeKind.Utc).ToLocalTime(); } }
    }

    // Favourites, history and downloads, each a small JSON file in LocalFolder (the settings store caps a value at 8 KB).
    internal static class Library
    {
        public const int HistoryMax = 400;
        public static readonly List<Entry> Favorites = new List<Entry>();
        public static readonly List<Entry> History = new List<Entry>();
        public static readonly List<Entry> Downloads = new List<Entry>();
        private static Task _load;
        public static bool Loaded { get { return _load != null && _load.IsCompleted; } }

        // one reading for everyone: whoever asks waits for the same one
        public static Task LoadAsync() { return _load ?? (_load = LoadCore()); }

        private static async Task LoadCore()
        {
            await Read("favoritos.json", Favorites);
            await Read("historico.json", History);
            await Read("transferencias.json", Downloads);
        }

        // the lists whose file is there and could not be read: they are never written over, and are read again before the next write
        private static readonly HashSet<string> Unread = new HashSet<string>();
        public static bool Failed(List<Entry> items) { return Unread.Contains(items == Favorites ? "favoritos.json" : items == History ? "historico.json" : "transferencias.json"); }

        private static async Task<bool> Read(string name, List<Entry> into)
        {
            try
            {
                List<Entry> read = await Rocka.Guarda.ListAsync(name, o => new Entry { Title = o.GetNamedString("t", string.Empty), Url = o.GetNamedString("u", string.Empty), Ticks = (long)o.GetNamedNumber("w", 0) });
                into.AddRange(read.Where(r => !into.Any(x => x.Url == r.Url && x.Ticks == r.Ticks)));   // after a failure: what was added meanwhile stays on top
                Unread.Remove(name);
                return true;
            }
            catch (Exception ex) { Unread.Add(name); Log.Write("biblioteca: " + name + " " + ex.Message); return false; }
        }

        /// <summary>Reads again what could not be read before.</summary>
        public static async Task RetryAsync()
        {
            await LoadAsync();
            if (Failed(Favorites)) await Read("favoritos.json", Favorites);
            if (Failed(History)) await Read("historico.json", History);
            if (Failed(Downloads)) await Read("transferencias.json", Downloads);
        }

        // writes are one at a time and gathered: a burst of pages (redirects) is one write a second later;
        // the text goes to a .tmp first and replaces the file whole, so a killed app never leaves it empty
        private static readonly System.Threading.SemaphoreSlim Gate = new System.Threading.SemaphoreSlim(1, 1);
        private static readonly HashSet<string> Dirty = new HashSet<string>();

        private static async void Write(string name, List<Entry> items)
        {
            if (!Loaded) return;   // never over a file not read yet
            lock (Dirty) { if (!Dirty.Add(name)) return; }
            await Task.Delay(1000);
            await FlushOne(name, items);
        }

        private static async Task FlushOne(string name, List<Entry> items)
        {
            lock (Dirty) { if (!Dirty.Remove(name)) return; }
            if (Unread.Contains(name) && !await Read(name, items)) return;
            await Gate.WaitAsync();
            try
            {
                JsonArray a = new JsonArray();
                foreach (Entry e in items.ToList())
                {
                    JsonObject o = new JsonObject();
                    o["t"] = JsonValue.CreateStringValue(e.Title ?? string.Empty);
                    o["u"] = JsonValue.CreateStringValue(e.Url ?? string.Empty);
                    o["w"] = JsonValue.CreateNumberValue(e.Ticks);
                    a.Add(o);
                }
                await Rocka.Guarda.WriteAsync(name, a.Stringify());
            }
            catch (Exception ex) { Log.Write("biblioteca: " + name + " " + ex.Message); }
            finally { Gate.Release(); }
        }

        /// <summary>The file changed under us (a backup put back).</summary>
        public static async Task ReadFavoritesAgainAsync()
        {
            if (_load == null) return;
            Favorites.Clear();
            await Read("favoritos.json", Favorites);
        }

        /// <summary>What waits to be written, now (the app is being suspended).</summary>
        public static async Task FlushAsync()
        {
            await FlushOne("favoritos.json", Favorites);
            await FlushOne("historico.json", History);
            await FlushOne("transferencias.json", Downloads);
        }

        public static void SaveFavorites() { Write("favoritos.json", Favorites); }
        public static void SaveHistory() { Write("historico.json", History); }
        public static void SaveDownloads() { Write("transferencias.json", Downloads); }

        public static bool IsFavorite(string url) { return Favorites.Any(f => f.Url == url); }

        /// <summary>Adds or removes the page; true when it is a favourite afterwards.</summary>
        public static bool ToggleFavorite(string url, string title)
        {
            Entry e = Favorites.FirstOrDefault(f => f.Url == url);
            if (e != null) { Favorites.Remove(e); SaveFavorites(); return false; }
            Favorites.Insert(0, new Entry { Url = url, Title = title, Ticks = DateTime.UtcNow.Ticks });
            SaveFavorites();
            return true;
        }

        // the same page again within the hour moves to the top instead of a second row
        public static void Visit(string url, string title)
        {
            Entry top = History.FirstOrDefault();
            if (top != null && top.Url == url) { top.Title = title; return; }
            Entry same = History.FirstOrDefault(h => h.Url == url && DateTime.UtcNow.Ticks - h.Ticks < TimeSpan.TicksPerHour);
            if (same != null) History.Remove(same);
            History.Insert(0, new Entry { Url = url, Title = title, Ticks = DateTime.UtcNow.Ticks });
            while (History.Count > HistoryMax) History.RemoveAt(History.Count - 1);
            SaveHistory();
        }

        public static void Downloaded(string path, string name)
        {
            Downloads.Insert(0, new Entry { Url = path, Title = name, Ticks = DateTime.UtcNow.Ticks });
            while (Downloads.Count > 100)
            {
                Entry gone = Downloads[Downloads.Count - 1];
                Downloads.RemoveAt(Downloads.Count - 1);
                if (gone.Url != null && gone.Url.StartsWith("fal:", StringComparison.Ordinal))
                    try { Windows.Storage.AccessCache.StorageApplicationPermissions.FutureAccessList.Remove(gone.Url.Substring(4)); } catch (Exception) { }
            }
            SaveDownloads();
        }
    }
}

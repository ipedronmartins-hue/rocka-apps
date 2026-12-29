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
        /// <summary>A favourite: the name of the folder it is in, or nothing.</summary>
        public string Folder { get; set; }
        /// <summary>A folder of favourites is a row like the others, with this mark and its name for an address: one file, one order, one backup.</summary>
        public const string FolderMark = "pasta:";
        public bool IsFolder { get { return Url != null && Url.StartsWith(FolderMark, StringComparison.Ordinal); } }
        /// <summary>The button at the end of the row: a cross takes it away, the dots open its menu.</summary>
        public string Glyph { get { return Dots ? "\uE712" : "\uE711"; } }
        public bool Dots { get; set; }
        public string Host { get { return Browser.Host(Url); } }
        public string Shown { get { return IsFolder ? Title : string.IsNullOrWhiteSpace(Title) ? Host : Title; } }
        public string Sub { get; set; }
        public string Letter { get { if (IsFolder) return "\uE8B7"; string s = Shown ?? string.Empty; return s.Length == 0 ? "?" : s.Substring(0, 1).ToUpperInvariant(); } }
        public FontFamily LetterFont { get { return new FontFamily(IsFolder ? "Segoe MDL2 Assets" : "Segoe UI Semibold"); } }
        public Brush Fill { get { return new SolidColorBrush(IsFolder ? Browser.BrandColor : Browser.ColorForHost(Host.Length > 0 ? Host : Shown ?? "?")); } }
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
                List<Entry> read = await Rocka.Guarda.ListAsync(name, o => new Entry { Title = o.GetNamedString("t", string.Empty), Url = o.GetNamedString("u", string.Empty), Ticks = (long)o.GetNamedNumber("w", 0), Folder = o.GetNamedString("p", string.Empty) });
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
                    if (!string.IsNullOrEmpty(e.Folder)) o["p"] = JsonValue.CreateStringValue(e.Folder);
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

        // ---- the folders of the favourites ----

        public static List<string> Folders { get { return Favorites.Where(f => f.IsFolder).Select(f => f.Title).ToList(); } }

        /// <summary>False when there is one with that name already.</summary>
        public static bool AddFolder(string name)
        {
            if (Folders.Contains(name)) return false;
            Favorites.Insert(Favorites.FindLastIndex(f => f.IsFolder) + 1, new Entry { Title = name, Url = Entry.FolderMark + name, Ticks = DateTime.UtcNow.Ticks });
            SaveFavorites();
            return true;
        }

        public static bool RenameFolder(Entry folder, string name)
        {
            if (Folders.Contains(name)) return folder.Title == name;
            foreach (Entry e in Favorites) if (e.Folder == folder.Title) e.Folder = name;
            folder.Title = name;
            folder.Url = Entry.FolderMark + name;
            SaveFavorites();
            return true;
        }

        /// <summary>Only the folder goes: what was in it goes back to the main list.</summary>
        public static void RemoveFolder(Entry folder)
        {
            foreach (Entry e in Favorites) if (e.Folder == folder.Title) e.Folder = string.Empty;
            Favorites.Remove(folder);
            SaveFavorites();
        }

        /// <summary>The rows seen together: the folders, or the pages of one folder, or those of none.</summary>
        private static bool Together(Entry a, Entry b) { return a.IsFolder == b.IsFolder && (a.IsFolder || In(a) == In(b)); }

        /// <summary>The folder a favourite is seen in; a name with no folder (an old backup put back) counts as none.</summary>
        public static string In(Entry e) { return !string.IsNullOrEmpty(e.Folder) && Favorites.Any(f => f.IsFolder && f.Title == e.Folder) ? e.Folder : string.Empty; }

        public static bool Move(Entry e, int step)
        {
            List<Entry> with = Favorites.Where(x => Together(x, e)).ToList();
            int to = with.IndexOf(e) + step;
            if (to < 0 || to >= with.Count) return false;
            int a = Favorites.IndexOf(e), b = Favorites.IndexOf(with[to]);
            Favorites[a] = with[to];
            Favorites[b] = e;
            SaveFavorites();
            return true;
        }

        public static string FavoritesFile()
        {
            return Bookmarks.Write(Favorites.Select(f => f.IsFolder ? new Bookmarks.Row { Folder = f.Title } : new Bookmarks.Row { Folder = In(f), Title = f.Shown, Url = f.Url, Seconds = f.Ticks > Epoch ? (f.Ticks - Epoch) / TimeSpan.TicksPerSecond : 0 }));
        }

        private static readonly long Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

        /// <summary>Joins another browser's favourites to these; the pages already here stay as they are. How many pages came in, and how many the file has.</summary>
        public static int[] Bring(string html)
        {
            List<Bookmarks.Row> rows = Bookmarks.Read(html);
            HashSet<string> here = new HashSet<string>(Favorites.Select(f => f.Url)), folders = new HashSet<string>(Folders);
            int came = 0, pages = 0, at = Favorites.FindLastIndex(f => f.IsFolder) + 1;
            foreach (Bookmarks.Row r in rows)
            {
                if (r.Url == null)
                {
                    if (folders.Add(r.Folder)) Favorites.Insert(at++, new Entry { Title = r.Folder, Url = Entry.FolderMark + r.Folder, Ticks = DateTime.UtcNow.Ticks });
                    continue;
                }
                pages++;
                if (!here.Add(r.Url)) continue;
                Favorites.Add(new Entry { Title = r.Title, Url = r.Url, Folder = r.Folder, Ticks = r.Seconds > 0 ? Epoch + r.Seconds * TimeSpan.TicksPerSecond : DateTime.UtcNow.Ticks });
                came++;
            }
            SaveFavorites();
            return new[] { came, pages };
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

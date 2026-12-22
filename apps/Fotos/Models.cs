using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Search;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Media.Imaging;

namespace Fotos
{
    // One picture of the library. The thumbnail and the full image are loaded on demand, so a long list costs little memory.
    public sealed class PhotoItem : INotifyPropertyChanged
    {
        private BitmapImage _thumb, _full;
        private bool _thumbLoading, _fullLoading;

        public PhotoItem(StorageFile file)
        {
            File = file;
        }

        public StorageFile File { get; private set; }
        public string Name { get { return File.Name; } }
        public bool IsVideo { get { return Library.IsVideoFile(File); } }
        public Visibility VideoVisibility { get { return IsVideo ? Visibility.Visible : Visibility.Collapsed; } }

        public BitmapImage Thumb
        {
            get { return _thumb; }
            private set { _thumb = value; Notify("Thumb"); }
        }

        public BitmapImage Full
        {
            get { return _full; }
            private set { _full = value; Notify("Full"); }
        }

        // the viewer shows each picture at the size of the screen (the zoom works on top of that)
        public double ViewWidth { get { return Window.Current.Bounds.Width; } }
        public double ViewHeight { get { return Window.Current.Bounds.Height; } }

        public async void EnsureThumb()
        {
            if (_thumb != null || _thumbLoading) return;
            _thumbLoading = true;
            try
            {
                using (StorageItemThumbnail t = await File.GetThumbnailAsync(IsVideo ? ThumbnailMode.VideosView : ThumbnailMode.PicturesView, 200))
                {
                    if (t != null)
                    {
                        BitmapImage bmp = new BitmapImage();
                        await bmp.SetSourceAsync(t);
                        Thumb = bmp;
                    }
                }
            }
            catch (Exception) { }
            _thumbLoading = false;
        }

        public async Task EnsureFullAsync()
        {
            if (_full != null || _fullLoading) return;
            _fullLoading = true;
            try
            {
                // a video is shown by its cover, at the size of the screen; a touch plays it in the phone's own player
                if (IsVideo)
                {
                    using (StorageItemThumbnail t = await File.GetThumbnailAsync(ThumbnailMode.VideosView, 720))
                    {
                        if (t != null) { BitmapImage cover = new BitmapImage(); await cover.SetSourceAsync(t); Full = cover; }
                    }
                    _fullLoading = false;
                    return;
                }
                using (var s = await File.OpenReadAsync())
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.DecodePixelWidth = 1080;   // enough for a 720p phone; a 16 MP original would use ~64 MB
                    await bmp.SetSourceAsync(s);
                    Full = bmp;
                }
            }
            catch (Exception) { }
            _fullLoading = false;
        }

        public void ReleaseFull()
        {
            if (_full != null) Full = null;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Notify(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    // The pictures of a query, loaded 60 at a time as the list scrolls.
    public sealed class PhotoCollection : ObservableCollection<PhotoItem>, ISupportIncrementalLoading
    {
        private const int Page = 60;
        private readonly StorageFileQueryResult _query;
        private bool _done;

        public PhotoCollection(StorageFileQueryResult query)
        {
            _query = query;
        }

        public bool HasMoreItems { get { return !_done; } }

        public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count)
        {
            return AsyncInfo.Run(async ct =>
            {
                IReadOnlyList<StorageFile> files = await _query.GetFilesAsync((uint)Count, Page);
                foreach (StorageFile f in files) Add(new PhotoItem(f));
                if (files.Count < Page) _done = true;
                return new LoadMoreItemsResult { Count = (uint)files.Count };
            });
        }
    }

    internal static class Library
    {
        public static readonly string[] Types = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".mp4", ".mov", ".m4v", ".wmv" };

        public static bool IsVideoFile(StorageFile f)
        {
            string e = (f.FileType ?? string.Empty).ToLowerInvariant();
            return e == ".mp4" || e == ".mov" || e == ".m4v" || e == ".wmv";
        }

        public static StorageFileQueryResult Query(StorageFolder folder, bool deep)
        {
            QueryOptions o = new QueryOptions(CommonFileQuery.DefaultQuery, Types);
            o.FolderDepth = deep ? FolderDepth.Deep : FolderDepth.Shallow;
            o.IndexerOption = IndexerOption.UseIndexerWhenAvailable;
            o.SortOrder.Add(new SortEntry { PropertyName = "System.ItemDate", AscendingOrder = false });   // newest first
            return folder.CreateFileQueryWithOptions(o);
        }

        /// <summary>
        /// The query, made so that it finds the pictures: first through the phone's indexer, which is quick and sorted by date, and, if the
        /// indexer says there are none (it is empty on a phone that has not indexed yet, or whose index was lost), by reading the folders
        /// themselves, newest first by modified date.
        /// </summary>
        public static async System.Threading.Tasks.Task<StorageFileQueryResult> OpenAsync(StorageFolder folder, bool deep)
        {
            StorageFileQueryResult indexed = Query(folder, deep);
            try { if (await indexed.GetItemCountAsync() > 0) return indexed; }
            catch (Exception) { }
            QueryOptions o = new QueryOptions(CommonFileQuery.OrderByDate, Types);
            o.FolderDepth = deep ? FolderDepth.Deep : FolderDepth.Shallow;
            o.IndexerOption = IndexerOption.DoNotUseIndexer;
            return folder.CreateFileQueryWithOptions(o);
        }

        // the thumbnails are loaded as the grid creates each cell; the cell size makes three columns
        public static void OnContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args, double cell)
        {
            if (args.InRecycleQueue) return;
            args.ItemContainer.Width = cell;
            args.ItemContainer.Height = cell;
            args.ItemContainer.Margin = new Thickness(1);
            PhotoItem item = args.Item as PhotoItem;
            if (item != null) item.EnsureThumb();
        }

        public static double Cell()
        {
            double width = Window.Current.Bounds.Width;   // grids run edge to edge with 2 px gaps
            return Math.Max(60, Math.Floor(width / 3) - 2);
        }
    }

    // A folder of the Pictures library (Camera Roll, Saved Pictures, Screenshots...).
    public sealed class FolderItem : INotifyPropertyChanged
    {
        private BitmapImage _cover;
        private string _count = string.Empty;

        public FolderItem(StorageFolder folder)
        {
            Folder = folder;
        }

        public StorageFolder Folder { get; private set; }
        public string Name { get { return Folder.DisplayName; } }

        public string Count
        {
            get { return _count; }
            private set { _count = value; Notify("Count"); }
        }

        public BitmapImage Cover
        {
            get { return _cover; }
            private set { _cover = value; Notify("Cover"); }
        }

        public async void LoadAsync()
        {
            try
            {
                StorageFileQueryResult q = await Library.OpenAsync(Folder, true);
                uint n = await q.GetItemCountAsync();
                Count = n == 1 ? "1 item" : n + " itens";
                if (n == 0) return;
                IReadOnlyList<StorageFile> first = await q.GetFilesAsync(0, 1);
                if (first.Count == 0) return;
                using (StorageItemThumbnail t = await first[0].GetThumbnailAsync(ThumbnailMode.PicturesView, 200))
                {
                    if (t == null) return;
                    BitmapImage bmp = new BitmapImage();
                    await bmp.SetSourceAsync(t);
                    Cover = bmp;
                }
            }
            catch (Exception) { }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Notify(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    // Favourites: just the file paths, one per line in the app's own folder.
    internal static class Favs
    {
        private const string FileName = "favoritas.txt";
        private static HashSet<string> _paths;

        /// <summary>Throws when the file is there and could not be read.</summary>
        public static async Task LoadAsync()
        {
            if (_paths != null) return;
            HashSet<string> read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in (await Rocka.Guarda.ReadAsync(FileName) ?? string.Empty).Split('\n'))
            {
                string p = line.Trim();
                if (p.Length > 0) read.Add(p);
            }
            if (_paths == null) _paths = read;
        }

        public static bool Has(string path)
        {
            return _paths != null && _paths.Contains(path);
        }

        public static IList<string> All()
        {
            return _paths == null ? new List<string>() : _paths.ToList();
        }

        public static async Task<bool> ToggleAsync(string path)
        {
            await LoadAsync();
            bool now = !_paths.Remove(path);
            if (now) _paths.Add(path);
            await SaveAsync();
            return now;
        }

        public static async Task RemoveAsync(string path)
        {
            await LoadAsync();
            if (_paths.Remove(path)) await SaveAsync();
        }

        public static async Task<List<Windows.Data.Json.JsonObject>> ToCopyAsync()
        {
            await LoadAsync();
            return _paths.Select(p => Rocka.Copia.Word(p)).ToList();
        }

        public static async Task FromCopyAsync(List<Windows.Data.Json.JsonObject> put, List<string> gone)
        {
            await LoadAsync();
            foreach (string p in gone) _paths.Remove(p);
            foreach (var o in put) _paths.Add(Rocka.Copia.Word(o));
            await SaveAsync();
        }

        private static async Task SaveAsync()
        {
            try { await Rocka.Guarda.WriteAsync(FileName, string.Join("\n", _paths.ToArray())); }
            catch (Exception) { _paths = null; throw; }
        }
    }
}

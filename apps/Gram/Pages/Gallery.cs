using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Search;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Gram
{
    /// <summary>One photo of the phone's library, shown in the in-app gallery with its thumbnail filled in a little at a time.</summary>
    public sealed class GalleryItem : INotifyPropertyChanged
    {
        public StorageFile File;
        private ImageSource _thumb;
        public ImageSource Thumb { get { return _thumb; } private set { _thumb = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Thumb")); } }
        public event PropertyChangedEventHandler PropertyChanged;

        public async Task LoadThumbAsync()
        {
            if (_thumb != null) return;
            try
            {
                using (StorageItemThumbnail t = await File.GetThumbnailAsync(ThumbnailMode.PicturesView, 160))
                {
                    if (t == null) return;
                    BitmapImage image = new BitmapImage();
                    await image.SetSourceAsync(t);
                    Thumb = image;
                }
            }
            catch (Exception) { }
        }
    }

    /// <summary>The newest photos of the library, read in pages so that a big library never sits in memory at once.</summary>
    public sealed class GalleryList
    {
        public readonly ObservableCollection<GalleryItem> Items = new ObservableCollection<GalleryItem>();
        private StorageFileQueryResult _query;
        private uint _next;
        private bool _more = true, _busy;
        public string Error;

        public async Task<bool> MoreAsync()
        {
            if (_busy || !_more) return false;
            _busy = true;
            try
            {
                if (_query == null)
                {
                    QueryOptions options = new QueryOptions(CommonFileQuery.OrderByDate, new[] { ".jpg", ".jpeg", ".png" });
                    options.FolderDepth = FolderDepth.Deep;
                    _query = KnownFolders.PicturesLibrary.CreateFileQueryWithOptions(options);
                }
                var files = await _query.GetFilesAsync(_next, 30);
                if (files.Count < 30) _more = false;
                _next += (uint)files.Count;
                // newest first is what OrderByDate gives; the thumbnails come one by one behind the list
                GalleryItem[] added = new GalleryItem[files.Count];
                for (int i = 0; i < files.Count; i++) { added[i] = new GalleryItem { File = files[i] }; Items.Add(added[i]); }
                foreach (GalleryItem item in added) await item.LoadThumbAsync();
            }
            catch (Exception ex) { _more = false; Error = Rocka.Falhas.Say(ex); }
            _busy = false;
            return true;
        }
    }
}

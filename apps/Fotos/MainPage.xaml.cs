using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Fotos
{
    public sealed partial class MainPage : Page
    {
        private readonly double _cell = Library.Cell();
        private PhotoCollection _recent;
        private bool _loading;

        private void Thanks_Click(object sender, RoutedEventArgs e) { Rocka.Obrigado.Mostrar(); }

        public MainPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = NavigationCacheMode.Required;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            await ReloadAsync(_recent == null);
            if (_recent != null && !_loading) await LoadAlbumsAsync();
        }

        private async Task ReloadAsync(bool full)
        {
            if (_loading) return;
            _loading = true;
            try
            {
                string lists = null;   // favourites or albums that could not be read: said at the end, the pictures show anyway
                try { await Favs.LoadAsync(); } catch (Exception ex) { lists = Rocka.Falhas.Say(ex); }
                if (full)
                {
                    _recent = new PhotoCollection(await Library.OpenAsync(KnownFolders.PicturesLibrary, true));
                    RecentGrid.ItemsSource = _recent;
                    await _recent.LoadMoreItemsAsync(60);
                    RecentStatus.Text = _recent.Count == 0 ? "Ainda não há fotografias no telemóvel." : string.Empty;
                    await LoadFoldersAsync();
                }
                await LoadFavoritesAsync();
                if (lists != null) FavStatus.Text = lists;
                try { await LoadAlbumsAsync(); } catch (Exception ex) { AlbumStatus.Text = Rocka.Falhas.Say(ex); }
            }
            catch (UnauthorizedAccessException)
            {
                RecentStatus.Text = "A app não tem acesso às fotografias. Em Definições, Privacidade, ativa o acesso à biblioteca de imagens para esta app.";
            }
            catch (Exception ex)
            {
                RecentStatus.Text = "Não consegui ler as fotografias: " + Rocka.Falhas.Say(ex);
            }
            _loading = false;
        }

        // albums are read again each time the page comes back: what was added or taken out in the meantime shows in the count
        private async Task LoadAlbumsAsync()
        {
            await Albums.LoadAsync();
            List<AlbumRow> rows = new List<AlbumRow>();
            foreach (string name in Albums.Names)
            {
                AlbumRow row = new AlbumRow(name);
                rows.Add(row);
                row.LoadAsync();
            }
            AlbumList.ItemsSource = rows;
            AlbumStatus.Text = rows.Count == 0 ? "Ainda não tens álbuns. Toca em \"novo álbum\", ou abre uma fotografia e escolhe \"adicionar a um álbum\"." : string.Empty;
        }

        private async void NewAlbum_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string name = await AlbumDialogs.AskNameAsync();
                if (name != null) await LoadAlbumsAsync();
            }
            catch (Exception ex) { AlbumStatus.Text = Rocka.Falhas.Say(ex); }
        }

        private void Album_Click(object sender, ItemClickEventArgs e)
        {
            AlbumRow row = e.ClickedItem as AlbumRow;
            if (row == null) return;
            AlbumPage.Current = row.Name;
            Frame.Navigate(typeof(AlbumPage));
        }

        private void Search_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SearchPage)); }

        private async Task LoadFoldersAsync()
        {
            IReadOnlyList<StorageFolder> folders = await KnownFolders.PicturesLibrary.GetFoldersAsync();
            List<FolderItem> items = new List<FolderItem>();
            foreach (StorageFolder f in folders)
            {
                FolderItem item = new FolderItem(f);
                items.Add(item);
                item.LoadAsync();
            }
            FolderList.ItemsSource = items;
            FolderStatus.Text = items.Count == 0 ? "Não há pastas na biblioteca de imagens." : string.Empty;
        }

        // favourites: a file that is not there now is only left out of the page: it may be on a card that was taken out
        private async Task LoadFavoritesAsync()
        {
            ObservableCollection<PhotoItem> list = new ObservableCollection<PhotoItem>();
            foreach (string path in Favs.All())
            {
                try
                {
                    StorageFile f = await StorageFile.GetFileFromPathAsync(path);
                    list.Add(new PhotoItem(f));
                }
                catch (Exception) { }
            }
            FavGrid.ItemsSource = list;
            FavStatus.Text = list.Count == 0 ? "Toca na estrela de uma fotografia para a guardar aqui." : string.Empty;
        }

        private void Recent_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Library.OnContainerChanging(sender, args, _cell);
        }

        private void Fav_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Library.OnContainerChanging(sender, args, _cell);
        }

        private void Recent_Click(object sender, ItemClickEventArgs e)
        {
            Open(_recent, e.ClickedItem as PhotoItem);
        }

        private void Fav_Click(object sender, ItemClickEventArgs e)
        {
            Open(FavGrid.ItemsSource as IList<PhotoItem>, e.ClickedItem as PhotoItem);
        }

        private async void Open(IList<PhotoItem> items, PhotoItem item)
        {
            if (items == null || item == null) return;
            // diagnostic: build the page first; if its XAML does not load on this phone, say so (and the code) instead of failing silently
            try { Activator.CreateInstance(typeof(ViewerPage)); }
            catch (Exception ex)
            {
                Exception root = ex.InnerException ?? ex;
                await new Windows.UI.Popups.MessageDialog("O XAML da pagina ViewerPage nao carrega neste telemovel.\n0x" + root.HResult.ToString("X8") + " " + root.GetType().Name, "Diagnostico").ShowAsync();
                return;
            }
            ViewerPage.Items = items;
            ViewerPage.Start = items.IndexOf(item);
            Frame.Navigate(typeof(ViewerPage));
        }

        private void Folder_Click(object sender, ItemClickEventArgs e)
        {
            FolderItem folder = e.ClickedItem as FolderItem;
            if (folder == null) return;
            FolderPage.Current = folder;
            Frame.Navigate(typeof(FolderPage));
        }

        private async void Camera_Click(object sender, RoutedEventArgs e)
        {
            try { await Windows.System.Launcher.LaunchUriAsync(new Uri("microsoft.windows.camera:")); }
            catch (Exception) { }
        }

        // a short video or a photo with music over it
        private void Clip_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(ClipPage)); }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await ReloadAsync(true);
        }
    }
}

using System;
using System.Collections.ObjectModel;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Fotos
{
    // The pictures of one album (its name is passed through Current). A long touch on a picture takes it out of the album, not off the phone.
    public sealed partial class AlbumPage : Page
    {
        public static string Current;

        private readonly double _cell = Library.Cell();
        private readonly ObservableCollection<PhotoItem> _photos = new ObservableCollection<PhotoItem>();

        public AlbumPage()
        {
            this.InitializeComponent();
            Grid.ItemsSource = _photos;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            if (Current == null) return;
            Rocka.Lang.SetSkip(TitleText, true);   // the name a person gave
            TitleText.Text = Current;
            _photos.Clear();
            try { await Albums.LoadAsync(); }
            catch (Exception ex) { StatusText.Text = Rocka.Falhas.Say(ex); return; }
            int missing = 0;
            foreach (string path in Albums.Paths(Current))
            {
                try { _photos.Add(new PhotoItem(await StorageFile.GetFileFromPathAsync(path))); }
                catch (Exception) { missing++; }   // it may only be out of reach (a card taken out): it stays in the album
            }
            StatusText.Text = missing > 0 ? (missing == 1 ? "1 item não está agora no telemóvel." : missing + Rocka.Lang.L(" itens não estão agora no telemóvel.")) : _photos.Count == 0 ? "O álbum está vazio. Abre uma fotografia e escolhe \"adicionar a um álbum\"." : string.Empty;
        }

        private void Grid_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Library.OnContainerChanging(sender, args, _cell);
        }

        private void Grid_Click(object sender, ItemClickEventArgs e)
        {
            PhotoItem item = e.ClickedItem as PhotoItem;
            if (item == null) return;
            ViewerPage.Items = _photos;
            ViewerPage.Start = _photos.IndexOf(item);
            Frame.Navigate(typeof(ViewerPage));
        }

        private void Cell_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) CellMenu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Cell_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) CellMenu(sender as FrameworkElement);
        }

        private void CellMenu(FrameworkElement element)
        {
            PhotoItem item = element != null ? element.DataContext as PhotoItem : null;
            if (item == null) return;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem remove = new MenuFlyoutItem { Text = "tirar do álbum" };
            remove.Click += async (s, a) =>
            {
                try { await Albums.RemoveAsync(Current, item.File.Path); _photos.Remove(item); }
                catch (Exception ex) { StatusText.Text = Rocka.Falhas.Say(ex); }
            };
            menu.Items.Add(remove);
            menu.ShowAt(element);
        }

        private async void DeleteAlbum_Click(object sender, RoutedEventArgs e)
        {
            ContentDialog ask = new ContentDialog
            {
                Title = Rocka.Lang.L("Apagar o álbum \"") + Current + "\"?",
                Content = "O álbum desaparece. As fotografias e os vídeos continuam no telemóvel.",
                PrimaryButtonText = "apagar álbum",
                SecondaryButtonText = "cancelar"
            };
            if (await ask.ShowAsync() != ContentDialogResult.Primary) return;
            try { await Albums.DeleteAsync(Current); }
            catch (Exception ex) { StatusText.Text = Rocka.Falhas.Say(ex); return; }
            if (Frame.CanGoBack) Frame.GoBack();
        }
    }
}

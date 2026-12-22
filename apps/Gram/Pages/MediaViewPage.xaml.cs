using System;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    // A photo or a video sent in a conversation, on its own screen; "guardar" keeps it in the phone's Pictures.
    public sealed partial class MediaViewPage : Page
    {
        private DirectItem _item;

        public MediaViewPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _item = e.Parameter as DirectItem;
            if (_item == null) return;
            Uri u;
            if (_item.IsVideo && Uri.TryCreate(_item.VideoUrl, UriKind.Absolute, out u))
            {
                Zoom.Visibility = Visibility.Collapsed;
                Player.Visibility = Visibility.Visible;
                Player.Source = u;
            }
            else if (Uri.TryCreate(_item.PicUrl, UriKind.Absolute, out u))
                Picture.Source = new BitmapImage(u) { DecodePixelWidth = Ui.LowMemory ? 720 : 1080, DecodePixelType = DecodePixelType.Physical };
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            Player.Stop();
            Player.Source = null;
            Picture.Source = null;
        }

        private void Zoom_SizeChanged(object sender, SizeChangedEventArgs e) { Picture.Width = Zoom.ViewportWidth; Picture.Height = Zoom.ViewportHeight; }

        private void Zoom_DoubleTapped(object sender, Windows.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
        {
            if (Zoom.ZoomFactor > 1.1f) { Zoom.ChangeView(0, 0, 1); return; }
            Windows.Foundation.Point p = e.GetPosition(Picture);
            Zoom.ChangeView(p.X * 2.5 - Zoom.ViewportWidth / 2, p.Y * 2.5 - Zoom.ViewportHeight / 2, 2.5f);
        }

        // kept in Pictures\Instagram, only on this touch
        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_item == null) return;
            string url = _item.IsVideo ? _item.VideoUrl : _item.PicUrl;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return;
            Status.Text = Rocka.Lang.L("a guardar...");
            StorageFile file = null;
            bool saved = false;
            try
            {
                StorageFolder pictures = KnownFolders.PicturesLibrary;
                StorageFolder folder = await pictures.CreateFolderAsync("Instagram", CreationCollisionOption.OpenIfExists);
                file = await folder.CreateFileAsync("direct_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + (_item.IsVideo ? ".mp4" : ".jpg"), CreationCollisionOption.GenerateUniqueName);
                using (Windows.Web.Http.HttpClient http = new Windows.Web.Http.HttpClient())
                {
                    Windows.Storage.Streams.IBuffer data = await Rocka.Prazo.Within(http.GetBufferAsync(u), 300);   // a video can be long
                    await FileIO.WriteBufferAsync(file, data);
                }
                saved = true;
                Status.Text = Rocka.Lang.L("Guardado em Imagens > Instagram.");
            }
            catch (Exception ex) { Status.Text = Rocka.Lang.L("Não guardei: ") + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            if (!saved && file != null) try { await file.DeleteAsync(); } catch (Exception) { }   // the empty one just made here
        }
    }
}

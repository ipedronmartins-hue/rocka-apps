using System;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    // A new post or a new story, from a photo or a video of the phone. Nothing leaves the phone before "publicar" is touched, and the
    // button is touched once: while a publication is on its way it cannot be sent again.
    public sealed partial class ComposePage : Page
    {
        private StorageFile _file;
        private bool _isVideo, _busy;

        public ComposePage()
        {
            this.InitializeComponent();
            Where.SelectedIndex = 0;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            // leaving while something is being sent would lose track of whether it was published
            App.BackHandler = () => _busy;
            // a photo shared from another app (a screenshot, Photos, Zap...): it is already chosen
            StorageFile shared = e.Parameter as StorageFile;
            if (shared != null && _file == null) { Task take = TakeAsync(shared); }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { App.BackHandler = null; }

        private bool ToStory { get { return Where.SelectedIndex == 1; } }

        private void Where_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (Caption == null) return;
            Caption.Visibility = ToStory ? Visibility.Collapsed : Visibility.Visible;
            CloseFriends.Visibility = ToStory ? Visibility.Visible : Visibility.Collapsed;
            Check();
        }

        // what can be published is said before the button is offered, not after it is touched
        private void Check()
        {
            if (Go == null) return;
            if (_file == null) { Go.IsEnabled = false; return; }
            if (_isVideo && ToStory)
            {
                Go.IsEnabled = false;
                Status.Text = "Vídeo em story ainda não é possível nesta app: o motor só sabe publicar vídeo no perfil. Escolhe uma foto, ou muda para publicação.";
                return;
            }
            Status.Text = string.Empty;
            Go.IsEnabled = !_busy;
        }

        // photos come from the in-app gallery; the system picker, which suspends the app, stays behind "outras pastas"
        private GalleryList _gallery;

        private async void Pick_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            if (_gallery == null)
            {
                _gallery = new GalleryList();
                GalleryGrid.ItemsSource = _gallery.Items;
            }
            GalleryPanel.Visibility = Visibility.Visible;
            App.BackHandler = () =>
            {
                if (GalleryPanel.Visibility == Visibility.Visible) { GalleryPanel.Visibility = Visibility.Collapsed; return true; }
                return _busy;
            };
            if (_gallery.Items.Count == 0)
            {
                await _gallery.MoreAsync();
                GalleryEmpty.Text = _gallery.Items.Count == 0 ? "Não encontrei fotos na biblioteca de imagens" + (_gallery.Error != null ? " (" + _gallery.Error + ")" : string.Empty) + ". Usa \"outras pastas\"." : string.Empty;
            }
        }

        private void GalleryGrid_Loaded(object sender, RoutedEventArgs e)
        {
            ScrollViewer scroller = FindScroller(GalleryGrid);
            if (scroller != null) scroller.ViewChanged += async (s, a) =>
            {
                if (_gallery != null && scroller.ScrollableHeight - scroller.VerticalOffset < 400) await _gallery.MoreAsync();
            };
        }

        private static ScrollViewer FindScroller(DependencyObject root)
        {
            for (int i = 0; i < Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            {
                DependencyObject child = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                ScrollViewer sv = child as ScrollViewer;
                if (sv != null) return sv;
                sv = FindScroller(child);
                if (sv != null) return sv;
            }
            return null;
        }

        private async void Gallery_ItemClick(object sender, ItemClickEventArgs e)
        {
            GalleryItem item = e.ClickedItem as GalleryItem;
            GalleryPanel.Visibility = Visibility.Collapsed;
            if (item != null) await TakeAsync(item.File);
        }

        private async void Other_Click(object sender, RoutedEventArgs e)
        {
            GalleryPanel.Visibility = Visibility.Collapsed;
            if (_busy) return;
            try
            {
                FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                foreach (string type in new[] { ".jpg", ".jpeg", ".png", ".mp4", ".mov" }) picker.FileTypeFilter.Add(type);
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null) return;
                await TakeAsync(file);
            }
            catch (Exception ex) { Status.Text = "Não consegui abrir o ficheiro: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
        }

        // the camera screen of the phone takes the photo and hands it back; the app itself never touches the camera
        private async void Camera_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            try
            {
                Windows.Media.Capture.CameraCaptureUI camera = new Windows.Media.Capture.CameraCaptureUI();
                camera.PhotoSettings.Format = Windows.Media.Capture.CameraCaptureUIPhotoFormat.Jpeg;
                camera.PhotoSettings.AllowCropping = false;
                StorageFile file = await camera.CaptureFileAsync(Windows.Media.Capture.CameraCaptureUIMode.Photo);
                if (file == null) return;   // back without a photo
                await TakeAsync(file);
            }
            catch (Exception ex) { Status.Text = "A câmara não abriu: " + Friendly.Pt(Rocka.Falhas.Say(ex)) + " Tira a foto na app Câmara e escolhe-a da galeria."; }
        }

        private async Task TakeAsync(StorageFile file)
        {
            try
            {
                _file = file;
                string ext = (file.FileType ?? string.Empty).ToLowerInvariant();
                _isVideo = ext == ".mp4" || ext == ".mov";
                VideoBadge.Visibility = _isVideo ? Visibility.Visible : Visibility.Collapsed;
                BasicProperties size = await file.GetBasicPropertiesAsync();
                FileNote.Text = file.Name + " · " + (size.Size / 1048576.0).ToString("0.0") + " MB"
                    + (_isVideo ? " · vídeo de 3 a 60 segundos; num telemóvel com pouca memória a preparação pode demorar minutos" : string.Empty);
                try
                {
                    using (StorageItemThumbnail thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 480))
                    {
                        BitmapImage image = new BitmapImage();
                        if (thumb != null) await image.SetSourceAsync(thumb);
                        Preview.Source = image;
                        PreviewBox.Visibility = Visibility.Visible;
                    }
                }
                catch (Exception) { PreviewBox.Visibility = Visibility.Collapsed; }   // no picture of it: the name is enough
                Check();
            }
            catch (Exception ex) { Status.Text = "Não consegui abrir o ficheiro: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
        }

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _file == null) return;
            _busy = true;
            Go.IsEnabled = false;
            Busy.Visibility = Visibility.Visible;
            Progress<string> step = new Progress<string>(text => Status.Text = Friendly.Pt(text));
            try
            {
                Ui.Trace("publicar: " + (ToStory ? "story" : "perfil") + (_isVideo ? " video" : " foto"));
                Status.Text = _isVideo ? "A preparar o vídeo..." : "A preparar a foto...";
                string link = await Ig.PublishAsync(_file, _isVideo, ToStory, Caption.Text, CloseFriends.IsOn, step);
                Ui.Trace("publicar: feito");
                Status.Text = ToStory ? "Story publicada." : "Publicado." + (link == null ? string.Empty : " " + link);
                _file = null;
                Caption.Text = string.Empty;
                FileNote.Text = string.Empty;
                PreviewBox.Visibility = Visibility.Collapsed;
            }
            catch (IgException ex)
            {
                Ui.Trace("publicar: recusado " + ex.Status);
                if (ex.NeedsLogin) { _busy = false; App.ToLogin(); return; }
                // not sent again by itself: the person looks at the profile first, so that nothing is published twice
                Status.Text = Rocka.Falhas.Say(ex) + " Antes de tentar outra vez, vê no teu perfil se não ficou publicado.";
            }
            catch (Exception ex)
            {
                Ui.Trace("publicar: falhou " + ex.GetType().Name + " " + ex.Message);
                Status.Text = "Não publicou: " + Friendly.Pt(Rocka.Falhas.Say(ex));
            }
            Busy.Visibility = Visibility.Collapsed;
            _busy = false;
            if (_file != null) Go.IsEnabled = !(_isVideo && ToStory);
        }
    }
}

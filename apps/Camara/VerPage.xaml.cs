using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Search;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Rocka;

namespace Camara
{
    /// <summary>The last pictures of the camera folder, one at a time; the living ones play the moment before by themselves.</summary>
    public sealed partial class VerPage : Page
    {
        private const int Most = 80;
        private readonly List<StorageFile> _files = new List<StorageFile>();
        private byte[] _film;
        private int _turn;
        private bool _shareFilm, _gone;

        public VerPage()
        {
            this.InitializeComponent();
            Empty.Text = Lingua.T("Ainda não há fotografias.", "No pictures yet.");
            AgainText.Text = Lingua.T("ver o momento", "play the moment");
            ShareText.Text = Lingua.T("partilhar", "share");
            FilmText.Text = Lingua.T("só o vídeo", "video only");
            DeleteText.Text = Lingua.T("apagar", "delete");
            // the page is still turning when the first ones come in: they follow the size of the screen
            Flip.SizeChanged += (s, e) => { for (int i = 0; i < Flip.Items.Count; i++) { Image im = ImageAt(i); if (im != null) { im.MaxWidth = e.NewSize.Width; im.MaxHeight = e.NewSize.Height; } } };
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DataTransferManager.GetForCurrentView().DataRequested += Asked;
            Guardar.Feito += Saved;
            try { SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility = AppViewBackButtonVisibility.Visible; } catch (Exception) { }
            Bar.Visibility = Visibility.Collapsed;
            List<StorageFile> all = new List<StorageFile>();
            try { all = await FilesAsync(Most); } catch (Exception) { }
            if (_gone) return;
            // one written meanwhile is already here (Saved)
            foreach (StorageFile f in all) if (!_files.Any(x => x.Path == f.Path)) { _files.Add(f); Flip.Items.Add(Room()); }
            Say();
            if (_files.Count > 0) { Flip.SelectedIndex = 0; Turned(); }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _gone = true;
            DataTransferManager.GetForCurrentView().DataRequested -= Asked;
            Guardar.Feito -= Saved;
            Stop();
            MediaPlayer p = Film.MediaPlayer;
            if (p != null) { Film.SetMediaPlayer(null); p.Dispose(); }
        }

        /// <summary>The newest pictures of the camera folder, newest first.</summary>
        internal static async Task<List<StorageFile>> FilesAsync(int most)
        {
            IReadOnlyList<StorageFile> all;
            // the ordered question is quick with thousands of files, but some phones refuse it for this folder
            try { all = await Guardar.Rolo.GetFilesAsync(CommonFileQuery.OrderByDate, 0, (uint)(most * 2)); }
            catch (Exception) { all = null; }
            if (all == null || all.Count == 0) all = await Guardar.Rolo.GetFilesAsync();   // others answer it with nothing
            return all.Where(f => f.FileType.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || f.FileType.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.DateCreated).Take(most).ToList();
        }

        private void Say()
        {
            Empty.Visibility = _files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Bar.Visibility = _files.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (_files.Count == 0) Again.Visibility = Visibility.Collapsed;
        }

        private static ScrollViewer Room()
        {
            return new ScrollViewer
            {
                ZoomMode = ZoomMode.Enabled, MinZoomFactor = 1, MaxZoomFactor = 4, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Content = new Image { Stretch = Stretch.Uniform }
            };
        }

        private void Flip_Changed(object sender, SelectionChangedEventArgs e) { Turned(); }

        // the one on screen and its two neighbours have a picture; the others give theirs back
        private async void Turned()
        {
            int at = Flip.SelectedIndex, me = ++_turn;
            Stop();
            _film = null;
            Again.Visibility = FilmButton.Visibility = Visibility.Collapsed;
            if (at < 0 || at >= _files.Count) return;
            StorageFile f = _files[at];
            for (int i = 0; i < _files.Count; i++) if (Math.Abs(i - at) > 1) { Image other = ImageAt(i); if (other != null) other.Source = null; }
            foreach (int i in new[] { at, at - 1, at + 1 })
            {
                if (i < 0 || i >= _files.Count) continue;
                await LoadAsync(i);
                if (me != _turn || _gone) return;
            }
            byte[] film = await Guardar.FilmOfAsync(f);
            if (me != _turn || _gone || film == null) return;
            _film = film;
            Again.Visibility = FilmButton.Visibility = Visibility.Visible;
            Play();
        }

        // the list tells of a new choice while it is still being filled: its rooms may be fewer than the files
        private Image ImageAt(int i) { return i < Flip.Items.Count ? (Flip.Items[i] as ScrollViewer)?.Content as Image : null; }

        private async Task LoadAsync(int i)
        {
            Image im = ImageAt(i);
            if (im == null) return;
            if (Flip.ActualWidth > 0) { im.MaxWidth = Flip.ActualWidth; im.MaxHeight = Flip.ActualHeight; }
            if (im.Source != null) return;
            try
            {
                BitmapImage b = new BitmapImage { DecodePixelWidth = 1440 };
                using (IRandomAccessStream s = await _files[i].OpenAsync(FileAccessMode.Read)) await b.SetSourceAsync(s);
                im.Source = b;
            }
            catch (Exception) { }
        }

        // ---- the moment before ----

        private async void Play()
        {
            byte[] b = _film; int me = _turn;
            if (b == null) return;
            try
            {
                InMemoryRandomAccessStream s = new InMemoryRandomAccessStream();
                await s.WriteAsync(b.AsBuffer());
                s.Seek(0);
                if (me != _turn || _gone) { s.Dispose(); return; }
                if (Film.MediaPlayer == null)
                {
                    MediaPlayer p = new MediaPlayer { IsMuted = true, AutoPlay = true };
                    p.CommandManager.IsEnabled = false;   // the music that is playing is left alone
                    p.MediaOpened += (x, y) => { var go = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (_film != null) FilmBox.Visibility = Visibility.Visible; }); };
                    p.MediaEnded += (x, y) => { var go = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => FilmBox.Visibility = Visibility.Collapsed); };
                    p.MediaFailed += (x, y) => { var go = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => FilmBox.Visibility = Visibility.Collapsed); };
                    Film.SetMediaPlayer(p);
                }
                Film.MediaPlayer.Source = MediaSource.CreateFromStream(s, "video/mp4");
            }
            catch (Exception) { FilmBox.Visibility = Visibility.Collapsed; }
        }

        private void Stop()
        {
            FilmBox.Visibility = Visibility.Collapsed;
            try { if (Film.MediaPlayer != null) Film.MediaPlayer.Source = null; } catch (Exception) { }
        }

        private void Again_Click(object sender, RoutedEventArgs e) { Play(); }

        // one taken a moment ago is written now: it goes to the front
        private async void Saved(StorageFile f, Exception why)
        {
            if (f == null || _gone) return;
            // the same picture seen while it was still being made better: that file is gone, this one takes its place
            foreach (StorageFile old in _files.Where(x => x.Path != f.Path && x.Name.Length >= 18 && f.Name.StartsWith(x.Name.Substring(0, 18), StringComparison.Ordinal)).ToList())
            {
                try { if (await Guardar.Rolo.TryGetItemAsync(old.Name) != null) continue; } catch (Exception) { continue; }
                int at = _files.IndexOf(old);
                if (_gone || at < 0) return;
                if (_files.Any(x => x.Path == f.Path)) { _files.RemoveAt(at); Flip.Items.RemoveAt(at); continue; }
                _files[at] = f;
                ((Image)((ScrollViewer)Flip.Items[at]).Content).Source = null;
                if (Math.Abs(Flip.SelectedIndex - at) <= 1) Turned();
                return;
            }
            if (_gone || _files.Any(x => x.Path == f.Path)) return;
            _files.Insert(0, f);
            Flip.Items.Insert(0, Room());
            Say();
            if (_files.Count == 1) Flip.SelectedIndex = 0;
        }

        // ---- send and delete ----

        private void Share_Click(object sender, RoutedEventArgs e) { _shareFilm = false; DataTransferManager.ShowShareUI(); }
        private void ShareFilm_Click(object sender, RoutedEventArgs e) { _shareFilm = true; DataTransferManager.ShowShareUI(); }

        private async void Asked(DataTransferManager sender, DataRequestedEventArgs e)
        {
            int at = Flip.SelectedIndex; byte[] film = _film; bool only = _shareFilm;
            if (at < 0 || at >= _files.Count) { e.Request.FailWithDisplayText(Empty.Text); return; }
            StorageFile f = _files[at];
            DataRequestDeferral wait = e.Request.GetDeferral();
            try
            {
                if (only && film != null)
                {
                    f = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(f.DisplayName + ".mp4", CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteBytesAsync(f, film);
                }
                e.Request.Data.Properties.Title = f.Name;
                e.Request.Data.SetStorageItems(new[] { f });
                if (!only) e.Request.Data.SetBitmap(RandomAccessStreamReference.CreateFromFile(f));
            }
            catch (Exception ex) { e.Request.FailWithDisplayText(ex.Message.Trim()); }
            finally { wait.Complete(); }
        }

        private bool _asking;
        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            int at = Flip.SelectedIndex;
            if (_asking || at < 0 || at >= _files.Count) return;
            StorageFile f = _files[at];
            _asking = true;
            try
            {
                ContentDialog d = new ContentDialog { Title = Lingua.T("Apagar esta fotografia?", "Delete this picture?"), Content = Lingua.T("Sai do telemóvel e não há forma de a trazer de volta.", "It leaves the phone and there is no way to bring it back."), PrimaryButtonText = Lingua.T("apagar", "delete"), SecondaryButtonText = Lingua.T("ficar com ela", "keep it"), RequestedTheme = ElementTheme.Dark };
                if (await d.ShowAsync() != ContentDialogResult.Primary) return;
                await f.DeleteAsync();
                at = _files.IndexOf(f);
                if (at < 0) return;
                _files.RemoveAt(at);
                Flip.Items.RemoveAt(at);
                Say();
                Turned();
            }
            catch (Exception ex) { Empty.Text = Lingua.T("Não consegui apagar: ", "I could not delete it: ") + ex.Message.Trim(); Empty.Visibility = Visibility.Visible; }
            finally { _asking = false; }
        }
    }
}

using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    /// <summary>The reels the hub already has, the touched one first.</summary>
    public sealed class ReelsArgs
    {
        public System.Collections.Generic.List<Post> Items;
        public string Next;
    }

    // Reels full screen, swiped up and down as on Instagram. One MediaPlayer for the whole page (a 1 GB phone): it is laid over
    // the reel in sight and given that reel's video; the others only show their cover. A touch pauses, two touches like.
    public sealed partial class ReelsPage : Page
    {
        private readonly ObservableCollection<Post> _reels = new ObservableCollection<Post>();
        private MediaPlayer _player;
        private string _next;
        private bool _loading, _started, _paused;
        private int _tapSerial;
        private static bool _muted;   // kept while the app is open

        public ReelsPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;   // back from the comments or a profile: the same reel, the same list
            Flip.ItemsSource = _reels;
            Paint();
        }

        // one player, made when the page shows and thrown away when it is left for good
        private void MakePlayer()
        {
            if (_player != null) return;
            _player = new MediaPlayer { IsLoopingEnabled = true, AutoPlay = true, IsMuted = _muted };
            _player.MediaOpened += (s, a) => Ui(() => { Busy.IsActive = false; Player.Opacity = 1; });
            _player.MediaFailed += (s, a) => Ui(() => { Busy.IsActive = false; Note.Text = Rocka.Lang.L("Este reel não abriu. Desliza para o seguinte."); });
            Player.SetMediaPlayer(_player);
        }

        private void Ui(Windows.UI.Core.DispatchedHandler a) { Task t = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, a).AsTask(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            MakePlayer();
            ReelsArgs given = e.Parameter as ReelsArgs;
            if (e.NavigationMode == NavigationMode.New && given != null && given.Items.Count > 0)
            {
                _started = true;
                _reels.Clear();
                _next = given.Next;
                _loading = true;   // the list picks its first reel as soon as it has one: not yet the end that asks for more
                foreach (Post p in given.Items) _reels.Add(p);
                _loading = false;
                if (Flip.SelectedIndex < 0) Flip.SelectedIndex = 0;
                return;
            }
            if (_started) { if (!_paused) _player.Play(); return; }   // back from the comments or a profile: the same reel goes on
            _started = true;
            LoadMore();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            if (_player == null) return;
            _player.Pause();
            if (e.NavigationMode != NavigationMode.Back) return;
            // left for good: the decoder goes, and a later visit starts afresh
            Player.SetMediaPlayer(null);
            _player.Source = null;
            _player.Dispose();
            _player = null;
            _started = false;
            _next = null;
            _reels.Clear();
            NavigationCacheMode = NavigationCacheMode.Disabled;
        }

        private async void LoadMore()
        {
            if (_loading) return;
            if (_reels.Count > 0 && _next == null) return;
            _loading = true;
            try
            {
                Ig.Page<Post> page = await Ig.GridAsync(Ig.Reels, Ig.MyId, _next);
                _next = page.Next;
                foreach (Post p in page.Items.Where(x => x != null && x.Slides != null && x.Slides.Count > 0 && x.First.IsVideo)) _reels.Add(p);
                if (_reels.Count == 0) { Busy.IsActive = false; Note.Text = Rocka.Lang.L("O Instagram não mandou reels. Tenta daqui a pouco."); }
                else if (Flip.SelectedIndex < 0) Flip.SelectedIndex = 0;
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                Busy.IsActive = false;
                Note.Text = Rocka.Lang.L("Os reels não abriram: ") + Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { Busy.IsActive = false; Note.Text = Rocka.Lang.L("Os reels não abriram: ") + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            finally { _loading = false; }
        }

        private Post Current { get { return Flip.SelectedItem as Post; } }

        private void Flip_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            Post p = Current;
            Paint();
            if (p == null) return;
            Note.Text = string.Empty;
            Busy.IsActive = true;
            Player.Opacity = 0;   // the last frame of the reel before is not left over the new cover
            if (_player == null) return;
            _paused = false;
            Paused.Visibility = Visibility.Collapsed;
            try { _player.Source = MediaSource.CreateFromUri(new Uri(p.First.VideoUrl)); }
            catch (Exception) { Busy.IsActive = false; Note.Text = Rocka.Lang.L("Este reel não abriu. Desliza para o seguinte."); }
            // the next page is asked for a few reels before the end
            if (Flip.SelectedIndex >= _reels.Count - 3) LoadMore();
        }

        private void Paint()
        {
            Post p = Current;
            Over.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
            SoundButton.Content = _muted ? "" : "";
            if (p == null) return;
            Who.Text = "@" + p.User.Username;
            Caption.Text = p.Caption ?? string.Empty;
            LikeButton.Content = p.LikeGlyph;
            LikeButton.Foreground = p.Liked ? new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xED, 0x49, 0x56)) : new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.White);
            LikeCount.Text = p.LikeCountText;
            CommentCount.Text = p.CommentCountText;
        }

        // one touch pauses or goes on; it waits a moment in case a second touch (the like) follows
        private async void Flip_Tapped(object sender, TappedRoutedEventArgs e)
        {
            int serial = ++_tapSerial;
            await Task.Delay(260);
            if (serial != _tapSerial || Current == null) return;
            _paused = !_paused;
            if (_player == null) return;
            if (_paused) _player.Pause(); else _player.Play();
            Paused.Visibility = _paused ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Flip_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            ++_tapSerial;
            Post p = Current;
            if (p != null && !p.Liked) Like(p, true);
        }

        private void Like_Click(object sender, RoutedEventArgs e) { Post p = Current; if (p != null) Like(p, !p.Liked); }

        private async void Like(Post p, bool like)
        {
            p.SetLiked(like);
            Paint();
            try { await Ig.LikeAsync(p, like); }
            catch (IgException ex) { p.SetLiked(!like); Paint(); if (ex.NeedsLogin) { App.ToLogin(); return; } Note.Text = ex.Message; }
            catch (Exception ex) { p.SetLiked(!like); Paint(); Note.Text = Friendly.Pt(Rocka.Falhas.Say(ex)); }
        }

        private void Comments_Click(object sender, RoutedEventArgs e) { Post p = Current; if (p != null) Frame.Navigate(typeof(PostPage), p); }

        private void Share_Click(object sender, RoutedEventArgs e) { Post p = Current; if (p != null) ShareSheet.Show(p, sender as FrameworkElement, text => Note.Text = text ?? string.Empty); }

        private void Sound_Click(object sender, RoutedEventArgs e)
        {
            _muted = !_muted;
            if (_player != null) _player.IsMuted = _muted;
            Paint();
        }

        private void Who_Tapped(object sender, TappedRoutedEventArgs e) { e.Handled = true; Post p = Current; if (p != null) Frame.Navigate(typeof(ProfilePage), p.User); }

        // the caption opens whole, and closes again
        private void Caption_Tapped(object sender, TappedRoutedEventArgs e) { e.Handled = true; Caption.MaxLines = Caption.MaxLines == 0 ? 3 : 0; }
    }
}

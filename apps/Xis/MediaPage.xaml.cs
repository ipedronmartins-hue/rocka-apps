using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Xis
{
    public sealed class MediaArgs
    {
        public Tweet Post;
        public int Index;
    }

    // Full-screen pictures and videos of one post. Only the video on screen plays (it was opened by a touch);
    // GIFs loop without sound, as on X.
    public sealed partial class MediaPage : Page
    {
        private readonly List<MediaElement> _players = new List<MediaElement>();
        private bool _building;   // while the pages are added the flip view selects on its own: nothing loads then
        private List<MediaItem> _items = new List<MediaItem>();

        public MediaPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            MediaArgs args = e.Parameter as MediaArgs;
            if (args == null || args.Post == null) return;
            _items = args.Post.Media.Count > 0 ? args.Post.Media : new List<MediaItem> { new MediaItem { Url = args.Post.PhotoUrl, Ratio = args.Post.PhotoRatio, Video = args.Post.VideoUrl } };
            _building = true;
            Pages.Items.Clear();
            _players.Clear();
            int decode = (int)Math.Min(1080, Window.Current.Bounds.Width * Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel);
            foreach (MediaItem m in _items)
            {
                Uri u;
                if (m.IsVideo && Uri.TryCreate(m.Video, UriKind.Absolute, out u))
                {
                    MediaElement player = new MediaElement { AutoPlay = false, AreTransportControlsEnabled = true, Stretch = Stretch.Uniform, Tag = u };
                    if (Uri.TryCreate(m.Url, UriKind.Absolute, out u)) player.PosterSource = new BitmapImage(u) { DecodePixelWidth = decode, DecodePixelType = DecodePixelType.Physical };
                    _players.Add(player);
                    Pages.Items.Add(player);
                    continue;
                }
                _players.Add(null);
                ScrollViewer zoom = new ScrollViewer
                {
                    ZoomMode = ZoomMode.Enabled, MinZoomFactor = 1, MaxZoomFactor = 4,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Auto
                };
                Image img = new Image { Stretch = Stretch.Uniform };
                if (Uri.TryCreate(m.Url, UriKind.Absolute, out u)) img.Source = new BitmapImage(u) { DecodePixelWidth = decode, DecodePixelType = DecodePixelType.Physical };
                // the picture fills the screen at zoom 1, whatever its shape
                zoom.SizeChanged += (s, a) => { img.Width = zoom.ViewportWidth; img.Height = zoom.ViewportHeight; };
                zoom.DoubleTapped += (s, a) =>
                {
                    if (zoom.ZoomFactor > 1.1f) zoom.ChangeView(0, 0, 1);
                    else { Windows.Foundation.Point p = a.GetPosition(img); zoom.ChangeView(p.X * 2.5 - zoom.ViewportWidth / 2, p.Y * 2.5 - zoom.ViewportHeight / 2, 2.5f); }
                };
                zoom.Content = img;
                Pages.Items.Add(zoom);
            }
            CountBox.Visibility = _items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            Pages.SelectedIndex = Math.Max(0, Math.Min(args.Index, _items.Count - 1));
            _building = false;
            Pages_SelectionChanged(null, null);
        }

        // the video on screen is loaded and plays (GIFs muted and looping); the others stop and let go
        private void Pages_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_building) return;
            int at = Pages.SelectedIndex;
            Count.Text = (at + 1) + " / " + _items.Count;
            for (int i = 0; i < _players.Count; i++)
            {
                MediaElement p = _players[i];
                if (p == null) continue;
                if (i == at) { if (p.Source == null) { p.IsMuted = _items[i].Video != null && IsGif(_items[i]); p.IsLooping = IsGif(_items[i]); p.AutoPlay = true; p.Source = (Uri)p.Tag; } }
                else { p.Stop(); p.AutoPlay = false; p.Source = null; }
            }
        }

        // X sends GIFs as small silent mp4 files from its "tweet_video" folder
        private static bool IsGif(MediaItem m) { return m.Video != null && m.Video.Contains("/tweet_video/"); }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            foreach (MediaElement p in _players) if (p != null) { p.Stop(); p.Source = null; }
            Pages.Items.Clear();
        }
    }
}

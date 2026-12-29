using System;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Tubo
{
    // A video, played inside the app by YouTube's own embedded player, with what is known about it underneath. Opened from the lists and,
    // through the "rocka-tubo:" address, from the YouTube links of the other apps.
    public sealed partial class PlayerPage : Page
    {
        private Video _video;
        private bool _liked;

        // a like on the person's own account (signed in with Google); a second touch takes it back
        private async void Like_Click(object sender, RoutedEventArgs e)
        {
            if (_video == null || string.IsNullOrEmpty(_video.Id)) return;
            int turn = _turn;
            try
            {
                await Api.RateAsync(_video.Id, !_liked);
                if (turn != _turn) return;   // another video is on the page by now
                _liked = !_liked;
                LikeButton.Label = _liked ? "gostei" : "gosto";
                LikeButton.Foreground = _liked ? (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["Brand"] : null;
            }
            catch (Exception ex) { await new Windows.UI.Popups.MessageDialog(Rocka.Falhas.Say(ex)).ShowAsync(); }
        }
        private bool _descOpen;

        public PlayerPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;   // the player stays for the next video (YouTubePlayer.NextAsync)
            Rocka.YouTubePlayer.Attach(Web);
            // 16:9 at the width of the screen, whichever way the phone is held
            SizeChanged += (s, e) => Fit();
            // the player's own full screen button: the video takes the page, lying down
            _now.Tick += async (s, e) => await TellAsync();
            Web.ContainsFullScreenElementChanged += (s, e) => Whole(Web.ContainsFullScreenElement);
        }

        // 16:9 at the width of the screen; a Short takes the page, less a strip for its buttons
        private static double Height16(double width, double height)
        {
            return Vertical && Queue != null ? Math.Max(Math.Min(320, height - 96), height - 132) : Math.Round(width * 9 / 16);
        }

        private void Fit()
        {
            PlayerBox.Height = Web.ContainsFullScreenElement ? ActualHeight : Height16(ActualWidth, ActualHeight);
        }

        private void Whole(bool on)
        {
            var view = Windows.UI.ViewManagement.ApplicationView.GetForCurrentView();
            try
            {
                Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = on
                    ? (Vertical && Queue != null ? Windows.Graphics.Display.DisplayOrientations.Portrait
                        : Windows.Graphics.Display.DisplayOrientations.Landscape | Windows.Graphics.Display.DisplayOrientations.LandscapeFlipped)
                    : Windows.Graphics.Display.DisplayOrientations.None;
                if (on) view.TryEnterFullScreenMode(); else view.ExitFullScreenMode();
            }
            catch (Exception) { }
            BottomAppBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            Fit();
        }

        /// <summary>The playlist the video was opened from, played in its order; null from anywhere else.</summary>
        public static System.Collections.Generic.IList<Video> Queue;

        /// <summary>Where in the list: by place and not by id, or a video twice in it would go round for ever.</summary>
        public static int Place;
        /// <summary>A Short: the player stands tall and the list is walked with two buttons.</summary>
        public static bool Vertical;
        private bool _auto, _seen;     // the video came by itself; it has been seen playing
        private int _skips;            // in a row, videos of a list that would not play

        private Video Following()
        {
            if (Queue == null || Place < 0 || Place + 1 >= Queue.Count || Queue[Place].Id != _id) return null;
            return Queue[Place + 1];
        }

        private void Advance(Video next, bool auto)
        {
            Place++;
            _auto = auto;
            Show(next, next.Id);
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            Video next = Following();
            if (next != null) { _skips = 0; Advance(next, Vertical); }
        }

        private void Prev_Click(object sender, RoutedEventArgs e)
        {
            if (Queue == null || Place <= 0 || Place >= Queue.Count) return;
            Video before = Queue[Place - 1];
            Place--;
            _auto = false; _skips = 0;
            Show(before, before.Id);
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Video v = e.Parameter as Video;
            _auto = false; _skips = 0;
            // back to a video the list has moved on from: its place again, or no list at all
            string opened = v != null ? v.Id : e.Parameter as string;
            if (Queue != null && (Place < 0 || Place >= Queue.Count || Queue[Place].Id != opened))
            {
                Place = -1;
                for (int i = 0; i < Queue.Count; i++) if (Queue[i].Id == opened) { Place = i; break; }
                if (Place < 0) { Queue = null; Vertical = false; }
            }
            Show(v, v != null ? v.Id : e.Parameter as string);
        }

        private async void Show(Video v, string id)
        {
            _now.Stop();
            _seen = false;
            if (string.IsNullOrEmpty(id)) { Note.Text = "Esta ligação não é de um vídeo."; return; }
            _video = v ?? new Video { Id = id };
            ForgetComments();
            TitleText.Text = _video.Title ?? string.Empty;
            MetaText.Text = _video.Meta;
            if (!Web.ContainsFullScreenElement) PlayerBox.Height = Height16(Window.Current.Bounds.Width, Window.Current.Bounds.Height - 40);
            ShortBar.Visibility = Vertical && Queue != null ? Visibility.Visible : Visibility.Collapsed;
            PrevButton.IsEnabled = Place > 0;
            Below.ChangeView(null, 0, null, true);
            RefreshFollow();

            _id = id;
            Video after = Following();
            NextButton.IsEnabled = after != null;
            NextLink.Visibility = after == null || Vertical ? Visibility.Collapsed : Visibility.Visible;
            if (after != null) NextLink.Content = Rocka.Lang.L("a seguir: ") + after.Title;
            _handedOff = false;
            int turn = ++_turn;
            // the page is the one of the video before: nothing of it stays
            Note.Text = string.Empty;
            DescCard.Visibility = Visibility.Collapsed;
            _descOpen = false; DescText.MaxLines = 8; DescMore.Text = Rocka.Lang.L("mais");
            _liked = false; LikeButton.Label = Rocka.Lang.L("gosto"); LikeButton.ClearValue(Control.ForegroundProperty);
            Loading.IsActive = true;
            bool had = _warm;
            _warm = false;   // until this video plays: leaving before that lets the player go, or it could start with nobody on the page
            bool kept = had && await Rocka.YouTubePlayer.NextAsync(Web, id, _video.Start);
            if (turn != _turn) return;
            if (kept) Watch(id, turn, true); else Rocka.YouTubePlayer.Open(Web, id, "rocka.tubo", null, _video.Start);
            _start = _video.Start;

            // the details, from the official API when the person has a key: one unit
            try
            {
                Video full = await Api.DetailsAsync(id);
                if (full != null && turn == _turn)
                {
                    _video = full;
                    TitleText.Text = full.Title;
                    MetaText.Text = full.Meta;
                    if (!string.IsNullOrWhiteSpace(full.Description))
                    {
                        DescText.Text = full.Description.Trim();
                        DescCard.Visibility = Visibility.Visible;
                        DescMore.Visibility = full.Description.Length > 300 ? Visibility.Visible : Visibility.Collapsed;
                    }
                    RefreshFollow();
                }
            }
            catch (ApiException ex) { if (turn != _turn) return; if (ex.NoKey) Note.Text = "Sem a chave da Google não há título nem descrição; o vídeo toca na mesma."; else Note.Text = ex.Message; }
            catch (Exception) { }
            if (turn == _turn) await Api.AddToHistoryAsync(_video);   // into "vistos", with whatever is known about it
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            bool whole = Web.ContainsFullScreenElement;
            if (whole) Whole(false);
            _turn++;
            _now.Stop();
            var gone = Rocka.VideoAgora.DeixarAsync(null);
            // leaving stops the sound. The player waits, paused, for the next video; a phone short of memory lets it go
            bool tight = Windows.System.MemoryManager.AppMemoryUsageLevel >= Windows.System.AppMemoryUsageLevel.High;
            if (_warm && !tight && !whole) { var stop = Rocka.YouTubePlayer.PlayAsync(Web, false); return; }
            _warm = false;
            try { Web.NavigateToString("<html><body style=\"background:#000\"></body></html>"); } catch (Exception) { }
        }

        private string _id;
        private int _turn;      // each video opened, and each leaving: what was being waited for before no longer counts
        private bool _warm;     // the player has played once and can take another video

        private const string Metro = "Rocka.Navegador_dq4cmwdyh1fdt";
        private bool _handedOff;

        private async void OpenOutside_Click(object sender, RoutedEventArgs e) { _handedOff = false; await OpenInMetroAsync(); }

        // the video in our Chromium browser (Metro); the phone's own browser only when Metro is not installed
        private async System.Threading.Tasks.Task OpenInMetroAsync()
        {
            if (string.IsNullOrEmpty(_id) || _handedOff) return;
            _handedOff = true;
            Uri watch = new Uri("https://m.youtube.com/watch?v=" + Uri.EscapeDataString(_id));
            try
            {
                if (await Windows.System.Launcher.QueryUriSupportAsync(watch, Windows.System.LaunchQuerySupportType.Uri, Metro) == Windows.System.LaunchQuerySupportStatus.Available
                    && await Windows.System.Launcher.LaunchUriAsync(watch, new Windows.System.LauncherOptions { TargetApplicationPackageFamilyName = Metro })) return;
            }
            catch (Exception) { }
            // no Metro installed: the phone's own browser rarely plays YouTube either, so say what is missing instead of failing in silence
            Note.Text = "Os vídeos precisam da app Navegador (Metro). Instala-a e volta a abrir o vídeo; o browser do telemóvel quase nunca o toca.";
            await Windows.System.Launcher.LaunchUriAsync(watch);
        }

        private static async System.Threading.Tasks.Task<bool> HasMetroAsync()
        {
            try { return await Windows.System.Launcher.QueryUriSupportAsync(new Uri("https://m.youtube.com/"), Windows.System.LaunchQuerySupportType.Uri, Metro) == Windows.System.LaunchQuerySupportStatus.Available; }
            catch (Exception) { return false; }
        }

        // the player is asked how it is until the video moves: on the phone reading its two megabytes of script takes a while. When it
        // says no, or does not start in 45 seconds, Metro gets the video if it is installed; if not, the reason stays under the player.
        private void Web_NavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            if (args.Uri == null || !args.Uri.AbsolutePath.StartsWith("/embed/", StringComparison.Ordinal)) return;   // the empty page left behind on leaving
            if (!args.IsSuccess) return;   // told by Web_NavigationFailed
            Watch(_id, _turn, false);
        }

        private async void Watch(string id, int turn, bool kept)
        {
            string state = null;
            for (int i = 0; i < 45 && !_handedOff; i++)
            {
                await System.Threading.Tasks.Task.Delay(1000);
                if (Frame == null || Frame.Content != this || turn != _turn) return;
                state = await Rocka.YouTubePlayer.StateAsync(Web, id) ?? state;
                if (turn != _turn) return;
#if DEBUG
                // on the PC: silent, and how it went is written down for the tests
                try { string t = await Web.InvokeScriptAsync("eval", new[] { "(function(){var v=document.querySelector('video');if(!v)return '-';v.muted=true;return v.currentTime.toFixed(1)+' '+v.videoWidth+'x'+v.videoHeight})()" }); System.IO.File.AppendAllText(Windows.Storage.ApplicationData.Current.LocalFolder.Path + "\\player.txt", id + " " + i + "s " + state + " | " + t + "\n"); } catch (Exception) { }
                if (turn != _turn) return;
#endif
                if (state == "playing" || (state == "ready" && i > 4)) { _warm = true; _skips = 0; Loading.IsActive = false; _still = 0; _now.Start(); return; }
                // the kept player did not take it: the whole page again, once
                if (kept && (i >= 10 || state != null && state.StartsWith("error", StringComparison.Ordinal))) { _warm = false; Rocka.YouTubePlayer.Open(Web, id, "rocka.tubo", null, _start); return; }
                if (state != null && state.StartsWith("error", StringComparison.Ordinal)) break;
            }
            if (turn != _turn) return;
            Loading.IsActive = false;
            _warm = false;
            if (_handedOff || Frame == null || Frame.Content != this) return;
            // nobody asked for this one: a list goes past what will not play here, and does not send it to Metro
            Video next = _auto && _skips < 3 ? Following() : null;
            if (next != null)
            {
                _skips++;
                Advance(next, true);
                Note.Text = Rocka.Lang.L("Passei um vídeo da lista que não toca aqui.");
                return;
            }
            int colon = state == null ? -1 : state.IndexOf(": ", StringComparison.Ordinal);
            string why = colon > 0 ? state.Substring(colon + 2) : string.Empty;
            if (await HasMetroAsync())
            {
                Note.Text = Rocka.Lang.L("O leitor do YouTube não arrancou; abri o vídeo no Metro.") + (why.Length > 0 ? " (" + why + ")" : string.Empty);
                await OpenInMetroAsync();
            }
            else Note.Text = Rocka.Lang.L("O leitor do YouTube não arrancou neste telemóvel.") + (why.Length > 0 ? " (" + why + ")" : string.Empty);
        }

        // where the video goes, for the lock screen to go on with it (docs/pesquisa-resposta-video.md). The phone being locked stops the video
        // too, a moment before or after saying the page is not seen: only what is stopped for two looks, in sight, was stopped by the person
        private readonly DispatcherTimer _now = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        private int _start, _still;

        private async System.Threading.Tasks.Task TellAsync()
        {
            if (!Window.Current.Visible || _video == null) return;
            int turn = _turn;
            string id = _id;
            int? at = await Rocka.YouTubePlayer.WhereAsync(Web);
            if (at == null || turn != _turn || !Window.Current.Visible) return;
            // in a playlist, the next one comes by itself
            if (at >= 0) _seen = true;
            // only after it was seen playing: the end of an advert before it must not count
            Video next = at < 0 && _seen ? Following() : null;
            if (next != null && await Rocka.YouTubePlayer.EndedAsync(Web))
            {
                if (turn == _turn && Frame != null && Frame.Content == this) Advance(next, true);
                return;
            }
            if (at >= 0) { _still = 0; await Rocka.VideoAgora.DeixarAsync(new Rocka.VideoAgora { Id = id, Titulo = _video.Title, Segundo = at.Value }); }
            else if (++_still == 2) await Rocka.VideoAgora.DeixarAsync(null);
        }

        private async void Web_NavigationFailed(object sender, WebViewNavigationFailedEventArgs e)
        {
            Loading.IsActive = false;
            Note.Text = Rocka.Lang.L("O leitor não abriu. Vê se há internet e volta a tentar.") + " (" + e.WebErrorStatus + ")";
        }

        private void Desc_Tapped(object sender, TappedRoutedEventArgs e)
        {
            _descOpen = !_descOpen;
            DescText.MaxLines = _descOpen ? 0 : 8;
            DescMore.Text = _descOpen ? "menos" : "mais";
        }

        private async void Browser_Click(object sender, RoutedEventArgs e)
        {
            if (_video == null) return;
            _handedOff = true;   // the watch over the player stops: coming back must not send the video out a second time
            await Rocka.Links.OpenAsync(new Uri("https://m.youtube.com/watch?v=" + _video.Id), false);
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (_video == null) return;
            Rocka.Share.Menu(sender as FrameworkElement, _video.Title, "https://youtu.be/" + _video.Id, text => Note.Text = text);
        }

        private string _commentPage = string.Empty;
        private int _commentTurn;

        private void ForgetComments()
        {
            _commentTurn++;
            _commentPage = string.Empty;
            CommentList.Children.Clear();
            CommentNote.Text = string.Empty;
            CommentMore.Content = Rocka.Lang.L("ver comentários");
            CommentMore.Visibility = Visibility.Visible;
            CommentMore.IsEnabled = true;
        }

        // asked for by hand: each page costs a unit of the person's daily quota
        private async void Comments_Click(object sender, RoutedEventArgs e)
        {
            if (_video == null) return;
            int turn = _commentTurn;
            CommentMore.IsEnabled = false;
            CommentNote.Text = string.Empty;
            try
            {
                CommentPage page = await Api.CommentsAsync(_video.Id, _commentPage);
                if (turn != _commentTurn) return;
                foreach (Comment c in page.Comments)
                {
                    var box = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
                    box.Children.Add(new TextBlock { Text = c.Who, Style = (Style)Application.Current.Resources["W11Caption"] });
                    box.Children.Add(new TextBlock { Text = c.Text, Style = (Style)Application.Current.Resources["W11Body"], TextWrapping = TextWrapping.Wrap });
                    if (c.Meta.Length > 0) box.Children.Add(new TextBlock { Text = c.Meta, Style = (Style)Application.Current.Resources["W11Caption"] });
                    CommentList.Children.Add(box);
                }
                _commentPage = page.Next;
                if (CommentList.Children.Count == 0) CommentNote.Text = Rocka.Lang.L("Ainda não há comentários.");
                CommentMore.Content = Rocka.Lang.L("mais comentários");
                CommentMore.Visibility = page.Next.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (ApiException ex) { if (turn == _commentTurn) CommentNote.Text = Rocka.Lang.L(ex.Message); }
            catch (Exception ex) { if (turn == _commentTurn) CommentNote.Text = Rocka.Falhas.Say(ex); }
            if (turn == _commentTurn) CommentMore.IsEnabled = true;
        }

        private void RefreshFollow()
        {
            bool known = _video != null && !string.IsNullOrEmpty(_video.ChannelId);
            FollowButton.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
            if (known) FollowButton.Label = Api.Follows(_video.ChannelId) ? "deixar de seguir" : "seguir o canal";
        }

        private void Follow_Click(object sender, RoutedEventArgs e)
        {
            if (_video == null || string.IsNullOrEmpty(_video.ChannelId)) return;
            Api.SetFollow(_video.ChannelId, _video.Channel, !Api.Follows(_video.ChannelId));
            RefreshFollow();
        }
    }
}

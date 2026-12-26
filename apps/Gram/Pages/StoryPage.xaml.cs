using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    // a person's stories: a touch on the right goes on, on the left goes back; a picture stays five seconds
    public sealed partial class StoryPage : Page
    {
        private const double PictureSeconds = 5;

        /// <summary>The people of the tray, in order, set by the page that opens the stories: when one ends the next begins.</summary>
        public static List<Story> Queue;
        private int _qi = -1;

        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        private readonly Windows.UI.Xaml.Media.TranslateTransform _pictureMove = new Windows.UI.Xaml.Media.TranslateTransform();
        // the stories of the next person, asked for while these play, so that going on is instant
        private static readonly Dictionary<string, List<Slide>> Warm = new Dictionary<string, List<Slide>>();
        private Windows.UI.Xaml.Media.Imaging.BitmapImage _upcoming;   // the next picture of this person, already on its way
        private int _lastShown = -1;
        private List<Slide> _slides = new List<Slide>();
        private int _index;
        private DateTime _shownAt;

        public StoryPage()
        {
            this.InitializeComponent();
            Picture.RenderTransform = _pictureMove;
            foreach (string emoji in QuickReactions)
            {
                Button b = new Button { Content = emoji, FontSize = 26, Width = 52, Height = 52, Padding = new Thickness(0), Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Transparent), BorderThickness = new Thickness(0), AllowFocusOnInteraction = false };
                string chosen = emoji;
                b.Click += async (s, a) => await SendReplyAsync(chosen, true);
                Reactions.Children.Add(b);
            }
            _timer.Tick += (s, e) =>
            {
                if (_index >= _slides.Count || _slides[_index].IsVideo) return;
                if (_paused) { _shownAt = DateTime.UtcNow - TimeSpan.FromSeconds(Progress.Value * PictureSeconds); return; }   // the time stands still while writing
                double done = (DateTime.UtcNow - _shownAt).TotalSeconds / PictureSeconds;
                Progress.Value = Math.Min(1, done);
                if (done >= 1) Show(_index + 1);
            };
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            Story story = e.Parameter as Story;
            if (story == null) return;
            _qi = Queue == null ? -1 : Queue.FindIndex(q => q.Id == story.Id);
            if (_qi < 0) Queue = null;   // opened from somewhere else (a highlight): one person only
            await LoadStoryAsync(story);
        }

        private async System.Threading.Tasks.Task LoadStoryAsync(Story story)
        {
            _closed = false;
            _opening = true;
            _lastShown = -1;
            _timer.Stop();
            _slides = new List<Slide>();
            Player.Stop();
            Player.Source = null;
            Player.Visibility = Visibility.Collapsed;
            Progress.Value = 0;
            Count.Text = string.Empty;
            Ui.Trace("stories: a abrir " + story.Name);
            _story = story;
            Face.ImageSource = story.User.Face;
            Reply.PlaceholderText = Rocka.Lang.L("responder a ") + story.User.Username + "...";
            Who.Text = story.User.Username;
            Status.Text = "a carregar...";
            try
            {
                List<Slide> warm;
                if (Warm.TryGetValue(story.Id, out warm) && warm.Count > 0) { _slides = warm; Warm.Remove(story.Id); Ig.MarkSeen(_slides); }
                else
                {
                    _slides = await Ig.StoryItemsAsync(story, false);
                    if (_closed) return;   // left while it loaded: nothing starts and nobody is told it was seen
                    if (string.IsNullOrEmpty(story.HighlightId)) Ig.MarkSeen(_slides);
                }
                if (_slides.Count == 0) { Status.Text = "Sem stories para mostrar."; return; }
                Status.Text = string.Empty;
                Ig.NoteSeen(story, _slides);   // grey ring and to the end of the row on the way back, even before Instagram says so
                Show(0);
                _timer.Start();
                if (Queue != null && _qi >= 0 && _qi + 1 < Queue.Count) Prefetch(Queue[_qi + 1]);
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { Status.Text = "As stories não carregaram: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            finally { _opening = false; }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _closed = true;
            _timer.Stop();
            Player.Stop();
            Player.Source = null;
            Picture.Source = null;   // the picture is let go with the page
        }

        private bool _opening;   // a person's stories are on their way
        private bool _closed;   // the page has asked to go back: nothing more is shown and nothing more is asked of the frame

        private void Show(int index)
        {
            if (_closed) return;
            if (index < 0)
            {
                // before the first picture of a person: the person before, if there is one
                if (Queue != null && _qi > 0) { _qi--; var back = LoadStoryAsync(Queue[_qi]); return; }
                index = 0;
            }
            if (index >= _slides.Count)
            {
                // after the last one: the next person of the tray, and only when there is none the page leaves
                if (Queue != null && _qi >= 0 && _qi + 1 < Queue.Count) { _qi++; var next = LoadStoryAsync(Queue[_qi]); return; }
                // After the last one the page leaves, once. A second tick, a touch or a video's end arriving after that found a page
                // with no frame and closed the app.
                _closed = true;
                _timer.Stop();
                Ui.Trace("stories: fim, a voltar");
                Frame frame = Frame;
                if (frame != null && frame.CanGoBack) frame.GoBack();
                return;
            }
            try
            {
                _index = index;
                Slide s = _slides[index];
                Ui.Crumb("stories: " + (index + 1) + "/" + _slides.Count + (s.IsVideo ? " video" : " imagem"));
                Count.Text = (index + 1) + "/" + _slides.Count + "  ·  " + Ui.Ago(s.TakenAt);
                ShowActions(s);
                Progress.Value = 0;
                _shownAt = DateTime.UtcNow;
                Player.Stop();
                bool forward = index >= _lastShown;
                _lastShown = index;
                Windows.UI.Xaml.Media.ImageSource image = s.Image;
                Picture.Source = image;   // also the poster of a video while it starts
                FadeIn(image as Windows.UI.Xaml.Media.Imaging.BitmapImage, forward);
                if (index + 1 < _slides.Count) _upcoming = _slides[index + 1].Image as Windows.UI.Xaml.Media.Imaging.BitmapImage;
                Uri video;
                if (s.IsVideo && Uri.TryCreate(s.VideoUrl, UriKind.Absolute, out video))
                {
                    Progress.IsIndeterminate = true;
                    Player.Visibility = Visibility.Visible;
                    Player.Source = video;
                }
                else
                {
                    s.VideoUrl = null;   // an address that is not one: the picture stays, as a still
                    Progress.IsIndeterminate = false;
                    Player.Visibility = Visibility.Collapsed;
                    Player.Source = null;
                }
                Ui.Crumb(null);
            }
            catch (Exception ex)
            {
                Ui.Trace("stories: falhou ao mostrar " + (index + 1) + ": " + ex.GetType().Name + " " + ex.Message);
                Ui.Crumb(null);
                Status.Text = "Esta story não abriu. Toca para a seguinte.";
            }
        }

        // the next person's stories, fetched ahead of time (not marked as seen: they are not yet)
        private async void Prefetch(Story story)
        {
            try
            {
                if (story == null || Warm.ContainsKey(story.Id)) return;
                List<Slide> ahead = await Ig.StoryItemsAsync(story, false);
                if (ahead.Count == 0) return;
                Warm[story.Id] = ahead;
                _upcoming = ahead[0].Image as Windows.UI.Xaml.Media.Imaging.BitmapImage;   // its first picture starts loading now
            }
            catch (Exception) { }
        }

        // a picture slides in a little from the side it comes from and fades in once it is loaded
        private void FadeIn(Windows.UI.Xaml.Media.Imaging.BitmapImage image, bool forward)
        {
            Picture.Opacity = 0;
            _pictureMove.X = forward ? 36 : -36;
            Action go = () =>
            {
                Windows.UI.Xaml.Media.Animation.Storyboard story = new Windows.UI.Xaml.Media.Animation.Storyboard();
                Duration length = new Duration(TimeSpan.FromMilliseconds(240));
                Windows.UI.Xaml.Media.Animation.CubicEase ease = new Windows.UI.Xaml.Media.Animation.CubicEase { EasingMode = Windows.UI.Xaml.Media.Animation.EasingMode.EaseOut };
                Windows.UI.Xaml.Media.Animation.DoubleAnimation fade = new Windows.UI.Xaml.Media.Animation.DoubleAnimation { To = 1, Duration = length, EasingFunction = ease };
                Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, Picture);
                Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Opacity");
                Windows.UI.Xaml.Media.Animation.DoubleAnimation slide = new Windows.UI.Xaml.Media.Animation.DoubleAnimation { To = 0, Duration = length, EasingFunction = ease };
                Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(slide, _pictureMove);
                Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(slide, "X");
                story.Children.Add(fade);
                story.Children.Add(slide);
                story.Begin();
            };
            if (image == null) { go(); return; }
            bool started = false;
            Action once = () => { if (started) return; started = true; go(); };
            image.ImageOpened += (s, e) => once();
            image.ImageFailed += (s, e) => once();
            // a picture that is slow to arrive does not leave the screen empty for long
            DispatcherTimer safety = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            safety.Tick += (s, e) => { safety.Stop(); once(); };
            safety.Start();
        }

        // ---- reply, react, like, send ----

        private static readonly string[] QuickReactions = { "😂", "😮", "😍", "😢", "👏", "🔥" };
        private Story _story;
        private bool _paused;

        private bool IsOwn { get { return _story != null && _story.User != null && _story.User.Pk == Ig.MyId; } }

        private void ShowActions(Slide s)
        {
            Insta10.ProtocolProbe.Stories.InstagramStoryItem raw = s.Raw as Insta10.ProtocolProbe.Stories.InstagramStoryItem;
            bool canReply = raw != null && !raw.RepliesDisabled && !IsOwn && string.IsNullOrEmpty(_story.HighlightId);
            Reply.Visibility = canReply ? Visibility.Visible : Visibility.Collapsed;
            LikeButton.Visibility = raw != null && !IsOwn ? Visibility.Visible : Visibility.Collapsed;
            bool liked = raw != null && raw.HasLiked;
            LikeButton.Content = liked ? "\uEB52" : "\uEB51";
            LikeButton.Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(liked ? Windows.UI.Color.FromArgb(255, 237, 73, 86) : Windows.UI.Colors.White);
            ShareButton.Visibility = raw != null ? Visibility.Visible : Visibility.Collapsed;
            Bar.Visibility = raw != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Pause(bool on)
        {
            _paused = on;
            if (!on && _endedWhilePaused) { _endedWhilePaused = false; Show(_index + 1); return; }
            if (_index < _slides.Count && _slides[_index].IsVideo) { if (on) Player.Pause(); else Player.Play(); }
        }

        private void Bar_Tapped(object sender, TappedRoutedEventArgs e) { e.Handled = true; }   // a touch on the bar never turns the page

        private void Reply_GotFocus(object sender, RoutedEventArgs e) { Pause(true); Reactions.Visibility = Visibility.Visible; }

        private void Reply_LostFocus(object sender, RoutedEventArgs e)
        {
            if (Reply.Text.Trim().Length == 0) Reactions.Visibility = Visibility.Collapsed;
            if (!_menuOpen) Pause(false);
        }

        private async void Reply_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            if (e.KeyStatus.WasKeyDown || e.KeyStatus.RepeatCount > 1) return;
            await SendReplyAsync(Reply.Text.Trim(), false);
        }

        // sent only by the person's own touch (Enter or an emoji): never on its own
        private async System.Threading.Tasks.Task SendReplyAsync(string text, bool reaction)
        {
            if (text.Length == 0 || _index >= _slides.Count || _story == null || _story.User == null || _sending) return;
            _sending = true;
            Slide s = _slides[_index];
            string draft = Reply.Text;
            if (!reaction) Reply.Text = string.Empty;
            Status.Text = reaction ? Rocka.Lang.L("a reagir...") : Rocka.Lang.L("a enviar...");
            try
            {
                await Ig.ReplyStoryAsync(s, _story.User.Pk, text);
                if (reaction && Reply.Text.Trim().Length == 0) Reactions.Visibility = Visibility.Collapsed;
                if (!reaction) Reactions.Visibility = Visibility.Collapsed;
                Status.Text = reaction ? text : Rocka.Lang.L("Resposta enviada.");
                Fade(Status);
                if (!reaction) { Sink.Focus(FocusState.Programmatic); Pause(false); }   // the keyboard goes away and the story goes on
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                if (!reaction && !ex.Unsure) Reply.Text = draft;
                Status.Text = ex.Unsure ? ex.Message : Rocka.Lang.L("Não enviou. ") + Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { if (!reaction) Reply.Text = draft; Status.Text = Rocka.Lang.L("Não enviou: ") + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            finally { _sending = false; }
        }

        private bool _sending;
        private bool _endedWhilePaused;

        private async void Like_Click(object sender, RoutedEventArgs e)
        {
            if (_index >= _slides.Count) return;
            Slide s = _slides[_index];
            Insta10.ProtocolProbe.Stories.InstagramStoryItem raw = s.Raw as Insta10.ProtocolProbe.Stories.InstagramStoryItem;
            if (raw == null) return;
            bool like = !raw.HasLiked;
            raw.HasLiked = like;   // at once on the screen; put back if Instagram says no
            ShowActions(s);
            try { await Ig.LikeStoryAsync(s, like); }
            catch (Exception ex)
            {
                raw.HasLiked = !like;
                if (_index < _slides.Count && _slides[_index] == s) ShowActions(s);
                IgException ig = ex as IgException;
                if (ig != null && ig.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = Rocka.Lang.L("O gosto não ficou: ") + (ig != null ? ig.Message : Friendly.Pt(Rocka.Falhas.Say(ex)));
            }
        }

        private bool _menuOpen;

        // to a conversation (the recent ones), to another app, or the address copied; the story waits while the menu is open
        private async void Share_Click(object sender, RoutedEventArgs e)
        {
            if (_index >= _slides.Count || _story == null || _story.User == null || _menuOpen) return;
            Slide s = _slides[_index];
            string link = string.IsNullOrEmpty(_story.HighlightId) ? Ig.StoryLink(s, _story.User.Username) : "https://www.instagram.com/stories/highlights/" + _story.HighlightId + "/";
            _menuOpen = true;
            Pause(true);
            List<Thread> threads = new List<Thread>();
            try { Status.Text = Rocka.Lang.L("a carregar conversas..."); threads = await Ig.InboxAsync(); Status.Text = string.Empty; }
            catch (Exception) { Status.Text = string.Empty; }
            if (_closed) { _menuOpen = false; return; }
            MenuFlyout menu = new MenuFlyout();
            menu.Closed += (a, b) => { _menuOpen = false; Pause(false); };
            MenuFlyoutItem other = new MenuFlyoutItem { Text = Rocka.Lang.L("partilhar noutra app...") };
            other.Click += (a, b) => Rocka.Share.Link("Instagram", link);
            menu.Items.Add(other);
            MenuFlyoutItem copy = new MenuFlyoutItem { Text = Rocka.Lang.L("copiar ligação") };
            copy.Click += (a, b) =>
            {
                Windows.ApplicationModel.DataTransfer.DataPackage package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(link);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                Status.Text = Rocka.Lang.L("Ligação copiada.");
                Fade(Status);
            };
            menu.Items.Add(copy);
            if (threads.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            int n = 0;
            foreach (Thread t in threads)
            {
                if (n++ >= 12) break;
                Thread target = t;
                MenuFlyoutItem item = new MenuFlyoutItem { Text = Rocka.Lang.L("enviar a ") + target.Title };
                item.Click += async (a, b) =>
                {
                    try
                    {
                        Status.Text = Rocka.Lang.L("a enviar a ") + target.Title + "...";
                        await Ig.ShareStoryAsync(s, target.Id);
                        Status.Text = Rocka.Lang.L("Enviado a ") + target.Title + ".";
                        Fade(Status);
                    }
                    catch (IgException ex) { if (ex.NeedsLogin) { App.ToLogin(); return; } Status.Text = Rocka.Lang.L("Não enviou. ") + ex.Message; }
                    catch (Exception ex) { Status.Text = Rocka.Lang.L("Não enviou: ") + Friendly.Pt(Rocka.Falhas.Say(ex)); }
                };
                menu.Items.Add(item);
            }
            try { menu.ShowAt(ShareButton); } catch (Exception) { _menuOpen = false; Pause(false); }
        }

        // a short message goes away by itself after two seconds
        private void Fade(TextBlock t)
        {
            string shown = t.Text;
            DispatcherTimer d = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            d.Tick += (a, b) => { d.Stop(); if (t.Text == shown) t.Text = string.Empty; };
            d.Start();
        }

        private void Page_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_closed || _opening) return;
            if (_slides.Count == 0)
            {
                // this person's did not come: the sides still go to the people before and after; with nobody there, these are asked for again
                int to = _qi + (e.GetPosition(this).X < ActualWidth / 3 ? -1 : 1);
                if (Queue != null && _qi >= 0 && to >= 0 && to < Queue.Count) _qi = to;
                var other = LoadStoryAsync(Queue != null && _qi >= 0 ? Queue[_qi] : _story);
                return;
            }
            if (_paused)
            {
                if (Reply.FocusState == FocusState.Unfocused && !_menuOpen) Pause(false);   // the keyboard went away by Back: go on
                else { Sink.Focus(FocusState.Programmatic); return; }   // a touch while writing only puts the keyboard away
            }
            Status.Text = string.Empty;
            Show(e.GetPosition(this).X < ActualWidth / 3 ? _index - 1 : _index + 1);
        }

        private void Player_Ended(object sender, RoutedEventArgs e) { if (_paused) _endedWhilePaused = true; else Show(_index + 1); }

        private void Player_Failed(object sender, ExceptionRoutedEventArgs e)
        {
            // the picture of the video stays, as a still, for the usual five seconds
            Player.Visibility = Visibility.Collapsed;
            Progress.IsIndeterminate = false;
            if (_index < _slides.Count) _slides[_index].VideoUrl = null;
            _shownAt = DateTime.UtcNow;
        }
    }
}

using System;
using System.Linq;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    public sealed partial class MainPage : Page
    {
        private readonly ObservableCollection<Post> _feed = new ObservableCollection<Post>();
        private readonly ObservableCollection<Story> _stories = new ObservableCollection<Story>();
        private readonly ObservableCollection<User> _people = new ObservableCollection<User>();
        private readonly ObservableCollection<Thread> _threads = new ObservableCollection<Thread>();
        private readonly HashSet<string> _seenPosts = new HashSet<string>();

        // what was kept on disk is shown at once, and the network is only asked again once it has grown old
        // the kept feed is good for 10 minutes (pull down or ↻ asks anew at any time); younger than that, opening the app asks nothing
        private const long FeedLife = 600, StoriesLife = 600;

        private string _next;
        private bool _userRefresh;   // asked for by a pull or by ↻: then the bar shows
        private bool _feedBusy, _feedLoaded, _threadsLoaded, _meLoaded;
        private int _searchTurn;
        private bool _refreshed;   // the first load is a cold start; later ones are the person asking for what is new

        public MainPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;   // coming back from a post keeps the place in the feed
            Feed.ItemsSource = _feed;
            // fewer posts prepared off screen (4 screens by default): one above and one below, as the 8.1 Gram
            Feed.Loaded += (s, a) => { ItemsStackPanel panel = Feed.ItemsPanelRoot as ItemsStackPanel; if (panel != null) panel.CacheLength = 1; };
            _stories.CollectionChanged += (s, a) => QueueStories();
            QueueStories();   // the "+" tile is there before any story is
            People.ItemsSource = _people;
            Threads.ItemsSource = _threads;
            // pulling a list down past its top asks for what is new
            Feed.Loaded += (s, e) => HookPull(Feed, () => { _userRefresh = true; LoadFeed(true); });
            Threads.Loaded += (s, e) => HookPull(Threads, LoadThreads);
            MakeHub();
            Ig.MuteChanged = (id, mute) =>
            {
                if (_threadsAll.Count == 0) return;   // not read here yet: nothing of ours to correct
                foreach (Thread t in _threadsAll.Where(t => t.Id == id)) t.Muted = mute;
                ApplyThreads(); DirectTileNews(); TellOutside();
            };
        }

        private double FeedOffset { get { ScrollViewer v = FindChild<ScrollViewer>(Feed); return v != null ? v.VerticalOffset : 0; } }

        // ---- pull down to refresh ----
        // The phone's scroll viewer goes into its "CompressionTop" state while the list is pulled past its top, and back to normal when
        // it is let go. A pull held for a moment before letting go is a refresh; a flick that only bounces is not.
        private readonly HashSet<ListViewBase> _hooked = new HashSet<ListViewBase>();

        private static T FindChild<T>(DependencyObject root) where T : DependencyObject
        {
            int n = Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject c = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                T t = c as T;
                if (t != null) return t;
                t = FindChild<T>(c);
                if (t != null) return t;
            }
            return null;
        }

        private void HookPull(ListViewBase list, Action refresh)
        {
            if (!_hooked.Add(list)) return;
            try
            {
                ScrollViewer viewer = FindChild<ScrollViewer>(list);
                if (viewer == null || Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(viewer) == 0) return;
                FrameworkElement root = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(viewer, 0) as FrameworkElement;
                if (root == null) return;
                foreach (VisualStateGroup group in VisualStateManager.GetVisualStateGroups(root))
                {
                    if (group.Name != "VerticalCompression") continue;
                    DateTime pulledAt = DateTime.MinValue;
                    group.CurrentStateChanged += (s, e) =>
                    {
                        if (e.NewState != null && e.NewState.Name == "CompressionTop") pulledAt = DateTime.UtcNow;
                        else if (e.OldState != null && e.OldState.Name == "CompressionTop")
                        {
                            bool held = pulledAt != DateTime.MinValue && (DateTime.UtcNow - pulledAt).TotalMilliseconds > 250;
                            pulledAt = DateTime.MinValue;
                            if (held) { Say("a atualizar..."); refresh(); }
                        }
                    };
                    return;
                }
            }
            catch (Exception) { }
        }

        // A new first page in place of the list, by difference: posts that stay keep their row (no redraw, no image fetched again), the
        // ones gone leave, the new ones go in where they belong. Clearing and refilling rebuilt every row and every picture.
        private void ReplaceFeed(IList<Post> items)
        {
            List<Post> fresh = new List<Post>();
            HashSet<string> keys = new HashSet<string>();
            foreach (Post p in items) if (p != null && keys.Add(p.Pk)) fresh.Add(p);
            for (int i = _feed.Count - 1; i >= 0; i--) if (!keys.Contains(_feed[i].Pk)) _feed.RemoveAt(i);
            for (int i = 0; i < fresh.Count; i++)
            {
                Post want = fresh[i];
                if (i < _feed.Count && _feed[i].Pk == want.Pk) continue;   // already there: the old object stays (its row and pictures)
                int was = -1;
                for (int j = i + 1; j < _feed.Count; j++) if (_feed[j].Pk == want.Pk) { was = j; break; }
                if (was >= 0) _feed.Move(was, i); else _feed.Insert(i, want);
            }
            _seenPosts.Clear();
            foreach (Post p in _feed) _seenPosts.Add(p.Pk);
            ShareSocial();
        }

        // the feed as it is now, for the Social app (who, the caption, the first picture); called wherever the feed is kept
        private void ShareSocial()
        {
            try
            {
            // the fresh feed, for the Social app (who, the caption, the first picture)
                List<Rocka.SocialPost> social = new List<Rocka.SocialPost>();
                foreach (Post p in _feed)
                {
                    if (p == null || p.User == null) continue;
                    long t = p.TakenAt > 100000000000L ? p.TakenAt / 1000000 : p.TakenAt;
                    social.Add(new Rocka.SocialPost
                    {
                        Who = p.User.Username, Handle = "@" + p.User.Username, Face = p.User.Pic, Text = p.Caption,
                        Image = p.Slides.Count > 0 ? p.First.ImageUrl : null, Link = string.IsNullOrEmpty(p.Code) ? null : "https://www.instagram.com/p/" + p.Code + "/", Time = t
                    });
                }
                Task share = Rocka.SocialPost.WriteAsync("gram", social);
            }
            catch (Exception ex) { Ui.Trace("social: falhou " + ex.Message); }
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            App.BackHandler = Back;
            AoVivo.Arrived -= Live_Arrived; AoVivo.Arrived += Live_Arrived;   // kept while a conversation is open over it: the list is then read on the way back
            HookReturn();
            Ui.Trace("inicio aberto");
            // the page is kept between visits; after signing in again it starts over
            if (e.NavigationMode == NavigationMode.New && (_feedLoaded || _threadsLoaded || _reelsLoaded || _meLoaded))
            {
                _feedLoaded = _threadsLoaded = _meLoaded = _reelsLoaded = _allStories = false;
                _feed.Clear(); _stories.Clear(); _threadsAll.Clear(); _threads.Clear(); _people.Clear(); _seenPosts.Clear();
                ChatTiles.Children.Clear(); ReelTiles.Children.Clear(); MeName.Text = string.Empty; MeFace.Source = null; MeNumbers.Visibility = Visibility.Collapsed;
                _next = null;
                _opened = null; _threadQuery = ThreadSearch.Text = string.Empty; ThreadSearch.Visibility = ChatLinks.Visibility = Visibility.Collapsed;
                CloseSearch();
                _hub.StartAt(Home, true);
            }
            if (App.LastCrumb != null)
            {
                Say("Da última vez a app fechou em: " + App.LastCrumb + ". Manda-me uma foto disto.");
                App.LastCrumb = null;
            }
            // opened from the Direct tile: straight to the conversations, without the feed being asked for first
            if (App.StartTab >= 0) { _hub.StartAt(App.StartTab, true); App.StartTab = -1; _threadsLoaded = false; }   // and they are read anew: a message has probably come
            if (e.NavigationMode == NavigationMode.Back) { ConversationRead(); PaintPin(); if (_hub.Panel == Chats && !_threadsLoaded) { _threadsLoaded = true; LoadThreads(true); } }
            if (e.NavigationMode == NavigationMode.Back && _stories.Count > 0) ResortStories();   // back from stories: the seen ones go grey and to the end
        }

        private void ResortStories()
        {
            List<Story> sorted = Ig.SeenLast(new List<Story>(_stories));
            _stories.Clear();   // put in again, so the rings are drawn anew
            foreach (Story s in sorted) _stories.Add(s);
            Task keep = StoryCache.SaveAsync(_stories);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { App.BackHandler = null; }

        private static DateTime _hiddenAt = DateTime.MinValue;
        private static bool _returnHooked;

        // back after ten minutes or more: the feed is asked for quietly (the page already merges it without losing the place)
        private void HookReturn()
        {
            if (_returnHooked) return;
            _returnHooked = true;
            Window.Current.VisibilityChanged += (s, a) =>
            {
                if (!a.Visible) { _hiddenAt = DateTime.UtcNow; return; }
                if (_hiddenAt == DateTime.MinValue || (DateTime.UtcNow - _hiddenAt).TotalMinutes < 10 || !(Frame != null && Frame.Content == this) || _hub.Panel != Home) return;
                _hiddenAt = DateTime.MinValue;
                LoadFeed(true);
            };
        }

        // back first closes the search, then returns to the panel the app was opened at, and only then leaves it
        private bool Back()
        {
            if (CloseSearch()) return true;
            return _hub.Back();
        }

        // ---- what every request goes through ----

        private void Say(string text)
        {
            Status.Text = text ?? string.Empty;
            StatusBox.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Status_Tapped(object sender, TappedRoutedEventArgs e) { Say(null); }

        // Enter in a search box: the results are already there as one types; the keyboard goes down to show them
        private void Box_EnterHidesKeys(object sender, KeyRoutedEventArgs e)
        {
            Control box = sender as Control;
            if (e.Key != Windows.System.VirtualKey.Enter || box == null) return;
            e.Handled = true;
            box.IsEnabled = false;
            box.IsEnabled = true;
        }

        // quiet: the work happens behind what is already on screen, without the busy bar
        private async Task Try(Func<Task> act, bool quiet = false)
        {
            if (!quiet) Busy.Visibility = Visibility.Visible;
            try { await act(); }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { Busy.Visibility = Visibility.Collapsed; App.ToLogin(); return; }
                if (!quiet || _feed.Count == 0) Say(Rocka.Falhas.Say(ex));   // a quiet refresh that fails leaves the kept feed alone
            }
            catch (Exception ex) { if (!quiet || _feed.Count == 0) Say("Algo falhou: " + Friendly.Pt(Rocka.Falhas.Say(ex))); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        // ---- feed ----

        // what was on screen last time, from disk, while the new feed is on its way
        // true when what was kept is young enough for the network not to be asked at all
        private async Task<bool> ShowCachedFeed()
        {
            try
            {
                List<Post> cached = await FeedCache.LoadAsync();
                if (cached.Count == 0 || _feed.Count > 0) return false;   // nothing kept, or the real feed already arrived
                foreach (Post p in cached) if (_seenPosts.Add(p.Pk)) _feed.Add(p);
                _next = FeedCache.NextOf(null);   // so that scrolling on goes on from where the kept feed ended
                bool young = FeedCache.AgeSeconds(null) < FeedLife && _next != null;
                Ui.Trace("feed: " + cached.Count + " do ultimo uso, no ecra" + (young ? " (recente: sem pedir)" : string.Empty));
                return young;
            }
            catch (Exception) { return false; }
        }

        private async Task<bool> ShowCachedStories()
        {
            try
            {
                if (_stories.Count > 0) return false;
                List<Story> cached = await StoryCache.LoadAsync();
                if (cached.Count == 0) return false;
                foreach (Story s in cached) _stories.Add(s);
                return StoryCache.AgeSeconds < StoriesLife;
            }
            catch (Exception) { return false; }
        }

        // the screen is filled from disk first; the network is asked for what is old (the feed and the stories each have their own life)
        private async void StartFeed()
        {
            bool feedYoung = await ShowCachedFeed();
            bool storiesYoung = await ShowCachedStories();
            if (!feedYoung) LoadFeed(true);                  // asks for the stories too
            else if (!storiesYoung) LoadStories();
        }

        // after a failed page: tried again by itself after the wait, if the person is still on the feed
        private async void RetryFeedLater(int seconds)
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds + 0.5));
            if (_feedFails > 5 || _hub.Panel != Home) return;   // scrolling on asks again
            if (_next != null && !_feedBusy && Frame != null && Frame.Content == this && DateTime.UtcNow >= _feedRetryAt) LoadFeed(false);
        }

        private DateTime _feedRetryAt = DateTime.MinValue;   // after a page fails, the next is not asked for at once by every row that scrolls by
        private int _feedFails;

        private async void LoadFeed(bool fresh)
        {
            if (_feedBusy || (!fresh && _next == null)) return;
            _feedBusy = true;
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            // with posts already on screen, the new feed is asked for quietly (no bar): it simply takes their place when it comes
            bool quiet = fresh && _feed.Count > 0 && !_userRefresh;
            bool got = false;
            _userRefresh = false;
            Task work = Try(async () =>
            {
                Ig.Page<Post> page = await Ig.FeedAsync(fresh ? null : _next, fresh && _refreshed);
                _refreshed = true;
                got = true;
                Ui.Trace("feed: " + page.Items.Count + " publicacoes recebidas");
                // not scrolled yet: the new feed takes the place of the kept one entirely, as the phone app does when it opens
                if (quiet && FeedOffset < 120)
                {
                    quiet = false;
                    ReplaceFeed(page.Items);
                    _next = page.Next;
                    Ui.Trace("feed: trocado por diferença, " + _feed.Count + " no ecra, " + clock.ElapsedMilliseconds + " ms");
                    Task keepNew = FeedCache.SaveAsync(_feed, "feed-cache.json", 30, _next); _ahead = 3; Task lockNew = LockScreenPhotos.FromFeedAsync(_feed);
                    return;
                }
                if (quiet)
                {
                    // behind what is being read: only the posts not yet shown go in, at the top; the place in the list and the next page stay
                    int at = 0;
                    foreach (Post p in page.Items) if (_seenPosts.Add(p.Pk)) _feed.Insert(at++, p);
                    Ui.Trace("feed: " + at + " novas por cima, " + clock.ElapsedMilliseconds + " ms");
                    Task keepQuiet = FeedCache.SaveAsync(_feed, "feed-cache.json", 12, _next); ShareSocial();
                    return;
                }
                if (fresh) ReplaceFeed(page.Items);
                else foreach (Post p in page.Items) if (_seenPosts.Add(p.Pk)) _feed.Add(p);
                _next = page.Next;
                Ui.Trace("feed: " + _feed.Count + " no ecra, " + clock.ElapsedMilliseconds + " ms");
                if (fresh && Status.Text == Rocka.Lang.L("a atualizar...")) Say(null);
                if (fresh) { Task keep = FeedCache.SaveAsync(_feed, "feed-cache.json", 30, _next); _ahead = 1; Task lockPhoto = LockScreenPhotos.FromFeedAsync(_feed); Task tile = FeedTileAsync(); }
                if (fresh && _feed.Count == 0) Say("O Instagram não devolveu publicações. Toca em atualizar daqui a pouco.");
            }, quiet);
            if (fresh) LoadStoriesSoon();   // a moment after the feed, so the first screen does not compete with them
            await work;
            _feedBusy = false;
            if (got) _feedFails = 0;
            else if (!fresh)
            {
                _feedFails++;
                int wait = Math.Min(60, 5 << Math.Min(_feedFails - 1, 4));
                _feedRetryAt = DateTime.UtcNow.AddSeconds(wait);
                _ahead = 0;
                RetryFeedLater(wait);
            }
            // a new feed: the next pages are fetched straight away, behind it (as the phone app has dozens of posts ready, not one page)
            if (got && _ahead > 0 && _next != null) { _ahead--; await Task.Delay(900); LoadFeed(false); }   // one at a time, with a pause: scrolling stays free
            else if (_ahead == 0 && !fresh && _feed.Count > 0) { Task keepAll = FeedCache.SaveAsync(_feed, "feed-cache.json", 30, _next); _ahead = -1; ShareSocial(); }
        }

        // the live tile: five photos of the new feed in turn, each with who posted it (as the Photos tile of Windows Phone)
        private Task FeedTileAsync()
        {
            var items = new List<Rocka.TileItem>();
            foreach (Post p in _feed)
            {
                if (items.Count >= 5) break;
                if (p.Slides.Count == 0 || p.First.IsVideo || string.IsNullOrEmpty(p.First.ImageUrl) || p.User == null) continue;
                items.Add(new Rocka.TileItem { Head = p.User.Username, Body = p.Caption, ImageUrl = p.First.ImageUrl });
            }
            return Rocka.LiveTile.ShowAsync(items);
        }

        private int _ahead = -1;   // pages still to fetch ahead after a new feed

        private async void LoadStoriesSoon() { await Task.Delay(1000); LoadStories(); }

        private async void LoadStories()
        {
            try
            {
                List<Story> stories = await Ig.StoriesAsync();
                Ui.Trace("stories: " + stories.Count);
                _stories.Clear();
                // the tray is not virtualized: every face in it is a decoded picture, so only the first 20 (the newest, as Instagram orders them)
                foreach (Story s in stories.Take(20)) _stories.Add(s);
                Task keep = StoryCache.SaveAsync(_stories);
            }
            catch (Exception ex) { Ig.LastLog += "   > stories falharam: " + ex.GetType().Name + " " + ex.Message + "\n"; }   // the feed is there without them
        }

        // the last rows coming on screen ask for the next page
        private void Feed_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue) return;
            Perf.FirstPost();   // the first post drawn: the time to it is the number that matters most
            FeedAhead.At(_feed, args.ItemIndex);
            // ten posts from the end: the next page is asked for, so the list never stops at the first ones
            if (args.ItemIndex >= _feed.Count - 10 && _next != null && !_feedBusy && DateTime.UtcNow >= _feedRetryAt) LoadFeed(false);
        }

        private static Post PostOf(object sender)
        {
            FrameworkElement element = sender as FrameworkElement;
            return element != null ? element.DataContext as Post : null;
        }

        private void Author_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;   // the name is drawn over the picture: the touch must not open the post too
            Post p = PostOf(sender);
            if (p != null) Frame.Navigate(typeof(ProfilePage), p.User);
        }

        // one touch on the picture opens the post; two touches like it with the heart, as in Instagram (the open waits a moment for a second touch)
        private DateTime _lastMediaTap = DateTime.MinValue;
        private int _tapSerial;

        private async void Media_Tapped(object sender, TappedRoutedEventArgs e)
        {
            int serial = ++_tapSerial;
            _lastMediaTap = DateTime.UtcNow;
            await System.Threading.Tasks.Task.Delay(260);
            if (serial == _tapSerial) OpenPost(PostOf(sender));
        }

        private async void Media_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            _tapSerial++;   // the waiting single touch is cancelled
            Post p = PostOf(sender);
            Grid box = sender as Grid;
            if (box != null) Heart(box);
            if (p == null || p.Liked) return;   // a double touch only ever likes, as in Instagram
            p.SetLiked(true);
            try { await Ig.LikeAsync(p, true); }
            catch (Exception ex) { p.SetLiked(false); Say(Rocka.Falhas.Say(ex)); }
        }

        private static void Heart(Grid box)
        {
            TextBlock heart = new TextBlock
            {
                Text = "", FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe MDL2 Assets"), FontSize = 96,
                Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, Opacity = 0, RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5)
            };
            Windows.UI.Xaml.Media.ScaleTransform scale = new Windows.UI.Xaml.Media.ScaleTransform { ScaleX = 0.4, ScaleY = 0.4 };
            heart.RenderTransform = scale;
            box.Children.Add(heart);
            Windows.UI.Xaml.Media.Animation.Storyboard story = new Windows.UI.Xaml.Media.Animation.Storyboard();
            Windows.UI.Xaml.Media.Animation.BackEase pop = new Windows.UI.Xaml.Media.Animation.BackEase { EasingMode = Windows.UI.Xaml.Media.Animation.EasingMode.EaseOut, Amplitude = 0.5 };
            foreach (string axis in new[] { "ScaleX", "ScaleY" })
            {
                Windows.UI.Xaml.Media.Animation.DoubleAnimation grow = new Windows.UI.Xaml.Media.Animation.DoubleAnimation { To = 1, Duration = TimeSpan.FromMilliseconds(300), EasingFunction = pop };
                Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(grow, scale);
                Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(grow, axis);
                story.Children.Add(grow);
            }
            Windows.UI.Xaml.Media.Animation.DoubleAnimationUsingKeyFrames fade = new Windows.UI.Xaml.Media.Animation.DoubleAnimationUsingKeyFrames();
            fade.KeyFrames.Add(new Windows.UI.Xaml.Media.Animation.LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(120), Value = 0.95 });
            fade.KeyFrames.Add(new Windows.UI.Xaml.Media.Animation.LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(650), Value = 0.95 });
            fade.KeyFrames.Add(new Windows.UI.Xaml.Media.Animation.LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(900), Value = 0 });
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, heart);
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Opacity");
            story.Children.Add(fade);
            story.Completed += (s, e) => box.Children.Remove(heart);
            story.Begin();
        }

        private void Open_Click(object sender, RoutedEventArgs e) { OpenPost(PostOf(sender)); }

        private void OpenPost(Post p)
        {
            if (p != null) Frame.Navigate(typeof(PostPage), p);
        }

        private async void Like_Click(object sender, RoutedEventArgs e)
        {
            Post p = PostOf(sender);
            if (p == null) return;
            bool like = !p.Liked;
            p.SetLiked(like);   // shown at once; taken back if Instagram refuses
            try { await Ig.LikeAsync(p, like); }
            catch (Exception ex) { p.SetLiked(!like); Say(Rocka.Falhas.Say(ex)); }
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            Post p = PostOf(sender);
            if (p == null) return;
            bool save = !p.Saved;
            p.SetSaved(save);
            try { await Ig.SaveAsync(p, save); }
            catch (Exception ex) { p.SetSaved(!save); Say(Rocka.Falhas.Say(ex)); }
        }

        // the paper plane: send the reel or post to a conversation (or copy its address)
        private void Share_Click(object sender, RoutedEventArgs e) { ShareSheet.Show(PostOf(sender), sender as FrameworkElement, Say); }

        // the search waits for a pause in the typing, and an answer that arrives late is dropped
        private async void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            string query = SearchBox.Text.Trim();
            int turn = ++_searchTurn;
            if (query.Length < 2) { People.Visibility = Visibility.Collapsed; _people.Clear(); return; }
            await Task.Delay(450);
            if (turn != _searchTurn) return;
            await Try(async () =>
            {
                List<User> users = await Ig.SearchAsync(query);
                if (turn != _searchTurn) return;
                _people.Clear();
                foreach (User u in users) _people.Add(u);
                People.Visibility = Visibility.Visible;
            });
        }

        private void Person_Click(object sender, ItemClickEventArgs e)
        {
            User u = e.ClickedItem as User;
            if (u != null) Frame.Navigate(typeof(ProfilePage), u);
        }

        private bool _threadsBusy;

        private void LoadThreads() { LoadThreads(false); }

        private bool _threadsSoon, _threadsNew;
        private DateTime _threadsAt;

        // something new in a conversation: the list is read again when it is on screen, or else the next time the person gets to it
        private async void Live_Arrived(string thread, bool seen)
        {
            if (seen) return;
            if (_hub.Panel != Chats || !(Frame != null && Frame.Content == this)) { _threadsLoaded = false; _threadsNew = true; return; }
            if (_threadsSoon || !AoVivo.MayRead) return;
            _threadsSoon = true;
            await Task.Delay(Math.Max(1200, 5000 - (int)Math.Min(5000, (DateTime.UtcNow - _threadsAt).TotalMilliseconds)));   // many at once: a reading every five seconds
            for (int i = 0; i < 20 && _threadsBusy; i++) await Task.Delay(300);
            _threadsSoon = false;
            if (Frame != null && Frame.Content == this && AoVivo.MayRead) LoadThreads(true);
        }

        private async void LoadThreads(bool gentle)
        {
            if (_threadsBusy) return;
            _threadsBusy = true;
            _threadsNew = false;
            _threadsAt = DateTime.UtcNow;
            AoVivo.Start();   // from the first look at the messages on, and while the app is on screen
            await Try(async () =>
            {
                List<Thread> threads = await Ig.InboxAsync();
                _threadsAll.Clear(); _threadsAll.AddRange(threads);
                TellOutside();
                GramNotify.Remember(threads);                            // seen here: the 15-minute look does not tell these again
                ApplyThreads(gentle);
                DirectTileNews();
                if (Status.Text == Rocka.Lang.L("a atualizar...")) Say(null);
                if (threads.Count == 0) Say("Sem conversas.");
            }, gentle);
            _threadsBusy = false;
            _threadsLoaded = _threadsAll.Count > 0 && !_threadsNew;   // nothing came: asked again the next time the person gets here
        }

        private void Thread_Click(object sender, ItemClickEventArgs e) { OpenThread(e.ClickedItem as Thread); }

        // ---- the menu of a conversation: a long touch ----

        private void Thread_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) ThreadMenu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Thread_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) ThreadMenu(sender as FrameworkElement);
        }

        private void ThreadMenu(FrameworkElement element)
        {
            Thread t = element != null ? element.DataContext as Thread : null;
            if (t == null) return;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem delete = new MenuFlyoutItem { Text = "apagar conversa" };
            delete.Click += (s, a) => DeleteThread(t);
            MenuFlyoutItem mute = new MenuFlyoutItem { Text = Rocka.Lang.L(t.Muted ? "voltar a avisar" : "silenciar (sem avisos)") };
            mute.Click += (s, a) => MuteThread(t);
            menu.Items.Add(mute);
            menu.Items.Add(delete);
            menu.ShowAt(element);
        }

        // what is seen outside the app: the number by the icon, and the summary the lock screen draws; never a silenced conversation
        private void TellOutside()
        {
            LockScreenPhotos.Unread(_threadsAll.Count(x => x.Unread && !x.Muted));
            Ig.Tell(_threadsAll);
        }

        private async void MuteThread(Thread t)
        {
            bool mute = !t.Muted;
            await Try(async () =>
            {
                await Ig.MuteThreadAsync(t.Id, mute);
                Say(Rocka.Lang.L(mute ? "Conversa silenciada: chega na mesma, sem aviso." : "Os avisos desta conversa voltaram."));
            });
        }

        private async void DeleteThread(Thread t)
        {
            Windows.UI.Popups.MessageDialog ask = new Windows.UI.Popups.MessageDialog(
                "A conversa sai da tua caixa de mensagens, em todos os teus aparelhos, e não volta. A outra pessoa continua a tê-la.", "Apagar a conversa com " + t.Title + "?");
            ask.Commands.Add(new Windows.UI.Popups.UICommand("apagar"));
            ask.Commands.Add(new Windows.UI.Popups.UICommand("cancelar"));
            ask.DefaultCommandIndex = 1;
            ask.CancelCommandIndex = 1;
            Windows.UI.Popups.IUICommand chosen = await ask.ShowAsync();
            if (chosen == null || chosen.Label != "apagar") return;
            await Try(async () =>
            {
                await Ig.DeleteThreadAsync(t.Id);
                _threadsAll.RemoveAll(x => x.Id == t.Id); ApplyThreads(); DirectTileNews(); TellOutside();
                Say("Conversa apagada.");
            });
        }

        // ---- conversations: the two newest as tiles, the others as rows; a search shows rows only ----

        private readonly List<Thread> _threadsAll = new List<Thread>();
        private string _threadQuery = string.Empty;

        private List<Thread> _top;

        private void ApplyThreads(bool gentle = false)
        {
            int tiles = _threadQuery.Length > 0 ? 0 : Math.Min(2, _threadsAll.Count);
            List<Thread> top = _threadsAll.Take(tiles).ToList();
            if (!gentle || _top == null || top.Count != _top.Count || top.Where((t, i) => !t.Same(_top[i])).Any()) DrawChatTiles(top);
            _top = top;
            List<Thread> wanted = new List<Thread>();
            foreach (Thread t in _threadsAll.Skip(tiles))
                if (_threadQuery.Length == 0 || (t.Title ?? string.Empty).IndexOf(_threadQuery, StringComparison.CurrentCultureIgnoreCase) >= 0) wanted.Add(t);
            if (gentle) { Thread.Sync(_threads, wanted); return; }   // from the live connection: only the rows that changed
            _threads.Clear();
            foreach (Thread t in wanted) _threads.Add(t);
        }

        private void ThreadSearch_TextChanged(object sender, TextChangedEventArgs e) { _threadQuery = ThreadSearch.Text.Trim(); ApplyThreads(); }

        // ---- the menu of a post ----

        private void More_Click(object sender, RoutedEventArgs e)
        {
            Post p = PostOf(sender);
            FrameworkElement at = sender as FrameworkElement;
            if (p == null || at == null) return;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem profile = new MenuFlyoutItem { Text = "ver perfil" };
            profile.Click += (s, a) => Frame.Navigate(typeof(ProfilePage), p.User);
            MenuFlyoutItem copy = new MenuFlyoutItem { Text = "copiar ligação" };
            copy.Click += (s, a) =>
            {
                DataPackage package = new DataPackage();
                package.SetText(p.Link);
                Clipboard.SetContent(package);
                Say("Ligação copiada.");
            };
            MenuFlyoutItem open = new MenuFlyoutItem { Text = "abrir no navegador" };
            open.Click += async (s, a) => { await Rocka.Links.OpenAsync(p.Link); };
            menu.Items.Add(profile); menu.Items.Add(copy); menu.Items.Add(open);
            menu.ShowAt(at);
        }

        // ---- bar ----

        private void Compose_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(ComposePage)); }

        // the lists that have a page of their own: the button's words are the title of the page
        private void List_Click(object sender, RoutedEventArgs e)
        {
            AppBarButton bar = sender as AppBarButton;
            Button button = sender as Button;
            if (button != null) Frame.Navigate(typeof(ListPage), new ListArgs { Kind = button.Tag as string, UserId = Ig.MyId, Title = bar != null ? bar.Label : button.Content as string });
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            switch (_hub.Panel)
            {
                case Home: _userRefresh = true; LoadFeed(true); break;
                case Chats: LoadThreads(); break;
                case Reels: LoadReels(); break;
                default: LoadMe(); break;
            }
        }

        // alerts, the lock screen, the tile, diagnostics and the account: one page of their own
        private void Settings_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SettingsPage)); }
    }
}

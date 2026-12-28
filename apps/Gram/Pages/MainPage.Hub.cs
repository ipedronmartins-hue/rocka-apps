using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.UI.Core;
using Windows.UI.Notifications;
using Windows.UI.StartScreen;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Gram
{
    // The panorama itself: four panels side by side, the picture behind them, and the tiles made from what the lists hold.
    // What each panel asks of Instagram is asked the first time the person gets to it, so opening the app costs what it did before.
    public sealed partial class MainPage
    {
        public const int Home = 0, Chats = 1, Reels = 2, Me = 3;
        private const string DirectTile = "mensagens";   // the id the old "Mensagens" tile already had: one that is still pinned goes on working

        private Rocka.Ui.Panorama _hub;   // the panels, the picture behind and the title that goes away (shared by every hub)
        private bool _heldTile;   // a long touch opened the menu: letting go is not a click

        private static double ColumnWidth { get { return Rocka.Ui.Panorama.ColumnWidth; } }

        // ---- the panels ----

        private void MakeHub()
        {
            _hub = new Rocka.Ui.Panorama(Pano, Sky, BigTitle, TitleBar, "ms-appx:///Assets/Hub.jpg", HomePanel, ChatsPanel, ReelsPanel, MePanel) { Arrived = Arrive, Resized = QueueStories, Trace = Ui.Trace };
            _hub.Watch(Feed);
            _hub.Watch(Threads);
        }

        public void ShowPanel(int panel, bool asHome = false)
        {
            CloseSearch();
            if (asHome && panel == Chats) _threadsLoaded = false;   // a notice or the Direct tile: read anew
            _hub.Show(panel, asHome);
        }

        /// <summary>The Gram tile touched while the app was still open at the conversations, where the Direct tile had taken it.</summary>
        public void LeaveDirect()
        {
            if (_hub.Home != Home) ShowPanel(Home, true);
        }

        private void Arrive(int panel)
        {
            if (panel == Home && !_feedLoaded) { _feedLoaded = true; StartFeed(); }
            else if (panel == Chats && !_threadsLoaded) { _threadsLoaded = true; LoadThreads(); }
            else if (panel == Reels && !_reelsLoaded) { _reelsLoaded = true; LoadReels(); }
            else if (panel == Me && !_meLoaded) { _meLoaded = true; LoadMe(); }
        }

        private void Title_Tapped(object sender, TappedRoutedEventArgs e) { Rocka.Ui.PassosView.ShowSheet(); }   // the steps of every app (docs/design.md 14)

        // ---- tiles ----

        private static readonly Brush Plum = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x5A, 0x1F, 0x3B));

        // a square with a picture, words at its foot, and the app's colour in the corner when there is something new
        private static Button Tile(string url, double side, string head, string line, bool isNew)
        {
            return Rocka.Ui.HubTiles.Picture(Ui.Image(url, (int)side), side, side, head, line, isNew, Plum, Ui.Accent);
        }

        // ---- stories ----

        private bool _storiesQueued, _allStories;

        // the list of stories is cleared and filled again in one go: drawn once, after it
        private void QueueStories()
        {
            if (_storiesQueued) return;
            _storiesQueued = true;
            Task later = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { _storiesQueued = false; DrawStories(); }).AsTask();
        }

        private void DrawStories()
        {
            double cell = Math.Floor((ColumnWidth + 6) / 4), side = cell - 6;
            StoryTiles.ItemWidth = cell; StoryTiles.ItemHeight = cell + 20;   // round pictures, with the name under them
            StoryTiles.Children.Clear();
            int shown = _allStories || _stories.Count <= 4 ? _stories.Count : 3;
            for (int i = 0; i < shown; i++)
            {
                Story s = _stories[i];
                double size = i == 0 ? cell * 2 - 6 : side;
                // the ring says it: Instagram's colours while there is something to see, a thin grey one after
                Button tile = Rocka.Ui.HubTiles.Round(Ui.Image(s.User.Pic, (int)size), size, s.Name, null, s.Seen ? Ui.Faint : Ui.Res("BrandRing"), s.Seen ? 1 : 3, Plum, null);
                if (s.Seen) tile.Opacity = 0.6;
                tile.Click += (a, b) => { StoryPage.Queue = new List<Story>(_stories); Frame.Navigate(typeof(StoryPage), s); };
                if (i == 0) Rocka.Ui.HubTiles.Span(tile, 2, 2);
                StoryTiles.Children.Add(tile);
                if (i == 0) StoryTiles.Children.Add(SelfStoryTile(side));
            }
            if (_stories.Count == 0) StoryTiles.Children.Add(SelfStoryTile(side));
            if (shown < _stories.Count)
            {
                Button more = Rocka.Ui.HubTiles.RoundSign(side, "+" + (_stories.Count - shown), 24, Plum, Rocka.Lang.L("mais"), Rocka.Lang.L("mais histórias"));
                more.Click += (a, b) => { _allStories = true; DrawStories(); };
                StoryTiles.Children.Add(more);
            }
        }

        private Button SelfStoryTile(double side)
        {
            Button tile = Rocka.Ui.HubTiles.RoundSign(side, "+", 36, Ui.Accent, Rocka.Lang.L("tu"), Rocka.Lang.L("a tua história"));
            tile.Click += (a, b) => Frame.Navigate(typeof(ComposePage));
            return tile;
        }

        // ---- conversations ----

        private Thread _opened;

        private void DrawChatTiles(IList<Thread> top)
        {
            ChatTiles.Children.Clear();
            double side = Math.Floor((ColumnWidth - 6) / 2);
            foreach (Thread t in top)
            {
                Button tile = Rocka.Ui.HubTiles.Round(Ui.Image(t.Pic, (int)side), side, t.Title, t.Preview ?? string.Empty, null, 0, Plum, !t.Unread ? null : t.Muted ? Ui.Faint : Ui.Accent);
                tile.DataContext = t;   // the menu of a long touch reads it from here, as on a row
                tile.PointerEntered += (s, e) => _heldTile = false;
                tile.Holding += (s, e) => { if (e.HoldingState == Windows.UI.Input.HoldingState.Started) _heldTile = true; Thread_Holding(s, e); };
                tile.RightTapped += Thread_RightTapped;
                tile.Click += (s, e) => { if (_heldTile) { _heldTile = false; return; } OpenThread(t); };
                ChatTiles.Children.Add(tile);
            }
            ChatLinks.Visibility = Visibility.Visible;
        }

        private void OpenThread(Thread t)
        {
            if (t == null) return;
            _opened = t;
            Frame.Navigate(typeof(ThreadPage), new ThreadArgs { ThreadId = t.Id, UserId = t.UserId, Title = t.Title });
        }

        // back from a conversation: it was read, so its mark goes, here and on the Direct tile
        private void ConversationRead()
        {
            Thread t = _opened;
            _opened = null;
            if (t == null) return;
            foreach (Thread same in _threadsAll) if (same.Id == t.Id) same.Unread = false;   // the row on screen may be an older copy
            t.Unread = false;   // and it may have been silenced in there: its row is drawn again
            int at = _threads.IndexOf(t);
            if (at >= 0) _threads[at] = t; else ApplyThreads();
            DirectTileNews(); TellOutside();
        }

        private void ThreadSearch_Click(object sender, RoutedEventArgs e)
        {
            bool open = ThreadSearch.Visibility == Visibility.Collapsed;
            ThreadSearch.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open) ThreadSearch.Focus(FocusState.Programmatic); else ThreadSearch.Text = string.Empty;
        }

        // ---- the Direct tile: a second tile of this same app, that opens at the conversations ----

        private void PaintPin()
        {
            try { PinLink.Visibility = SecondaryTile.Exists(DirectTile) ? Visibility.Collapsed : Visibility.Visible; } catch (Exception) { }
        }

        private async void Pin_Click(object sender, RoutedEventArgs e)
        {
            try { if (await PinDirectAsync()) { PaintPin(); DirectTileNews(); } }
            catch (Exception ex) { Say(Rocka.Lang.L("Não consegui criar o tile: ") + Friendly.Pt(Rocka.Falhas.Say(ex))); }
        }

        /// <summary>Also asked for from the settings.</summary>
        internal static async Task<bool> PinDirectAsync()
        {
            SecondaryTile tile = new SecondaryTile(DirectTile, "Direct", "tab=2", new Uri("ms-appx:///Assets/Square150x150Logo.png"), TileSize.Default);
            tile.VisualElements.Wide310x150Logo = new Uri("ms-appx:///Assets/Wide310x150Logo.png");
            tile.VisualElements.Square71x71Logo = new Uri("ms-appx:///Assets/Square71x71Logo.png");
            tile.VisualElements.ShowNameOnSquare150x150Logo = true;
            tile.VisualElements.ShowNameOnWide310x150Logo = true;
            return await tile.RequestCreateAsync();
        }

        private static string Esc(string s) { return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }

        // who wrote and what, on the Direct tile, each time the conversations were read; nothing new leaves it plain
        private void DirectTileNews()
        {
            try
            {
                if (!SecondaryTile.Exists(DirectTile)) return;
                TileUpdater tile = TileUpdateManager.CreateTileUpdaterForSecondaryTile(DirectTile);
                tile.EnableNotificationQueue(true);
                tile.Clear();
                BadgeUpdater badge = BadgeUpdateManager.CreateBadgeUpdaterForSecondaryTile(DirectTile);
                List<Thread> unread = _threadsAll.Where(t => t.Unread && !t.Muted).ToList();
                if (unread.Count == 0) { badge.Clear(); return; }
                XmlDocument number = new XmlDocument();
                number.LoadXml("<badge value=\"" + Math.Min(99, unread.Count) + "\"/>");
                badge.Update(new BadgeNotification(number));
                int n = 0;
                foreach (Thread t in unread.Take(5))
                {
                    string picture = string.IsNullOrEmpty(t.Pic) ? string.Empty : "<image placement=\"background\" src=\"" + Esc(t.Pic) + "\" hint-overlay=\"40\"/>";
                    string words = picture + "<text hint-style=\"base\">" + Esc(t.Title) + "</text><text hint-style=\"caption\" hint-wrap=\"true\" hint-maxLines=\"2\">" + Esc(t.Preview) + "</text></binding>";
                    XmlDocument x = new XmlDocument();
                    x.LoadXml("<tile><visual branding=\"name\"><binding template=\"TileMedium\" hint-textStacking=\"bottom\">" + words + "<binding template=\"TileWide\" hint-textStacking=\"bottom\">" + words + "</visual></tile>");
                    tile.Update(new TileNotification(x) { Tag = "d" + n++ });
                }
            }
            catch (Exception ex) { Ui.Trace("tile direct: " + ex.Message); }
        }

        // ---- reels ----

        private bool _reelsLoaded, _reelsBusy;

        private async void LoadReels()
        {
            if (_reelsBusy) return;
            _reelsBusy = true;
            await Try(async () =>
            {
                Ig.Page<Post> page = await Ig.GridAsync(Ig.Reels, Ig.MyId, null);
                List<Post> reels = page.Items.Where(p => p != null && p.Slides != null && p.Slides.Count > 0 && p.First.IsVideo).ToList();
                if (reels.Count == 0) Say(Rocka.Lang.L("O Instagram não mandou reels. Tenta daqui a pouco."));
                else
                {
                    DrawReels(reels, page.Next);
                    if (ReelAhead.Many > 1 && _hub.Panel == Reels && Frame != null && Frame.Content == this) ReelAhead.Want(reels.Take(1), true);   // the large one, most likely touched; not with mobile data
                }
            });
            _reelsBusy = false;
            _reelsLoaded = ReelTiles.Children.Count > 0;   // nothing came: tried again the next time the person gets here
        }

        // the first one large, eight more round it: nine covers are all this panel ever keeps decoded
        private void DrawReels(List<Post> reels, string next)
        {
            double cell = Math.Floor((ColumnWidth + 6) / 3);
            ReelTiles.ItemWidth = ReelTiles.ItemHeight = cell;
            ReelTiles.Children.Clear();
            for (int i = 0; i < reels.Count && i < 9; i++)
            {
                int at = i;
                Button tile = Tile(reels[i].First.ImageUrl, i == 0 ? cell * 2 - 6 : cell - 6, reels[i].User.Username, null, false);
                if (i == 0) Rocka.Ui.HubTiles.Span(tile, 2, 2);
                // the touched one first, then the ones after it, then those before
                tile.Click += (s, e) => Frame.Navigate(typeof(ReelsPage), new ReelsArgs { Items = reels.Skip(at).Concat(reels.Take(at)).ToList(), Next = next });
                ReelTiles.Children.Add(tile);
            }
        }

        // ---- me ----

        private async void LoadMe()
        {
            if (MeName.Text.Length == 0) MeName.Text = Ig.MyName ?? string.Empty;
            PaintPin();
            if (string.IsNullOrEmpty(Ig.MyName) && string.IsNullOrEmpty(Ig.MyId)) return;
            bool got = false;
            await Try(async () =>
            {
                Profile p = await Ig.ProfileAsync(new User { Username = Ig.MyName, Pk = Ig.MyId });
                got = true;
                MeName.Text = string.IsNullOrEmpty(p.User.FullName) ? p.User.Username : p.User.FullName;
                MeFace.Source = Ui.Image(p.User.Pic, 96);
                MePosts.Text = Ui.Count(p.Posts);
                MeFollowers.Text = Ui.Count(p.Followers);
                MeFollowing.Text = Ui.Count(p.Following);
                MeNumbers.Visibility = Visibility.Visible;
            });
            if (!got) _meLoaded = false;
        }

        private void Me_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(Ig.MyName)) Frame.Navigate(typeof(ProfilePage), new User { Username = Ig.MyName, Pk = Ig.MyId });
            else Say("Não sei o teu nome de utilizador. Sai da conta e entra de novo.");
        }

        // ---- looking for people ----

        private void Search_Click(object sender, RoutedEventArgs e)
        {
            SearchLayer.Visibility = Visibility.Visible;
            SearchBox.Focus(FocusState.Programmatic);
        }

        private bool CloseSearch()
        {
            if (SearchLayer.Visibility == Visibility.Collapsed) return false;
            SearchBox.Text = string.Empty;
            SearchLayer.Visibility = Visibility.Collapsed;
            return true;
        }
    }
}

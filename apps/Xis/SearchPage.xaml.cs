using System;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Xis
{
    // A search, newest first. Opened with "from:handle" when a person's picture is touched: their own posts; with a Trend, what
    // is being said about it, the most liked first; with Saved, the owner's saved posts; with a Group, a list's or a community's posts.
    public sealed partial class SearchPage : Page
    {
        private Feed _feed;
        private object _shows;   // what this page was opened with: the Back button finds it as it was left

        public SearchPage() { this.InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Enabled; Rocka.Lang.SetSkip(HeadText, true); Status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (d, p) => Status.Visibility = Status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            TweetView.Say = s => Status.Text = s ?? string.Empty;
            if (e.NavigationMode == NavigationMode.Back && _feed != null && Equals(_shows, e.Parameter)) return;   // as it was left
            _shows = e.Parameter;
            _feed = null;
            List.ItemsSource = null;
            Busy.Visibility = Visibility.Collapsed;   // what the last search was waiting for no longer answers
            Status.Text = Box.Text = string.Empty;
            SiteLink.Visibility = Visibility.Collapsed;
            Trend trend = e.Parameter as Trend;
            _group = e.Parameter as Group;
            string q = e.Parameter as string;
            Box.Visibility = trend == null && _group == null && q != Saved ? Visibility.Visible : Visibility.Collapsed;
            Head.Visibility = trend != null || _group != null || q == Saved ? Visibility.Visible : Visibility.Collapsed;
            HeadText.Text = trend != null ? trend.Name : _group != null ? _group.Name : Rocka.Lang.L("guardados");
            HeadLine.Text = trend != null ? trend.Line ?? string.Empty : _group != null ? _group.Line : string.Empty;
            HeadLine.Visibility = HeadLine.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowCommunity();
            if (_group != null) { Group g = _group; Run(c => XApi.GroupPostsAsync(g, c), "Nada para mostrar.", "https://x.com/i/" + (g.Community ? "communities/" : "lists/") + g.Id); if (g.Community) AskCommunity(g); }
            else if (trend != null) Run(c => XApi.SearchAsync(trend.Query, c, true), "Nada encontrado.", SiteOf(trend.Query));
            else if (q == Saved) Run(XApi.BookmarksAsync, "Ainda não guardaste nada.", "https://x.com/i/bookmarks");
            else if (!string.IsNullOrEmpty(q)) { Box.Text = q; Run(c => XApi.SearchAsync(q, c), "Nada encontrado.", SiteOf(q)); }
            else Box.Focus(FocusState.Programmatic);
        }

        private Group _group;

        // in it: post there, or leave. Not in it: join (X takes posts only from those who are in)
        private void ShowCommunity()
        {
            CommunityRow.Visibility = _group != null && _group.Community && _group.Member != null ? Visibility.Visible : Visibility.Collapsed;
            if (CommunityRow.Visibility == Visibility.Collapsed) return;
            PostButton.Visibility = _group.Member == true ? Visibility.Visible : Visibility.Collapsed;
            JoinButton.Content = Rocka.Lang.L(_group.Member == true ? "sair da comunidade" : "entrar na comunidade");
            JoinButton.IsEnabled = true;
        }

        private async void AskCommunity(Group g)
        {
            try { await XApi.AskCommunityAsync(g); } catch (Exception) { return; }   // the posts are there all the same
            if (_group != g) return;
            HeadLine.Text = g.Line;
            ShowCommunity();
        }

        private async void Post_Click(object sender, RoutedEventArgs e)
        {
            Group g = _group;
            Feed feed = _feed;
            if (g != null && await Compose.ShowAsync(null, s => { if (_group == g) Status.Text = s ?? string.Empty; }, null, null, null, g) && feed != null) await feed.RefreshAsync(false);
        }

        private async void Join_Click(object sender, RoutedEventArgs e)
        {
            Group g = _group;
            if (g == null) return;
            bool on = g.Member != true;
            JoinButton.IsEnabled = false;
            try
            {
                if (!on && !await TweetView.AskAsync(Rocka.Lang.L("Sair da comunidade?"), g.Name, Rocka.Lang.L("sair da comunidade"))) return;
                await XApi.JoinAsync(g, on);
                if (_group == g) Status.Text = string.Empty;
            }
            catch (Exception ex)
            {
                XException x = ex as XException;
                if (x != null && x.NeedsLogin) { App.ToLogin(); return; }
                if (_group == g) Status.Text = Rocka.Falhas.Say(ex);
            }
            finally { if (_group == g) ShowCommunity(); }
        }

        private void Box_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || Box.Text.Trim().Length < 2) return;
            e.Handled = true;
            Box.IsEnabled = false; Box.IsEnabled = true;   // puts the keyboard away
            string q = Box.Text.Trim();
            Run(c => XApi.SearchAsync(q, c), "Nada encontrado.", SiteOf(q));
        }

        /// <summary>Parameter that opens the owner's saved posts instead of a search.</summary>
        public const string Saved = "::saved";

        private static string SiteOf(string query) { return "https://x.com/search?q=" + Uri.EscapeDataString(query); }

        private string _site;

        // what X shows only on its own site opens there, in our browser
        private async void SiteLink_Click(object sender, RoutedEventArgs e) { if (_site != null) await Rocka.Links.OpenAsync(new Uri(_site), false); }

        private async void Run(Func<string, System.Threading.Tasks.Task<TweetPage<Tweet>>> ask, string none, string site)
        {
            Status.Text = string.Empty;
            SiteLink.Visibility = Visibility.Collapsed;
            _site = site;
            Feed feed = new Feed(null, ask);
            _feed = feed;
            feed.Busy = b => { if (_feed == feed) Busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed; };
            feed.Failed = ex => { if (_feed != feed) return; XException x = ex as XException; if (x != null && x.NeedsLogin) App.ToLogin(); else Status.Text = Rocka.Falhas.Say(ex); if (x != null && x.OnlySite && feed.Items.Count == 0) SiteLink.Visibility = Visibility.Visible; };
            List.ItemsSource = feed.Items;
            await feed.StartAsync();
            if (_feed == feed && feed.Items.Count == 0 && Status.Text.Length == 0) Status.Text = Rocka.Lang.L(none);
        }

        private async void List_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (_feed != null && !args.InRecycleQueue && args.ItemIndex >= _feed.Items.Count - 5) await _feed.MoreAsync();
        }
    }
}

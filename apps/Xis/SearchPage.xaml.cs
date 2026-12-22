using System;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Xis
{
    // A search, newest first. Opened with "from:handle" when a person's picture is touched: their own posts; with a Trend, what
    // is being said about it, the most liked first; with Saved, the owner's saved posts.
    public sealed partial class SearchPage : Page
    {
        private Feed _feed;
        private object _shows;   // what this page was opened with: the Back button finds it as it was left

        public SearchPage() { this.InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Enabled; }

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
            string q = e.Parameter as string;
            Box.Visibility = trend == null && q != Saved ? Visibility.Visible : Visibility.Collapsed;
            Head.Visibility = trend != null || q == Saved ? Visibility.Visible : Visibility.Collapsed;
            HeadText.Text = trend != null ? trend.Name : Rocka.Lang.L("guardados");
            HeadLine.Text = trend != null ? trend.Line ?? string.Empty : string.Empty;
            HeadLine.Visibility = HeadLine.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (trend != null) Run(c => XApi.SearchAsync(trend.Query, c, true), "Nada encontrado.", SiteOf(trend.Query));
            else if (q == Saved) Run(XApi.BookmarksAsync, "Ainda não guardaste nada.", "https://x.com/i/bookmarks");
            else if (!string.IsNullOrEmpty(q)) { Box.Text = q; Run(c => XApi.SearchAsync(q, c), "Nada encontrado.", SiteOf(q)); }
            else Box.Focus(FocusState.Programmatic);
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

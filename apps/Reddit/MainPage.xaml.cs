using System;
using System.Linq;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    // Home: the communities followed, in the chosen order, opening with what was kept on the phone.
    public sealed partial class MainPage : Page
    {
        private RFeed _feed;
        private string _sort = "best";

        public MainPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            object s = ApplicationData.Current.LocalSettings.Values["sort"];
            if (s is string && Array.IndexOf(RApi.Sorts, (string)s) >= 0) _sort = (string)s;
            MakeFeed();
        }

        private void MakeFeed()
        {
            _feed = new RFeed(after => RApi.HomeAsync(_sort, after), true);
            RFeed mine = _feed;   // a list left behind by a change of order says nothing any more
            _feed.Busy = b => { if (mine == _feed) Busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed; };
            _feed.Failed = ex => { if (mine == _feed) Failed(ex); };
            _feed.Note = s => { if (mine == _feed) Say(s); };
            List.ItemsSource = _feed.Items;
            SortButton.Content = RApi.SortNames[Array.IndexOf(RApi.Sorts, _sort)] + " ▾";
        }

        private static DateTime _hiddenAt = DateTime.MinValue;
        private static bool _hooked;

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            PostView.Say = Say;
            RApi.Restore();
            if (!_hooked)
            {
                _hooked = true;
                // back after a quarter of an hour or more: the feed is renewed without the bar
                Window.Current.VisibilityChanged += async (s, a) =>
                {
                    if (!a.Visible) { _hiddenAt = DateTime.UtcNow; return; }
                    if (_hiddenAt == DateTime.MinValue || (DateTime.UtcNow - _hiddenAt).TotalMinutes < 15 || !(Frame != null && Frame.Content == this)) return;
                    _hiddenAt = DateTime.MinValue;
                    try { await _feed.TopUpAsync(); } catch (Exception) { }
                };
            }
            // signed in again since this list was made, perhaps with another account
            if (_saves != RApi.Saves) { if (_feed.Started) { Say(null); MakeFeed(); } _saves = RApi.Saves; }
            await _feed.StartAsync();
            ShowInbox();
        }

        private int _saves = RApi.Saves;

        private async void ShowInbox()
        {
            try
            {
                RApi.Me me = await RApi.MeAsync(true);
                InboxCount.Text = me.Inbox > 99 ? "99+" : me.Inbox.ToString();
                InboxBadge.Visibility = me.Inbox > 0 ? Visibility.Visible : Visibility.Collapsed;
                // the Cortana's "por ler": how many, and the newest of them
                Rocka.Resumo r = new Rocka.Resumo { App = "reddit", Title = "Reddit", Count = me.Inbox };
                if (me.Inbox > 0)
                    foreach (RMsg m in (await RApi.InboxAsync()).Where(x => x.New).Take(5)) { r.Lines.Add("u/" + m.Author + ": " + (string.IsNullOrEmpty(m.Body) ? m.Subject : m.Body)); r.Private.Add("u/" + m.Author); }
                await r.WriteAsync();
            }
            catch (Exception ex) { RedditException r = ex as RedditException; if (r != null && r.NeedsLogin) Failed(ex); }
        }

        private void Failed(Exception ex)
        {
            RedditException r = ex as RedditException;
            if (r != null && r.NeedsLogin) { App.SessionEnded(ex, Say); return; }
            Say(Rocka.Falhas.Say(ex));
        }

        private void Say(string text)
        {
            Status.Text = text ?? string.Empty;
            StatusBox.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Status_Tapped(object sender, TappedRoutedEventArgs e) { Say(null); }

        private async void List_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (!args.InRecycleQueue && args.ItemIndex >= _feed.Items.Count - 5) await _feed.MoreAsync();
        }

        // home again: back to the top, and what is new
        private async void Home_Click(object sender, RoutedEventArgs e)
        {
            if (_feed.Items.Count > 0) List.ScrollIntoView(_feed.Items[0]);
            Say(null);
            await _feed.RefreshAsync(true);
            ShowInbox();
        }

        private void Sort_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout menu = new MenuFlyout();
            for (int i = 0; i < RApi.Sorts.Length; i++)
            {
                string sort = RApi.Sorts[i];
                MenuFlyoutItem item = new MenuFlyoutItem { Text = RApi.SortNames[i] };
                item.Click += async (s, a) =>
                {
                    _sort = sort;
                    ApplicationData.Current.LocalSettings.Values["sort"] = sort;
                    MakeFeed();
                    _feed.Started = true;
                    await _feed.RefreshAsync(true);
                };
                menu.Items.Add(item);
            }
            menu.ShowAt(SortButton);
        }

        private void SearchButton_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SearchPage)); }
        private void Communities_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(CommunitiesPage)); }
        private void Inbox_Click(object sender, RoutedEventArgs e) { InboxBadge.Visibility = Visibility.Collapsed; Frame.Navigate(typeof(InboxPage)); }

        private async void Me_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout menu = new MenuFlyout();
            try
            {
                RApi.Me me = await RApi.MeAsync();
                menu.Items.Add(new MenuFlyoutItem { Text = "u/" + me.Name + " · " + RApi.Count(me.Karma) + " karma", IsEnabled = false });
            }
            catch (Exception) { }
            MenuFlyoutItem settings = new MenuFlyoutItem { Text = "definições" };   // the account, diagnostics and signing out
            settings.Click += (s, a) => Frame.Navigate(typeof(SettingsPage));
            menu.Items.Add(settings);
            menu.ShowAt(MeButton);
        }
    }
}

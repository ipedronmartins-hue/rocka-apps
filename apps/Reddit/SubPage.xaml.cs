using System;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    public sealed class SubArgs
    {
        public string Sub;     // a community
        public string Query;   // or a search of posts
    }

    // One community (with join/leave and its order), or the posts a search found.
    public sealed partial class SubPage : Page
    {
        private RFeed _feed;
        private SubArgs _args;
        private string _sort = "hot";
        private bool _joined;

        public string ShowsSub { get { return _args != null ? _args.Sub : null; } }

        public SubPage() { this.InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            PostView.Say = s => Status.Text = s ?? string.Empty;
            if (e.NavigationMode == NavigationMode.Back && _feed != null) return;
            _args = e.Parameter as SubArgs ?? new SubArgs { Sub = e.Parameter as string };
            bool isSub = !string.IsNullOrEmpty(_args.Sub);
            Heading.Text = isSub ? "r/" + _args.Sub : "“" + _args.Query + "”";
            Initial.Text = isSub ? _args.Sub.Substring(0, 1).ToUpperInvariant() : "?";
            Badge.Fill = RApi.ColourOf(isSub ? _args.Sub : _args.Query);
            SortButton.Visibility = isSub ? Visibility.Visible : Visibility.Collapsed;
            Load();
            if (isSub) await ShowJoinAsync();
        }

        private async void Load()
        {
            _feed = string.IsNullOrEmpty(_args.Sub) ? new RFeed(after => RApi.SearchAsync(_args.Query, after)) : new RFeed(after => RApi.SubAsync(_args.Sub, _sort, after));
            RFeed mine = _feed;   // a list left behind by a change of order says nothing any more
            _feed.Busy = b => { if (mine == _feed) Busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed; };
            _feed.Failed = ex => { if (mine == _feed) PostView.Failed(ex); };
            _feed.Note = s => { if (mine == _feed) Status.Text = s ?? string.Empty; };
            List.ItemsSource = _feed.Items;
            Status.Text = string.Empty;
            await mine.StartAsync();
            if (mine == _feed && _feed.Items.Count == 0 && Status.Text.Length == 0) Status.Text = "Nada aqui.";
        }

        private async System.Threading.Tasks.Task ShowJoinAsync()
        {
            try
            {
                _joined = (await RApi.MySubsAsync()).Any(s => string.Equals(s.Name, _args.Sub, StringComparison.OrdinalIgnoreCase));
                PaintJoin();
                JoinButton.Visibility = Visibility.Visible;
            }
            catch (Exception) { }
        }

        private void PaintJoin()
        {
            JoinButton.Content = _joined ? "membro" : "aderir";
            JoinButton.Background = _joined ? new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Transparent) : (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["Brand"];
        }

        private async void Join_Click(object sender, RoutedEventArgs e)
        {
            bool to = !_joined;
            _joined = to; PaintJoin();
            try { await RApi.SubscribeAsync(_args.Sub, to); }
            catch (Exception ex) { _joined = !to; PaintJoin(); PostView.Failed(ex); }
        }

        private async void Publish_Click(object sender, RoutedEventArgs e)
        {
            if (!RApi.SignedIn) return;
            await Publish.ShowAsync(_args.Sub, null, null);
        }

        private void Sort_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout menu = new MenuFlyout();
            for (int i = 1; i < RApi.Sorts.Length; i++)
            {
                string sort = RApi.Sorts[i], name = RApi.SortNames[i];
                MenuFlyoutItem item = new MenuFlyoutItem { Text = name };
                item.Click += (s, a) => { _sort = sort; SortButton.Content = name + " ▾"; Load(); };
                menu.Items.Add(item);
            }
            menu.ShowAt(SortButton);
        }

        private async void List_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (_feed != null && !args.InRecycleQueue && args.ItemIndex >= _feed.Items.Count - 5) await _feed.MoreAsync();
        }
    }
}

using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Insta10.ProtocolProbe.Direct;
using Insta10.ProtocolProbe.Feed;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Insta
{
    public sealed partial class MainPage : Page
    {
        private readonly ObservableCollection<InstagramFeedItem> _feed = new ObservableCollection<InstagramFeedItem>();
        private readonly ObservableCollection<InstagramDirectThread> _threads = new ObservableCollection<InstagramDirectThread>();
        private string _nextMaxId;
        private bool _moreFeed = true;
        private bool _loadingFeed;
        private bool _loadingThreads;
        private bool _threadsLoaded;

        public MainPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = NavigationCacheMode.Required;
            FeedList.ItemsSource = _feed;
            ThreadList.ItemsSource = _threads;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            if (!await Core.RestoreAsync())
            {
                Frame.Navigate(typeof(LoginPage));
                return;
            }
            if (_feed.Count == 0) await LoadFeedAsync(true);
            else if (Tabs.SelectedIndex == 1) await LoadThreadsAsync();
        }

        private async Task BusyAsync(Func<Task> work)
        {
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;
            try { await work(); }
            catch (Exception ex) { FeedStatus.Text = "Erro: " + ex.GetBaseException().Message; }
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
        }

        private async Task LoadFeedAsync(bool fresh)
        {
            if (_loadingFeed) return;
            _loadingFeed = true;
            await BusyAsync(async () =>
            {
                InstagramFeedPage page = await Core.Client.GetTimelineFeedAsync(fresh ? null : _nextMaxId, fresh && _feed.Count > 0);
                if (!page.IsSuccess)
                {
                    if (page.StatusCode == 400 || page.StatusCode == 403)
                    {
                        await Core.SignOutAsync();
                        Frame.Navigate(typeof(LoginPage));
                        return;
                    }
                    FeedStatus.Text = "Não foi possível carregar o feed (HTTP " + page.StatusCode + ")" + (string.IsNullOrWhiteSpace(page.Message) ? string.Empty : ": " + page.Message);
                    return;
                }
                if (fresh) _feed.Clear();
                foreach (InstagramFeedItem item in page.Items) _feed.Add(item);
                _nextMaxId = page.NextMaxId;
                _moreFeed = page.MoreAvailable;
                FeedStatus.Text = _feed.Count == 0 ? "O feed está vazio." : string.Empty;
            });
            _loadingFeed = false;
        }

        // the next page is requested when the reader is a few posts from the end
        private async void Feed_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (_moreFeed && !_loadingFeed && args.ItemIndex >= _feed.Count - 3 && _feed.Count > 0) await LoadFeedAsync(false);
        }

        private async Task LoadThreadsAsync()
        {
            if (_loadingThreads) return;
            _loadingThreads = true;
            await BusyAsync(async () =>
            {
                InstagramDirectInbox inbox = await Core.Client.GetDirectInboxAsync();
                if (!inbox.IsSuccess)
                {
                    ThreadStatus.Text = "Não foi possível carregar as mensagens (HTTP " + inbox.StatusCode + ")" + (string.IsNullOrWhiteSpace(inbox.Message) ? string.Empty : ": " + inbox.Message);
                    return;
                }
                _threads.Clear();
                foreach (InstagramDirectThread t in inbox.Threads) _threads.Add(t);
                _threadsLoaded = true;
                ThreadStatus.Text = _threads.Count == 0 ? "Ainda não há conversas." : string.Empty;
            });
            _loadingThreads = false;
        }

        private async void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Tabs.SelectedIndex == 1 && !_threadsLoaded && Core.Client != null) await LoadThreadsAsync();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (Tabs.SelectedIndex == 1) await LoadThreadsAsync();
            else await LoadFeedAsync(true);
        }

        private async void SignOut_Click(object sender, RoutedEventArgs e)
        {
            await Core.SignOutAsync();
            _feed.Clear();
            _threads.Clear();
            _threadsLoaded = false;
            Frame.Navigate(typeof(LoginPage));
        }

        private async void Like_Click(object sender, RoutedEventArgs e)
        {
            InstagramFeedItem item = (sender as FrameworkElement).DataContext as InstagramFeedItem;
            if (item == null) return;
            bool like = !item.HasLiked;
            item.ApplyLike(like);
            try
            {
                InstagramActionResult r = await Core.Client.SetMediaLikeAsync(item, like);
                if (!r.IsSuccess) item.ApplyLike(!like);
            }
            catch (Exception) { item.ApplyLike(!like); }
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            InstagramFeedItem item = (sender as FrameworkElement).DataContext as InstagramFeedItem;
            if (item == null) return;
            bool save = !item.HasViewerSaved;
            item.ApplySaved(save);
            try
            {
                InstagramActionResult r = await Core.Client.SetMediaSavedAsync(item, save);
                if (!r.IsSuccess) item.ApplySaved(!save);
            }
            catch (Exception) { item.ApplySaved(!save); }
        }

        private void Comments_Click(object sender, RoutedEventArgs e)
        {
            InstagramFeedItem item = (sender as FrameworkElement).DataContext as InstagramFeedItem;
            if (item == null) return;
            CommentsPage.Current = item;
            Frame.Navigate(typeof(CommentsPage));
        }

        // a video opens in the system player; photos have nothing to do on tap
        private async void Media_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            InstagramFeedItem item = (sender as FrameworkElement).DataContext as InstagramFeedItem;
            if (item == null || string.IsNullOrWhiteSpace(item.VideoUrl)) return;
            await Windows.System.Launcher.LaunchUriAsync(new Uri(item.VideoUrl));
        }

        private void Thread_Click(object sender, ItemClickEventArgs e)
        {
            InstagramDirectThread thread = e.ClickedItem as InstagramDirectThread;
            if (thread == null) return;
            ThreadPage.Current = thread;
            Frame.Navigate(typeof(ThreadPage));
        }
    }
}

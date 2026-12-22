using System;
using System.Collections.ObjectModel;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace Bluesky
{
    // Um canal (feed) ou as publicacoes de uma conta (com o perfil no topo).
    public sealed partial class PostListPage : Page
    {
        private readonly ObservableCollection<Post> _posts = new ObservableCollection<Post>();
        private string _mode, _arg, _cursor;
        private bool _loading;
        private Person _person;

        public PostListPage()
        {
            this.InitializeComponent();
            PostsList.ItemsSource = _posts;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            string[] parts = ((string)e.Parameter ?? string.Empty).Split(new char[] { '|' }, 3);
            _mode = parts.Length > 0 ? parts[0] : "feed";
            _arg = parts.Length > 1 ? parts[1] : Bsky.WhatsHot;
            TitleText.Text = parts.Length > 2 ? parts[2].ToLowerInvariant() : string.Empty;

            if (_mode == "author")
            {
                FollowButton.Visibility = Visibility.Visible;
                RefreshFollowButton();
                await LoadProfileAsync();
            }
            await LoadAsync(false);
        }

        private void RefreshFollowButton()
        {
            // com conta, "seguir" e o do Bluesky; sem conta, fica na lista guardada neste telemovel
            bool following = Bsky.LoggedIn && _person != null ? !string.IsNullOrEmpty(_person.FollowUri) : Follows.Has(_arg);
            FollowButton.Label = following ? "a seguir" : "seguir";
            FollowButton.Icon = new SymbolIcon(following ? Symbol.Accept : Symbol.Add);
        }

        private async void Follow_Click(object sender, RoutedEventArgs e)
        {
            if (Bsky.LoggedIn && _person != null && !string.IsNullOrEmpty(_person.Did))
            {
                string error = null;
                try { await Bsky.ToggleFollowAsync(_person); }
                catch (Exception ex) { error = Rocka.Falhas.Say(ex); }
                if (error != null) StatusText.Text = "Não consegui: " + error;
            }
            else
            {
                Follows.Toggle(_arg);
            }
            RefreshFollowButton();
        }

        private async System.Threading.Tasks.Task LoadProfileAsync()
        {
            try
            {
                Person p = Bsky.LoggedIn ? await Bsky.ProfileAuthAsync(_arg) : await Bsky.ProfileAsync(_arg);
                _person = p;
                RefreshFollowButton();
                TitleText.Text = p.Name.ToLowerInvariant();

                StackPanel box = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
                TextBlock handle = new TextBlock { Text = "@" + p.Handle, FontFamily = new FontFamily("Segoe UI Semibold"), FontSize = 16, Foreground = new SolidColorBrush(Color.FromArgb(255, 111, 177, 255)) };
                box.Children.Add(handle);
                if (!string.IsNullOrEmpty(p.Description))
                    box.Children.Add(new TextBlock { Text = p.Description, FontFamily = new FontFamily("Segoe UI Semilight"), FontSize = 18, TextWrapping = TextWrapping.Wrap, MaxLines = 6, Margin = new Thickness(0, 8, 0, 0), Foreground = new SolidColorBrush(Color.FromArgb(255, 220, 220, 220)) });
                if (!string.IsNullOrEmpty(p.Stats))
                    box.Children.Add(new TextBlock { Text = p.Stats, FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Margin = new Thickness(0, 8, 0, 0), Foreground = new SolidColorBrush(Color.FromArgb(255, 150, 150, 160)) });
                PostsList.Header = box;
            }
            catch (Exception)
            {
                // o perfil e um extra: as publicacoes aparecem na mesma
            }
        }

        private async System.Threading.Tasks.Task LoadAsync(bool more)
        {
            if (_loading) return;
            _loading = true;
            Progress.Visibility = Visibility.Visible;
            if (_posts.Count == 0) StatusText.Text = "a ler...";
            string error = null;
            PostPage page = null;
            try
            {
                string cursor = more ? _cursor : null;
                page = _mode == "author" ? await Bsky.AuthorAsync(_arg, cursor, 25) : await Bsky.FeedAsync(_arg, cursor);
            }
            catch (Exception ex) { error = Rocka.Falhas.Say(ex); }
            Progress.Visibility = Visibility.Collapsed;
            _loading = false;

            if (error != null) { StatusText.Text = "Não consegui ler: " + error; return; }
            if (!more) _posts.Clear();
            foreach (Post p in page.Posts) if (_mode == "author" || Bsky.Keep(p)) _posts.Add(p);
            _cursor = page.Cursor;
            MoreButton.Visibility = page.Cursor != null ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = _posts.Count == 0 ? "Nada para mostrar." : string.Empty;
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await LoadAsync(false);
        }

        private async void More_Click(object sender, RoutedEventArgs e)
        {
            MoreButton.IsEnabled = false;
            await LoadAsync(true);
            MoreButton.IsEnabled = true;
        }

        private void Post_Click(object sender, ItemClickEventArgs e)
        {
            Post p = e.ClickedItem as Post;
            if (p != null) Frame.Navigate(typeof(ThreadPage), p.Uri);
        }
    }
}

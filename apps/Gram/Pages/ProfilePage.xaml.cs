using System;
using System.Collections.ObjectModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    // a person: used as a page of its own and, for the account's owner, inside the "perfil" tab
    public sealed partial class ProfilePage : Page
    {
        private readonly ObservableCollection<Post> _posts = new ObservableCollection<Post>();
        private Profile _profile;
        private string _next, _username;
        private User _who;
        private bool _busy;
        private int _turn;            // each person opened; an answer that comes late for the one before is left out
        private DateTime _retryAt;    // after a failure the next pages wait a little, instead of being asked for by every row that scrolls by

        public ProfilePage()
        {
            this.InitializeComponent();
            Posts.Loaded += (s, a) => { ItemsWrapGrid g = Posts.ItemsPanelRoot as ItemsWrapGrid; if (g != null) g.CacheLength = 1; };   // one screen above and below, as the feed
            // coming back from a post finds this page as it was left: the profile and its pictures are not asked for again
            NavigationCacheMode = NavigationCacheMode.Enabled;
            Posts.ItemsSource = _posts;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Perf.PageOpened(Dispatcher, "perfil");   // measured: the diagnostics page shows it
            User who = e.Parameter as User ?? (e.Parameter is string ? new User { Username = (string)e.Parameter } : null);
            if (who == null || (who.Username == _username && _profile != null)) return;
            _who = who;
            _username = who.Username;
            UserTitle.Text = who.Username ?? string.Empty;
            Load();
        }

        private async void Load()
        {
            int turn = ++_turn;
            // the person before leaves the screen first: with no network, "seguir" and "bloquear" must not be theirs under a new name
            _profile = null;
            _next = null;
            _busy = false;
            _retryAt = DateTime.MinValue;
            _posts.Clear();
            Face.PersonName = _who.Username; Face.PhotoUrl = _who.Pic;
            PostCount.Text = Followers.Text = Following.Text = FullName.Text = Bio.Text = Link.Text = string.Empty;
            Buttons.Visibility = BlockLink.Visibility = HighlightsBox.Visibility = Links.Visibility = Link.Visibility = Visibility.Collapsed;
            Highlights.ItemsSource = null;
            Busy.Visibility = Visibility.Visible;
            Status.Text = string.Empty;
            try
            {
                Profile p = await Ig.ProfileAsync(_who);
                if (turn != _turn) return;
                _profile = p;
                Face.PersonName = p.User.Username; Face.PhotoUrl = p.User.Pic;
                PostCount.Text = Ui.Count(p.Posts);
                Followers.Text = Ui.Count(p.Followers);
                Following.Text = Ui.Count(p.Following);
                FullName.Text = (p.User.FullName ?? string.Empty) + (p.User.Verified ? "  ✓" : string.Empty);
                FullName.Visibility = FullName.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                Bio.Text = p.Bio;
                Bio.Visibility = p.Bio.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                Link.Text = p.Link ?? string.Empty;
                Link.Visibility = string.IsNullOrEmpty(p.Link) ? Visibility.Collapsed : Visibility.Visible;
                bool me = p.User.Pk == Ig.MyId;
                Buttons.Visibility = me ? Visibility.Collapsed : Visibility.Visible;
                PaintFollow();
                BlockLink.Visibility = me ? Visibility.Collapsed : Visibility.Visible;
                HighlightsBox.Visibility = Visibility.Collapsed;

                if (p.User.Private && !p.IFollow && !me) Links.Visibility = Visibility.Collapsed;
                else { Links.Visibility = Visibility.Visible; LoadHighlights(p.User.Pk); }

                if (p.User.Private && !p.IFollow && !me) { Status.Text = "Conta privada. Segue-a para ver as publicações."; return; }
                Ig.Page<Post> page = await Ig.UserPostsAsync(p.User.Pk, null);
                if (turn != _turn) return;
                foreach (Post post in page.Items) _posts.Add(post);
                _next = page.Next;
                if (_posts.Count == 0) Status.Text = "Sem publicações.";
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                if (turn == _turn) Status.Text = Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { if (turn == _turn) Status.Text = "O perfil não carregou: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            finally { if (turn == _turn) Busy.Visibility = Visibility.Collapsed; }
        }

        // the profile is whole without them: a failure here only goes to the trace
        private async void LoadHighlights(string userId)
        {
            try
            {
                System.Collections.Generic.List<Story> list = await Ig.HighlightsAsync(userId);
                if (_profile == null || _profile.User.Pk != userId) return;
                Highlights.ItemsSource = list;
                HighlightsBox.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { Ui.Trace("destaques falharam: " + ex.Message); }
        }

        private void Highlight_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            Story s = element != null ? element.DataContext as Story : null;
            if (s != null) App.Root.Navigate(typeof(StoryPage), s);
        }

        private void People_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            if (element == null || _profile == null) return;
            bool me = _profile.User.Pk == Ig.MyId;
            if (_profile.User.Private && !_profile.IFollow && !me) return;
            string kind = element.Tag as string;
            App.Root.Navigate(typeof(ListPage), new ListArgs { Kind = kind, UserId = _profile.User.Pk, Title = kind == Ig.Followers ? "seguidores" : "a seguir" });
        }

        private void Grid_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            if (element == null || _profile == null) return;
            string kind = element.Tag as string;
            App.Root.Navigate(typeof(ListPage), new ListArgs { Kind = kind, UserId = _profile.User.Pk, Title = (kind == Ig.Tagged ? "identificado · " : "reels · ") + _profile.User.Username });
        }

        private async void Block_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Profile p = _profile;   // the one on screen at the touch, whatever is opened meanwhile
            if (p == null) return;
            Windows.UI.Popups.MessageDialog ask = new Windows.UI.Popups.MessageDialog("Deixa de ver o teu perfil e de te poder escrever. Para desbloquear tens de usar o Instagram noutro aparelho.", "Bloquear " + p.User.Username + "?");
            ask.Commands.Add(new Windows.UI.Popups.UICommand("bloquear"));
            ask.Commands.Add(new Windows.UI.Popups.UICommand("cancelar"));
            ask.DefaultCommandIndex = 1;
            ask.CancelCommandIndex = 1;
            Windows.UI.Popups.IUICommand chosen = await ask.ShowAsync();
            if (chosen == null || chosen.Label != "bloquear") return;
            try
            {
                await Ig.BlockAsync(p.User.Pk);
                p.IFollow = p.Requested = false;
                if (p != _profile) return;
                PaintFollow();
                Status.Text = "Bloqueado.";
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { Status.Text = "Não bloqueou: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
        }

        private void PaintFollow()
        {
            FollowButton.Content = _profile.IFollow ? "a seguir" : (_profile.Requested ? "pedido enviado" : (_profile.FollowsMe ? "seguir de volta" : "seguir"));
            FollowButton.Background = _profile.IFollow || _profile.Requested ? Ui.Card : Ui.Accent;
            FollowButton.Foreground = _profile.IFollow || _profile.Requested ? Ui.Ink : Ui.White;
        }

        private async void More()
        {
            if (_busy || _next == null || _profile == null || DateTime.UtcNow < _retryAt) return;
            _busy = true;
            int turn = _turn;
            try
            {
                Ig.Page<Post> page = await Ig.UserPostsAsync(_profile.User.Pk, _next);
                if (turn != _turn) return;
                foreach (Post post in page.Items) _posts.Add(post);
                _next = page.Next;
            }
            catch (Exception ex) { if (turn == _turn) _retryAt = DateTime.UtcNow.AddSeconds(15); Ui.Trace("perfil: mais posts falharam " + ex.Message); }
            finally { if (turn == _turn) _busy = false; }
        }

        private void Posts_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (!args.InRecycleQueue && args.ItemIndex >= _posts.Count - 6) More();
        }

        private void Post_Click(object sender, ItemClickEventArgs e)
        {
            Post p = e.ClickedItem as Post;
            if (p != null) App.Root.Navigate(typeof(PostPage), p);
        }

        private async void Follow_Click(object sender, RoutedEventArgs e)
        {
            Profile p = _profile;
            if (p == null) return;
            bool follow = !(p.IFollow || p.Requested);
            FollowButton.IsEnabled = false;
            try
            {
                await Ig.FollowAsync(p.User.Pk, follow);
                p.IFollow = follow && !p.User.Private;
                p.Requested = follow && p.User.Private;
                if (p == _profile) PaintFollow();
            }
            catch (Exception ex) { if (p == _profile) Status.Text = Rocka.Falhas.Say(ex); }
            FollowButton.IsEnabled = true;
        }

        private void Message_Click(object sender, RoutedEventArgs e)
        {
            if (_profile != null) App.Root.Navigate(typeof(ThreadPage), new ThreadArgs { UserId = _profile.User.Pk, Title = _profile.User.Username });
        }

        private async void Link_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Uri uri;
            if (_profile != null && Uri.TryCreate(_profile.Link, UriKind.Absolute, out uri)) await Rocka.Links.OpenAsync(uri);
        }
    }
}

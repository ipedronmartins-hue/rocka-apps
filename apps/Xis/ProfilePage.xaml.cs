using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Xis
{
    // A person's page. Opened with their handle; the posts load under the header, one tab at a time.
    public sealed partial class ProfilePage : Page
    {
        private Profile _p;
        private Feed _feed;
        private string _tab = "posts";
        private bool _following;
        public string Handle { get { return _p != null ? _p.Handle : _asked; } }
        private string _asked;
        private int _visit;   // the page is kept: an answer that comes after another person was opened is let go

        public ProfilePage() { this.InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Enabled; }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            TweetView.Say = s => Status.Text = s ?? string.Empty;
            XApi.Changed -= PersonChanged; XApi.Changed += PersonChanged;
            string handle = (e.Parameter as string ?? string.Empty).TrimStart('@');
            if (handle.Length == 0) { Status.Text = Rocka.Lang.L("Publicação não encontrada."); return; }
            if (e.NavigationMode == NavigationMode.Back && _p != null && string.Equals(_p.Handle, handle, StringComparison.OrdinalIgnoreCase)) { PersonChanged(); return; }   // as it was left
            _asked = handle;
            int visit = ++_visit;
            // nothing of the person seen before stays under this one's name
            _p = null; _feed = null;
            List.ItemsSource = null; Banner.Source = null; Face.PhotoUrl = null;
            NameText.Text = CountsText.Text = string.Empty;
            BioText.Visibility = WhereText.Visibility = VerifiedMark.Visibility = FollowsYou.Visibility = FollowButton.Visibility = PersonButton.Visibility = Visibility.Collapsed;
            HandleText.Text = "@" + handle;
            Face.PersonName = handle;
            Busy.Visibility = Visibility.Visible;
            SiteLink.Visibility = Visibility.Collapsed;
            Status.Text = string.Empty;
            try
            {
                Profile p = await XApi.ProfileAsync(handle);
                if (visit != _visit) return;
                _p = p;
                Show(_p);
                Load("posts");
            }
            catch (XException ex) { if (visit != _visit) return; if (ex.NeedsLogin) { App.ToLogin(); return; } Refused(ex); }
            catch (Exception ex) { if (visit != _visit) return; Status.Text = Rocka.Lang.L("Não carregou: ") + Rocka.Falhas.Say(ex); }
            Busy.Visibility = Visibility.Collapsed;
        }

        private void Show(Profile p)
        {
            NameText.Text = p.Name;
            HandleText.Text = "@" + p.Handle;
            Face.PersonName = p.Name;
            Face.PhotoUrl = p.AvatarUrl;
            VerifiedMark.Visibility = p.Verified ? Visibility.Visible : Visibility.Collapsed;
            FollowsYou.Visibility = p.FollowsMe ? Visibility.Visible : Visibility.Collapsed;
            FollowsYouText.Text = Rocka.Lang.L("segue-te");
            BioText.Text = p.Bio ?? string.Empty;
            BioText.Visibility = string.IsNullOrEmpty(p.Bio) ? Visibility.Collapsed : Visibility.Visible;
            string where = p.Location ?? string.Empty;
            if (!string.IsNullOrEmpty(p.Site)) where = (where.Length > 0 ? where + "  ·  " : string.Empty) + p.Site.Replace("https://", string.Empty).Replace("http://", string.Empty).TrimEnd('/');
            WhereText.Text = where;
            WhereText.Visibility = where.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            CountsText.Text = XApi.Count(p.Following) + " " + Rocka.Lang.L("a seguir") + "   " + XApi.Count(p.Followers) + " " + Rocka.Lang.L("seguidores") + "   " + XApi.Count(p.Posts) + " " + Rocka.Lang.L("publicações");
            Uri u;
            if (!string.IsNullOrEmpty(p.BannerUrl) && Uri.TryCreate(p.BannerUrl, UriKind.Absolute, out u)) Banner.Source = new BitmapImage(u) { DecodePixelWidth = 480, DecodePixelType = DecodePixelType.Logical };
            _following = p.FollowedByMe;
            FollowButton.Visibility = p.Id == XApi.MyId || string.Equals(p.Handle, XApi.MyHandle, StringComparison.OrdinalIgnoreCase) ? Visibility.Collapsed : Visibility.Visible;
            PersonButton.Visibility = FollowButton.Visibility;
            ShowFollow();
            TabPosts.Content = Rocka.Lang.L("publicações");
            TabReplies.Content = Rocka.Lang.L("respostas");
            TabMedia.Content = Rocka.Lang.L("multimédia");
        }

        // what X shows only on its own site opens there, in our browser
        private void Refused(XException ex)
        {
            Status.Text = Rocka.Falhas.Say(ex);
            SiteLink.Visibility = ex.OnlySite ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void SiteLink_Click(object sender, RoutedEventArgs e) { await Rocka.Links.OpenAsync(new Uri("https://x.com/" + Handle), false); }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { XApi.Changed -= PersonChanged; }

        // silenced or blocked, here or in one of their posts. A block also ends the following, on both sides
        private void PersonChanged()
        {
            if (_p == null) return;
            if (XApi.IsBlocked(_p.Handle)) { _following = false; FollowsYou.Visibility = Visibility.Collapsed; }
            ShowFollow();
        }

        private void Person_Click(object sender, RoutedEventArgs e)
        {
            if (_p == null) return;
            MenuFlyout menu = new MenuFlyout();
            TweetView.AddPerson(menu, _p.Id, _p.Handle);
            try { menu.ShowAt(sender as FrameworkElement); } catch (Exception) { }
        }

        private void ShowFollow() { FollowButton.Content = _p != null && XApi.IsBlocked(_p.Handle) ? Rocka.Lang.L("desbloquear") : _following ? Rocka.Lang.L("a seguir") : Rocka.Lang.L("seguir"); }

        private async void Follow_Click(object sender, RoutedEventArgs e)
        {
            Profile p = _p;
            if (p == null) return;
            if (XApi.IsBlocked(p.Handle)) { FollowButton.IsEnabled = false; await TweetView.BlockAsync(p.Id, p.Handle, false); FollowButton.IsEnabled = true; return; }
            bool on = !_following;
            _following = on;   // at once; put back if X says no
            ShowFollow();
            FollowButton.IsEnabled = false;
            try
            {
                await XApi.FollowAsync(p.Id, on);
                p.Followers = Math.Max(0, p.Followers + (on ? 1 : -1));
                if (_p == p) CountsText.Text = XApi.Count(p.Following) + " " + Rocka.Lang.L("a seguir") + "   " + XApi.Count(p.Followers) + " " + Rocka.Lang.L("seguidores") + "   " + XApi.Count(p.Posts) + " " + Rocka.Lang.L("publicações");
            }
            catch (XException ex) { if (_p == p) { _following = !on; ShowFollow(); Status.Text = ex.Message; } if (ex.NeedsLogin) App.ToLogin(); }
            catch (Exception ex) { if (_p == p) { _following = !on; ShowFollow(); Status.Text = Rocka.Falhas.Say(ex); } }
            FollowButton.IsEnabled = true;
        }

        private void Tab_Click(object sender, RoutedEventArgs e)
        {
            string tab = (sender as Button)?.Tag as string;
            if (tab != null && tab != _tab) Load(tab);
        }

        private async void Load(string tab)
        {
            if (_p == null) return;
            _tab = tab;
            Brush brand = (Brush)Application.Current.Resources["Brand"], muted = (Brush)Application.Current.Resources["Muted"];
            TabPosts.Foreground = tab == "posts" ? brand : muted;
            TabReplies.Foreground = tab == "replies" ? brand : muted;
            TabMedia.Foreground = tab == "media" ? brand : muted;
            Status.Text = string.Empty;
            SiteLink.Visibility = Visibility.Collapsed;
            string id = _p.Id;
            Feed feed = new Feed(null, c => XApi.UserTimelineAsync(id, tab, c)) { Theirs = true };
            _feed = feed;
            feed.Busy = b => { if (_feed == feed) Busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed; };
            feed.Failed = ex => { if (_feed != feed) return; XException x = ex as XException; if (x != null && x.NeedsLogin) App.ToLogin(); else if (x != null) Refused(x); else Status.Text = Rocka.Falhas.Say(ex); };
            List.ItemsSource = feed.Items;
            await feed.StartAsync();
            if (_feed == feed && feed.Items.Count == 0 && Status.Text.Length == 0) Status.Text = Rocka.Lang.L("Nada para mostrar.");
        }

        private async void List_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (_feed != null && !args.InRecycleQueue && args.ItemIndex >= _feed.Items.Count - 5) await _feed.MoreAsync();
        }
    }
}

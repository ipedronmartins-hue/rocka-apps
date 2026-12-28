using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Xis
{
    // A post on its own: shown at once with what the list knew, then with its replies; its video plays at the top.
    public sealed partial class TweetPage : Page
    {
        private readonly ObservableCollection<Tweet> _items = new ObservableCollection<Tweet>();
        private Tweet _post;

        public string ShowsId { get; private set; }

        public TweetPage()
        {
            this.InitializeComponent();
            List.ItemsSource = _items;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            TweetView.Say = s => Status.Text = s ?? string.Empty;
            TweetArgs args = e.Parameter as TweetArgs;
            Tweet given = args != null ? args.Post : e.Parameter as Tweet;
            string id = given != null ? given.Id : (args != null ? args.Id : e.Parameter as string);
            if (string.IsNullOrEmpty(id)) { Status.Text = "Publicação não encontrada."; return; }
            ShowsId = id;
            XApi.Changed -= Sift; XApi.Changed += Sift;
            _items.Clear();
            if (given != null) { _post = given; given.FirstReply = false; given.Expand(); _items.Add(given); PlayVideo(given); }
            await LoadAsync(given);
        }

        private readonly HashSet<string> _ids = new HashSet<string>();
        private string _next;
        private bool _loading, _gone, _failed, _newest, _missing;
        private int _replies;   // how many are on the screen

        private async Task LoadAsync(Tweet given)
        {
            if (_loading) return;
            _loading = true;
            _failed = _newest = _missing = false;
            Status.Text = string.Empty;
            Busy.Visibility = Visibility.Visible;
            Tell("a carregar as respostas…");
            try
            {
                TweetPage<Tweet> page = await XApi.DetailAsync(ShowsId);
                if (_gone) return;
                Tweet focal = null;
                foreach (Tweet t in page.Items) if (t.Id == ShowsId) focal = t;
                if (focal != null) { if (given != null) focal = Merge(given, focal); focal.Expand(); }
                if (focal != null && _post == null) { _post = focal; PlayVideo(focal); }
                _items.Clear(); _ids.Clear(); _replies = 0;
                // what it answers first, then the post, then the replies (the order X gives)
                if (focal == null && given != null) { _items.Add(given); _ids.Add(given.Id); }
                bool after = focal == null;
                foreach (Tweet t in page.Items)
                {
                    if (t.Id == ShowsId) { _items.Add(focal); _ids.Add(focal.Id); after = true; }
                    else Add(t, after);
                }
                _next = page.Next;
                _missing = _items.Count == 0;
                bool some = _post != null && _post.Replies > 0;
                // X may send the post alone, with its replies behind "more", or none in its own order: asked for before saying there are none
                for (int i = 0; i < 2 && some && !_gone && _replies == 0 && _next != null; i++) await NextAsync();
                if (_replies == 0 && !_gone && some)
                {
                    _newest = true;
                    page = await XApi.DetailAsync(ShowsId, null, true);
                    if (_gone) return;
                    foreach (Tweet t in page.Items) Add(t, true);
                    _next = page.Next;
                }
            }
            catch (XException ex) { if (_gone) return; if (ex.NeedsLogin) { App.ToLogin(); return; } _failed = true; Status.Text = ex.Message; }
            catch (Exception ex) { _failed = true; Status.Text = Rocka.Lang.L("Não carregou: ") + Rocka.Falhas.Say(ex); }
            finally { _loading = false; Busy.Visibility = Visibility.Collapsed; if (!_gone) Tell(null); }
        }

        private void Add(Tweet t, bool reply)
        {
            if (XApi.Hidden(t) || !_ids.Add(t.Id)) return;
            if (reply && _replies++ == 0) t.FirstReply = true;
            _items.Add(t);
        }

        // a post taken down leaves this page too (with it, when it is the one shown); so do the answers of someone silenced or blocked
        private void Sift()
        {
            if (_gone) return;
            if (XApi.IsDeleted(ShowsId)) { if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage)); return; }
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                Tweet t = _items[i];
                if (t.Id == ShowsId || !XApi.Hidden(t)) continue;
                bool reply = _items.Take(i).Any(x => x.Id == ShowsId);
                _items.RemoveAt(i);
                if (!reply) continue;
                _replies = Math.Max(0, _replies - 1);
                if (t.FirstReply && i < _items.Count) { Tweet next = _items[i]; next.FirstReply = true; _items.RemoveAt(i); _items.Insert(i, next); }   // the heading goes to the next one
            }
            if (!_loading) Tell(null);
        }

        private async Task NextAsync()
        {
            string at = _next;
            TweetPage<Tweet> page = await XApi.DetailAsync(ShowsId, at, _newest);
            if (_gone) return;
            int before = _replies;
            foreach (Tweet t in page.Items) Add(t, true);
            _next = page.Next == at || page.Items.Count > 0 && _replies == before ? null : page.Next;   // the same again: that was all
        }

        // under the last reply: what is happening (say), or how it ended
        private void Tell(string say)
        {
            bool none = say == null && _replies == 0, some = _post != null && _post.Replies > 0;
            if (none && !_failed) say = _missing ? "Publicação não encontrada." : some ? "O X não enviou as respostas desta publicação." : "Ainda ninguém respondeu.";
            RepliesNote.Text = say == null ? string.Empty : Rocka.Lang.L(say);
            RepliesNote.Visibility = say == null ? Visibility.Collapsed : Visibility.Visible;
            bool retry = _failed || none && some;
            MoreButton.Content = Rocka.Lang.L(retry ? "tentar outra vez" : "mais respostas");
            MoreButton.Visibility = !_loading && (retry || _next != null && !none) ? Visibility.Visible : Visibility.Collapsed;
            SiteButton.Visibility = !_loading && none && (some || _failed) ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void More_Click(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            if (_replies == 0 || _next == null) { await LoadAsync(_post); return; }
            _loading = true;
            _failed = false;
            Status.Text = string.Empty;
            Tell("a carregar as respostas…");
            try { await NextAsync(); }
            catch (XException ex) { if (_gone) return; if (ex.NeedsLogin) { App.ToLogin(); return; } _failed = true; Status.Text = ex.Message; }
            catch (Exception ex) { _failed = true; Status.Text = Rocka.Falhas.Say(ex); }
            finally { _loading = false; if (!_gone) Tell(null); }
        }

        // the list's own object stays (a like made here shows there too), with the fresh numbers
        private static Tweet Merge(Tweet shown, Tweet fresh)
        {
            shown.Replies = fresh.Replies; shown.Reposts = fresh.Reposts; shown.Likes = fresh.Likes;
            if (fresh.Views > 0) shown.Views = fresh.Views;
            if (fresh.Liked != shown.Liked) { shown.SetLiked(fresh.Liked); shown.Likes = fresh.Likes; }
            if (fresh.Reposted != shown.Reposted) { shown.SetReposted(fresh.Reposted); shown.Reposts = fresh.Reposts; }
            if (fresh.VideoUrl != null) shown.VideoUrl = fresh.VideoUrl;
            if (fresh.Poll != null && !(shown.Poll != null && (shown.Poll.Voting || shown.Poll.Mine > 0 && fresh.Poll.Mine == 0))) shown.Poll = fresh.Poll;   // a vote made while this was asked stays
            if (!string.IsNullOrEmpty(fresh.AuthorId)) shown.AuthorId = fresh.AuthorId;
            return shown;
        }

        private void PlayVideo(Tweet t)
        {
            Uri u;
            if (t == null || string.IsNullOrEmpty(t.VideoUrl) || !Uri.TryCreate(t.VideoUrl, UriKind.Absolute, out u)) return;
            Video.Source = u;
            Video.Visibility = Visibility.Visible;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _gone = true;
            XApi.Changed -= Sift;
            Video.Stop();
            Video.Source = null;   // the video and its memory go with the page
        }

        /// <summary>Writes a reply to the post shown.</summary>
        public void Write() { Reply_Click(null, null); }

        private async void Reply_Click(object sender, RoutedEventArgs e)
        {
            if (_post == null) return;
            if (await Compose.ShowAsync(_post, s => Status.Text = s) && !_gone)
            {
                _post.Replies++;
                await LoadAsync(_post);
            }
        }

        private async void Browser_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(ShowsId)) return;
            await Rocka.Links.OpenAsync(new Uri(_post != null ? "https://x.com/" + _post.Handle + "/status/" + _post.Id : "https://x.com/i/status/" + ShowsId), false);   // our browser, not the old Edge
        }
    }
}

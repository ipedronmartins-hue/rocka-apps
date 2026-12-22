using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    // A post on its own: shown at once with what the list knew, then with its comments as a tree laid flat (each level has its line).
    public sealed partial class PostPage : Page
    {
        private readonly ObservableCollection<RComment> _comments = new ObservableCollection<RComment>();
        private RPost _post;
        private RComment _replyTo;

        public string ShowsId { get; private set; }

        public PostPage()
        {
            this.InitializeComponent();
            List.ItemsSource = _comments;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            PostView.Say = s => Status.Text = s ?? string.Empty;
            if (e.NavigationMode == NavigationMode.Back && _post != null) return;
            RPost given = e.Parameter as RPost;
            string id = given != null ? given.Id : e.Parameter as string;
            if (string.IsNullOrEmpty(id)) { Status.Text = "Publicação não encontrada."; return; }
            ShowsId = id;
            if (given != null) Show(given);
            Busy.Visibility = Visibility.Visible;
            try
            {
                Tuple<RPost, List<RComment>> got = await RApi.PostAsync(id);
                if (got.Item1 != null && given == null) Show(got.Item1);
                else if (got.Item1 != null) { _post.Comments = got.Item1.Comments; if (string.IsNullOrEmpty(_post.SelfText)) { _post.SelfText = got.Item1.SelfText; ShowBody(); } }
                _comments.Clear();
                foreach (RComment c in got.Item2.Take(400)) _comments.Add(c);   // the 1 GB phone: a long thread is cut, "mais" rows open the rest
                if (_comments.Count == 0) Status.Text = "Ainda sem comentários. Sê o primeiro.";
            }
            catch (Exception ex) { PostView.Failed(ex); }
            Busy.Visibility = Visibility.Collapsed;
        }

        private void Show(RPost p)
        {
            _post = p;
            Head.DataContext = p;
            ShowBody();
            if (!string.IsNullOrEmpty(p.VideoHls) || !string.IsNullOrEmpty(p.VideoMp4)) PlayAsync(p);
            else if (p.Gallery.Count > 1)
            {
                Gallery.ItemsSource = p.Gallery.Select(u => new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri(u)) { DecodePixelWidth = 720 }).ToList();
                Gallery.Visibility = Visibility.Visible;
            }
        }

        // the whole text, one paragraph per block (a very tall single text is cut on the phone)
        private void ShowBody()
        {
            Body.Children.Clear();
            if (_post == null || string.IsNullOrEmpty(_post.SelfText)) return;
            foreach (string block in _post.SelfText.Replace("\r", string.Empty).Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
                Body.Children.Add(new TextBlock { Text = block.Trim(), FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI"), FontSize = 15, LineHeight = 21, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(0, 0, 0, 10) });
        }

        // a Reddit video plays with its sound through the streaming address; the plain mp4 (no sound) if that fails
        private async void PlayAsync(RPost p)
        {
            Video.Visibility = Visibility.Visible;
            try
            {
                if (!string.IsNullOrEmpty(p.VideoHls))
                {
                    var made = await Windows.Media.Streaming.Adaptive.AdaptiveMediaSource.CreateFromUriAsync(new Uri(p.VideoHls));
                    if (made.Status == Windows.Media.Streaming.Adaptive.AdaptiveMediaSourceCreationStatus.Success) { Video.SetMediaStreamSource(made.MediaSource); return; }
                    RApi.Log("vídeo: streaming " + made.Status);
                }
            }
            catch (Exception ex) { RApi.Log("vídeo: " + ex.HResult.ToString("X")); }
            if (!string.IsNullOrEmpty(p.VideoMp4)) { Video.Source = new Uri(p.VideoMp4); Status.Text = "Este vídeo toca sem som neste telemóvel."; }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            if (e.NavigationMode == NavigationMode.Back) { Video.Stop(); Video.Source = null; }
        }

        private static RComment Of(object sender) { return (sender as FrameworkElement)?.DataContext as RComment; }

        private async void Vote(RComment c, int dir)
        {
            if (c == null) return;
            int before = c.Likes, to = c.Likes == dir ? 0 : dir;
            c.SetVote(to);
            try { await RApi.VoteAsync(c.Name, to); }
            catch (Exception ex) { c.SetVote(before); PostView.Failed(ex); }
        }

        private void CUp_Click(object sender, RoutedEventArgs e) { Vote(Of(sender), 1); }
        private void CDown_Click(object sender, RoutedEventArgs e) { Vote(Of(sender), -1); }

        private void ReplyTo_Click(object sender, RoutedEventArgs e)
        {
            _replyTo = Of(sender);
            if (_replyTo == null) return;
            ReplyingTo.Text = "a responder a " + _replyTo.Author + "  ✕";
            ReplyingTo.Visibility = Visibility.Visible;
            Input.Focus(FocusState.Programmatic);
        }

        private void ReplyingTo_Tapped(object sender, TappedRoutedEventArgs e) { _replyTo = null; ReplyingTo.Visibility = Visibility.Collapsed; }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = Input.Text.Trim();
            if (text.Length == 0 || _post == null) return;
            Send.IsEnabled = false;
            try
            {
                RComment parent = _replyTo;
                RComment mine = await RApi.ReplyAsync(parent != null ? parent.Name : _post.Name, text, parent != null ? parent.Depth : -1);
                // in its place: under the comment answered (after its own replies), or at the top for the post
                int at = 0;
                if (parent != null)
                {
                    at = _comments.IndexOf(parent) + 1;
                    while (at < _comments.Count && _comments[at].Depth > parent.Depth) at++;
                }
                _comments.Insert(at, mine);
                Input.Text = string.Empty;
                _replyTo = null; ReplyingTo.Visibility = Visibility.Collapsed;
                Input.IsEnabled = false; Input.IsEnabled = true;   // the keyboard goes down
                Status.Text = "Comentário publicado.";
            }
            catch (Exception ex) { PostView.Failed(ex); }
            Send.IsEnabled = true;
        }

        // "mais N respostas": fetched and put in its place; a "continue the thread" opens the post in the browser
        private async void More_Tapped(object sender, TappedRoutedEventArgs e)
        {
            RComment more = Of(sender);
            if (more == null || _post == null) return;
            if (more.MoreIds.Count == 0 || more.MoreIds.Contains("_")) { await Rocka.Links.OpenAsync(new Uri(_post.Permalink), false); return; }
            Busy.Visibility = Visibility.Visible;
            try
            {
                List<RComment> got = await RApi.MoreAsync(_post.Name, more, _post.Author);
                int at = _comments.IndexOf(more);
                if (at >= 0) { _comments.RemoveAt(at); foreach (RComment c in got) _comments.Insert(at++, c); }
            }
            catch (Exception ex) { PostView.Failed(ex); }
            Busy.Visibility = Visibility.Collapsed;
        }
    }
}

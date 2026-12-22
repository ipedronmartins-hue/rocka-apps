using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Reddit
{
    // One post, the same in every list. Votes show at once and are taken back if Reddit refuses; the same arrow again takes the vote away.
    public sealed partial class PostView : UserControl
    {
        public static Action<string> Say = s => { };

        public PostView() { this.InitializeComponent(); }

        private RPost Post { get { return DataContext as RPost; } }
        private static Frame Root { get { return Window.Current.Content as Frame; } }

        public static void Failed(Exception ex)
        {
            RedditException r = ex as RedditException;
            if (r != null && r.NeedsLogin) { App.SessionEnded(ex, Say); return; }
            Say(Rocka.Falhas.Say(ex));
        }

        public static async Task VoteAsync(RPost p, int dir)
        {
            if (p == null) return;
            int before = p.Likes;
            int to = p.Likes == dir ? 0 : dir;
            p.SetVote(to);
            try { await RApi.VoteAsync(p.Name, to); }
            catch (Exception ex) { p.SetVote(before); Failed(ex); }
        }

        private async void Up_Click(object sender, RoutedEventArgs e) { await VoteAsync(Post, 1); }
        private async void Down_Click(object sender, RoutedEventArgs e) { await VoteAsync(Post, -1); }

        private void Open_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (Post != null && !(Root.Content is PostPage && ((PostPage)Root.Content).ShowsId == Post.Id)) Root.Navigate(typeof(PostPage), Post);
        }

        private void Sub_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (Post != null && !(Root.Content is SubPage && ((SubPage)Root.Content).ShowsSub == Post.Sub)) Root.Navigate(typeof(SubPage), new SubArgs { Sub = Post.Sub });
        }

        private async void Link_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Uri u;
            if (Post != null && Uri.TryCreate(Post.Url, UriKind.Absolute, out u)) await Rocka.Links.OpenAsync(u);
        }

        private void ShareButton_Click(object sender, RoutedEventArgs e)
        {
            if (Post == null) return;
            Rocka.Share.Menu(sender as FrameworkElement, Post.Title, Post.Permalink, Say);
        }

        // one touch on the picture opens the post (video and gallery play there); two touches upvote it
        private int _tap;

        private async void Photo_Tapped(object sender, TappedRoutedEventArgs e)
        {
            int serial = ++_tap;
            await Task.Delay(260);
            if (serial == _tap) Open_Tapped(sender, e);
        }

        private async void Photo_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            _tap++;
            if (Post != null && Post.Likes != 1) await VoteAsync(Post, 1);
        }
    }
}

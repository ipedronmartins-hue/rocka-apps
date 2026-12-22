using System;
using System.Text.RegularExpressions;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    // Replies to the owner's posts and comments, mentions and private messages. A reply opens its post here.
    public sealed partial class InboxPage : Page
    {
        public InboxPage() { this.InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            Busy.Visibility = Visibility.Visible;
            Status.Text = string.Empty;
            try
            {
                var list = await RApi.InboxAsync();
                List.ItemsSource = list;
                if (list.Count == 0) Status.Text = "Caixa vazia.";
            }
            catch (Exception ex) { PostView.Say = s => Status.Text = s; PostView.Failed(ex); }
            Busy.Visibility = Visibility.Collapsed;
        }

        private async void ReadAll_Click(object sender, RoutedEventArgs e)
        {
            try { await RApi.ReadAllAsync(); System.Threading.Tasks.Task told = new Rocka.Resumo { App = "reddit", Title = "Reddit", Count = 0 }.WriteAsync(); Status.Text = "Tudo marcado como lido."; }
            catch (Exception ex) { Status.Text = Rocka.Falhas.Say(ex); }
        }

        private void List_ItemClick(object sender, ItemClickEventArgs e)
        {
            RMsg m = e.ClickedItem as RMsg;
            if (m == null || m.Context == null) return;
            // "/r/sub/comments/<id>/title/<comment>/?context=3": the post's id is what opens it here
            Match id = Regex.Match(m.Context, @"/comments/([a-z0-9]+)/");
            if (id.Success) Frame.Navigate(typeof(PostPage), id.Groups[1].Value);
        }
    }
}

using System;
using System.Collections.ObjectModel;
using Insta10.ProtocolProbe.Feed;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Insta
{
    public sealed partial class CommentsPage : Page
    {
        public static InstagramFeedItem Current;

        private readonly ObservableCollection<InstagramComment> _items = new ObservableCollection<InstagramComment>();

        public CommentsPage()
        {
            this.InitializeComponent();
            List.ItemsSource = _items;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _items.Clear();
            if (Current == null) return;
            StatusText.Text = "A carregar...";
            try
            {
                InstagramCommentsPage page = await Core.Client.GetMediaCommentsAsync(Current.Id);
                if (!page.IsSuccess)
                {
                    StatusText.Text = "Não foi possível carregar os comentários (HTTP " + page.StatusCode + ")" + (string.IsNullOrWhiteSpace(page.Message) ? string.Empty : ": " + page.Message);
                    return;
                }
                foreach (InstagramComment c in page.Comments) _items.Add(c);
                StatusText.Text = _items.Count == 0 ? "Ainda não há comentários." : string.Empty;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Erro: " + ex.GetBaseException().Message;
            }
        }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = (Input.Text ?? string.Empty).Trim();
            if (text.Length == 0 || Current == null) return;
            SendButton.IsEnabled = false;
            try
            {
                InstagramActionResult r = await Core.Client.PostMediaCommentAsync(Current.Id, text);
                if (r.IsSuccess)
                {
                    Input.Text = string.Empty;
                    if (r.Comment != null) _items.Insert(0, r.Comment);
                    Current.AddCommentLocally();
                    StatusText.Text = string.Empty;
                }
                else
                {
                    StatusText.Text = "Não foi possível publicar (HTTP " + r.StatusCode + ")" + (string.IsNullOrWhiteSpace(r.Message) ? string.Empty : ": " + r.Message);
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Erro: " + ex.GetBaseException().Message;
            }
            SendButton.IsEnabled = true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    // Um comentario inteiro e as respostas que tem. Tocar numa resposta abre-a da mesma forma (e as respostas dela).
    public sealed partial class CommentPage : Page
    {
        // comentarios abertos, por identificador: voltar atras reabre o comentario certo
        private static readonly Dictionary<string, Post> Known = new Dictionary<string, Post>();

        public static void Open(Frame frame, Post comment)
        {
            Known[comment.Id] = comment;
            frame.Navigate(typeof(CommentPage), comment.Id);
        }

        private Post _comment;

        public CommentPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            string id = e.Parameter as string;
            Known.TryGetValue(id ?? string.Empty, out _comment);
            if (_comment == null) { StatusText.Text = "Nada para mostrar."; return; }

            AuthorText.Text = _comment.Author;
            MetaText.Text = RedditData.Age(_comment.Updated);
            Ui.Paragraphs(BodyPanel, _comment.Text, 15, 21);

            if (string.IsNullOrEmpty(_comment.CommentsUrl)) { RepliesHeader.Visibility = Visibility.Collapsed; return; }
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;
            StatusText.Text = "a ler as respostas...";
            string error = null;
            List<Post> replies = null;
            try
            {
                List<Post> thread = await RedditData.LoadThreadAsync(_comment.CommentsUrl);
                // o primeiro e o proprio comentario; o resto sao as respostas a ele
                replies = thread.Where(p => p.Id != _comment.Id).ToList();
            }
            catch (RedditException ex) { error = ex.Message; }
            catch (Exception ex) { error = Rocka.Falhas.Say(ex).TrimEnd('.'); }
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;

            if (error != null) { StatusText.Text = "Não consegui ler as respostas: " + error + "."; return; }
            ReplyList.ItemsSource = replies;
            RepliesHeader.Text = replies.Count == 0 ? "respostas" : "respostas (" + replies.Count + ")";
            StatusText.Text = replies.Count == 0 ? "Este comentário ainda não tem respostas." : string.Empty;
            StatusText.Visibility = replies.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Reply_Click(object sender, ItemClickEventArgs e)
        {
            Post reply = e.ClickedItem as Post;
            if (reply == null) return;
            Open(Frame, reply);
        }

        private async void OpenSite_Click(object sender, RoutedEventArgs e)
        {
            Uri u;
            if (_comment == null || !Uri.TryCreate(_comment.CommentsUrl, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) return;
            try { await Rocka.Links.OpenAsync(u); }
            catch (Exception) { }
        }
    }
}

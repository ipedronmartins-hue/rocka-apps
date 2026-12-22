using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    // Modo de leitura: abre o artigo de uma ligacao so com o texto, sem anuncios nem menus.
    public sealed partial class ReaderPage : Page
    {
        public static string Url;

        private Uri _uri;

        public ReaderPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            Uri u;
            if (string.IsNullOrEmpty(Url) || !Uri.TryCreate(Url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https"))
            {
                StatusText.Text = "Ligação inválida.";
                return;
            }
            _uri = u;
            HostText.Text = u.Host.ToUpperInvariant();
            TitleText.Text = "a ler...";
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;

            string error = null;
            RedditData.Article article = null;
            try { article = await RedditData.ReadArticleAsync(Url); }
            catch (RedditException ex) { error = ex.Message; }
            catch (Exception ex) { error = Rocka.Falhas.Say(ex).TrimEnd('.'); }
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;

            if (error != null)
            {
                TitleText.Text = u.Host;
                StatusText.Text = "Não consegui ler: " + error + ".";
                return;
            }
            TitleText.Text = article.Title;
            ArticleList.ItemsSource = article.Paragraphs;
        }

        private async void OpenSite_Click(object sender, RoutedEventArgs e)
        {
            if (_uri == null) return;
            try { await Rocka.Links.OpenAsync(_uri); }
            catch (Exception) { }
        }
    }
}

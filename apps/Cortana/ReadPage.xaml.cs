using System;
using System.Collections.Generic;
using Navegador;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Cortana
{
    // reading a story inside the app: the headline and the summary at once, the whole article when it arrives
    public sealed partial class ReadPage : Page
    {
        private Headline _headline;
        private Article _article;

        public ReadPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            List<Headline> one = Data.Unpack(e.Parameter as string);
            if (one.Count == 0) { Status.Text = L.T("Esta notícia já não está disponível.", "This story is no longer available."); return; }
            _headline = one[0];
            DataTransferManager.GetForCurrentView().DataRequested += OnShare;
            Paint();
            Status.Text = "a carregar o artigo...";
            string link = _headline.Link;
            try
            {
                Article a = await Reader.LoadAsync(link);
                if (a == null) { Status.Text = L.T("Não consegui separar o texto desta página. Podes abri-la no navegador.", "I couldn't pull the text out of this page. You can open it in the browser."); return; }
                _article = a;
                Status.Text = string.Empty;
                Paint();
            }
            catch (Exception ex) { Status.Text = L.F("Não consegui carregar o artigo ({0}). Podes abri-lo no navegador.", "I couldn't load the article ({0}). You can open it in the browser.", ex.GetType().Name); }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            DataTransferManager.GetForCurrentView().DataRequested -= OnShare;
        }

        private void Paint()
        {
            Sheet.Background = ArticleView.Background;
            Status.Foreground = ArticleView.Muted;
            if (_article != null) ArticleView.Build(Body, _article);
            else ArticleView.BuildPlain(Body, _headline.Source, _headline.Title, _headline.Summary, _headline.Thumb);
        }

        private void Smaller_Click(object sender, RoutedEventArgs e) { ArticleView.Size -= 2; Paint(); }
        private void Bigger_Click(object sender, RoutedEventArgs e) { ArticleView.Size += 2; Paint(); }
        private void Theme_Click(object sender, RoutedEventArgs e) { ArticleView.Theme += 1; Paint(); }
        private void Share_Click(object sender, RoutedEventArgs e) { if (_headline != null) DataTransferManager.ShowShareUI(); }

        private async void Browser_Click(object sender, RoutedEventArgs e)
        {
            Uri u;
            if (_headline != null && Uri.TryCreate(_headline.Link, UriKind.Absolute, out u)) await Web.OpenAsync(u);
        }

        private void OnShare(DataTransferManager sender, DataRequestedEventArgs args)
        {
            Uri u;
            if (_headline == null || !Uri.TryCreate(_headline.Link, UriKind.Absolute, out u)) { args.Request.FailWithDisplayText(L.T("Nada para partilhar.", "Nothing to share.")); return; }
            args.Request.Data.Properties.Title = _headline.Title;
            args.Request.Data.SetWebLink(u);
        }
    }
}

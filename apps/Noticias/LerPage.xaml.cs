using System;
using System.Collections.Generic;
using Navegador;
using Rocka;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace Noticias
{
    /// <summary>
    /// A story read inside the app, without a browser: what the feed said at once, and the whole text when it arrives, with the reader and
    /// the look of the Aura and the Metro (Reader, ArticleView). Under it, the next story of the same list.
    /// </summary>
    public sealed partial class LerPage : Page
    {
        // the list it was opened from; not a parameter, which would have to be text
        private static List<Noticia> _list = new List<Noticia>();
        private static int _at;

        private Article _article;
        private int _turn;   // a slow answer of the story before does not write over this one

        public LerPage()
        {
            this.InitializeComponent();
        }

        public static void Open(Frame frame, List<Noticia> list, int at)
        {
            if (list == null || at < 0 || at >= list.Count) return;
            _list = list;
            _at = at;
            frame.Navigate(typeof(LerPage));
        }

        private Noticia Story { get { return _at >= 0 && _at < _list.Count ? _list[_at] : null; } }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            DataTransferManager.GetForCurrentView().DataRequested += OnShare;
            Read();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _turn++;
            DataTransferManager.GetForCurrentView().DataRequested -= OnShare;
        }

        private async void Read()
        {
            Noticia n = Story;
            if (n == null) return;
            int turn = ++_turn;
            _article = null;
            OutButton.Visibility = Visibility.Collapsed;
            Busy.Visibility = Visibility.Visible;
            Status.Text = "a carregar o texto…";
            Paint();
            Scroll.ChangeView(null, 0, null, true);
            string said;
            try
            {
                Article a = await Reader.LoadAsync(n.Link);
                if (turn != _turn) return;
                // the headline that was touched stays: the page's own may come cut or with the paper's name
                if (a != null && n.Title.Length > 0) a.Title = n.Title;
                if (a != null && n.Source.Length > 0) a.Site = n.Source;
                _article = a;
                said = a != null ? string.Empty : "Esta página não deixa ler o texto aqui (pode ser só para assinantes, um vídeo ou um podcast).";
            }
            catch (Exception ex)
            {
                if (turn != _turn) return;
                said = "Não consegui carregar o texto: " + Falhas.Say(ex);
            }
            Busy.Visibility = Visibility.Collapsed;
            Status.Text = said;
            OutButton.Visibility = _article == null ? Visibility.Visible : Visibility.Collapsed;
            if (_article != null) Paint();
        }

        private void Paint()
        {
            Noticia n = Story;
            if (n == null) return;
            Sheet.Background = ArticleView.Background;
            Status.Foreground = NextHead.Foreground = ArticleView.Muted;
            Brush ink = ArticleView.Ink;
            NextTitle.Foreground = ink;
            if (_article != null) ArticleView.Build(Body, _article);
            else ArticleView.BuildPlain(Body, n.Source, n.Title, n.Summary, n.Thumb);
            bool more = _at + 1 < _list.Count;
            NextButton.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
            if (more) NextTitle.Text = _list[_at + 1].Title;
        }

        private void Next_Click(object sender, RoutedEventArgs e) { if (_at + 1 < _list.Count) { _at++; Read(); } }
        private void Smaller_Click(object sender, RoutedEventArgs e) { ArticleView.Size -= 2; Paint(); }
        private void Bigger_Click(object sender, RoutedEventArgs e) { ArticleView.Size += 2; Paint(); }
        private void Theme_Click(object sender, RoutedEventArgs e) { ArticleView.Theme += 1; Paint(); }
        private void Share_Click(object sender, RoutedEventArgs e) { if (Story != null) DataTransferManager.ShowShareUI(); }

        private async void Browser_Click(object sender, RoutedEventArgs e)
        {
            Noticia n = Story;
            if (n != null && !await Links.OpenAsync(n.Link)) Status.Text = "Não consegui abrir a ligação.";
        }

        private void OnShare(DataTransferManager sender, DataRequestedEventArgs args)
        {
            Noticia n = Story;
            Uri u;
            if (n == null || !Uri.TryCreate(n.Link, UriKind.Absolute, out u)) { args.Request.FailWithDisplayText("Nada para partilhar."); return; }
            args.Request.Data.Properties.Title = n.Title;
            args.Request.Data.SetWebLink(u);
        }
    }
}

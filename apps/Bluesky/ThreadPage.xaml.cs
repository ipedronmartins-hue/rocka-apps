using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Bluesky
{
    // A conversa de uma publicacao: o que veio antes, a publicacao e as respostas (com recuo).
    public sealed partial class ThreadPage : Page
    {
        private string _uri;
        private Post _main;

        public ThreadPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _uri = e.Parameter as string;
            Progress.Visibility = Visibility.Visible;
            StatusText.Text = "a ler a conversa...";
            string error = null;
            List<Post> posts = null;
            try { posts = await Bsky.ThreadAsync(_uri); }
            catch (Exception ex) { error = Rocka.Falhas.Say(ex); }
            Progress.Visibility = Visibility.Collapsed;

            if (error != null) { StatusText.Text = "Não consegui ler: " + error; return; }
            if (posts.Count == 0) { StatusText.Text = "Esta publicação já não está disponível."; return; }

            StatusText.Text = string.Empty;
            ThreadList.ItemsSource = posts;
            foreach (Post p in posts) if (p.Uri == _uri) _main = p;
            if (_main == null) _main = posts[0];
            if (!string.IsNullOrEmpty(_main.CardUri)) LinkButton.Visibility = Visibility.Visible;
            RefreshActionLabels();

            // a publicacao pedida fica a vista, com o que veio antes por cima
            ThreadList.UpdateLayout();
            ThreadList.ScrollIntoView(_main);
        }

        // so com conta: sem sessao, os botoes de escrever escondem-se
        private void RefreshActionLabels()
        {
            Visibility v = Bsky.LoggedIn ? Visibility.Visible : Visibility.Collapsed;
            LikeButton.Visibility = v;
            RepostButton.Visibility = v;
            ReplyButton.Visibility = v;
            if (_main == null) return;
            LikeButton.Label = string.IsNullOrEmpty(_main.LikeUri) ? "gostar" : "gostaste";
            RepostButton.Label = string.IsNullOrEmpty(_main.RepostUri) ? "repostar" : "repostaste";
        }

        private async void Like_Click(object sender, RoutedEventArgs e)
        {
            if (_main == null) return;
            string error = null;
            try { await Bsky.ToggleLikeAsync(_main); }
            catch (Exception ex) { error = Rocka.Falhas.Say(ex); }
            StatusText.Text = error == null ? string.Empty : "Não consegui: " + error;
            RefreshActionLabels();
        }

        private async void Repost_Click(object sender, RoutedEventArgs e)
        {
            if (_main == null) return;
            string error = null;
            try { await Bsky.ToggleRepostAsync(_main); }
            catch (Exception ex) { error = Rocka.Falhas.Say(ex); }
            StatusText.Text = error == null ? string.Empty : "Não consegui: " + error;
            RefreshActionLabels();
        }

        private void Reply_Click(object sender, RoutedEventArgs e)
        {
            if (_main == null) return;
            ComposePage.ReplyTarget = _main;
            Frame.Navigate(typeof(ComposePage));
        }

        private async void OpenSite_Click(object sender, RoutedEventArgs e)
        {
            if (_main == null) return;
            try { Uri u = WebUri(_main.WebUrl); if (u != null) await Rocka.Links.OpenAsync(u); }
            catch (Exception) { }
        }

        // so http/https: o endereco vem de dados remotos
        private static Uri WebUri(string s)
        {
            Uri u;
            if (string.IsNullOrEmpty(s) || !Uri.TryCreate(s, UriKind.Absolute, out u)) return null;
            return u.Scheme == "http" || u.Scheme == "https" ? u : null;
        }

        private async void OpenLink_Click(object sender, RoutedEventArgs e)
        {
            if (_main == null || string.IsNullOrEmpty(_main.CardUri)) return;
            try { Uri u = WebUri(_main.CardUri); if (u != null) await Rocka.Links.OpenAsync(u); }
            catch (Exception) { }
        }
    }
}

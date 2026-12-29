using System;
using System.Threading.Tasks;
using Rocka;
using Windows.System;
using Windows.System.Display;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Trinco
{
    // the video of the Short, in the place of the player (docs/pesquisa-resposta-video.md): nothing of YouTube is asked before the touch, and
    // the page it plays in lives only while it is seen here
    public sealed partial class MainPage
    {
        private VideoAgora _film; private WebView _web; private int _show, _at; private string _atOf; private DisplayRequest _lit;

        /// <summary>The window is open, with the player in it.</summary>
        private bool Watching { get { return _web != null; } }

        private void Film1(VideoAgora v)
        {
            if (_web != null) return;   // what is playing stays, whatever the Short says meanwhile
            if (_song != null && _song.Anda) v = null;   // music is playing: it has the place
            if (v != null && (v.Id == _closed || !Fontes.Opcao("video"))) v = null;
            bool had = _film != null; _film = v; Film.Visibility = v != null ? Visibility.Visible : Visibility.Collapsed; if (v != null) Player.Visibility = Visibility.Collapsed; if (had != (v != null)) _drawn = null; if (v == null) return;
            FilmName.Text = Fontes.Opcao("texto") && v.Titulo.Length > 0 ? v.Titulo : T("um vídeo no Loop", "a video in Loop"); FilmSay.Text = T("continuar a ver", "go on watching"); Named(FilmGo, FilmSay.Text + ". " + FilmName.Text);
        }
        private string _closed;   // the one put away by the person

        private int Second() { return _film != null && _atOf == _film.Id ? Math.Max(_at, _film.Segundo) : _film == null ? 0 : _film.Segundo; }

        private async void FilmGo_Click(object sender, RoutedEventArgs e)
        {
            if (sender != null && _slid || _film == null || _web != null) return;
            AppMemoryUsageLevel m = MemoryManager.AppMemoryUsageLevel; if (m == AppMemoryUsageLevel.High || m == AppMemoryUsageLevel.OverLimit) { App.Note("video: pouca memoria"); FilmOpen_Click(null, null); return; }
            string id = _film.Id; int show = ++_show; WebView w = _web = new WebView(WebViewExecutionMode.SeparateThread) { DefaultBackgroundColor = Windows.UI.Colors.Black };
            FilmBox.Height = Math.Round((Math.Min(Root.ActualWidth, 520) - 24) * 9 / 16); Flat(false); FilmBox.Child = w; FilmBox.Visibility = Visibility.Visible; FilmSay.Text = T("a abrir…", "opening…"); Room();
            Lit(true);   // from the touch on: a screen that goes off while it opens (or during an advert) would take it away
            // the player of this one video, and nothing else: no other page, no new window, no other app, no permission
            w.NavigationStarting += (s, a) => { if (show != _show) return; if (a.Uri == null || a.Uri.Scheme != "https" || a.Uri.Host != "www.youtube.com" || a.Uri.AbsolutePath != "/embed/" + id) { a.Cancel = true; App.Note("video: pagina recusada"); } };
            w.NewWindowRequested += (s, a) => a.Handled = true; w.UnsupportedUriSchemeIdentified += (s, a) => a.Handled = true; w.UnviewableContentIdentified += (s, a) => { }; w.PermissionRequested += (s, a) => a.PermissionRequest.Deny();
            bool failed = false; w.NavigationFailed += (s, a) => { if (show == _show) { failed = true; Lit(false); App.Note("video: " + a.WebErrorStatus); FilmSay.Text = T("Não abriu. Vê se há internet.", "It did not open. Is there internet?"); } };
            YouTubePlayer.Attach(w); YouTubePlayer.Open(w, id, "rocka.trinco", null, Second());
            DateTime began = DateTime.UtcNow;   // by the clock: a page that hangs makes each look long
            for (int i = 0; (DateTime.UtcNow - began).TotalSeconds < 45; i++)
            {
                await Task.Delay(1000); if (show != _show || failed) return;
                string st = await Soon(YouTubePlayer.StateAsync(w, id)); if (show != _show) return;
                if (st == "playing" || st == "ready" && i > 4) { FilmSay.Text = string.Empty; App.Note("video: " + st + " em " + (int)(DateTime.UtcNow - began).TotalSeconds + " s"); await FollowAsync(w, id, show); return; }
                if (st != null && st.StartsWith("error", StringComparison.Ordinal)) break;
            }
            App.Note("video: nao arrancou"); Lit(false); if (show == _show) FilmSay.Text = T("Aqui não arrancou. Abre-o no Loop.", "It did not start here. Open it in Loop.");
        }

        // where it goes, to go on from there in the Short; the screen is kept on only while it plays
        private async Task FollowAsync(WebView w, string id, int show)
        {
            DateTime known = DateTime.UtcNow;
            while (show == _show)
            {
                int? at = await Soon(YouTubePlayer.WhereAsync(w)); if (show != _show) return;
                if (at >= 0) { _at = at.Value; _atOf = id; } if (at != null) { known = DateTime.UtcNow; Lit(at >= 0); }
                else if ((DateTime.UtcNow - known).TotalSeconds > 60) Lit(false);   // the network fell, or the page hangs: the battery is not spent on it
                await Task.Delay(at == -1 ? 1000 : 3000);
            }
        }
        // the page answers from a thread of its own: one that hangs must not hold what waits for it
        private static async Task<R> Soon<R>(Task<R> ask) { return await Task.WhenAny(ask, Task.Delay(5000)) == ask ? await ask : default(R); }
        private void Lit(bool on)
        {
            if (on == (_lit != null)) return;
            try { if (on) { DisplayRequest d = new DisplayRequest(); d.RequestActive(); _lit = d; } else { DisplayRequest d = _lit; _lit = null; d.RequestRelease(); } } catch (Exception x) { App.Note("ecra aceso: " + x.GetType().Name); }
        }

        /// <summary>The player goes; the line stays, to go on later.</summary>
        private void StopFilm()
        {
            if (_web == null) return; WebView w = _web; _web = null; _show++; Lit(false);
            FilmBox.Child = null; FilmBox.Visibility = Visibility.Collapsed; FilmSay.Text = T("continuar a ver", "go on watching"); Room();
            var quiet = YouTubePlayer.PlayAsync(w, false);
            try { w.Stop(); w.NavigateToString("<html></html>"); } catch (Exception) { }   // out of the tree it could go on being heard
#if DEBUG
            var see = SeeGoneAsync(w);
#endif
        }
#if DEBUG
        private static async Task SeeGoneAsync(WebView w)
        {
            await Task.Delay(1500);
            try { App.Note("prova: depois de fechar: " + await w.InvokeScriptAsync("eval", new[] { "location.href.substr(0,30)+' videos '+document.querySelectorAll('video').length" })); } catch (Exception x) { App.Note("prova: depois de fechar: " + x.GetType().Name); }
        }
#endif
        private void FilmClose_Click(object sender, RoutedEventArgs e) { if (sender != null && _slid) return; StopFilm(); if (_film != null) _closed = _film.Id; Film1(null); var go = LookAsync(); }
        private void FilmOpen_Click(object sender, RoutedEventArgs e)
        {
            if (sender != null && _slid || _film == null) return; string link = "rocka-tubo:?v=" + _film.Id + "&t=" + Second(); StopFilm();
            Ask("video", () => Launcher.LaunchUriAsync(new Uri(link)).AsTask());
        }

        // the window is tall: the clock and the first notice are what still fits under it
        private void Room() { Extra.Visibility = _web != null ? Visibility.Collapsed : Visibility.Visible; _drawn = null; Draw(_last); }
    }
}

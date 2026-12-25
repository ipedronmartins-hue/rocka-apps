using System;
using Windows.System.Display;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Costa
{
    // The game itself is Game/index.html + game.js (WebGL). This page only hosts it: full screen, screen kept on,
    // the phone's back button pauses, and leaving the app pauses.
    public sealed partial class MainPage : Page
    {
        private readonly WebView _view;
        private readonly DisplayRequest _awake = new DisplayRequest();

        public MainPage()
        {
            this.InitializeComponent();
            // its own thread, so the page's layout work never steals frames from the game
            _view = new WebView(WebViewExecutionMode.SeparateThread);
            _view.NavigationFailed += (s, e) => Show(Rocka.Lingua.T("O jogo não abriu: ", "The game did not open: ") + e.WebErrorStatus);
            Root.Children.Insert(0, _view);
            _view.Navigate(new Uri("ms-appx-web:///Game/index.html"));

            try { _awake.RequestActive(); } catch (Exception) { }
            SystemNavigationManager.GetForCurrentView().BackRequested += OnBack;
            Application.Current.Suspending += (s, e) => Pause();
            Window.Current.VisibilityChanged += (s, e) => { if (!e.Visible) Pause(); };
        }

        private void Show(string text)
        {
            Status.Text = text;
            Status.Visibility = Visibility.Visible;
        }

        private async void Pause()
        {
            try { await _view.InvokeScriptAsync("eval", new[] { "window.gamePause && window.gamePause()" }); }
            catch (Exception) { }
        }

        // back pauses a running game; pressed again on the pause menu, it leaves the app as usual
        private async void OnBack(object sender, BackRequestedEventArgs e)
        {
            e.Handled = true;
            string was = string.Empty;
            try { was = await _view.InvokeScriptAsync("eval", new[] { "(function(){var s=window.costa?window.costa.state():'';if(s==='play')window.gamePause();return s;})()" }); }
            catch (Exception) { }
            if (was != "play") Application.Current.Exit();
        }
    }
}

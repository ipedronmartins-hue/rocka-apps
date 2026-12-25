using System;
using Windows.System.Display;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Marginal
{
    // The game itself is Game/index.html + game.js (canvas). This page only hosts it: full screen, screen kept on,
    // the phone's back button pauses or steps back through the game's menus, and leaving the app pauses.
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

        // the game answers "1" when it took the press (pause, back to its menu); at its menu the app closes as usual
        private async void OnBack(object sender, BackRequestedEventArgs e)
        {
            e.Handled = true;
            string took = "0";
            try { took = await _view.InvokeScriptAsync("eval", new[] { "(window.gameBack && window.gameBack()) ? '1' : '0'" }); }
            catch (Exception) { }
            if (took != "1") Application.Current.Exit();
        }
    }
}

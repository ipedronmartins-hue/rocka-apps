using System;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Background;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Mastodon
{
    public sealed partial class App : Application
    {
        public static string PendingTab;

        public App()
        {
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, () => Api.Load() ? typeof(MainPage) : typeof(LoginPage));
        }

        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            await Live.RunAsync(args.TaskInstance);
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Open(e.Arguments); }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            ToastNotificationActivatedEventArgs toast = args as ToastNotificationActivatedEventArgs;
            // from the Cortana: rocka-mastodon:?avisos=1 (straight to what is new) or ?post=<id>
            ProtocolActivatedEventArgs link = args as ProtocolActivatedEventArgs;
            string query = link != null ? link.Uri.Query ?? string.Empty : string.Empty;
            string post = query.StartsWith("?post=", StringComparison.Ordinal) ? query.Substring(6) : null;
            Open(toast != null ? toast.Argument : query.StartsWith("?avisos", StringComparison.Ordinal) ? "tab:notifs" : null);
            if (link != null && link.Uri.Host == "entrar") { LoginPage login = (Window.Current.Content as Frame)?.Content as LoginPage; if (login != null) login.Voltou(link.Uri); return; }   // from the server's page, in Metro
            ulong id;
            if (ulong.TryParse(post, out id) && Api.SignedIn && !((Window.Current.Content as Frame).Content is ComposePage))
            {
                ThreadPage.Open(Window.Current.Content as Frame, new Toot { Id = post });   // the page reads the rest
            }
        }

        private void Open(string arguments)
        {
            if (!string.IsNullOrEmpty(arguments) && arguments.StartsWith("tab:", StringComparison.Ordinal)) PendingTab = arguments.Substring(4);
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                root.ContentTransitions = new TransitionCollection { new NavigationThemeTransition() };
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            bool demo = Shots.Wrap(root);
            // over a post or a profile: back to the lists first (a text being written stays; the news wait for the way back)
            if (PendingTab != null && Api.SignedIn && root.Content != null && !(root.Content is ComposePage)) while (root.CanGoBack && !(root.Content is MainPage)) root.GoBack();
            if (root.Content == null) root.Navigate(Api.Load() || demo ? typeof(MainPage) : typeof(LoginPage));
            else (root.Content as MainPage)?.GoToPending();
            Window.Current.Activate();
            var register = Live.RegisterAsync();
            if (demo) (root.Content as MainPage)?.Tour();
        }

        // the phone's back button goes back one page; only on the first page it leaves the app
        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root != null && root.CanGoBack) { root.GoBack(); e.Handled = true; }
        }
    }
}

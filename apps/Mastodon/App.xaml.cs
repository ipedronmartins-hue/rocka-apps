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
            Open(toast != null ? toast.Argument : null);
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
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            bool demo = Shots.Wrap(root);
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

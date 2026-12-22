using System;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Background;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Bluesky
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        public static string PendingTab;

        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            await Live.RunAsync(args.TaskInstance);
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            ToastNotificationActivatedEventArgs toast = args as ToastNotificationActivatedEventArgs;
            if (toast != null && toast.Argument == "tab:notifs") PendingTab = "notifs";
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                root.ContentTransitions = new TransitionCollection { new NavigationThemeTransition() };
                Window.Current.Content = root;
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            else (root.Content as MainPage)?.GoToPending();
            Window.Current.Activate();
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                root.ContentTransitions = new TransitionCollection { new NavigationThemeTransition() };
                Window.Current.Content = root;
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            bool demo = Shots.Wrap(root);
            if (root.Content == null) root.Navigate(typeof(MainPage), e.Arguments);
            Window.Current.Activate();
            var register = Live.RegisterAsync();
            if (demo) Tour(root);
        }

        // the phone's back button goes back one page; only on the first page it leaves the app
        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root != null && root.CanGoBack)
            {
                root.GoBack();
                e.Handled = true;
            }
        }


        // development tour: discover tab, then the first post with its replies
        private async void Tour(Frame root)
        {
            try
            {
                MainPage page = root.Content as MainPage;
                await System.Threading.Tasks.Task.Delay(2500);
                page.SelectTab(1);
                await System.Threading.Tasks.Task.Delay(9000);
                await Shots.ShotAsync("01-descobrir");
                string uri = page.FirstDiscoverUri();
                if (uri != null)
                {
                    root.Navigate(typeof(ThreadPage), uri);
                    await System.Threading.Tasks.Task.Delay(8000);
                    await Shots.ShotAsync("02-conversa");
                }
            }
            catch (Exception ex)
            {
                await Windows.Storage.FileIO.AppendTextAsync(await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync("shots-error.txt", Windows.Storage.CreationCollisionOption.OpenIfExists), "tour: " + ex + " ");
            }
            await Shots.DoneAsync();
        }
    }
}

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
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            this.Suspending += async (s, e) => { var d = e.SuspendingOperation.GetDeferral(); try { await Bsky.SettleAsync(); } finally { d.Complete(); } };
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
            // from the Cortana: rocka-bluesky:?avisos=1 (what is new) or ?post=<its at:// address>
            ProtocolActivatedEventArgs link = args as ProtocolActivatedEventArgs;
            bool back = link != null && link.Uri.Scheme == Oauth.Scheme;   // from Bluesky's page, in Metro
            string query = link != null && !back ? link.Uri.Query ?? string.Empty : string.Empty, post = null;
            if (query.StartsWith("?avisos", StringComparison.Ordinal)) PendingTab = "notifs";
            else if (query.StartsWith("?post=", StringComparison.Ordinal)) post = Uri.UnescapeDataString(query.Substring(6));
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
            // over a post or a profile: back to the lists first (a text being written stays; the news wait for the way back)
            if (PendingTab != null && root.Content != null && !(root.Content is ComposePage)) while (root.CanGoBack && !(root.Content is MainPage)) root.GoBack();
            if (root.Content == null) root.Navigate(typeof(MainPage));
            else (root.Content as MainPage)?.GoToPending();
            if (back && !Bsky.LoggedIn)
            {
                if (!(root.Content is LoginPage)) root.Navigate(typeof(LoginPage));
                (root.Content as LoginPage)?.Voltou(link.Uri);
            }
            if (post != null && post.StartsWith("at://", StringComparison.Ordinal) && !(root.Content is ComposePage)) root.Navigate(typeof(ThreadPage), post);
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
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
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

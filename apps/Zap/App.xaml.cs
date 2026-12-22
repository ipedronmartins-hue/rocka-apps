using System;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Zap
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            WpCommon.AppCrash.Hook(this);
            this.Suspending += OnSuspending;
            this.Resuming += OnResuming;
            this.EnteredBackground += (s, e) => Notify.InForeground = false;
            this.LeavingBackground += (s, e) => Notify.InForeground = true;
        }

        // a conversation a toast asked for, opened once the list is up
        public static string PendingChat;

        // the 15-minute check for new messages, in this same process
        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            await Notify.RunAsync(args.TaskInstance);
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            ToastNotificationActivatedEventArgs toast = args as ToastNotificationActivatedEventArgs;
            Open(toast != null ? toast.Argument : null);
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Open(e.Arguments);
        }

        private void Open(string arguments)
        {
            Notify.InForeground = true;
            if (!string.IsNullOrEmpty(arguments) && arguments.StartsWith("chat:", StringComparison.Ordinal)) PendingChat = arguments.Substring(5);
            Task register = Notify.RegisterAsync();
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                root.ContentTransitions = new TransitionCollection { new NavigationThemeTransition { DefaultNavigationTransitionInfo = new ContinuumNavigationTransitionInfo() } };
                Window.Current.Content = root;
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            if (root.Content == null)
            {
                if (Demo.Requested())
                {
                    Demo.On = true;
                    Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().SetPreferredMinSize(new Windows.Foundation.Size(320, 500));
                    Windows.UI.ViewManagement.ApplicationView.PreferredLaunchWindowingMode = Windows.UI.ViewManagement.ApplicationViewWindowingMode.PreferredLaunchViewSize;
                    Windows.UI.ViewManagement.ApplicationView.PreferredLaunchViewSize = new Windows.Foundation.Size(360, 640);
                    // a 360 x 640 sandbox: the pages are laid out exactly as on the phone
                    Window.Current.Content = null;
                    Windows.UI.Xaml.Controls.Grid sandbox = new Windows.UI.Xaml.Controls.Grid
                    {
                        Width = 360, Height = 640,
                        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                        Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Black)
                    };
                    sandbox.Children.Add(root);
                    Window.Current.Content = sandbox;
                    root.Navigate(typeof(ChatsPage));
                    Window.Current.Activate();
                    Demo.RunTourAsync(root);
                    return;
                }
                root.Navigate(typeof(StartPage));
            }
            else if (PendingChat != null && AppCore.Client != null && AppCore.Client.IsPaired)
            {
                string jid = PendingChat;
                PendingChat = null;
                root.Navigate(typeof(ChatPage), jid);
            }
            Window.Current.Activate();
        }

        private async void OnSuspending(object sender, SuspendingEventArgs e)
        {
            SuspendingDeferral deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                Zap.Host.ZapClient client = AppCore.Client;
                if (client != null)
                {
                    await client.FlushAsync();
                    await client.DisconnectAsync();
                    TileService.UpdateNow(client);   // the tile keeps the state from when you left
                }
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("falha a suspender", ex);
            }
            finally
            {
                deferral.Complete();
            }
        }

        private void OnResuming(object sender, object e)
        {
            Zap.Host.ZapClient client = AppCore.Client;
            if (client != null && client.IsPaired)
            {
                Task ignore = client.ConnectAsync();
            }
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
    }
}

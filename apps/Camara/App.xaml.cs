using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Camara
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the camera is let go when the app leaves the screen: another app may want it
            EnteredBackground += async (o, e) =>
            {
                MainPage page = (Window.Current.Content as Frame)?.Content as MainPage;
                if (page == null) return;
                var wait = e.GetDeferral();
                try { await page.LeaveAsync(); } catch (Exception) { } finally { wait.Complete(); }
            };
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    if (root.CanGoBack) { root.GoBack(); a.Handled = true; }
                };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate();
        }
    }
}

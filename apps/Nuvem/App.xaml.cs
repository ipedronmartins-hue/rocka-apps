using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Nuvem
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the look every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Show(null); }

        protected override void OnActivated(IActivatedEventArgs args) { Show(null); Rocka.EntrarGoogle.Voltou(args, () => { MainPage page = (Window.Current.Content as Frame)?.Content as MainPage; if (page != null) { var go = page.RefreshAsync(); } }); }   // rocka-nuvem:, or back from Google's page

        // files another app shares: the window the system opens for it, with this app's page in it
        protected override void OnShareTargetActivated(ShareTargetActivatedEventArgs args) { Show(args.ShareOperation); }

        private void Show(Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation shared)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                // the window for sharing has a thread of its own: it must not take the place of the app's own frame
                if (shared == null) Rocka.Ui.Aparencia.Ligar(root);
                if (shared == null)
                    SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                    {
                        if (root.CanGoBack) { root.GoBack(); a.Handled = true; }
                    };
            }
            if (root.Content == null || shared != null) root.Navigate(typeof(MainPage), shared);
            Window.Current.Activate();
        }
    }
}

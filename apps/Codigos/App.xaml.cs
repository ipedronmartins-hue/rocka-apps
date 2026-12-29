using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Codigos
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the look every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            this.Suspending += async (s, e) =>
            {
                // the camera is let go before the app sleeps
                var wait = e.SuspendingOperation.GetDeferral();
                try { LerPage page = (Window.Current.Content as Frame)?.Content as LerPage; if (page != null) await System.Threading.Tasks.Task.WhenAny(page.LeaveAsync(), System.Threading.Tasks.Task.Delay(3000)); } catch (Exception) { } finally { wait.Complete(); }
            };
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Show(null); }

        // rocka-codigos:, or a site's "add to my app" (otpauth:)
        protected override void OnActivated(IActivatedEventArgs args)
        {
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            Show(p != null && p.Uri != null && p.Uri.Scheme == "otpauth" ? p.Uri.OriginalString : null);
        }

        protected override void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            base.OnBackgroundActivated(args);
            Rocka.Copia.Serve(args, MinhaCopia.Make);   // the backup, asked by Aura
        }

        private void Show(string account)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
#if !DEBUG
                // neither the pictures of the screen nor the list of open apps show the codes
                try { Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = false; } catch (Exception) { }
#endif
                Rocka.Ui.Aparencia.Ligar(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    MainPage page = root.Content as MainPage; LerPage camera = root.Content as LerPage;
                    if (camera != null) { a.Handled = true; camera.Back(); }
                    else if (page != null && page.Back()) a.Handled = true;
                };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate();
            if (account != null)
            {
                LerPage camera = root.Content as LerPage; if (camera != null) camera.Back();
                MainPage page = root.Content as MainPage; if (page != null) page.Chegou(account);
            }
        }
    }
}

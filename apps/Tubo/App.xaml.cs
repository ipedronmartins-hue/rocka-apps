using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Tubo
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            // rocka-tubo:?v=<video id>, from a YouTube link in another app
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            Frame root = Show();
            if (Rocka.EntrarGoogle.Voltou(args)) { Window.Current.Activate(); return; }   // from Google's page
            if (p != null)
            {
                string id = null;
                foreach (string part in (p.Uri.Query ?? string.Empty).TrimStart('?').Split('&'))
                    if (part.StartsWith("v=", StringComparison.Ordinal)) id = Uri.UnescapeDataString(part.Substring(2));
                if (!string.IsNullOrEmpty(id)) root.Navigate(typeof(PlayerPage), id);
                // rocka-tubo:?procurar=<words>, from the Cortana
                foreach (string part in (p.Uri.Query ?? string.Empty).TrimStart('?').Split('&'))
                    if (part.StartsWith("procurar=", StringComparison.Ordinal))
                    {
                        if (!(root.Content is MainPage)) root.Navigate(typeof(MainPage));
                        (root.Content as MainPage)?.Find(Uri.UnescapeDataString(part.Substring(9).Replace('+', ' ')));
                    }
                // the ecosystem's step "Conta Google no YouTube": straight to signing in (it asks before anything is done)
                if (Rocka.Pedido.Ler(p)["fazer"] == "google")
                {
                    MainPage main = root.Content as MainPage;
                    if (main != null) main.StartSignIn();
                }
            }
            Window.Current.Activate();
        }

        private Frame Show()
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame { CacheSize = 4 };
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    if (root.CanGoBack) { root.GoBack(); a.Handled = true; }
                };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            return root;
        }

        protected override void OnBackgroundActivated(Windows.ApplicationModel.Activation.BackgroundActivatedEventArgs args)
        {
            base.OnBackgroundActivated(args);
            Rocka.Copia.Serve(args, MinhaCopia.Make);   // the backup, asked by the Cortana
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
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

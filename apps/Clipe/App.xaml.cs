using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Clipe
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Suspending += (s, e) => ((Window.Current.Content as Frame)?.Content as MainPage)?.Suspending();
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            // rocka-clipe:?video or rocka-clipe:?foto — opens on that tab
            OnLaunched(null);
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            MainPage main = (Window.Current.Content as Frame)?.Content as MainPage;
            if (p != null && main != null) main.Open(Query(p.Uri).ContainsKey("video"));
        }

        // rocka-<app>:?a=b&c — what the Cortana (or another app) asks this app to open
        private static System.Collections.Generic.Dictionary<string, string> Query(Uri u)
        {
            var d = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (u.Query ?? string.Empty).TrimStart('?').Split('&'))
            {
                if (part.Length == 0) continue;
                int i = part.IndexOf('=');
                string k = i < 0 ? part : part.Substring(0, i), v = i < 0 ? string.Empty : Uri.UnescapeDataString(part.Substring(i + 1).Replace('+', ' '));
                d[k] = v;
            }
            return d;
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

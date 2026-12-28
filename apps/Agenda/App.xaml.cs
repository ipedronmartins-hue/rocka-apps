using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Agenda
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
            // rocka-agenda:?novo&titulo=...&quando=<unix seconds>: a new event, filled in, for the owner to confirm
            OnLaunched(null);
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            MainPage main = (Window.Current.Content as Frame)?.Content as MainPage;
            // back from Google's page, in Metro
            if (main != null && Rocka.EntrarGoogle.Voltou(args, () => { var go = main.GoOnAsync(); })) return;
            if (p == null || main == null) return;
            var q = Query(p.Uri);
            if (q.ContainsKey("google")) { main.ShowGoogle(); return; }   // rocka-agenda:?google: the page of Google's calendars
            if (!q.ContainsKey("novo")) return;
            string title; q.TryGetValue("titulo", out title);
            string when; long secs;
            DateTime? at = q.TryGetValue("quando", out when) && long.TryParse(when, out secs) && secs > 0 ? DateTimeOffset.FromUnixTimeSeconds(secs).LocalDateTime : (DateTime?)null;
            main.NewFrom(title, at);
        }

        // an invitation or a calendar (.ics), from the mail or the files: shown first, saved only when the owner says so
        protected override async void OnFileActivated(FileActivatedEventArgs args)
        {
            OnLaunched(null);
            MainPage main = (Window.Current.Content as Frame)?.Content as MainPage;
            Windows.Storage.StorageFile f = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.OfType<Windows.Storage.StorageFile>(args.Files));
            if (main != null && f != null) await main.OpenIcsAsync(f);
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

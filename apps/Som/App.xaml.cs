using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Som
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
            // in the background only the music goes on: the page (lists of pictures, YouTube's player) is let go so the system keeps the
            // app alive on a 1 GB phone, and it is made again when the app comes back
            EnteredBackground += (s, e) =>
            {
                if (Player.Current == null) return;
                Window.Current.Content = null;
                GC.Collect();
            };
            LeavingBackground += (s, e) =>
            {
                if (Window.Current.Content != null) return;
                Frame root = new Frame();
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                root.Navigate(typeof(MainPage));
            };
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            // rocka-som:?radio=<words> or rocka-som:?musica=<words>: that tab, already searched
            OnLaunched(null);
            if (Rocka.EntrarGoogle.Voltou(args, () => { MainPage page = (Window.Current.Content as Frame)?.Content as MainPage; if (page != null) { var go = page.ShowAccountAsync(); } })) return;   // from Google's page
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            Frame frame = Window.Current.Content as Frame;
            while (p != null && !string.IsNullOrEmpty(p.Uri.Query) && frame != null && frame.CanGoBack) frame.GoBack();   // the player may be over it
            MainPage main = frame?.Content as MainPage;
            if (p == null || main == null) return;
            var q = Query(p.Uri);
            string w;
            if (q.TryGetValue("podcast", out w)) main.AskPodcast(w);
            else if (q.TryGetValue("radio", out w)) main.Ask(true, w);
            else if (q.TryGetValue("musica", out w)) main.Ask(false, w);
#if DEBUG
            if (q.TryGetValue("teste", out w)) { if (w == "toca") main.PlayFirst(); else main.TestCommand(w); }
#endif
        }

        // songs opened from another app (the files, a message): they play now, in the order they came
        protected override async void OnFileActivated(FileActivatedEventArgs args)
        {
            OnLaunched(null);
            try
            {
                var list = new System.Collections.Generic.List<Track>();
                foreach (Windows.Storage.IStorageItem i in args.Files) { var f = i as Windows.Storage.StorageFile; if (f != null) list.Add(await Sources.TrackAsync(f)); }
                Frame frame = Window.Current.Content as Frame;
                while (frame != null && !(frame.Content is MainPage) && frame.CanGoBack) frame.GoBack();
                (frame?.Content as MainPage)?.LeaveTube();   // YouTube stops first, or both would sound
                if (list.Count > 0) await Player.PlayAsync(list, 0);
            }
            catch (Exception x) { Rocka.Falhas.Write("som", x, "file"); }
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
            if (Rocka.Copia.Serve(args, MinhaCopia.Make)) return;   // the backup, asked by the Cortana
            Comando.Serve(args);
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
                    Frame now = Window.Current.Content as Frame;   // made anew after the background
                    if (!a.Handled && now != null && now.CanGoBack) { now.GoBack(); a.Handled = true; }
                };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate();
        }
    }
}

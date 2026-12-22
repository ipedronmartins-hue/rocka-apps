using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Reddit
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Context = () => "último passo: " + Crumb.Last;
            Rocka.Falhas.Hook(this, () => RApi.SignedIn ? typeof(MainPage) : typeof(LoginPage));
        }

        // a package built for the owner may carry the session (session.txt, never in git): taken into the vault once, then unused
        private static string Fingerprint(string text)
        {
            var hash = Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm("SHA256")
                .HashData(Windows.Security.Cryptography.CryptographicBuffer.ConvertStringToBinary(text, Windows.Security.Cryptography.BinaryStringEncoding.Utf8));
            return Windows.Security.Cryptography.CryptographicBuffer.EncodeToHexString(hash);
        }

        private static void TakePackagedSession()
        {
            try
            {
                string path = System.IO.Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "session.txt");
                if (!System.IO.File.Exists(path)) return;
                string mark = Fingerprint(System.IO.File.ReadAllText(path));
                var settings = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
                if (settings["sessionTaken"] as string == mark) return;
                if (RApi.SignedIn) { settings["sessionTaken"] = mark; return; }
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(path), @"reddit_session[\s=:""]+([^\s;""]{20,})");
                if (m.Success) { RApi.SaveSession(m.Groups[1].Value); settings["sessionTaken"] = mark; RApi.Log("sessão do pacote guardada"); }
            }
            catch (Exception) { }
        }

        // rocka-reddit:?post=<id>, from the Social app: that post with its comments, over the feed
        // Reddit in the Share list of any app: the link or text goes into the "Publicar no Reddit" window, the title from what was
        // shared; nothing goes out without the touch on "publicar" (docs/ecossistema.md 2.3)
        protected override async void OnShareTargetActivated(ShareTargetActivatedEventArgs args)
        {
            var op = args.ShareOperation;
            TextBlock say = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(19, 40, 19, 0) };
            Window.Current.Content = new Grid { Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Black), Children = { say } };
            Window.Current.Activate();
            try
            {
                if (!RApi.SignedIn) { say.Text = "Abre o Reddit uma vez com a tua conta."; return; }
                string text = string.Empty, title = op.Data.Properties.Title ?? string.Empty;
                if (op.Data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.WebLink)) text = (await op.Data.GetWebLinkAsync()).ToString();
                else if (op.Data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) text = await op.Data.GetTextAsync();
                op.ReportStarted();
                string url = await Publish.ShowAsync(null, title, text);
                say.Text = url != null ? "Publicado no Reddit." : string.Empty;
                op.ReportCompleted();
            }
            catch (Exception ex) { say.Text = "Não publiquei: " + Rocka.Falhas.Say(ex); }
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            OnLaunched(null);
            ProtocolActivatedEventArgs link = args as ProtocolActivatedEventArgs;
            Frame root = Window.Current.Content as Frame;
            if (link == null || root == null || !RApi.SignedIn) return;
            foreach (string part in (link.Uri.Query ?? string.Empty).TrimStart('?').Split('&'))
                if (part.StartsWith("post=", StringComparison.Ordinal)) root.Navigate(typeof(PostPage), Uri.UnescapeDataString(part.Substring(5)));
        }

        protected override void OnBackgroundActivated(Windows.ApplicationModel.Activation.BackgroundActivatedEventArgs args)
        {
            base.OnBackgroundActivated(args);
            Rocka.Copia.Serve(args, MinhaCopia.Make);   // the backup, asked by the Cortana
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            TakePackagedSession();
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame { CacheSize = 4 };
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                root.NavigationFailed += (s, a) => { a.Handled = true; Crumb.Set("NavigationFailed: " + a.SourcePageType.Name); Rocka.Falhas.Report(a.Exception); };
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) => { if (root.CanGoBack) { root.GoBack(); a.Handled = true; } };
            }
            if (root.Content == null) root.Navigate(RApi.SignedIn ? typeof(MainPage) : typeof(LoginPage));
            Window.Current.Activate();
            CleanOld();
        }

        /// <summary>Signed in: the home page, with nothing behind.</summary>
        public static void ToHome()
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null || root.Content is MainPage) return;
            root.Navigate(typeof(MainPage));
            root.BackStack.Clear();
        }

        /// <summary>The session ended or was never there: the sign-in page, with nothing behind.</summary>
        public static void ToLogin()
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null || root.Content is LoginPage || root.Content is WebLoginPage) return;
            root.Navigate(typeof(LoginPage));
            root.BackStack.Clear();
        }

        private static bool _asking;

        /// <summary>A reading said the session may have ended: Reddit is asked. Refused, it is forgotten and the sign-in page comes; otherwise the
        /// page stays and says what went wrong.</summary>
        public static async void SessionEnded(Exception ex, Action<string> say)
        {
            if (_asking) return;
            _asking = true;
            try
            {
                await System.Threading.Tasks.Task.Delay(50);   // a page still opening cannot be left: the frame ignores it
                Exception now = await RApi.ConfirmAsync(string.Empty);
                if (!RApi.HasSession) ToLogin();
                else if (say != null) say(Rocka.Falhas.Say(now ?? ex));
            }
            catch (Exception bad) { Rocka.Falhas.Report(bad); }
            finally { _asking = false; }
        }

        // what the RSS version kept is of no use now
        private static async void CleanOld()
        {
            try
            {
                foreach (Windows.Storage.StorageFile f in await Windows.Storage.ApplicationData.Current.LocalFolder.GetFilesAsync())
                    if (f.Name.EndsWith(".rss", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("cache-", StringComparison.OrdinalIgnoreCase)) await f.DeleteAsync();
            }
            catch (Exception) { }
        }
    }
}

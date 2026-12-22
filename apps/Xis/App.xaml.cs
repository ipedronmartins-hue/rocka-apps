using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Xis
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, "ms-appx:///Assets/Hub.jpg");
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, () => XApi.SignedIn ? typeof(MainPage) : typeof(LoginPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Show(null);
            System.Threading.Tasks.Task register = XNotify.RegisterAsync();   // re-registered each start: survives updates
        }

        // the check every 15 minutes, in this same process
        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            if (Rocka.Copia.Serve(args, MinhaCopia.Make)) return;   // the backup, asked by the Cortana
            // a reply or like asked by the Cortana (app service "rocka.x"), or the alerts' own work
            if (args.TaskInstance.TriggerDetails is Windows.ApplicationModel.AppService.AppServiceTriggerDetails) { await XNotify.ServeAsync(args.TaskInstance); return; }
            await XNotify.RunAsync(args.TaskInstance);
        }

        // The X in the Share list of any app: a link or a text opens the "Publicar" window already filled in; nothing goes out without
        // the touch on "publicar" (docs/ecossistema.md 2.3: a shared thing never sends by itself)
        protected override async void OnShareTargetActivated(ShareTargetActivatedEventArgs args)
        {
            var op = args.ShareOperation;
            TextBlock say = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(19, 40, 19, 0) };
            Window.Current.Content = new Grid { Background = (Windows.UI.Xaml.Media.Brush)Resources["RkPage"], Children = { say } };
            Window.Current.Activate();
            try
            {
                TakePackagedSession();
                if (!XApi.SignedIn) { say.Text = "Abre o X uma vez com a tua conta."; return; }
                string text = string.Empty;
                if (op.Data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) text = await op.Data.GetTextAsync();
                if (op.Data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.WebLink))
                {
                    string link = (await op.Data.GetWebLinkAsync()).ToString();
                    if (!text.Contains(link)) text = (text.Length > 0 ? text + " " : string.Empty) + link;
                }
                if (text.Length > 280) text = text.Substring(0, 280);
                Windows.Storage.StorageFile photo = null;
                if (op.Data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
                    foreach (var item in await op.Data.GetStorageItemsAsync()) if (photo == null) photo = item as Windows.Storage.StorageFile;
                op.ReportStarted();
                bool sent = await Compose.ShowAsync(null, m => say.Text = m ?? string.Empty, text, null, photo);
                if (!sent && say.Text.Length > 0) return;   // X said no: the reason stays in sight, nothing was posted
                say.Text = sent ? "Publicado no X." : string.Empty;
                op.ReportCompleted();
            }
            catch (Exception ex) { say.Text = "Não publiquei: " + Rocka.Falhas.Say(ex); }
        }

        // rocka-x:?status=<id>, from an X link in another app
        protected override async void OnActivated(IActivatedEventArgs args)
        {
            // a toast touched: the notifications page here, or the messages in our browser
            ToastNotificationActivatedEventArgs toast = args as ToastNotificationActivatedEventArgs;
            if (toast != null)
            {
                bool alerts = toast.Argument == "notifications";
                if (alerts) StartPanel = MainPage.Alerts;
                Show(null);
                Frame f = Window.Current.Content as Frame;
                if (alerts && f != null && StartPanel >= 0 && XApi.SignedIn)   // the app was already open: the page itself has not taken it
                {
                    MainPage main = f.Content as MainPage;
                    if (main != null) { StartPanel = -1; main.ShowPanel(MainPage.Alerts); }
                    else if (f.CanGoBack) { while (f.BackStackDepth > 1) f.BackStack.RemoveAt(1); f.GoBack(); }
                }
                if (toast.Argument == "messages") await Rocka.Links.OpenAsync(new Uri("https://x.com/messages"), false);
                return;
            }
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            string id = null;
            if (p != null)
                foreach (string part in (p.Uri.Query ?? string.Empty).TrimStart('?').Split('&'))
                    if (part.StartsWith("status=", StringComparison.Ordinal)) id = Uri.UnescapeDataString(part.Substring(7));
            Show(id);
            // rocka-x:?abrir&user=<handle> (from the Cortana's people): that person's posts, as touching an author does
            string user = p != null ? Rocka.Pedido.Ler(p)["user"] : null;
            Frame frame = Window.Current.Content as Frame;
            if (!string.IsNullOrEmpty(user) && frame != null && XApi.SignedIn) frame.Navigate(typeof(SearchPage), "from:" + user);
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
                if (XApi.SignedIn) { settings["sessionTaken"] = mark; return; }
                string text = System.IO.File.ReadAllText(path);
                System.Text.RegularExpressions.Match a = System.Text.RegularExpressions.Regex.Match(text, @"auth_token[\s=:""]+([0-9a-fA-F]{20,})");
                System.Text.RegularExpressions.Match c = System.Text.RegularExpressions.Regex.Match(text, @"ct0[\s=:""]+([0-9a-fA-F]{20,})");
                if (a.Success && c.Success) { XApi.SaveSession(a.Groups[1].Value, c.Groups[1].Value); settings["sessionTaken"] = mark; XApi.Log("sessão do pacote guardada"); }
            }
            catch (Exception) { }
        }

        /// <summary>From the process start: the log says how long the first posts took.</summary>
        public static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

        // the system splash goes when the window activates; the same picture stays until the first page has drawn, then fades.
        // Closes by itself after 5 s whatever happens.
        private static void ExtendedSplash(Frame root)
        {
            try
            {
                Windows.Foundation.Rect b = Window.Current.Bounds;
                Grid g = new Grid { Width = b.Width, Height = b.Height, Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1B, 0xA1, 0xE2)) };
                g.Children.Add(new Image { Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/SplashExtended.png")), Width = b.Width, Stretch = Windows.UI.Xaml.Media.Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center });
                Windows.UI.Xaml.Controls.Primitives.Popup p = new Windows.UI.Xaml.Controls.Primitives.Popup { Child = g, IsOpen = true };
                bool done = false;
                Action fadeOut = () =>
                {
                    if (done) return;
                    done = true;
                    Windows.UI.Xaml.Media.Animation.DoubleAnimation fade = new Windows.UI.Xaml.Media.Animation.DoubleAnimation { From = 1, To = 0, Duration = TimeSpan.FromMilliseconds(260), BeginTime = TimeSpan.FromMilliseconds(60) };
                    Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, g);
                    Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Opacity");
                    Windows.UI.Xaml.Media.Animation.Storyboard sb = new Windows.UI.Xaml.Media.Animation.Storyboard();
                    sb.Children.Add(fade);
                    sb.Completed += (x, y) => p.IsOpen = false;
                    sb.Begin();
                };
                DispatcherTimer safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                safety.Tick += (s, e) => { safety.Stop(); fadeOut(); };
                safety.Start();
                root.NavigationFailed += (s, e) => fadeOut();
                root.Navigated += (s, e) =>
                {
                    FrameworkElement page = e.Content as FrameworkElement;
                    if (done || page == null) return;
                    RoutedEventHandler loaded = null;
                    loaded = (o, a) => { page.Loaded -= loaded; fadeOut(); };
                    page.Loaded += loaded;
                };
            }
            catch (Exception) { }
        }

        /// <summary>The page in sight may use the Back button first (the hub returns to its first panel); true when it did.</summary>
        public static Func<bool> BackHandler;
        /// <summary>The panel a toast asked for, until the main page takes it; -1 when none.</summary>
        public static int StartPanel = -1;

        private void Show(string statusId)
        {
#if DEBUG
            // on the PC, with no account: invented posts in a window with the phone's shape
            XApi.Fake = true;
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().SetPreferredMinSize(new Windows.Foundation.Size(320, 500));
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().TryResizeView(new Windows.Foundation.Size(360, 616));
#endif
            TakePackagedSession();
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame { CacheSize = 4 };
                Rocka.Ui.Turnstile.Attach(root, typeof(LoginPage), typeof(MediaPage));
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    if (BackHandler != null && BackHandler()) { a.Handled = true; return; }
                    if (root.CanGoBack) { root.GoBack(); a.Handled = true; }
                };
            }
            if (root.Content == null) { ExtendedSplash(root); root.Navigate(XApi.SignedIn ? typeof(MainPage) : typeof(LoginPage)); }
            if (statusId != null && XApi.SignedIn) root.Navigate(typeof(TweetPage), statusId);
            Window.Current.Activate();
        }

        /// <summary>The session ended (or was never there): back to signing in, with nothing behind.</summary>
        public static void ToLogin()
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null) return;
            root.Navigate(typeof(LoginPage));
            root.BackStack.Clear();
        }
    }
}

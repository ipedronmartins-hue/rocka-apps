using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Gram
{
    public sealed partial class App : Application
    {
        /// <summary>The one frame of the app: every page opens in it, also from inside the pivots.</summary>
        public static Frame Root;

        /// <summary>A page with something of its own to close first (a video, a search) answers true.</summary>
        public static Func<bool> BackHandler;

        /// <summary>The panel of the hub a tile or a toast asked for (MainPage.Chats), or -1.</summary>
        public static int StartTab = -1;

        /// <summary>Where the previous run was when it ended without saying why; null when it ended well.</summary>
        public static string LastCrumb;

        public App()
        {
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, "ms-appx:///Assets/Hub.jpg");
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, null, () => Start(null));
            // leaving the app: the cookies as they are now, for Gram Direct
            this.EnteredBackground += async (s, e) =>
            {
                FeedAhead.Clear();
                ReelAhead.Want(new Post[0], false);
                var d = e.GetDeferral();
                try { await SharedSession.ExportAsync(); } finally { d.Complete(); }
            };
            // an error in one page must not take the app down: it is shown by the page's own status line where there is one
            this.UnhandledException += (s, e) =>
            {
                e.Handled = true;
                string what = e.Message + (e.Exception != null ? " | " + e.Exception.GetType().Name + " | " + (e.Exception.StackTrace ?? string.Empty) : string.Empty);
                Ig.LastLog += "ERRO " + what + "\n";
                Ui.Trace("ERRO nao tratado: " + (what.Length > 700 ? what.Substring(0, 700) : what));
                Ui.Keep("lastError", what.Length > 900 ? what.Substring(0, 900) : what);
            };
            // what the last run left behind: an error it survived, or the step it was in when the phone closed it
            string error = Ui.Kept("lastError"), crumb = Ui.Kept("crumb");
            if (error != null) { Ig.LastLog += "ERRO ANTERIOR: " + error + "\n"; Ui.Keep("lastError", null); }
            if (crumb != null) { Ig.LastLog += "FECHOU EM: " + crumb + "\n"; LastCrumb = crumb; Ui.Keep("crumb", null); }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            // the Gram tile, with the app still open where the Direct tile had taken it: back to the start of the hub
            MainPage page = string.IsNullOrEmpty(e.Arguments) && Root != null ? Root.Content as MainPage : null;
            if (page != null) page.LeaveDirect();
            Start(e.Arguments);
        }

        // Gram in the Share list of any app: the photo opens ready to publish (feed or story)
        protected override async void OnShareTargetActivated(ShareTargetActivatedEventArgs args)
        {
            Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation op = args.ShareOperation;
            Windows.Storage.StorageFile photo = null;
            try
            {
                if (op.Data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
                {
                    var items = await op.Data.GetStorageItemsAsync();
                    foreach (var i in items)
                    {
                        Windows.Storage.StorageFile f = i as Windows.Storage.StorageFile;
                        if (f != null && f.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) { photo = await f.CopyAsync(Windows.Storage.ApplicationData.Current.TemporaryFolder, "partilha" + f.FileType, Windows.Storage.NameCollisionOption.ReplaceExisting); break; }
                    }
                }
                else if (op.Data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Bitmap))
                {
                    var bmp = await op.Data.GetBitmapAsync();
                    photo = await Windows.Storage.ApplicationData.Current.TemporaryFolder.CreateFileAsync("partilha.png", Windows.Storage.CreationCollisionOption.ReplaceExisting);
                    using (var input = await bmp.OpenReadAsync())
                    using (var output = await photo.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite))
                        await Windows.Storage.Streams.RandomAccessStream.CopyAsync(input, output);
                }
            }
            catch (Exception ex) { Ui.Trace("partilha: nao li a foto " + ex.Message); }
            Frame frame = new Frame();
            Root = frame;
            Window.Current.Content = frame;
            Rocka.Lang.Attach(frame);
            Window.Current.Activate();
            bool ready = false;
            try { ready = await Core.RestoreAsync(); } catch (Exception) { }
            if (!ready || photo == null) { frame.Content = new TextBlock { Text = ready ? "Só se publicam fotos." : "Abre o Instagram uma vez com a tua conta.", Margin = new Thickness(19, 40, 19, 0), FontSize = 17, TextWrapping = TextWrapping.Wrap }; return; }
            op.ReportStarted();
            frame.Navigate(typeof(ComposePage), photo);
        }

        // a message toast touched: the app opens on the messages
        protected override void OnActivated(IActivatedEventArgs args)
        {
            ToastNotificationActivatedEventArgs toast = args as ToastNotificationActivatedEventArgs;
            ProtocolActivatedEventArgs link = args as ProtocolActivatedEventArgs;
            Start(toast != null ? toast.Argument : null);
            if (link != null) OpenLink(link.Uri);
        }

        // rocka-gram:?url=<an instagram.com/p/… address>, from the Social app: that post, over the feed
        private static async void OpenLink(Uri uri)
        {
            try
            {
                string url = null;
                foreach (string part in (uri.Query ?? string.Empty).TrimStart('?').Split('&'))
                    if (part.StartsWith("url=", StringComparison.Ordinal)) url = Uri.UnescapeDataString(part.Substring(4));
                if (url == null) return;
                for (int i = 0; i < 40 && !(Core.Ready && Root != null && Root.Content is MainPage); i++) await System.Threading.Tasks.Task.Delay(150);   // the session first
                if (!Core.Ready || Root == null) return;
                Post p = await Ig.PostFromLinkAsync(url);
                if (p != null) Root.Navigate(typeof(PostPage), p);
            }
            catch (Exception ex) { Ui.Trace("ligacao: falhou " + ex.Message); }
        }

        // the 15-minute look at the inbox, and "enviar" on a toast, in this same process
        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            if (Rocka.Copia.Serve(args, MinhaCopia.Make)) return;   // the backup, asked by the Cortana
            if (GramNotify.Serve(args)) return;                      // a reply typed on our lock screen
            await GramNotify.RunAsync(args.TaskInstance);
        }

        private async void Start(string arguments)
        {
#if DEBUG
            // on the PC: a window with the phone's shape
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().SetPreferredMinSize(new Windows.Foundation.Size(320, 500));
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().TryResizeView(new Windows.Foundation.Size(360, 616));
            await System.Threading.Tasks.Task.Delay(400);
#endif
            ReelAhead.Sweep();
            Ui.Width = Window.Current.Bounds.Width;
            try { Ui.Scale = Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel; } catch (Exception) { }
            int tab;
            if (!string.IsNullOrEmpty(arguments) && arguments.StartsWith("tab=", StringComparison.Ordinal) && int.TryParse(arguments.Substring(4), out tab) && tab == 2) StartTab = MainPage.Chats;   // a message toast or the Direct tile
            System.Threading.Tasks.Task register = GramNotify.RegisterAsync();   // registered again each start: survives updates
            Windows.ApplicationModel.PackageVersion pv = Windows.ApplicationModel.Package.Current.Id.Version;
            Ui.TraceStart(pv.Major + "." + pv.Minor + "." + pv.Build);
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame { CacheSize = 8 };
                root.ContentTransitions = new TransitionCollection();   // the page turn takes the place of the system's own
                Rocka.Ui.Turnstile.Attach(root, typeof(LoginPage));
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                Root = root;
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    Func<bool> handler = BackHandler;
                    if (handler != null && handler()) { a.Handled = true; return; }
                    if (root.CanGoBack) { root.GoBack(); a.Handled = true; }
                };
            }
            Window.Current.Activate();
#if DEBUG
            if (root.Content == null)
            {
                Ig.Fake = true;
                Core.Ready = true;
                root.Navigate(typeof(MainPage));
                return;
            }
#endif
            if (root.Content == null)
            {
                bool restored = false;
                try
                {
                    restored = await Core.RestoreAsync();
                    if (!restored) restored = await Core.AdoptOldSessionAsync();   // the sign-in made with versions 1.0.x carries over
                }
                catch (Exception ex) { Ig.LastLog += "ERRO ao repor a sessao: " + ex.Message + "\n"; }
                Ui.Trace("sessao reposta: " + restored);
                if (restored) { System.Threading.Tasks.Task share = SharedSession.ExportAsync(); }   // Gram Direct talks as this same phone
                if (root.Content == null) root.Navigate(restored ? typeof(MainPage) : typeof(LoginPage));
            }
            else if (StartTab >= 0)
            {
                // the app was already open, perhaps inside a post: back to the hub, at the panel asked for
                while (!(root.Content is MainPage) && root.CanGoBack) root.GoBack();
                MainPage page = root.Content as MainPage;
                if (page != null && StartTab >= 0) { page.ShowPanel(StartTab, true); StartTab = -1; }
            }
        }

        /// <summary>The session ended: back to the sign-in, with nothing behind it.</summary>
        public static async void ToLogin()
        {
            if (Root == null || Root.Content is LoginPage) return;
            if (Core.Ready) await Core.ForgetSavedSessionAsync();
            Root.Navigate(typeof(LoginPage));
            Root.BackStack.Clear();
        }
    }
}

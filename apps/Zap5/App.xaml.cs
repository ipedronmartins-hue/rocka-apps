using System;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Zap
{
    public sealed partial class App : Application
    {
        // the system splash goes when the window activates; the same picture stays on top until the list (or pairing) has drawn,
        // then fades: the start shows the mark and then the chats, never a blank screen. Closes by itself after 6 s whatever happens.
        private static void ExtendedSplash(Frame root)
        {
            try
            {
                Windows.Foundation.Rect b = Window.Current.Bounds;
                Grid g = new Grid { Width = b.Width, Height = b.Height, Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 27, 34, 48)) };
                g.Children.Add(new Image { Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(new System.Uri("ms-appx:///Assets/SplashExtended.png")), Width = b.Width, Stretch = Windows.UI.Xaml.Media.Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center });
                Windows.UI.Xaml.Controls.Primitives.Popup p = new Windows.UI.Xaml.Controls.Primitives.Popup { Child = g, IsOpen = true };
                bool done = false;
                System.Action fadeOut = () =>
                {
                    if (done) return;
                    done = true;
                    DoubleAnimation fade = new DoubleAnimation { From = 1, To = 0, Duration = System.TimeSpan.FromMilliseconds(260), BeginTime = System.TimeSpan.FromMilliseconds(60) };
                    Storyboard.SetTarget(fade, g);
                    Storyboard.SetTargetProperty(fade, "Opacity");
                    Storyboard sb = new Storyboard();
                    sb.Children.Add(fade);
                    sb.Completed += (x, y) => p.IsOpen = false;
                    sb.Begin();
                };
                DispatcherTimer safety = new DispatcherTimer { Interval = System.TimeSpan.FromSeconds(6) };
                safety.Tick += (s, e) => { safety.Stop(); fadeOut(); };
                safety.Start();
                root.NavigationFailed += (s, e) => fadeOut();
                root.Navigated += (s, e) =>
                {
                    FrameworkElement page = e.Content as FrameworkElement;
                    if (done || page == null || page is StartPage) return;   // the start page only decides where to go
                    RoutedEventHandler loaded = null;
                    loaded = (o, a) => { page.Loaded -= loaded; fadeOut(); };
                    page.Loaded += loaded;
                };
            }
            catch (System.Exception) { }
        }

        /// <summary>A conversation a toast asked for, opened once the list is up.</summary>
        public static string PendingChat;

        /// <summary>From the process start: the log says how long the list and the connection took.</summary>
        public static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

        public App()
        {
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, "ms-appx:///Assets/Hub.jpg");
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, null, () => Open(null));
            WpCommon.AppCrash.Hook(this);
            this.Suspending += OnSuspending;
            this.Resuming += OnResuming;
            TileService.Draw = Tile.Update;   // the old tile writer (shared with the old Zap) leaves the Start tile to Tile.cs
            Zap.Host.ZapClient.InFront = () => Notify.InForeground;   // photos and films that waited go only then
            Zap.Host.ZapClient.SharePresence = () => Prefs.ShowOnline;
            Zap.Host.Models.ChatStore.Expired = Media.Forget;   // a disappearing message takes its photo or voice note with it
            this.EnteredBackground += (s, e) => { Notify.InForeground = false; _hiddenAt = DateTime.UtcNow; };
            this.LeavingBackground += (s, e) =>
            {
                Notify.InForeground = true;
                // Resuming only fires after a real suspension. A background run (or a short trip out of the app) leaves the
                // connection closed or silently dead, and nothing else would open it: do it here.
                bool longAway = _hiddenAt != DateTime.MinValue && (DateTime.UtcNow - _hiddenAt).TotalSeconds > 20;
                Kick(longAway);
                Task always = AlwaysOn.StartAsync();   // asked again in front: it may have been taken back while away
            };
        }

        private static DateTime _hiddenAt = DateTime.MinValue;
        private static DateTime _lastKick = DateTime.MinValue;

        /// <summary>
        /// The app is in front of the person: make sure the connection is live. Forced (drop and reconnect at once) when it may
        /// look open but be dead after the phone slept; otherwise only when it is not already open or opening.
        /// </summary>
        internal static void Kick(bool force)
        {
            try
            {
                Zap.Host.ZapClient client = AppCore.Client;
                if (client == null || !client.IsPaired) return;
                DateTime now = DateTime.UtcNow;
                // Resuming, LeavingBackground and activation arrive together: one reconnect is enough
                if ((now - _lastKick).TotalSeconds < 3) return;
                _lastKick = now;
                // a connection that still answers is kept; a closed or silent one (after the phone slept) is opened at once
                Task ignore = Task.Run(async () =>
                {
                    await client.ConnectIfNeededAsync();
                    if (client.IsSocketConnected) await client.SendLateRepliesAsync();   // still open from a background run: nothing else would send what waited
                });
            }
            catch (Exception ex) { AppCore.Log.Warn("ligar ao voltar falhou", ex); }
        }

        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            if (Rocka.Copia.Serve(args, MinhaCopia.Make)) return;   // the backup, asked by the Cortana
            if (Rocka.Procura.Serve(args, Busca.LookAsync)) return;   // the one search, asked by the Aura
            // a reply asked by the Cortana (app service "rocka.zap"), or the alerts' own work
            if (args.TaskInstance.TriggerDetails is Windows.ApplicationModel.AppService.AppServiceTriggerDetails) { await Notify.ServeAsync(args.TaskInstance); return; }
            await Notify.RunAsync(args.TaskInstance);
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            ToastNotificationActivatedEventArgs toast = args as ToastNotificationActivatedEventArgs;
            // rocka-zap:?chat=<jid>, from the Social app: that conversation, as a toast does
            ProtocolActivatedEventArgs link = args as ProtocolActivatedEventArgs;
            string chat = null;
            if (link != null)
                foreach (string part in (link.Uri.Query ?? string.Empty).TrimStart('?').Split('&'))
                    if (part.StartsWith("chat=", StringComparison.Ordinal)) chat = "chat:" + Uri.UnescapeDataString(part.Substring(5));
            // "mensagem" on a contact card in People (ms-ipmessaging): the person's WhatsApp number is somewhere in the address,
            // as the RemoteId we gave the contact; that conversation opens
            if (link != null && chat == null && link.Uri.Scheme == "ms-ipmessaging")
            {
                string all = Uri.UnescapeDataString(link.Uri.OriginalString ?? string.Empty);
                AppCore.Log.Info("pessoas: aberto por " + all.Length + " caracteres");
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(all, @"(\d{6,16})@s\.whatsapp\.net");
                if (!m.Success) m = System.Text.RegularExpressions.Regex.Match(all, @"\+?(\d{8,16})");
                if (m.Success) chat = "chat:" + m.Groups[1].Value + "@s.whatsapp.net";
            }
            // escrever: the conversation opens with the words in its box (only filled in, any caller may ask); set before it opens
            if (link != null && link.Uri.Scheme == "rocka-zap")
            {
                Rocka.Pedido draft = Rocka.Pedido.Ler(link);
                if (draft.Verbo == "escrever" && !string.IsNullOrEmpty(draft["chat"])) { ChatPage.PendingDraft = draft["texto"]; ChatPage.PendingDraftChat = draft["chat"]; }
            }
            // procurar: the conversation opens with its own search on those words (from the one search of the Aura)
            if (link != null && link.Uri.Scheme == "rocka-zap")
            {
                Rocka.Pedido look = Rocka.Pedido.Ler(link);
                if (!string.IsNullOrEmpty(look["chat"]) && !string.IsNullOrEmpty(look["procurar"])) { ChatPage.PendingSearch = look["procurar"]; ChatPage.PendingSearchChat = look["chat"]; }
            }
            Open(toast != null ? toast.Argument : chat);
            // a step of the ecosystem asked from another app (rocka-zap:?fazer=contactos|sempre): done here, after a yes
            if (link != null && link.Uri.Scheme == "rocka-zap")
            {
                Rocka.Pedido pedido = Rocka.Pedido.Ler(link);
                string fazer = pedido["fazer"];
                if (fazer == "contactos" || fazer == "sempre") DoStep(fazer);
            }
        }

        private static async void DoStep(string step)
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(800);   // the app's first screen first
                string ask = step == "contactos"
                    ? "Trazer os contactos do WhatsApp para a app Pessoas? Ficam com nome, número e foto, e na ficha de cada um aparece \"mensagem\" pelo Zap."
                    : "Manter o WhatsApp sempre ligado? As mensagens chegam na hora, mesmo com o ecrã bloqueado. Usa a localização aproximada da rede (nunca o GPS) só para o telemóvel não adormecer o Zap.";
                var dialog = new Windows.UI.Popups.MessageDialog(ask, step == "contactos" ? "Contactos" : "Sempre ligado");
                dialog.Commands.Add(new Windows.UI.Popups.UICommand("sim"));
                dialog.Commands.Add(new Windows.UI.Popups.UICommand("agora não"));
                var said = await dialog.ShowAsync();
                if (said == null || said.Label != "sim") return;
                string result;
                if (step == "contactos")
                {
                    await System.Threading.Tasks.Task.Run(() => AppCore.StartAsync());
                    result = await ContactsSync.RunAsync(AppCore.Client);
                }
                else
                {
                    AlwaysOn.Wanted = true;
                    result = "Sempre ligado: " + await AlwaysOn.StartAsync();
                }
                await new Windows.UI.Popups.MessageDialog(result).ShowAsync();
            }
            catch (Exception ex) { AppCore.Log.Warn("passo " + step + " falhou", ex); }
        }

        // Zap in the Share list of any app: a screenshot, a photo, a link or a text, to a conversation chosen there
        protected override void OnShareTargetActivated(ShareTargetActivatedEventArgs args) { ShareIn.Show(args); }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Open(e.Arguments);
        }

        private void Open(string arguments)
        {
            Notify.InForeground = true;
            if (Window.Current.Content != null) Kick(false);   // already running: a tile or toast brought it back
            if (!string.IsNullOrEmpty(arguments) && arguments.StartsWith("chat:", StringComparison.Ordinal)) PendingChat = arguments.Substring(5);
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Rocka.Ui.Turnstile.Attach(root, typeof(StartPage));
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            if (root.Content == null)
            {
#if DEBUG
                // on the PC, with no account: invented conversations in a window with the phone's shape
                Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().SetPreferredMinSize(new Windows.Foundation.Size(320, 500));
                Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().TryResizeView(new Windows.Foundation.Size(360, 616));
                root.Navigate(typeof(HomePage));
#else
                ExtendedSplash(root);
                root.Navigate(typeof(StartPage));
#endif
            }
            else if (PendingChat != null && AppCore.Client != null && AppCore.Client.IsPaired)
            {
                string jid = PendingChat;
                PendingChat = null;
                // one conversation page at a time: a toast for another replaces the one that is open
                if (root.Content is ChatPage && root.CanGoBack) root.GoBack();
                root.Navigate(typeof(ChatPage), jid);
            }
            Window.Current.Activate();
            Task always = AlwaysOn.StartAsync();   // "always connected", when chosen in the settings
        }

        private async void OnSuspending(object sender, SuspendingEventArgs e)
        {
            SuspendingDeferral deferral = e.SuspendingOperation.GetDeferral();
            try
            {
                Zap.Host.ZapClient client = AppCore.Client;
                if (client != null)
                {
                    await client.FlushAsync();
                    if (!Notify.Running) await client.DisconnectAsync();   // an answer typed in an alert may be on its way
                    TileService.UpdateNow(client);
                    try { await ContactsSync.WritePeopleAsync(client.Chats.AddressBook()); } catch (Exception) { }   // pessoas-zap.json for the Cortana
                }
            }
            catch (Exception ex) { AppCore.Log.Warn("falha a suspender", ex); }
            finally { AppCore.Log.Flush(); deferral.Complete(); }   // the log's last lines reach its file before the app stops
        }

        private void OnResuming(object sender, object e)
        {
            _lastKick = DateTime.MinValue;
            Kick(true);   // the socket was closed on suspending, and a new one is always opened at once, with the back-off reset
        }

        /// <summary>Pages that have something of their own to close first (a viewer, a search) answer true.</summary>
        public static Func<bool> BackHandler;

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Func<bool> handler = BackHandler;
            if (handler != null && handler()) { e.Handled = true; return; }
            Frame root = Window.Current.Content as Frame;
            if (root != null && root.CanGoBack)
            {
                root.GoBack();
                e.Handled = true;
            }
        }
    }
}

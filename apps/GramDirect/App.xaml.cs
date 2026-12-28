using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Gram
{
    /// <summary>
    /// Gram Direct: only the messages. It has no sign-in and no sign-out of its own: it talks with the session and the declared
    /// device that Gram hands over, so Instagram sees one phone. Without Gram's session it only asks to open Gram once.
    /// </summary>
    public sealed partial class App : Application
    {
        public static Frame Root;
        public static Func<bool> BackHandler;
        public static int StartTab = -1;
        public static string LastCrumb;

        private static bool _starting;

        public App()
        {
            SharedSession.IsDirect = true;
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, null, Start);
            // back from the background: Gram may have newer cookies since
            this.Resuming += async (s, e) =>
            {
                try { var session = await SharedSession.ImportAsync(); if (session != null && Core.Client != null) { string before = Core.Client.LiveKeys()?.Authorization; Core.Client.RestoreSession(session); if (Core.Client.LiveKeys()?.Authorization != before) AoVivo.Renew(); } } catch (Exception) { }
            };
            this.UnhandledException += (s, e) =>
            {
                e.Handled = true;
                Ui.Trace("ERRO nao tratado: " + e.Message);
            };
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Start(); }
        // rocka-gramdirect:?abrir&thread=..&user=..&title=.. (from the Cortana's people): straight into that conversation
        protected override void OnActivated(IActivatedEventArgs args)
        {
            ProtocolActivatedEventArgs link = args as ProtocolActivatedEventArgs;
            if (link != null)
            {
                Rocka.Pedido p = Rocka.Pedido.Ler(link);
                if (!string.IsNullOrEmpty(p["thread"]) || !string.IsNullOrEmpty(p["user"])) _open = new ThreadArgs { ThreadId = p["thread"], UserId = p["user"], Title = p["title"] };
            }
            Start();
        }

        private static ThreadArgs _open;

        private static void OpenAsked()
        {
            ThreadArgs a = _open;
            _open = null;
            if (a != null && Root != null && Core.Ready) Root.Navigate(typeof(ThreadPage), a);
        }

        // Direct in the Share list of any app: a screenshot, a photo, a link or a text to a conversation chosen there
        protected override void OnShareTargetActivated(ShareTargetActivatedEventArgs args) { ShareIn.Show(args); }

        private async void Start()
        {
            Ui.Width = Window.Current.Bounds.Width;
            try { Ui.Scale = Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel; } catch (Exception) { }
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame { CacheSize = 6 };
                root.ContentTransitions = new TransitionCollection { new NavigationThemeTransition { DefaultNavigationTransitionInfo = new DrillInNavigationTransitionInfo() } };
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
            if (root.Content != null || _starting) return;
            _starting = true;
#if DEBUG
            Ig.Fake = true;   // on the PC: invented conversations, no account
            Core.Ready = true;
            root.Navigate(typeof(InboxPage));
            if (Ig.Fake) return;
#endif

            bool ready = false;
            try
            {
                // Gram's device settings first (they are what the engine reads when it is made), then its session
                var session = await SharedSession.ImportAsync();
                if (session != null)
                {
                    await Core.EnsureIdentityAsync();
                    ready = Core.RestoreWith(session);
                }
            }
            catch (Exception ex) { Ui.Trace("direct: arranque falhou " + ex.Message); }
            _starting = false;
            if (ready) { root.Navigate(typeof(InboxPage)); OpenAsked(); }
            else Ask("O Ping mostra as tuas mensagens do Instagram, mas não tem entrada própria.\n\n1. Abre o Shutter e entra com a tua conta do Instagram.\n2. Volta ao Ping: usa essa mesma ligação, sem pedir nada outra vez.");
        }

        /// <summary>Instagram refused the session: Direct never signs in itself, so it sends to Gram.</summary>
        public static void ToLogin()
        {
            AoVivo.Forget();
            Core.Ready = false;
            Ask("O Instagram pediu para entrares outra vez. Abre o Shutter e entra; depois volta ao Ping.");
        }

        private static void Ask(string text)
        {
            if (Root == null) return;
            StackPanel panel = new StackPanel { Margin = new Thickness(19, 40, 19, 0) };
            panel.Children.Add(new TextBlock { Text = "direct", FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI"), FontWeight = Windows.UI.Text.FontWeights.Light, FontSize = 56 });
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 17, Margin = new Thickness(0, 12, 0, 16) });
            Button open = new Button { Content = "abrir o Shutter", HorizontalAlignment = HorizontalAlignment.Stretch };
            open.Click += async (s, e) => await Windows.System.Launcher.LaunchUriAsync(new Uri("rocka-gram:"));
            panel.Children.Add(open);
            Rocka.Lang.Apply(panel);   // put on screen by hand: no navigation tells the translator
            Root.Content = new Page { Content = panel };
            Root.BackStack.Clear();
        }
    }
}

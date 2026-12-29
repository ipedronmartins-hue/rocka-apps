using System;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Background;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Cortana
{
    public sealed partial class App : Application
    {
        // a tab a toast asked for: "tab:weather", "tab:news", "tab:sport", "tab:agenda"
        public static string PendingTab;
        /// <summary>A question from another app, and whether it may be answered at once (only the Casa) or waits in the box for a touch.</summary>
        public static string PendingAsk; public static bool AskNow, Listen;

        /// <summary>From the process start: the log says how long the first screen and the fresh data took (docs/aura-global.md H).</summary>
        public static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

        public App()
        {
            this.InitializeComponent();
            Rocka.Quando.Words = en => L.T(en, en); Rocka.Quando.Calendar = () => L.Culture;
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, "ms-appx:///Assets/Hub.jpg");
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, () => Profile.Done ? typeof(MainPage) : typeof(SetupPage));
            this.UnhandledException += (s, e) => Data.Note("ERRO: " + (e.Exception != null ? e.Exception.ToString() : e.Message));
        }

        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            if (Rocka.Atualiza.Serve(args, async () => await Live.OnceAsync(false) ? Rocka.Resumo.PokeLockAsync : (Func<System.Threading.Tasks.Task>)null)) return;
            await Live.RunAsync(args.TaskInstance);
        }

        // The Cortana in the Share list of any app: a page or a text goes to "ler mais tarde". Kept and closed at once, without
        // starting the whole Cortana (docs/ecossistema.md 6: sharing must cost little).
        protected override async void OnShareTargetActivated(ShareTargetActivatedEventArgs args)
        {
            var op = args.ShareOperation;
            TextBlock say = new TextBlock { Text = L.T("a guardar…", "saving…"), FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI"), FontSize = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(19, 40, 19, 0) };
            Window.Current.Content = new Grid { Background = (Windows.UI.Xaml.Media.Brush)Resources["RkPage"], Children = { say } };
            Window.Current.Activate();
            try
            {
                op.ReportStarted();
                var data = op.Data;
                string link = null, text = null;
                if (data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.WebLink)) link = (await data.GetWebLinkAsync()).ToString();
                if (data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) text = await data.GetTextAsync();
                if (link == null && text != null)
                {
                    System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(text, @"https?://\S+");
                    if (m.Success) link = m.Value;
                }
                if (link == null) { say.Text = L.T("Só se guardam páginas (ligações) para ler mais tarde.", "Only web pages (links) can be saved to read later."); op.ReportCompleted(); return; }
                string title = !string.IsNullOrWhiteSpace(data.Properties.Title) ? data.Properties.Title : (!string.IsNullOrWhiteSpace(text) && !text.StartsWith("http", StringComparison.Ordinal) ? text : link);
                Headline h = new Headline { Title = title.Length > 200 ? title.Substring(0, 200) : title, Link = link, Source = data.Properties.ApplicationName ?? string.Empty, Date = DateTimeOffset.Now };
                if (!await ReadLater.ContainsAsync(link)) await ReadLater.ToggleAsync(h);
                say.Text = "Guardado em \"ler\" na Cortana.";
                await System.Threading.Tasks.Task.Delay(600);
                op.ReportCompleted();
            }
            catch (Exception ex) { say.Text = L.T("Não guardei: ", "Not saved: ") + Rocka.Falhas.Say(ex); }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Open(e.Arguments);
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            // rocka-aura:?q=...: a question from another app. From the Casa it was typed by the person, so it is answered; from anywhere
            // else (a link in a page can call it too) the words only wait in the box: some questions keep reminders
            ProtocolActivatedEventArgs link = args as ProtocolActivatedEventArgs;
            if (link != null && link.Uri.Scheme == "rocka-cortana")   // back from Google's page, in Metro
            {
                Open(null);
                Rocka.EntrarGoogle.Voltou(args, () => { MainPage page = (Window.Current.Content as Frame)?.Content as MainPage; if (page != null) page.OpenCopy(); });
                return;
            }
            if (link != null && link.Uri.Scheme != "ms-cortana")
            {
                foreach (string part in link.Uri.Query.TrimStart('?').Split('&'))
                    if (part.StartsWith("q=", StringComparison.Ordinal)) { string q = Uri.UnescapeDataString(part.Substring(2)).Trim(); PendingAsk = q.Length > 500 ? q.Substring(0, 500) : q; AskNow = (link.CallerPackageFamilyName ?? string.Empty)== "Rocka.Casa_dq4cmwdyh1fdt"; }
            }
            ToastNotificationActivatedEventArgs toast = args as ToastNotificationActivatedEventArgs;
            Open(toast != null ? toast.Argument : null);
        }

        // the system splash goes away when the window activates; the same ring stays on top until the first page has drawn, then fades,
        // so the start shows the mark and then the cards, never a blank screen
        private static void ExtendedSplash(Frame root)
        {
            try
            {
                Windows.Foundation.Rect b = Window.Current.Bounds;
                Grid g = new Grid { Width = b.Width, Height = b.Height, Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 27, 34, 48)) };
                g.Children.Add(new Image { Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/SplashExtended.png")), Width = b.Width, Stretch = Windows.UI.Xaml.Media.Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center });
                Windows.UI.Xaml.Controls.Primitives.Popup p = new Windows.UI.Xaml.Controls.Primitives.Popup { Child = g, IsOpen = true };
                RoutedEventHandler loaded = null;
                root.NavigationFailed += (s, e) => p.IsOpen = false;
                DispatcherTimer safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                safety.Tick += (s, e) => { safety.Stop(); p.IsOpen = false; };
                safety.Start();
                bool once = false;
                root.Navigated += (s, e) =>
                {
                    if (once) return;
                    once = true;
                    FrameworkElement page = e.Content as FrameworkElement;
                    if (page == null) { p.IsOpen = false; return; }
                    loaded = (o, a) =>
                    {
                        page.Loaded -= loaded;
                        DoubleAnimation fade = new DoubleAnimation { From = 1, To = 0, Duration = TimeSpan.FromMilliseconds(260), BeginTime = TimeSpan.FromMilliseconds(60) };
                        Storyboard.SetTarget(fade, g);
                        Storyboard.SetTargetProperty(fade, "Opacity");
                        Storyboard sb = new Storyboard();
                        sb.Children.Add(fade);
                        sb.Completed += (x, y) => p.IsOpen = false;
                        sb.Begin();
                    };
                    page.Loaded += loaded;
                };
            }
            catch (Exception) { }
        }

        private void Open(string arguments)
        {
            if (!string.IsNullOrEmpty(arguments) && arguments.StartsWith("tab:", StringComparison.Ordinal)) PendingTab = arguments.Substring(4);
            // her own tiles on the start screen (Live.PinAsync): a question already chosen, or listening
            if (arguments == "ouvir") { PendingTab = null; PendingAsk = null; Listen = true; }
            else if (arguments != null && arguments.StartsWith("ask:", StringComparison.Ordinal)) { Listen = false; PendingAsk = arguments.Substring(4); AskNow = true; }
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Rocka.Ui.Turnstile.Attach(root);
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                // the screens' Portuguese goes through the same language as the code's sentences (Profile.Lang, any of L.Languages)
                Rocka.Lang.Foreign = () => !L.Pt;
                Rocka.Lang.FromEnglish = en => Profile.Lang == "en" ? en : L.Of(en, Profile.Lang);
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
#if DEBUG
            Fakes.Setup();
#endif
            bool demo = Shots.Wrap(root);
            if (root.Content == null) ExtendedSplash(root);
            if (root.Content == null) root.Navigate(Profile.Done ? typeof(MainPage) : typeof(SetupPage));   // the first start asks who, where, what
            else if (root.Content is MainPage) ((MainPage)root.Content).GoToPending();
            else if ((Listen || PendingAsk != null) && Profile.Done) root.Navigate(typeof(MainPage));   // an article was open: the question is not left for later
            Window.Current.Activate();
            var register = Live.RegisterAsync();
            if (demo) (root.Content as MainPage)?.Tour();
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Frame frame = Window.Current.Content as Frame;
            MainPage page = frame?.Content as MainPage;
            if (page != null && page.CloseSheet()) { e.Handled = true; return; }
            if (frame != null && page == null && frame.CanGoBack) { frame.GoBack(); e.Handled = true; }
        }
    }
}

using System;
using System.IO;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.LockScreen;
using Windows.Storage;
using Windows.UI.Xaml;

namespace Trinco
{
    /// <summary>
    /// The lock screen as an app of ours (docs/casa-plano.md): the system starts it, it shows the page, it asks the system to open the phone.
    /// Whatever goes wrong here must never keep the phone shut: every failure asks for the unlock. The PIN is the system's, never seen here.
    /// </summary>
    public sealed partial class App : Application
    {
        // the way out that needs no page and no touch: asks for the unlock every 20 seconds while the lock is on screen, until the system says it is opening.
        // Only until a slide has opened the phone once: from then on the touch is known to reach it
        private const int Alone = 20;
        private static DispatcherTimer _way; private static LockApplicationHost _host; private static bool _asLock, _asApp, _opening; private static int _openFor; private static int _seconds; private static string _why; private static Func<System.Threading.Tasks.Task<bool>> _then;

        internal static bool Proof
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["provado"]; return !(v is bool && (bool)v); }
            set { ApplicationData.Current.LocalSettings.Values["provado"] = !value; }
        }
        /// <summary>A finger reached the page: a new count.</summary>
        internal static void Touched() { _seconds = 0; }

        public App()
        {
            this.InitializeComponent();
            this.Suspending += async (s, e) => { var d = e.SuspendingOperation.GetDeferral(); try { MainPage p = Window.Current == null ? null : Window.Current.Content as MainPage; if (p != null) await p.SleepAsync(); } catch (Exception x) { Note("dormir: " + What(x)); } finally { d.Complete(); } };
            this.UnhandledException += (s, e) => { e.Handled = true; Note("falha: " + What(e.Exception) + Where(e.Exception)); if (Broken()) Open("falha"); };
        }

        // one small failure (a picture, an answer that did not come) is no reason to open the phone while the page still works; the page missing,
        // a slide never proved to work, or three failures in half a minute are
        private static readonly System.Collections.Generic.Queue<DateTime> _bad = new System.Collections.Generic.Queue<DateTime>();
        private static bool Broken()
        {
            try
            {
            DateTime now = DateTime.UtcNow; _bad.Enqueue(now); while (_bad.Count > 0 && Math.Abs((now - _bad.Peek()).TotalSeconds) > 30) _bad.Dequeue();
            MainPage page = Window.Current == null ? null : Window.Current.Content as MainPage; return page == null || !page.Ready || Proof || _bad.Count >= 3;
            }
            catch (Exception) { return true; }
        }
        /// <summary>The place in our code, never the message: it could carry somebody's words.</summary>
        private static string Where(Exception x)
        {
            try { string s = x == null ? null : x.StackTrace; if (string.IsNullOrEmpty(s)) return string.Empty; s = s.Split('\n')[0].Trim(); return " " + (s.Length > 160 ? s.Substring(0, 160) : s); } catch (Exception) { return string.Empty; }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Note("aberta: " + e.Kind);
            // the same process may have been the lock a moment ago: opened from the list it is an app again, until the screen goes off
            _asApp = _asLock || Host() == null; Show(null);
#if DEBUG
            MainPage p = Window.Current.Content as MainPage; if (p != null && !string.IsNullOrEmpty(e.Arguments)) { Fontes.Opcao("demo", true); Fontes.Opcao("agenda", true); bool cards = e.Arguments != "face" && e.Arguments != "options"; Fontes.Opcao("casa", e.Arguments == "casa"); Fontes.Opcao("texto", cards); Fontes.Opcao("responder", cards); foreach (string k in new[] { "zap", "gmail", "gram", "x", "contadores" }) ApplicationData.Current.LocalSettings.Values.Remove("tirado:" + k); if (e.Arguments == "way") p.Way(); else if (e.Arguments == "waygram") p.WayGram(); else if (e.Arguments == "shut") p.Shut(); else p.Shot(e.Arguments); }
#endif
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            Note("ativada: " + args.Kind);
            if (args.Kind == ActivationKind.LockScreen) { _asLock = true; _asApp = false; Renew(); }   // a new lock: the way in kept from the last one may answer nothing
            LockScreenInfo info = null;
            try { var a = args as ILockScreenActivatedEventArgs; if (a != null) info = a.Info as LockScreenInfo; }
            catch (Exception x) { Note("info: " + x.GetType().Name); }
            Show(info);
        }

        private static void Show(LockScreenInfo info)
        {
            Guard();
            try
            {
                var page = Window.Current.Content as MainPage;
                if (page == null) { page = new MainPage(); Window.Current.Content = page; }
                page.Start(info);
            }
            catch (Exception x) { Note("ecra: " + What(x)); if (AsLock) Open("falha no ecra"); }
            Window.Current.Activate();
            if (!(Window.Current.Content is MainPage)) Open("falha no ecra");
        }

        /// <summary>Started before the page, so a page that fails still has a way out. Counts seconds itself: the clock can be set back.</summary>
        private static void Guard()
        {
            Again();
            if (_way != null) { _way.Start(); return; }
            _way = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _way.Tick += (s, e) =>
            {
                if (!AsLock) return; MainPage page = Window.Current.Content as MainPage;
                // an unlock that was asked and given up (the PIN left alone) is not under way for ever
                if (_opening) { if (++_openFor == 5 && page != null) page.Stay(); if (_openFor < 30) return; _opening = false; }
                if (page != null && (!Proof || page.Writing)) return;   // with no page there is nothing to slide: it goes on asking, proof or not
                if (++_seconds % Alone == 0) Open("sozinha");
            };
            _way.Start();
            try { Window.Current.VisibilityChanged += (s, e) => { Note("visivel: " + e.Visible); if (e.Visible) { Again(); _way.Start(); if (!(Window.Current.Content is MainPage)) Show(null); } else { _way.Stop(); _asApp = false; } }; }
            catch (Exception x) { Note("visivel: " + What(x)); }
        }

        /// <summary>Shown again: a new count.</summary>
        private static void Again() { _seconds = 0; _openFor = 0; _opening = false; _then = null; _why = null; }

        /// <summary>Back in the options from the choice of a picture, which hid the window.</summary>
        internal static void FromList() { _asApp = true; }
        /// <summary>Whether this is the lock and not the app opened from the list.</summary>
        internal static bool AsLock { get { return !_asApp && (_asLock || Host() != null); } }

        /// <summary>The way into the lock; null when the app was opened as any other. Asked for again while there is none.</summary>
        internal static LockApplicationHost Host()
        {
            if (_host != null) return _host;
            try { _host = LockApplicationHost.GetForCurrentView(); } catch (Exception) { return null; }
            if (_host != null) try { try { _host.Unlocking -= Unlocking; } catch (Exception) { } _host.Unlocking += Unlocking; } catch (Exception x) { Note("unlocking: " + What(x)); }
            return _host;
        }

        /// <summary>Asks for the way in again; the old one stays when there is no other.</summary>
        internal static void Renew() { LockApplicationHost old = _host; _host = null; if (Host() == null) _host = old; }

        // the phone is opening: what was touched on the lock is opened now, and the system does not wait long for it
        private static async void Unlocking(LockApplicationHost sender, LockScreenUnlockingEventArgs e)
        {
            _opening = true; _openFor = 0; string why = _why; _why = null;   // the system can say it twice: the second time nothing is left to open
            Func<System.Threading.Tasks.Task<bool>> then = _then; _then = null; Note("a desbloquear (" + why + ")"); if (why == "deslizar" && Proof) { Proof = false; Note("provado"); }
            LockScreenUnlockingDeferral d = null; try { d = e.GetDeferral(); } catch (Exception) { }
            MainPage page = Window.Current == null ? null : Window.Current.Content as MainPage; try { if (page != null) await page.LeaveAsync(); } catch (Exception x) { Note("sair: " + What(x)); }
            if (then == null && why == "deslizar" && Fontes.Opcao("casa")) then = Fontes.CasaAsync;   // the person asked for our home after the lock
            if (then == null) { try { if (d != null) d.Complete(); } catch (Exception) { } return; }
            try { System.Threading.Tasks.Task<bool> go = then(); if (await System.Threading.Tasks.Task.WhenAny(go, System.Threading.Tasks.Task.Delay(2000)) == go) Note("abrir a app: " + go.Result); else Note("abrir a app: sem resposta"); }
            catch (Exception x) { Note("abrir a app: " + What(x)); }
            finally { try { if (d != null) d.Complete(); } catch (Exception) { } }
        }

        private static string What(Exception x) { return x == null ? "?" : x.GetType().Name + " 0x" + x.HResult.ToString("X8"); }

        internal static bool Open(string why, Func<System.Threading.Tasks.Task<bool>> then = null)
        {
            _why = why; _then = then;
            LockApplicationHost host = Host();
            if (host == null) { Note("abrir (" + why + "): sem host"); return false; }
            try { host.RequestUnlock(); Note("abrir (" + why + "): pedido"); return true; } catch (Exception x) { Note("abrir: " + What(x)); }
            // the way in kept from an earlier lock may be dead: a new one is asked for, once, or the phone could not be opened from here any more
            _host = null; LockApplicationHost fresh = Host(); if (fresh == null) { _host = host; return false; } host = fresh;   // with none to be had the old one stays: it is what says that this is the lock
            try { host.RequestUnlock(); Note("abrir (" + why + "): pedido, à segunda"); return true; } catch (Exception x) { Note("abrir: " + What(x)); return false; }
        }

        /// <summary>What happened, to read afterwards: kinds, counts and error names only, never the text of a notification.</summary>
        internal static void Note(string line)
        {
            try
            {
                string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "trinco.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 40000) File.Delete(path);
                File.AppendAllText(path, DateTime.Now.ToString("dd/MM HH:mm:ss.fff ") + line + "\r\n");
            }
            catch (Exception) { }
        }

        internal static string Notes() { try { return File.ReadAllText(Path.Combine(ApplicationData.Current.LocalFolder.Path, "trinco.txt")); } catch (Exception) { return string.Empty; } }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Input;
using Windows.UI.StartScreen;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Navegador
{
    public sealed partial class MainPage : Page
    {
        private readonly ObservableCollection<Tab> _tabs = new ObservableCollection<Tab>();
        private readonly ObservableCollection<Site> _sites = new ObservableCollection<Site>();
        private readonly Dictionary<uint, Point2> _fingers = new Dictionary<uint, Point2>();
        private readonly double _raw = DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel;
        private readonly ObservableCollection<Recent> _recents = new ObservableCollection<Recent>();
        private Tab _current;
        private string _pendingUrl;
        // a link handed over by another app: until its page starts, the home page is not shown in between
        private string _arriving;
        private DateTime _arrivingAt;
        private bool _started;
        private bool _firstFrame;
        private bool _desktop;
        private bool _loading = true;
        private int _roomW, _roomH;

        // the keyboard: the page's fields are drawn by the engine, the invisible Sink takes what is typed
        private bool _typing, _clearing;
        private uint _lastTextSerial;
        private int _sinkKind;

        private struct Point2 { public int X, Y; }

        public MainPage()
        {
            this.InitializeComponent();
            Sites.ItemsSource = _sites;
            TabList.ItemsSource = _tabs;
            foreach (Site s in Browser.LoadSites()) _sites.Add(s);
            _sites.CollectionChanged += (s, e) => UpdateStartEmpty();
            Browser.SitesPutBack += async () => await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.High, () => { _sites.Clear(); foreach (Site s in Browser.LoadSites()) _sites.Add(s); });
            Recents.ItemsSource = _recents;
            if (!Browser.IsSite) foreach (Recent r in Browser.LoadRecents()) _recents.Add(r);
            _recents.CollectionChanged += (s, e) => UpdateStartEmpty();
            UpdateStartEmpty();
            SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            DataTransferManager.GetForCurrentView().DataRequested += OnShare;
            WireInput();
            WireKeyboard();
            Room.SizeChanged += (s, e) => PushSize();
            if (Browser.IsSite)
            {
                uint c = Convert.ToUInt32(SiteConfig.Background.Substring(1), 16);
                Splash.Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c));
                Bar.Visibility = Visibility.Collapsed;
                Start.Visibility = Visibility.Collapsed;
                Splash.Visibility = Visibility.Visible;
                Room.Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Black);   // no white behind a dark page
            }
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            string arg = e.Parameter as string;
            if (arg != null && arg.EndsWith(ReadingMark, StringComparison.Ordinal))
            {
                _readLater = arg.Substring(0, arg.Length - ReadingMark.Length);
                arg = null;
            }
            if (!string.IsNullOrEmpty(arg)) { _pendingUrl = arg; _arriving = arg; _arrivingAt = DateTime.UtcNow; }
            else if (!Browser.IsSite && (Browser.OpenLast || (Browser.ClosedByPhone && !Browser.AtHome)) && Browser.LastUrl.Length > 0)
            {
                // the last site, once: cleared until it has loaded again, so a page that kills the app is not reopened forever
                _pendingUrl = _arriving = Browser.LastUrl;
                _arrivingAt = DateTime.UtcNow;
                Browser.LastUrl = string.Empty;
            }
            else _pendingUrl = Browser.IsSite ? SiteConfig.Url : null;   // the browser opens on its own start page (no trip to Google and its redirects)
            await Library.LoadAsync();
            Application.Current.Suspending += async (s, a) => { var d = a.SuspendingOperation.GetDeferral(); try { await Library.FlushAsync(); } finally { d.Complete(); } };
            // the log sets itself up (copying the last run's) while the engine loads; lines written meanwhile wait in its queue
            var log = Log.StartAsync();
            await StartEngineAsync();
            if (_readLater != null) { string u = _readLater; _readLater = null; await ReadAsync(u); }
        }

        private void Ui(Action a)
        {
            var ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => a());
        }

        // ---- engine start ----

        private async Task StartEngineAsync()
        {
            Log.Write("navegador: a carregar o motor, escala do telemovel " + _raw);
            string error;
            try { error = await Task.Run(() => Engine.Load()); }
            catch (Exception ex) { Log.Write("navegador: " + ex); error = Rocka.Falhas.Say(ex); }
            if (error != null)
            {
                Log.Write("navegador: " + error);
                Fatal(Rocka.Lang.L("O motor não carregou. ") + error);
                return;
            }
            WireEvents();
            SetUpPage();
            _desktop = !Browser.IsSite && Browser.AlwaysDesktop;
            Engine.venetium_w10m_set_desktop_mode(_desktop ? 1 : 0);
            ReportScreen();
            DisplayInformation.GetForCurrentView().OrientationChanged += (s, a) => ReportScreen();
            Engine.WatchMemory();
            MemoryManager.AppMemoryUsageIncreased += (s, a) =>
            {
                if (!_started) return;
                if (MemoryManager.AppMemoryUsageLevel == AppMemoryUsageLevel.OverLimit) Engine.venetium_w10m_memory_pressure(2);
                else if (MemoryManager.AppMemoryUsageLevel == AppMemoryUsageLevel.High) Engine.venetium_w10m_memory_pressure(1);
            };
            MemoryManager.AppMemoryUsageLimitChanging += async (s, a) =>
            {
                // smaller in the background. What can be thrown away goes first: a page let go of comes back from the start, and whatever was written in it is lost
                if (!_started || MemoryManager.AppMemoryUsage < a.NewLimit) return;
                Engine.venetium_w10m_memory_pressure(1);
                await Task.Delay(1200);
                if (_started && !Browser.KeepTabs && MemoryManager.AppMemoryUsage >= MemoryManager.AppMemoryUsageLimit) Engine.venetium_w10m_memory_pressure(2);
            };
            Application.Current.Suspending += async (s, a) =>
            {
                if (!_started) return;
                // the engine is only told; it needs a moment to write logins and settings before the phone freezes the app
                var d = a.SuspendingOperation.GetDeferral();
                try { Engine.venetium_w10m_app_state(1); await Task.Delay(2000); }
                finally { d.Complete(); }
            };
            Application.Current.Resuming += (s, a) => { if (_started) Engine.venetium_w10m_app_state(0); Ui(() => KeepRunning()); };

            // the engine presents into this panel; the pointer it wants is the object's own
            Engine.venetium_w10m_set_panel(Marshal.GetIUnknownForObject(Panel));

            ApplicationData data = ApplicationData.Current;
            string profile = System.IO.Path.Combine(data.LocalFolder.Path, "profile");
            // "apagar cookies e dados dos sites": done here, before the engine holds the profile's files
            if (data.LocalSettings.Values["wipe"] is bool && (bool)data.LocalSettings.Values["wipe"])
            {
                string cache = System.IO.Path.Combine(data.LocalCacheFolder.Path, "Cache");
                bool done = await Task.Run(() =>
                {
                    try
                    {
                        if (System.IO.Directory.Exists(profile)) System.IO.Directory.Delete(profile, true);
                        if (System.IO.Directory.Exists(cache)) System.IO.Directory.Delete(cache, true);
                        return true;
                    }
                    catch (Exception ex) { Log.Write("navegador: apagar dados " + ex.Message); return false; }
                });
                if (done) { data.LocalSettings.Values.Remove("wipe"); Log.Write("navegador: dados dos sites apagados"); }
            }
            if (data.LocalSettings.Values["wipecache"] is bool)
            {
                data.LocalSettings.Values.Remove("wipecache");
                await Task.Run(() =>
                {
                    foreach (string dir in new[] { System.IO.Path.Combine(data.LocalCacheFolder.Path, "Cache"), System.IO.Path.Combine(profile, "Code Cache"), System.IO.Path.Combine(profile, "GPUCache") })
                        try { if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true); }
                        catch (Exception ex) { Log.Write("navegador: apagar guardados " + ex.Message); }
                });
            }
            System.IO.Directory.CreateDirectory(profile);
            bool jit = Engine.CanJit();
            string url = _pendingUrl == null ? string.Empty : Browser.Resolve(_pendingUrl);
            _pendingUrl = null;
            int w = Math.Max(_roomW, (int)(Room.ActualWidth * _raw + 0.5));
            int h = Math.Max(_roomH, (int)(Room.ActualHeight * _raw + 0.5));
            string dark = Browser.Dark ? " --force-dark-mode" : string.Empty;
            string switches = "--vw-ui=shell --force-device-scale-factor=" + Browser.PageScale + dark + Browser.Tuning + " " + SiteConfig.Switches;
            Log.Write("navegador: arranque " + w + "x" + h + (Browser.IsLowRam ? " (pouca memória)" : string.Empty) + " " + (switches.Length > 600 ? switches.Substring(0, 600) + "..." : switches));
            _started = Engine.Start(Package.Current.InstalledLocation.Path, profile, System.IO.Path.Combine(data.LocalCacheFolder.Path, "Cache"), data.TemporaryFolder.Path, w, h, _raw, jit, switches, url);
            if (!_started) { Fatal(Rocka.Lang.L("O motor não arrancou.")); return; }
            _slow = !jit;
            PushSize();
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            t.Tick += (s, a) => { if (_stopped) t.Stop(); else Tick(); };
            t.Start();
        }

        // without interop unlock the phone refuses the engine its fast JavaScript, and pages move much slower: said, or it looks like a fault
        private bool _slow;

        private void SayWhySlow()
        {
            var kept = ApplicationData.Current.LocalSettings.Values;
            if (kept["slowSaid"] is bool) return;
            kept["slowSaid"] = true;
            ShowNotice("Este telemóvel não tem interop unlock: o JavaScript rápido está desligado e as páginas andam mais devagar.");
        }

        private void WireEvents()
        {
            Engine.OnTabState = (id, url, title, progress, loading, back, forward) => Ui(() => TabState(id, url, title, progress, loading, forward));
            Engine.OnTabOpened = id => Ui(() => FindOrAdd(id));
            Engine.OnTabClosed = id => Ui(() => TabClosed(id));
            Engine.OnTabSelected = id => Ui(() => Select(FindOrAdd(id)));
            Engine.OnFullscreen = on => Ui(() => SetFullscreen(on));
            Engine.OnLaunchUri = u => Ui(async () => { Uri uri; if (Uri.TryCreate(u, UriKind.Absolute, out uri)) await Launcher.LaunchUriAsync(uri); });
            Engine.OnClipboard = text => Ui(() =>
            {
                DataPackage p = new DataPackage();
                p.SetText(text);
                Clipboard.SetContent(p);
            });
            Engine.OnLine = line => Ui(() => DownloadLine(line));
            Engine.OnDownloadDone = (path, mime) => Ui(() => { if (!HoldFinished(path)) SaveDownload(path); });
            Engine.OnDialog = (id, kind, message, text) => { if (!TakeAnswer(id, kind, message, text)) Ui(() => ShowDialog(id, kind, message, text)); };
            Engine.OnFileChooser = (id, accept, multiple, mode) => Ui(() => ChooseFile(id, multiple, mode));
        }

        private void Tick()
        {
            try
            {
                if (Engine.Stopped()) { EngineStopped(); return; }
                if (!_firstFrame && Engine.venetium_w10m_presented_frames() > 0)
                {
                    _firstFrame = true;
                    if (!Browser.IsSite) SetUpMedia();
                    if (!Browser.IsSite || SiteConfig.Name == "Galeria") { WatchDownloads(); SaveUnsaved(); }   // once the page is there: nothing of it slows the start
                    Log.Write("navegador: primeira imagem, a apresentar " + Engine.venetium_w10m_presenting());
                }
                if (_slow && _firstFrame && Splash.Visibility != Visibility.Visible) { _slow = false; SayWhySlow(); }
                if (Splash.Visibility == Visibility.Visible && _firstFrame && _current != null && !_current.IsBlank && !_loading) Splash.Visibility = Visibility.Collapsed;
                if (TextInputChanged(Engine.venetium_w10m_text_input_state())) FollowTextInput();
            }
            catch (Exception ex) { Log.Write("tick: " + ex.Message); }
        }

        // the room is measured on the container, in device pixels
        private void PushSize()
        {
            int w = (int)(Room.ActualWidth * _raw + 0.5), h = (int)(Room.ActualHeight * _raw + 0.5);
            if (w <= 0 || h <= 0 || (w == _roomW && h == _roomH)) return;
            _roomW = w;
            _roomH = h;
            if (_started) Engine.venetium_w10m_resize(w, h);
        }

        // ---- tabs ----

        private Tab FindOrAdd(int id)
        {
            Tab t = _tabs.FirstOrDefault(x => x.Id == id);
            if (t != null) return t;
            t = new Tab { Id = id };
            _tabs.Add(t);
            UpdateTabCount();
            if (_current == null) Select(t);
            return t;
        }

        // the start page (shortcuts, recent pages) only once Google has been reached: at launch the dark screen stays until Google is drawn,
        // instead of the links showing for a moment and Google replacing them
        private bool _homeReached;

        // the answer of a sign-in one of our apps asked for (Common\ContaGoogle.cs, Return): it goes back to that app, and its tab closes. Only the app that asked can use it.
        private static readonly System.Text.RegularExpressions.Regex Answer = new System.Text.RegularExpressions.Regex(@"^http://127\.0\.0\.1:53682/(rocka-[a-z0-9]{2,20})\?([^#\s]+)");
        private static readonly System.Text.RegularExpressions.Regex State = new System.Text.RegularExpressions.Regex(@"[?&]state=([A-Za-z0-9_\-]{20,})");
        /// <summary>An app asked for Google's page: only the answer to this question goes back, and once. Kept on the disk, as Metro may be closed in the middle.</summary>
        internal static void SignInAsked(string url)
        {
            if (!url.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", StringComparison.Ordinal) || url.IndexOf(Uri.EscapeDataString("http://127.0.0.1:53682/"), StringComparison.OrdinalIgnoreCase) < 0) return;
            var m = State.Match(url); if (m.Success) ApplicationData.Current.LocalSettings.Values["entrar"] = m.Groups[1].Value;
        }
        private static bool SignIn(string url) { return url.StartsWith("https://accounts.google.com/", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://127.0.0.1:53682/", StringComparison.Ordinal); }
        private string _answered;
        private bool HandBack(int id, string url)
        {
            var m = Answer.Match(url);
            if (!m.Success) return false;
            if (_answered == url) return true;   // the same tab, saying it again
            var state = State.Match(url); string asked = ApplicationData.Current.LocalSettings.Values["entrar"] as string;
            if (!state.Success || asked == null || state.Groups[1].Value != asked) return false;   // no app of ours asked for this
            ApplicationData.Current.LocalSettings.Values.Remove("entrar");
            _answered = url;
            var go = HandBackAsync(id, new Uri(m.Groups[1].Value + ":entrar-google?" + m.Groups[2].Value));
            return true;
        }
        private async Task HandBackAsync(int id, Uri to)
        {
            // first the tab: once the other app is in front, this one may stop
            if (_started) Engine.venetium_w10m_tab_close(id);
            bool ok = false;
            try { ok = await Launcher.LaunchUriAsync(to); } catch (Exception) { }
            if (!ok) ShowNotice(Rocka.Lingua.T("Não consegui voltar à app. Abre-a tu e toca outra vez em entrar.", "I could not go back to the app. Open it yourself and touch sign in again."));
        }

        private void TabState(int id, string url, string title, float progress, bool loading, bool forward)
        {
            if (HandBack(id, url)) return;
            Tab t = FindOrAdd(id);
            if (url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)) url = t.Url;   // an order to the page (MainPage.Page.cs), not a place
            if (t == _current && t.Url != url) ClosePageBars();
            t.Url = url;
            t.Unloaded = progress < 0;
            if (!t.IsBlank) _homeReached = true;
            if (_arriving != null && (!t.IsBlank || (DateTime.UtcNow - _arrivingAt).TotalSeconds > 10)) _arriving = null;
            t.Title = title;
            if (Browser.IsSite && !loading) SiteTile.Note(title, url);   // a site app: its latest pages (conversations) on the live tile
            t.CanForward = forward;
            t.Loading = loading && progress < 1;
            if (_pendingUrl != null && t == _current)
            {
                string go = _pendingUrl;
                _pendingUrl = null;
                Engine.venetium_w10m_tab_navigate(id, Engine.U8(Browser.Resolve(go)));
                return;
            }
            if (t != _current) return;
            _loading = loading && progress < 0.6f;
            bool on = loading && progress >= 0 && progress < 1;
            Progress.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) Progress.Value = Math.Max(5, progress * 100);
            if (!loading)
            {
                if (IsWeb(t.Url)) Greet();
                if (Browser.IsSite) SiteOffline();
                if (!SignIn(t.Url)) RecordRecent(t);   // the way into an account is not a place to come back to
                if (!SignIn(t.Url) && !Browser.IsSite && !t.IsBlank && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    Library.Visit(t.Url, t.Title);
                    Browser.LastUrl = t.Url;
                }
            }
            Refresh();
        }

        private void UpdateTabCount()
        {
            TabsCount.Text = _tabs.Count.ToString();
            TabsCountText.Text = _tabs.Count == 1 ? Rocka.Lang.L("1 aberto") : _tabs.Count + Rocka.Lang.L(" abertos");
        }

        // the start page: its empty states and the greeting
        private void UpdateStartEmpty()
        {
            SitesEmpty.Visibility = _sites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SitesHint.Visibility = _sites.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            RecentPanel.Visibility = _recents.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private static string GreetingNow()
        {
            int h = DateTime.Now.Hour;
            return h >= 6 && h < 13 ? "bom dia" : h >= 13 && h < 20 ? "boa tarde" : "boa noite";
        }

        // the newest first, one entry per address; searches and the site apps are left out
        private void RecordRecent(Tab t)
        {
            if (Browser.IsSite || t.IsBlank) return;
            string u = t.Url;
            if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase) || u.Contains("/search?") || u.Length > 600) return;   // the settings hold 8 KB in all
            string title = string.IsNullOrWhiteSpace(t.Title) ? t.Host : t.Title;
            if (_recents.Count > 0 && _recents[0].Url == u && _recents[0].Title == title) return;
            for (int i = _recents.Count - 1; i >= 0; i--) if (_recents[i].Url == u) _recents.RemoveAt(i);
            _recents.Insert(0, new Recent { Title = title, Url = u });
            while (_recents.Count > Browser.RecentMax) _recents.RemoveAt(_recents.Count - 1);
            Browser.SaveRecents(_recents);
        }

        private void TabClosed(int id)
        {
            Tab t = _tabs.FirstOrDefault(x => x.Id == id);
            if (t == null) return;
            int i = _tabs.IndexOf(t);
            _tabs.Remove(t);
            UpdateTabCount();
            if (t != _current) return;
            _current = null;
            if (_tabs.Count > 0) ShowTab(_tabs[Math.Min(i, _tabs.Count - 1)]);
            else Engine.venetium_w10m_tab_create(Engine.U8(Browser.IsSite ? SiteConfig.Url : "about:blank"), 1);
        }

        private void Select(Tab t)
        {
            if (_current != t) ClosePageBars();
            _current = t;
            foreach (Tab x in _tabs) x.Active = x == t;
            TabsSheet.Visibility = Visibility.Collapsed;
            Refresh();
        }

        private void ShowTab(Tab t)
        {
            Engine.venetium_w10m_tab_select(t.Id);
            Select(t);
        }

        private void Refresh()
        {
            if (_current == null) return;
            FollowSound();
            Start.Visibility = _current.IsBlank && _pendingUrl == null && _arriving == null && !Browser.IsSite ? Visibility.Visible : Visibility.Collapsed;
            if (Browser.AtHome != (Start.Visibility == Visibility.Visible)) Browser.AtHome = !Browser.AtHome;
            if (Start.Visibility == Visibility.Visible) Greeting.Text = GreetingNow();
            BackButton.Opacity = _current.IsBlank ? 0.4 : 1;
            bool fav = !_current.IsBlank && Library.IsFavorite(_current.Url);
            StarButton.Content = fav ? "" : "";
            StarButton.Foreground = Browser.Resource(fav ? "Brand" : "Ink");
            StarButton.Opacity = _current.IsBlank ? 0.4 : 1;
            if (Address.FocusState == FocusState.Unfocused) Address.Text = _current.IsBlank ? string.Empty : _current.Host;
        }

        // a tap before the engine is up waits for its first tab
        private void Go(string text)
        {
            if (_stopped) { Fatal(Rocka.Lang.L(StoppedText)); return; }
            SayIfOffline();
            Start.Visibility = Visibility.Collapsed;
            if (_current == null) { _pendingUrl = text; return; }
            Engine.venetium_w10m_tab_navigate(_current.Id, Engine.U8(Browser.Resolve(text)));
        }

        public void OpenFromTile(string url)
        {
            CloseSheets();   // or it would open behind them
            if (url.EndsWith(ReadingMark, StringComparison.Ordinal)) { var ignore = ReadAsync(url.Substring(0, url.Length - ReadingMark.Length)); return; }
            if (_stopped) { Fatal(Rocka.Lang.L(StoppedText)); return; }
            SayIfOffline();
            _arriving = url; _arrivingAt = DateTime.UtcNow;
            if (_started && Engine.venetium_w10m_open_url(Engine.U8(Browser.Resolve(url))) == 1) return;
            _pendingUrl = url;
        }

        // ---- input ----

        private void WireInput()
        {
            Input.ManipulationMode = ManipulationModes.None;
            Input.PointerPressed += (s, e) => { Input.CapturePointer(e.Pointer); OnPointer(e, 0); e.Handled = true; };
            Input.PointerMoved += (s, e) => { OnPointer(e, 1); e.Handled = true; };
            Input.PointerReleased += (s, e) => { OnPointer(e, 2); Input.ReleasePointerCapture(e.Pointer); e.Handled = true; };
            Input.PointerCanceled += (s, e) => { OnPointer(e, 3); e.Handled = true; };
            Input.PointerCaptureLost += (s, e) => OnPointer(e, 3);
        }

        private void ToFrame(Windows.Foundation.Point p, out int x, out int y)
        {
            x = Math.Max(0, Math.Min(_roomW - 1, (int)(p.X * _raw)));
            y = Math.Max(0, Math.Min(_roomH - 1, (int)(p.Y * _raw)));
        }

        // straight to the engine, from inside the event: a touch that waits arrives late and in bursts, and the scroll jerks
        private void OnPointer(PointerRoutedEventArgs e, int state)
        {
            if (!_started || _roomW <= 0) return;
            PointerPoint point = e.GetCurrentPoint(Input);
            int x, y;
            ToFrame(point.Position, out x, out y);
            uint id = e.Pointer.PointerId;
            if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse)
            {
                int message = state == 0 ? 0x201 : state == 1 ? 0x200 : 0x202;
                Engine.venetium_w10m_input_mouse(message, x, y);
                return;
            }
            Point2 last;
            bool known = _fingers.TryGetValue(id, out last);
            if (state != 0 && !known) return;
            long now = Stopwatch.GetTimestamp();
            if (state == 1)
            {
                // a resting finger is reported over and over; pages take any move for a drag
                HoldMove(x, y);
                if (Math.Abs(x - last.X) + Math.Abs(y - last.Y) < 3) return;
                ulong current = point.Timestamp;
                IList<PointerPoint> points = e.GetIntermediatePoints(Input);
                for (int i = points.Count - 1; i >= 0; i--)
                {
                    PointerPoint earlier = points[i];
                    if (earlier.Timestamp >= current) continue;
                    int ex, ey;
                    ToFrame(earlier.Position, out ex, out ey);
                    long age = (long)(current - earlier.Timestamp) * Stopwatch.Frequency / 1000000;
                    Engine.venetium_w10m_input_touch((int)id, 1, ex, ey, now - age);
                }
            }
            _fingers[id] = new Point2 { X = x, Y = y };
            Engine.venetium_w10m_input_touch((int)id, state, x, y, now);
            if (state >= 2) { _fingers.Remove(id); HoldStop(); }
            else if (state == 0) HoldStart(id, x, y);
        }

        private void SendKey(int key)
        {
            if (!_started) return;
            Engine.venetium_w10m_input_key(key, 1, 0);
            Engine.venetium_w10m_input_key(key, 0, 0);
        }

        private void WireKeyboard()
        {
            Sink.LostFocus += (s, e) =>
            {
                Sink.IsTabStop = false;
                if (!_typing) return;
                _typing = false;
                Engine.venetium_w10m_set_keyboard_inset(0);
            };
            // the keyboard edits the box; each change goes to the engine and the box is emptied, so the next one is a clean delta
            Sink.TextChanged += (s, e) =>
            {
                if (_clearing || Sink.Text.Length == 0) return;
                string typed = Sink.Text;
                if (_typing) Engine.venetium_w10m_input_text(typed, typed.Length);
                _clearing = true;
                Sink.Text = string.Empty;
                _clearing = false;
            };
            Sink.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((s, e) =>
            {
                if (!_typing) return;
                int code = (int)e.Key;
                if (code == 8 || code == 9 || code == 13 || code == 27 || (code >= 33 && code <= 40) || code == 46)
                {
                    SendKey(code);
                    e.Handled = true;
                }
            }), true);
            InputPane pane = InputPane.GetForCurrentView();
            // the engine insets the page itself, so the system is told it need not move anything, but only while the page is being typed into:
            // for the address bar the system's own move is what lifts the bar above the keyboard
            pane.Showing += (s, e) =>
            {
                e.EnsuredFocusedElementInView = Browser.IsSite || FocusManager.GetFocusedElement() == Sink;
                double height = e.OccludedRect.Height;
                Ui(() => ReportKeyboard(height));
            };
            pane.Hiding += (s, e) =>
            {
                e.EnsuredFocusedElementInView = Browser.IsSite || _typing;
                Ui(() => ReportKeyboard(0));
            };
        }

        private void ReportKeyboard(double height)
        {
            if (!_started) return;
            if (Browser.IsSite)
            {
                // the page itself gets shorter: the engine's inset only covers its foot, and a site that keeps its box there
                // (Claude, ChatGPT) left it under the keyboard
                Room.UpdateLayout();   // the height must be the one that goes with the margin it has now
                double foot = Room.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0)).Y + Room.ActualHeight + Room.Margin.Bottom;
                double taken = height > 0 ? Math.Max(0, foot - (Window.Current.Bounds.Height - height)) : 0;
                if (Math.Abs(Room.Margin.Bottom - taken) > 0.5) Room.Margin = new Thickness(0, 0, 0, taken);
                if (taken > 0) WatchKeyboard();
                return;
            }
            int pixels = 0;
            if (height > 0 && FocusManager.GetFocusedElement() == Sink)
            {
                double bottom = Room.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0)).Y + Room.ActualHeight;
                double top = Window.Current.Bounds.Height - height;
                pixels = (int)(Math.Max(0, bottom - top) * _raw + 0.5);
            }
            Engine.venetium_w10m_set_keyboard_inset(pixels);
        }

        private DispatcherTimer _keyboardTimer;
        private int _keyboardAway;
        private bool _keyboardSeen;

        // the phone does not always say that the keyboard left (screen off, another app, a picker): while the page is short, it looks for
        // itself. "None" is believed at once only from a phone that did say it took room; otherwise only when nothing is being typed.
        private void WatchKeyboard()
        {
            if (_keyboardTimer == null)
            {
                _keyboardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _keyboardTimer.Tick += (s, e) =>
                {
                    if (Room.Margin.Bottom == 0) { _keyboardTimer.Stop(); return; }
                    if (InputPane.GetForCurrentView().OccludedRect.Height >= 1) { _keyboardSeen = true; _keyboardAway = 0; return; }
                    _keyboardAway++;
                    if (_keyboardSeen ? _keyboardAway < 2 : _keyboardAway < 5 || _typing) return;
                    _keyboardTimer.Stop();
                    Room.Margin = new Thickness(0);
                };
            }
            _keyboardAway = 0;
            _keyboardSeen = false;
            _keyboardTimer.Start();
        }

        private bool TextInputChanged(uint state)
        {
            uint kind = state & 0x7f;
            bool wanted = kind != 0 && (state & 0x80) != 0;
            if (wanted && (state >> 8) != _lastTextSerial) return true;
            if (!wanted && _typing) return true;
            return _typing && (int)kind != _sinkKind;
        }

        private async void FollowTextInput()
        {
            uint state = Engine.venetium_w10m_text_input_state();
            int kind = (int)(state & 0x7f);
            bool wanted = kind != 0 && (state & 0x80) != 0;
            uint serial = state >> 8;
            InputPane pane = InputPane.GetForCurrentView();
            if (wanted && serial != _lastTextSerial)
            {
                _lastTextSerial = serial;
                _typing = true;
                ApplyInputKind(kind);
                Sink.IsTabStop = true;
                Sink.Focus(FocusState.Programmatic);
                pane.TryShow();
                if (pane.OccludedRect.Height > 0) ReportKeyboard(pane.OccludedRect.Height);
                try
                {
                    DataPackageView clip = Clipboard.GetContent();
                    if (clip.Contains(StandardDataFormats.Text)) Engine.venetium_w10m_clipboard_phone_text(Engine.U8(await clip.GetTextAsync()));
                }
                catch (Exception) { }
            }
            else if (!wanted && _typing)
            {
                _typing = false;
                pane.TryHide();
            }
            else if (_typing && kind != _sinkKind)
            {
                ApplyInputKind(kind);
            }
        }

        private void ApplyInputKind(int kind)
        {
            if (kind == _sinkKind) return;
            _sinkKind = kind;
            InputScopeNameValue value = InputScopeNameValue.Default;
            switch (kind)
            {
                case 2: value = InputScopeNameValue.Password; break;
                case 3: value = InputScopeNameValue.Search; break;
                case 4: value = InputScopeNameValue.EmailSmtpAddress; break;
                case 5: value = InputScopeNameValue.Number; break;
                case 6: value = InputScopeNameValue.TelephoneNumber; break;
                case 7: value = InputScopeNameValue.Url; break;
            }
            InputScope scope = new InputScope();
            InputScopeName name = new InputScopeName();
            name.NameValue = value;
            scope.Names.Add(name);
            Sink.InputScope = scope;
        }

        // ---- what pages ask for ----

        private async void ShowDialog(int id, int kind, string message, string text)
        {
            TextBox box = new TextBox { Text = text ?? string.Empty };
            ContentDialog d = new ContentDialog { Title = _current != null ? _current.Host : Rocka.Lang.L("Página"), PrimaryButtonText = "ok" };
            StackPanel body = new StackPanel();
            body.Children.Add(new TextBlock { Text = message ?? string.Empty, TextWrapping = TextWrapping.Wrap });
            if (kind == 2) body.Children.Add(box);
            d.Content = body;
            if (kind != 0) d.SecondaryButtonText = Rocka.Lang.L("cancelar");
            bool ok;
            try { ok = await d.ShowAsync() == ContentDialogResult.Primary; }
            catch (Exception) { ok = false; }
            Engine.venetium_w10m_dialog_reply(id, ok ? 1 : 0, Engine.U8(kind == 2 ? box.Text : string.Empty));
        }

        // a picked file is copied where the engine can read it
        private async void ChooseFile(int id, bool multiple, int mode)
        {
            List<string> paths = new List<string>();
            try
            {
                if (mode == 0)
                {
                    FileOpenPicker p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                    // the Galeria's are photographs and films: asked for by kind, the phone shows its albums and not a list of files
                    if (SiteConfig.Name == "Galeria") { p.ViewMode = PickerViewMode.Thumbnail; foreach (string t in new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".dng", ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".3gp", ".mkv" }) p.FileTypeFilter.Add(t); }
                    else p.FileTypeFilter.Add("*");
                    IEnumerable<StorageFile> files = multiple ? (IEnumerable<StorageFile>)await p.PickMultipleFilesAsync() : new[] { await p.PickSingleFileAsync() };
                    foreach (StorageFile f in files.Where(x => x != null))
                    {
                        StorageFile copy = await f.CopyAsync(ApplicationData.Current.TemporaryFolder, f.Name, NameCollisionOption.GenerateUniqueName);
                        paths.Add(copy.Path);
                    }
                }
            }
            catch (Exception ex) { Log.Write("ficheiro: " + ex.Message); }
            Engine.venetium_w10m_file_reply(id, Engine.U8(string.Join("\n", paths)));
        }

        private async void SaveDownload(string path)
        {
            string name = System.IO.Path.GetFileName(path);
            StorageFile half = null;
            Browser.SetUnsaved(name, true);
            _saving++;
            KeepRunning();
            try
            {
                StorageFile source = await StorageFile.GetFileFromPathAsync(path);
                // a photograph of the Galeria goes where the phone's own photographs are, for every app to see; its .zip and the rest stay in Transferências
                bool picture = SiteConfig.Name == "Galeria" && (source.ContentType.StartsWith("image/", StringComparison.Ordinal) || source.ContentType.StartsWith("video/", StringComparison.Ordinal)
                    || ".heic .heif .webp .dng .mkv .mov .mp4".Split(' ').Contains(source.FileType.ToLowerInvariant()));   // kinds the phone has no name for
                StorageFolder chosen = picture ? null : await ChosenFolderAsync();
                StorageFile dest = chosen != null ? await chosen.CreateFileAsync(source.Name, CreationCollisionOption.GenerateUniqueName) : picture ? await KnownFolders.SavedPictures.CreateFileAsync(source.Name, CreationCollisionOption.GenerateUniqueName)
                    : await DownloadsFolder.CreateFileAsync(source.Name, CreationCollisionOption.GenerateUniqueName);
                half = dest;
                await source.CopyAndReplaceAsync(dest);
                half = null;
                Browser.SetUnsaved(name, false);
                try { await source.DeleteAsync(StorageDeleteOption.PermanentDelete); }   // the person's is in Transferências now
                catch (Exception ex) { Log.Write("transferencia: " + ex.Message); }
                // kept reachable for "abrir" later: the downloads folder is not open to the app by path
                string token = null;
                try { token = Windows.Storage.AccessCache.StorageApplicationPermissions.FutureAccessList.Add(dest); }
                catch (Exception ex) { Log.Write("transferencia: lista de acesso " + ex.Message); }
                Library.Downloaded(token != null ? FileMark + token : string.Empty, dest.Name);
                if (token != null) ShowNotice(Rocka.Lang.L("Transferido: ") + dest.Name + " " + Rocka.Lang.L("· toca para abrir"), () => OpenDownload(FileMark + token));
                else ShowNotice(Rocka.Lang.L("Transferido: ") + dest.Name);
            }
            catch (Exception ex)
            {
                Log.Write("transferencia: " + ex);
                ShowNotice(Rocka.Lang.L("A transferência não foi guardada:") + " " + Rocka.Falhas.Say(ex));
                try { if (half != null) await half.DeleteAsync(); } catch (Exception) { }
            }
            finally { _saving--; KeepRunning(); }
        }

        private Action _noticeAction;

        private void Notice_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Action a = _noticeAction;
            _noticeAction = null;
            Notice.Visibility = Visibility.Collapsed;
            if (a != null) a();
        }

        private int _noticeSerial;

        private async void ShowNotice(string text, Action onTap = null, bool stay = false)
        {
            _noticeAction = onTap;
            Notice.IsHitTestVisible = onTap != null;   // a plain notice never takes the page's touches
            int serial = ++_noticeSerial;
            NoticeText.Text = text;
            Notice.Visibility = Visibility.Visible;
            if (stay) return;
            await Task.Delay(5000);
            if (serial == _noticeSerial) Notice.Visibility = Visibility.Collapsed;
        }

        // ---- bar ----

        private bool GoBack()
        {
            if (HoldShade.Visibility == Visibility.Visible) { HoldShade.Visibility = Visibility.Collapsed; return true; }
            if (ReaderSheet.Visibility == Visibility.Visible) { ReaderSheet.Visibility = Visibility.Collapsed; return true; }
            if (SettingsSheet.Visibility == Visibility.Visible) { SettingsSheet.Visibility = Visibility.Collapsed; return true; }
            if (ListSheet.Visibility == Visibility.Visible && _list == Lists.Favorites && _folder.Length > 0) { OpenFolder(string.Empty); return true; }
            if (ListSheet.Visibility == Visibility.Visible) { ListSheet.Visibility = Visibility.Collapsed; return true; }
            if (MenuShade.Visibility == Visibility.Visible) { MenuShade.Visibility = Visibility.Collapsed; return true; }
            if (TabsSheet.Visibility == Visibility.Visible) { TabsSheet.Visibility = Visibility.Collapsed; return true; }
            if (InputPane.GetForCurrentView().OccludedRect.Height > 0) { InputPane.GetForCurrentView().TryHide(); return true; }
            if (FindBar.Visibility == Visibility.Visible) { FindClose(); return true; }
            if (SelectBar.Visibility == Visibility.Visible) { SelectClose(); return true; }
            return _started && Engine.venetium_w10m_back_button() == 1;
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (GoBack()) e.Handled = true;
        }

        private void Back_Click(object sender, RoutedEventArgs e) { GoBack(); }

        private void Address_GotFocus(object sender, RoutedEventArgs e)
        {
            if (_current != null && !_current.IsBlank) Address.Text = _current.Url;
            Address.SelectAll();
            AddressFrame.BorderBrush = Browser.Resource("Brand");
        }

        private void Address_LostFocus(object sender, RoutedEventArgs e)
        {
            AddressFrame.BorderBrush = Browser.Resource("Hairline");
            Refresh();
        }

        // the start page's search card: the address bar does the typing
        private void StartSearch_Click(object sender, RoutedEventArgs e)
        {
            Address.Focus(FocusState.Programmatic);
            InputPane.GetForCurrentView().TryShow();
        }

        private void Recent_Click(object sender, ItemClickEventArgs e)
        {
            Recent r = e.ClickedItem as Recent;
            if (r != null) Go(r.Url);
        }

        private void ClearRecents_Click(object sender, RoutedEventArgs e)
        {
            _recents.Clear();
            Browser.SaveRecents(_recents);
        }

        private void Address_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || string.IsNullOrWhiteSpace(Address.Text)) return;
            e.Handled = true;
            Go(Address.Text.Trim());
            // the keyboard only really goes down when the box loses its focus for good: switched off for an instant, it does
            Address.IsEnabled = false;
            Address.IsEnabled = true;
            InputPane.GetForCurrentView().TryHide();
        }

        private void Tabs_Click(object sender, RoutedEventArgs e)
        {
            TabsSheet.Visibility = TabsSheet.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (TabsSheet.Visibility == Visibility.Visible)
            {
                var size = Dispatcher.RunIdleAsync(_ => { ItemsWrapGrid g = TabList.ItemsPanelRoot as ItemsWrapGrid; if (g != null && TabList.ActualWidth > 0) g.ItemWidth = Math.Floor((TabList.ActualWidth - 16) / 2); });
            }
        }

        private void NewTab_Click(object sender, RoutedEventArgs e)
        {
            TabsSheet.Visibility = Visibility.Collapsed;
            if (!_started) return;
            if (_stopped) { ShowNotice(Rocka.Lang.L(StoppedText)); return; }
            int id = Engine.venetium_w10m_tab_create(Engine.U8("about:blank"), 1);
            if (id > 0) Select(FindOrAdd(id));
        }

        private void Tab_Click(object sender, ItemClickEventArgs e)
        {
            Tab t = e.ClickedItem as Tab;
            if (t != null) ShowTab(t);
        }

        private void CloseTab_Click(object sender, RoutedEventArgs e)
        {
            Tab t = (sender as FrameworkElement).DataContext as Tab;
            if (t != null && _started) Engine.venetium_w10m_tab_close(t.Id);
        }

        private void Site_Click(object sender, ItemClickEventArgs e)
        {
            Site s = e.ClickedItem as Site;
            if (s != null) Go(s.Url);
        }

        // holding a shortcut removes it
        private async void Sites_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != HoldingState.Started) return;
            Site s = (e.OriginalSource as FrameworkElement)?.DataContext as Site;
            if (s == null) return;
            ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("Remover ") + s.Name + "?", PrimaryButtonText = Rocka.Lang.L("remover"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            _sites.Remove(s);
            Browser.SaveSites(_sites);
        }

        // ---- menu ----

        private void Menu_Click(object sender, RoutedEventArgs e)
        {
            if (MenuShade.Visibility == Visibility.Visible) { MenuShade.Visibility = Visibility.Collapsed; return; }   // the same three dots close it
            SizeText.Text = Rocka.Lang.L("tamanho do texto: ") + Rocka.Lang.L(Browser.ScaleNames[Browser.ScaleIndex]);
            DesktopText.Text = _desktop ? "ver site móvel" : "ver site de computador";
            FavoriteText.Text = _current != null && !_current.IsBlank && Library.IsFavorite(_current.Url) ? "tirar dos favoritos" : "adicionar aos favoritos";
            ReloadText.Text = _current != null && _current.Loading ? Rocka.Lang.L("parar") : Rocka.Lang.L("atualizar a página");
            SoundText.Text = Rocka.Lang.L(SoundHere ? "som com o ecrã bloqueado: sim" : "som com o ecrã bloqueado: não");
            ForwardButton.Opacity = _current != null && _current.CanForward ? 1 : 0.4;
            MenuShade.Visibility = Visibility.Visible;
        }

        private void Shade_Tapped(object sender, TappedRoutedEventArgs e) { MenuShade.Visibility = Visibility.Collapsed; }

        private void Forward_Click(object sender, RoutedEventArgs e)
        {
            if (_current != null && _current.CanForward) Engine.venetium_w10m_tab_forward(_current.Id);
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            if (_current.Loading) Engine.venetium_w10m_tab_stop(_current.Id); else Engine.venetium_w10m_tab_reload(_current.Id);
        }

        private void Home_Click(object sender, RoutedEventArgs e)
        {
            if (_current != null) Engine.venetium_w10m_tab_navigate(_current.Id, Engine.U8(Browser.IsSite ? SiteConfig.Url : Browser.HomeUrl));
        }

        private void AddSite_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || _current.IsBlank) return;
            if (_sites.Any(s => Browser.Host(s.Url) == _current.Host)) return;
            _sites.Add(new Site { Name = _current.Host, Url = _current.Url });
            Browser.SaveSites(_sites);
        }

        // a tile that opens the site directly, the way a web app sits on Start
        private async void Pin_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || _current.IsBlank) return;
            string id = "s" + Math.Abs(_current.Host.GetHashCode());
            SecondaryTile tile = new SecondaryTile(id, _current.Host, _current.Url, new Uri("ms-appx:///Assets/Square150x150Logo.png"), TileSize.Default);
            tile.VisualElements.ShowNameOnSquare150x150Logo = true;
            await tile.RequestCreateAsync();
        }

        // the size takes effect when the app is opened again: the engine reads it once, at start
        private void Size_Click(object sender, RoutedEventArgs e)
        {
            Browser.ScaleIndex = (Browser.ScaleIndex + 1) % Browser.Widths.Length;
            SizeText.Text = Rocka.Lang.L("tamanho do texto: ") + Rocka.Lang.L(Browser.ScaleNames[Browser.ScaleIndex]);
            ShowNotice(Rocka.Lang.L("Tamanho do texto ") + Rocka.Lang.L(Browser.ScaleNames[Browser.ScaleIndex]) + Rocka.Lang.L(": fecha e abre a app para ficar ativo."));
        }

        // ---- reading mode ----

        // a link that ends like this is opened as an article (the Cortana's headlines use it)
        private const string ReadingMark = "#leitura";
        private string _readLater, _readUrl;
        private static readonly string[][] Themes =
        {
            new[] { "#FF111111", "#FFE6E6E6", "#FF9A9AA0" },
            new[] { "#FFF4ECD8", "#FF3B3126", "#FF8A7A63" },
            new[] { "#FFFFFFFF", "#FF1A1A1A", "#FF6E6E6E" }
        };

        private static Brush B(string hex)
        {
            uint v = Convert.ToUInt32(hex.Substring(1), 16);
            return new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v));
        }

        private int ReaderSize
        {
            get { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue("rsize", out v) && v is int ? (int)v : 19; }
            set { ApplicationData.Current.LocalSettings.Values["rsize"] = Math.Max(14, Math.Min(32, value)); }
        }

        private int ReaderTheme
        {
            get { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue("rtheme", out v) && v is int ? (int)v % Themes.Length : 0; }
            set { ApplicationData.Current.LocalSettings.Values["rtheme"] = value % Themes.Length; }
        }

        private Article _article;

        private async void Read_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            if (_current == null || _current.IsBlank) { ShowNotice("Abre primeiro uma página."); return; }
            await ReadAsync(_current.Url);
        }

        private async Task ReadAsync(string url)
        {
            _readUrl = url;
            _article = null;
            ReaderBody.Children.Clear();
            ReaderStatus.Text = "a preparar a leitura...";
            ApplyReaderTheme();
            ReaderSheet.Visibility = Visibility.Visible;
            try
            {
                Article a = await Reader.LoadAsync(url);
                if (_readUrl != url || ReaderSheet.Visibility != Visibility.Visible) return;
                if (a == null) { ReaderStatus.Text = "Não encontrei um artigo nesta página. Fecha e vê a página normal."; return; }
                _article = a;
                ReaderStatus.Text = string.Empty;
                BuildReader();
            }
            catch (Exception ex)
            {
                if (_readUrl == url) ReaderStatus.Text = Rocka.Lang.L("Não consegui carregar o artigo (") + ex.GetType().Name + ").";
            }
        }

        private void ApplyReaderTheme()
        {
            string[] t = Themes[ReaderTheme];
            ReaderSheet.Background = B(t[0]);
            ReaderStatus.Foreground = B(t[2]);
        }

        private void BuildReader()
        {
            Article a = _article;
            if (a == null) return;
            string[] t = Themes[ReaderTheme];
            int size = ReaderSize;
            Brush ink = B(t[1]), muted = B(t[2]);
            ReaderBody.Children.Clear();
            ReaderBody.Children.Add(new TextBlock { Text = a.Site.ToUpperInvariant() + " · " + a.Minutes + Rocka.Lingua.T(" min de leitura", " min read"), FontFamily = new FontFamily("Segoe UI"), FontSize = 13, Foreground = muted, Margin = new Thickness(0, 0, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis });
            ReaderBody.Children.Add(new TextBlock { Text = a.Title, FontFamily = new FontFamily("Segoe UI Semibold"), FontSize = size + 9, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18), LineHeight = (size + 9) * 1.2 });
            foreach (Piece p in a.Pieces)
            {
                switch (p.Kind)
                {
                    case "img":
                        Image img = new Image { Stretch = Stretch.Uniform, MaxHeight = 340, Margin = new Thickness(0, 6, 0, 16), HorizontalAlignment = HorizontalAlignment.Left };
                        Uri u;
                        if (Uri.TryCreate(p.Text, UriKind.Absolute, out u)) img.Source = new BitmapImage(u) { DecodePixelWidth = 480 };
                        ReaderBody.Children.Add(img);
                        break;
                    case "h":
                        ReaderBody.Children.Add(new TextBlock { Text = p.Text, FontFamily = new FontFamily("Segoe UI Semibold"), FontSize = size + 3, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 8) });
                        break;
                    case "q":
                        ReaderBody.Children.Add(new Border { BorderBrush = muted, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(14, 0, 0, 0), Margin = new Thickness(0, 4, 0, 16), Child = new TextBlock { Text = p.Text, FontFamily = new FontFamily("Segoe UI"), FontStyle = Windows.UI.Text.FontStyle.Italic, FontSize = size, Foreground = muted, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.5 } });
                        break;
                    case "li":
                        ReaderBody.Children.Add(new TextBlock { Text = "•  " + p.Text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 10), LineHeight = size * 1.5 });
                        break;
                    default:
                        ReaderBody.Children.Add(new TextBlock { Text = p.Text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16), LineHeight = size * 1.5 });
                        break;
                }
            }
            ReaderScroll.ChangeView(0, 0, null, true);
        }

        private void ReaderClose_Click(object sender, RoutedEventArgs e) { ReaderSheet.Visibility = Visibility.Collapsed; }
        private void ReaderSmaller_Click(object sender, RoutedEventArgs e) { ReaderSize -= 2; BuildReader(); }
        private void ReaderBigger_Click(object sender, RoutedEventArgs e) { ReaderSize += 2; BuildReader(); }
        private void ReaderTheme_Click(object sender, RoutedEventArgs e) { ReaderTheme += 1; ApplyReaderTheme(); BuildReader(); }

        // the page itself, as it is
        private void ReaderOpen_Click(object sender, RoutedEventArgs e)
        {
            ReaderSheet.Visibility = Visibility.Collapsed;
            if (_readUrl != null) Go(_readUrl);
        }

        private void Desktop_Click(object sender, RoutedEventArgs e)
        {
            _desktop = !_desktop;
            if (_started) Engine.venetium_w10m_set_desktop_mode(_desktop ? 1 : 0);
            if (_current != null && !_current.IsBlank) Engine.venetium_w10m_tab_reload(_current.Id);
        }

        private void Share_Click(object sender, RoutedEventArgs e)
        {
            _shareLink = null;
            if (_current != null && !_current.IsBlank) DataTransferManager.ShowShareUI();
        }

        private string _shareLink, _shareTitle;   // a held link, shared instead of the page

        private void OnShare(DataTransferManager sender, DataRequestedEventArgs e)
        {
            Uri held;
            if (_shareLink != null && Uri.TryCreate(_shareLink, UriKind.Absolute, out held))
            {
                e.Request.Data.Properties.Title = _shareTitle;
                e.Request.Data.SetWebLink(held);
                _shareLink = null;
                return;
            }
            if (_current == null || _current.IsBlank) return;
            e.Request.Data.Properties.Title = _current.Title;
            e.Request.Data.SetWebLink(new Uri(_current.Url));
        }

        // ---- favourites, history, downloads ----

        private const string FileMark = "fal:";
        private enum Lists { Favorites, History, Downloads }
        private Lists _list;

        private void Favorite_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            if (_current == null || _current.IsBlank) { ShowNotice(Rocka.Lang.L("Abre primeiro uma página.")); return; }
            bool on = Library.ToggleFavorite(_current.Url, _current.Title);
            ShowNotice(on ? Rocka.Lang.L("Adicionado aos favoritos.") : Rocka.Lang.L("Tirado dos favoritos."));
            Refresh();
        }

        private void Favorites_Click(object sender, RoutedEventArgs e) { OpenList(Lists.Favorites); }
        private void History_Click(object sender, RoutedEventArgs e) { OpenList(Lists.History); }
        private void Downloads_Click(object sender, RoutedEventArgs e) { OpenList(Lists.Downloads); }

        private List<Entry> Source()
        {
            return _list == Lists.Favorites ? Library.Favorites : _list == Lists.History ? Library.History : Library.Downloads;
        }

        private async void OpenList(Lists which)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            await Library.RetryAsync();
            _list = which;
            _folder = string.Empty;
            ListTitle.Text = Rocka.Lang.L(which == Lists.Favorites ? "favoritos" : which == Lists.History ? "histórico" : "transferências");
            ListFilter.Text = string.Empty;
            ListFilter.Visibility = which == Lists.Downloads ? Visibility.Collapsed : Visibility.Visible;
            GoingList.Visibility = which == Lists.Downloads ? Visibility.Visible : Visibility.Collapsed;
            ListSheet.Visibility = Visibility.Visible;
            FillList();
        }

        private void FillList()
        {
            string q = (ListFilter.Text ?? string.Empty).Trim();
            List<Entry> all = Source();
            bool fav = _list == Lists.Favorites;
            if (fav)
            {
                if (_folder.Length > 0 && !Library.Folders.Contains(_folder)) _folder = string.Empty;
                ListTitle.Text = _folder.Length > 0 ? _folder : Rocka.Lang.L("favoritos");
            }
            List<Entry> shown = q.Length == 0 && fav ? all.Where(x => x.IsFolder && _folder.Length == 0).Concat(all.Where(x => !x.IsFolder && Library.In(x) == _folder)).ToList()
                : q.Length == 0 ? all.ToList() : all.Where(x => (x.Title ?? string.Empty).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (x.Url ?? string.Empty).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            foreach (Entry x in shown) x.Dots = fav;
            foreach (Entry x in shown)
                x.Sub = x.IsFolder ? Items(all.Count(y => !y.IsFolder && y.Folder == x.Title)) : fav ? x.Host + (q.Length > 0 && Library.In(x).Length > 0 ? " · " + x.Folder : string.Empty) : Day(x.When) + " · " + x.When.ToString("HH:mm") + (_list == Lists.History ? " · " + x.Host : string.Empty);
            ListItems.ItemsSource = shown;
            ListCount.Text = Items(fav && _folder.Length > 0 && q.Length == 0 ? shown.Count : all.Count(x => !x.IsFolder));
            ListMore.Visibility = fav && !Library.Failed(all) ? Visibility.Visible : Visibility.Collapsed;
            ListClear.Visibility = fav || all.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ListEmpty.Visibility = shown.Count == 0 && !(_list == Lists.Downloads && _going.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
            ListEmpty.Text = q.Length > 0 ? Rocka.Lang.L("Nada encontrado.")
                : Library.Failed(all) ? Rocka.Lang.L("Não consegui ler esta lista agora. Ficou como estava; tenta outra vez.")
                : _folder.Length > 0 && fav ? Rocka.Lang.L("Esta pasta está vazia. Num favorito, toca nos três pontos e escolhe «pôr na pasta».")
                : _list == Lists.Favorites ? Rocka.Lang.L("Sem favoritos. Toca na estrela da barra para guardar a página aberta.")
                : _list == Lists.History ? Rocka.Lang.L("O histórico está vazio.")
                : Rocka.Lang.L("Ainda não transferiste nada.");
        }

        private static string Items(int n) { return n == 1 ? Rocka.Lang.L("1 item") : n + " " + Rocka.Lang.L("itens"); }

        private static string Day(DateTime d)
        {
            if (d.Date == DateTime.Today) return Rocka.Lang.L("hoje");
            if (d.Date == DateTime.Today.AddDays(-1)) return Rocka.Lang.L("ontem");
            return d.ToString("d MMM", Rocka.Lang.Dates);
        }

        private void ListFilter_TextChanged(object sender, TextChangedEventArgs e) { FillList(); }

        private void ListItem_Click(object sender, ItemClickEventArgs e)
        {
            Entry x = e.ClickedItem as Entry;
            if (x == null) return;
            if (_list == Lists.Downloads) { OpenDownload(x.Url); return; }
            if (x.IsFolder) { OpenFolder(x.Title); return; }
            ListSheet.Visibility = Visibility.Collapsed;
            Go(x.Url);
        }

        private async void OpenDownload(string url)
        {
            try
            {
                if (url == null || !url.StartsWith(FileMark, StringComparison.Ordinal)) return;
                StorageFile f = await Windows.Storage.AccessCache.StorageApplicationPermissions.FutureAccessList.GetFileAsync(url.Substring(FileMark.Length));
                if (!await Launcher.LaunchFileAsync(f, new LauncherOptions { DisplayApplicationPicker = false })) ShowNotice(Rocka.Lang.L("Nenhuma app abre este ficheiro."));
            }
            catch (Exception) { ShowNotice(Rocka.Lang.L("O ficheiro já não existe.")); }
        }

        private void Forget(Entry x)
        {
            if (x == null) return;
            Source().Remove(x);
            if (_list == Lists.Downloads && x.Url != null && x.Url.StartsWith(FileMark, StringComparison.Ordinal))
                try { Windows.Storage.AccessCache.StorageApplicationPermissions.FutureAccessList.Remove(x.Url.Substring(FileMark.Length)); } catch (Exception) { }
            Save();
            FillList();
            Refresh();
        }

        private void Save()
        {
            if (_list == Lists.Favorites) Library.SaveFavorites();
            else if (_list == Lists.History) Library.SaveHistory();
            else Library.SaveDownloads();
        }

        private void ListRemove_Click(object sender, RoutedEventArgs e) { if (_list == Lists.Favorites) EntryMenu(sender as FrameworkElement); else Forget((sender as FrameworkElement)?.DataContext as Entry); }

        private void ListItem_RightTapped(object sender, RightTappedRoutedEventArgs e) { EntryMenu(sender as FrameworkElement); }

        // a row's other actions: a new tab, copy, share (downloads: share the file)
        private void EntryMenu(FrameworkElement at)
        {
            Entry x = at?.DataContext as Entry;
            if (x == null) return;
            if (x.IsFolder) { FolderMenu(at, x); return; }
            MenuFlyout m = new MenuFlyout();
            if (_list != Lists.Downloads)
            {
                MenuFlyoutItem tab = new MenuFlyoutItem { Text = Rocka.Lang.L("abrir num separador novo") };
                tab.Click += (s, a) =>
                {
                    ListSheet.Visibility = Visibility.Collapsed;
                    if (!_started) return;
                    if (_stopped) { ShowNotice(Rocka.Lang.L(StoppedText)); return; }
                    int id = Engine.venetium_w10m_tab_create(Engine.U8(x.Url), 1);
                    if (id > 0) Select(FindOrAdd(id));
                };
                m.Items.Add(tab);
                MenuFlyoutItem copy = new MenuFlyoutItem { Text = Rocka.Lang.L("copiar endereço") };
                copy.Click += (s, a) => CopyText(x.Url);
                m.Items.Add(copy);
            }
            if (_list == Lists.Favorites) FavoriteItems(m, x);
            MenuFlyoutItem del = new MenuFlyoutItem { Text = Rocka.Lang.L("apagar") };
            del.Click += (s, a) => Forget(x);
            m.Items.Add(del);
            m.ShowAt(at);
        }

        private async void ListClear_Click(object sender, RoutedEventArgs e)
        {
            ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("Apagar tudo?"), Content = Rocka.Lang.L(_list == Lists.Downloads ? "Os ficheiros ficam na pasta Transferências; só a lista é apagada." : "Não dá para desfazer."), PrimaryButtonText = Rocka.Lang.L("apagar"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            if (_list == Lists.Downloads) foreach (Entry x in Library.Downloads) if (x.Url.StartsWith(FileMark, StringComparison.Ordinal)) try { Windows.Storage.AccessCache.StorageApplicationPermissions.FutureAccessList.Remove(x.Url.Substring(FileMark.Length)); } catch (Exception) { }
            Source().Clear();
            _folder = string.Empty;
            Save();
            FillList();
            Refresh();
        }

        // ---- address ----

        private void CopyText(string text, string said = "Endereço copiado.")
        {
            DataPackage p = new DataPackage();
            p.SetText(text ?? string.Empty);
            Clipboard.SetContent(p);
            ShowNotice(Rocka.Lang.L(said));
        }

        private void CopyAddress_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            if (_current != null && !_current.IsBlank) CopyText(_current.Url);
        }

        private async void PasteGo_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            try
            {
                DataPackageView v = Clipboard.GetContent();
                string text = v.Contains(StandardDataFormats.WebLink) ? (await v.GetWebLinkAsync()).ToString() : v.Contains(StandardDataFormats.Text) ? await v.GetTextAsync() : null;
                if (string.IsNullOrWhiteSpace(text)) { ShowNotice(Rocka.Lang.L("Não há nada copiado.")); return; }
                Go(text.Trim());
            }
            catch (Exception) { ShowNotice(Rocka.Lang.L("Não há nada copiado.")); }
        }

        // ---- settings ----

        private bool _settingUp;

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            _settingUp = true;
            if (EngineBox.Items.Count == 0) foreach (string[] en in Browser.Engines) EngineBox.Items.Add(en[0]);
            EngineBox.SelectedIndex = Browser.EngineIndex;
            if (LanguageBox.Items.Count == 0) foreach (string code in Browser.SiteLanguages) LanguageBox.Items.Add(Browser.LanguageName(code));
            LanguageBox.SelectedIndex = Math.Max(0, Array.IndexOf(Browser.SiteLanguages, Browser.SiteLanguage));
            FillLook();
            AdBlockSwitch.IsOn = Browser.AdBlockOn;
            OpenLastSwitch.IsOn = Browser.OpenLast;
            DesktopSwitch.IsOn = Browser.AlwaysDesktop;
            AboutText.Text = "Metro Browser " + Package.Current.Id.Version.Major + "." + Package.Current.Id.Version.Minor + "." + Package.Current.Id.Version.Build + " " + Rocka.Lang.L("· motor Venetium (Chromium), GPL-3.0");
            if (ThanksHost.Children.Count == 0)
            {
                ThanksHost.Children.Add(new TextBlock { Text = Rocka.Obrigado.Titulo, Style = (Style)Application.Current.Resources["SectionLabel"], Margin = new Thickness(0, 0, 0, 6) });
                ThanksHost.Children.Add(Rocka.Obrigado.Painel());
            }
            _settingUp = false;
            SettingsSheet.Visibility = Visibility.Visible;
        }

        private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_settingUp || LanguageBox.SelectedIndex < 0) return;
            Browser.SiteLanguage = Browser.SiteLanguages[LanguageBox.SelectedIndex];
            ShowNotice(Rocka.Lang.L("Fica ativo quando abrires a app de novo."));
        }

        private void EngineBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_settingUp || EngineBox.SelectedIndex < 0) return;
            Browser.EngineIndex = EngineBox.SelectedIndex;
        }

        private void AdBlockSwitch_Toggled(object sender, RoutedEventArgs e) { if (!_settingUp) Browser.AdBlockOn = AdBlockSwitch.IsOn; }
        private void OpenLastSwitch_Toggled(object sender, RoutedEventArgs e) { if (!_settingUp) Browser.OpenLast = OpenLastSwitch.IsOn; }

        private void DesktopSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            if (_settingUp) return;
            Browser.AlwaysDesktop = DesktopSwitch.IsOn;
            _desktop = DesktopSwitch.IsOn;
            if (_started) Engine.venetium_w10m_set_desktop_mode(_desktop ? 1 : 0);
        }

        // what to delete is chosen each time; the accounts are never among what is ticked beforehand
        private async void Clear_Click(object sender, RoutedEventArgs e)
        {
            StackPanel body = new StackPanel();
            Func<string, string, bool, CheckBox> row = (name, more, on) =>
            {
                StackPanel p = new StackPanel();
                p.Children.Add(new TextBlock { Text = Rocka.Lang.L(name), TextWrapping = TextWrapping.Wrap });
                p.Children.Add(new TextBlock { Text = Rocka.Lang.L(more), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Browser.Resource("MutedText") });
                CheckBox c = new CheckBox { Content = p, IsChecked = on, Margin = new Thickness(0, 6, 0, 6) };
                body.Children.Add(c);
                return c;
            };
            CheckBox history = row("histórico e recentes", "as páginas que visitaste", true);
            CheckBox downloads = row("lista de transferências", "os ficheiros ficam na pasta Transferências", true);
            CheckBox cache = row("imagens e ficheiros guardados", "continuas com a sessão aberta nos sites", true);
            CheckBox cookies = row("cookies e dados dos sites", "sais de todas as contas nos sites", false);
            ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("O que queres apagar?"), Content = new ScrollViewer { Content = body }, PrimaryButtonText = Rocka.Lang.L("apagar"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            await Library.LoadAsync();
            if (history.IsChecked == true)
            {
                Library.History.Clear();
                Library.SaveHistory();
                _recents.Clear();
                Browser.SaveRecents(_recents);
                Browser.LastUrl = string.Empty;
            }
            if (downloads.IsChecked == true)
            {
                foreach (Entry x in Library.Downloads) if (x.Url.StartsWith(FileMark, StringComparison.Ordinal)) try { Windows.Storage.AccessCache.StorageApplicationPermissions.FutureAccessList.Remove(x.Url.Substring(FileMark.Length)); } catch (Exception) { }
                Library.Downloads.Clear();
                Library.SaveDownloads();
            }
            // the engine holds these files: they go before it starts the next time
            if (cache.IsChecked == true) ApplicationData.Current.LocalSettings.Values["wipecache"] = true;
            if (cookies.IsChecked == true) ApplicationData.Current.LocalSettings.Values["wipe"] = true;
            if (cache.IsChecked == true || cookies.IsChecked == true) ShowNotice(Rocka.Lang.L("Quase feito: o resto é apagado quando fechares e abrires a app."));
            else if (history.IsChecked == true || downloads.IsChecked == true) ShowNotice(Rocka.Lang.L("Apagado."));
        }

        // the tab cards: two per row, whatever the screen
        private void TabList_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ItemsWrapGrid g = TabList.ItemsPanelRoot as ItemsWrapGrid;
            if (g != null && e.NewSize.Width > 0) g.ItemWidth = Math.Floor((e.NewSize.Width - 16) / 2);
        }

        private async void Logs_Click(object sender, RoutedEventArgs e)
        {
            string wrong = await Log.CopyToPicturesAsync();
            ShowNotice(wrong == null ? Rocka.Lang.L("Registo copiado para Imagens\\Navegador logs") : Rocka.Lang.L("O registo não foi copiado.") + " " + wrong);
        }
    }
}

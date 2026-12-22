using System;
using System.IO;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.Storage;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;

namespace Rocka
{
    /// <summary>
    /// What every app does when something it did not foresee goes wrong. The app stays open, the cause goes to error.log in its own
    /// folder (Device Portal shows it), and the person sees one quiet line in plain words that leaves by itself; touching it shows the
    /// technical text, to report it. An app that failed before its first page offers to try again instead of staying on the splash.
    /// One line in the App constructor: <c>Rocka.Falhas.Hook(this, () => typeof(MainPage));</c>. No other shared file is needed.
    /// </summary>
    internal static class Falhas
    {
        /// <summary>
        /// Work asked from an alert, with the app closed: the system ends such a run after some 30 seconds without a word. False when the
        /// time was up (or the system asked to stop) with the work still going, so that the person can be told; an error comes through.
        /// </summary>
        public static async Task<bool> InTimeAsync(Windows.ApplicationModel.Background.IBackgroundTaskInstance run, Func<Task> work, int seconds = 22)
        {
            TaskCompletionSource<bool> stop = new TaskCompletionSource<bool>();
            Windows.ApplicationModel.Background.BackgroundTaskCanceledEventHandler ended = (s, why) => stop.TrySetResult(true);
            run.Canceled += ended;
            try
            {
                Task going = work();
                if (await Task.WhenAny(going, stop.Task, Task.Delay(seconds * 1000)) != going) return false;
                await going;
                return true;
            }
            finally { run.Canceled -= ended; }
        }

        /// <summary>True when the request surely never left: no network, a name not found, a server that could not be reached.</summary>
        public static bool NeverLeft(Exception ex)
        {
            uint code = ex == null ? 0 : (uint)ex.HResult;
            return code == 0x80072EE7 || code == 0x80072EFD;
        }

        private const string FileName = "error.log";
        private const int MostBytes = 120000;

        /// <summary>Something the app knows and the error does not say (the last step it took); goes with the technical text.</summary>
        public static Func<string> Context;

        private static readonly object Gate = new object();
        private static Func<Type> _first;
        private static Action _again;
        private static Popup _line;
        private static DispatcherTimer _hide;
        private static string _details = string.Empty;
        private static bool _showingDetails, _watching;

        /// <summary>again: for the apps that choose their first page after reading a session, what "tentar outra vez" does instead.</summary>
        public static void Hook(Application app, Func<Type> firstPage, Action again = null)
        {
            _first = firstPage;
            _again = again;
#if DEBUG
            PhoneShape();
#endif
            app.UnhandledException += (s, e) =>
            {
                e.Handled = true;
                Exception ex = null;
                string message = null;
                try { message = e.Message; ex = e.Exception; } catch (Exception) { }
                Report(ex, message);
            };
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                e.SetObserved();
                Write("task", e.Exception, null);   // work nobody was waiting for: kept in the log, nothing to tell the person
            };
            try
            {
                MemoryManager.AppMemoryUsageIncreased += (s, e) =>
                {
                    try { if (MemoryManager.AppMemoryUsageLevel == AppMemoryUsageLevel.OverLimit) GC.Collect(); } catch (Exception) { }
                };
            }
            catch (Exception) { }
        }

#if DEBUG
        // on the PC, while testing: a window with the size the phones give to an app (360 x 640, less the status bar)
        private static async void PhoneShape()
        {
            try
            {
                await Task.Delay(1500);
                await CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
                {
                    try
                    {
                        var view = Windows.UI.ViewManagement.ApplicationView.GetForCurrentView();
                        view.SetPreferredMinSize(new Windows.Foundation.Size(320, 500));
                        await Task.Delay(400);
                        view.TryResizeView(new Windows.Foundation.Size(360, 616));
                    }
                    catch (Exception) { }
                });
            }
            catch (Exception) { }
        }
#endif

        /// <summary>A failure the app caught itself but has no place of its own to show.</summary>
        public static void Report(Exception ex, string message = null) { Tell(Plain(ex, message), ex, message); }

        /// <summary>The same line with the app's own words: for what ended badly after the person had left the page that started it.</summary>
        public static void Tell(string plain, Exception ex, string message = null)
        {
            Write("error", ex, message);
            try
            {
                string details = Text(ex, message);
                CoreDispatcher ui = CoreApplication.MainView.CoreWindow != null ? CoreApplication.MainView.CoreWindow.Dispatcher : null;
                if (ui == null) return;   // a background run has no screen
                var ignore = ui.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    try { Show(plain, details); WatchFirstPage(); } catch (Exception) { }
                });
            }
            catch (Exception) { }   // telling about a failure must never be another one
        }

        /// <summary>Back from a page whose work has ended, unless the person has already left it by the phone's own button.</summary>
        public static void Leave(Page page)
        {
            Frame frame = page.Frame;
            if (frame != null && frame.Content == page && frame.CanGoBack) frame.GoBack();
        }

        // ---------- the words ----------

        internal static string T(string pt, string en)
        {
            try
            {
                var langs = Windows.System.UserProfile.GlobalizationPreferences.Languages;
                return langs.Count == 0 || langs[0].StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? pt : en;
            }
            catch (Exception) { return pt; }
        }

        /// <summary>
        /// The same plain words for a page's own status line. An error the apps wrote themselves keeps its words; one that comes from the
        /// system never reaches the person as it is (English, or a bare code after .NET Native): known causes have their sentence, the rest a short one with the code.
        /// </summary>
        public static string Say(Exception ex)
        {
            if (ex == null) return Unknown(null);
            AggregateException many = ex as AggregateException;
            if (many != null && many.InnerException != null) return Say(many.InnerException);
            Type t = ex.GetType();
            string space = null;
            try { space = t.Namespace; } catch (Exception) { }   // .NET Native may keep no name for a type: then only the codes below say whose it is
            bool ours = space != null && !(space.StartsWith("System", StringComparison.Ordinal) || space.StartsWith("Windows", StringComparison.Ordinal));
            uint hr = unchecked((uint)ex.HResult);
            // "throw new Exception/InvalidOperationException(words)" of ours: the codes .NET gives to those two, with words in them
            if (!ours && (space == null || t == typeof(Exception) || t == typeof(InvalidOperationException)) && (hr == 0x80131500 || hr == 0x80131509)) ours = ex.InnerException == null && (ex.Message ?? string.Empty).IndexOf(' ') > 0;
            if (ours && !string.IsNullOrEmpty(ex.Message)) return ex.Message;
            return Known(ex) ?? Unknown(ex);
        }

        private static string Unknown(Exception ex)
        {
            string code = ex != null ? " (" + unchecked((uint)ex.HResult).ToString("X8") + ")" : string.Empty;
            return T("algo falhou no telemóvel", "something failed on the phone") + code + ".";
        }

        private static string Plain(Exception ex, string message)
        {
            return Known(ex) ?? T("Isto não resultou. Tenta outra vez.", "That did not work. Try again.");
        }

        // the causes that have a sentence of their own; null for the others
        private static string Known(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e is OperationCanceledException || e is TimeoutException) return T("Demorou demasiado. Tenta outra vez.", "It took too long. Try again.");
                // WinINet / WinHTTP errors (0x80072EE0 to 0x80072F9A): timeout on its own, the rest are the connection
                uint hr = unchecked((uint)e.HResult);
                if (hr == 0x80072EE2 || hr == 0x8007274C) return T("Demorou demasiado. Tenta outra vez.", "It took too long. Try again.");
                // and the sockets' own (mail): 0x80072740 to 0x80072751 the connection, 0x80072AF9 to 0x80072AFC the name not found
                if ((hr >= 0x80072EE0 && hr <= 0x80072F9A) || (hr >= 0x80072740 && hr <= 0x80072751) || (hr >= 0x80072AF9 && hr <= 0x80072AFC)) return T("Sem ligação. Vê a internet e tenta outra vez.", "No connection. Check the internet and try again.");
                if (hr == 0x80070070) return T("O telemóvel está sem espaço.", "The phone is out of space.");
                if (e is OutOfMemoryException || hr == 0x8007000E) return T("O telemóvel está sem memória. Fecha outras apps.", "The phone is out of memory. Close other apps.");
                if (hr == 0x80190191 || hr == 0x80190193) return T("O servidor recusou o pedido.", "The server refused the request.");
                if (hr == 0x80190194 || hr == 0x8019019A) return T("Isto já não está disponível.", "This is no longer available.");
                if (hr == 0x801901AD) return T("Muitos pedidos seguidos. Espera um pouco.", "Too many requests. Wait a little.");
                if (hr >= 0x801901F4 && hr <= 0x801901FF) return T("O servidor está com problemas. Tenta mais tarde.", "The server has a problem. Try later.");
                if (hr == 0x80070002) return T("O ficheiro já não existe.", "The file is no longer there.");
                if (e is UnauthorizedAccessException) return T("O telemóvel não deixou. Vê as permissões desta app.", "The phone said no. Check this app's permissions.");
            }
            return null;
        }

        private static string Text(Exception ex, string message)
        {
            string text = ex != null ? ex.ToString() : message ?? string.Empty;
            try { if (Context != null) text = Context() + "\r\n" + text; } catch (Exception) { }
            return text.Length > 4000 ? text.Substring(0, 4000) : text;
        }

        // ---------- the log ----------

        internal static void Write(string kind, Exception ex, string message)
        {
            string text = Text(ex, message);
            Task ignore = Task.Run(() =>
            {
                try
                {
                    lock (Gate)
                    {
                        string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, FileName);
                        string old = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
                        if (old.Length > MostBytes) old = old.Substring(old.Length - MostBytes / 2);
                        var v = Windows.ApplicationModel.Package.Current.Id.Version;
                        File.WriteAllText(path, old + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + v.Major + "." + v.Minor + "." + v.Build + " " + kind + "\r\n" + text + "\r\n\r\n");
                    }
                }
                catch (Exception) { }
            });
        }

        // ---------- the line at the top ----------

        private static void Show(string plain, string details)
        {
            if (Window.Current == null) return;
            _details = details;
            if (_line == null)
            {
                Grid bar = new Grid { Background = new SolidColorBrush(Color.FromArgb(255, 42, 42, 46)), MinHeight = 48, Padding = new Thickness(16, 10, 16, 12) };
                bar.Children.Add(new TextBlock { FontSize = 15, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Colors.White) });
                bar.Tapped += (s, e) => Details();
                _line = new Popup { Child = bar };
                _hide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _hide.Tick += (s, e) => { _hide.Stop(); _line.IsOpen = false; };
            }
            Grid row = (Grid)_line.Child;
            row.Width = Window.Current.Bounds.Width;
            ((TextBlock)row.Children[0]).Text = plain;
            _line.IsOpen = true;
            _hide.Stop();
            _hide.Start();
        }

        private static async void Details()
        {
            if (_showingDetails) return;
            _showingDetails = true;
            try
            {
                _line.IsOpen = false;
                string text = _details.Length > 900 ? _details.Substring(0, 900) : _details;
                await new Windows.UI.Popups.MessageDialog(text, T("O que falhou", "What failed")).ShowAsync();
            }
            catch (Exception) { }   // another dialog is open
            _showingDetails = false;
        }

        // ---------- an app that never got to its first page ----------

        private static void WatchFirstPage()
        {
            if (_watching || (_first == null && _again == null) || !Empty()) return;
            _watching = true;
            // a moment first: some apps open their first page only after reading the session
            DispatcherTimer wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            wait.Tick += (s, e) =>
            {
                wait.Stop();
                _watching = false;
                try { if (Empty()) Retry(); } catch (Exception) { }
            };
            wait.Start();
        }

        private static bool Empty()
        {
            if (Window.Current == null) return false;
            UIElement content = Window.Current.Content;
            Frame frame = content as Frame;
            return content == null || (frame != null && frame.Content == null);
        }

        private static void Retry()
        {
            Frame frame = Window.Current.Content as Frame;
            StackPanel all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
            all.Children.Add(new TextBlock { Text = T("A app não abriu bem.", "The app did not open properly."), FontSize = 24, FontWeight = Windows.UI.Text.FontWeights.Light, TextWrapping = TextWrapping.Wrap });
            Button again = new Button { Content = T("tentar outra vez", "try again"), Margin = new Thickness(0, 16, 0, 0), MinHeight = 48, Padding = new Thickness(20, 0, 20, 0) };
            again.Click += (s, e) =>
            {
                try
                {
                    if (frame != null) frame.Content = null; else Window.Current.Content = null;
                    if (_again != null) { _again(); return; }
                    if (frame == null) { frame = new Frame(); Window.Current.Content = frame; }
                    frame.Navigate(_first());
                }
                catch (Exception ex) { Report(ex); }
            };
            all.Children.Add(again);
            if (frame != null) frame.Content = all; else Window.Current.Content = all;
            Window.Current.Activate();
        }
    }
}

namespace Rocka
{
    /// <summary>A deadline for a request: a server that never answers must not leave a page waiting for ever.</summary>
    internal static class Prazo
    {
        public static async Task<TResult> Within<TResult, TProgress>(this Windows.Foundation.IAsyncOperationWithProgress<TResult, TProgress> work, int seconds)
        {
            using (var limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(seconds)))
                return await work.AsTask(limit.Token);
        }
    }
}

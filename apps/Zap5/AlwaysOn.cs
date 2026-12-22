using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.ExtendedExecution;
using Windows.ApplicationModel.ExtendedExecution.Foreground;
using Windows.Devices.Geolocation;
using Windows.Storage;
using Windows.System.Threading;

namespace Zap
{
    /// <summary>
    /// "Always connected": Zap is not suspended out of sight, its connection stays open and messages arrive the moment they are
    /// sent. Two ways of asking the system for it, the second when the first is refused or taken back:
    /// 1. as an app that follows the location (as running and navigation apps do). The location asked for is the coarsest (network,
    ///    not GPS) and rarely. Only one app on the phone can have it, and the battery saver ends it;
    /// 2. the session without limits that Windows gives to apps installed by hand (extendedExecutionUnconstrained, since 1703), which
    ///    the battery saver does not end. Microsoft does not say whether a phone honours it, so it comes second and the log tells.
    /// Closing the app in the task switcher, or a restart, ends both; the 15-minute look then takes over.
    /// </summary>
    internal static class AlwaysOn
    {
        private static ExtendedExecutionSession _session;
        private static ExtendedExecutionForegroundSession _free;
        private static Geolocator _locator;
        private static ThreadPoolTimer _timer;
        private static Task<string> _starting;
        private static readonly object Gate = new object();

        public static bool Wanted
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["alwaysOn"]; return v is bool && (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["alwaysOn"] = value; }
        }

        /// <summary>The system granted it and it has not been taken back.</summary>
        public static bool Active { get { return _session != null || _free != null; } }

        /// <summary>What happened last, for the settings page.</summary>
        public static string State = string.Empty;

        /// <summary>Asks for it when wanted and not already running. Must be called with the app in front, on the screen's thread.</summary>
        public static Task<string> StartAsync() { return StartAsync(false); }

        // onlyFree: the location one has just been taken back by the system, the other is asked for
        private static Task<string> StartAsync(bool onlyFree)
        {
            lock (Gate)
            {
                // opening the app asks twice within the same second: one request, or the second would be refused and end the first
                if (_starting == null || _starting.IsCompleted) _starting = StartCoreAsync(onlyFree);
                return _starting;
            }
        }

        private static async Task<string> StartCoreAsync(bool onlyFree)
        {
            if (!Wanted) { Stop(); Task step = Rocka.Passos.MarkAsync("zap", "zap.sempre", false); return State = "desligado"; }
            if (Active) return State;
            string refused = null;
            try { refused = onlyFree ? "parado pelo sistema (poupança de bateria?): volta ao abrir a app" : await AskAsLocationAsync(); }
            catch (Exception ex) { refused = "falhou: " + Rocka.Falhas.Say(ex); AppCore.Log.Warn("sempre ligado: a sessao de localizacao falhou", ex); Stop(); }
            if (refused != null)
            {
                AppCore.Log.Info("sempre ligado: localizacao recusada (" + refused + "), a pedir a sessao sem limites");
                if (!await AskFreeAsync()) return State = refused;
            }
            if (!Wanted) { Stop(); return State = "desligado"; }   // turned off while the system was thinking
            Beating();
            AppCore.Log.Info("sempre ligado: ativo (" + (_session != null ? "localizacao" : "sem limites") + ")");
            Task mark = Rocka.Passos.MarkAsync("zap", "zap.sempre", true);   // the ecosystem's step, seen from the other apps
            return State = "ativo: as mensagens chegam na hora";
        }

        // null when granted, else why not
        private static async Task<string> AskAsLocationAsync()
        {
            GeolocationAccessStatus access = await Geolocator.RequestAccessAsync();
            if (access != GeolocationAccessStatus.Allowed)
                return "sem autorização da localização: liga-a em Definições > Privacidade > Localização, para o WhatsApp";

            ExtendedExecutionSession session = new ExtendedExecutionSession
            {
                Reason = ExtendedExecutionReason.LocationTracking,
                Description = "Manter o WhatsApp ligado para receber mensagens na hora"
            };
            session.Revoked += OnRevoked;
            ExtendedExecutionResult result = await session.RequestExtensionAsync();
            if (result != ExtendedExecutionResult.Allowed)
            {
                session.Revoked -= OnRevoked;
                session.Dispose();
                return "o sistema recusou (poupança de bateria ligada?)";
            }
            _session = session;

            // The network's idea of where the phone is (3 km, never the GPS), every 2 minutes: often enough that the system sees the
            // app really following the location and keeps it alive with the screen locked. Each reading is also a heartbeat.
            _locator = new Geolocator { DesiredAccuracyInMeters = 3000, ReportInterval = 2 * 60 * 1000 };
            _locator.PositionChanged += OnPosition;
            _locator.StatusChanged += (s, e) => AppCore.Log.Info("sempre ligado: localizacao " + e.Status);
            return null;
        }

        private static async Task<bool> AskFreeAsync()
        {
            try
            {
                ExtendedExecutionForegroundSession free = new ExtendedExecutionForegroundSession
                {
                    Reason = ExtendedExecutionForegroundReason.Unconstrained,
                    Description = "Manter o WhatsApp ligado para receber mensagens na hora"
                };
                free.Revoked += OnFreeRevoked;
                ExtendedExecutionForegroundResult result = await free.RequestExtensionAsync();
                if (result == ExtendedExecutionForegroundResult.Allowed) { _free = free; return true; }
                free.Revoked -= OnFreeRevoked;
                free.Dispose();
                AppCore.Log.Info("sempre ligado: a sessao sem limites tambem foi recusada");
            }
            catch (Exception ex) { AppCore.Log.Warn("sempre ligado: a sessao sem limites falhou", ex); }
            return false;
        }

        // ---- the heartbeat: is the connection really alive ----

        private static DateTime _lastBeat = DateTime.MinValue, _lastSaid = DateTime.MinValue;
        private static double _longest;

        private static void Beating()
        {
            _lastBeat = _lastSaid = DateTime.UtcNow;
            _longest = 0;
            if (_timer == null) _timer = ThreadPoolTimer.CreatePeriodicTimer(t => Beat(), TimeSpan.FromSeconds(60));
        }

        private static void OnPosition(Geolocator sender, PositionChangedEventArgs args) { Beat(); }

        private static void Beat()
        {
            try
            {
                Zap.Host.ZapClient client = AppCore.Client;
                if (client == null || !Active) return;
                DateTime now = DateTime.UtcNow;
                _longest = Math.Max(_longest, (now - _lastBeat).TotalSeconds);
                _lastBeat = now;
                if ((now - _lastSaid).TotalMinutes >= 10)
                {
                    // the longest gap tells whether the system really lets the app run with the screen locked
                    AppCore.Log.Info("sempre ligado: vivo, ligacao " + (client.IsSocketConnected ? "aberta" : "caida") + ", maior pausa " + (int)_longest + " s");
                    _lastSaid = now;
                    _longest = 0;
                }
                // the server is heard from every 30 s; silent for longer, the connection has to answer or a new one is opened
                Task look = client.EnsureLiveAsync(TimeSpan.FromSeconds(75));
            }
            catch (Exception ex) { AppCore.Log.Warn("sempre ligado: o batimento falhou", ex); }
        }

        // ---- taken back by the system ----

        private static void OnRevoked(object sender, ExtendedExecutionRevokedEventArgs args) { Lost(args.Reason.ToString(), args.Reason == ExtendedExecutionRevokedReason.SystemPolicy); }

        private static void OnFreeRevoked(object sender, ExtendedExecutionForegroundRevokedEventArgs args) { Lost("sem limites, " + args.Reason, args.Reason == ExtendedExecutionForegroundRevokedReason.SystemPolicy); }

        private static DateTime _lastAgain = DateTime.MinValue;

        private static async void Lost(string why, bool policy)
        {
            try
            {
                AppCore.Log.Info("sempre ligado: o sistema terminou (" + why + ")");
                bool wasLocation = _session != null;
                Stop();
                State = policy ? "parado pelo sistema (poupança de bateria?): volta ao abrir a app" : "parado: volta ao abrir a app";
                // the battery saver ended the location one: the one without limits may still be given, even out of sight
                if (policy && wasLocation && Wanted)
                {
                    await StartAsync(true);
                    if (Active) return;
                }
                // The system also ends it because the person came back to the app, and may say so after the app has asked again: it is
                // asked once more, or it would stay off until the next time the app is opened. Never twice within 30 s: it waits.
                if (!Notify.InForeground || !Wanted) return;
                TimeSpan wait = _lastAgain.AddSeconds(30) - DateTime.UtcNow;
                await Task.Delay(wait.TotalMilliseconds > 1500 ? wait : TimeSpan.FromMilliseconds(1500));
                if (!Notify.InForeground || !Wanted || Active) return;
                _lastAgain = DateTime.UtcNow;
                await Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { Task again = StartAsync(); });
            }
            catch (Exception ex) { AppCore.Log.Warn("sempre ligado: nao voltou", ex); }
        }

        public static void Stop()
        {
            ThreadPoolTimer timer = _timer; _timer = null;
            Geolocator locator = _locator; _locator = null;
            ExtendedExecutionSession session = _session; _session = null;
            ExtendedExecutionForegroundSession free = _free; _free = null;
            try { if (timer != null) timer.Cancel(); } catch (Exception) { }
            try { if (locator != null) locator.PositionChanged -= OnPosition; } catch (Exception) { }
            try { if (session != null) { session.Revoked -= OnRevoked; session.Dispose(); } } catch (Exception) { }
            try { if (free != null) { free.Revoked -= OnFreeRevoked; free.Dispose(); } } catch (Exception) { }
        }
    }
}

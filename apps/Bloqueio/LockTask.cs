using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Storage;

namespace Bloqueio
{
    // Every 15 minutes (the system's shortest period, also without internet: the summaries are on the phone): draw the panel again if
    // anything changed and put it on the lock screen. Also leaves a sign of life, so Gram hands its photo here instead of setting it.
    internal static class LockTask
    {
        private const string Name = "BloqueioPaint";
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        public static string LastNote = string.Empty;

        private static void Note(string s) { LastNote = DateTime.Now.ToString("HH:mm") + " " + s; ApplicationData.Current.LocalSettings.Values["lastNote"] = LastNote; }

        public static async Task RegisterAsync()
        {
            try
            {
                BackgroundAccessStatus status = await BackgroundExecutionManager.RequestAccessAsync();
                if (status == BackgroundAccessStatus.DeniedByUser || status == BackgroundAccessStatus.DeniedBySystemPolicy) { Note("segundo plano recusado"); return; }
                // an update leaves the old registration pointing at the old version: registered again when the version changes
                Windows.ApplicationModel.PackageVersion pv = Windows.ApplicationModel.Package.Current.Id.Version;
                string version = pv.Major + "." + pv.Minor + "." + pv.Build + "." + pv.Revision;
                if (ApplicationData.Current.LocalSettings.Values["bgVersion"] as string != version)
                {
                    foreach (var r in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name == Name).ToList()) r.Value.Unregister(true);
                    ApplicationData.Current.LocalSettings.Values["bgVersion"] = version;
                }
                if (BackgroundTaskRegistration.AllTasks.Any(t => t.Value.Name == Name)) return;
                BackgroundTaskBuilder b = new BackgroundTaskBuilder { Name = Name };
                b.SetTrigger(new TimeTrigger(15, false));
                b.Register();
            }
            catch (Exception ex) { Note("registo falhou " + ex.HResult.ToString("X")); }
        }

        public static async Task RunAsync(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral deferral = task.GetDeferral();
            // another app of the set asks for a new panel (it just wrote what is new): drawn at once, then the connection is closed
            Windows.ApplicationModel.AppService.AppServiceTriggerDetails service = task.TriggerDetails as Windows.ApplicationModel.AppService.AppServiceTriggerDetails;
            if (service != null)
            {
                service.AppServiceConnection.RequestReceived += async (s, e) =>
                {
                    Windows.ApplicationModel.AppService.AppServiceDeferral answer = e.GetDeferral();
                    try { Note("pedido de " + (service.CallerPackageFamilyName ?? "?").Split('_')[0]); await PaintAndSetAsync(false); }
                    catch (Exception) { }
                    finally { try { await e.Request.SendResponseAsync(new Windows.Foundation.Collections.ValueSet()); } catch (Exception) { } answer.Complete(); deferral.Complete(); }
                };
                task.Canceled += (s, r) => { try { deferral.Complete(); } catch (Exception) { } };
                return;
            }
            try { await PaintAndSetAsync(false); }
            catch (Exception) { }
            finally { deferral.Complete(); }
        }

        /// <summary>One turn: sign of life, draw (if changed, or always when forced), set. Returns what happened, for the page.</summary>
        public static async Task<string> PaintAndSetAsync(bool force)
        {
            if (!Painter.On) { Painter.TileLines = null; UpdateTile(); Note("desligado"); return T("Desligado. A última imagem fica até escolheres outra em Definições › Personalização › Ecrã de bloqueio.", "Off. The last picture stays until you choose another in Settings › Personalization › Lock screen."); }
            await Rocka.Resumo.BeatAsync();
            if (!Windows.System.UserProfile.UserProfilePersonalizationSettings.IsSupported()) { Note("o sistema não deixa mudar o ecrã de bloqueio"); return T("Este telemóvel não deixa as apps mudar o ecrã de bloqueio.", "This phone does not let apps change the lock screen."); }
            long mem = (long)(Windows.System.MemoryManager.AppMemoryUsageLimit >> 20);
            StorageFile file = await Painter.PaintAsync(force);
            if (file == null) { UpdateTile(); Note("sem mudanças (limite " + mem + " MB)"); return T("Nada mudou desde o último painel.", "Nothing changed since the last panel."); }
            UpdateTile();   // before the picture: names of messages already read do not wait for it
#if DEBUG
            ApplicationData.Current.LocalSettings.Values["lastFile"] = file.Name;
            if (Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily == "Windows.Desktop") { Note("PC"); return "PC"; }   // never this PC's own lock screen
#endif
            bool ok = await Windows.System.UserProfile.UserProfilePersonalizationSettings.Current.TrySetLockScreenImageAsync(file);
            if (ok) Painter.Taken();
            Note(ok ? "painel posto (limite " + mem + " MB)" : "o sistema recusou o painel");
            ApplicationData.Current.LocalSettings.Values["lastFile"] = file.Name;
            return ok ? T("Painel posto no ecrã de bloqueio.", "The panel is on the lock screen.") : T("O sistema recusou a imagem.", "The system refused the picture.");
        }
    
        /// <summary>
        /// The tile's text, which the lock screen shows under the clock when Bloqueio is the app with the "detailed status"
        /// (Settings > Personalization > Lock screen): weather, the next appointment, who wrote. Crisp text drawn by the phone.
        /// </summary>
        public static void UpdateTile()
        {
            try
            {
                System.Collections.Generic.List<string> lines = Painter.TileLines ?? new System.Collections.Generic.List<string>();
                Func<string, string> esc = t => (t ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
                string body = string.Join(string.Empty, lines.Take(4).Select((t, i) => "<text hint-style=\"" + (i == 0 ? "body" : "captionSubtle") + "\">" + esc(t) + "</text>"));
                Windows.Data.Xml.Dom.XmlDocument x = new Windows.Data.Xml.Dom.XmlDocument();
                x.LoadXml("<tile><visual branding=\"name\"><binding template=\"TileWide\">" + body + "</binding><binding template=\"TileMedium\">" + body + "</binding></visual></tile>");
                Windows.UI.Notifications.TileUpdater u = Windows.UI.Notifications.TileUpdateManager.CreateTileUpdaterForApplication();
                if (lines.Count == 0) u.Clear(); else u.Update(new Windows.UI.Notifications.TileNotification(x));
            }
            catch (Exception) { }
        }
    }
}
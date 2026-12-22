using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace Gram
{
    // Direct messages while Gram is closed: every 15 minutes (with internet) the inbox is read once; a conversation whose last message is
    // new since the previous look gets a toast, with a box to answer it from there. Off from the "..." menu. No feed, no stories: only the
    // inbox, so the look stays small on a 1 GB phone.
    internal static class GramNotify
    {
        private const string TaskCheck = "GramCheck", TaskAct = "GramToastAction";

        // Off unless the owner turns them on in the settings (30/11/2026: he does not want Instagram notifications by default).
        // A new key, so the old default ("on" when never chosen) does not carry over; when off, RegisterAsync removes the check.
        public static bool On
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["dmNotify2"]; return v is bool && (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["dmNotify2"] = value; }
        }

        public static async Task RegisterAsync()
        {
            try
            {
                foreach (var t in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name == TaskCheck || t.Value.Name == TaskAct).ToList()) t.Value.Unregister(false);
                if (!On) { try { ToastNotificationManager.History.Clear(); } catch (Exception) { } return; }   // and the ones already shown go
                BackgroundAccessStatus status = await BackgroundExecutionManager.RequestAccessAsync();
                if (status == BackgroundAccessStatus.DeniedByUser || status == BackgroundAccessStatus.DeniedBySystemPolicy) { Ui.Trace("avisos: segundo plano recusado"); return; }
                BackgroundTaskBuilder b = new BackgroundTaskBuilder { Name = TaskCheck };
                b.SetTrigger(new TimeTrigger(15, false));
                b.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                b.Register();
                BackgroundTaskBuilder act = new BackgroundTaskBuilder { Name = TaskAct };
                act.SetTrigger(new ToastNotificationActionTrigger());
                act.Register();
                Ui.Trace("avisos: ligados (cada 15 min)");
            }
            catch (Exception ex) { Ui.Trace("avisos: registo falhou " + ex.HResult.ToString("X")); }
        }

        public static async Task RunAsync(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral deferral = task.GetDeferral();
            try
            {
                ToastNotificationActionTriggerDetail action = task.TriggerDetails as ToastNotificationActionTriggerDetail;
                if (action != null) { await ActAsync(action, task); return; }   // it opens the session itself, and tells when it cannot
                if (!await Core.RestoreAsync(false)) return;
                await CheckAsync();
            }
            catch (Exception ex) { Ui.Trace("avisos: falhou " + ex.GetType().Name + " " + ex.Message); }
            finally { deferral.Complete(); }
        }

        // what was last seen of each conversation: its id and the start of its last message
        private static Dictionary<string, string> Seen()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            string kept = ApplicationData.Current.LocalSettings.Values["dmSeen"] as string;
            foreach (string line in (kept ?? string.Empty).Split('\n'))
            {
                int tab = line.IndexOf('\t');
                if (tab > 0) d[line.Substring(0, tab)] = line.Substring(tab + 1);
            }
            return d;
        }

        private static string Key(Thread t) { string p = t.Preview ?? string.Empty; return p.Length > 60 ? p.Substring(0, 60) : p; }

        /// <summary>Remembers the inbox as seen: what is in it now is not told again. Also called by the app when it shows the inbox.</summary>
        public static void Remember(IEnumerable<Thread> threads)
        {
            try
            {
                ApplicationData.Current.LocalSettings.Values["dmSeen"] = string.Join("\n", threads.Take(40).Select(t => t.Id + "\t" + Key(t).Replace("\n", " ")));
                ToastNotificationManager.History.Clear();
            }
            catch (Exception) { }
        }

        private static async Task CheckAsync()
        {
            List<Thread> threads = await Ig.InboxAsync();
            Dictionary<string, string> seen = Seen();
            bool first = seen.Count == 0;   // the very first look only learns the inbox: no flood of old messages
            int told = 0;
            foreach (Thread t in threads.Where(x => x.Unread && !x.Muted))
            {
                string was;
                if (first || (seen.TryGetValue(t.Id, out was) && was == Key(t).Replace("\n", " "))) continue;
                if (told++ >= 3) break;
                Toast(t);
            }
            ApplicationData.Current.LocalSettings.Values["dmSeen"] = string.Join("\n", threads.Take(40).Select(t => t.Id + "\t" + Key(t).Replace("\n", " ")));
            LockScreenPhotos.Conversations(threads);
            LockScreenPhotos.Unread(threads.Count(t => t.Unread));
            Ui.Trace("avisos: " + threads.Count(t => t.Unread) + " por ler, " + Math.Min(told, 3) + " avisos");
        }

        private static string Esc(string s) { return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }

        private static void Toast(Thread t)
        {
            try
            {
                string img = string.IsNullOrEmpty(t.Pic) ? string.Empty : "<image placement=\"appLogoOverride\" hint-crop=\"circle\" src=\"" + Esc(t.Pic) + "\"/>";
                XmlDocument x = new XmlDocument();
                x.LoadXml("<toast launch=\"tab=2\"><visual><binding template=\"ToastGeneric\"><text>" + Esc(t.Title) + "</text><text>" + Esc(t.Preview) + "</text>" + img + "</binding></visual>"
                    + "<actions><input id=\"text\" type=\"text\" placeHolderContent=\"" + Esc(Rocka.Lang.L("responder")) + "\"/>"
                    + "<action content=\"" + Esc(Rocka.Lang.L("enviar")) + "\" arguments=\"reply:" + Esc(t.Id) + "\" activationType=\"background\" hint-inputId=\"text\"/></actions></toast>");
                ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(x) { Tag = t.Id.Length > 16 ? t.Id.Substring(t.Id.Length - 16) : t.Id, Group = "dm" });
            }
            catch (Exception ex) { Ui.Trace("aviso falhou: " + ex.Message); }
        }

        // "enviar" on a toast: the typed text goes to that conversation; a failure is told in a toast of its own
        private static async Task ActAsync(ToastNotificationActionTriggerDetail action, IBackgroundTaskInstance run)
        {
            string arg = action.Argument ?? string.Empty;
            if (!arg.StartsWith("reply:", StringComparison.Ordinal)) return;
            string threadId = arg.Substring(6);
            object typed;
            string text = action.UserInput.TryGetValue("text", out typed) ? ((typed as string) ?? string.Empty).Trim() : string.Empty;
            if (text.Length == 0) return;
            bool asked = false, unsure = false;
            try
            {
                bool done = await Rocka.Falhas.InTimeAsync(run, async () =>
                {
                    if (!await Core.RestoreAsync(false)) throw new InvalidOperationException("sem sessão");
                    asked = true;
                    await Ig.SendDirectAsync(threadId, null, text);
                });
                if (!done) throw new TimeoutException();
                Ui.Trace("avisos: resposta enviada");
            }
            catch (Exception ex)
            {
                Ui.Trace("avisos: resposta falhou " + ex.Message);
                unsure = asked && !(ex is IgException) && !Rocka.Falhas.NeverLeft(ex);   // the line fell with the message on its way: it may be there
                try
                {
                    XmlDocument x = new XmlDocument();
                    x.LoadXml("<toast launch=\"tab=2\"><visual><binding template=\"ToastGeneric\"><text>" + Esc(Rocka.Lang.L(unsure ? "Não sei se a resposta foi: confirma antes de repetir." : "A resposta não foi enviada.")) + "</text><text>" + Esc(text) + "</text></binding></visual></toast>");
                    ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(x));
                }
                catch (Exception) { }
            }
        }
    }
}

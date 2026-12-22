using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    // Notifications. A phone app has no push of its own here, so a task in the app's own process wakes every 15 minutes (the system's
    // shortest), connects, lets the queued messages arrive and shows a toast per conversation with new ones. While the app runs out of
    // sight, live messages give a toast at once.
    internal static class Notify
    {
        /// <summary>Asked by the shared AppCore; only the newer Zap (apps/Zap5) resends the answers typed in alerts.</summary>
        public static void LateSent(string jid) { }
        public static void PickUp(ZapClient client) { }

        private const string TaskName = "ZapSync";

        // a short record on disk of what the background runs did (the memory log is gone when the process ends): the diagnostics page shows it
        private static string NotePath { get { return System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "notify.log"); } }

        public static void Note(string line)
        {
            try
            {
                string path = NotePath;
                string old = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : string.Empty;
                if (old.Length > 6000) old = old.Substring(old.Length - 4000);
                System.IO.File.WriteAllText(path, old + DateTime.Now.ToString("dd HH:mm:ss") + "  " + line + "\n");
            }
            catch (Exception) { }
        }

        public static string NoteText()
        {
            try { return System.IO.File.Exists(NotePath) ? System.IO.File.ReadAllText(NotePath) : string.Empty; }
            catch (Exception) { return string.Empty; }
        }

        // the window is not ours while it is out of sight, or in a background run with no window at all
        public static bool InForeground;

        public static bool On
        {
            get { object v; return !ApplicationData.Current.LocalSettings.Values.TryGetValue("notify", out v) || !(v is bool) || (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["notify"] = value; }
        }

        public static async Task RegisterAsync()
        {
            try
            {
                BackgroundAccessStatus status = await BackgroundExecutionManager.RequestAccessAsync();
                if (status == BackgroundAccessStatus.Denied || status == BackgroundAccessStatus.DeniedByUser || status == BackgroundAccessStatus.DeniedBySystemPolicy)
                {
                    AppCore.Log.Warn("segundo plano recusado pelo telefone: " + status, null);
                    return;
                }
                // after an update the old registration can point at the old version: registered again when the version changes
                Windows.ApplicationModel.PackageVersion pv = Windows.ApplicationModel.Package.Current.Id.Version;
                string version = pv.Major + "." + pv.Minor + "." + pv.Build + "." + pv.Revision;
                object stored;
                if (!ApplicationData.Current.LocalSettings.Values.TryGetValue("bgVersion", out stored) || (stored as string) != version)
                {
                    foreach (var r in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name == TaskName).ToList()) r.Value.Unregister(true);
                    ApplicationData.Current.LocalSettings.Values["bgVersion"] = version;
                }
                if (!BackgroundTaskRegistration.AllTasks.Any(t => t.Value.Name == TaskName))
                {
                    BackgroundTaskBuilder b = new BackgroundTaskBuilder { Name = TaskName };
                    b.SetTrigger(new TimeTrigger(15, false));
                    b.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                    b.Register();
                    AppCore.Log.Info("segundo plano: registado de 15 em 15 minutos");
                }
                // and again whenever the connection comes back (leaving Wi-Fi, a tunnel, flight mode): the messages that waited arrive at once
                if (!BackgroundTaskRegistration.AllTasks.Any(t => t.Value.Name == TaskName + "Net"))
                {
                    BackgroundTaskBuilder net = new BackgroundTaskBuilder { Name = TaskName + "Net" };
                    net.SetTrigger(new SystemTrigger(SystemTriggerType.InternetAvailable, false));
                    net.Register();
                }
                Note("registado (" + status + ")");
            }
            catch (Exception ex) { AppCore.Log.Warn("segundo plano: nao registado", ex); }
        }

        // the background run: connect, wait for the queue to drain, toast, leave
        public static async Task RunAsync(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral deferral = task.GetDeferral();
            CancellationTokenSource stop = new CancellationTokenSource();
            task.Canceled += (s, r) => stop.Cancel();
            try
            {
                if (!On || InForeground) { Note("corrida ignorada (avisos " + (On ? "ligados" : "desligados") + ", app " + (InForeground ? "aberta" : "fechada") + ")"); return; }
                await AppCore.StartAsync();
                ZapClient client = AppCore.Client;
                if (client == null || !client.IsPaired) { Note("corrida sem conta emparelhada"); return; }
                Dictionary<string, int> before = client.Chats.GetChats().ToDictionary(c => c.Jid, c => c.Unread);
                Dictionary<string, long> beforeTime = client.Chats.GetChats().ToDictionary(c => c.Jid, c => c.LastTimestamp);
                int arrived = 0;
                DateTime last = DateTime.UtcNow;
                Action<ZapMessage> seen = m => { last = DateTime.UtcNow; arrived++; };
                client.MessageReceived += seen;
                await client.EnsureConnectedAsync();
                // up to 22 s in all (the system gives about 25), ending sooner once nothing has come for 4 s
                DateTime started = DateTime.UtcNow;
                while (!stop.IsCancellationRequested && (DateTime.UtcNow - started).TotalSeconds < 22)
                {
                    await Task.Delay(500);
                    if ((DateTime.UtcNow - started).TotalSeconds > 8 && (DateTime.UtcNow - last).TotalSeconds > 4) break;
                }
                client.MessageReceived -= seen;
                Note("corrida: " + arrived + " mensagens chegaram, ligado: " + client.IsSocketConnected);
                ShowNew(client, before, beforeTime);
                TileService.UpdateNow(client);
                await client.FlushAsync();
                if (!InForeground) await client.DisconnectAsync();
            }
            catch (Exception ex) { AppCore.Log.Warn("segundo plano: falhou", ex); }
            finally { deferral.Complete(); }
        }

        // a toast per conversation whose unread count went up, saying the latest text
        private static void ShowNew(ZapClient client, Dictionary<string, int> before, Dictionary<string, long> beforeTime)
        {
            int shown = 0;
            foreach (ZapChat c in client.Chats.GetChats())
            {
                int was;
                long wasTime;
                before.TryGetValue(c.Jid, out was);
                beforeTime.TryGetValue(c.Jid, out wasTime);
                // more unread than before, or something newer in a conversation that is unread: either one is a message the person has not seen
                if (c.Unread > was || (c.Unread > 0 && c.LastTimestamp > wasTime)) { Toast(client, c.Jid, c.LastText, c.Unread); shown++; }
            }
            Note("avisos mostrados: " + shown);
        }

        // a live message while the app runs out of sight
        public static void Live(ZapMessage m)
        {
            if (m == null || m.FromMe) return;
            if (!On || InForeground) { Note("mensagem ao vivo sem aviso (avisos " + (On ? "ligados" : "desligados") + ", app " + (InForeground ? "aberta" : "fechada") + ")"); return; }
            ZapClient client = AppCore.Client;
            if (client == null) return;
            ZapChat chat = client.Chats.GetChats().FirstOrDefault(c => c.Jid == m.ChatJid);
            Toast(client, m.ChatJid, m.Text, chat != null ? chat.Unread : 1);
        }

        private static void Toast(ZapClient client, string jid, string text, int unread)
        {
            try
            {
                string name = client.Chats.DisplayName(jid);
                string body = unread > 1 ? unread + " mensagens · " + text : text;
                XmlDocument x = new XmlDocument();
                string photo = AvatarCache.PathFor(jid);
                string image = string.IsNullOrEmpty(photo) ? string.Empty : "<image placement=\"appLogoOverride\" hint-crop=\"circle\" src=\"" + photo + "\"/>";
                x.LoadXml("<toast launch=\"\"><visual><binding template=\"ToastGeneric\">" + image + "<text></text><text></text></binding></visual></toast>");
                ((XmlElement)x.SelectSingleNode("/toast")).SetAttribute("launch", "chat:" + jid);
                XmlNodeList t = x.GetElementsByTagName("text");
                t[0].InnerText = name ?? "WhatsApp";
                t[1].InnerText = body ?? string.Empty;
                ToastNotification n = new ToastNotification(x) { Tag = Tag(jid), Group = "chats" };
                ToastNotificationManager.CreateToastNotifier().Show(n);
                Note("aviso: " + name);
            }
            catch (Exception ex) { AppCore.Log.Warn("aviso: falhou", ex); Note("aviso falhou: " + ex.GetType().Name + " " + ex.Message); }
        }

        // a conversation that was opened takes its toast away
        public static void Clear(string jid)
        {
            try { ToastNotificationManager.History.Remove(Tag(jid), "chats"); } catch (Exception) { }
        }

        // tags are at most 16 characters
        private static string Tag(string jid)
        {
            string id = (jid ?? string.Empty).Split('@')[0];
            return id.Length > 16 ? id.Substring(id.Length - 16) : id;
        }
    }
}

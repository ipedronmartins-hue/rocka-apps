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
    // Notifications. A sideloaded phone app has no push, so three things stand in for it, all in the app's own process:
    //  - while the app runs out of sight, a message gives a toast at once;
    //  - every 15 minutes (the system's shortest) and whenever the internet comes back, a task connects, lets what waited arrive
    //    and shows a toast per conversation;
    //  - a toast can be answered or marked as read without opening the app.
    internal static class Notify
    {
        /// <summary>The other apps learn whether this phone is still linked to the WhatsApp account: unlinked after it was, the Cortana says so.</summary>
        public static void SayLink(ZapClient client)
        {
            object was = Windows.Storage.ApplicationData.Current.LocalSettings.Values["paired"];
            if (client.IsPaired)
            {
                Windows.Storage.ApplicationData.Current.LocalSettings.Values["paired"] = true;
                Rocka.Passos.Session("zap", "zap.conta", true);
            }
            else if (was is bool && (bool)was) Rocka.Passos.Session("zap", "zap.conta", false);
        }

        private const string Sync = "Zap5Sync", Net = "Zap5Net", Action = "Zap5Toast", Now = "Zap5Now";
        private static readonly ApplicationTrigger NowTrigger = new ApplicationTrigger();

        /// <summary>For the settings page: what the phone says about the background, which tasks are registered.</summary>
        public static async Task<string> StateAsync()
        {
            string access;
            try { access = BackgroundExecutionManager.GetAccessStatus().ToString(); } catch (Exception ex) { access = "?" + ex.Message; }
            string tasks = string.Join(", ", BackgroundTaskRegistration.AllTasks.Select(t => t.Value.Name));
            await Task.Yield();
            return "acesso: " + access + "\ntarefas: " + (tasks.Length == 0 ? "nenhuma" : tasks);
        }

        /// <summary>A toast now, to see whether the phone shows them at all.</summary>
        public static void Test()
        {
            Plain("WhatsApp", "Aviso de teste: se o vês, os avisos funcionam.", string.Empty);
            Note("aviso de teste mostrado");
        }

        /// <summary>Runs the background look now (as the 15-minute one does), to test it with the app open.</summary>
        public static async Task<string> RunNowAsync()
        {
            await RegisterAsync();
            // an application trigger answers only through the very object it was registered with: registered anew in this run
            foreach (var t in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name == Now).ToList()) t.Value.Unregister(false);
            TryAdd(Now, NowTrigger, false);
            ApplicationTriggerResult r = await NowTrigger.RequestAsync();
            Note("procura pedida agora: " + r);
            return r.ToString();
        }

        private static string NotePath { get { return System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "notify.log"); } }

        // a short record on disk of what the background runs did: the memory log dies with the process
        public static void Note(string line)
        {
            try
            {
                string old = System.IO.File.Exists(NotePath) ? System.IO.File.ReadAllText(NotePath) : string.Empty;
                if (old.Length > 6000) old = old.Substring(old.Length - 4000);
                System.IO.File.WriteAllText(NotePath, old + DateTime.Now.ToString("dd HH:mm:ss") + "  " + line + "\n");
            }
            catch (Exception) { }
        }

        public static string NoteText()
        {
            try { return System.IO.File.Exists(NotePath) ? System.IO.File.ReadAllText(NotePath) : string.Empty; }
            catch (Exception) { return string.Empty; }
        }

        /// <summary>The window is on screen. Out of sight, or in a background run with no window, it is false.</summary>
        public static bool InForeground;

        /// <summary>The conversation on screen: its messages need no toast.</summary>
        public static string OpenChat;

        /// <summary>How messages are looked for while the app is closed.</summary>
        public const int Off = 0, Every15 = 1, Instant = 2;

        // Instant (the system keeping the connection and waking the app when a message arrives) is not built yet: choosing it is not
        // offered, and a stored value of it behaves as Every15.
        public static int Mode
        {
            get
            {
                object v;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue("notifyMode", out v) && v is int) return (int)v == Off ? Off : Every15;
                // before 5.0.4 there was one switch, on unless turned off
                return ApplicationData.Current.LocalSettings.Values.TryGetValue("notify", out v) && v is bool && !(bool)v ? Off : Every15;
            }
            set { ApplicationData.Current.LocalSettings.Values["notifyMode"] = value == Off ? Off : Every15; }
        }

        public static bool On { get { return Mode != Off; } }

        public static async Task<string> RegisterAsync()
        {
            try
            {
                if (Mode == Off)
                {
                    // nothing runs while the app is closed: no connection is made that the person did not ask for
                    foreach (var r in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name != Action).ToList()) r.Value.Unregister(true);
                    // except the answer typed in an alert: "always connected" shows alerts with this look off, and without the
                    // trigger the "enviar" button in them reached nothing
                    try { await BackgroundExecutionManager.RequestAccessAsync(); } catch (Exception) { }
                    TryAdd(Action, new ToastNotificationActionTrigger(), false);
                    Note("segundo plano desligado");
                    return null;
                }
                BackgroundAccessStatus status = await BackgroundExecutionManager.RequestAccessAsync();
                if (status == BackgroundAccessStatus.DeniedByUser || status == BackgroundAccessStatus.DeniedBySystemPolicy)
                {
                    Note("segundo plano recusado: " + status);
                    TryAdd(Action, new ToastNotificationActionTrigger(), false);   // the answers in alerts may still be let through
                    return "O telemóvel recusou o segundo plano (" + status + "). Vê Definições > Sistema > Bateria > utilização por app.";
                }
                // after an update the old registrations point at the old version
                Windows.ApplicationModel.PackageVersion pv = Windows.ApplicationModel.Package.Current.Id.Version;
                string version = pv.Major + "." + pv.Minor + "." + pv.Build + "." + pv.Revision;
                object stored;
                if (!ApplicationData.Current.LocalSettings.Values.TryGetValue("bgVersion", out stored) || (stored as string) != version)
                {
                    foreach (var r in BackgroundTaskRegistration.AllTasks.ToList()) r.Value.Unregister(true);
                    ApplicationData.Current.LocalSettings.Values["bgVersion"] = version;
                }
                // each on its own: a trigger this phone does not offer must not stop the others from being registered
                TryAdd(Sync, new TimeTrigger(15, false), true);
                TryAdd(Net, new SystemTrigger(SystemTriggerType.InternetAvailable, false), false);
                TryAdd(Action, new ToastNotificationActionTrigger(), false);
                TryAdd("Zap5Wake", new SystemTrigger(SystemTriggerType.NetworkStateChange, false), true);
                TryAdd("Zap5Power", new SystemTrigger(SystemTriggerType.PowerStateChange, false), true);
                TryAdd(Now, NowTrigger, false);
                Note("registado (" + status + ")");
                return null;
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("segundo plano: nao registado", ex);
                return "O segundo plano não ficou registado: " + Rocka.Falhas.Say(ex);
            }
        }

        private static void TryAdd(string name, IBackgroundTrigger trigger, bool needsInternet)
        {
            try { Add(name, trigger, needsInternet); }
            catch (Exception ex) { Note("nao registou " + name + ": " + ex.GetType().Name + " " + ex.Message); }
        }

        private static void Add(string name, IBackgroundTrigger trigger, bool needsInternet)
        {
            if (BackgroundTaskRegistration.AllTasks.Any(t => t.Value.Name == name)) return;
            BackgroundTaskBuilder b = new BackgroundTaskBuilder { Name = name };
            b.SetTrigger(trigger);
            if (needsInternet) b.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
            b.Register();
        }

        // every background activation comes here
        public static async Task RunAsync(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral deferral = task.GetDeferral();
            CancellationTokenSource stop = new CancellationTokenSource();
            DateTime began = DateTime.UtcNow;
            string name = task.Task != null ? task.Task.Name : "?";
            Enter();
            task.Canceled += (s, r) => { stop.Cancel(); Note("cancelada pelo sistema (" + name + "): " + r + ", " + (int)(DateTime.UtcNow - began).TotalSeconds + " s"); };
            try
            {
                Note("inicio " + name + ", memoria " + (long)(Windows.System.MemoryManager.AppMemoryUsage >> 20) + " de " + (long)(Windows.System.MemoryManager.AppMemoryUsageLimit >> 20) + " MB");
                ToastNotificationActionTriggerDetail action = task.TriggerDetails as ToastNotificationActionTriggerDetail;
                if (action != null) await ActAsync(action, stop.Token);
                else
                {
                    // several triggers can fire close together: one look every few minutes is enough, and the battery is spared
                    object lastRun;
                    bool recent = ApplicationData.Current.LocalSettings.Values.TryGetValue("lastDrain", out lastRun) && lastRun is long && (DateTime.UtcNow - new DateTime((long)lastRun, DateTimeKind.Utc)).TotalMinutes < 4;
                    _forced = name == Now;
                    if (recent && name != Sync && name != Now) Note("ignorada (" + name + "): ha pouco que se viu");
                    else await DrainAsync(stop.Token, began);
                }
                Note("fim " + name + " em " + (int)(DateTime.UtcNow - began).TotalSeconds + " s");
            }
            catch (Exception ex) { Note("corrida falhou: " + ex.GetType().Name + " " + ex.Message); }
            finally
            {
                try { await LeaveAsync(); } catch (Exception) { }
                deferral.Complete();
            }
        }

        // The runs share one connection (the 15-minute look, the network coming back, an answer in an alert), and they often
        // start together as the phone wakes. Only the last one to end closes it: before, a look that ended closed it under an
        // answer still being sent.
        private static int _running;
        private static bool _used;

        /// <summary>A background run is using the connection.</summary>
        public static bool Running { get { return Volatile.Read(ref _running) > 0; } }

        private static void Enter() { Interlocked.Increment(ref _running); }

        private static async Task LeaveAsync()
        {
            if (Interlocked.Decrement(ref _running) > 0 || !_used) return;
            _used = false;
            ZapClient client = AppCore.Client;
            if (client == null || InForeground || AlwaysOn.Active) return;   // "always connected" keeps its connection
            try { await client.DisconnectAsync(); } catch (Exception ex) { Note("fim: desligar falhou: " + ex.GetType().Name); }
        }

        private static bool _forced;

        // connect, wait for what was queued to arrive, toast, leave
        // started: when the run began. The system ends it at about 30 s, and a cold start of the app comes out of the same time
        private static async Task DrainAsync(CancellationToken stop, DateTime started)
        {
            if (!On || (InForeground && !_forced)) { Note("corrida saltada: " + (InForeground ? "a app esta em primeiro plano" : "desligado")); return; }
            // "always connected": the app is alive with its connection open and tells each message as it comes; a run here would only
            // share that connection and then close it, cutting off the very messages it waits for
            if (AppCore.Client != null) SayLink(AppCore.Client);
            if (AlwaysOn.Active && !_forced) { Note("corrida saltada: sempre ligado ativo, os avisos chegam na hora"); ZapClient kept = AppCore.Client; if (kept != null) await Task.WhenAny(kept.EnsureLiveAsync(TimeSpan.FromSeconds(75)), Task.Delay(TimeSpan.FromSeconds(20), stop)); return; }
            ApplicationData.Current.LocalSettings.Values["lastDrain"] = DateTime.UtcNow.Ticks;
            await AppCore.StartAsync();
            ZapClient client = AppCore.Client;
            if (client != null) SayLink(client);
            if (client == null || !client.IsPaired) { Note("corrida sem conta emparelhada"); return; }
            PickUp(client);
            Dictionary<string, int> unread = client.Chats.GetChats(true).ToDictionary(c => c.Jid, c => c.Unread);
            Dictionary<string, long> times = client.Chats.GetChats(true).ToDictionary(c => c.Jid, c => c.LastTimestamp);
            int arrived = 0;
            DateTime last = DateTime.UtcNow, asked = DateTime.UtcNow;
            _used = true;
            Action<ZapMessage> seen = m => { last = DateTime.UtcNow; arrived++; };
            client.MessageReceived += seen;
            try
            {
                // a connection left open by an earlier run is dead once the phone has slept, though it still looks open: it has to answer
                await Task.WhenAny(client.EnsureLiveAsync(TimeSpan.FromSeconds(20)), Task.Delay(TimeSpan.FromSeconds(10), stop));
                // first the connection itself (the handshake and login take seconds on this phone): nothing can arrive before it
                while (!stop.IsCancellationRequested && client.State != ZapState.Connected && (DateTime.UtcNow - started).TotalSeconds < 21) await Task.Delay(250);
                double connectSeconds = (DateTime.UtcNow - asked).TotalSeconds;
                Note("ligacao: " + client.State + " em " + connectSeconds.ToString("0.0") + " s");
                if (client.State == ZapState.Connected)
                {
                    // then what was queued while away: at least 5 s after connecting, more while messages keep coming or the server has
                    // not said that it has handed over everything, up to 25 s in all
                    DateTime connected = DateTime.UtcNow;
                    last = connected;
                    while (!stop.IsCancellationRequested && (DateTime.UtcNow - started).TotalSeconds < 25)
                    {
                        await Task.Delay(400);
                        if (!client.IsSyncing && (DateTime.UtcNow - connected).TotalSeconds > 5 && (DateTime.UtcNow - last).TotalSeconds > 3) break;
                    }
                }
            }
            finally { client.MessageReceived -= seen; }
            // an answer that did not get through earlier goes now (the opening of the connection has already started it)
            if (client.State == ZapState.Connected)
                using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    double left = 27 - (DateTime.UtcNow - started).TotalSeconds;
                    if (left > 1)
                    {
                        limit.CancelAfter(TimeSpan.FromSeconds(left));
                        try { await Task.WhenAny(client.SendLateRepliesAsync(limit.Token), Task.Delay(TimeSpan.FromSeconds(left), stop)); } catch (Exception ex) { Note("resposta em atraso: " + ex.Message); }
                        limit.Cancel();   // whatever is left of it ends with the run
                    }
                }

            int shown = 0;
            foreach (ZapChat c in client.Chats.GetChats())
            {
                int was;
                long wasTime;
                unread.TryGetValue(c.Jid, out was);
                times.TryGetValue(c.Jid, out wasTime);
                if (c.Unread > was || (c.Unread > 0 && c.LastTimestamp > wasTime)) { Toast(client, c.Jid, Ui.Brief(c.LastText), c.Unread); shown++; }
            }
            Note("corrida: chegaram " + arrived + ", avisos " + shown);
            await FinishAsync(client);
        }

        // the tidy end of a run; each step on its own, so one that fails is named in the log and does not stop the others
        private static async Task FinishAsync(ZapClient client)
        {
            try { TileService.UpdateNow(client); } catch (Exception ex) { Note("fim: mosaico falhou: " + ex.GetType().Name); }
            try { await client.FlushAsync(); } catch (Exception ex) { Note("fim: gravar falhou: " + ex.GetType().Name); }
        }

        // "responder" or "lida" pressed on a toast
        /// <summary>
        /// A reply asked by another Rocka app (the Cortana's social tab, app service "rocka.zap"): sent here in the background, as the
        /// reply typed in an alert is. Only our publisher's apps are heard; the person typed the words and touched "enviar" there.
        /// </summary>
        public static async Task ServeAsync(Windows.ApplicationModel.Background.IBackgroundTaskInstance task)
        {
            var details = task.TriggerDetails as Windows.ApplicationModel.AppService.AppServiceTriggerDetails;
            if (details == null) return;
            BackgroundTaskDeferral deferral = task.GetDeferral();
            CancellationTokenSource stop = new CancellationTokenSource();
            task.Canceled += (s, r) => stop.Cancel();
            bool ours = (details.CallerPackageFamilyName ?? string.Empty).EndsWith("_dq4cmwdyh1fdt", StringComparison.Ordinal);
            details.AppServiceConnection.RequestReceived += async (s, e) =>
            {
                var answer = e.GetDeferral();
                Enter();
                var result = new Windows.Foundation.Collections.ValueSet();
                // estado: "enviada"; "segue" (kept here, it goes by itself when it can: never to be sent again); "fica" (kept here, it goes when the app is opened); "nao" (surely not sent)
                DateTime deadline = DateTime.UtcNow.AddSeconds(25);   // from the asking on: a run in the background has about 30
                string kept = null;
                Zap.Host.Models.OutboxEntry entry = null;
                ZapClient sent = null, by = null;
                try
                {
                    string what = e.Request.Message.ContainsKey("do") ? e.Request.Message["do"] as string : null;
                    string jid = e.Request.Message.ContainsKey("chat") ? e.Request.Message["chat"] as string : null;
                    string text = e.Request.Message.ContainsKey("text") ? ((e.Request.Message["text"] as string) ?? string.Empty).Trim() : string.Empty;
                    if (!ours) result["error"] = "só as apps Rocka podem pedir isto";
                    else if (what != "reply" || string.IsNullOrEmpty(jid) || text.Length == 0) result["error"] = "pedido incompleto";
                    else
                    {
                        // as in ActAsync: the words are kept before the app starts, which the system may end halfway
                        kept = Keep(jid, text);
                        Task start = Task.Run(() => AppCore.StartAsync());
                        if (await Task.WhenAny(start, Task.Delay(TimeSpan.FromSeconds(22), stop.Token)) != start) throw new TimeoutException("o arranque não acabou a tempo");
                        await start;
                        ZapClient client = by = AppCore.Client;
                        if (client == null || !client.IsPaired) { Drop(kept); kept = null; throw new InvalidOperationException("o Zap não está ligado a nenhuma conta"); }
                        entry = client.Queue(jid, text, null, true);
                        Drop(kept); kept = null;
                        // not confirmed: it stays in the conversation, to be sent again with the same id (never twice)
                        if (!await SendBeforeAsync(client, entry, deadline, stop.Token)) throw new TimeoutException("não ficou confirmada");
                        result["ok"] = true;
                        result["estado"] = "enviada";   // whatever fails from here on, it was sent
                        sent = client;
                        Note("resposta enviada por outra app");
                    }
                }
                catch (Exception ex)
                {
                    bool waits = entry != null || kept != null;
                    // refused by WhatsApp: it would never go, so it leaves the conversation and the words stay where they were typed
                    // (unless an earlier try had no answer: then it may be there, and it stays, to be repeated only with the same id)
                    bool no = entry != null && by.Refused(entry.Id), doubt = no && by.InDoubt(entry.Id);
                    if (no) waits = false;
                    if (no && !doubt) try { await by.DiscardAsync(entry.Id); } catch (Exception) { }
                    result["error"] = waits || doubt ? "guardada na conversa, por confirmar" : ex.Message;
                    // with the alerts off there are no runs in the background: it goes when the app is opened
                    result["estado"] = doubt ? "talvez" : !waits ? "nao" : On ? "segue" : "fica";
                    Note("resposta de outra app: " + ex.Message);
                }
                if (!result.ContainsKey("estado")) result["estado"] = "nao";
                bool later = (string)result["estado"] == "segue";
                if (kept != null) Release(kept);
                try { await e.Request.SendResponseAsync(result); } catch (Exception) { }
                if (sent != null)
                    try { sent.MarkChatRead((string)e.Request.Message["chat"]); Clear((string)e.Request.Message["chat"]); await FinishAsync(sent); }
                    catch (Exception ex) { Note("depois da resposta: " + ex.GetType().Name); }
                if (later) try { await AgainAsync(); } catch (Exception) { }
                try { await LeaveAsync(); } catch (Exception) { }
                answer.Complete();
                deferral.Complete();
            };
        }

        /// <summary>
        /// Connects if needed and sends (when there is something to send), all before the deadline; at the deadline the send is
        /// cancelled, so nothing goes on in a process the system is about to close. False when it was not confirmed.
        /// </summary>
        private static async Task<bool> SendBeforeAsync(ZapClient client, Zap.Host.Models.OutboxEntry entry, DateTime deadline, CancellationToken stop)
        {
            _used = true;
            using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                TimeSpan left = deadline - DateTime.UtcNow;
                limit.CancelAfter(left > TimeSpan.Zero ? left : TimeSpan.Zero);
                CancellationToken token = limit.Token;
                Task work = Task.Run(async () =>
                {
                    await client.ConnectIfNeededAsync();
                    while (client.State != ZapState.Connected) await Task.Delay(300, token);
                    if (entry != null) await client.SendEntryAsync(entry, token);
                });
                Task end = Task.Delay(TimeSpan.FromMilliseconds(-1), token);
                try
                {
                    if (await Task.WhenAny(work, end) != work) await Task.WhenAny(work, Task.Delay(2000));   // lets it mark itself
                    if (!work.IsCompleted) { if (entry != null) await client.SendQueueFailedAsync(entry.Id); return false; }
                    await work;
                    return true;
                }
                catch (Exception ex)
                {
                    Note("envio no segundo plano: " + ex.Message);
                    if (entry != null) await client.SendQueueFailedAsync(entry.Id);
                    return false;
                }
            }
        }

        private static async Task ActAsync(ToastNotificationActionTriggerDetail action, CancellationToken stop)
        {
            string argument = action.Argument ?? string.Empty;
            bool reply = argument.StartsWith("reply:", StringComparison.Ordinal);
            if (!reply && !argument.StartsWith("read:", StringComparison.Ordinal)) return;
            string jid = argument.Substring(argument.IndexOf(':') + 1);
            object typed;
            string text = reply && action.UserInput.TryGetValue("text", out typed) ? (typed as string ?? string.Empty).Trim() : string.Empty;
            if (reply && text.Length == 0) return;

            // A background run has about 30 s: connecting and sending share 25 of them, and the person is always told when a
            // reply did not go. The reply is written down first, so it stays in the conversation, one touch from being sent.
            // Before the app itself starts (a cold start is slow, and the system may close it halfway) the words are kept in the settings.
            DateTime deadline = DateTime.UtcNow.AddSeconds(25);
            ZapClient client = null;
            Zap.Host.Models.OutboxEntry entry = null;
            string kept = reply ? Keep(jid, text) : null;
            bool sent = false;
            try
            {
                Task start = Task.Run(() => AppCore.StartAsync());
                if (await Task.WhenAny(start, Task.Delay(TimeSpan.FromSeconds(22), stop)) != start) throw new TimeoutException("o arranque não acabou a tempo");
                await start;
                client = AppCore.Client;
                if (client == null) throw new InvalidOperationException("o Zap não arrancou");
                if (!client.IsPaired) { Drop(kept); kept = null; throw new InvalidOperationException("sem conta ligada"); }
                if (reply) { entry = client.Queue(jid, text, null, true); Drop(kept); kept = null; }
                if (!await SendBeforeAsync(client, entry, deadline, stop)) throw new TimeoutException("não ficou confirmada");
                sent = true;   // whatever fails from here on, it went
                client.MarkChatRead(jid);
                Clear(jid);
                Note(reply ? "resposta enviada pelo aviso" : "marcada como lida pelo aviso");
            }
            catch (Exception ex)
            {
                Note("ação do aviso falhou: " + ex.Message);
                if (reply && !sent)
                {
                    string name = client != null ? client.Chats.DisplayName(jid) : null;
                    bool goes = entry != null ? !client.Refused(entry.Id) : kept != null;
                    Plain(name, Rocka.Lang.L(goes && !On ? "A resposta ainda não está confirmada. Abre o Relay para ela seguir: " : goes ? "A resposta ainda não está confirmada. Segue sozinha quando houver ligação: " : entry != null && client.InDoubt(entry.Id) ? "Não sei se a resposta foi. Vê na conversa antes de repetir: " : "A resposta não foi enviada: ") + text, jid, Late(jid));
                    if (kept != null) Release(kept);
                    if (goes) await AgainAsync();
                }
            }
            if (client != null) await FinishAsync(client);
        }

        // Answers typed in an alert, from the touch until they are in the queue: "answer:<id>" = conversation, new line, words.
        private const string Kept = "answer:";
        private static readonly HashSet<string> _held = new HashSet<string>();   // the ones a run of this process is taking care of

        private static string Keep(string jid, string text)
        {
            string key = Kept + Guid.NewGuid().ToString("N");
            lock (_held) _held.Add(key);
            try { ApplicationData.Current.LocalSettings.Values[key] = DateTime.UtcNow.Ticks + "\n" + jid + "\n" + text; }
            catch (Exception ex) { Note("resposta: não ficou guardada: " + ex.GetType().Name); Release(key); return null; }   // too long for a setting
            return key;
        }

        private static void Release(string key) { lock (_held) _held.Remove(key); }

        private static void Drop(string key)
        {
            if (key == null) return;
            try { ApplicationData.Current.LocalSettings.Values.Remove(key); } catch (Exception) { }
            Release(key);
        }

        /// <summary>Puts in the queue the answers a run left behind when it was closed before the app had started.</summary>
        public static void PickUp(ZapClient client)
        {
            try
            {
                if (client == null || !client.IsPaired) return;
                var values = ApplicationData.Current.LocalSettings.Values;
                lock (_held)   // two runs at once never take the same one
                foreach (string key in values.Keys.Where(k => k.StartsWith(Kept, StringComparison.Ordinal)).ToList())
                {
                    if (_held.Contains(key)) continue;
                    string[] p = ((values[key] as string) ?? string.Empty).Split(new[] { '\n' }, 3);
                    values.Remove(key);
                    long ticks;
                    if (p.Length != 3 || !long.TryParse(p[0], out ticks)) continue;
                    // an old one is not sent by itself (as in the queue): it waits in the conversation for a touch
                    bool fresh = DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc) < TimeSpan.FromHours(2);
                    Zap.Host.Models.OutboxEntry entry = client.Queue(p[1], p[2], null, fresh);
                    // marked as failed also when recent: only those are looked at by SendLateRepliesAsync, and only they offer a touch to repeat
                    Task mark = client.SendQueueFailedAsync(entry.Id);
                    Note("resposta de um aviso retomada");
                }
            }
            catch (Exception ex) { Note("retomar respostas: " + ex.GetType().Name); }
        }

        /// <summary>A video that failed after its conversation was left: told in an alert, or nobody would know.</summary>
        public static void NotSent(string jid, string why)
        {
            ZapClient client = AppCore.Client;
            Plain(client != null ? client.Chats.DisplayName(jid) : null, why, jid, Late(jid));
        }

        // a fresh run, with its own time, for an answer that did not fit in this one (when the phone allows it; if not, the next look does it)
        private static async Task AgainAsync()
        {
            try
            {
                foreach (var t in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name == Now).ToList()) t.Value.Unregister(false);
                TryAdd(Now, NowTrigger, false);
                Note("nova tentativa pedida: " + await NowTrigger.RequestAsync());
            }
            catch (Exception ex) { Note("nova tentativa: " + ex.GetType().Name); }
        }

        private static string Late(string jid) { string t = "r" + Tag(jid); return t.Length > 16 ? t.Substring(0, 16) : t; }

        /// <summary>The answer that was waiting got through: its warning and the message's alert go away.</summary>
        public static void LateSent(string jid)
        {
            Note("resposta em atraso enviada");
            try { ToastNotificationManager.History.Remove(Late(jid), "chats"); } catch (Exception) { }
            Clear(jid);
        }

        // a live message while the app runs out of sight, or in another conversation
        public static void Live(ZapMessage m)
        {
            if (m == null || m.FromMe) return;
            // the tile and the lock screen follow every live message (the lock screen app is asked to paint again)
            try { if (AppCore.Client != null) TileService.UpdateNow(AppCore.Client); } catch (Exception) { }
            if (!(On || AlwaysOn.Active)) return;   // always connected: alerts even with the 15-minute look off
            if (InForeground && m.ChatJid == OpenChat) return;
            ZapClient client = AppCore.Client;
            if (client == null) return;
            ZapChat chat = client.Chats.GetChat(m.ChatJid);
            if (chat != null && chat.Archived) return;
            string text = Ui.Brief(m.Text);
            if (chat != null && chat.IsGroup && !string.IsNullOrEmpty(m.SenderJid)) text = client.Chats.DisplayName(m.SenderJid) + ": " + text;
            Toast(client, m.ChatJid, text, chat != null ? chat.Unread : 1);
        }

        // ---- silenced conversations: no alert from them (kept on this phone only) ----
        private static HashSet<string> _muted;

        private static HashSet<string> Muted
        {
            get
            {
                if (_muted == null)
                {
                    object v = ApplicationData.Current.LocalSettings.Values["muted"];
                    _muted = new HashSet<string>(((v as string) ?? string.Empty).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
                }
                return _muted;
            }
        }

        /// <summary>The setting changed under us (a backup put back).</summary>
        public static void ReadMutedAgain() { _muted = null; }

        public static bool IsMuted(string jid) { return jid != null && Muted.Contains(jid); }

        public static void SetMuted(string jid, bool muted)
        {
            if (jid == null) return;
            if (muted) Muted.Add(jid); else Muted.Remove(jid);
            ApplicationData.Current.LocalSettings.Values["muted"] = string.Join("|", Muted);
            if (muted) Clear(jid);
        }

        private static void Toast(ZapClient client, string jid, string text, int unread)
        {
            if (IsMuted(jid)) return;
            try
            {
                string name = client.Chats.DisplayName(jid);
                XmlDocument x = new XmlDocument();
                string photo = AvatarCache.LargePathFor(jid);
                string image = string.IsNullOrEmpty(photo) ? string.Empty : "<image placement=\"appLogoOverride\" hint-crop=\"circle\" src=\"" + photo + "\"/>";
                x.LoadXml("<toast><visual><binding template=\"ToastGeneric\">" + image + "<text></text><text></text></binding></visual>"
                    + "<actions><input id=\"text\" type=\"text\" placeHolderContent=\"responder\"/>"
                    + "<action content=\"enviar\" arguments=\"\" activationType=\"background\" hint-inputId=\"text\"/>"
                    + "<action content=\"lida\" arguments=\"\" activationType=\"background\"/></actions></toast>");
                ((XmlElement)x.SelectSingleNode("/toast")).SetAttribute("launch", "chat:" + jid);
                XmlNodeList t = x.GetElementsByTagName("text");
                t[0].InnerText = name ?? "WhatsApp";
                t[1].InnerText = (unread > 1 ? unread + " mensagens · " : string.Empty) + (text ?? string.Empty);
                XmlNodeList a = x.GetElementsByTagName("action");
                ((XmlElement)a[0]).SetAttribute("arguments", "reply:" + jid);
                ((XmlElement)a[1]).SetAttribute("arguments", "read:" + jid);
                ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(x) { Tag = Tag(jid), Group = "chats" });
            }
            catch (Exception ex) { Note("aviso falhou: " + ex.GetType().Name + " " + ex.Message); }
        }

        private static void Plain(string title, string text, string jid, string tag = null)
        {
            try
            {
                XmlDocument x = new XmlDocument();
                x.LoadXml("<toast><visual><binding template=\"ToastGeneric\"><text></text><text></text></binding></visual></toast>");
                ((XmlElement)x.SelectSingleNode("/toast")).SetAttribute("launch", "chat:" + jid);
                XmlNodeList t = x.GetElementsByTagName("text");
                t[0].InnerText = title ?? "WhatsApp";
                t[1].InnerText = text ?? string.Empty;
                ToastNotification toast = new ToastNotification(x);
                if (tag != null) { toast.Tag = tag; toast.Group = "chats"; }
                ToastNotificationManager.CreateToastNotifier().Show(toast);
            }
            catch (Exception) { }
        }

        /// <summary>A conversation that was opened takes its toast away.</summary>
        public static void Clear(string jid)
        {
            try { ToastNotificationManager.History.Remove(Tag(jid), "chats"); } catch (Exception) { }
            try { ToastNotificationManager.History.Remove(Late(jid), "chats"); } catch (Exception) { }   // and "still waiting to go"
        }

        // tags are at most 16 characters
        private static string Tag(string jid)
        {
            string id = (jid ?? string.Empty).Split('@')[0];
            return id.Length > 16 ? id.Substring(id.Length - 16) : id;
        }
    }
}

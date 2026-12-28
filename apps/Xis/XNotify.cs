using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace Xis
{
    // X's bell and envelope, on this phone: every 15 minutes (with internet) the two counts X keeps are asked for; when one grows, a toast
    // says so, and the tile shows the total. Touching the toast opens that page of X in the browser. Off from the "..." menu.
    internal static class XNotify
    {
        private const string Task15 = "XisCheck", TaskAct = "XisToastAction";
        private static System.Collections.Generic.List<string> _lastTexts = new System.Collections.Generic.List<string>();

        public static bool On
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["notify"]; return !(v is bool) || (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["notify"] = value; }
        }

        public static async Task RegisterAsync()
        {
            try
            {
                foreach (var t in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name == Task15 || t.Value.Name == TaskAct).ToList()) t.Value.Unregister(false);
                if (!On) return;
                BackgroundAccessStatus status = await BackgroundExecutionManager.RequestAccessAsync();
                if (status == BackgroundAccessStatus.DeniedByUser || status == BackgroundAccessStatus.DeniedBySystemPolicy) { XApi.Log("avisos: segundo plano recusado (" + status + ")"); return; }
                BackgroundTaskBuilder b = new BackgroundTaskBuilder { Name = Task15 };
                b.SetTrigger(new TimeTrigger(15, false));
                b.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                b.Register();
                // the answer and the like of an alert: without this task the system throws them away and nobody is told
                BackgroundTaskBuilder act = new BackgroundTaskBuilder { Name = TaskAct };
                act.SetTrigger(new ToastNotificationActionTrigger());
                act.Register();
                XApi.Log("avisos: ligados (cada 15 min)");
            }
            catch (Exception ex) { XApi.Log("avisos: registo falhou " + ex.HResult.ToString("X")); }
        }

        public static async Task RunAsync(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral deferral = task.GetDeferral();
            try
            {
                ToastNotificationActionTriggerDetail action = task.TriggerDetails as ToastNotificationActionTriggerDetail;
                if (action != null) await ActAsync(action, task); else await CheckAsync(false);
            }
            catch (Exception ex) { XApi.Log("avisos: falhou " + ex.GetType().Name); }
            finally { deferral.Complete(); }
        }

        /// <summary>One look at the counts. Toasts only what is new since the last look (a count that grew).</summary>
        public static async Task<string> CheckAsync(bool showAlways)
        {
            if (!XApi.SignedIn) return "sem sessão";
            XApi.Restore();
            int session = XApi.Session;
            int[] now = await XApi.BadgeAsync();
            var values = ApplicationData.Current.LocalSettings.Values;
            int lastN = values["seenN"] is int ? (int)values["seenN"] : 0, lastD = values["seenD"] is int ? (int)values["seenD"] : 0;
            if (now[0] > lastN || showAlways && now[0] > 0)
            {
                // who did what: X's own sentences for the new ones (at most three toasts), the count if they cannot be read
                int fresh = Math.Max(1, Math.Min(3, now[0] - (showAlways ? 0 : lastN)));
                bool told = false;
                try
                {
                    System.Collections.Generic.List<Notif> list = await XApi.NotificationsAsync();
                    if (session != XApi.Session) return "a conta mudou";
                    _lastTexts = list.Take(3).Select(x => x.Text).ToList();
                    for (int i = 0; i < Math.Min(fresh, list.Count); i++)
                    {
                        Notif n = list[i];
                        // a tag of its own per post (not "n0".."n2"): a new look no longer wipes the older ones from the action centre
                        string tag = !string.IsNullOrEmpty(n.TweetId) ? "t" + (n.TweetId.Length > 15 ? n.TweetId.Substring(n.TweetId.Length - 15) : n.TweetId) : "n" + ((uint)(n.Text ?? string.Empty).GetHashCode() % 100000000);
                        Toast(tag, n.Text, n.Quote, n.Avatars.Count > 0 ? n.Avatars[0] : null, "notifications", n.CanAnswer ? n.TweetId : null);
                        told = true;
                    }
                }
                catch (Exception) { }
                if (session != XApi.Session) return "a conta mudou";   // told of one account, an answer would go in the other's name
                if (!told) Toast("notif", now[0] == 1 ? "1 notificação nova" : now[0] + Rocka.Lang.L(" notificações novas"), null, null, "notifications");
            }
            if (now[1] > lastD || showAlways && now[1] > 0) Toast("dm", now[1] == 1 ? "1 mensagem por ler" : now[1] + Rocka.Lang.L(" mensagens por ler"), null, null, "messages");
            values["seenN"] = now[0]; values["seenD"] = now[1];
            // for the lock screen app: the counts (the lines are what the latest notifications say, when they were read above)
            Rocka.Resumo resumo = new Rocka.Resumo { App = "x", Title = "X", Count = now[0] + now[1] };
            if (now[0] > 0) resumo.Private.Add(now[0] == 1 ? Rocka.Lingua.T("1 notificação", "1 notification") : string.Format(Rocka.Lingua.T("{0} notificações", "{0} notifications"), now[0]));
            if (now[1] > 0) resumo.Private.Add(now[1] == 1 ? Rocka.Lingua.T("1 mensagem", "1 message") : string.Format(Rocka.Lingua.T("{0} mensagens", "{0} messages"), now[1]));
            resumo.Lines.AddRange(_lastTexts.Count > 0 ? _lastTexts : resumo.Private);
            await resumo.WriteAsync();
            Badge(now[0] + now[1]);
            return now[0] + " notificações, " + now[1] + " mensagens";
        }

        /// <summary>Another account comes in: what was told of the last one goes.</summary>
        public static void Forget() { _lastTexts = new System.Collections.Generic.List<string>(); MarkSeen(); }

        /// <summary>Seen in the app: the next look toasts only what comes after.</summary>
        public static void MarkSeen()
        {
            try { ToastNotificationManager.History.Clear(); } catch (Exception) { }
        }

        private static string Esc2(string s) { return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }

        // a toast that opens the app on the given page ("notifications" or "messages"), with the face of who did it
        // "reply:<id>" with the typed text, or "like:<id>": done from the toast, a failure told in a toast of its own
        /// <summary>
        /// A reply or a like asked by another Rocka app (the Cortana's social tab, app service "rocka.x"), done here in the background as
        /// the alert's own buttons do. Only our publisher's apps are heard; the person typed and touched the button there.
        /// </summary>
        public static async Task ServeAsync(Windows.ApplicationModel.Background.IBackgroundTaskInstance task)
        {
            var details = task.TriggerDetails as Windows.ApplicationModel.AppService.AppServiceTriggerDetails;
            if (details == null) return;
            var deferral = task.GetDeferral();
            bool ours = (details.CallerPackageFamilyName ?? string.Empty).EndsWith("_dq4cmwdyh1fdt", StringComparison.Ordinal);
            details.AppServiceConnection.RequestReceived += async (s, e) =>
            {
                var answer = e.GetDeferral();
                var result = new Windows.Foundation.Collections.ValueSet();
                try
                {
                    string what = e.Request.Message.ContainsKey("do") ? e.Request.Message["do"] as string : null;
                    string id = e.Request.Message.ContainsKey("id") ? e.Request.Message["id"] as string : null;
                    string text = e.Request.Message.ContainsKey("text") ? ((e.Request.Message["text"] as string) ?? string.Empty).Trim() : string.Empty;
                    if (!ours) result["error"] = "só as apps Rocka podem pedir isto";
                    else if (!XApi.SignedIn) result["error"] = "o X não tem sessão";
                    else if (string.IsNullOrEmpty(id)) result["error"] = "pedido incompleto";
                    else
                    {
                        XApi.Restore();
                        if (what == "reply" && text.Length > 280) result["error"] = Rocka.Lang.L("a resposta passa os 280 caracteres");   // never cut and sent as if whole
                        else if (what == "reply" && text.Length > 0) { await XApi.PostAsync(text, id); XApi.Log("cortana: resposta enviada"); result["ok"] = true; }
                        else if (what == "like") { await XApi.LikeAsync(new Tweet { Id = id }, true); XApi.Log("cortana: gosto dado"); result["ok"] = true; }
                        else result["error"] = "pedido incompleto";
                    }
                }
                catch (Exception ex) { XException x = ex as XException; result["error"] = x != null && x.Unsure ? "?" : ex.Message; XApi.Log("cortana: falhou " + ex.Message); }
                try { await e.Request.SendResponseAsync(result); } catch (Exception) { }
                answer.Complete();
                deferral.Complete();
            };
        }

        private static async Task ActAsync(ToastNotificationActionTriggerDetail action, IBackgroundTaskInstance run)
        {
            string arg = action.Argument ?? string.Empty;
            int colon = arg.IndexOf(':');
            if (colon < 0) return;
            string kind = arg.Substring(0, colon), id = arg.Substring(colon + 1);
            object typed;
            string text = action.UserInput.TryGetValue("text", out typed) ? ((typed as string) ?? string.Empty).Trim() : string.Empty;
            try
            {
                if (!XApi.SignedIn) throw new InvalidOperationException("sem sessão");
                XApi.Restore();
                if (kind == "reply")
                {
                    if (text.Length == 0) return;
                    if (!await Rocka.Falhas.InTimeAsync(run, () => XApi.PostAsync(text, id))) throw new XException("tempo esgotado") { Unsure = true };
                    XApi.Log("aviso: resposta enviada");
                }
                else if (kind == "like")
                {
                    if (!await Rocka.Falhas.InTimeAsync(run, () => XApi.LikeAsync(new Tweet { Id = id }, true))) throw new XException("Sem ligação ao X.");
                    XApi.Log("aviso: gosto dado");
                }
            }
            catch (Exception ex)
            {
                XApi.Log("aviso: ação falhou " + ex.Message);
                // the words typed come back, so that they can be copied
                XException x = ex as XException;
                bool unsure = x != null && x.Unsure;
                Toast("fail", kind == "reply" ? (unsure ? "Não sei se a resposta foi: confirma antes de repetir." : "A resposta não foi enviada.") : "O gosto não foi dado.", kind == "reply" ? text : Rocka.Falhas.Say(ex), null, "notifications", null, true);
            }
        }

        private static void Toast(string tag, string text, string detail, string face, string page, string tweetId = null, bool whole = false)
        {
            try
            {
                string img = string.IsNullOrEmpty(face) ? string.Empty : "<image placement=\"appLogoOverride\" hint-crop=\"circle\" src=\"" + Esc2(face) + "\"/>";
                string more = string.IsNullOrEmpty(detail) ? string.Empty : "<text>" + Esc2(detail.Length > 120 && !whole ? detail.Substring(0, 120) + "…" : detail) + "</text>";
                XmlDocument x = new XmlDocument();
                // a post behind it (a reply, a mention): answer it or like it right there
                string actions = string.IsNullOrEmpty(tweetId) ? string.Empty
                    : "<actions><input id=\"text\" type=\"text\" placeHolderContent=\"" + Esc2(Rocka.Lang.L("responder")) + "\"/>"
                    + "<action content=\"" + Esc2(Rocka.Lang.L("enviar")) + "\" arguments=\"reply:" + Esc2(tweetId) + "\" activationType=\"background\" hint-inputId=\"text\"/>"
                    + "<action content=\"" + Esc2(Rocka.Lang.L("gosto")) + "\" arguments=\"like:" + Esc2(tweetId) + "\" activationType=\"background\"/></actions>";
                x.LoadXml("<toast launch=\"" + page + "\"><visual><binding template=\"ToastGeneric\"><text>" + Esc2(Rocka.Lang.L(text)) + "</text>" + more + img + "</binding></visual>" + actions + "</toast>");
                ToastNotification n = new ToastNotification(x) { Tag = tag, Group = "x" };
                ToastNotificationManager.CreateToastNotifier().Show(n);
            }
            catch (Exception) { }
        }

        /// <summary>The live tile: the five newest posts of "a seguir", in turn (who, and the start of what they wrote).</summary>
        /// <summary>The live tile: the five newest posts of "a seguir", in the ecosystem's tile (Common\LiveTile).</summary>
        /// <summary>Tile without names or posts (setting "tilePrivate").</summary>
        public static bool Private
        {
            get { return Windows.Storage.ApplicationData.Current.LocalSettings.Values["tilePrivate"] as bool? == true; }
            set { Windows.Storage.ApplicationData.Current.LocalSettings.Values["tilePrivate"] = value; }
        }

        public static void UpdateTile(System.Collections.Generic.IEnumerable<Tweet> posts)
        {
            System.Collections.Generic.List<Rocka.TileItem> items = new System.Collections.Generic.List<Rocka.TileItem>();
            if (Private)
            {
                // private: no names or words on Start, only the app's own tile (the badge keeps the count)
                System.Threading.Tasks.Task clear = Rocka.LiveTile.ShowAsync(items);
                return;
            }
            foreach (Tweet t in posts)
            {
                if (t == null || string.IsNullOrEmpty(t.Text) || items.Count >= 5) continue;
                items.Add(new Rocka.TileItem { Head = t.Name, Body = t.Text, ImageUrl = t.PhotoUrl });
            }
            System.Threading.Tasks.Task show = ShowPublicAsync(items);
        }

        // a tile drawn while "private" was switched on is wiped again at the end
        private static async System.Threading.Tasks.Task ShowPublicAsync(System.Collections.Generic.List<Rocka.TileItem> items)
        {
            await Rocka.LiveTile.ShowAsync(items);
            if (Private) await Rocka.LiveTile.ShowAsync(new System.Collections.Generic.List<Rocka.TileItem>());
        }

        private static string Esc(string s) { return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }

        private static void Badge(int count)
        {
            try
            {
                if (count <= 0) { BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear(); return; }
                XmlDocument b = new XmlDocument();
                b.LoadXml("<badge value=\"" + Math.Min(count, 99) + "\"/>");
                BadgeUpdateManager.CreateBadgeUpdaterForApplication().Update(new BadgeNotification(b));
            }
            catch (Exception) { }
        }
    }
}

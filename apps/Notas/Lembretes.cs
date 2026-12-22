using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Rocka;

namespace Notas
{
    /// <summary>
    /// What the notes give the rest of the phone: the reminders as scheduled toasts (they ring with the app closed, with no background
    /// task: the system keeps them), the summary in the shared folder for the Cortana and the lock screen, and the live tile.
    /// </summary>
    internal static class Lembretes
    {
        // the publisher part of every Rocka package family name: only our apps may save without a tap
        public const string Publisher = "_dq4cmwdyh1fdt";

        public static bool FromRocka(string callerFamily)
        {
            return !string.IsNullOrEmpty(callerFamily) && callerFamily.StartsWith("Rocka.", StringComparison.Ordinal) && callerFamily.EndsWith(Publisher, StringComparison.Ordinal);
        }

        /// <summary>All reminders of the app scheduled again: a single one once, a repeating one for its next two weeks (renewed at every start).</summary>
        public static void Schedule(IEnumerable<Nota> all)
        {
            ToastNotifier notifier = ToastNotificationManager.CreateToastNotifier();
            foreach (ScheduledToastNotification old in notifier.GetScheduledToastNotifications())
            {
                try { notifier.RemoveFromSchedule(old); } catch (Exception) { }
            }
            DateTime now = DateTime.Now, soon = now.AddSeconds(5);
            int count = 0;
            foreach (Nota n in Store.Upcoming(all))
            {
                if (count >= 200) break;
                DateTime at = n.Repeat == Quando.Never ? n.WhenLocal : Quando.Next(n.WhenLocal, n.Repeat, soon);
                if (at <= soon) continue;   // late: it shows in the list, it does not ring again
                int times = n.Repeat == Quando.Daily ? 14 : n.Repeat == Quando.Weekly ? 6 : 1;
                for (int i = 0; i < times; i++, at = at.AddDays(n.Repeat == Quando.Weekly ? 7 : 1))
                {
                    XmlDocument x = new XmlDocument();
                    x.LoadXml(ToastXml(n, at));
                    string tag = n.Id + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    ScheduledToastNotification t = new ScheduledToastNotification(x, new DateTimeOffset(at)) { Id = tag, Tag = tag, Group = "notas" };
                    try { notifier.AddToSchedule(t); count++; } catch (Exception) { }
                }
            }
        }

        // a reminder the system shows as such: it stays on screen until answered, with "later" (10 min, 1 h, tomorrow), done and close
        private static string ToastXml(Nota n, DateTime at)
        {
            string text = Esc(n.Text.Length > 0 ? n.Text : Lingua.T("Lembrete", "Reminder"));
            string when = Esc(Quando.Say(at, at, Lingua.Pt) + (n.Repeat == Quando.Daily ? Lingua.T(" · todos os dias", " · every day") : n.Repeat == Quando.Weekly ? Lingua.T(" · todas as semanas", " · every week") : string.Empty));
            return "<toast scenario=\"reminder\" launch=\"nota=" + n.Id + "\">"
                + "<visual><binding template=\"ToastGeneric\"><text>" + text + "</text><text>" + when + "</text></binding></visual>"
                + "<actions>"
                + "<input id=\"snoozeTime\" type=\"selection\" defaultInput=\"10\">"
                + "<selection id=\"10\" content=\"" + Lingua.T("daqui a 10 minutos", "in 10 minutes") + "\"/>"
                + "<selection id=\"60\" content=\"" + Lingua.T("daqui a 1 hora", "in 1 hour") + "\"/>"
                + "<selection id=\"1440\" content=\"" + Lingua.T("amanhã", "tomorrow") + "\"/>"
                + "</input>"
                + "<action activationType=\"system\" arguments=\"snooze\" hint-inputId=\"snoozeTime\" content=\"\"/>"
                + "<action activationType=\"foreground\" arguments=\"feito=" + n.Id + "\" content=\"" + Lingua.T("Feito", "Done") + "\"/>"
                + "<action activationType=\"system\" arguments=\"dismiss\" content=\"\"/>"
                + "</actions>"
                + "<audio src=\"ms-winsoundevent:Notification.Reminder\"/>"
                + "</toast>";
        }

        /// <summary>
        /// notas.json in the shared folder: an unread summary like the other apps leave (count 0: a reminder is not a message), with what
        /// is due today in "due" and the next reminders in "items", for the Cortana to read out and show in her agenda.
        /// </summary>
        public static async Task WriteSummaryAsync(IEnumerable<Nota> all)
        {
            DateTime now = DateTime.Now;
            List<Nota> next = Store.Upcoming(all).ToList();
            int due = next.Count(n => n.WhenLocal.Date <= now.Date);
            JsonArray lines = new JsonArray(), priv = new JsonArray(), items = new JsonArray();
            foreach (Nota n in next.Take(5))
            {
                string when = Quando.Say(n.WhenLocal, now, Lingua.Pt);
                lines.Add(JsonValue.CreateStringValue(when + " · " + n.Text));
                priv.Add(JsonValue.CreateStringValue(Lingua.T("lembrete ", "reminder ") + when));
            }
            foreach (Nota n in next.Take(30))
            {
                JsonObject o = new JsonObject();
                o["id"] = JsonValue.CreateStringValue(n.Id);
                o["text"] = JsonValue.CreateStringValue(n.Text);
                o["when"] = JsonValue.CreateNumberValue(n.When);
                o["repeat"] = JsonValue.CreateNumberValue(n.Repeat);
                items.Add(o);
            }
            JsonObject root = new JsonObject();
            root["v"] = JsonValue.CreateNumberValue(Formatos.Resumo);
            root["app"] = JsonValue.CreateStringValue("notas");
            root["count"] = JsonValue.CreateNumberValue(0);
            root["due"] = JsonValue.CreateNumberValue(due);
            root["title"] = JsonValue.CreateStringValue(Lingua.T("Lembretes", "Reminders"));
            root["updated"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            root["lines"] = lines;
            root["private"] = priv;
            root["items"] = items;
            try { await Formatos.WriteAsync("notas.json", root); } catch (Exception) { return; }
            await Resumo.PokeLockAsync();
        }

        /// <summary>The tile: the next reminders, one per face; with none, the newest notes.</summary>
        public static Task ShowTileAsync(IEnumerable<Nota> all)
        {
            DateTime now = DateTime.Now;
            List<TileItem> faces = Store.Upcoming(all).Take(5).Select(n => new TileItem { Head = Quando.Say(n.WhenLocal, now, Lingua.Pt), Body = n.Text }).ToList();
            if (faces.Count == 0)
                faces = all.Where(n => !n.Done && n.Text.Length > 0).OrderByDescending(n => n.Updated).Take(3).Select(n => new TileItem { Head = n.Text, Body = string.Empty }).ToList();
            return LiveTile.ShowAsync(faces);
        }

        private static string Esc(string s)
        {
            if (s.Length > 200) s = s.Substring(0, 200);
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }
    }
}

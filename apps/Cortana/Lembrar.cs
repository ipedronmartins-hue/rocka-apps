using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.AppService;
using Windows.Data.Json;
using Windows.Foundation.Collections;
using Windows.System;

namespace Cortana
{
    /// <summary>
    /// The Cortana and the Notas app (docs/ecossistema.md 2.4): "lembra-me de ligar ao Pedro amanhã às 9" is read here (Rocka.Quando)
    /// and saved by the Notas through its app service, without leaving the Cortana; the Notas rings at the time, even closed. "Que
    /// lembretes tenho?" and the agenda tab read the summary the Notas leaves in the shared folder (notas.json, its "items").
    /// </summary>
    internal static class Lembrar
    {
        private const string Family = "Rocka.Notas_dq4cmwdyh1fdt";

        private static bool Pt { get { return !L.En; } }

        public static async Task<string> SaveAsync(string said)
        {
            said = (said ?? string.Empty).Trim().TrimEnd('.', '!', '?');
            if (said.Length == 0)
            {
                await OpenAsync("rocka-notas:");
                return L.T("De quê? Abri as Notas.", "Of what? I opened Notes.");
            }
            DateTime now = DateTime.Now;
            Rocka.Quando q = Rocka.Quando.Parse(said, now);
            string text = q.Text.Length > 0 ? q.Text : said;
            long when = q.When.HasValue ? new DateTimeOffset(q.When.Value).ToUnixTimeSeconds() : 0;

            ValueSet answer = await CallAsync(new ValueSet { { "do", "guardar" }, { "texto", text }, { "quando", when }, { "repetir", q.Repeat } });
            if (answer != null && answer.ContainsKey("ok") && answer["ok"] is bool && (bool)answer["ok"])
            {
                if (!q.When.HasValue) return L.T("Guardei nas notas: ", "Saved to your notes: ") + text + ".";
                string repeat = q.Repeat == Rocka.Quando.Daily ? L.T(", todos os dias", ", every day") : q.Repeat == Rocka.Quando.Weekly ? L.T(", todas as semanas", ", every week") : string.Empty;
                return L.T("Está combinado. Lembro-te ", "Done. I'll remind you ") + Rocka.Quando.Speak(q.When.Value, now, Pt) + repeat + ": " + text + ".";
            }

            // the Notas is not installed or too old to listen: it opens with the reminder written, to be saved with a tap
            string uri = "rocka-notas:?escrever&texto=" + Uri.EscapeDataString(text) + "&quando=" + when.ToString(CultureInfo.InvariantCulture) + "&repetir=" + q.Repeat.ToString(CultureInfo.InvariantCulture);
            if (await OpenAsync(uri)) return L.T("Abri as Notas com o lembrete escrito. Toca em guardar.", "I opened Notes with the reminder written. Tap save.");
            return L.T("Para lembretes preciso da app Notas. Instala-a pela Loja.", "Reminders need the Notes app. Install it from the Store app.");
        }

        /// <summary>The reminders to come, as one sentence to read and to speak.</summary>
        public static async Task<string> ListAsync()
        {
            List<Item> items = await ItemsAsync();
            DateTime now = DateTime.Now;
            if (items.Count == 0) return L.T("Não tens lembretes marcados.", "You have no reminders.");
            List<Item> late = items.Where(i => i.When <= now).ToList();
            List<Item> next = items.Where(i => i.When > now).Take(3).ToList();
            List<string> parts = new List<string>();
            foreach (Item i in next) parts.Add(Rocka.Quando.Speak(i.When, now, Pt) + ", " + i.Text);
            string head = items.Count == 1 ? L.T("Tens um lembrete", "You have one reminder") : L.T("Tens " + items.Count + " lembretes", "You have " + items.Count + " reminders");
            string body = parts.Count == 0 ? string.Empty : ": " + string.Join("; ", parts);
            string behind = late.Count == 0 ? string.Empty : late.Count == 1 ? L.T(". Um ficou para trás: ", ". One is overdue: ") + late[0].Text : L.T(". " + late.Count + " ficaram para trás.", ". " + late.Count + " are overdue.");
            return head + body + behind + ".";
        }

        /// <summary>The reminders as lines of the agenda tab (and of the "não te esqueças" card), within the days asked.</summary>
        public static async Task<List<Appt>> AgendaAsync(int days)
        {
            List<Appt> list = new List<Appt>();
            DateTime now = DateTime.Now, end = now.Date.AddDays(days);
            foreach (Item i in await ItemsAsync())
            {
                if (i.When >= end) continue;
                bool late = i.When <= now;
                string day = late ? L.T("atrasado", "overdue")
                    : i.When.Date == now.Date ? L.T("hoje", "today")
                    : i.When.Date == now.Date.AddDays(1) ? L.T("amanhã", "tomorrow")
                    : Palette.DayNames[(int)i.When.DayOfWeek] + " " + i.When.Day;
                list.Add(new Appt
                {
                    Subject = i.Text, Day = day, When = i.When.ToString("HH:mm", CultureInfo.InvariantCulture), Where = L.T("lembrete", "reminder"),
                    Start = late ? now : i.When, IsReminder = true, Open = "rocka-notas:?nota=" + Uri.EscapeDataString(i.Id),
                });
            }
            return list;
        }

        internal sealed class Item
        {
            public string Id;
            public string Text;
            public DateTime When;
        }

        private static async Task<List<Item>> ItemsAsync()
        {
            List<Item> list = new List<Item>();
            JsonObject root = await Rocka.Formatos.ReadAsync("notas.json", Rocka.Formatos.Resumo);
            if (root == null) return list;
            // a summary left by a Notas removed long ago says nothing true: older than two weeks, it is not read
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)root.GetNamedNumber("updated", 0) > 14 * 86400) return list;
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject o = v.GetObject();
                long when = (long)o.GetNamedNumber("when", 0);
                if (when <= 0) continue;
                list.Add(new Item { Id = o.GetNamedString("id", string.Empty), Text = o.GetNamedString("text", string.Empty), When = DateTimeOffset.FromUnixTimeSeconds(when).LocalDateTime });
            }
            return list.OrderBy(i => i.When).ToList();
        }

        private static async Task<ValueSet> CallAsync(ValueSet message)
        {
            try
            {
                using (AppServiceConnection c = new AppServiceConnection { AppServiceName = "rocka.notas", PackageFamilyName = Family })
                {
                    if (await c.OpenAsync() != AppServiceConnectionStatus.Success) return null;
                    AppServiceResponse r = await c.SendMessageAsync(message);
                    return r.Status == AppServiceResponseStatus.Success ? r.Message : null;
                }
            }
            catch (Exception) { return null; }
        }

        private static async Task<bool> OpenAsync(string uri)
        {
            try { return await Launcher.LaunchUriAsync(new Uri(uri)); }
            catch (Exception) { return false; }
        }
    }
}

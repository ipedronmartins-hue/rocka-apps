using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml;

namespace Agenda
{
    public sealed class ListaT
    {
        public string Id;
        public string Name { get; set; }
        public override string ToString() { return Name; }
    }

    /// <summary>One task as the list shows it.</summary>
    public sealed class Tarefa
    {
        public string Id, List, Parent = string.Empty, Position = string.Empty, Etag = string.Empty, Notes = string.Empty;
        public string Title { get; set; }
        public DateTime? Day;   // Google keeps only the day of a task, never the hour
        public bool Done { get; set; }
        public Thickness Inset { get { return new Thickness(Parent.Length > 0 ? 28 : 0, 0, 0, 0); } }
        public string Shown { get { return string.IsNullOrWhiteSpace(Title) ? Rocka.Lang.L("(sem título)") : Title; } }
        public double Ink { get { return Done ? 0.5 : 1; } }
        public Windows.UI.Text.TextDecorations Strike { get { return Done ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None; } }
        public string Tick { get { return Done ? "\uE73A" : "\uE739"; } }
        public string TickName { get { return Done ? Rocka.Lingua.T("marcar como por fazer", "mark as not done") : Rocka.Lingua.T("marcar como feita", "mark as done"); } }
        public string Below
        {
            get
            {
                string s = !Day.HasValue ? string.Empty : Day == DateTime.Today ? Rocka.Lang.L("hoje") : Day == DateTime.Today.AddDays(1) ? Rocka.Lang.L("amanhã") : Day.Value.ToString("ddd d MMM", Rocka.Lang.Dates);
                if (Day < DateTime.Today && !Done) s += " · " + Rocka.Lingua.T("atrasada", "late");
                string n = (Notes ?? string.Empty).Trim().Replace('\n', ' ');
                return n.Length == 0 ? s : s.Length == 0 ? n : s + " · " + n;
            }
        }
        public Visibility BelowVisibility { get { return Below.Length == 0 ? Visibility.Collapsed : Visibility.Visible; } }
    }

    /// <summary>Google Tasks: the lists, and the tasks of one. What was seen last stays on the phone to be read with no network; changes go to Google at once, or are refused.</summary>
    internal static class Tarefas
    {
        private const string Root = "https://tasks.googleapis.com/tasks/v1/", FileName = "tarefas.json";
        private static string Q(string s) { return Uri.EscapeDataString(s); }

        internal static async Task<List<ListaT>> ListsAsync()
        {
            List<ListaT> all = new List<ListaT>();
            string page = string.Empty;
            do
            {
                JsonObject root = await GoogleApi.GetAsync(Root + "users/@me/lists?maxResults=100" + (page.Length == 0 ? string.Empty : "&pageToken=" + Q(page)));
                foreach (IJsonValue v in GoogleApi.A(root, "items")) if (v.ValueType == JsonValueType.Object) all.Add(new ListaT { Id = GoogleApi.S(v.GetObject(), "id"), Name = GoogleApi.S(v.GetObject(), "title") });
                page = GoogleApi.S(root, "nextPageToken");
            }
            while (page.Length > 0);
            return all;
        }

        internal static async Task<List<Tarefa>> OfAsync(string list, bool done)
        {
            List<Tarefa> all = new List<Tarefa>();
            string page = string.Empty;
            do
            {
                // those done in Google's own apps are "hidden" ones
                JsonObject root = await GoogleApi.GetAsync(Root + "lists/" + Q(list) + "/tasks?maxResults=100&showCompleted=" + (done ? "true&showHidden=true" : "false") + (page.Length == 0 ? string.Empty : "&pageToken=" + Q(page)));
                foreach (IJsonValue v in GoogleApi.A(root, "items")) if (v.ValueType == JsonValueType.Object) all.Add(Read(v.GetObject(), list));
                page = GoogleApi.S(root, "nextPageToken");
            }
            while (page.Length > 0 && all.Count < 1000);
            return Order(all);
        }

        private static Tarefa Read(JsonObject o, string list)
        {
            DateTime d; string due = GoogleApi.S(o, "due");
            return new Tarefa
            {
                Id = GoogleApi.S(o, "id"), List = list, Etag = GoogleApi.S(o, "etag"), Title = GoogleApi.S(o, "title"), Notes = GoogleApi.S(o, "notes"), Parent = GoogleApi.S(o, "parent"), Position = GoogleApi.S(o, "position"), Done = GoogleApi.S(o, "status") == "completed",
                Day = due.Length >= 10 && DateTime.TryParseExact(due.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null
            };
        }

        // as in Google's own: each with what is under it, the done ones at the end
        private static List<Tarefa> Order(List<Tarefa> all)
        {
            HashSet<string> ids = new HashSet<string>(all.Select(t => t.Id));
            foreach (Tarefa t in all) if (t.Parent.Length > 0 && !ids.Contains(t.Parent)) t.Parent = string.Empty;   // the one above is done and not shown
            List<Tarefa> rows = new List<Tarefa>();
            foreach (Tarefa t in all.Where(x => x.Parent.Length == 0).OrderBy(x => x.Done).ThenBy(x => x.Position, StringComparer.Ordinal))
            {
                rows.Add(t);
                rows.AddRange(all.Where(x => x.Parent == t.Id).OrderBy(x => x.Done).ThenBy(x => x.Position, StringComparer.Ordinal));
            }
            return rows;
        }

        private static JsonObject Body(string title, string notes, DateTime? day)
        {
            JsonObject o = new JsonObject();
            o["title"] = GoogleApi.V(title);
            o["notes"] = GoogleApi.V(notes);
            o["due"] = day.HasValue ? GoogleApi.V(day.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00.000Z") : JsonValue.CreateNullValue();
            return o;
        }

        private static string At(Tarefa t) { return Root + "lists/" + Q(t.List) + "/tasks/" + Q(t.Id); }
        internal static Task AddAsync(string list, string title, string notes, DateTime? day) { return GoogleApi.PostAsync(Root + "lists/" + Q(list) + "/tasks", Body(title, notes, day)); }
        internal static Task ChangeAsync(Tarefa t, string title, string notes, DateTime? day) 
        {
            // only what was changed: the rest may have been changed there
            JsonObject all = Body(title, notes, day), o = new JsonObject();
            if (title != t.Title) o["title"] = all["title"];
            if (notes != (t.Notes ?? string.Empty).Trim()) o["notes"] = all["notes"];
            if (day != t.Day) o["due"] = all["due"];
            return o.Count == 0 ? Task.FromResult(o) : GoogleApi.PatchAsync(At(t), o, t.Etag);
        }

        internal static async Task TickAsync(Tarefa t, bool done)
        {
            JsonObject o = new JsonObject();
            o["status"] = GoogleApi.V(done ? "completed" : "needsAction");
            if (!done) o["completed"] = JsonValue.CreateNullValue();
            string now = GoogleApi.S(await GoogleApi.PatchAsync(At(t), o, null), "etag");   // done is done, whatever else changed
            if (now.Length > 0) t.Etag = now;
        }

        internal static async Task RemoveAsync(Tarefa t) { try { await GoogleApi.DeleteAsync(At(t), null); } catch (JaNaoHa) { } }

        // ---- the last seen ----

        internal static async Task KeepAsync(string person, List<ListaT> lists, string list, List<Tarefa> tasks)
        {
            JsonObject root = new JsonObject();
            root["person"] = GoogleApi.V(person); root["list"] = GoogleApi.V(list);
            JsonArray ls = new JsonArray(), ts = new JsonArray();
            foreach (ListaT l in lists) { JsonObject o = new JsonObject(); o["id"] = GoogleApi.V(l.Id); o["title"] = GoogleApi.V(l.Name); ls.Add(o); }
            foreach (Tarefa t in tasks)
            {
                JsonObject o = Body(t.Title, t.Notes, t.Day);
                o["id"] = GoogleApi.V(t.Id); o["etag"] = GoogleApi.V(t.Etag); o["parent"] = GoogleApi.V(t.Parent); o["position"] = GoogleApi.V(t.Position); o["status"] = GoogleApi.V(t.Done ? "completed" : "needsAction");
                ts.Add(o);
            }
            root["lists"] = ls; root["tasks"] = ts;
            StorageFile f = await ApplicationData.Current.LocalFolder.CreateFileAsync(FileName + ".novo", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(f, root.Stringify());
            await f.RenameAsync(FileName, NameCollisionOption.ReplaceExisting);
        }

        /// <summary>The lists, the one that was open and its tasks; null when there is nothing, or it is of another person.</summary>
        internal static async Task<Tuple<List<ListaT>, string, List<Tarefa>>> KeptAsync(string person)
        {
            try
            {
                StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(FileName) as StorageFile;
                JsonObject root;
                if (f == null || !JsonObject.TryParse(await FileIO.ReadTextAsync(f), out root)) return null;
                if (GoogleApi.S(root, "person") != person) { await f.DeleteAsync(); return null; }
                string list = GoogleApi.S(root, "list");
                return Tuple.Create(GoogleApi.A(root, "lists").Select(v => new ListaT { Id = GoogleApi.S(v.GetObject(), "id"), Name = GoogleApi.S(v.GetObject(), "title") }).ToList(), list, Order(GoogleApi.A(root, "tasks").Select(v => Read(v.GetObject(), list)).ToList()));
            }
            catch (Exception) { return null; }
        }
    }
}

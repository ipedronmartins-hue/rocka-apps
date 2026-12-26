using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace Notas
{
    /// <summary>A note; with a time it is also a reminder. Times are kept as Unix seconds (UTC) and shown in local time.</summary>
    public sealed class Nota
    {
        public string Id = string.Empty;
        public string Text = string.Empty;
        public long Created;
        public long Updated;
        public long When;          // 0: no reminder
        public int Repeat;         // Rocka.Quando.Never, Daily, Weekly
        public bool Done;
        public string Photo = string.Empty;   // a file in LocalFolder\fotos, or empty

        public bool IsReminder { get { return When > 0; } }
        public DateTime WhenLocal { get { return DateTimeOffset.FromUnixTimeSeconds(When).LocalDateTime; } }

        public static long Unix(DateTime local) { return new DateTimeOffset(local).ToUnixTimeSeconds(); }
        public static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }

        internal Nota Copy() { return (Nota)MemberwiseClone(); }

        internal JsonObject ToJson()
        {
            JsonObject o = new JsonObject();
            o["id"] = JsonValue.CreateStringValue(Id);
            o["text"] = JsonValue.CreateStringValue(Text ?? string.Empty);
            o["created"] = JsonValue.CreateNumberValue(Created);
            o["updated"] = JsonValue.CreateNumberValue(Updated);
            o["when"] = JsonValue.CreateNumberValue(When);
            o["repeat"] = JsonValue.CreateNumberValue(Repeat);
            o["done"] = JsonValue.CreateBooleanValue(Done);
            if (!string.IsNullOrEmpty(Photo)) o["photo"] = JsonValue.CreateStringValue(Photo);
            return o;
        }

        internal static Nota FromJson(JsonObject o)
        {
            return new Nota
            {
                Id = o.GetNamedString("id", string.Empty),
                Text = o.GetNamedString("text", string.Empty),
                Created = (long)o.GetNamedNumber("created", 0),
                Updated = (long)o.GetNamedNumber("updated", 0),
                When = (long)o.GetNamedNumber("when", 0),
                Repeat = (int)o.GetNamedNumber("repeat", 0),
                Done = o.GetNamedBoolean("done", false),
                Photo = o.GetNamedString("photo", string.Empty),
            };
        }
    }

    /// <summary>
    /// Every note, in one file of the app (notas.json), written whole to a .tmp and put in place, so a crash never leaves half of it.
    /// One store for the page and for the app service (the Cortana saves reminders while the app is closed): both run in the same process,
    /// and a lock keeps them from writing at once. After each change: the reminders are scheduled again, the summary for the Cortana and
    /// the lock screen is written, and the tile shows what comes next.
    /// </summary>
    public static class Store
    {
        public const int Version = 1;
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static List<Nota> _all;

        /// <summary>Something changed (also from the app service): the page reads the list again.</summary>
        public static event EventHandler Changed;

        public static async Task<List<Nota>> AllAsync()
        {
            await Gate.WaitAsync();
            try { await LoadAsync(); return _all.Select(n => n.Copy()).ToList(); }   // copies: a change that could not be kept must not show in the page's list
            finally { Gate.Release(); }
        }

        private static async Task LoadAsync()
        {
            if (_all != null) return;
            // A file that could not be read is not an empty list: the error goes up and nothing is written over the notes that are there.
            // One whose text is damaged, whole or in part, is first kept aside with a name of its own.
            StorageFolder local = ApplicationData.Current.LocalFolder;
            List<Nota> read = new List<Nota>();
            StorageFile f = (await local.TryGetItemAsync("notas.json") ?? await local.TryGetItemAsync("notas.tmp")) as StorageFile;
            if (f != null)
            {
                string text = null;
                try { text = await FileIO.ReadTextAsync(f); }
                catch (Exception) { }
                if (text == null) { await Task.Delay(300); text = await FileIO.ReadTextAsync(f); }   // once more: something else may have had it open
                JsonObject root;
                bool damaged = !JsonObject.TryParse(text, out root);
                if (!damaged)
                    foreach (IJsonValue v in root.GetNamedArray("notas", new JsonArray()))
                    {
                        try { if (v.ValueType == JsonValueType.Object) read.Add(Nota.FromJson(v.GetObject())); }
                        catch (Exception) { damaged = true; }
                    }
                Rocka.Guarda.Mark("notas.json", damaged && text.Length > 0);   // until the next writing: the backup says it
                if (damaged && text.Length > 0) await Rocka.Guarda.AsideAsync("notas.json", f);
            }
            _all = read;
            // a repeating reminder whose time has passed moves to its next time; a single one stays where it was (late)
            DateTime now = DateTime.Now;
            foreach (Nota n in _all)
                if (n.IsReminder && !n.Done && n.Repeat != Rocka.Quando.Never && n.WhenLocal <= now) n.When = Nota.Unix(Rocka.Quando.Next(n.WhenLocal, n.Repeat, now));
        }

        private static async Task SaveAsync()
        {
            JsonArray a = new JsonArray();
            foreach (Nota n in _all) a.Add(n.ToJson());
            JsonObject root = new JsonObject();
            root["v"] = JsonValue.CreateNumberValue(Version);
            root["notas"] = a;
            try
            {
                StorageFolder local = ApplicationData.Current.LocalFolder;
                StorageFile tmp = await local.CreateFileAsync("notas.tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, root.Stringify());
                await tmp.RenameAsync("notas.json", NameCollisionOption.ReplaceExisting);
                Rocka.Guarda.Mark("notas.json", false);
            }
            catch (Exception)
            {
                _all = null;   // not kept: the list goes back to what the file has, so trying again does not leave the note twice
                throw;
            }
        }

        /// <summary>Adds a note, or changes the one with this id. Returns the note as kept.</summary>
        public static string Lines(string t) { return (t ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n'); }

        public static async Task<Nota> PutAsync(string id, string text, long when, int repeat, string photo = null)
        {
            text = Lines(text);
            Nota kept;
            await Gate.WaitAsync();
            try
            {
                await LoadAsync();
                kept = string.IsNullOrEmpty(id) ? null : _all.FirstOrDefault(n => n.Id == id);
                long now = Nota.Now;
                if (kept == null)
                {
                    kept = new Nota { Id = NewId(), Created = now };
                    _all.Insert(0, kept);
                }
                kept.Text = (text ?? string.Empty).Trim();
                kept.When = when;
                kept.Repeat = when > 0 ? repeat : Rocka.Quando.Never;
                kept.Done = false;
                kept.Updated = now;
                if (photo != null) kept.Photo = photo;
                await SaveAsync();
            }
            finally { Gate.Release(); }
            await AfterChangeAsync();
            return kept.Copy();
        }

        /// <summary>Done: a reminder that repeats moves to its next time; any other stops reminding and stays as a note, marked done.</summary>
        public static async Task DoneAsync(string id, bool done)
        {
            await ChangeAsync(id, n =>
            {
                if (done && n.IsReminder && n.Repeat != Rocka.Quando.Never) n.When = Nota.Unix(Rocka.Quando.Next(n.WhenLocal, n.Repeat, DateTime.Now.AddMinutes(1)));
                else n.Done = done;
            });
        }

        /// <summary>Later: the reminder moves to a new time (and is no longer done).</summary>
        public static Task MoveAsync(string id, DateTime at)
        {
            return ChangeAsync(id, n => { n.When = Nota.Unix(at); n.Done = false; });
        }

        public static async Task<Nota> RemoveAsync(string id)
        {
            Nota gone;
            await Gate.WaitAsync();
            try
            {
                await LoadAsync();
                gone = _all.FirstOrDefault(n => n.Id == id);
                if (gone == null) return null;
                _all.Remove(gone);
                await SaveAsync();
            }
            finally { Gate.Release(); }
            await AfterChangeAsync();
            return gone;
        }

        /// <summary>Puts back a note just removed (the "desfazer" of the page), in its place by date.</summary>
        public static async Task RestoreAsync(Nota n)
        {
            if (n == null) return;
            await Gate.WaitAsync();
            try
            {
                await LoadAsync();
                if (_all.Any(x => x.Id == n.Id)) return;
                _all.Add(n);
                _all.Sort((a, b) => b.Created.CompareTo(a.Created));
                await SaveAsync();
            }
            finally { Gate.Release(); }
            await AfterChangeAsync();
        }

        // ---- the backup ----

        public static async Task<List<JsonObject>> ToCopyAsync() { return (await AllAsync()).Select(n => n.ToJson()).ToList(); }

        /// <summary>Notes put back or taken back, all in one write; the reminders are scheduled again (one whose time has passed does not ring).</summary>
        public static async Task FromCopyAsync(List<JsonObject> put, List<string> gone)
        {
            await Gate.WaitAsync();
            try
            {
                await LoadAsync();
                List<Nota> come = put.Select(Nota.FromJson).ToList();
                _all.RemoveAll(n => gone.Contains(n.Id) || come.Any(c => c.Id == n.Id));
                _all.AddRange(come);
                _all.Sort((a, b) => b.Created.CompareTo(a.Created));
                await SaveAsync();
            }
            finally { Gate.Release(); }
            await AfterChangeAsync();
        }

        /// <summary>The photo of a note (a file name in LocalFolder\fotos; empty takes it off).</summary>
        public static Task SetPhotoAsync(string id, string photo) { return ChangeAsync(id, n => n.Photo = photo ?? string.Empty); }

        /// <summary>Only the words change (a ticked line of a list): the time and the rest stay.</summary>
        public static Task SetTextAsync(string id, string text) { string t = Lines(text); return ChangeAsync(id, n => n.Text = t); }

        private static async Task ChangeAsync(string id, Action<Nota> change)
        {
            await Gate.WaitAsync();
            try
            {
                await LoadAsync();
                Nota n = _all.FirstOrDefault(x => x.Id == id);
                if (n == null) return;
                change(n);
                n.Updated = Nota.Now;
                await SaveAsync();
            }
            finally { Gate.Release(); }
            await AfterChangeAsync();
        }

        /// <summary>At every start: the reminders scheduled again (the system drops them when the app is updated) and the summary renewed.</summary>
        public static async Task RefreshAsync()
        {
            await Gate.WaitAsync();
            try { await LoadAsync(); }
            finally { Gate.Release(); }
            await AfterChangeAsync(false);
        }

        private static async Task AfterChangeAsync(bool tell = true)
        {
            List<Nota> all;
            await Gate.WaitAsync();
            try { await LoadAsync(); all = _all.ToList(); }
            finally { Gate.Release(); }
            try { Lembretes.Schedule(all); } catch (Exception) { }
            try { await Lembretes.WriteSummaryAsync(all); } catch (Exception) { }
            try { await Lembretes.ShowTileAsync(all); } catch (Exception) { }
            try { await Cartao.ShowAsync(); } catch (Exception) { }
            if (tell) Changed?.Invoke(null, EventArgs.Empty);
        }

        private static string NewId()
        {
            // short: the reminder's toast is found by it (tag of 16 characters at most, with the number of the time)
            return Guid.NewGuid().ToString("N").Substring(0, 10);
        }

        /// <summary>The reminders still to come, soonest first; the late ones first of all.</summary>
        public static IEnumerable<Nota> Upcoming(IEnumerable<Nota> all)
        {
            return all.Where(n => n.IsReminder && !n.Done).OrderBy(n => n.When);
        }

        public static string Ts(long unix) { return unix.ToString(CultureInfo.InvariantCulture); }
    }
}

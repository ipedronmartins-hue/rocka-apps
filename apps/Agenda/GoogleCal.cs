using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Appointments;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI;

namespace Agenda
{
    /// <summary>One of the person's Google calendars, as the page of calendars shows it.</summary>
    public sealed class GCal
    {
        public string Id, Local;
        public string Name { get; set; }
        public Color Colour = Colors.Gray;
        public bool Write, Main;
        public bool Shown { get; set; }
        internal TimeSpan? Reminder;
    }

    /// <summary>What Google has to know of an event to change it, and what the phone has to know to keep it right.</summary>
    internal sealed class GEv
    {
        public string Id, Local, Etag, Sign, Series;
        public bool Edit, Guests, Rich;   // Rich: notes with links or shapes, which plain text would wipe out
    }

    /// <summary>
    /// The person's Google calendars, each in a calendar of its own in the phone's store: the phone's Calendar, the lock screen and the Aura see them too.
    /// Google gives every day of a series by itself, already with its exceptions, so nothing is lost turning rules of one kind into another; a change here
    /// is of one day. Everything from last month to six months ahead is read each time and only what differs is written. What is made or changed here goes to
    /// Google at once and only then to the phone: with no network it is refused and said, never left half way (docs/google-suite-plano.md).
    /// </summary>
    internal static class GoogleCal
    {
        private const string Root = "https://www.googleapis.com/calendar/v3/", FileName = "google.json", Mark = "google|";
        private const int Back = 31, Ahead = 183;
        private static readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1), _load = new SemaphoreSlim(1, 1);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static bool _read;
        private static string _person = string.Empty;
        private static bool _dirty;
        private static List<GCal> _cals = new List<GCal>();
        private static Dictionary<string, Dictionary<string, GEv>> _events = new Dictionary<string, Dictionary<string, GEv>>(StringComparer.Ordinal);   // calendar -> event -> it

        /// <summary>The person asked for their Google calendars here (never by itself: the phone may have them already, from its own accounts).</summary>
        public static bool On
        {
            get { return ApplicationData.Current.LocalSettings.Values["google-cal"] is bool; }
            private set { if (value) ApplicationData.Current.LocalSettings.Values["google-cal"] = true; else ApplicationData.Current.LocalSettings.Values.Remove("google-cal"); }
        }

        public static DateTimeOffset Last { get; private set; } = DateTimeOffset.MinValue;
        public static List<GCal> Calendars { get { return _cals; } }

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        private static string Q(string s) { return Uri.EscapeDataString(s); }

        // ---- what is kept beside the phone's store ----

        private static async Task ReadAsync()
        {
            if (_read) return;
            await _load.WaitAsync();
            try { if (!_read) await ReadCoreAsync(); }
            finally { _load.Release(); }
        }

        private static async Task ReadCoreAsync()
        {
            StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(FileName) as StorageFile;
            JsonObject root = null;
            if (f != null) { string text = await FileIO.ReadTextAsync(f); if (!JsonObject.TryParse(text, out root)) root = null; }
            _cals = new List<GCal>();
            _events = new Dictionary<string, Dictionary<string, GEv>>(StringComparer.Ordinal);
            _dirty = root == null || GoogleApi.B(root, "dirty");   // stopped half way the last time: the store itself is asked what is there
            _person = GoogleApi.S(root, "person");
            foreach (IJsonValue v in GoogleApi.A(root, "cals"))
            {
                JsonObject o = v.GetObject();
                GCal c = new GCal { Id = GoogleApi.S(o, "id"), Local = GoogleApi.S(o, "local"), Name = GoogleApi.S(o, "name"), Colour = Paint(GoogleApi.S(o, "colour")), Write = GoogleApi.B(o, "write"), Main = GoogleApi.B(o, "main"), Shown = GoogleApi.B(o, "shown") };
                double r = GoogleApi.N(o, "rem", -1); if (r >= 0) c.Reminder = TimeSpan.FromMinutes(r);
                _cals.Add(c);
                Dictionary<string, GEv> all = _events[c.Id] = new Dictionary<string, GEv>(StringComparer.Ordinal);
                foreach (IJsonValue w in GoogleApi.A(o, "ev"))
                {
                    JsonObject e = w.GetObject();
                    all[GoogleApi.S(e, "i")] = new GEv { Id = GoogleApi.S(e, "i"), Local = GoogleApi.S(e, "l"), Etag = GoogleApi.S(e, "e"), Sign = GoogleApi.S(e, "s"), Series = GoogleApi.S(e, "r"), Edit = GoogleApi.B(e, "w"), Guests = GoogleApi.B(e, "g"), Rich = GoogleApi.B(e, "h") };
                }
            }
            _read = true;
        }

        private static async Task WriteAsync()
        {
            JsonObject root = new JsonObject();
            root["person"] = GoogleApi.V(_person);
            root["dirty"] = GoogleApi.V(_dirty);
            JsonArray cals = new JsonArray();
            foreach (GCal c in _cals)
            {
                JsonObject o = new JsonObject();
                o["id"] = GoogleApi.V(c.Id); o["local"] = GoogleApi.V(c.Local); o["name"] = GoogleApi.V(c.Name); o["colour"] = GoogleApi.V("#" + c.Colour.R.ToString("x2") + c.Colour.G.ToString("x2") + c.Colour.B.ToString("x2"));
                o["write"] = GoogleApi.V(c.Write); o["main"] = GoogleApi.V(c.Main); o["shown"] = GoogleApi.V(c.Shown);
                if (c.Reminder.HasValue) o["rem"] = JsonValue.CreateNumberValue(c.Reminder.Value.TotalMinutes);
                JsonArray ev = new JsonArray();
                Dictionary<string, GEv> all;
                if (_events.TryGetValue(c.Id, out all)) foreach (GEv g in all.Values)
                {
                    JsonObject e = new JsonObject();
                    e["i"] = GoogleApi.V(g.Id); e["l"] = GoogleApi.V(g.Local); e["e"] = GoogleApi.V(g.Etag); e["s"] = GoogleApi.V(g.Sign);
                    if (!string.IsNullOrEmpty(g.Series)) e["r"] = GoogleApi.V(g.Series);
                    if (g.Edit) e["w"] = GoogleApi.V(true);
                    if (g.Guests) e["g"] = GoogleApi.V(true);
                    if (g.Rich) e["h"] = GoogleApi.V(true);
                    ev.Add(e);
                }
                o["ev"] = ev;
                cals.Add(o);
            }
            root["cals"] = cals;
            // a new file in the place of the old one: closed half way, the old one stays whole
            StorageFile tmp = await ApplicationData.Current.LocalFolder.CreateFileAsync(FileName + ".novo", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(tmp, root.Stringify());
            await tmp.RenameAsync(FileName, NameCollisionOption.ReplaceExisting);
        }

        private static async Task HalfAsync() { if (_dirty) return; _dirty = true; await WriteAsync(); }

        // ---- on and off ----

        /// <summary>The phone's own accounts bring this Google calendar already: here it would be all twice.</summary>
        public static async Task<bool> TwiceAsync()
        {
#if DEBUG
            return await Task.FromResult(false);
#else
            await Rocka.ContaGoogle.ReadAsync();
            string mail = Rocka.ContaGoogle.Email;
            foreach (AppointmentCalendar c in await Cal.OfThePhoneAsync())
                foreach (string s in new[] { c.DisplayName ?? string.Empty, c.SourceDisplayName ?? string.Empty })
                    if (s.IndexOf("gmail", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("google", StringComparison.OrdinalIgnoreCase) >= 0 || (mail.Length > 0 && s.IndexOf(mail, StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            return false;
#endif
        }

        public static void Connect() { On = true; }

        /// <summary>Everything that came from Google leaves the phone. Nothing changes at Google.</summary>
        public static async Task ForgetAsync()
        {
            await _one.WaitAsync();
            try { await ReadAsync(); await ClearAsync(); On = false; Last = DateTimeOffset.MinValue; }
            finally { _one.Release(); }
        }

        private static async Task ClearAsync()
        {
            AppointmentStore store = await Cal.StoreAsync();
            // the app's own first, so its place is written down before anything is taken out
            await Cal.LocalIdAsync();
            foreach (AppointmentCalendar c in await store.FindAppointmentCalendarsAsync(FindAppointmentCalendarsOptions.IncludeHidden)) if (IsGoogle(c)) await c.DeleteAsync();
            _cals = new List<GCal>();
            _events = new Dictionary<string, Dictionary<string, GEv>>(StringComparer.Ordinal);
            _person = string.Empty;
            _dirty = false;
            await WriteAsync();
        }

        internal static bool IsGoogle(AppointmentCalendar c) { return (c.RemoteId ?? string.Empty).StartsWith(Mark, StringComparison.Ordinal); }

        // ---- reading ----

        /// <summary>Brings what is at Google. Returns what went wrong with one of the calendars, or null; throws when nothing could be read.</summary>
        public static async Task<string> SyncAsync()
        {
            if (!On) return null;
            await _one.WaitAsync();
            try
            {
                await ReadAsync();
                await Rocka.ContaGoogle.ReadAsync();
                if (!Rocka.ContaGoogle.Can(Rocka.ContaGoogle.Calendar)) throw new InvalidOperationException(T("Falta entrar na conta Google.", "You are not signed in to Google."));
                string person = Rocka.ContaGoogle.Person;
                if (_person.Length > 0 && person != _person) await ClearAsync();   // somebody else's: nothing waits to be sent, so nothing is lost
                List<GCal> now = await ListAsync();
                DateTimeOffset from = new DateTimeOffset(DateTime.Today.AddDays(-Back)), to = new DateTimeOffset(DateTime.Today.AddDays(Ahead));
                string wrong = null;
                Dictionary<string, List<JsonObject>> brought = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
                foreach (GCal c in now.Where(x => x.Shown))
                    try { brought[c.Id] = await EventsAsync(c, from, to); }
                    catch (Exception ex) when (ex is JaNaoHa || ex is InvalidOperationException) { wrong = c.Name + ": " + ex.Message; }
                // the network part is over: the account could have changed in another app meanwhile
                await Rocka.ContaGoogle.ReadAsync();
                if (Rocka.ContaGoogle.Person != person) return T("A conta Google mudou a meio. Atualiza outra vez.", "The Google account changed halfway. Refresh again.");

                AppointmentStore store = await Cal.StoreAsync();
                await Cal.LocalIdAsync();
                Dictionary<string, AppointmentCalendar> there = new Dictionary<string, AppointmentCalendar>(StringComparer.Ordinal);
                foreach (AppointmentCalendar c in await store.FindAppointmentCalendarsAsync(FindAppointmentCalendarsOptions.IncludeHidden)) if (IsGoogle(c)) there[c.RemoteId.Substring(Mark.Length)] = c;
                bool again = _dirty;   // the last one stopped half way
                _person = person;
                foreach (var gone in there.Where(x => !now.Any(c => c.Id == x.Key && c.Shown)).ToList()) { await HalfAsync(); await gone.Value.DeleteAsync(); there.Remove(gone.Key); _events.Remove(gone.Key); }
                foreach (GCal c in now)
                {
                    if (!c.Shown) { c.Local = string.Empty; continue; }
                    AppointmentCalendar place;
                    if (!there.TryGetValue(c.Id, out place))
                    {
                        await HalfAsync();
                        _events.Remove(c.Id);
                        place = await store.CreateAppointmentCalendarAsync(c.Name);
                        place.RemoteId = Mark + c.Id;
                        place.DisplayColor = c.Colour;
                        place.OtherAppReadAccess = AppointmentCalendarOtherAppReadAccess.Full;
                        place.OtherAppWriteAccess = AppointmentCalendarOtherAppWriteAccess.None;
                        await place.SaveAsync();
                    }
                    else if (place.DisplayName != c.Name || !place.DisplayColor.Equals(c.Colour)) { place.DisplayName = c.Name; place.DisplayColor = c.Colour; await place.SaveAsync(); }
                    c.Local = place.LocalId;
                    if (again || !_events.ContainsKey(c.Id)) _events[c.Id] = await FromStoreAsync(place);
                }
                // written down before the events: a file from before would not know the new calendars
                _cals = now;
                foreach (GCal c in now.Where(x => x.Shown))
                {
                    List<JsonObject> all;
                    if (!brought.TryGetValue(c.Id, out all)) continue;   // it could not be read: what is here stays
                    AppointmentCalendar place = there.ContainsKey(c.Id) ? there[c.Id] : await store.GetAppointmentCalendarAsync(c.Local);
                    Dictionary<string, GEv> have = _events[c.Id];
                    HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (JsonObject o in all)
                    {
                        string id = GoogleApi.S(o, "id");
                        Appointment a; GEv g = Understand(o, c, out a);
                        if (g == null) continue;
                        seen.Add(id);
                        GEv old; have.TryGetValue(id, out old);
                        if (old != null && old.Sign == g.Sign) { old.Etag = g.Etag; old.Edit = g.Edit; old.Guests = g.Guests; old.Series = g.Series; old.Rich = g.Rich; continue; }
                        await HalfAsync();
                        // one the phone refuses does not keep the others from coming
                        try { await PutAsync(place, have, g, a, old); }
                        catch (Exception ex) { wrong = a.Subject + ": " + Rocka.Falhas.Say(ex); }
                    }
                    foreach (GEv g in have.Values.Where(x => !seen.Contains(x.Id)).ToList())
                    {
                        await HalfAsync();
                        try { await place.DeleteAppointmentAsync(g.Local); } catch (Exception) { if (await place.GetAppointmentAsync(g.Local) != null) throw; }
                        have.Remove(g.Id);
                    }
                }
                _dirty = false;
                await WriteAsync();
                Last = DateTimeOffset.UtcNow;
                return wrong;
            }
            finally { _one.Release(); }
        }

        private static async Task PutAsync(AppointmentCalendar place, Dictionary<string, GEv> have, GEv g, Appointment a, GEv old)
        {
            Appointment to = old == null ? null : await place.GetAppointmentAsync(old.Local);
            if (to == null) to = a;
            else { to.Subject = a.Subject; to.Location = a.Location; to.Details = a.Details; to.StartTime = a.StartTime; to.Duration = a.Duration; to.AllDay = a.AllDay; to.Reminder = a.Reminder; to.BusyStatus = a.BusyStatus; }
            to.RoamingId = Tag(g.Id);
            await place.SaveAppointmentAsync(to);
            g.Local = to.LocalId;
            have[g.Id] = g;
        }

        // the store takes 255 letters there; Google's names for events brought from elsewhere can be longer
        private static string Tag(string id)
        {
            string s = "g|" + id;
            if (s.Length <= 250) return s;
            using (var sha = System.Security.Cryptography.SHA256.Create()) return "g#" + BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(id))).Replace("-", string.Empty);
        }

        // after a stop half way: what is in the store, each to be written again, and none twice
        private static async Task<Dictionary<string, GEv>> FromStoreAsync(AppointmentCalendar place)
        {
            Dictionary<string, GEv> all = new Dictionary<string, GEv>(StringComparer.Ordinal);
            foreach (Appointment found in await place.FindUnexpandedAppointmentsAsync(new FindAppointmentsOptions { MaxCount = 100000 }))
            {
                Appointment a = await place.GetAppointmentAsync(found.LocalId);   // the list does not say our name for it
                if (a == null) continue;
                string tag = a.RoamingId ?? string.Empty, id = tag.StartsWith("g|", StringComparison.Ordinal) ? tag.Substring(2) : tag.Length > 0 ? tag : "?" + a.LocalId;
                if (all.ContainsKey(id)) { await place.DeleteAppointmentAsync(a.LocalId); continue; }
                all[id] = new GEv { Id = id, Local = a.LocalId, Etag = string.Empty, Sign = string.Empty, Series = string.Empty };
            }
            return all;
        }

        private static async Task<List<GCal>> ListAsync()
        {
            List<GCal> all = new List<GCal>();
            string page = string.Empty;
            do
            {
                JsonObject root = await GoogleApi.GetAsync(Root + "users/me/calendarList?maxResults=250&fields=" + Q("nextPageToken,items(id,summary,summaryOverride,backgroundColor,accessRole,primary,selected,defaultReminders)") + (page.Length == 0 ? string.Empty : "&pageToken=" + Q(page)));
                foreach (IJsonValue v in GoogleApi.A(root, "items"))
                {
                    JsonObject o = v.GetObject();
                    string role = GoogleApi.S(o, "accessRole"), id = GoogleApi.S(o, "id"), name = GoogleApi.S(o, "summaryOverride");
                    if (id.Length == 0 || role == "freeBusyReader") continue;   // only "busy", without what
                    if (name.Length == 0) name = GoogleApi.S(o, "summary");
                    GCal old = _cals.FirstOrDefault(c => c.Id == id);
                    all.Add(new GCal { Id = id, Name = name.Length == 0 ? id : name, Colour = Paint(GoogleApi.S(o, "backgroundColor")), Write = role == "owner" || role == "writer", Main = GoogleApi.B(o, "primary"),
                        Shown = old != null ? old.Shown : GoogleApi.B(o, "primary") || GoogleApi.B(o, "selected"), Reminder = Popup(GoogleApi.A(o, "defaultReminders")) });
                }
                page = GoogleApi.S(root, "nextPageToken");
            }
            while (page.Length > 0);
            return all.OrderBy(c => c.Main ? 0 : c.Write ? 1 : 2).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>One calendar on or off here; Google keeps it as it is. Seen at the next refresh.</summary>
        public static async Task ShowAsync(string id, bool shown)
        {
            await _one.WaitAsync();
            try { await ReadAsync(); GCal c = _cals.FirstOrDefault(x => x.Id == id); if (c == null || c.Shown == shown) return; c.Shown = shown; await WriteAsync(); }
            finally { _one.Release(); }
        }

        /// <summary>The calendars as they were at the last refresh.</summary>
        public static async Task<List<GCal>> KnownAsync()
        {
#if DEBUG
            if (Rocka.Ui.Retratos.On) return await Task.FromResult(new List<GCal> { new GCal { Id = "a", Name = "Home", Write = true, Main = true, Shown = true, Colour = Colors.SeaGreen }, new GCal { Id = "b", Name = "Work", Write = true, Shown = true, Colour = Colors.SteelBlue }, new GCal { Id = "c", Name = "Holidays", Colour = Colors.Goldenrod } });
#endif
            await ReadAsync();
            return On ? _cals.ToList() : new List<GCal>();
        }

        private const string Fields = "id,etag,status,summary,description,location,start,end,reminders,recurringEventId,organizer/self,guestsCanModify,attendees(self,responseStatus),attendeesOmitted,eventType,locked,transparency";

        private static async Task<List<JsonObject>> EventsAsync(GCal c, DateTimeOffset from, DateTimeOffset to)
        {
            List<JsonObject> all = new List<JsonObject>();
            string page = string.Empty;
            do
            {
                JsonObject root = await GoogleApi.GetAsync(Root + "calendars/" + Q(c.Id) + "/events?singleEvents=true&maxResults=2500&maxAttendees=1&timeMin=" + Q(from.ToString("yyyy-MM-ddTHH:mm:sszzz", Inv)) + "&timeMax=" + Q(to.ToString("yyyy-MM-ddTHH:mm:sszzz", Inv))
                    + "&fields=" + Q("nextPageToken,items(" + Fields + ")") + (page.Length == 0 ? string.Empty : "&pageToken=" + Q(page)));
                foreach (IJsonValue v in GoogleApi.A(root, "items")) if (v.ValueType == JsonValueType.Object) all.Add(v.GetObject());
                page = GoogleApi.S(root, "nextPageToken");
            }
            while (page.Length > 0);
            return all;
        }

        // Google's words for an event into the phone's; null for what is not to be shown
        private static GEv Understand(JsonObject o, GCal c, out Appointment a)
        {
            a = null;
            string id = GoogleApi.S(o, "id"), kind = GoogleApi.S(o, "eventType");
            JsonObject start = GoogleApi.O(o, "start"), end = GoogleApi.O(o, "end");
            if (id.Length == 0 || start == null || GoogleApi.S(o, "status") == "cancelled" || kind == "workingLocation") return null;
            foreach (IJsonValue v in GoogleApi.A(o, "attendees")) if (v.ValueType == JsonValueType.Object && GoogleApi.B(v.GetObject(), "self") && GoogleApi.S(v.GetObject(), "responseStatus") == "declined") return null;
            DateTimeOffset from, till; bool day = GoogleApi.S(start, "date").Length > 0;
            if (!When(start, out from)) return null;
            if (end == null || !When(end, out till) || till < from) till = day ? new DateTimeOffset(from.LocalDateTime.Date.AddDays(1)) : from;
            TimeSpan length = day ? TimeSpan.FromDays(Math.Max(1, Math.Round((till.LocalDateTime.Date - from.LocalDateTime.Date).TotalDays))) : till - from;
            JsonObject rem = GoogleApi.O(o, "reminders");
            TimeSpan? warn = rem == null || GoogleApi.B(rem, "useDefault") ? (day ? null : c.Reminder) : Popup(GoogleApi.A(rem, "overrides"));
            string title = GoogleApi.S(o, "summary").Trim(), place = GoogleApi.S(o, "location").Trim(), notes = Plain(GoogleApi.S(o, "description"));
            bool free = GoogleApi.S(o, "transparency") == "transparent", mine = GoogleApi.B(GoogleApi.O(o, "organizer"), "self");
            GEv g = new GEv
            {
                Id = id, Rich = Page(GoogleApi.S(o, "description")), Etag = GoogleApi.S(o, "etag"), Series = GoogleApi.S(o, "recurringEventId"),
                Guests = GoogleApi.B(o, "attendeesOmitted") || GoogleApi.A(o, "attendees").Count > 1,
                Edit = c.Write && !GoogleApi.B(o, "locked") && (kind.Length == 0 || kind == "default") && (mine || GoogleApi.B(o, "guestsCanModify") || GoogleApi.O(o, "organizer") == null)
            };
            g.Sign = Sign(title, place, notes, from.ToUnixTimeSeconds().ToString(Inv), length.TotalMinutes.ToString(Inv), day ? "d" : "h", warn.HasValue ? warn.Value.TotalMinutes.ToString(Inv) : string.Empty, free ? "f" : "b");
            a = new Appointment
            {
                Subject = Cut(title.Length == 0 ? Rocka.Lang.L("(sem título)") : title, 255), Location = Cut(place, 32768), Details = Cut(notes, 100000), StartTime = from, Duration = length, AllDay = day,
                Reminder = warn.HasValue && from - warn.Value > DateTimeOffset.Now ? warn : null,   // one that is past would ring now, all at once
                BusyStatus = free ? AppointmentBusyStatus.Free : AppointmentBusyStatus.Busy
            };
            return g;
        }

        private static bool When(JsonObject o, out DateTimeOffset at)
        {
            string day = GoogleApi.S(o, "date"), time = GoogleApi.S(o, "dateTime");
            DateTime d;
            if (day.Length > 0 && DateTime.TryParseExact(day, "yyyy-MM-dd", Inv, DateTimeStyles.None, out d)) { at = new DateTimeOffset(d); return true; }
            if (DateTimeOffset.TryParse(time, Inv, DateTimeStyles.RoundtripKind, out at)) { at = at.ToLocalTime(); return true; }
            return false;
        }

        private static TimeSpan? Popup(JsonArray all)
        {
            TimeSpan? best = null;
            foreach (IJsonValue v in all)
            {
                if (v.ValueType != JsonValueType.Object || GoogleApi.S(v.GetObject(), "method") != "popup") continue;
                TimeSpan t = TimeSpan.FromMinutes(Math.Max(0, GoogleApi.N(v.GetObject(), "minutes", 0)));
                if (!best.HasValue || t < best.Value) best = t;   // the phone keeps one: the last to ring
            }
            return best;
        }

        // notes written on Google's site are a page
        private static bool Page(string s) { return s.IndexOf('<') >= 0 && Regex.IsMatch(s, "</?(a|b|i|u|p|br|ul|ol|li|div|span|html-blob)\\b", RegexOptions.IgnoreCase); }

        private static string Plain(string s)
        {
            if (Page(s))
                s = Regex.Replace(Regex.Replace(s, "<br\\s*/?>|</(p|li|div)>", "\n", RegexOptions.IgnoreCase), "<[^>]*>", string.Empty);
            else if (s.IndexOf('&') < 0) return s.Trim();
            return System.Net.WebUtility.HtmlDecode(s).Trim();
        }

        private static string Cut(string s, int most) { return s.Length <= most ? s : s.Substring(0, most); }

        private static string Sign(params string[] all)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\u0001", all))), 0, 12);
        }

        private static Color Paint(string hex)
        {
            uint n;
            return hex.Length == 7 && uint.TryParse(hex.Substring(1), NumberStyles.HexNumber, Inv, out n) ? Color.FromArgb(255, (byte)(n >> 16), (byte)(n >> 8), (byte)n) : Colors.Gray;
        }

        // ---- one event, for the page ----

        /// <summary>Marks the events of the list that are Google's.</summary>
        internal static async Task MarkAsync(IEnumerable<Ev> list)
        {
            if (!On) return;
            // not kept waiting by a refresh under way: all of this runs on the page's thread, one piece at a time
            await ReadAsync();
            foreach (GCal c in _cals)
            {
                Dictionary<string, GEv> all;
                if (string.IsNullOrEmpty(c.Local) || !_events.TryGetValue(c.Id, out all)) continue;
                Dictionary<string, GEv> local = null;
                foreach (Ev e in list)
                {
                    if (e.CalendarId != c.Local) continue;
                    if (local == null) { local = new Dictionary<string, GEv>(StringComparer.Ordinal); foreach (GEv g in all.Values) local[g.Local] = g; }
                    GEv it;
                    if (local.TryGetValue(e.Id, out it)) { e.GoogleCalendar = c.Id; e.Google = it; e.GoogleWrite = c.Write; e.Repeats = !string.IsNullOrEmpty(it.Series); }
                }
            }
        }

        /// <summary>A name for a new event, ours: asked again after an answer that got lost, Google says it is there already instead of making another.</summary>
        internal static string NewId() { return "lumia" + Guid.NewGuid().ToString("N"); }   // letters a-v and digits only

        internal static async Task CreateAsync(string calendar, string id, Appointment a)
        {
            JsonObject body = Times(a);
            body["summary"] = GoogleApi.V(a.Subject);
            body["location"] = GoogleApi.V(a.Location);
            body["description"] = GoogleApi.V(Lines(a.Details));
            body["reminders"] = Reminders(a.Reminder);
            if (a.Recurrence != null)
            {
                string rule = a.Recurrence.Unit == AppointmentRecurrenceUnit.Daily ? "DAILY" : a.Recurrence.Unit == AppointmentRecurrenceUnit.Weekly ? "WEEKLY" : a.Recurrence.Unit == AppointmentRecurrenceUnit.Monthly ? "MONTHLY" : "YEARLY";
                body["recurrence"] = new JsonArray { GoogleApi.V("RRULE:FREQ=" + rule) };
            }
            string at = Root + "calendars/" + Q(calendar) + "/events";
            body["id"] = GoogleApi.V(id);
            try { await GoogleApi.PostAsync(at, body); }
            catch (JaLaEsta) { body.Remove("id"); await GoogleApi.PatchAsync(at + "/" + id, body, null); }   // the first try arrived; what was written since goes over it
        }

        /// <summary>Only what the person changed goes: what this page cannot show (guests, colours, the notes' links) stays as it is at Google.</summary>
        internal static async Task ChangeAsync(Ev e, Appointment was, Appointment a)
        {
            JsonObject body = new JsonObject();
            if (a.Subject != One(was.Subject)) body["summary"] = GoogleApi.V(a.Subject);
            if (a.Location != One(was.Location)) body["location"] = GoogleApi.V(a.Location);
            if (!e.Google.Rich && Lines(a.Details) != Lines(was.Details)) body["description"] = GoogleApi.V(Lines(a.Details));
            if (a.StartTime != was.StartTime || a.Duration != was.Duration || a.AllDay != was.AllDay) foreach (var p in Times(a)) body[p.Key] = p.Value;
            if (a.Reminder != was.Reminder) body["reminders"] = Reminders(a.Reminder);
            if (body.Count == 0) return;
            await GoogleApi.PatchAsync(Root + "calendars/" + Q(e.GoogleCalendar) + "/events/" + Q(e.Google.Id), body, e.Google.Etag);
        }

        private static string Lines(string s) { return (s ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim(); }

        // what a box of one line keeps of it: a place of several lines is not changed by being shown there
        private static string One(string s) { s = Lines(s); int i = s.IndexOf('\n'); return (i < 0 ? s : s.Substring(0, i)).Trim(); }

        /// <summary>Whether an event of that day is among those brought to the phone.</summary>
        internal static bool Within(DateTimeOffset day) { return day >= DateTime.Today.AddDays(-Back) && day < DateTime.Today.AddDays(Ahead); }

        internal static async Task DeleteAsync(Ev e, bool series)
        {
            string id = series && !string.IsNullOrEmpty(e.Google.Series) ? e.Google.Series : e.Google.Id;
            try { await GoogleApi.DeleteAsync(Root + "calendars/" + Q(e.GoogleCalendar) + "/events/" + Q(id), series ? null : e.Google.Etag); }
            catch (JaNaoHa) { }   // gone already, there or in a first try
        }

        private static JsonObject Reminders(TimeSpan? r)
        {
            JsonObject o = new JsonObject();
            o["useDefault"] = GoogleApi.V(false);
            JsonArray all = new JsonArray();
            if (r.HasValue) { JsonObject one = new JsonObject(); one["method"] = GoogleApi.V("popup"); one["minutes"] = JsonValue.CreateNumberValue(Math.Min(40320, Math.Round(r.Value.TotalMinutes))); all.Add(one); }
            o["overrides"] = all;
            return o;
        }

        // the kind that is not used is said to be empty: an event may be turning from hours to whole days
        private static JsonObject Times(Appointment a)
        {
            JsonObject start = new JsonObject(), end = new JsonObject(), both = new JsonObject();
            if (a.AllDay)
            {
                DateTime d = a.StartTime.LocalDateTime.Date;
                start["date"] = GoogleApi.V(d.ToString("yyyy-MM-dd", Inv)); end["date"] = GoogleApi.V(d.AddDays(Math.Max(1, Math.Round(a.Duration.TotalDays))).ToString("yyyy-MM-dd", Inv));
                foreach (JsonObject o in new[] { start, end }) { o["dateTime"] = JsonValue.CreateNullValue(); o["timeZone"] = JsonValue.CreateNullValue(); }
            }
            else
            {
                string zone = new Windows.Globalization.Calendar().GetTimeZone();   // "Europe/Lisbon": a series follows its clock
                start["dateTime"] = GoogleApi.V(a.StartTime.ToString("yyyy-MM-ddTHH:mm:sszzz", Inv)); end["dateTime"] = GoogleApi.V((a.StartTime + a.Duration).ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz", Inv));
                foreach (JsonObject o in new[] { start, end }) { o["date"] = JsonValue.CreateNullValue(); o["timeZone"] = GoogleApi.V(zone); }
            }
            both["start"] = start; both["end"] = end;
            return both;
        }
    }
}

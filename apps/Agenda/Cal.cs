using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Appointments;
using Windows.Data.Json;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace Agenda
{
    /// <summary>One event of one day as the lists show it (a header row when Day is set).</summary>
    public sealed class Ev
    {
        public string Id, CalendarId, RoamingId;
        public bool Mine, AllDay;
        public DateTimeOffset Start;
        public TimeSpan Duration;
        public string Title { get; set; }
        public string Place { get; set; }
        public string Notes;
        public string CalName;
        public Color CalColor = Colors.Gray;
        public TimeSpan? Reminder;
        public bool Repeats;
        public DateTimeOffset Instance;   // the start of this occurrence, for a series

        // one of a Google calendar this app brings (GoogleCal.cs)
        internal GEv Google;
        internal string GoogleCalendar;
        internal bool GoogleWrite;

        // a day's header in the list
        public string DayTitle { get; set; }
        public bool IsDay { get { return DayTitle != null; } }

        public Visibility DayVisibility { get { return IsDay ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility EvVisibility { get { return IsDay ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility PlaceVisibility { get { return string.IsNullOrWhiteSpace(Place) ? Visibility.Collapsed : Visibility.Visible; } }
        public Brush Stripe { get { return new SolidColorBrush(CalColor); } }
        public string When
        {
            get
            {
                if (AllDay) return Rocka.Lang.L("todo o dia");
                DateTime s = Start.LocalDateTime, e = (Start + Duration).LocalDateTime;
                return s.ToString("HH:mm") + (Duration.TotalMinutes > 0 ? " – " + e.ToString("HH:mm") : string.Empty);
            }
        }
        public DateTime Day { get { return Start.LocalDateTime.Date; } }
        public DateTime End { get { return (Start + Duration).LocalDateTime; } }
    }

    /// <summary>
    /// The phone's calendar: every calendar read (the accounts the phone syncs), and the app's own "Agenda" calendar to write in.
    /// Events in other accounts are made with the system's own screen, which lets the owner choose the account.
    /// </summary>
    internal static class Cal
    {
        private static AppointmentStore _all, _own;
        private static AppointmentCalendar _mine;
        private static Dictionary<string, AppointmentCalendar> _calendars = new Dictionary<string, AppointmentCalendar>();

        // asked twice at once (the page and a file that opens it): the same answer for both, only when both calendars are there
        private static Task<bool> _opening;
        public static Task<bool> OpenAsync()
        {
            if (_opening == null || _opening.IsFaulted || (_opening.IsCompleted && (_all == null || _own == null))) _opening = OpenCoreAsync();
            return _opening;
        }

        private static async Task<bool> OpenCoreAsync()
        {
#if DEBUG
            await System.Threading.Tasks.Task.CompletedTask;
            if (_all == null) return true;   // on the PC: only the invented events, no calendar is opened
#endif
            if (_all != null) return true;
            try
            {
                _all = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AllCalendarsReadOnly);
                _own = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AppCalendarsReadWrite);
            }
            catch (Exception) { _all = null; return false; }
            return _all != null;
        }

        private static Task<AppointmentCalendar> _mineTask;
        private static Task<AppointmentCalendar> MineAsync()
        {
            if (_mineTask == null || _mineTask.IsFaulted) _mineTask = MineCoreAsync();
            return _mineTask;
        }

        private static async Task<AppointmentCalendar> MineCoreAsync()
        {
            if (_mine != null) return _mine;
            // the backup asks with the app closed: nobody opened the calendar before
            if (_own == null && (!await OpenAsync() || _own == null)) throw new InvalidOperationException(Rocka.Falhas.T("O telemóvel não deu acesso ao calendário.", "The phone gave no access to the calendar."));
            // Google's calendars live beside it (GoogleCal.cs): it is written down which one is "only on this phone", and none of theirs ever takes its place
            var kept = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            List<AppointmentCalendar> list = (await _own.FindAppointmentCalendarsAsync(FindAppointmentCalendarsOptions.IncludeHidden)).Where(c => !GoogleCal.IsGoogle(c)).ToList();
            string known = kept["cal-meu"] as string;
            _mine = list.FirstOrDefault(c => c.LocalId == known) ?? list.FirstOrDefault() ?? await _own.CreateAppointmentCalendarAsync("Agenda");
            kept["cal-meu"] = _mine.LocalId;
            return _mine;
        }

        internal static async Task<string> LocalIdAsync() { return (await MineAsync()).LocalId; }

        internal static async Task<AppointmentStore> StoreAsync()
        {
            if (!await OpenAsync() || _own == null) throw new InvalidOperationException(Rocka.Falhas.T("O telemóvel não deu acesso ao calendário.", "The phone gave no access to the calendar."));
            return _own;
        }

        /// <summary>The calendars the phone's own accounts bring: not this app's.</summary>
        internal static async Task<List<AppointmentCalendar>> OfThePhoneAsync()
        {
            HashSet<string> ours = new HashSet<string>((await (await StoreAsync()).FindAppointmentCalendarsAsync(FindAppointmentCalendarsOptions.IncludeHidden)).Select(c => c.LocalId));
            return (await _all.FindAppointmentCalendarsAsync()).Where(c => !ours.Contains(c.LocalId)).ToList();
        }

        internal static async Task<Appointment> GetAsync(Ev e)
        {
            if (e.Google == null) return await GetMineAsync(e.Id);
            AppointmentCalendar c = await (await StoreAsync()).GetAppointmentCalendarAsync(e.CalendarId);
            return c == null ? null : await c.GetAppointmentAsync(e.Id);
        }

#if DEBUG
        // on the PC: invented events; the owner's own calendar is never read to test or to photograph
        private static List<Ev> Demo(DateTime from, int days)
        {
            var list = new List<Ev>();
            var rows = new[]
            {
                Tuple.Create(0, 9.5, 60, "Team meeting", "Room 2", 0), Tuple.Create(0, 13.0, 60, "Lunch with Marta", "Garden Cafe", 1), Tuple.Create(0, 18.5, 90, "Swimming", "City pool", 2),
                Tuple.Create(1, 11.0, 30, "Dentist", "", 1), Tuple.Create(2, 9.1, 170, "Train north", "Platform 3", 2), Tuple.Create(4, 20.0, 120, "Concert", "Old Theatre", 1),
                Tuple.Create(6, 10.0, 45, "Call with the workshop", "", 0), Tuple.Create(9, 19.5, 120, "Dinner at home", "", 1)
            };
            Color[] colours = { Color.FromArgb(255, 0x00, 0x78, 0xD7), Color.FromArgb(255, 0xD8, 0x3B, 0x01), Color.FromArgb(255, 0x10, 0x7C, 0x10) };
            foreach (var r in rows)
            {
                DateTime at = DateTime.Today.AddDays(r.Item1).AddHours(r.Item2);
                if (at < from || at >= from.AddDays(days)) continue;
                list.Add(new Ev { Id = "demo" + list.Count, Start = new DateTimeOffset(at), Duration = TimeSpan.FromMinutes(r.Item3), Title = r.Item4, Place = r.Item5, CalName = "Agenda", CalColor = colours[r.Item6], Mine = r.Item6 == 0 });
            }
            return list;
        }
#endif

        public static async Task<List<Ev>> RangeAsync(DateTime from, int days)
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Demo(from, days));
#else
            List<Ev> result = new List<Ev>();
            if (!await OpenAsync()) return result;
            Dictionary<string, AppointmentCalendar> cals = new Dictionary<string, AppointmentCalendar>();
            foreach (AppointmentCalendar c in await _all.FindAppointmentCalendarsAsync()) cals[c.LocalId] = c;
            AppointmentCalendar mine = await MineAsync();
            FindAppointmentsOptions o = new FindAppointmentsOptions { MaxCount = 1500 };
            foreach (string p in new[] { AppointmentProperties.Subject, AppointmentProperties.Location, AppointmentProperties.StartTime, AppointmentProperties.Duration,
                AppointmentProperties.AllDay, AppointmentProperties.Details, AppointmentProperties.Reminder, AppointmentProperties.Recurrence, AppointmentProperties.OriginalStartTime })
                o.FetchProperties.Add(p);
            IReadOnlyList<Appointment> found = await _all.FindAppointmentsAsync(new DateTimeOffset(from), TimeSpan.FromDays(days), o);
            foreach (Appointment a in found)
            {
                AppointmentCalendar c;
                cals.TryGetValue(a.CalendarId ?? string.Empty, out c);
                if (c != null && c.IsHidden) continue;
                result.Add(new Ev
                {
                    Id = a.LocalId,
                    RoamingId = a.RoamingId,
                    CalendarId = a.CalendarId,
                    Mine = mine != null && a.CalendarId == mine.LocalId,
                    Title = string.IsNullOrWhiteSpace(a.Subject) ? Rocka.Lang.L("(sem título)") : a.Subject,
                    Place = a.Location,
                    Notes = a.Details,
                    Start = a.StartTime,
                    Instance = a.OriginalStartTime ?? a.StartTime,
                    Duration = a.Duration,
                    AllDay = a.AllDay,
                    Reminder = a.Reminder,
                    Repeats = a.Recurrence != null,
                    CalName = c != null ? c.DisplayName : string.Empty,
                    CalColor = c != null ? c.DisplayColor : Colors.Gray
                });
            }
            await GoogleCal.MarkAsync(result);
            return result.OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).OrderBy(e => e.Day).ToList();
#endif
        }

        /// <summary>Saves in the app's own calendar (a new one when id is null). Returns the id.</summary>
        public static async Task<string> SaveAsync(string id, Appointment a)
        {
            AppointmentCalendar mine = await MineAsync();
            if (id != null)
            {
                Appointment old = await mine.GetAppointmentAsync(id);
                if (old != null)
                {
                    old.Subject = a.Subject; old.Location = a.Location; old.StartTime = a.StartTime; old.Duration = a.Duration;
                    old.AllDay = a.AllDay; old.Reminder = a.Reminder; old.Details = a.Details; old.Recurrence = a.Recurrence;
                    a = old;
                }
            }
            await mine.SaveAppointmentAsync(a);
            return a.LocalId;
        }

        public static async Task DeleteAsync(string id)
        {
            AppointmentCalendar mine = await MineAsync();
            await mine.DeleteAppointmentAsync(id);
        }

        public static async Task<Appointment> GetMineAsync(string id)
        {
            AppointmentCalendar mine = await MineAsync();
            return await mine.GetAppointmentAsync(id);
        }

        // ---- the backup: only the app's own calendar ("só neste telemóvel"); the accounts' events come back with the account ----

        /// <summary>
        /// Each event as it was made, a series once with its rule. The system's id is of this phone only, so each event is given one of ours
        /// (RoamingId) the first time. A single day changed or taken out of a series is not kept: Windows gives only the series.
        /// </summary>
        public static async Task<List<JsonObject>> ToCopyAsync()
        {
            List<JsonObject> list = new List<JsonObject>();
#if DEBUG
            await Task.CompletedTask;
#else
            AppointmentCalendar mine = await MineAsync();
            foreach (Appointment one in await OwnAsync())
            {
                Appointment a = one;
                if (string.IsNullOrEmpty(a.RoamingId))
                {
                    a.RoamingId = "agenda-" + Guid.NewGuid().ToString("N");
                    await mine.SaveAppointmentAsync(a);
                    a = await mine.GetAppointmentAsync(a.LocalId) ?? a;   // did the phone keep it? If not, IdOf goes by the event itself
                }
                list.Add(Pack(a));
            }
#endif
            return list;
        }

        public static async Task FromCopyAsync(List<JsonObject> put, List<string> gone)
        {
            AppointmentCalendar mine = await MineAsync();
            Dictionary<string, Appointment> have = new Dictionary<string, Appointment>(StringComparer.Ordinal);
            foreach (Appointment a in await OwnAsync()) have[IdOf(a)] = a;
            foreach (string id in gone) if (have.ContainsKey(id)) await mine.DeleteAppointmentAsync(have[id].LocalId);
            foreach (JsonObject o in put)
            {
                Appointment a;
                if (!have.TryGetValue(Rocka.Copia.Word(o), out a)) a = new Appointment { RoamingId = Rocka.Copia.Word(o).StartsWith("agenda-", StringComparison.Ordinal) ? Rocka.Copia.Word(o) : string.Empty };
                Unpack(o, a);
                await mine.SaveAppointmentAsync(a);
            }
        }

        /// <summary>
        /// What an .ics file brings goes to the app's own calendar. The id comes from the file's: the same invitation opened again changes the event instead of
        /// repeating it, and a cancelled one takes it out. One the phone refuses does not stop the others. Returns how many were saved or taken out.
        /// </summary>
        public static async Task<int> ImportAsync(List<Convite> all, Action<int> progress, List<string> refused)
        {
            AppointmentCalendar mine = await MineAsync(); int done = 0, seen = 0;
            Dictionary<string, Appointment> have = new Dictionary<string, Appointment>(StringComparer.Ordinal);
            foreach (Appointment a in await OwnAsync()) if (!string.IsNullOrEmpty(a.RoamingId)) have[a.RoamingId] = a;
            foreach (Convite c in all)
            {
                if (seen++ % 20 == 0 && all.Count > 20) progress(seen);
                string id = IdOf(c); Appointment a; bool old = have.TryGetValue(id, out a);
                try {
                if (c.Cancelado) { if (old) { await mine.DeleteAppointmentAsync(a.LocalId); have.Remove(id); done++; } continue; }
                if (!old) a = new Appointment { RoamingId = id };
                a.Subject = Cut(c.Titulo.Length > 0 ? c.Titulo : Rocka.Lang.L("(sem título)"), 255); a.Location = Cut(c.Local, 32768); a.Details = Cut(c.Notas, 100000);
                a.StartTime = c.Inicio; a.Duration = c.Duracao; a.AllDay = c.TodoDia; a.Recurrence = Rule(c.Regra);
                if (!old) a.Reminder = c.Aviso;   // a reminder the owner chose since then stays
                await mine.SaveAppointmentAsync(a); have[id] = a; done++;
                }
                catch (Exception ex) { refused.Add((c.Titulo.Length > 0 ? c.Titulo : Rocka.Lang.L("(sem título)")) + " (" + Rocka.Falhas.Say(ex) + ")"); }
            }
            return done;
        }

        private static string Cut(string s, int max) { return s.Length <= max ? s : s.Substring(0, max); }

        private static string IdOf(Convite c)
        {
            string from = c.Uid.Length > 0 ? c.Uid : c.Inicio.UtcDateTime.ToString("s", System.Globalization.CultureInfo.InvariantCulture) + "|" + c.Titulo;
            using (var sha = System.Security.Cryptography.SHA256.Create()) return "agenda-ics-" + BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(from)), 0, 16).Replace("-", string.Empty);
        }

        private static AppointmentRecurrence Rule(Repete p)
        {
            if (p == null) return null;
            AppointmentRecurrence r = new AppointmentRecurrence { Unit = (AppointmentRecurrenceUnit)p.Unidade, Interval = (uint)p.Cada };
            // each kind takes only its own fields, as in the backup below
            if (p.Unidade == Repete.Semana || p.Unidade == Repete.MesNoDia || p.Unidade == Repete.AnoNoDia) r.DaysOfWeek = (AppointmentDaysOfWeek)(uint)p.Dias;
            if (p.Unidade == Repete.MesNoDia || p.Unidade == Repete.AnoNoDia) r.WeekOfMonth = (AppointmentWeekOfMonth)p.Ordem;
            if (p.Unidade == Repete.Ano || p.Unidade == Repete.AnoNoDia) r.Month = (uint)p.MesDoAno;
            if (p.Unidade == Repete.Mes || p.Unidade == Repete.Ano) r.Day = (uint)p.DiaDoMes;
            if (p.Vezes > 0) r.Occurrences = (uint)p.Vezes; else if (p.Ate.HasValue) r.Until = p.Ate.Value;
            return r;
        }

        private static async Task<List<Appointment>> OwnAsync()
        {
            if (!await OpenAsync() || _own == null) throw new InvalidOperationException(Rocka.Falhas.T("O telemóvel não deu acesso ao calendário.", "The phone gave no access to the calendar."));
            AppointmentCalendar mine = await MineAsync();
            // every one: a list cut short would pass for a whole backup. Each is then read whole, or saving it again would wipe what was not asked for
            List<Appointment> list = new List<Appointment>();
            foreach (Appointment found in await mine.FindUnexpandedAppointmentsAsync(new FindAppointmentsOptions { MaxCount = 100000 }))
            {
                Appointment a = await mine.GetAppointmentAsync(found.LocalId);
                if (a != null) list.Add(a);
            }
            return list;
        }

        private static string IdOf(Appointment a)
        {
            return !string.IsNullOrEmpty(a.RoamingId) ? a.RoamingId : a.StartTime.UtcDateTime.ToString("s", System.Globalization.CultureInfo.InvariantCulture) + "|" + a.Subject;
        }

        private static JsonObject Pack(Appointment a)
        {
            JsonObject o = Rocka.Copia.Word(IdOf(a));
            o["t"] = JsonValue.CreateStringValue(a.Subject ?? string.Empty);
            o["l"] = JsonValue.CreateStringValue(a.Location ?? string.Empty);
            o["d"] = JsonValue.CreateStringValue(a.Details ?? string.Empty);
            o["s"] = JsonValue.CreateStringValue(a.StartTime.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
            o["m"] = JsonValue.CreateNumberValue(a.Duration.TotalMinutes);
            o["dia"] = JsonValue.CreateBooleanValue(a.AllDay);
            if (a.Reminder.HasValue) o["aviso"] = JsonValue.CreateNumberValue(a.Reminder.Value.TotalMinutes);
            AppointmentRecurrence r = a.Recurrence;
            if (r != null)
            {
                JsonObject p = new JsonObject();
                p["u"] = JsonValue.CreateNumberValue((int)r.Unit);
                p["i"] = JsonValue.CreateNumberValue(r.Interval);
                p["w"] = JsonValue.CreateNumberValue((uint)r.DaysOfWeek);
                p["sem"] = JsonValue.CreateNumberValue((int)r.WeekOfMonth);
                p["mes"] = JsonValue.CreateNumberValue(r.Month);
                p["dia"] = JsonValue.CreateNumberValue(r.Day);
                if (r.Occurrences.HasValue) p["n"] = JsonValue.CreateNumberValue(r.Occurrences.Value);
                if (r.Until.HasValue) p["ate"] = JsonValue.CreateStringValue(r.Until.Value.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                o["rep"] = p;
            }
            return o;
        }

        private static void Unpack(JsonObject o, Appointment a)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            a.Subject = o.GetNamedString("t", string.Empty);
            a.Location = o.GetNamedString("l", string.Empty);
            a.Details = o.GetNamedString("d", string.Empty);
            a.StartTime = DateTimeOffset.Parse(o.GetNamedString("s"), inv, System.Globalization.DateTimeStyles.RoundtripKind);
            a.Duration = TimeSpan.FromMinutes(o.GetNamedNumber("m", 0));
            a.AllDay = o.GetNamedBoolean("dia", false);
            a.Reminder = o.ContainsKey("aviso") ? TimeSpan.FromMinutes(o.GetNamedNumber("aviso")) : (TimeSpan?)null;
            a.Recurrence = null;
            if (!o.ContainsKey("rep")) return;
            JsonObject p = o.GetNamedObject("rep");
            AppointmentRecurrence r = new AppointmentRecurrence { Unit = (AppointmentRecurrenceUnit)(int)p.GetNamedNumber("u", 0), Interval = (uint)Math.Max(1, p.GetNamedNumber("i", 1)) };
            // each kind takes only its own fields: Windows refuses a day of the month in a weekly one
            if (r.Unit == AppointmentRecurrenceUnit.Weekly || r.Unit == AppointmentRecurrenceUnit.MonthlyOnDay || r.Unit == AppointmentRecurrenceUnit.YearlyOnDay) r.DaysOfWeek = (AppointmentDaysOfWeek)(uint)p.GetNamedNumber("w", 0);
            if (r.Unit == AppointmentRecurrenceUnit.MonthlyOnDay || r.Unit == AppointmentRecurrenceUnit.YearlyOnDay) r.WeekOfMonth = (AppointmentWeekOfMonth)(int)p.GetNamedNumber("sem", 0);
            if (r.Unit == AppointmentRecurrenceUnit.Yearly || r.Unit == AppointmentRecurrenceUnit.YearlyOnDay) r.Month = (uint)Math.Max(1, p.GetNamedNumber("mes", 1));
            if (r.Unit == AppointmentRecurrenceUnit.Monthly || r.Unit == AppointmentRecurrenceUnit.Yearly) r.Day = (uint)Math.Max(1, p.GetNamedNumber("dia", 1));
            if (p.ContainsKey("n")) r.Occurrences = (uint)p.GetNamedNumber("n");
            else if (p.ContainsKey("ate")) r.Until = DateTimeOffset.Parse(p.GetNamedString("ate"), inv, System.Globalization.DateTimeStyles.RoundtripKind);
            a.Recurrence = r;
        }

        /// <summary>The live tile (the next events, one per face) and the summary for the Cortana and the lock screen.</summary>
        public static async Task ShareAsync(List<Ev> coming)
        {
            DateTime now = DateTime.Now;
            List<Ev> next = coming.Where(e => !e.IsDay && (e.AllDay ? e.End > now.Date : e.End >= now)).Take(30).ToList();
            List<Rocka.TileItem> faces = next.Take(5).Select(e => new Rocka.TileItem { Head = Say(e, now) + (e.AllDay ? string.Empty : " " + e.Start.LocalDateTime.ToString("HH:mm")), Body = e.Title }).ToList();
            try { await Rocka.LiveTile.ShowAsync(faces); } catch (Exception) { }

            JsonArray lines = new JsonArray(), priv = new JsonArray(), items = new JsonArray();
            foreach (Ev e in next.Take(5))
            {
                lines.Add(JsonValue.CreateStringValue(Say(e, now) + " " + e.When + " · " + e.Title));
                priv.Add(JsonValue.CreateStringValue(Rocka.Lang.L("evento ") + Say(e, now) + " " + e.When));
            }
            foreach (Ev e in next)
            {
                JsonObject o = new JsonObject();
                o["id"] = JsonValue.CreateStringValue(e.Id ?? string.Empty);
                o["text"] = JsonValue.CreateStringValue(e.Title ?? string.Empty);
                o["when"] = JsonValue.CreateNumberValue(e.Start.ToUnixTimeSeconds());
                o["allday"] = JsonValue.CreateBooleanValue(e.AllDay);
                o["place"] = JsonValue.CreateStringValue(e.Place ?? string.Empty);
                items.Add(o);
            }
            JsonObject root = new JsonObject();
            root["v"] = JsonValue.CreateNumberValue(Rocka.Formatos.Resumo);
            root["app"] = JsonValue.CreateStringValue("agenda");
            root["count"] = JsonValue.CreateNumberValue(0);
            root["due"] = JsonValue.CreateNumberValue(next.Count(e => e.Day == now.Date));
            root["title"] = JsonValue.CreateStringValue(Rocka.Lang.L("Agenda"));
            root["updated"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            root["lines"] = lines;
            root["private"] = priv;
            root["items"] = items;
            try { await Rocka.Formatos.WriteAsync("agenda.json", root); await Rocka.Resumo.PokeLockAsync(); } catch (Exception) { }
        }

        public static string Say(Ev e, DateTime now)
        {
            if (e.Day == now.Date) return Rocka.Lang.L("hoje");
            if (e.Day == now.Date.AddDays(1)) return Rocka.Lang.L("amanhã");
            return e.Start.LocalDateTime.ToString("ddd d MMM", Rocka.Lang.Dates);
        }
    }
}

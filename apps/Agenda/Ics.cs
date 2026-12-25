using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Agenda
{
    /// <summary>How a series repeats, with the numbers Windows uses (AppointmentRecurrenceUnit, AppointmentDaysOfWeek, AppointmentWeekOfMonth).</summary>
    public sealed class Repete
    {
        public const int Dia = 0, Semana = 1, Mes = 2, MesNoDia = 3, Ano = 4, AnoNoDia = 5;
        public int Unidade, Dias, Ordem, DiaDoMes, MesDoAno, Vezes;
        public int Cada = 1;
        public DateTimeOffset? Ate;
    }

    public sealed class Convite
    {
        public string Uid = string.Empty, Titulo = string.Empty, Local = string.Empty, Notas = string.Empty;
        public DateTimeOffset Inicio;
        public TimeSpan Duracao;
        public bool TodoDia, Cancelado;
        public TimeSpan? Aviso;
        public Repete Regra;
        /// <summary>The series has something Windows cannot keep (a rule of its own, days changed or taken out).</summary>
        public bool Incompleto;
        /// <summary>One day of a series that is not in the file.</summary>
        public bool UmDia;
        /// <summary>The file names a zone nobody here knows: the hour was taken as the phone's own.</summary>
        public bool HoraIncerta;
    }

    /// <summary>
    /// Reads calendar files (.ics, RFC 5545): what an invitation or a calendar taken out of another service holds. No Windows types, so it is tested on the PC.
    /// Times come out in the phone's own zone; the zones a file describes are followed, and one it only names falls back to what the system knows.
    /// </summary>
    public static class Ics
    {
        public const int MaxEvents = 5000;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private sealed class Linha { public string Nome, Valor; public Dictionary<string, string> Par = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
        private sealed class Bloco { public string Nome; public List<Linha> Linhas = new List<Linha>(); public List<Bloco> Dentro = new List<Bloco>(); public Linha Uma(string n) { return Linhas.FirstOrDefault(l => l.Nome == n); } }

        public static List<Convite> Ler(byte[] bytes, TimeZoneInfo aqui)
        {
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); } catch (ArgumentException) { text = Encoding.GetEncoding("iso-8859-1").GetString(bytes); }
            Bloco root = Partir(text.TrimStart('\uFEFF'));
            List<Bloco> cals = root.Dentro.Where(b => b.Nome == "VCALENDAR").ToList();
            if (cals.Count == 0) throw new FormatException("not a calendar");
            List<Convite> all = new List<Convite>();
            foreach (Bloco cal in cals)
            {
                Dictionary<string, Bloco> zones = new Dictionary<string, Bloco>(StringComparer.OrdinalIgnoreCase);
                foreach (Bloco z in cal.Dentro.Where(b => b.Nome == "VTIMEZONE")) { Linha id = z.Uma("TZID"); if (id != null) zones[id.Valor.Trim()] = z; }
                Linha method = cal.Uma("METHOD");
                bool gone = method != null && method.Valor.Trim().Equals("CANCEL", StringComparison.OrdinalIgnoreCase);
                List<Bloco> events = cal.Dentro.Where(b => b.Nome == "VEVENT").ToList();
                HashSet<string> changed = new HashSet<string>(events.Where(b => b.Uma("RECURRENCE-ID") != null).Select(Uid), StringComparer.Ordinal);
                HashSet<string> series = new HashSet<string>(events.Where(b => b.Uma("RECURRENCE-ID") == null).Select(Uid), StringComparer.Ordinal);
                foreach (Bloco b in events)
                {
                    if (all.Count >= MaxEvents) return all;
                    bool oneDay = b.Uma("RECURRENCE-ID") != null;
                    if (oneDay && series.Contains(Uid(b))) continue;   // a changed day of a series in this file: the series says it is not whole
                    Convite c = Um(b, zones, aqui);
                    if (c == null) continue;
                    if (oneDay)
                    {
                        // one day of a series that is not here: taking it for the whole series would wipe the series
                        c.Uid += "|" + b.Uma("RECURRENCE-ID").Valor.Trim(); c.Regra = null; c.UmDia = true;
                    }
                    else if (changed.Contains(Uid(b))) c.Incompleto = true;
                    if (gone) c.Cancelado = true;
                    all.Add(c);
                }
            }
            return all;
        }

        private static string Uid(Bloco b) { Linha l = b.Uma("UID"); return l == null ? string.Empty : l.Valor.Trim(); }

        private static Bloco Partir(string text)
        {
            Bloco root = new Bloco { Nome = string.Empty };
            Stack<Bloco> open = new Stack<Bloco>(); open.Push(root);
            StringBuilder one = new StringBuilder();
            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Concat(new[] { string.Empty }))
            {
                // a long line goes on in the next, that starts with a space
                if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t')) { one.Append(raw, 1, raw.Length - 1); continue; }
                Linha l = Separar(one.ToString()); one.Clear(); one.Append(raw);
                if (l == null) continue;
                if (l.Nome == "BEGIN") { if (open.Count > 20) throw new FormatException("too deep"); Bloco b = new Bloco { Nome = l.Valor.Trim().ToUpperInvariant() }; open.Peek().Dentro.Add(b); open.Push(b); }
                else if (l.Nome == "END") { if (open.Count > 1) open.Pop(); }
                else open.Peek().Linhas.Add(l);
            }
            return root;
        }

        // NAME;PARAM="a:b";OTHER=c:value
        private static Linha Separar(string s)
        {
            bool quoted = false; int from = 0; Linha l = null;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '"') { quoted = !quoted; continue; }
                if (quoted || (s[i] != ';' && s[i] != ':')) continue;
                string part = s.Substring(from, i - from);
                if (l == null) l = new Linha { Nome = part.Trim().ToUpperInvariant() };
                else { int e = part.IndexOf('='); if (e > 0) l.Par[part.Substring(0, e).Trim()] = part.Substring(e + 1).Trim().Trim('"'); }
                from = i + 1;
                if (s[i] == ':') { l.Valor = s.Substring(from); return l.Nome.Length == 0 ? null : l; }
            }
            return null;
        }

        private static string Texto(Linha l)
        {
            if (l == null) return string.Empty;
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < l.Valor.Length; i++)
            {
                char c = l.Valor[i];
                if (c != '\\' || i + 1 >= l.Valor.Length) { b.Append(c); continue; }
                c = l.Valor[++i]; b.Append(c == 'n' || c == 'N' ? '\n' : c);
            }
            return b.ToString().Trim();
        }

        private static Convite Um(Bloco b, Dictionary<string, Bloco> zones, TimeZoneInfo aqui)
        {
            Linha start = b.Uma("DTSTART"); DateTime wall; bool day;
            DateTimeOffset at;
            if (start == null || !Quando(start, zones, aqui, out at, out wall, out day)) return null;
            string named; Bloco told; bool unsure = !day && !start.Valor.Trim().EndsWith("Z", StringComparison.OrdinalIgnoreCase) && start.Par.TryGetValue("TZID", out named) && named.Length > 0 && !(zones.TryGetValue(named, out told) && Desvio(told, wall).HasValue) && Zona(named) == null;
            Convite c = new Convite { Uid = Uid(b), Titulo = Texto(b.Uma("SUMMARY")).Replace('\n', ' '), Local = Texto(b.Uma("LOCATION")).Replace('\n', ' '), Notas = Texto(b.Uma("DESCRIPTION")), Inicio = at, TodoDia = day, HoraIncerta = unsure };
            Linha status = b.Uma("STATUS"); c.Cancelado = status != null && status.Valor.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase);
            Linha end = b.Uma("DTEND"), length = b.Uma("DURATION"); DateTimeOffset till; DateTime endWall; bool endDay; TimeSpan? long_ = length == null ? null : Tempo(length.Valor);
            if (end != null && Quando(end, zones, aqui, out till, out endWall, out endDay)) c.Duracao = day ? endWall.Date - wall.Date : till - at;
            else if (long_.HasValue) c.Duracao = long_.Value;
            if (c.Duracao < TimeSpan.Zero) c.Duracao = TimeSpan.Zero;
            if (day) c.Duracao = TimeSpan.FromDays(Math.Max(1, Math.Ceiling(c.Duracao.TotalDays)));
            foreach (Bloco alarm in b.Dentro.Where(x => x.Nome == "VALARM"))
            {
                Linha t = alarm.Uma("TRIGGER"); string rel, value;
                if (t == null || (t.Par.TryGetValue("VALUE", out value) && value.Equals("DATE-TIME", StringComparison.OrdinalIgnoreCase)) || (t.Par.TryGetValue("RELATED", out rel) && rel.Equals("END", StringComparison.OrdinalIgnoreCase))) continue;
                TimeSpan? before = Tempo(t.Valor);
                if (before.HasValue && before.Value <= TimeSpan.Zero && before.Value > TimeSpan.FromDays(-60)) { c.Aviso = before.Value.Negate(); break; }
            }
            Linha rule = b.Uma("RRULE");
            if (rule != null)
            {
                // the days of a rule are those of the event's own zone: on another day here, they would all be wrong
                c.Regra = at.DateTime.Date == wall.Date || rule.Valor.IndexOf("BY", StringComparison.OrdinalIgnoreCase) < 0 ? Regra(rule.Valor, at.DateTime, day, zones, aqui) : null;
                if (c.Regra == null) c.Incompleto = true;
            }
            if (b.Uma("EXDATE") != null || b.Uma("RDATE") != null) c.Incompleto = true;
            return c;
        }

        /// <summary>A date or a time of the file: the moment as the phone shows it, and the clock where the event is.</summary>
        private static bool Quando(Linha l, Dictionary<string, Bloco> zones, TimeZoneInfo aqui, out DateTimeOffset at, out DateTime wall, out bool day)
        {
            string v = l.Valor.Trim(); at = default(DateTimeOffset); day = false;
            if (DateTime.TryParseExact(v, "yyyyMMdd", Inv, DateTimeStyles.None, out wall)) { day = true; return Aqui(wall, aqui, out at); }
            bool utc = v.EndsWith("Z", StringComparison.OrdinalIgnoreCase); if (utc) v = v.Substring(0, v.Length - 1);
            if (!DateTime.TryParseExact(v, new[] { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm" }, Inv, DateTimeStyles.None, out wall) || wall.Year < 1900 || wall.Year > 9000) return false;
            string id; Bloco zone;
            if (utc) at = new DateTimeOffset(wall, TimeSpan.Zero);
            else if (l.Par.TryGetValue("TZID", out id) && id.Length > 0)
            {
                TimeSpan? off = zones.TryGetValue(id, out zone) ? Desvio(zone, wall) : null;
                if (!off.HasValue) { TimeZoneInfo z = Zona(id); return z == null ? Aqui(wall, aqui, out at) : Mudar(wall, z, aqui, out at); }
                at = new DateTimeOffset(wall, off.Value);
            }
            else return Aqui(wall, aqui, out at);
            at = TimeZoneInfo.ConvertTime(at, aqui); return true;
        }

        // the internet's names of the zones people here meet most, in Windows' own (it knows no others in this version)
        private static readonly Dictionary<string, string> Nomes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "UTC", "UTC" }, { "Etc/UTC", "UTC" }, { "GMT", "UTC" }, { "Europe/Lisbon", "GMT Standard Time" }, { "Atlantic/Madeira", "GMT Standard Time" }, { "Atlantic/Azores", "Azores Standard Time" }, { "Atlantic/Canary", "GMT Standard Time" }, { "Europe/London", "GMT Standard Time" }, { "Europe/Dublin", "GMT Standard Time" },
            { "Europe/Madrid", "Romance Standard Time" }, { "Europe/Paris", "Romance Standard Time" }, { "Europe/Brussels", "Romance Standard Time" }, { "Europe/Berlin", "W. Europe Standard Time" }, { "Europe/Rome", "W. Europe Standard Time" }, { "Europe/Amsterdam", "W. Europe Standard Time" }, { "Europe/Zurich", "W. Europe Standard Time" }, { "Europe/Luxembourg", "W. Europe Standard Time" },
            { "America/New_York", "Eastern Standard Time" }, { "America/Chicago", "Central Standard Time" }, { "America/Denver", "Mountain Standard Time" }, { "America/Los_Angeles", "Pacific Standard Time" }, { "America/Sao_Paulo", "E. South America Standard Time" }, { "Africa/Luanda", "W. Central Africa Standard Time" }, { "Africa/Maputo", "South Africa Standard Time" }, { "Asia/Tokyo", "Tokyo Standard Time" }, { "Asia/Kolkata", "India Standard Time" }
        };
        private static TimeZoneInfo Zona(string id) { string known; try { return TimeZoneInfo.FindSystemTimeZoneById(Nomes.TryGetValue(id, out known) ? known : id); } catch (Exception) { return null; } }

        private static bool Aqui(DateTime wall, TimeZoneInfo z, out DateTimeOffset at) { at = default(DateTimeOffset); if (wall.Year < 1900 || wall.Year > 9000) return false; if (z.IsInvalidTime(wall)) wall = wall.AddHours(1); at = new DateTimeOffset(wall, z.GetUtcOffset(wall)); return true; }
        private static bool Mudar(DateTime wall, TimeZoneInfo from, TimeZoneInfo to, out DateTimeOffset at) { bool ok = Aqui(wall, from, out at); if (ok) at = TimeZoneInfo.ConvertTime(at, to); return ok; }

        // the zone the file describes: of its winter and summer parts, the one that began last before this moment
        private static TimeSpan? Desvio(Bloco zone, DateTime wall)
        {
            DateTime best = DateTime.MinValue; TimeSpan? off = null; DateTime firstAt = DateTime.MaxValue; TimeSpan? first = null;
            foreach (Bloco part in zone.Dentro.Where(b => b.Nome == "STANDARD" || b.Nome == "DAYLIGHT"))
            {
                Linha s = part.Uma("DTSTART"), to = part.Uma("TZOFFSETTO"), from = part.Uma("TZOFFSETFROM"), rule = part.Uma("RRULE"); DateTime began; TimeSpan? o = to == null ? null : Fuso(to.Valor);
                if (s == null || !o.HasValue || !DateTime.TryParseExact(s.Valor.Trim(), "yyyyMMdd'T'HHmmss", Inv, DateTimeStyles.None, out began)) continue;
                if (began < firstAt) { firstAt = began; first = from == null ? o : Fuso(from.Valor) ?? o; }
                List<DateTime> times = new List<DateTime> { began };
                foreach (Linha r in part.Linhas.Where(x => x.Nome == "RDATE")) foreach (string d in r.Valor.Split(',')) { DateTime t; if (DateTime.TryParseExact(d.Trim(), "yyyyMMdd'T'HHmmss", Inv, DateTimeStyles.None, out t)) times.Add(t); }
                if (rule != null)
                {
                    Dictionary<string, string> p = Partes(rule.Valor); int month, nth; int[] days; string till; DateTime stop = DateTime.MaxValue;
                    if (p.TryGetValue("UNTIL", out till) && till.Length >= 8) { DateTime t; if (DateTime.TryParseExact(till.Substring(0, 8), "yyyyMMdd", Inv, DateTimeStyles.None, out t)) stop = t.AddDays(1); }
                    if (Num(p, "BYMONTH", out month) && month >= 1 && month <= 12 && p.ContainsKey("BYDAY") && Semana(p["BYDAY"], out days, out nth) && days.Length == 1 && nth != 0)
                        foreach (int y in new[] { wall.Year - 1, wall.Year }) { DateTime? t = NoMes(y, month, days[0], nth); if (t.HasValue && t.Value + began.TimeOfDay >= began && t.Value < stop) times.Add(t.Value + began.TimeOfDay); }
                }
                foreach (DateTime t in times) if (t <= wall && t >= best) { best = t; off = o; }
            }
            return off ?? first;
        }

        private static DateTime? NoMes(int year, int month, int day, int nth)
        {
            if (nth > 0) { DateTime d = new DateTime(year, month, 1); d = d.AddDays((day - (int)d.DayOfWeek + 7) % 7 + 7 * (nth - 1)); return d.Month == month ? d : (DateTime?)null; }
            DateTime e = new DateTime(year, month, DateTime.DaysInMonth(year, month)); e = e.AddDays(-(((int)e.DayOfWeek - day + 7) % 7) + 7 * (nth + 1)); return e.Month == month ? e : (DateTime?)null;
        }

        private static TimeSpan? Fuso(string s)
        {
            s = s.Trim(); int h, m;
            if (s.Length < 5 || (s[0] != '+' && s[0] != '-') || !int.TryParse(s.Substring(1, 2), NumberStyles.None, Inv, out h) || !int.TryParse(s.Substring(3, 2), NumberStyles.None, Inv, out m) || h > 14 || m > 59) return null;
            TimeSpan t = new TimeSpan(h, m, 0); if (t > TimeSpan.FromHours(14)) return null; return s[0] == '-' ? t.Negate() : t;
        }

        /// <summary>-PT15M, P1D, PT1H30M, P2W</summary>
        internal static TimeSpan? Tempo(string s)
        {
            s = s.Trim().ToUpperInvariant(); bool minus = s.StartsWith("-", StringComparison.Ordinal); s = s.TrimStart('-', '+');
            if (!s.StartsWith("P", StringComparison.Ordinal)) return null;
            double seconds = 0; string digits = string.Empty; bool any = false;
            foreach (char c in s.Substring(1))
            {
                if (c == 'T') continue;
                if (c >= '0' && c <= '9') { digits += c; if (digits.Length > 7) return null; continue; }
                int unit = c == 'W' ? 604800 : c == 'D' ? 86400 : c == 'H' ? 3600 : c == 'M' ? 60 : c == 'S' ? 1 : 0;
                if (unit == 0 || digits.Length == 0) return null;
                seconds += unit * double.Parse(digits, Inv); digits = string.Empty; any = true;
            }
            if (!any || digits.Length > 0 || seconds > 86400d * 3660) return null;
            return TimeSpan.FromSeconds(minus ? -seconds : seconds);
        }

        private static Dictionary<string, string> Partes(string s)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string p in s.Split(';')) { int e = p.IndexOf('='); if (e > 0) d[p.Substring(0, e).Trim()] = p.Substring(e + 1).Trim(); }
            return d;
        }

        private static bool Num(Dictionary<string, string> p, string k, out int n) { string v; n = 0; return p.TryGetValue(k, out v) && int.TryParse(v, NumberStyles.AllowLeadingSign, Inv, out n); }

        // MO,WE or 1MO or -1SU: the days (0 Sunday) and which of the month (0: every one)
        private static bool Semana(string s, out int[] days, out int nth)
        {
            string[] names = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" }; List<int> all = new List<int>(); nth = 0; days = null; bool first = true;
            foreach (string part in s.ToUpperInvariant().Split(','))
            {
                string p = part.Trim(); if (p.Length < 2) return false;
                int day = Array.IndexOf(names, p.Substring(p.Length - 2)), n = 0; string which = p.Substring(0, p.Length - 2);
                if (day < 0 || (which.Length > 0 && !int.TryParse(which, NumberStyles.AllowLeadingSign, Inv, out n)) || (!first && n != nth)) return false;
                nth = n; first = false; all.Add(day);
            }
            days = all.Distinct().ToArray(); return true;
        }

        private static Repete Regra(string s, DateTime start, bool day, Dictionary<string, Bloco> zones, TimeZoneInfo aqui)
        {
            Dictionary<string, string> p = Partes(s); string freq, till; int n;
            if (!p.TryGetValue("FREQ", out freq)) return null;
            foreach (string k in p.Keys) if (!new[] { "FREQ", "INTERVAL", "COUNT", "UNTIL", "BYDAY", "BYMONTHDAY", "BYMONTH", "BYSETPOS", "WKST" }.Contains(k.ToUpperInvariant())) return null;
            Repete r = new Repete();
            if (p.ContainsKey("INTERVAL")) { if (!Num(p, "INTERVAL", out n) || n < 1 || n > 999) return null; r.Cada = n; }
            if (p.ContainsKey("COUNT")) { if (!Num(p, "COUNT", out n) || n < 1) return null; r.Vezes = n; }
            else if (p.TryGetValue("UNTIL", out till)) { DateTimeOffset at; DateTime w; bool d; if (!Quando(new Linha { Nome = "UNTIL", Valor = till }, zones, aqui, out at, out w, out d)) return null; r.Ate = at; }
            int[] days = null; int nth = 0; if (p.ContainsKey("BYDAY") && !Semana(p["BYDAY"], out days, out nth)) return null;
            if (p.ContainsKey("BYSETPOS")) { int pos; if (days == null || nth != 0 || !Num(p, "BYSETPOS", out pos)) return null; nth = pos; if (days.Length > 1) return null; }
            int monthDay = start.Day, month = start.Month;
            if (p.ContainsKey("BYMONTHDAY") && (!Num(p, "BYMONTHDAY", out monthDay) || monthDay != start.Day)) return null;
            if (p.ContainsKey("BYMONTH") && (!Num(p, "BYMONTH", out month) || month != start.Month)) return null;
            if (days != null) r.Dias = days.Sum(d => 1 << d);
            // the first day must be one of the rule's own, or Windows would count from another
            if (days != null && !days.Contains((int)start.DayOfWeek)) return null;
            switch (freq.ToUpperInvariant())
            {
                case "DAILY":
                    if (p.ContainsKey("BYMONTHDAY") || p.ContainsKey("BYMONTH") || nth != 0) return null;
                    if (days != null) { if (r.Cada != 1) return null; r.Unidade = Repete.Semana; } else r.Unidade = Repete.Dia;
                    return r;
                case "WEEKLY":
                    if (p.ContainsKey("BYMONTHDAY") || p.ContainsKey("BYMONTH") || nth != 0) return null;
                    r.Unidade = Repete.Semana; if (days == null) r.Dias = 1 << (int)start.DayOfWeek;
                    return r;
                case "MONTHLY":
                case "YEARLY":
                    bool year = freq.Equals("YEARLY", StringComparison.OrdinalIgnoreCase);
                    if (!year && p.ContainsKey("BYMONTH")) return null;
                    if (days == null) { r.Unidade = year ? Repete.Ano : Repete.Mes; r.DiaDoMes = start.Day; r.MesDoAno = start.Month; return start.Day > 28 && !(year && start.Month != 2) ? null : r; }
                    // the second Tuesday, the last Friday
                    if (days.Length != 1 || p.ContainsKey("BYMONTHDAY") || (nth != -1 && (nth < 1 || nth > 4)) || (year && !p.ContainsKey("BYMONTH")) || NoMes(start.Year, start.Month, days[0], nth) != start.Date) return null;
                    r.Unidade = year ? Repete.AnoNoDia : Repete.MesNoDia; r.Ordem = nth == -1 ? 4 : nth - 1; r.MesDoAno = start.Month;
                    return r;
            }
            return null;
        }
    }
}

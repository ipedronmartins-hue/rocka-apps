using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rocka
{
    /// <summary>
    /// "When" written the way people say it, in Portuguese or English: "amanhã às 9", "daqui a 20 minutos", "sexta à tarde",
    /// "dia 12 às 18h30", "todos os dias às 8", "tomorrow at 7pm". Used by the Notas (a reminder typed as a sentence) and by the
    /// Cortana ("lembra-me de ligar ao Pedro amanhã às 9"). It finds the time, takes those words out of the text, and leaves the rest.
    /// Pure code (no Windows API), so it can be tested on the PC.
    /// </summary>
    public sealed class Quando
    {
        /// <summary>The text without the words of time ("ligar ao Pedro").</summary>
        public string Text = string.Empty;
        /// <summary>The moment, local time; null when the sentence names none.</summary>
        public DateTime? When;
        /// <summary>0 never, 1 every day, 2 every week.</summary>
        public int Repeat;

        public const int Never = 0, Daily = 1, Weekly = 2;

        // ---- the words, with no accents and in lower case (the sentence is folded the same way, letter by letter) ----

        private static readonly string[] Months = { "janeiro", "fevereiro", "marco", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro" };
        private static readonly string[] MonthsEn = { "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december" };
        // Sunday first, as DayOfWeek counts
        private static readonly string[][] Days =
        {
            new[] { "domingo", "sunday" }, new[] { "segunda", "monday" }, new[] { "terca", "tuesday" }, new[] { "quarta", "wednesday" },
            new[] { "quinta", "thursday" }, new[] { "sexta", "friday" }, new[] { "sabado", "saturday" },
        };
        private static readonly Dictionary<string, int> Numbers = new Dictionary<string, int>
        {
            { "um", 1 }, { "uma", 1 }, { "dois", 2 }, { "duas", 2 }, { "tres", 3 }, { "quatro", 4 }, { "cinco", 5 }, { "seis", 6 }, { "sete", 7 },
            { "oito", 8 }, { "nove", 9 }, { "dez", 10 }, { "onze", 11 }, { "doze", 12 }, { "quinze", 15 }, { "vinte", 20 }, { "trinta", 30 },
            { "quarenta", 40 }, { "one", 1 }, { "two", 2 }, { "three", 3 }, { "four", 4 }, { "five", 5 }, { "six", 6 }, { "seven", 7 },
            { "eight", 8 }, { "nine", 9 }, { "ten", 10 }, { "eleven", 11 }, { "twelve", 12 }, { "fifteen", 15 }, { "twenty", 20 }, { "thirty", 30 },
            { "an", 1 }, { "a", 1 },
        };

        private const string Num = @"(\d{1,3}|um|uma|dois|duas|tres|quatro|cinco|seis|sete|oito|nove|dez|onze|doze|quinze|vinte|trinta|quarenta|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|fifteen|twenty|thirty|an|a)";
        private const string HourWord = @"(\d{1,2}|uma|duas|tres|quatro|cinco|seis|sete|oito|nove|dez|onze|doze|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)";
        private const string DayPart = @"(?:\s+(?:da|de|of the|in the)\s+(manha|tarde|noite|madrugada|morning|afternoon|evening|night))?";

        private static readonly Regex Relative = new Regex(@"\b(?:daqui a|daqui|dentro de|em|in)\s+(meia hora|half an hour|" + Num + @"\s*(minutos?|mins?|m|horas?|h|dias?|semanas?|minutes?|hours?|hrs?|days?|weeks?)(?:\s+e\s+meia)?)\b", RegexOptions.CultureInvariant);
        private static readonly Regex DailyRx = new Regex(@"\b(?:todos os dias|todas as manhas|todas as noites|diariamente|cada dia|every day|everyday|daily)\b", RegexOptions.CultureInvariant);
        private static readonly Regex WeeklyOn = new Regex(@"\b(?:todas as|todos os|todas|todos|cada|every)\s+(segundas?|tercas?|quartas?|quintas?|sextas?|sabados?|domingos?|mondays?|tuesdays?|wednesdays?|thursdays?|fridays?|saturdays?|sundays?)(?:-feiras?)?\b", RegexOptions.CultureInvariant);
        private static readonly Regex WeeklyRx = new Regex(@"\b(?:todas as semanas|semanalmente|cada semana|every week|weekly)\b", RegexOptions.CultureInvariant);
        private static readonly Regex DayWord = new Regex(@"\b(?:(depois de amanha|day after tomorrow)|(amanha|tomorrow)|(hoje|today|tonight|esta noite|logo a noite))\b", RegexOptions.CultureInvariant);
        private static readonly Regex Weekday = new Regex(@"\b(?:(?:na|no|nesta|neste|esta|este|proxima|proximo|on|next|this)\s+)?(?:(proxima|proximo|next)\s+)?(segunda|terca|quarta|quinta|sexta|sabado|domingo|monday|tuesday|wednesday|thursday|friday|saturday|sunday)(?:-feira)?\b", RegexOptions.CultureInvariant);
        private static readonly Regex DateNum = new Regex(@"\b(?:(?:no |a |em |on )?dia\s+)?(\d{1,2})[/.-](\d{1,2})(?:[/.-](\d{2,4}))?\b", RegexOptions.CultureInvariant);
        private static readonly Regex DateWords = new Regex(@"\b(?:(?:no |a |em |on )?dia\s+)?(\d{1,2})\s+de\s+(janeiro|fevereiro|marco|abril|maio|junho|julho|agosto|setembro|outubro|novembro|dezembro)\b|\b(?:on\s+)?(january|february|march|april|may|june|july|august|september|october|november|december)\s+(\d{1,2})(?:st|nd|rd|th)?\b", RegexOptions.CultureInvariant);
        private static readonly Regex DayOnly = new Regex(@"\b(?:no |a |em |on )?dia\s+(\d{1,2})\b", RegexOptions.CultureInvariant);
        private static readonly Regex Noon = new Regex(@"\b(?:ao |a |at )?(meio[- ]dia|noon|meia[- ]noite|midnight)\b", RegexOptions.CultureInvariant);
        // "às 9", "pelas 18h30", "at 7pm", "às nove da noite"; a bare number only with h, :, am or pm ("comprar 2 pacotes" keeps its 2)
        private static readonly Regex TimeAfterWord = new Regex(@"\b(?:as|a|pelas|pela|para as|at|by|@)\s+" + HourWord + @"(?:\s*[:h]\s*(\d{2})|\s+e\s+(meia|um quarto|quinze|trinta|vinte|dez|cinco|quarenta)|\s+(?:menos)\s+(um quarto|quinze|dez|cinco|vinte))?(?:\s*(?:h|horas|hrs|o'?clock)\b)?(?:\s*(am|pm)\b)?" + DayPart + @"(?![\d/])", RegexOptions.CultureInvariant);
        private static readonly Regex TimeBare = new Regex(@"\b(\d{1,2})(?:\s*[:h]\s*(\d{2})\b|\s*(?:h|horas)\b|\s*(am|pm)\b)" + DayPart, RegexOptions.CultureInvariant);
        // a part of the day; a meal only with its little word ("ao jantar"), or "jantar com a Ana" would lose its dinner
        private static readonly Regex PartOfDay = new Regex(@"\b(?:(?:de|a|ao|pela|durante a|in the|this)\s+)?(manha|tarde|noite|morning|afternoon|evening|night)\b|\b(?:ao|a hora do|a hora de|para o|at|for)\s+(almoco|jantar|lunch|dinner)\b", RegexOptions.CultureInvariant);

        /// <summary>Reads the time in a sentence. <paramref name="now"/> is the local time to count from.</summary>
        public static Quando Parse(string sentence, DateTime now)
        {
            Quando q = new Quando();
            string original = sentence ?? string.Empty;
            string t = Fold(original);
            bool[] used = new bool[t.Length];

            DateTime? date = null;       // the day
            int hour = -1, minute = 0;   // the hour, when said
            bool weekdaySaid = false;
            TimeSpan? relative = null;
            int part = -1;               // a part of the day said without an hour: the hour it means

            Match m;
            // repetition first: "todas as segundas" must not also be read as "next Monday"
            if ((m = DailyRx.Match(t)).Success) { q.Repeat = Daily; Take(used, m); }
            else if ((m = WeeklyOn.Match(t)).Success)
            {
                q.Repeat = Weekly;
                Take(used, m);
                int d = DayIndex(m.Groups[1].Value);
                if (d >= 0) { date = NextWeekday(now.Date, d, true); weekdaySaid = true; }
            }
            else if ((m = WeeklyRx.Match(t)).Success) { q.Repeat = Weekly; Take(used, m); }

            if ((m = Relative.Match(t)).Success && Free(used, m))
            {
                relative = RelativeSpan(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
                if (relative != null) Take(used, m);
            }

            if (relative == null)
            {
                if ((m = DayWord.Match(t)).Success && Free(used, m))
                {
                    Take(used, m);
                    if (m.Groups[1].Success) date = now.Date.AddDays(2);
                    else if (m.Groups[2].Success) date = now.Date.AddDays(1);
                    else
                    {
                        date = now.Date;
                        string w = m.Value.Trim();
                        if (w == "tonight" || w.Contains("noite")) part = 21;
                    }
                }
                if (date == null && (m = DateWords.Match(t)).Success && Free(used, m))
                {
                    int day, month;
                    if (m.Groups[1].Success) { day = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); month = Array.IndexOf(Months, m.Groups[2].Value) + 1; }
                    else { day = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture); month = Array.IndexOf(MonthsEn, m.Groups[3].Value) + 1; }
                    DateTime? d = MakeDate(now, day, month, -1);
                    if (d != null) { date = d; Take(used, m); }
                }
                if (date == null && (m = DateNum.Match(t)).Success && Free(used, m))
                {
                    int day = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), month = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    int year = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : -1;
                    if (year >= 0 && year < 100) year += 2000;
                    DateTime? d = MakeDate(now, day, month, year);
                    if (d != null) { date = d; Take(used, m); }
                }
                if (date == null && (m = Weekday.Match(t)).Success && Free(used, m))
                {
                    int d = DayIndex(m.Groups[2].Value);
                    if (d >= 0) { date = NextWeekday(now.Date, d, m.Groups[1].Success); weekdaySaid = true; Take(used, m); }
                }
                if (date == null && (m = DayOnly.Match(t)).Success && Free(used, m))
                {
                    int day = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (day >= 1 && day <= 31)
                    {
                        DateTime first = new DateTime(now.Year, now.Month, 1);
                        for (int k = 0; k < 13 && date == null; k++)
                        {
                            DateTime mo = first.AddMonths(k);
                            if (day <= DateTime.DaysInMonth(mo.Year, mo.Month) && new DateTime(mo.Year, mo.Month, day) >= now.Date) date = new DateTime(mo.Year, mo.Month, day);
                        }
                        if (date != null) Take(used, m);
                    }
                }

                // the hour
                if ((m = Noon.Match(t)).Success && Free(used, m))
                {
                    string w = m.Groups[1].Value;
                    hour = w.StartsWith("meio") || w == "noon" ? 12 : 0;
                    Take(used, m);
                }
                else if ((m = TimeAfterWord.Match(t)).Success && Free(used, m) && ReadTime(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value, m.Groups[6].Value, out hour, out minute))
                {
                    // "a" alone is too common ("ir a 3 sítios"): only with hours, minutes, am/pm or a part of the day
                    bool plainA = Regex.IsMatch(m.Value, @"^\s*a\s");
                    if (plainA && !m.Groups[2].Success && !m.Groups[5].Success && !m.Groups[6].Success && !Regex.IsMatch(m.Value, @"(h|horas)\s*$") && date == null && q.Repeat == Never) hour = -1;
                    else Take(used, m);
                }
                else if ((m = TimeBare.Match(t)).Success && Free(used, m) && ReadTime(m.Groups[1].Value, m.Groups[2].Value, string.Empty, string.Empty, m.Groups[3].Value, m.Groups[4].Value, out hour, out minute))
                    Take(used, m);

                if ((m = PartOfDay.Match(t)).Success && Free(used, m) && (hour >= 0 || date != null || q.Repeat != Never || m.Groups[2].Success || Regex.IsMatch(m.Value, @"^(de|a|ao|pela|durante a|in the|this)\s")))
                {
                    string w = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                    int ph = w == "manha" || w == "morning" ? 9 : w == "almoco" || w == "lunch" ? 13 : w == "tarde" || w == "afternoon" ? 15 : w == "jantar" || w == "dinner" ? 20 : 21;
                    if (hour < 0) part = ph;
                    else if (hour < 12 && ph >= 15) hour += 12;   // "às 8 ... à noite"
                    Take(used, m);
                }
            }

            // put it together
            if (relative != null) q.When = Trim(now + relative.Value);
            else if (date != null || hour >= 0 || part >= 0 || q.Repeat != Never)
            {
                int h = hour >= 0 ? hour : part >= 0 ? part : 9;
                DateTime day = date ?? now.Date;
                DateTime at = day.AddHours(h).AddMinutes(hour >= 0 ? minute : 0);
                if (date == null && at <= now)
                {
                    // an hour alone that has passed today: "às 9" said at 10 is tomorrow; "à tarde" said at 16 is now plus an hour
                    if (hour < 0 && part >= 0 && now.Hour < part + 4) at = Trim(now.AddHours(1));
                    else at = at.AddDays(1);
                }
                else if (date != null && at <= now && !weekdaySaid && date.Value == now.Date && hour < 0) at = Trim(now.AddHours(1));
                if (weekdaySaid && at <= now) at = at.AddDays(7);   // "sexta às 9" said on Friday at 10: next Friday
                q.When = at;
            }

            q.Text = Tidy(original, used);
            return q;
        }

        /// <summary>The next moment of a reminder that repeats, after <paramref name="now"/>.</summary>
        public static DateTime Next(DateTime when, int repeat, DateTime now)
        {
            if (repeat == Never || when > now) return when;
            int step = repeat == Weekly ? 7 : 1;
            int jumps = (int)Math.Ceiling((now - when).TotalDays / step);
            DateTime next = when.AddDays(Math.Max(1, jumps) * step);
            while (next <= now) next = next.AddDays(step);
            return next;
        }

        /// <summary>An app with more languages puts here how it says the English words of Say and Speak, and the names of its days.</summary>
        public static Func<string, string> Words;
        public static Func<CultureInfo> Calendar;
        private static string W(string en) { return Words == null ? en : Words(en); }
        private static CultureInfo Names(bool pt) { return pt ? new CultureInfo("pt-PT") : Calendar == null ? new CultureInfo("en-GB") : Calendar(); }

        /// <summary>A moment said short: "hoje 09:00", "amanhã 18:30", "sex 12 dez 10:00".</summary>
        public static string Say(DateTime when, DateTime now, bool pt)
        {
            string hm = when.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (when.Date == now.Date) return (pt ? "hoje" : W("today")) + " " + hm;
            if (when.Date == now.Date.AddDays(1)) return (pt ? "amanhã" : W("tomorrow")) + " " + hm;
            if (when.Date == now.Date.AddDays(-1)) return (pt ? "ontem" : W("yesterday")) + " " + hm;
            CultureInfo c = Names(pt);
            string day = when.ToString("ddd d MMM", c).Replace(".", string.Empty).ToLowerInvariant();
            if (when.Year != now.Year) day += " " + when.Year;
            return day + " " + hm;
        }

        /// <summary>The same moment as a full sentence, to be spoken: "amanhã às 9:00".</summary>
        public static string Speak(DateTime when, DateTime now, bool pt)
        {
            string hm = when.Minute == 0 ? when.Hour.ToString(CultureInfo.InvariantCulture) + (pt ? " horas" : string.Empty) : when.ToString("H:mm", CultureInfo.InvariantCulture);
            string at = pt ? (when.Hour == 1 ? "à " : "às ") + hm : string.Format(CultureInfo.InvariantCulture, when.Minute == 0 ? W("at {0} o'clock") : W("at {0}"), hm);
            if (when.Date == now.Date) return (pt ? "hoje" : W("today")) + " " + at;
            if (when.Date == now.Date.AddDays(1)) return (pt ? "amanhã" : W("tomorrow")) + " " + at;
            CultureInfo c = Names(pt);
            return when.ToString(pt ? "dddd, d 'de' MMMM" : "dddd d MMMM", c) + " " + at;
        }

        // ---- pieces ----

        /// <summary>Lower case without accents, one letter for one letter, so a place in it is the same place in the sentence.</summary>
        public static string Fold(string s)
        {
            StringBuilder b = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (char.IsSurrogate(c)) { b.Append(c); continue; }   // an emoji half: Normalize would throw on it alone
                string d = c.ToString().Normalize(NormalizationForm.FormD);
                char k = d.Length > 0 ? d[0] : c;
                b.Append(char.ToLowerInvariant(k));
            }
            return b.ToString();
        }

        private static void Take(bool[] used, Match m) { for (int i = m.Index; i < m.Index + m.Length; i++) used[i] = true; }

        private static bool Free(bool[] used, Match m)
        {
            for (int i = m.Index; i < m.Index + m.Length; i++) if (used[i]) return false;
            return true;
        }

        private static int DayIndex(string w)
        {
            w = w.TrimEnd('s');
            if (w == "sabado" || w == "saturday") return 6;
            if (w == "domingo" || w == "sunday") return 0;
            for (int i = 0; i < Days.Length; i++) if (w.StartsWith(Days[i][0]) || w.StartsWith(Days[i][1].TrimEnd('s'))) return i;
            return -1;
        }

        // the next such day; today counts only when it was not said as "next"
        private static DateTime NextWeekday(DateTime today, int day, bool next)
        {
            int ahead = (day - (int)today.DayOfWeek + 7) % 7;
            if (ahead == 0 && next) ahead = 7;
            return today.AddDays(ahead);
        }

        private static DateTime? MakeDate(DateTime now, int day, int month, int year)
        {
            if (month < 1 || month > 12 || day < 1) return null;
            int y = year > 0 ? year : now.Year;
            if (day > DateTime.DaysInMonth(y, month)) return null;
            DateTime d = new DateTime(y, month, day);
            if (year <= 0 && d < now.Date) d = d.AddYears(1);
            return d;
        }

        private static int Number(string w)
        {
            int n;
            if (int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return n;
            return Numbers.TryGetValue(w, out n) ? n : -1;
        }

        private static TimeSpan? RelativeSpan(string all, string count, string unit)
        {
            if (all.StartsWith("meia hora") || all.StartsWith("half an hour")) return TimeSpan.FromMinutes(30);
            int n = Number(count);
            if (n <= 0) return null;
            bool half = all.EndsWith("e meia");
            if (unit.StartsWith("m") && !unit.StartsWith("mo")) return TimeSpan.FromMinutes(n);
            if (unit.StartsWith("h")) return TimeSpan.FromMinutes(n * 60 + (half ? 30 : 0));
            if (unit.StartsWith("d")) return TimeSpan.FromDays(n);
            if (unit.StartsWith("s") || unit.StartsWith("w")) return TimeSpan.FromDays(7 * n);
            return null;
        }

        private static bool ReadTime(string h, string mm, string plus, string minus, string ampm, string part, out int hour, out int minute)
        {
            hour = Number(h);
            minute = 0;
            if (hour < 0 || hour > 23) { hour = -1; return false; }
            if (!string.IsNullOrEmpty(mm)) minute = int.Parse(mm, CultureInfo.InvariantCulture);
            else if (!string.IsNullOrEmpty(plus)) minute = plus == "meia" || plus == "trinta" ? 30 : plus == "um quarto" || plus == "quinze" ? 15 : plus == "quarenta" ? 40 : Number(plus);
            else if (!string.IsNullOrEmpty(minus))
            {
                int less = minus == "um quarto" || minus == "quinze" ? 15 : Number(minus);
                hour = (hour + 23) % 24;
                minute = 60 - less;
            }
            if (minute < 0 || minute > 59) { hour = -1; return false; }
            if (ampm == "pm" && hour < 12) hour += 12;
            if (ampm == "am" && hour == 12) hour = 0;
            if (string.IsNullOrEmpty(ampm) && !string.IsNullOrEmpty(part))
            {
                if ((part == "tarde" || part == "noite" || part == "afternoon" || part == "evening" || part == "night") && hour < 12) hour += 12;
                if ((part == "noite" || part == "night") && hour == 24) hour = 0;
            }
            // "às 3" means the afternoon: no one sets a reminder for 3 in the morning without saying so
            else if (string.IsNullOrEmpty(ampm) && string.IsNullOrEmpty(mm) && hour >= 1 && hour <= 6) hour += 12;
            return true;
        }

        private static DateTime Trim(DateTime d) { return new DateTime(d.Year, d.Month, d.Day, d.Hour, d.Minute, 0); }

        // the sentence without the words that were read, and without the little words left hanging ("de", "às", a comma)
        private static string Tidy(string original, bool[] used)
        {
            StringBuilder b = new StringBuilder(original.Length);
            for (int i = 0; i < original.Length; i++) b.Append(used[i] ? ' ' : original[i]);
            string s = Regex.Replace(b.ToString(), @"\s+", " ").Trim();
            string[] hang = { "de", "do", "da", "para", "pra", "as", "às", "a", "à", "e", "no", "na", "em", "on", "at", "by", "for", "and", "the", ",", "-", "que" };
            bool changed = true;
            while (changed && s.Length > 0)
            {
                changed = false;
                foreach (string w in hang)
                {
                    if (s.EndsWith(" " + w, StringComparison.OrdinalIgnoreCase) || s.Equals(w, StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - w.Length).TrimEnd(' ', ','); changed = true; }
                    if (s.StartsWith(w + " ", StringComparison.OrdinalIgnoreCase) && (w == "," || w == "-" || w == "e" || w == "and" || w == "que")) { s = s.Substring(w.Length).TrimStart(' ', ','); changed = true; }
                }
            }
            s = Regex.Replace(s, @"\s+([,.!?])", "$1").Trim(' ', ',', ';', '-');
            if (s.Length > 0) s = char.ToUpper(s[0]) + s.Substring(1);
            return s;
        }
    }
}

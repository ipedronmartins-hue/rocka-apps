using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;

namespace Noticias
{
    /// <summary>One match: from ESPN's scoreboard (the big competitions) or from a club's own calendar (.ics).</summary>
    public sealed class Jogo
    {
        public string Competition = string.Empty;
        public string Home = string.Empty;
        public string Away = string.Empty;
        public string HomeScore = string.Empty;
        public string AwayScore = string.Empty;
        public string State = "pre";          // pre, in, post
        public string Clock = string.Empty;
        public string Note = string.Empty;    // adiado, intervalo...
        public string Where = string.Empty;
        public string Link = string.Empty;
        public string Title = string.Empty;   // a calendar's own words, when it does not say who plays whom
        public DateTimeOffset Start;

        public bool Done { get { return State == "post"; } }

        /// <summary>One line, for the tile, the lock screen and the Cortana: "FC Porto 2–1 Benfica · fim", "Porto – Braga · sáb 20:30".</summary>
        public string Line(DateTime now)
        {
            string who = Home.Length > 0 && Away.Length > 0 ? Home + " – " + Away : Title;
            if (State == "in") return Home + " " + HomeScore + "–" + AwayScore + " " + Away + " · " + (Note.Length > 0 ? Note : Clock);
            if (State == "post" && HomeScore.Length > 0) return Home + " " + HomeScore + "–" + AwayScore + " " + Away + " · " + (Start.LocalDateTime.Date == now.Date ? "fim" : When(now));
            return who + " · " + (Note.Length > 0 ? Note : When(now));
        }

        /// <summary>"hoje 20:30", "amanhã 15:00", "sáb 13 dez 18:00".</summary>
        public string When(DateTime now)
        {
            DateTime t = Start.LocalDateTime;
            string hm = t.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (t.Date == now.Date) return "hoje " + hm;
            if (t.Date == now.Date.AddDays(1)) return "amanhã " + hm;
            if (t.Date == now.Date.AddDays(-1)) return "ontem " + hm;
            return t.ToString("ddd d MMM", new CultureInfo("pt-PT")).Replace(".", string.Empty).ToLowerInvariant() + " " + hm;
        }
    }

    /// <summary>
    /// The matches of a club: the competitions ESPN covers (Liga, Taças, UEFA) over the last and the next weeks, picked by the club's
    /// name; and, for a club ESPN does not know (a small one, the youth teams), the calendar it publishes as an .ics link.
    /// </summary>
    internal static class Jogos
    {
        // slug on ESPN and the name shown (22/12/2026: ESPN no longer has Liga 2 nor the Taça da Liga)
        public static readonly string[][] Competitions =
        {
            new[] { "por.1", "Liga Portugal" },
            new[] { "por.taca.portugal", "Taça de Portugal" },
            new[] { "uefa.champions", "Liga dos Campeões" },
            new[] { "uefa.europa", "Liga Europa" },
            new[] { "uefa.europa.conf", "Liga Conferência" },
        };

        /// <summary>Today's matches of the Portuguese competitions and the UEFA ones, live first. A competition that did not answer
        /// keeps its matches of today; null when nobody answered, or when what is missing could be all there is.</summary>
        public static async Task<List<Jogo>> TodayAsync(List<Jogo> kept)
        {
            string day = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            List<Jogo>[] all = await Task.WhenAll(Competitions.Select(c => BoardAsync(c[0], c[1], day)));
            if (all.All(l => l == null)) return null;   // nobody answered: that is not "no matches"
            List<Jogo> list = new List<Jogo>();
            for (int i = 0; i < all.Length; i++)
                list.AddRange(all[i] ?? StillGood(kept, Competitions[i][1]).Where(j => j.Start.LocalDateTime.Date == DateTime.Today).ToList());
            if (list.Count == 0 && all.Any(l => l == null)) return null;
            return list.OrderBy(j => j.State == "in" ? 0 : j.State == "pre" ? 1 : 2).ThenBy(j => j.Start).ToList();
        }

        // what was kept of a competition, without a match "on now" that ended long ago
        private static IEnumerable<Jogo> StillGood(List<Jogo> kept, string competition)
        {
            return kept.Where(j => j.Competition == competition && !(j.State == "in" && j.Start < DateTimeOffset.Now.AddHours(-3)));
        }

        /// <summary>A club's matches from 14 days back to 21 ahead, in every competition above. One that did not answer keeps its matches of <paramref name="kept"/>;
        /// null when nothing at all answered.</summary>
        public static async Task<List<Jogo>> ClubAsync(Clube club, List<Jogo> kept)
        {
            List<Jogo> list = new List<Jogo>();
            bool asked = false, answered = false;
            if (club.Espn.Length > 0)
            {
                // ESPN no longer takes a range of days (it answers 400), only a day or a month
                DateTime from = DateTime.Now.AddDays(-14), to = DateTime.Now.AddDays(21);
                string[] months = new[] { from, DateTime.Now, to }.Select(d => d.ToString("yyyyMM", CultureInfo.InvariantCulture)).Distinct().ToArray();
                asked = true;
                List<Jogo>[][] boards = await Task.WhenAll(Competitions.Select(c => Task.WhenAll(months.Select(m => MonthAsync(c[0], c[1], m)))));
                for (int i = 0; i < Competitions.Length; i++)
                {
                    List<Jogo>[] all = boards[i];
                    if (all.Any(l => l == null)) { list.AddRange(StillGood(kept, Competitions[i][1]).Where(j => j.Start > from && j.Start < to)); continue; }
                    answered = true;
                    list.AddRange(all.SelectMany(l => l).Where(j => j.Start > from && j.Start < to && (club.Plays(j.Home) || club.Plays(j.Away))));
                }
            }
            foreach (string ics in club.Calendars)
            {
                asked = true;
                try { list.AddRange(Calendar(await Feeds.GetAsync(ics, 12), club)); answered = true; }
                catch (Exception) { list.AddRange(StillGood(kept, club.Name)); }
            }
            if (asked && !answered) return null;
            // the same match from two places once
            return list.GroupBy(j => j.Start.ToUnixTimeSeconds() / 600 + "|" + (j.Home + j.Title).ToLowerInvariant()).Select(g => g.First()).OrderBy(j => j.Start).ToList();
        }

        // a month is some 200 KB for all: the clubs followed ask for the same ones, so an answer serves them all for half a minute
        private static readonly Dictionary<string, Tuple<DateTime, Task<List<Jogo>>>> Months = new Dictionary<string, Tuple<DateTime, Task<List<Jogo>>>>();

        private static Task<List<Jogo>> MonthAsync(string slug, string name, string month)
        {
            Tuple<DateTime, Task<List<Jogo>>> kept;
            if (Months.TryGetValue(slug + month, out kept) && DateTime.UtcNow - kept.Item1 < TimeSpan.FromSeconds(30) && !(kept.Item2.IsCompleted && kept.Item2.Result == null)) return kept.Item2;
            Task<List<Jogo>> ask = BoardAsync(slug, name, month);
            Months[slug + month] = Tuple.Create(DateTime.UtcNow, ask);
            return ask;
        }

        // null when it did not answer; read away from the screen (a month is hundreds of KB)
        private static async Task<List<Jogo>> BoardAsync(string slug, string name, string dates)
        {
            try
            {
                string json = await Feeds.GetAsync("https://site.api.espn.com/apis/site/v2/sports/soccer/" + slug + "/scoreboard?limit=300&dates=" + dates, 15);
                return await Task.Run(() => Board(json, name));
            }
            catch (Exception) { return null; }
        }

        private static List<Jogo> Board(string json, string name)
        {
            List<Jogo> rows = new List<Jogo>();
            JsonObject root = JsonObject.Parse(json);
            {
                foreach (IJsonValue ev in root.GetNamedArray("events", new JsonArray()))
                {
                    JsonObject e = ev.GetObject();
                    JsonObject type = e.GetNamedObject("status").GetNamedObject("type");
                    Jogo j = new Jogo { Competition = name, State = type.GetNamedString("state", "pre"), Clock = e.GetNamedObject("status").GetNamedString("displayClock", string.Empty) };
                    DateTimeOffset when;
                    if (DateTimeOffset.TryParse(e.GetNamedString("date", string.Empty), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out when)) j.Start = when;
                    string typeName = type.GetNamedString("name", string.Empty), shortDetail = type.GetNamedString("shortDetail", string.Empty);
                    if (typeName.Contains("POSTPONED")) j.Note = "adiado";
                    else if (typeName.Contains("CANCEL")) j.Note = "cancelado";
                    else if (typeName.Contains("HALFTIME") || shortDetail == "HT") j.Note = "intervalo";
                    JsonObject comp = e.GetNamedArray("competitions").GetObjectAt(0);
                    foreach (IJsonValue cv in comp.GetNamedArray("competitors", new JsonArray()))
                    {
                        JsonObject c = cv.GetObject();
                        JsonObject team = c.GetNamedObject("team");
                        string teamName = team.GetNamedString("shortDisplayName", team.GetNamedString("displayName", "?"));
                        if (c.GetNamedString("homeAway", string.Empty) == "home") { j.Home = teamName; j.HomeScore = c.GetNamedString("score", string.Empty); }
                        else { j.Away = teamName; j.AwayScore = c.GetNamedString("score", string.Empty); }
                    }
                    if (comp.ContainsKey("venue")) j.Where = comp.GetNamedObject("venue").GetNamedString("fullName", string.Empty);
                    JsonArray links = e.GetNamedArray("links", new JsonArray());
                    if (links.Count > 0) j.Link = links.GetObjectAt(0).GetNamedString("href", string.Empty);
                    rows.Add(j);
                }
            }
            return rows;
        }

        /// <summary>
        /// The events of an .ics calendar as matches. A summary written "A vs B", "A - B" or "A x B" gives the two teams, and "2-1" in it
        /// the score; anything else stays as the calendar's own words.
        /// </summary>
        internal static List<Jogo> Calendar(string ics, Clube club)
        {
            List<Jogo> list = new List<Jogo>();
            // lines folded by the format (a new line starting with a space) are one line
            string text = Regex.Replace(ics ?? string.Empty, @"\r?\n[ \t]", string.Empty);
            foreach (Match ev in Regex.Matches(text, @"BEGIN:VEVENT(.*?)END:VEVENT", RegexOptions.Singleline))
            {
                string body = ev.Groups[1].Value;
                string summary = Field(body, "SUMMARY"), where = Field(body, "LOCATION");
                DateTimeOffset? start = Moment(body, "DTSTART");
                if (start == null || summary.Length == 0) continue;
                Jogo j = new Jogo { Competition = club.Name, Title = summary, Where = where, Start = start.Value, State = start.Value < DateTimeOffset.Now.AddHours(-2) ? "post" : "pre" };
                Match vs = Regex.Match(summary, @"^(.+?)\s+(?:vs\.?|v|x|-|–)\s+(.+?)$", RegexOptions.IgnoreCase);
                if (vs.Success)
                {
                    j.Home = vs.Groups[1].Value.Trim();
                    j.Away = vs.Groups[2].Value.Trim();
                    Match home = Regex.Match(j.Home, @"^(.*?)\s+(\d{1,2})$"), away = Regex.Match(j.Away, @"^(\d{1,2})\s+(.*)$");
                    if (home.Success && away.Success) { j.Home = home.Groups[1].Value; j.HomeScore = home.Groups[2].Value; j.Away = away.Groups[2].Value; j.AwayScore = away.Groups[1].Value; }
                }
                list.Add(j);
            }
            return list;
        }

        private static string Field(string body, string name)
        {
            Match m = Regex.Match(body, @"^" + name + @"(?:;[^:\r\n]*)?:(.*)$", RegexOptions.Multiline);
            if (!m.Success) return string.Empty;
            return m.Groups[1].Value.Trim().Replace("\\,", ",").Replace("\\;", ";").Replace("\\n", " ").Replace("\\N", " ").Replace("\\\\", "\\");
        }

        private static DateTimeOffset? Moment(string body, string name)
        {
            Match m = Regex.Match(body, @"^" + name + @"((?:;[^:\r\n]*)?):(\d{8})(?:T(\d{6})(Z?))?", RegexOptions.Multiline);
            if (!m.Success) return null;
            DateTime d;
            if (!DateTime.TryParseExact(m.Groups[2].Value + (m.Groups[3].Success ? m.Groups[3].Value : "000000"), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return null;
            if (m.Groups[4].Value == "Z") return new DateTimeOffset(d, TimeSpan.Zero);
            // a time with no zone, or with the zone of here (Europe/Lisbon): the phone's own local time
            return new DateTimeOffset(d, TimeZoneInfo.Local.GetUtcOffset(d));
        }
    }
}

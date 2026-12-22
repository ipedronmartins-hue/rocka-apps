using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.Web.Http;

namespace Cortana
{
    // one match, or the heading of a league, as a row of the list: Flashscore-style, grouped by competition
    public sealed class GameRow
    {
        public bool IsHeader { get; set; }
        public string League { get; set; }
        public string Home { get; set; }
        public string Away { get; set; }
        public string HomeLogo { get; set; }
        public string AwayLogo { get; set; }
        public string HomeScore { get; set; }
        public string AwayScore { get; set; }
        public string State { get; set; }       // pre, in, post
        public string Clock { get; set; }
        public string Note { get; set; }        // adiado, intervalo...
        public string Link { get; set; }
        public DateTimeOffset Start { get; set; }
        public bool Big { get; set; }

        public Visibility HeaderVisibility { get { return IsHeader ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility RowVisibility { get { return IsHeader ? Visibility.Collapsed : Visibility.Visible; } }
        public bool Live { get { return State == "in"; } }
        public Visibility ScoreVisibility { get { return State == "pre" || !string.IsNullOrEmpty(Note) && State != "in" ? Visibility.Collapsed : Visibility.Visible; } }

        // the first column: the hour before it starts, the minute while it is on, the word "fim" after
        public string TimeText
        {
            get
            {
                if (!string.IsNullOrEmpty(Note)) return Note;
                if (State == "in") return Clock;
                if (State == "post") return L.T("fim", "FT");
                return Start.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
        }

        public Brush TimeBrush
        {
            get { return new SolidColorBrush(State == "in" ? Color.FromArgb(255, 255, 82, 82) : State == "post" ? Color.FromArgb(255, 154, 154, 160) : Color.FromArgb(255, 0, 120, 215)); }
        }

        public Brush ScoreBrush { get { return (Brush)Windows.UI.Xaml.Application.Current.Resources[State == "in" ? "RkInk" : "RkMuted"]; } }
        public FontWeight HomeWeight { get { return Big && IsBig(Home) ? FontWeights.SemiBold : FontWeights.Normal; } }
        public FontWeight AwayWeight { get { return Big && IsBig(Away) ? FontWeights.SemiBold : FontWeights.Normal; } }

        // the three big Portuguese clubs and Braga stand out
        internal static bool IsBig(string team)
        {
            if (Profile.CountryCode != "PT") return false;
            string t = (team ?? string.Empty).ToLowerInvariant();
            return t.Contains("benfica") || t.Contains("porto") && !t.Contains("portimon") || t.Contains("sporting") && !t.Contains("braga") || t == "braga" || t.StartsWith("sc braga", StringComparison.Ordinal);
        }
    }

    internal static class Games
    {
        // slug on the service, the name shown, and whether the league is Portuguese (it goes first and counts for the tile)
        // the country's own leagues come first and count for the tile; then the big European ones
        private static readonly Dictionary<string, string[][]> Home = new Dictionary<string, string[][]>
        {
            { "PT", new[] { new[] { "por.1", "Liga Portugal" }, new[] { "por.taca.portugal", L.T("Taça de Portugal", "Portuguese Cup") } } },
            { "BR", new[] { new[] { "bra.1", "Brasileirão" }, new[] { "bra.copa_do_brazil", "Copa do Brasil" }, new[] { "conmebol.libertadores", "Libertadores" } } },
            { "ES", new[] { new[] { "esp.1", "La Liga" }, new[] { "esp.copa_del_rey", "Copa del Rey" } } },
            { "FR", new[] { new[] { "fra.1", "Ligue 1" }, new[] { "fra.coupe_de_france", "Coupe de France" } } },
            { "GB", new[] { new[] { "eng.1", "Premier League" }, new[] { "eng.2", "Championship" }, new[] { "eng.fa", "FA Cup" }, new[] { "sco.1", "Scottish Premiership" } } },
            { "US", new[] { new[] { "usa.1", "MLS" }, new[] { "mex.1", "Liga MX" } } },
            { "DE", new[] { new[] { "ger.1", "Bundesliga" }, new[] { "ger.2", "2. Bundesliga" }, new[] { "ger.dfb_pokal", "DFB-Pokal" } } },
            { "IT", new[] { new[] { "ita.1", "Serie A" }, new[] { "ita.coppa_italia", "Coppa Italia" } } },
            { "UA", new[] { new[] { "ukr.1", L.T("Liga ucraniana", "Ukrainian Premier League") } } }
        };

        private static string[][] Leagues
        {
            get
            {
                string[][] home;
                if (!Home.TryGetValue(Profile.CountryCode ?? string.Empty, out home)) home = new string[0][];
                List<string[]> list = home.Select(h => new[] { h[0], h[1], "1" }).ToList();
                foreach (string[] l in Abroad) if (!list.Any(x => x[0] == l[0])) list.Add(l);
                return list.ToArray();
            }
        }

        private static readonly string[][] Abroad =
        {
            new[] { "uefa.champions", L.T("Liga dos Campeões", "Champions League"), "0" },
            new[] { "uefa.europa", L.T("Liga Europa", "Europa League"), "0" },
            new[] { "uefa.europa.conf", L.T("Liga Conferência", "Conference League"), "0" },
            new[] { "eng.1", "Premier League", "0" },
            new[] { "esp.1", "La Liga", "0" },
            new[] { "ita.1", "Serie A", "0" },
            new[] { "ger.1", "Bundesliga", "0" },
            new[] { "fra.1", "Ligue 1", "0" },
            new[] { "uefa.nations", L.T("Liga das Nações", "Nations League"), "0" },
            new[] { "fifa.worldq.uefa", L.T("Qualificação do Mundial", "World Cup qualifiers"), "0" },
            new[] { "fifa.friendly", L.T("Particulares", "Friendlies"), "0" }
        };

        private static readonly HttpClient Http = new HttpClient();

        private static async Task<List<GameRow>> OneAsync(string slug, string name, bool portuguese, string date)
        {
            List<GameRow> rows = new List<GameRow>();
            try
            {
                using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(12)))
                {
                    HttpResponseMessage r = await Http.GetAsync(new Uri("https://site.api.espn.com/apis/site/v2/sports/soccer/" + slug + "/scoreboard?dates=" + date)).AsTask(cts.Token);
                    r.EnsureSuccessStatusCode();
                    JsonObject root = JsonObject.Parse(await r.Content.ReadAsStringAsync());
                    if (!root.ContainsKey("events")) return rows;
                    foreach (IJsonValue ev in root.GetNamedArray("events"))
                    {
                        JsonObject e = ev.GetObject();
                        JsonObject status = e.GetNamedObject("status");
                        JsonObject type = status.GetNamedObject("type");
                        JsonObject comp = e.GetNamedArray("competitions").GetObjectAt(0);
                        GameRow row = new GameRow { League = name, State = type.GetNamedString("state", "pre"), Clock = status.GetNamedString("displayClock", string.Empty), Big = portuguese || slug.StartsWith("uefa", StringComparison.Ordinal) };
                        DateTimeOffset when;
                        if (DateTimeOffset.TryParse(e.GetNamedString("date", string.Empty), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out when)) row.Start = when;
                        string typeName = type.GetNamedString("name", string.Empty);
                        string shortDetail = type.GetNamedString("shortDetail", string.Empty);
                        if (typeName.Contains("POSTPONED")) row.Note = L.T("adiado", "postponed");
                        else if (typeName.Contains("CANCEL")) row.Note = L.T("cancelado", "cancelled");
                        else if (typeName.Contains("HALFTIME") || shortDetail == "HT") row.Note = L.T("intervalo", "half-time");
                        else if (typeName.Contains("DELAY") || typeName.Contains("SUSPEND")) row.Note = L.T("interrompido", "suspended");
                        foreach (IJsonValue cv in comp.GetNamedArray("competitors"))
                        {
                            JsonObject c = cv.GetObject();
                            JsonObject team = c.GetNamedObject("team");
                            bool home = c.GetNamedString("homeAway", string.Empty) == "home";
                            string teamName = team.GetNamedString("shortDisplayName", team.GetNamedString("displayName", "?"));
                            string logo = team.GetNamedString("logo", string.Empty);
                            string score = c.GetNamedString("score", string.Empty);
                            if (home) { row.Home = teamName; row.HomeLogo = logo; row.HomeScore = score; }
                            else { row.Away = teamName; row.AwayLogo = logo; row.AwayScore = score; }
                        }
                        JsonArray links = e.GetNamedArray("links", new JsonArray());
                        if (links.Count > 0) row.Link = links.GetObjectAt(0).GetNamedString("href", string.Empty);
                        rows.Add(row);
                    }
                }
            }
            catch (Exception ex) { Data.Note("jogos " + slug + ": " + ex.GetType().Name + " " + ex.Message); }
            return rows;
        }

        // today's matches of the main leagues, in groups; live matches first inside a group, then by hour
        public static async Task<List<GameRow>> TodayAsync()
        {
#if DEBUG
            await Task.CompletedTask;
            if (Leagues != null) return Fakes.Games();
#endif
            string date = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            string[][] leagues = Leagues;
            List<GameRow>[] all = await Task.WhenAll(leagues.Select(l => OneAsync(l[0], l[1], l[2] == "1", date)));
            List<GameRow> list = new List<GameRow>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Count == 0) continue;
                list.Add(new GameRow { IsHeader = true, League = leagues[i][1] });
                list.AddRange(all[i].OrderBy(g => g.State == "in" ? 0 : g.State == "pre" ? 1 : 2).ThenBy(g => g.Start));
            }
            return list;
        }

        // a few lines for the first page and the tile: what is on now, then what comes next, Portuguese leagues first
        public static List<GameRow> Highlights(List<GameRow> all, int max)
        {
            List<GameRow> games = all.Where(g => !g.IsHeader).ToList();
            return games.OrderBy(g => g.State == "in" ? 0 : g.State == "pre" ? 1 : 2).ThenBy(g => g.Big ? 0 : 1).ThenBy(g => g.Start).Take(max).ToList();
        }

        public static string Line(GameRow g)
        {
            return g.State == "pre" ? g.Home + " – " + g.Away + " · " + g.TimeText : g.Home + " " + g.HomeScore + " – " + g.AwayScore + " " + g.Away + (g.State == "in" ? " · " + g.TimeText : " · " + L.T("fim", "FT"));
        }
    }
}

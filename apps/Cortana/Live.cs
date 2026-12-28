using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Cortana
{
    // The tile and the toasts, and the task that keeps both alive every 15 minutes (the system's shortest period).
    internal static class Live
    {
        private const string TaskName = "CortanaRefresh";

        public static async Task RegisterAsync()
        {
            try
            {
                BackgroundAccessStatus status = await BackgroundExecutionManager.RequestAccessAsync();
                if (status == BackgroundAccessStatus.DeniedByUser || status == BackgroundAccessStatus.DeniedBySystemPolicy) return;
                // an update leaves the old registration pointing at the old version: registered again when the version changes
                Windows.ApplicationModel.PackageVersion pv = Windows.ApplicationModel.Package.Current.Id.Version;
                string version = pv.Major + "." + pv.Minor + "." + pv.Build + "." + pv.Revision;
                if (Data.Text("bgVersion", string.Empty) != version)
                {
                    foreach (var r in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name == TaskName).ToList()) r.Value.Unregister(true);
                    Data.SetText("bgVersion", version);
                }
                if (BackgroundTaskRegistration.AllTasks.Any(t => t.Value.Name == TaskName)) return;
                BackgroundTaskBuilder b = new BackgroundTaskBuilder { Name = TaskName };
                b.SetTrigger(new TimeTrigger(15, false));
                b.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                b.Register();
            }
            catch (Exception) { }
        }

        /// <summary>Fetches everything and leaves it for the others; true when the weather or the news came. Says something only when it is her own hour and not when another app asked.</summary>
        internal static async Task<bool> OnceAsync(bool tell)
        {
            WeatherNow w = null;
            List<Headline> news = null, sport = null;
            Task<WeatherNow> tw = Data.WeatherAsync(); Task<List<Headline>> tn = Data.FeedsAsync(Data.NewsFeeds, 30), ts = Data.FeedsAsync(Data.SportFeeds, 30);   // together: who asked is waiting
            try { w = await tw; } catch (Exception) { }
            try { news = await tn; Data.Keep("news", Data.Pack(news)); } catch (Exception) { }
            try { sport = await ts; Data.Keep("sport", Data.Pack(sport)); } catch (Exception) { }
            List<Appt> agenda = await Data.AgendaAsync(2);
            if (!tell && w == null) return false;   // asked by hand and without weather: what was there is better than a blank with the hour of now
            Tile(w, news, sport, agenda, null, await WaitingAsync());
            if (tell) { Alerts(w, news, sport, agenda); await WarningsAsync(w); }
            await ShareAsync(w, sport, agenda, tell);
            return w != null || news != null && news.Count > 0;
        }

        // one turn: fetch, redraw the tile, and say what is worth saying
        public static async Task RunAsync(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral deferral = task.GetDeferral();
            try
            {
                await OnceAsync(true);
            }
            catch (Exception) { }
            finally { deferral.Complete(); }
        }

        /// <summary>
        /// For the lock screen app, in a fixed order: [0] the weather (her word and the numbers), [1] the next appointment, [2] the club's
        /// newest headline. Title is her greeting. In the private version the appointment says only when, not what.
        /// </summary>
        public static async Task ShareAsync(WeatherNow w, List<Headline> sport, List<Appt> agenda, bool poke = true)
        {
            Rocka.Resumo r = new Rocka.Resumo { App = "cortana", Title = Persona.Greeting() };
            // her word, then the numbers on their own line: the lock screen shows the word large and the numbers under it
            string weather = w == null ? string.Empty : Persona.WeatherWord(w) + "\n" + Persona.WeatherLine(w);
            Appt next = Appt.Next(agenda);
            Headline club = sport == null ? null : sport.FirstOrDefault(Persona.IsPorto);
            string clubLine = club == null ? string.Empty : L.T("O nosso clube: ", "Our club: ") + club.Title;
            r.Lines.Add(weather); r.Lines.Add(next == null ? string.Empty : Persona.Reminder(next)); r.Lines.Add(clubLine);
            r.Private.Add(weather);
            r.Private.Add(next == null ? string.Empty : L.T("Tens um compromisso ", "You have something ") + (string.IsNullOrEmpty(next.When) ? string.Empty : (next.When.Contains(":") ? L.T("às ", "at ") : string.Empty) + next.When) + ".");
            r.Private.Add(clubLine);
            // [3] now: temperature|icon|condition|min|max|rain% ; [4] the next five days: name|icon|max|min;… (the full weather card)
            string now = w == null ? string.Empty : w.Temp + "|" + w.Glyph + "|" + w.Text + "|" + w.Min + "|" + w.Max + "|" + w.RainNext12;
            string days = w == null ? string.Empty : string.Join(";", w.Days.Take(5).Select(d => d.Name + "|" + d.Glyph + "|" + d.Max + "|" + d.Min));
            foreach (List<string> list in new[] { r.Lines, r.Private }) { list.Add(now); list.Add(days); }
            await r.WriteAsync(poke);
        }

        // ---- the tile: frames that turn, as Windows tiles do ----

        public static void Tile(WeatherNow w, List<Headline> news, List<Headline> sport, List<Appt> agenda, List<string> games = null, List<Rocka.Resumo> waiting = null)
        {
            try
            {
                TileUpdater t = TileUpdateManager.CreateTileUpdaterForApplication();
                t.EnableNotificationQueue(true);
                t.Clear();
                List<string> frames = new List<string>();
                Badge(waiting);
                if (waiting != null && waiting.Count > 0) frames.Add(WaitingFrame(waiting));
                if (w != null) frames.Add(WeatherFrame(w));
                Appt next = Appt.Next(agenda);
                if (next != null)
                    frames.Add(Frame(L.T("a seguir", "next") + (string.IsNullOrEmpty(next.When) ? string.Empty : " · " + next.When), next.Subject, next.Day + (string.IsNullOrEmpty(next.Where) ? string.Empty : " · " + next.Where), L.T("agenda", "agenda")));
                if (games != null && games.Count > 0)
                    frames.Add(Frame(L.T("futebol", "football"), games[0], games.Count > 1 ? games[1] : string.Empty, L.T("jogos", "games")));
                if (news != null) foreach (Headline h in news.Take(2)) frames.Add(Frame(h.Source, h.Title, h.Ago, L.T("notícias", "news"), h.Thumb));
                if (sport != null) foreach (Headline h in sport.Take(2)) frames.Add(Frame(h.Source, h.Title, h.Ago, L.T("desporto", "sport"), h.Thumb));
                foreach (string xml in frames.Take(5))
                {
                    XmlDocument doc = new XmlDocument();
                    doc.LoadXml(xml);
                    t.Update(new TileNotification(doc) { ExpirationTime = DateTimeOffset.Now.AddHours(3) });
                }
            }
            catch (Exception) { }
        }

        // ---- what waits in every app, on Windows' own start screen: numbers and icons only, never who or what ----

        private static readonly Dictionary<string, string> Icons = new Dictionary<string, string> { { "zap", "Zap5" }, { "gmail", "Gmail" }, { "gram", "Gram" }, { "x", "Xis" }, { "reddit", "Reddit" }, { "bluesky", "Bluesky" }, { "mastodon", "Mastodon" } };

        private static async Task<bool> ThereAsync(string scheme, string app)
        {
            try { return await Windows.System.Launcher.QueryUriSupportAsync(new Uri(scheme), Windows.System.LaunchQuerySupportType.Uri, "Rocka." + app + "_dq4cmwdyh1fdt") == Windows.System.LaunchQuerySupportStatus.Available; }
            catch (Exception) { return true; }   // cannot tell: counted
        }

        public static async Task<List<Rocka.Resumo>> WaitingAsync()
        {
#if DEBUG
            if (Rocka.Ui.Retratos.On) return Fakes.Summaries();
#endif
            try
            {
                // the folder outlives the apps: one that is gone, or silent for days, is not counted
                List<Rocka.Resumo> l = new List<Rocka.Resumo>();
                foreach (Rocka.Resumo r in await Rocka.Resumo.ReadAllAsync())
                    if (r.Count > 0 && Icons.ContainsKey(r.App) && (DateTimeOffset.UtcNow - r.Updated).TotalDays < 3
                        && (await ThereAsync("rocka-" + r.App + ":", Icons[r.App]) || r.App == "gram" && await ThereAsync("rocka-gramdirect:", "GramDirect"))) l.Add(r);   // the Ping writes in the Gram's place
                return l.OrderByDescending(r => r.Count).ToList();
            }
            catch (Exception) { return new List<Rocka.Resumo>(); }
        }

        private static void Badge(List<Rocka.Resumo> waiting)
        {
            if (waiting == null) return;
            BadgeUpdater b = BadgeUpdateManager.CreateBadgeUpdaterForApplication(); int total = waiting.Sum(r => r.Count);
            if (total == 0) { b.Clear(); return; }
            XmlDocument x = new XmlDocument(); x.LoadXml("<badge value=\"" + total + "\"/>"); b.Update(new BadgeNotification(x));
        }

        private static string WaitingFrame(List<Rocka.Resumo> waiting)
        {
            int total = waiting.Sum(r => r.Count); string kind = E(L.T("por ler", "unread")), head = E(total + " " + L.T("por ler", "unread"));
            Func<int, string> cols = most => "<group>" + string.Concat(waiting.Take(most).Select(r => "<subgroup hint-weight=\"1\"><image src=\"ms-appx:///Assets/Suite/" + Icons[r.App] + ".png\" hint-removeMargin=\"true\"/><text hint-align=\"center\" hint-style=\"body\">" + r.Count + "</text></subgroup>"))
                + string.Concat(Enumerable.Repeat("<subgroup hint-weight=\"1\"/>", Math.Max(0, most - waiting.Count))) + "</group>";
            return "<tile><visual branding=\"name\"><binding template=\"TileMedium\" displayName=\"" + kind + "\"><text hint-style=\"caption\">" + head + "</text>" + cols(3) + "</binding>"
                + "<binding template=\"TileWide\" displayName=\"" + kind + "\"><text hint-style=\"body\">" + head + "</text>" + cols(6) + "</binding>"
                + "<binding template=\"TileLarge\" displayName=\"" + kind + "\"><text hint-style=\"title\">" + head + "</text>" + cols(4) + "</binding></visual></tile>";
        }

        /// <summary>A tile of hers on Windows' start screen, that goes straight to one thing. The phone asks the person.</summary>
        public static async Task<bool> PinAsync(string id, string name, string arguments, string picture)
        {
            if (Windows.UI.StartScreen.SecondaryTile.Exists(id)) return true;
            Uri logo = new Uri("ms-appx:///Assets/" + picture);
            Windows.UI.StartScreen.SecondaryTile t = new Windows.UI.StartScreen.SecondaryTile(id, name, arguments, logo, Windows.UI.StartScreen.TileSize.Square150x150);
            t.VisualElements.BackgroundColor = Windows.UI.Colors.Transparent; t.VisualElements.Square71x71Logo = logo; t.VisualElements.ShowNameOnSquare150x150Logo = true; t.VisualElements.ForegroundText = Windows.UI.StartScreen.ForegroundText.Light;
            return await t.RequestCreateAsync();
        }

        private static string E(string s)
        {
            return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        // title line, body, small line, and the name of the kind (the tile's label)
        // the weather on its own layout: the temperature large, the condition, and the next days in columns (wide)
        private static string WeatherFrame(WeatherNow w)
        {
            string kind = E(L.T("tempo", "weather"));
            string small = "<binding template=\"TileSmall\" hint-textStacking=\"center\"><text hint-style=\"body\" hint-align=\"center\">" + E(w.Temp + "°") + "</text></binding>";
            string medium = "<binding template=\"TileMedium\" displayName=\"" + E(w.Place.Length > 0 ? w.Place : L.T("tempo", "weather")) + "\">"
                + "<text hint-style=\"title\">" + E(w.Glyph + " " + w.Temp + "°") + "</text>"
                + "<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"2\">" + E(w.Text) + "</text>"
                + "<text hint-style=\"captionSubtle\">" + E(w.Min + "° / " + w.Max + "°" + (w.RainNext12 >= 40 ? " · ☂ " + w.RainNext12 + "%" : string.Empty)) + "</text></binding>";
            string cols = string.Empty;
            foreach (Day d in w.Days.Skip(1).Take(3))
                cols += "<subgroup hint-weight=\"20\"><text hint-align=\"center\" hint-style=\"captionSubtle\">" + E(d.Name) + "</text><text hint-align=\"center\" hint-style=\"body\">" + E(d.Glyph) + "</text>"
                    + "<text hint-align=\"center\" hint-style=\"caption\">" + E(d.Max) + "</text><text hint-align=\"center\" hint-style=\"captionSubtle\">" + E(d.Min) + "</text></subgroup>";
            string wide = "<binding template=\"TileWide\" displayName=\"" + kind + "\"><group><subgroup hint-weight=\"40\">"
                + "<text hint-style=\"title\">" + E(w.Temp + "°") + "</text><text hint-style=\"body\">" + E(w.Glyph) + "</text>"
                + "<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"2\">" + E(w.Text) + "</text></subgroup>" + cols + "</group></binding>";
            string large = "<binding template=\"TileLarge\" displayName=\"" + kind + "\"><text hint-style=\"header\">" + E(w.Temp + "°") + "</text><text hint-style=\"subtitle\">" + E(w.Glyph + " " + w.Text) + "</text>"
                + "<text hint-style=\"captionSubtle\">" + E(L.T("sensação de ", "feels like ") + w.Feels + "° · " + w.Min + "° / " + w.Max + "°") + "</text><text />"
                + (cols.Length > 0 ? "<group>" + cols + "</group>" : string.Empty) + "</binding>";
            return "<tile><visual branding=\"name\">" + small + medium + wide + large + "</visual></tile>";
        }

        // a headline's photo behind it, dimmed so the words stay readable (only http(s) pictures: the tile can't fetch anything else)
        private static string Frame(string big, string body, string small, string kind, string image)
        {
            string xml = Frame(big, body, small, kind);
            if (string.IsNullOrEmpty(image) || !(image.StartsWith("http://") || image.StartsWith("https://"))) return xml;
            string bg = "<image placement=\"background\" hint-overlay=\"60\" src=\"" + E(image) + "\" />";
            return xml.Replace("<binding template=\"TileWide\" displayName=\"" + E(kind) + "\">", "<binding template=\"TileWide\" displayName=\"" + E(kind) + "\">" + bg)
                      .Replace("<binding template=\"TileLarge\" displayName=\"" + E(kind) + "\">", "<binding template=\"TileLarge\" displayName=\"" + E(kind) + "\">" + bg)
                      .Replace("<binding template=\"TileMedium\" displayName=\"" + E(kind) + "\">", "<binding template=\"TileMedium\" displayName=\"" + E(kind) + "\">" + "<image placement=\"peek\" src=\"" + E(image) + "\" />");
        }

        private static string Frame(string big, string body, string small, string kind)
        {
            string medium = "<binding template=\"TileMedium\" displayName=\"" + E(kind) + "\"><text hint-style=\"subtitle\">" + E(big) + "</text><text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"3\">" + E(body) + "</text></binding>";
            string wide = "<binding template=\"TileWide\" displayName=\"" + E(kind) + "\"><text hint-style=\"subtitle\">" + E(big) + "</text><text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"2\">" + E(body) + "</text><text hint-style=\"captionSubtle\">" + E(small) + "</text></binding>";
            string large = "<binding template=\"TileLarge\" displayName=\"" + E(kind) + "\"><text hint-style=\"title\">" + E(big) + "</text><text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"5\">" + E(body) + "</text><text hint-style=\"captionSubtle\">" + E(small) + "</text></binding>";
            return "<tile><visual branding=\"name\">" + medium + wide + large + "</visual></tile>";
        }

        // ---- the toasts: few, and only when there is a reason ----

        private static void Alerts(WeatherNow w, List<Headline> news, List<Headline> sport, List<Appt> agenda)
        {
            DateTime now = DateTime.Now;
            if (now.Hour < 8 || now.Hour >= 22) return;
            string today = now.ToString("yyyyMMdd");
            // the weather, three times a day, as a person would say it: 8h (with the day's first reminder), 14h, 19h (with tomorrow)
            if (w != null && Data.Flag("alertWeather", true))
            {
                foreach (int slot in new[] { 8, 14, 19 })
                {
                    if (now.Hour < slot || now.Hour > slot + 1) continue;   // the 15-minute task may wake a little late: an hour of grace
                    string key = "weather" + slot;
                    if (Data.Text(key, string.Empty) == today) continue;
                    Data.SetText(key, today);
                    string body = Persona.WeatherWord(w) + " " + Persona.WeatherLine(w);
                    if (slot == 8 && Appt.Next(agenda) != null) body += " " + Persona.Reminder(Appt.Next(agenda));
                    if (slot == 19 && w.Days.Count > 1)
                    {
                        Day t = w.Days[1];
                        body = L.T("Amanhã: ", "Tomorrow: ") + t.Glyph + L.T(" entre ", " between ") + t.Min + L.T(" e ", " and ") + t.Max + (string.IsNullOrEmpty(t.Rain) ? "." : L.T(", chuva ", ", rain ") + t.Rain + ".");
                    }
                    Show(Persona.Greeting(), body, L.T("Tempo", "Weather"), "tab:weather", "weather");
                }
                if (w.RainNext12 >= 60 && Data.Text("rainDay", string.Empty) != today)
                {
                    Data.SetText("rainDay", today);
                    Show(L.T("Vai chover", "Rain is coming") + (Persona.Name.Length > 0 ? ", " + Persona.Name : string.Empty), L.T("Probabilidade de ", "") + w.RainNext12 + L.T("% nas próximas 12 horas. Não te esqueças do guarda-chuva.", "% chance in the next 12 hours. Don't forget your umbrella."), L.T("Tempo", "Weather"), "tab:weather", "rain");
                }
            }
            // news and sport: the newest headline not yet told, at most once an hour and once in two hours; our club first
            if (news != null && news.Count > 0 && Data.Flag("alertNews", true)) Told(news[0], "newsSeen", "newsAt", 60, L.T("Notícias", "News"), "tab:news", "news");
            if (sport != null && sport.Count > 0 && Data.Flag("alertSport", true))
            {
                Headline porto = sport.FirstOrDefault(Persona.IsPorto);
                if (porto != null) Told(porto, "portoSeen", "portoAt", 60, L.T("O nosso clube", "Our club"), "tab:sport", "porto");
                else Told(sport[0], "sportSeen", "sportAt", 120, L.T("Desporto", "Sport"), "tab:sport", "sport");
            }
        }

        // IPMA's warnings for the owner's district: each told once, at any hour from 7 to 23 (they matter)
        private static async Task WarningsAsync(WeatherNow w)
        {
            if (!Data.Flag("alertWeather", true)) return;
            int h = DateTime.Now.Hour;
            if (h < 7 || h >= 23) return;
            try
            {
                string told = Data.Text("warningsTold", string.Empty);
                foreach (string[] warn in await Persona.WarningsAsync(w))
                {
                    if (told.Contains(warn[0])) continue;
                    told = (warn[0] + "|" + told);
                    if (told.Length > 1500) told = told.Substring(0, 1500);
                    Show("⚠ " + warn[1], warn[2], "IPMA", "tab:weather", "warn" + Math.Abs(warn[0].GetHashCode() % 1000));
                }
                Data.SetText("warningsTold", told);
            }
            catch (Exception) { }
        }

        private static void Told(Headline h, string seenKey, string atKey, int everyMinutes, string kind, string launch, string tag)
        {
            string key = h.Title.Length > 60 ? h.Title.Substring(0, 60) : h.Title;
            if (Data.Text(seenKey, string.Empty) == key) return;
            DateTimeOffset last;
            if (DateTimeOffset.TryParse(Data.Text(atKey, string.Empty), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out last) && (DateTimeOffset.Now - last).TotalMinutes < everyMinutes) return;
            Data.SetText(seenKey, key);
            Data.SetText(atKey, DateTimeOffset.Now.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
            Show(h.Title, h.Source, kind, launch, tag);
        }

        public static void Show(string title, string body, string attribution, string launch, string tag)
        {
            try
            {
                XmlDocument x = new XmlDocument();
                x.LoadXml("<toast launch=\"" + E(launch) + "\"><visual><binding template=\"ToastGeneric\"><text>" + E(title) + "</text><text>" + E(body) + "</text><text placement=\"attribution\">" + E(attribution) + "</text></binding></visual></toast>");
                ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(x) { Tag = tag, Group = "cortana" });
            }
            catch (Exception) { }
        }
    }
}

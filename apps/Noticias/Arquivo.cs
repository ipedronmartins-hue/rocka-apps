using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Noticias
{
    /// <summary>
    /// The last answers kept on disk, so the app opens at once with what it had (and says how old it is), and what the app gives the
    /// rest of the phone: the summary in the shared folder (noticias.json: the club's next match and last result, for the lock screen
    /// and the Cortana) and the live tile.
    /// </summary>
    internal static class Arquivo
    {
        private static string PathOf(string key) { return Path.Combine(ApplicationData.Current.LocalFolder.Path, key + ".json"); }

        public static void Keep(string key, string json)
        {
            try
            {
                File.WriteAllText(PathOf(key), json);
                ApplicationData.Current.LocalSettings.Values["t." + key] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }
            catch (Exception) { }
        }

        public static string Kept(string key)
        {
            try { return File.Exists(PathOf(key)) ? File.ReadAllText(PathOf(key)) : null; }
            catch (Exception) { return null; }
        }

        /// <summary>Another country was chosen: nothing of the one before stays.</summary>
        public static void Clear()
        {
            // only what this class keeps: the backup leaves its own .json in the same folder
            try
            {
                foreach (string f in Directory.GetFiles(ApplicationData.Current.LocalFolder.Path, "*.json"))
                {
                    string n = Path.GetFileNameWithoutExtension(f);
                    if (n == "jogos" || n == "desporto" || n == "noticias" || n == "clube" || n.StartsWith("clube.", StringComparison.Ordinal)) File.Delete(f);
                }
            }
            catch (Exception) { }
            foreach (string k in ApplicationData.Current.LocalSettings.Values.Keys.Where(k => k.StartsWith("t.", StringComparison.Ordinal)).ToList()) ApplicationData.Current.LocalSettings.Values.Remove(k);
        }

        /// <summary>Minutes since this answer was kept; a large number when never.</summary>
        /// <summary>When what is kept came, in Unix seconds; 0 for never.</summary>
        public static long At(string key) { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue("t." + key, out v) && v is long ? (long)v : 0; }

        public static long Age(string key)
        {
            object v;
            long t = ApplicationData.Current.LocalSettings.Values.TryGetValue("t." + key, out v) && v is long ? (long)v : 0;
            return t == 0 ? 100000 : (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - t) / 60;
        }

        // ---- matches on disk ----

        public static string PackGames(IEnumerable<Jogo> list)
        {
            JsonArray a = new JsonArray();
            foreach (Jogo j in list)
            {
                JsonObject o = new JsonObject();
                o["c"] = JsonValue.CreateStringValue(j.Competition);
                o["h"] = JsonValue.CreateStringValue(j.Home);
                o["a"] = JsonValue.CreateStringValue(j.Away);
                o["hs"] = JsonValue.CreateStringValue(j.HomeScore);
                o["as"] = JsonValue.CreateStringValue(j.AwayScore);
                o["st"] = JsonValue.CreateStringValue(j.State);
                o["k"] = JsonValue.CreateStringValue(j.Clock);
                o["n"] = JsonValue.CreateStringValue(j.Note);
                o["w"] = JsonValue.CreateStringValue(j.Where);
                o["l"] = JsonValue.CreateStringValue(j.Link);
                o["t"] = JsonValue.CreateStringValue(j.Title);
                o["s"] = JsonValue.CreateNumberValue(j.Start.ToUnixTimeSeconds());
                a.Add(o);
            }
            return a.Stringify();
        }

        public static List<Jogo> UnpackGames(string json)
        {
            List<Jogo> list = new List<Jogo>();
            JsonArray a;
            if (string.IsNullOrEmpty(json) || !JsonArray.TryParse(json, out a)) return list;
            foreach (IJsonValue v in a)
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject o = v.GetObject();
                list.Add(new Jogo
                {
                    Competition = o.GetNamedString("c", string.Empty), Home = o.GetNamedString("h", string.Empty), Away = o.GetNamedString("a", string.Empty),
                    HomeScore = o.GetNamedString("hs", string.Empty), AwayScore = o.GetNamedString("as", string.Empty), State = o.GetNamedString("st", "pre"),
                    Clock = o.GetNamedString("k", string.Empty), Note = o.GetNamedString("n", string.Empty), Where = o.GetNamedString("w", string.Empty),
                    Link = o.GetNamedString("l", string.Empty), Title = o.GetNamedString("t", string.Empty),
                    Start = DateTimeOffset.FromUnixTimeSeconds((long)o.GetNamedNumber("s", 0)),
                });
            }
            return list;
        }

        // ---- what the phone sees ----

        /// <summary>For each club: the next match (or the one on now) and the last result. The first club first.</summary>
        public static List<string> ClubLines(List<Clube> clubs, Dictionary<string, List<Jogo>> games, DateTime now)
        {
            List<string> lines = new List<string>();
            foreach (Clube c in clubs)
            {
                List<Jogo> list;
                if (!games.TryGetValue(c.Name, out list) || list.Count == 0) continue;
                Jogo live = list.FirstOrDefault(j => j.State == "in");
                Jogo next = live ?? list.Where(j => j.State == "pre" && j.Start > DateTimeOffset.Now.AddHours(-3)).OrderBy(j => j.Start).FirstOrDefault();
                Jogo last = list.Where(j => j.State == "post").OrderByDescending(j => j.Start).FirstOrDefault();
                if (next != null) lines.Add(next.Line(now));
                if (last != null && (next == null || last.Start > DateTimeOffset.Now.AddDays(-3))) lines.Add(last.Line(now));
            }
            return lines;
        }

        /// <summary>noticias.json in the shared folder, as the other apps' summaries (count 0: news is not a message).</summary>
        public static async Task ShareAsync(List<string> clubLines, List<Noticia> clubNews, bool poke = true)
        {
            Resumo r = new Resumo { App = "noticias", Title = "Notícias", Count = 0 };
            foreach (string l in clubLines.Take(3)) { r.Lines.Add(l); r.Private.Add(l); }
            foreach (Noticia n in clubNews.Take(2)) { r.Lines.Add(n.Title); r.Private.Add(n.Title); }
            try { await r.WriteAsync(poke); } catch (Exception) { }
        }

        /// <summary>The tile: the club's matches, then the club's newest headlines.</summary>
        public static Task TileAsync(List<string> clubLines, List<Noticia> clubNews)
        {
            List<TileItem> faces = new List<TileItem>();
            foreach (string l in clubLines.Take(2))
            {
                int dot = l.LastIndexOf(" · ", StringComparison.Ordinal);
                faces.Add(new TileItem { Head = dot > 0 ? l.Substring(dot + 3) : Lang.L("jogo"), Body = dot > 0 ? l.Substring(0, dot) : l });
            }
            foreach (Noticia n in clubNews.Take(3)) faces.Add(new TileItem { Head = n.Source, Body = n.Title, ImageUrl = n.Thumb });
            return LiveTile.ShowAsync(faces);
        }
    }
}

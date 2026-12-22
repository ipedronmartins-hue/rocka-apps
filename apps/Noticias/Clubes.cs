using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Noticias
{
    /// <summary>A club followed: the words its news are searched by ("name" OR "other name"), its matches on ESPN (by name) and its own calendars (.ics links).</summary>
    public sealed class Clube
    {
        public string Name = string.Empty;
        /// <summary>The words of its name on ESPN ("porto"); empty when ESPN does not cover it.</summary>
        public string Espn = string.Empty;
        /// <summary>Words that look like it and are not it ("portimon" for Porto).</summary>
        public string[] Not = new string[0];
        public string News = string.Empty;
        public List<string> Calendars = new List<string>();

        public bool Plays(string team)
        {
            string t = (team ?? string.Empty).ToLowerInvariant();
            if (Espn.Length == 0 || !t.Contains(Espn)) return false;
            return !Not.Any(n => t.Contains(n));
        }

        // "Porto" in a sports page is the club, but for these places
        private const string Places = @"(?!\s+(?:santo|alegre|velho|seguro|salvo)\b)";

        /// <summary>A story of the sports papers that is about this club: one of its names, or its one word, in the title or the summary.</summary>
        public bool In(Rocka.Noticia n)
        {
            List<string> names = Regex.Matches(News, "\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            names.Add(Name);
            if (Espn.Length >= 4) names.Add(Espn);
            string words = string.Join("|", names.Where(x => x.Length > 2).Select(Regex.Escape).Distinct());
            return words.Length > 0 && Regex.IsMatch(n.Title + " · " + n.Summary, @"(?<!\w)(?:" + words + @")(?!\w)" + Places, RegexOptions.IgnoreCase);
        }

        internal JsonObject ToJson()
        {
            JsonObject o = new JsonObject();
            o["name"] = JsonValue.CreateStringValue(Name);
            o["espn"] = JsonValue.CreateStringValue(Espn);
            JsonArray not = new JsonArray();
            foreach (string n in Not) not.Add(JsonValue.CreateStringValue(n));
            o["not"] = not;
            o["news"] = JsonValue.CreateStringValue(News);
            JsonArray cal = new JsonArray();
            foreach (string c in Calendars) cal.Add(JsonValue.CreateStringValue(c));
            o["ics"] = cal;
            return o;
        }

        internal static Clube FromJson(JsonObject o)
        {
            return new Clube
            {
                Name = o.GetNamedString("name", string.Empty), Espn = o.GetNamedString("espn", string.Empty), News = o.GetNamedString("news", string.Empty),
                Not = o.GetNamedArray("not", new JsonArray()).Select(v => v.GetString()).ToArray(),
                Calendars = o.GetNamedArray("ics", new JsonArray()).Select(v => v.GetString()).Where(s => s.Length > 0).ToList(),
            };
        }
    }

    /// <summary>The clubs followed, kept in the app's settings. At first: FC Porto in Portugal, none anywhere else.</summary>
    internal static class Clubes
    {
        private const string Key = "clubes";

        /// <summary>A backup changed the list under the open page: it reads it again, or its next change would write the old one over.</summary>
        public static event Action PutBack;
        public static void TellPutBack() { Action a = PutBack; if (a != null) a(); }

        public static List<Clube> All()
        {
            try
            {
                object v;
                JsonArray a;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue(Key, out v) && v is string && JsonArray.TryParse((string)v, out a))
                {
                    List<Clube> list = a.Where(x => x.ValueType == JsonValueType.Object).Select(x => Clube.FromJson(x.GetObject())).Where(c => c.Name.Length > 0).ToList();
                    return list;   // empty when every club was taken off
                }
            }
            catch (Exception) { }
            return Defaults();
        }

        public static void Save(List<Clube> list)
        {
            JsonArray a = new JsonArray();
            foreach (Clube c in list) a.Add(c.ToJson());
            try { ApplicationData.Current.LocalSettings.Values[Key] = a.Stringify(); } catch (Exception) { }
        }

        private static List<Clube> Defaults()
        {
            if (Pais.Now.Code != "PT") return new List<Clube>();
            return new List<Clube>
            {
                new Clube { Name = "FC Porto", Espn = "porto", Not = new[] { "portimon" }, News = "\"FC Porto\"" },
            };
        }

        private const int Few = 3;

        /// <summary>
        /// What the papers say about each club, in the same order: first the sports papers' own feeds, whose stories open inside the app; a
        /// club they hardly mention (a small one) gets a Google News search too, whose stories open in the browser.
        /// </summary>
        public static async Task<List<Noticia>[]> NewsAsync(List<Clube> clubs, int max)
        {
            Pais country = Pais.Now;
            List<Noticia> papers = await Feeds.ReadAsync(country.Sport, 600, 400);
            return await Task.WhenAll(clubs.Select(async c =>
            {
                List<Noticia> mine = await Task.Run(() => papers.Where(c.In).Take(max).ToList());
                if (mine.Count >= Few || c.News.Length == 0) return mine;
                List<Noticia> more = await Feeds.ReadAsync(new[] { new[] { string.Empty, country.Google(c.News) } }, max);
                return mine.Concat(more).Take(max).ToList();
            }));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Data.Json;
using Windows.Storage;

namespace Cortana
{
    /// <summary>A news topic the person follows: a Google News topic of their country, words searched in their language, and/or chosen feeds.</summary>
    public sealed class Topic
    {
        public string Key;        // stable id: also the cache key and the section key
        public string Name;       // what the person typed; empty for the built-in ones (their name follows the app's language)
        public string Google;     // a Google News topic (WORLD, BUSINESS, TECHNOLOGY, SCIENCE, HEALTH, ENTERTAINMENT) or null
        public string Words;      // a search in Google News, or null
        public string[][] Feeds = new string[0][];

        public string Shown
        {
            get
            {
                if (!string.IsNullOrEmpty(Name)) return Name;
                switch (Google)
                {
                    case "WORLD": return L.T("mundo", "world");
                    case "BUSINESS": return L.T("economia", "business");
                    case "TECHNOLOGY": return L.T("tecnologia", "tech");
                    case "SCIENCE": return L.T("ciência", "science");
                    case "HEALTH": return L.T("saúde", "health");
                    case "ENTERTAINMENT": return L.T("cultura", "culture");
                    default: return Key;
                }
            }
        }

        /// <summary>Everything to read for this topic, in the country's language.</summary>
        public string[][] AllFeeds()
        {
            Country c = Profile.Country;
            List<string[]> list = Feeds.ToList();
            if (!string.IsNullOrEmpty(Google)) list.Add(new[] { string.Empty, c.Google(Google) });
            if (!string.IsNullOrEmpty(Words)) list.Add(new[] { string.Empty, c.Search(Words) });
            return list.ToArray();
        }
    }

    // The topics shown as chips over the news, kept in the profile. A new person gets the topics every country has; the person who used the
    // app before topics existed gets their old sections back as topics, once (same names, same hand-picked feeds), so nothing is lost.
    internal static class Topics
    {
        private const string Slot = "p_topics";
        private static List<Topic> _all;

        /// <summary>The setting changed under us (a backup put back).</summary>
        public static void ReadAgain() { _all = null; }

        public static List<Topic> All
        {
            get
            {
                if (_all != null) return _all;
                string raw = ApplicationData.Current.LocalSettings.Values[Slot] as string;
                _all = raw != null ? Parse(raw) : (Profile.Done && Profile.CountryCode == "PT" ? Legacy() : Defaults());
                if (raw == null) Save();
                return _all;
            }
        }

        public static Topic Find(string key) { return All.FirstOrDefault(t => t.Key == key); }

        public static Topic Follow(string words)
        {
            words = (words ?? string.Empty).Trim();
            if (words.Length == 0) return null;
            Topic same = All.FirstOrDefault(t => string.Equals(t.Shown, words, StringComparison.OrdinalIgnoreCase));
            if (same != null) return same;
            Topic t2 = new Topic { Key = "t" + DateTime.UtcNow.Ticks.ToString("x"), Name = words, Words = words };
            All.Add(t2);
            Save();
            return t2;
        }

        public static void Unfollow(string key)
        {
            All.RemoveAll(t => t.Key == key);
            Save();
        }

        /// <summary>Back to the country's defaults (after a change of country, or asked for in the profile).</summary>
        public static void Reset() { _all = Defaults(); Save(); }

        private static List<Topic> Defaults()
        {
            return new[] { "WORLD", "BUSINESS", "TECHNOLOGY", "SCIENCE", "HEALTH", "ENTERTAINMENT" }
                .Select(g => new Topic { Key = g.ToLowerInvariant(), Google = g }).ToList();
        }

        // the sections the app had before topics, with the feeds picked for them
        private static List<Topic> Legacy()
        {
            return new List<Topic>
            {
                new Topic { Key = "mundo", Google = "WORLD", Feeds = Data.WorldFeeds },
                new Topic { Key = "economia", Google = "BUSINESS", Feeds = Data.EconomyFeeds },
                new Topic { Key = "tecnologia", Google = "TECHNOLOGY", Feeds = Data.TechFeeds },
                new Topic { Key = "futebol", Name = "futebol", Feeds = Data.FootballFeeds },
                new Topic { Key = "IA", Name = "IA", Feeds = Data.AiFeeds },
                new Topic { Key = "startups", Name = "startups", Feeds = Data.StartupFeeds },
                new Topic { Key = "política", Name = "política", Feeds = Data.PoliticsFeeds },
                new Topic { Key = "ações", Name = "ações", Feeds = Data.MarketFeeds },
                new Topic { Key = "irão", Name = "irão", Feeds = Data.IranFeeds },
                new Topic { Key = "cultura", Google = "ENTERTAINMENT", Feeds = Data.CultureFeeds }
            };
        }

        private static void Save()
        {
            JsonArray a = new JsonArray();
            foreach (Topic t in _all)
            {
                JsonObject o = new JsonObject();
                o["k"] = JsonValue.CreateStringValue(t.Key);
                o["n"] = JsonValue.CreateStringValue(t.Name ?? string.Empty);
                o["g"] = JsonValue.CreateStringValue(t.Google ?? string.Empty);
                o["w"] = JsonValue.CreateStringValue(t.Words ?? string.Empty);
                JsonArray f = new JsonArray();
                foreach (string[] one in t.Feeds) { JsonArray p = new JsonArray(); p.Add(JsonValue.CreateStringValue(one[0])); p.Add(JsonValue.CreateStringValue(one[1])); f.Add(p); }
                o["f"] = f;
                a.Add(o);
            }
            ApplicationData.Current.LocalSettings.Values[Slot] = a.Stringify();
        }

        private static List<Topic> Parse(string raw)
        {
            List<Topic> list = new List<Topic>();
            JsonArray a;
            if (!JsonArray.TryParse(raw, out a)) return Defaults();
            foreach (IJsonValue v in a)
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject o = v.GetObject();
                Topic t = new Topic
                {
                    Key = o.GetNamedString("k", string.Empty),
                    Name = o.GetNamedString("n", string.Empty),
                    Google = NullIfEmpty(o.GetNamedString("g", string.Empty)),
                    Words = NullIfEmpty(o.GetNamedString("w", string.Empty))
                };
                List<string[]> feeds = new List<string[]>();
                JsonArray f = o.GetNamedArray("f", new JsonArray());
                foreach (IJsonValue p in f)
                    if (p.ValueType == JsonValueType.Array && p.GetArray().Count == 2) feeds.Add(new[] { p.GetArray().GetStringAt(0), p.GetArray().GetStringAt(1) });
                t.Feeds = feeds.ToArray();
                if (t.Key.Length > 0) list.Add(t);
            }
            return list;
        }

        private static string NullIfEmpty(string s) { return string.IsNullOrEmpty(s) ? null : s; }
    }
}

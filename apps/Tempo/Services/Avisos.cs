using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Tempo
{
    internal sealed class Aviso
    {
        public string What, Text, Level, Where;
        public DateTime From, Until;
    }

    /// <summary>The official warnings of Portugal (IPMA, no key): yellow, orange and red, of the district of the place.</summary>
    internal static class Avisos
    {
        private static List<KeyValuePair<Place, string>> _areas;   // each district town and the area its warnings carry

        private static async Task AreasAsync()
        {
            if (_areas != null) return;
            JObject o = JObject.Parse(await Clima.FetchAsync("https://api.ipma.pt/open-data/distrits-islands.json"));
            _areas = o["data"].OfType<JObject>().Select(d => new KeyValuePair<Place, string>(new Place
            {
                Name = (string)d["local"],
                Lat = double.Parse((string)d["latitude"], CultureInfo.InvariantCulture), Lon = double.Parse((string)d["longitude"], CultureInfo.InvariantCulture)
            }, (string)d["idAreaAviso"])).ToList();
        }

        private static double Far(Place a, Place b)
        {
            double x = (a.Lon - b.Lon) * Math.Cos(a.Lat * Math.PI / 180), y = a.Lat - b.Lat;
            return Math.Sqrt(x * x + y * y) * 111;
        }

        /// <summary>The town of the list closest to a place, up to 75 km; null when there is none.</summary>
        public static async Task<Place> NearestAsync(Place p)
        {
            await AreasAsync();
            KeyValuePair<Place, string> near = _areas.OrderBy(a => Far(a.Key, p)).First();
            return Far(near.Key, p) <= 75 ? near.Key : null;
        }

        // The areas to look at, each with the name of its town. A place found by name says its district ("Distrito de Leiria", "Leiria"),
        // and the nearest town may be of another; where the phone is there is only the distance, so every area around counts.
        private static Dictionary<string, string> AreasOf(Place p)
        {
            List<KeyValuePair<Place, string>> mine = new List<KeyValuePair<Place, string>>();
            if (p.Here) mine = _areas.Where(a => Far(a.Key, p) <= 75).OrderBy(a => Far(a.Key, p)).ToList();
            else
            {
                string district = (p.Region ?? string.Empty).Split(',')[0];
                // longest first: "Viana do Castelo" is not "Castelo Branco"; Lisboa has a name of its own in many languages
                KeyValuePair<Place, string> named = _areas.OrderByDescending(a => a.Key.Name.Length).FirstOrDefault(a => district.IndexOf(a.Key.Name, StringComparison.CurrentCultureIgnoreCase) >= 0 || a.Key.Name == "Lisboa" && (district.Contains("Lis") || district.Contains("Ліс")));
                mine.Add(named.Key != null ? named : _areas.OrderBy(a => Far(a.Key, p)).First());
            }
            Dictionary<string, string> areas = new Dictionary<string, string>();
            foreach (KeyValuePair<Place, string> m in mine) if (!areas.ContainsKey(m.Value)) areas[m.Value] = m.Key.Name;
            return areas;
        }

        public static async Task<List<Aviso>> OfAsync(Place p)
        {
            if (p.Country != "PT") return new List<Aviso>();
            await AreasAsync();
            Dictionary<string, string> areas = AreasOf(p);
            DateTime lisbon = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time")).DateTime;   // the clock of the warnings, not the phone's
            JArray all = JArray.Parse(await Clima.FetchAsync("https://api.ipma.pt/open-data/forecast/warnings/warnings_www.json"));
            List<Aviso> list = new List<Aviso>();
            foreach (JObject w in all.OfType<JObject>())
            {
                string level = (string)w["awarenessLevelID"];
                if (!areas.ContainsKey((string)w["idAreaAviso"] ?? string.Empty) || level != "yellow" && level != "orange" && level != "red") continue;
                DateTime until = (DateTime)w["endTime"];
                if (until < lisbon) continue;
                list.Add(new Aviso { Where = areas[(string)w["idAreaAviso"]], What = (string)w["awarenessTypeName"], Text = (string)w["text"], Level = level, From = (DateTime)w["startTime"], Until = until });
            }
            return list.OrderBy(x => x.Level == "red" ? 0 : x.Level == "orange" ? 1 : 2).ThenBy(x => x.From).ToList();
        }
    }
}

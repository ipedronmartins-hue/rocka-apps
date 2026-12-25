using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.Data.Json;
using Windows.Devices.Geolocation;
using Windows.Storage;

namespace Tempo
{
    public sealed class Place
    {
        public string Name { get; set; }
        public string Region { get; set; }
        public string Country { get; set; }   // "PT": the official warnings are asked too
        public bool Here { get; set; }        // where the phone was, not a place chosen by name
        public double Lat { get; set; }
        public double Lon { get; set; }
        public string Key { get { return Lat.ToString("0.00", CultureInfo.InvariantCulture) + "_" + Lon.ToString("0.00", CultureInfo.InvariantCulture); } }

        public JsonObject ToJson()
        {
            JsonObject o = new JsonObject();
            o["k"] = Windows.Data.Json.JsonValue.CreateStringValue(Key);
            o["n"] = Windows.Data.Json.JsonValue.CreateStringValue(Name ?? string.Empty);
            o["r"] = Windows.Data.Json.JsonValue.CreateStringValue(Region ?? string.Empty);
            o["c"] = Windows.Data.Json.JsonValue.CreateStringValue(Country ?? string.Empty);
            if (Here) o["h"] = Windows.Data.Json.JsonValue.CreateBooleanValue(true);
            o["lat"] = Windows.Data.Json.JsonValue.CreateNumberValue(Lat);
            o["lon"] = Windows.Data.Json.JsonValue.CreateNumberValue(Lon);
            return o;
        }

        public static Place FromJson(JsonObject o)
        {
            return new Place { Here = o.GetNamedBoolean("h", false), Name = o.GetNamedString("n", string.Empty), Region = o.GetNamedString("r", string.Empty), Country = o.GetNamedString("c", string.Empty), Lat = o.GetNamedNumber("lat", 0), Lon = o.GetNamedNumber("lon", 0) };
        }
    }

    /// <summary>The places the user keeps, the one that shows, and where to find new ones (Open-Meteo's own directory, no key).</summary>
    internal static class Lugares
    {
        private static IDictionary<string, object> Values { get { return ApplicationData.Current.LocalSettings.Values; } }
        private static string Text(string key) { object v; return Values.TryGetValue(key, out v) ? v as string : null; }

        public static List<Place> All()
        {
            JsonArray a;
            if (!JsonArray.TryParse(Text("places") ?? "[]", out a)) return new List<Place>();
            return a.Where(x => x.ValueType == JsonValueType.Object).Select(x => Place.FromJson(x.GetObject())).ToList();
        }

        private static void Keep(List<Place> list)
        {
            JsonArray a = new JsonArray();
            foreach (Place p in list.Take(20)) a.Add(p.ToJson());
            Values["places"] = a.Stringify();
        }

        /// <summary>The one that shows, or null when none was ever chosen.</summary>
        public static Place Current
        {
            get { List<Place> all = All(); string k = Text("place"); return all.FirstOrDefault(p => p.Key == k) ?? all.FirstOrDefault(); }
        }

        public static void Choose(Place p)
        {
            List<Place> all = All();
            if (!all.Any(x => x.Key == p.Key)) { all.Insert(0, p); Keep(all); }
            Values["place"] = p.Key;
        }

        public static void Remove(Place p) { Keep(All().Where(x => x.Key != p.Key).ToList()); }

        // the earlier versions kept the name of one Portuguese city: it goes on being the one that shows
        public static async Task FromBeforeAsync()
        {
            string old = Text("cityName");
            if (Text("places") != null || string.IsNullOrEmpty(old)) return;
            Place p = (await SearchAsync(old)).FirstOrDefault(x => x.Country == "PT");
            if (p != null) Choose(p);
        }

        public static async Task<List<Place>> SearchAsync(string words)
        {
            JObject o = JObject.Parse(await Clima.FetchAsync("https://geocoding-api.open-meteo.com/v1/search?count=12&language=" + Rocka.Lang.Dates.TwoLetterISOLanguageName + "&name=" + Uri.EscapeDataString(words.Trim())));
            List<Place> list = new List<Place>();
            foreach (JObject r in (o["results"] as JArray ?? new JArray()).OfType<JObject>())
                list.Add(new Place
                {
                    Name = (string)r["name"], Country = (string)r["country_code"] ?? string.Empty,
                    Region = string.Join(", ", new[] { (string)r["admin1"], (string)r["country"] }.Where(x => !string.IsNullOrEmpty(x)).Distinct()),
                    Lat = (double)r["latitude"], Lon = (double)r["longitude"]
                });
            return list;
        }

        /// <summary>Where the phone is. Rounded to about a kilometre before it leaves the phone: the weather needs no more.</summary>
        public static async Task<Place> HereAsync()
        {
            if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed)
                throw new TempoException("A localização está desligada para esta app. Liga-a nas definições do telemóvel, em Privacidade, ou procura o sítio pelo nome.");
            Geoposition g;
            try { g = await new Geolocator { DesiredAccuracy = PositionAccuracy.Default }.GetGeopositionAsync(TimeSpan.FromMinutes(20), TimeSpan.FromSeconds(20)); }
            catch (Exception ex) { Rocka.Falhas.Write("gps", ex, null); throw new TempoException("Não consegui saber onde estás. Procura o sítio pelo nome."); }
            BasicGeoposition at = g.Coordinate.Point.Position;
            Place p = new Place { Here = true, Name = Rocka.Lang.L("perto de mim"), Region = string.Empty, Country = string.Empty, Lat = Math.Round(at.Latitude, 2), Lon = Math.Round(at.Longitude, 2) };
            try
            {
                Place near = await Avisos.NearestAsync(p);
                if (near != null) { p.Country = "PT"; p.Region = near.Name; }
            }
            catch (Exception) { }
            return p;
        }
    }
}

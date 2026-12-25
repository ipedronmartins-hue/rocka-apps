using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.Storage;

namespace Tempo
{
    /// <summary>A failure whose message is ready to show.</summary>
    internal sealed class TempoException : Exception
    {
        public TempoException(string message) : base(message) { }
    }

    internal sealed class Hour
    {
        public DateTime At;      // on the clock of the place
        public double Temp, Rain, Millimetres;
        public int Code;
        public bool Night;
    }

    internal sealed class Day
    {
        public DateTime Date, Sunrise, Sunset;
        public double Min, Max, Rain, Millimetres, Uv, Wind, Gusts;
        public int Code;
    }

    internal sealed class Weather
    {
        public DateTime Now;           // the clock of the place, now
        public DateTime Fetched;       // our clock (UTC)
        public bool Cached;
        public double Temp, Feels, Humidity, Wind, Gusts, Pressure, WindFrom;
        public int Code;
        public bool Night;
        public double? Air;
        public List<Hour> Hours = new List<Hour>();
        public List<Day> Days = new List<Day>();
        public List<KeyValuePair<DateTime, double>> Quarters = new List<KeyValuePair<DateTime, double>>();   // rain, every 15 minutes
    }

    /// <summary>The forecast of any place (Open-Meteo, no key), with the last answer kept for when there is no network.</summary>
    internal static class Clima
    {
        private static IDictionary<string, object> Values { get { return ApplicationData.Current.LocalSettings.Values; } }

        public static bool Imperial
        {
            get { object v; return Values.TryGetValue("imperial", out v) && v is bool ? (bool)v : new Windows.Globalization.GeographicRegion().CodeTwoLetter == "US"; }
            set { Values["imperial"] = value; }
        }

        public static string WindUnit { get { return Imperial ? "mph" : "km/h"; } }

        public static async Task<string> FetchAsync(string url)
        {
            using (HttpClient http = new HttpClient())
            {
                http.Timeout = TimeSpan.FromSeconds(20);
                return await http.GetStringAsync(url);
            }
        }

        private static string FileOf(Place p) { return "tempo-" + p.Key + (Imperial ? "-us" : string.Empty) + ".json"; }

        /// <summary>The last one kept, at once; null when there is none.</summary>
        public static async Task<Weather> KeptAsync(Place p)
        {
            try
            {
                string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, FileOf(p));
                if (!File.Exists(path)) return null;
                DateTime when = File.GetLastWriteTimeUtc(path);
                Weather w = await Task.Run(() => Read(File.ReadAllText(path), when));
                w.Cached = true;
                // older than its own days: nothing to say any more
                return w.Days.Count == 0 ? null : w;
            }
            catch (Exception) { return null; }
        }

        public static async Task<Weather> GetAsync(Place p)
        {
            string at = "latitude=" + p.Lat.ToString("0.####", CultureInfo.InvariantCulture) + "&longitude=" + p.Lon.ToString("0.####", CultureInfo.InvariantCulture);
            string url = "https://api.open-meteo.com/v1/forecast?" + at
                + "&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,wind_gusts_10m,wind_direction_10m,weather_code,is_day,pressure_msl"
                + "&hourly=temperature_2m,precipitation_probability,precipitation,weather_code,is_day&minutely_15=precipitation"
                + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,precipitation_sum,sunrise,sunset,uv_index_max,wind_speed_10m_max,wind_gusts_10m_max"
                + "&timezone=auto&timeformat=unixtime&forecast_days=10&forecast_minutely_15=12" + (Imperial ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : string.Empty);
            string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, FileOf(p));   // of these units: they may be changed while it comes
            Task<string> air = AirAsync(at);
            string text = (await FetchAsync(url)).TrimEnd();
            string a = await air;
            // joined as text: this library's writer does not start on this system
            if (a != null && text.EndsWith("}")) text = text.Substring(0, text.Length - 1) + ",\"ar\":" + a + "}";
            Weather w = await Task.Run(() => Read(text, DateTime.UtcNow));
            if (w.Days.Count == 0) throw new TempoException("A previsão veio vazia. Tenta daqui a pouco.");
            try
            {
                File.WriteAllText(path + ".novo", text);
                if (File.Exists(path)) File.Delete(path);
                File.Move(path + ".novo", path);
            }
            catch (Exception ex) { Rocka.Falhas.Write("guardar", ex, null); }
            return w;
        }

        // the air is an extra: without it the rest shows all the same
        private static async Task<string> AirAsync(string at)
        {
            try { string s = await FetchAsync("https://air-quality-api.open-meteo.com/v1/air-quality?" + at + "&current=european_aqi"); JObject.Parse(s); return s; }
            catch (Exception) { return null; }
        }

        private static double Num(JToken t) { return t == null || t.Type == JTokenType.Null ? 0 : (double)t; }
        private static double Num(JToken group, string name, int i) { JArray a = group?[name] as JArray; return a == null || i >= a.Count ? 0 : Num(a[i]); }

        internal static Weather Read(string text, DateTime fetched)
        {
            JObject o = JObject.Parse(text);
            double offset = Num(o["utc_offset_seconds"]);
            Func<double, DateTime> clock = s => new DateTime(1970, 1, 1).AddSeconds(s + offset);
            JToken c = o["current"], h = o["hourly"], d = o["daily"], q = o["minutely_15"];
            Weather w = new Weather { Fetched = fetched, Now = DateTime.UtcNow.AddSeconds(offset) };
            JArray times = h["time"] as JArray;
            for (int i = 0; i < times.Count; i++)
            {
                DateTime at = clock((double)times[i]);
                if (at <= w.Now.AddHours(-1)) continue;
                w.Hours.Add(new Hour { At = at, Temp = Num(h, "temperature_2m", i), Rain = Num(h, "precipitation_probability", i), Millimetres = Num(h, "precipitation", i), Code = (int)Num(h, "weather_code", i), Night = Num(h, "is_day", i) < 1 });
            }
            times = d["time"] as JArray;
            for (int i = 0; i < times.Count; i++)
            {
                DateTime at = clock((double)times[i]).AddHours(2).Date;   // the change of the hour may put midnight at 23:00
                if (at < w.Now.Date) continue;                            // an old answer may start yesterday
                w.Days.Add(new Day
                {
                    Date = at, Sunrise = clock(Num(d, "sunrise", i)), Sunset = clock(Num(d, "sunset", i)), Min = Num(d, "temperature_2m_min", i), Max = Num(d, "temperature_2m_max", i),
                    Rain = Num(d, "precipitation_probability_max", i), Millimetres = Num(d, "precipitation_sum", i), Uv = Num(d, "uv_index_max", i), Wind = Num(d, "wind_speed_10m_max", i), Gusts = Num(d, "wind_gusts_10m_max", i), Code = (int)Num(d, "weather_code", i)
                });
            }
            times = q?["time"] as JArray;
            for (int i = 0; times != null && i < times.Count; i++)
            {
                DateTime at = clock((double)times[i]);
                if (at.AddMinutes(15) > w.Now) w.Quarters.Add(new KeyValuePair<DateTime, double>(at, Num(q, "precipitation", i)));
            }
            w.Temp = Num(c["temperature_2m"]); w.Feels = Num(c["apparent_temperature"]); w.Humidity = Num(c["relative_humidity_2m"]);
            w.Wind = Num(c["wind_speed_10m"]); w.Gusts = Num(c["wind_gusts_10m"]); w.WindFrom = Num(c["wind_direction_10m"]); w.Pressure = Num(c["pressure_msl"]);
            w.Code = (int)Num(c["weather_code"]); w.Night = Num(c["is_day"]) < 1;
            // kept for hours: the hour that is now says more than what "now" was then
            if ((DateTime.UtcNow - fetched).TotalMinutes > 75 && w.Hours.Count > 0)
            {
                Hour x = w.Hours[0];
                w.Temp = x.Temp; w.Feels = double.NaN; w.Code = x.Code; w.Night = x.Night; w.Wind = double.NaN;
            }
            JToken aqi = (o["ar"]?["current"] as JObject)?["european_aqi"];
            if (aqi != null && aqi.Type != JTokenType.Null) w.Air = Num(aqi);
            return w;
        }

        // ---- in words ----

        public static string Kind(int code)
        {
            if (code == 0 || code == 1) return "sun";
            if (code == 2) return "partly";
            if (code == 3) return "cloud";
            if (code == 45 || code == 48) return "fog";
            if (code >= 95) return "storm";
            if (code >= 71 && code <= 77 || code == 85 || code == 86) return "snow";
            return code >= 51 ? "rain" : "cloud";
        }

        public static string Words(int code)
        {
            string s;
            switch (code)
            {
                case 0: s = "Céu limpo"; break;
                case 1: s = "Quase limpo"; break;
                case 2: s = "Parcialmente nublado"; break;
                case 3: s = "Muito nublado"; break;
                case 45: case 48: s = "Nevoeiro"; break;
                case 51: case 53: case 55: s = "Chuvisco"; break;
                case 56: case 57: case 66: case 67: s = "Chuva gelada"; break;
                case 61: s = "Chuva fraca"; break;
                case 63: s = "Chuva"; break;
                case 65: s = "Chuva forte"; break;
                case 71: case 73: case 77: s = "Neve"; break;
                case 75: s = "Neve forte"; break;
                case 80: case 81: s = "Aguaceiros"; break;
                case 82: s = "Aguaceiros fortes"; break;
                case 85: case 86: s = "Aguaceiros de neve"; break;
                case 95: s = "Trovoada"; break;
                case 96: case 99: s = "Trovoada com granizo"; break;
                default: s = "Nublado"; break;
            }
            return Rocka.Lang.L(s);
        }

        /// <summary>The next two hours in one sentence; null when the answer says nothing about them.</summary>
        public static string Soon(Weather w)
        {
            List<KeyValuePair<DateTime, double>> q = w.Quarters.Where(x => x.Key < w.Now.AddHours(2)).ToList();
            if (q.Count < 4) return null;
            Func<DateTime, string> clock = t => t.ToString("HH:mm");
            bool wet = q[0].Value >= 0.1;
            int turn = q.FindIndex(x => x.Value >= 0.1 != wet);
            if (!wet) return turn < 0 ? Rocka.Lang.L("Sem chuva nas próximas duas horas.") : Rocka.Lang.L("Chuva a partir das") + " " + clock(q[turn].Key) + ".";
            return turn < 0 ? Rocka.Lang.L("Chuva durante as próximas duas horas.") : Rocka.Lang.L("Chuva até às") + " " + clock(q[turn].Key) + ".";
        }

        public static string From(double degrees)
        {
            string[] names = { "norte", "nordeste", "leste", "sudeste", "sul", "sudoeste", "oeste", "noroeste" };
            return Rocka.Lang.L(names[(int)Math.Round(degrees / 45) % 8]);
        }

        public static string UvWords(double uv) { return Rocka.Lang.L(uv < 3 ? "baixo" : uv < 6 ? "moderado" : uv < 8 ? "alto" : uv < 11 ? "muito alto" : "extremo"); }
        public static string AirWords(double a) { return Rocka.Lang.L(a <= 20 ? "bom" : a <= 40 ? "razoável" : a <= 60 ? "médio" : a <= 80 ? "mau" : "muito mau"); }
        public static string Short(double t) { double r = Math.Round(t); return (r == 0 ? 0 : r).ToString("0") + "°"; }
    }
}

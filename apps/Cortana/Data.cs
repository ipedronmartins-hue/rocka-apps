using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.ApplicationModel.Appointments;
using Windows.ApplicationModel.Contacts;
using Windows.Data.Json;
using Windows.Devices.Geolocation;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml.Media;
using Windows.Web.Http;

namespace Cortana
{
    public sealed class Headline
    {
        public string Title { get; set; }
        public string Source { get; set; }
        public string Link { get; set; }
        public DateTimeOffset Date { get; set; }
        public string Summary { get; set; }
        public string Thumb { get; set; }
        public string Ago { get { return Palette.Ago(Date); } }
        public string Meta { get { return Source + " · " + Ago; } }
    }

    public sealed class Day
    {
        public string Name { get; set; }
        public string Glyph { get; set; }
        public string Max { get; set; }
        public string Min { get; set; }
        public string Rain { get; set; }
    }

    public sealed class Appt
    {
        public string Subject { get; set; }
        public string When { get; set; }
        public string Where { get; set; }
        public string Day { get; set; }
        public DateTime Start { get; set; }          // for the order of the list, calendar and reminders together
        public DateTime End { get; set; }            // not set: a reminder, or a whole day
        public bool IsReminder { get; set; }         // from the Notas
        public string Open { get; set; }             // rocka-notas:?nota=<id>

        /// <summary>The first that has not ended yet: the list starts at midnight, so this morning's are still in it.</summary>
        public static Appt Next(IEnumerable<Appt> agenda) { return agenda == null ? null : agenda.FirstOrDefault(a => a.End == DateTime.MinValue || a.End > DateTime.Now); }
    }

    public sealed class Person
    {
        public string Name { get; set; }
        public string Phone { get; set; }
        public string Initials { get; set; }
        public Brush Fill { get { return new SolidColorBrush(Palette.For(Name)); } }
    }

    public sealed class WeatherNow
    {
        public double Latitude, Longitude;
        public string Place = string.Empty;
        public int Temp, Feels, Code, RainNext12, Max, Min;
        public double Wind;
        public bool Night;
        public List<Day> Days = new List<Day>();
        public string Text { get { return Palette.Condition(Code); } }
        public string Glyph { get { return Palette.WeatherGlyph(Code, Night); } }
    }

    internal static class Palette
    {
        private static readonly Color[] Colours =
        {
            Color.FromArgb(255, 0, 120, 215), Color.FromArgb(255, 193, 53, 132), Color.FromArgb(255, 16, 124, 16), Color.FromArgb(255, 216, 59, 1),
            Color.FromArgb(255, 104, 33, 122), Color.FromArgb(255, 0, 130, 153), Color.FromArgb(255, 180, 0, 0), Color.FromArgb(255, 80, 80, 90)
        };

        public static Color For(string name)
        {
            int sum = 0;
            foreach (char c in name ?? string.Empty) sum += c;
            return Colours[sum % Colours.Length];
        }

        // a source's own colour and letters, so a headline is told apart at a glance
        private static readonly Dictionary<string, KeyValuePair<string, Color>> Brands = new Dictionary<string, KeyValuePair<string, Color>>(StringComparer.OrdinalIgnoreCase)
        {
            { "RTP", new KeyValuePair<string, Color>("RTP", Color.FromArgb(255, 226, 0, 26)) },
            { "Observador", new KeyValuePair<string, Color>("Ob", Color.FromArgb(255, 11, 61, 145)) },
            { "Record", new KeyValuePair<string, Color>("Rec", Color.FromArgb(255, 212, 0, 0)) },
            { "BBC Português", new KeyValuePair<string, Color>("BBC", Color.FromArgb(255, 187, 25, 25)) },
            { "BBC Sport", new KeyValuePair<string, Color>("BBC", Color.FromArgb(255, 255, 209, 0)) },
            { "BBC News", new KeyValuePair<string, Color>("BBC", Color.FromArgb(255, 187, 25, 25)) },
            { "Público", new KeyValuePair<string, Color>("P", Color.FromArgb(255, 0, 0, 0)) },
            { "Expresso", new KeyValuePair<string, Color>("Ex", Color.FromArgb(255, 200, 16, 46)) },
            { "SIC Notícias", new KeyValuePair<string, Color>("SIC", Color.FromArgb(255, 0, 94, 184)) },
            { "CNN Portugal", new KeyValuePair<string, Color>("CNN", Color.FromArgb(255, 204, 0, 0)) },
            { "Jornal de Notícias", new KeyValuePair<string, Color>("JN", Color.FromArgb(255, 0, 74, 153)) },
            { "A Bola", new KeyValuePair<string, Color>("AB", Color.FromArgb(255, 204, 0, 0)) },
            { "O Jogo", new KeyValuePair<string, Color>("OJ", Color.FromArgb(255, 0, 86, 63)) },
            { "Reuters", new KeyValuePair<string, Color>("Reu", Color.FromArgb(255, 255, 128, 0)) },
            { "Lusa", new KeyValuePair<string, Color>("Lusa", Color.FromArgb(255, 0, 90, 156)) }
        };

        public static string Code(string source)
        {
            KeyValuePair<string, Color> b;
            if (Brands.TryGetValue(source ?? string.Empty, out b)) return b.Key;
            string s = (source ?? "?").Trim();
            return s.Length == 0 ? "?" : s.Substring(0, 1).ToUpperInvariant();
        }

        public static Color Brand(string source)
        {
            KeyValuePair<string, Color> b;
            return Brands.TryGetValue(source ?? string.Empty, out b) ? b.Value : For(source);
        }

        public static string Ago(DateTimeOffset d)
        {
            TimeSpan t = DateTimeOffset.Now - d;
            if (d == DateTimeOffset.MinValue) return string.Empty;
            if (t.TotalMinutes < 1) return L.T("agora", "now");
            if (t.TotalMinutes < 60) return (int)t.TotalMinutes + " min";
            if (t.TotalHours < 24) return (int)t.TotalHours + " h";
            return (int)t.TotalDays + " d";
        }

        // WMO weather codes
        public static string Condition(int c)
        {
            if (c == 0) return L.T("céu limpo", "clear sky");
            if (c == 1) return L.T("pouco nublado", "mostly clear");
            if (c == 2) return L.T("parcialmente nublado", "partly cloudy");
            if (c == 3) return L.T("nublado", "cloudy");
            if (c == 45 || c == 48) return L.T("nevoeiro", "fog");
            if (c >= 51 && c <= 57) return L.T("chuvisco", "drizzle");
            if (c == 61 || c == 63 || c == 80 || c == 81) return L.T("chuva", "rain");
            if (c == 65 || c == 82) return L.T("chuva forte", "heavy rain");
            if (c == 66 || c == 67) return L.T("chuva gelada", "freezing rain");
            if (c >= 71 && c <= 77 || c == 85 || c == 86) return L.T("neve", "snow");
            if (c == 95) return L.T("trovoada", "thunderstorm");
            if (c == 96 || c == 99) return L.T("trovoada com granizo", "thunderstorm with hail");
            return "—";
        }

        public static string WeatherGlyph(int c, bool night)
        {
            if (c == 0) return night ? "\U0001F319" : "☀";
            if (c == 1 || c == 2) return night ? "☁" : "⛅";
            if (c == 3) return "☁";
            if (c == 45 || c == 48) return "\U0001F32B";
            if (c >= 51 && c <= 67 || c >= 80 && c <= 82) return "\U0001F327";
            if (c >= 71 && c <= 77 || c == 85 || c == 86) return "❄";
            if (c >= 95) return "⛈";
            return "☁";
        }

        public static string[] DayNames { get { return L.T(new[] { "dom", "seg", "ter", "qua", "qui", "sex", "sáb" }, new[] { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" }); } }
    }

    internal static class Data
    {
        private static readonly HttpClient Http = MakeClient();

        private static HttpClient MakeClient()
        {
            HttpClient c = new HttpClient();
            c.DefaultRequestHeaders.TryAppendWithoutValidation("User-Agent", "Mozilla/5.0 (Windows Phone 10.0; Android 6.0.1; Microsoft; Lumia 950 XL) AppleWebKit/537.36 Mobile Safari/537.36 Edge/15.15254");
            return c;
        }

        private static ApplicationDataContainer Store { get { return ApplicationData.Current.LocalSettings; } }

        // ---- settings ----

        public static bool Flag(string key, bool def)
        {
            object v;
            return Store.Values.TryGetValue(key, out v) && v is bool ? (bool)v : def;
        }

        public static void SetFlag(string key, bool value) { Store.Values[key] = value; }

        public static string Text(string key, string def)
        {
            object v;
            return Store.Values.TryGetValue(key, out v) && v is string ? (string)v : def;
        }

        public static void SetText(string key, string value) { Store.Values[key] = value; }

        // ---- the web ----

        internal static async Task<string> GetAsync(string url)
        {
            using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(12)))
            {
                HttpResponseMessage r = await Http.GetAsync(new Uri(url)).AsTask(cts.Token);
                r.EnsureSuccessStatusCode();
                // the bytes are read here and decoded by what the document says of itself: some feeds send no charset and the phone would guess a Western one
                Windows.Storage.Streams.IBuffer buffer = await r.Content.ReadAsBufferAsync();
                byte[] bytes = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(buffer);
                string head = System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200)).ToLowerInvariant();
                string text;
                if (head.Contains("iso-8859-1") || head.Contains("windows-1252"))
                {
                    char[] chars = new char[bytes.Length];
                    for (int i = 0; i < bytes.Length; i++) chars[i] = (char)bytes[i];
                    text = new string(chars);
                }
                else text = System.Text.Encoding.UTF8.GetString(bytes, 0, bytes.Length);
                if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
                // a few feeds send two documents one after the other: only the first is read
                int end = text.IndexOf("</rss>", StringComparison.Ordinal);
                if (end > 0 && end + 6 < text.TrimEnd().Length) text = text.Substring(0, end + 6);
                return text;
            }
        }

        // ---- weather: Open-Meteo, no key ----

        public static async Task<Geopoint> WhereAsync()
        {
            try
            {
                if (Flag("useGps", true) && await Geolocator.RequestAccessAsync() == GeolocationAccessStatus.Allowed)
                {
                    Geolocator g = new Geolocator { DesiredAccuracyInMeters = 5000 };
                    Geoposition p = await g.GetGeopositionAsync(TimeSpan.FromHours(2), TimeSpan.FromSeconds(5));
                    Store.Values["gpsLat"] = p.Coordinate.Point.Position.Latitude.ToString(CultureInfo.InvariantCulture);
                    Store.Values["gpsLon"] = p.Coordinate.Point.Position.Longitude.ToString(CultureInfo.InvariantCulture);
                    return p.Coordinate.Point;
                }
            }
            catch (Exception) { }
            double lat, lon;
            if (double.TryParse(Text("lat", string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
                double.TryParse(Text("lon", string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out lon))
                return new Geopoint(new BasicGeoposition { Latitude = lat, Longitude = lon });
            // a cold GPS that ran out of time: where it was last
            if (Flag("useGps", true) && double.TryParse(Text("gpsLat", string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
                double.TryParse(Text("gpsLon", string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out lon))
                return new Geopoint(new BasicGeoposition { Latitude = lat, Longitude = lon });
            return null;   // no GPS and no city: the weather card asks for a city instead of showing somebody else's
        }

        public static async Task<string> FindCityAsync(string name)
        {
            string raw = await GetAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&language=" + Profile.Lang + "&name=" + Uri.EscapeDataString(name));
            JsonObject o = JsonObject.Parse(raw);
            if (!o.ContainsKey("results")) return null;
            JsonObject r = o.GetNamedArray("results").GetObjectAt(0);
            Store.Values["lat"] = r.GetNamedNumber("latitude").ToString(CultureInfo.InvariantCulture);
            Store.Values["lon"] = r.GetNamedNumber("longitude").ToString(CultureInfo.InvariantCulture);
            string place = r.GetNamedString("name");
            Store.Values["place"] = place;
            return place;
        }

        // the last weather, kept so the first screen has it before the network answers
        public static string PackWeather(WeatherNow w)
        {
            JsonObject o = new JsonObject();
            o["place"] = JsonValue.CreateStringValue(w.Place ?? string.Empty);
            o["n"] = JsonValue.CreateStringValue(string.Join("|", new[] { w.Temp, w.Feels, w.Code, w.RainNext12, w.Max, w.Min }.Select(i => i.ToString(CultureInfo.InvariantCulture))));
            o["wind"] = JsonValue.CreateNumberValue(w.Wind);
            o["night"] = JsonValue.CreateBooleanValue(w.Night);
            JsonArray days = new JsonArray();
            foreach (Day d in w.Days) days.Add(JsonValue.CreateStringValue(string.Join("", d.Name, d.Glyph, d.Max, d.Min, d.Rain)));
            o["days"] = days;
            return o.Stringify();
        }

        public static WeatherNow UnpackWeather(string raw)
        {
            JsonObject o;
            if (string.IsNullOrEmpty(raw) || !JsonObject.TryParse(raw, out o)) return null;
            try
            {
                int[] n = o.GetNamedString("n").Split('|').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                WeatherNow w = new WeatherNow { Place = o.GetNamedString("place", string.Empty), Temp = n[0], Feels = n[1], Code = n[2], RainNext12 = n[3], Max = n[4], Min = n[5], Wind = o.GetNamedNumber("wind", 0), Night = o.GetNamedBoolean("night", false) };
                foreach (IJsonValue v in o.GetNamedArray("days", new JsonArray()))
                {
                    string[] p = v.GetString().Split('');
                    if (p.Length == 5) w.Days.Add(new Day { Name = p[0], Glyph = p[1], Max = p[2], Min = p[3], Rain = p[4] });
                }
                return w;
            }
            catch (Exception) { return null; }
        }

        /// <summary>True after a weather call found neither GPS nor a chosen city.</summary>
        public static bool NoPlace;

        public static async Task<WeatherNow> WeatherAsync()
        {
#if DEBUG
            return await Task.FromResult(Fakes.Weather());
#else
            Geopoint at = await WhereAsync();
            NoPlace = at == null;
            if (at == null) return null;
            double lat = at.Position.Latitude, lon = at.Position.Longitude;
            string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString(CultureInfo.InvariantCulture) + "&longitude=" + lon.ToString(CultureInfo.InvariantCulture)
                + "&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m,is_day&hourly=precipitation_probability"
                + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=7"
                + (Profile.Imperial ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : string.Empty);
            JsonObject o = JsonObject.Parse(await GetAsync(url));
            JsonObject cur = o.GetNamedObject("current");
            WeatherNow w = new WeatherNow { Latitude = lat, Longitude = lon };
            w.Temp = (int)Math.Round(cur.GetNamedNumber("temperature_2m"));
            w.Feels = (int)Math.Round(cur.GetNamedNumber("apparent_temperature"));
            w.Code = (int)cur.GetNamedNumber("weather_code");
            w.Wind = cur.GetNamedNumber("wind_speed_10m");
            w.Night = cur.GetNamedNumber("is_day") < 1;
            w.Place = Flag("useGps", true) ? L.T("perto de ti", "near you") : Text("place", string.Empty);
            JsonObject daily = o.GetNamedObject("daily");
            JsonArray codes = daily.GetNamedArray("weather_code"), max = daily.GetNamedArray("temperature_2m_max"), min = daily.GetNamedArray("temperature_2m_min");
            JsonArray rain = daily.GetNamedArray("precipitation_probability_max"), dates = daily.GetNamedArray("time");
            for (int i = 0; i < codes.Count; i++)
            {
                DateTime d = DateTime.Parse(dates.GetStringAt((uint)i), CultureInfo.InvariantCulture);
                w.Days.Add(new Day
                {
                    Name = i == 0 ? L.T("hoje", "today") : i == 1 ? L.T("amanhã", "tmrw") : Palette.DayNames[(int)d.DayOfWeek],
                    Glyph = Palette.WeatherGlyph((int)codes.GetNumberAt((uint)i), false),
                    Max = Math.Round(max.GetNumberAt((uint)i)) + "°",
                    Min = Math.Round(min.GetNumberAt((uint)i)) + "°",
                    Rain = rain[i].ValueType == JsonValueType.Number ? (int)rain.GetNumberAt((uint)i) + "%" : "—"
                });
            }
            w.Max = (int)Math.Round(max.GetNumberAt(0));
            w.Min = (int)Math.Round(min.GetNumberAt(0));
            // the highest chance of rain in the next 12 hours
            JsonArray hours = o.GetNamedObject("hourly").GetNamedArray("precipitation_probability");
            int start = DateTime.Now.Hour, best = 0;
            for (int i = start; i < Math.Min(hours.Count, start + 12); i++)
                if (hours[i].ValueType == JsonValueType.Number) best = Math.Max(best, (int)hours.GetNumberAt((uint)i));
            w.RainNext12 = best;
            return w;
#endif
        }

        // ---- news and sport: RSS ----

        // what the person chose at the start (their country's sources, their club): see Profile
        public static string[][] NewsFeeds { get { return Profile.NewsFeeds(); } }
        public static string[][] SportFeeds { get { return Profile.SportFeeds(); } }

        // an empty name means the items carry their own publisher (Google News)
        public static readonly string[][] PtNews =
        {
            new[] { "RTP", "https://www.rtp.pt/noticias/rss" },
            new[] { "Observador", "https://observador.pt/feed/" },
            new[] { "Público", "https://feeds.feedburner.com/PublicoRSS" },
            new[] { "CNN Portugal", "https://cnnportugal.iol.pt/rss" },
            new[] { "TVI Notícias", "https://tvi.iol.pt/rss" },
            new[] { "Sapo 24", "https://24.sapo.pt/rss" },
            new[] { "Correio da Manhã", "https://www.cmjornal.pt/rss" },
            new[] { "Sábado", "https://www.sabado.pt/rss" },
            new[] { "Visão", "https://visao.pt/feed/" },
            new[] { "ECO", "https://eco.sapo.pt/feed/" },   // no Google News here: its stories cannot be read inside the app
            new[] { "BBC Português", "https://feeds.bbci.co.uk/portuguese/rss.xml" },
            new[] { "DW Português", "https://rss.dw.com/rdf/rss-br-all" }
        };

        public static readonly string[][] WorldFeeds =
        {
            new[] { "BBC News", "https://feeds.bbci.co.uk/news/world/rss.xml" },
            new[] { "The Guardian", "https://www.theguardian.com/world/rss" },
            new[] { "Al Jazeera", "https://www.aljazeera.com/xml/rss/all.xml" },
            new[] { "Euronews", "https://www.euronews.com/rss?format=mrss" },
            new[] { "France 24", "https://www.france24.com/en/rss" },
            new[] { "RFI", "https://www.rfi.fr/pt/rss" },
            new[] { "NPR", "https://feeds.npr.org/1001/rss.xml" },
            new[] { "El País", "https://feeds.elpais.com/mrss-s/pages/ep/site/elpais.com/portada" },
            new[] { "", "https://news.google.com/rss/headlines/section/topic/WORLD?hl=pt-PT&gl=PT&ceid=PT:pt-150" }
        };

        // the topics followed on X, as feeds: a search of Google News (no key, no account) and the sources that write most about each
        public static readonly string[][] IranFeeds =
        {
            new[] { "", "https://news.google.com/rss/search?q=Ir%C3%A3o+conflito&hl=pt-PT&gl=PT&ceid=PT:pt-150" },
            new[] { "", "https://news.google.com/rss/search?q=Iran+war&hl=en&gl=US&ceid=US:en" },
            new[] { "BBC Médio Oriente", "https://feeds.bbci.co.uk/news/world/middle_east/rss.xml" },
            new[] { "Al Jazeera", "https://www.aljazeera.com/xml/rss/all.xml" }
        };

        public static readonly string[][] FootballFeeds =
        {
            new[] { "Record", "https://www.record.pt/rss" },
            new[] { "Maisfutebol", "https://maisfutebol.iol.pt/rss" },
            new[] { "A Bola", "https://www.abola.pt/rss-articles.xml" },
            new[] { "zerozero", "https://www.zerozero.pt/rss/noticias.php" }
        };

        public static readonly string[][] MarketFeeds =
        {
            new[] { "", "https://news.google.com/rss/search?q=a%C3%A7%C3%B5es+bolsa+mercados&hl=pt-PT&gl=PT&ceid=PT:pt-150" },
            new[] { "", "https://news.google.com/rss/search?q=stock+market&hl=en&gl=US&ceid=US:en" }
        };

        public static readonly string[][] PoliticsFeeds =
        {
            new[] { "Observador", "https://observador.pt/seccao/politica/feed/" },
            new[] { "", "https://news.google.com/rss/search?q=pol%C3%ADtica&hl=pt-PT&gl=PT&ceid=PT:pt-150" }
        };

        public static readonly string[][] AiFeeds =
        {
            new[] { "", "https://news.google.com/rss/search?q=intelig%C3%AAncia+artificial&hl=pt-PT&gl=PT&ceid=PT:pt-150" },
            new[] { "", "https://news.google.com/rss/search?q=OpenAI+OR+Anthropic+OR+Gemini&hl=en&gl=US&ceid=US:en" },
            new[] { "The Verge", "https://www.theverge.com/rss/ai-artificial-intelligence/index.xml" }
        };

        public static readonly string[][] StartupFeeds =
        {
            new[] { "", "https://news.google.com/rss/search?q=startups&hl=pt-PT&gl=PT&ceid=PT:pt-150" },
            new[] { "TechCrunch", "https://techcrunch.com/category/startups/feed/" },
            new[] { "ECO", "https://eco.sapo.pt/feed/" }
        };

        public static readonly string[][] PtSport =
        {
            new[] { "Record", "https://www.record.pt/rss" },
            new[] { "Maisfutebol", "https://maisfutebol.iol.pt/rss" },
            new[] { "", "https://news.google.com/rss/headlines/section/topic/SPORTS?hl=pt-PT&gl=PT&ceid=PT:pt-150" },
            new[] { "BBC Sport", "https://feeds.bbci.co.uk/sport/football/rss.xml" },
            new[] { "Sky Sports", "https://www.skysports.com/rss/12040" },
            new[] { "The Guardian", "https://www.theguardian.com/football/rss" },
            new[] { "Marca", "https://e00-marca.uecdn.es/rss/portada.xml" },
            new[] { "Gazzetta", "https://www.gazzetta.it/rss/home.xml" },
            new[] { "Football Italia", "https://football-italia.net/feed/" },
            new[] { "BBC Sport", "https://feeds.bbci.co.uk/sport/rss.xml" },
            new[] { "BBC F1", "https://feeds.bbci.co.uk/sport/formula1/rss.xml" },
            new[] { "Autosport", "https://www.autosport.com/rss/feed/all" },
            new[] { "BBC Ténis", "https://feeds.bbci.co.uk/sport/tennis/rss.xml" },
            new[] { "BBC Basquetebol", "https://feeds.bbci.co.uk/sport/basketball/rss.xml" },
            new[] { "Cyclingnews", "https://www.cyclingnews.com/feeds.xml" },
            new[] { "Andebol", "https://www.fpa.pt/feed" }
        };

        public static readonly string[][] EconomyFeeds =
        {
            new[] { "ECO", "https://eco.sapo.pt/feed/" },
            new[] { "Jornal de Negócios", "https://www.jornaldenegocios.pt/rss" },
            new[] { "Jornal Económico", "https://jornaleconomico.sapo.pt/feed/" },
            new[] { "Observador", "https://observador.pt/seccao/economia/feed/" },
            new[] { "Executive Digest", "https://executivedigest.sapo.pt/feed/" },
            new[] { "Bloomberg", "https://feeds.bloomberg.com/markets/news.rss" },
            new[] { "Investing", "https://www.investing.com/rss/news.rss" }
        };

        public static readonly string[][] TechFeeds =
        {
            new[] { "Sapo Tek", "https://tek.sapo.pt/rss" },
            new[] { "Pplware", "https://pplware.sapo.pt/feed/" },
            new[] { "Ars Technica", "https://feeds.arstechnica.com/arstechnica/index" },
            new[] { "The Verge", "https://www.theverge.com/rss/index.xml" },
            new[] { "Wired", "https://www.wired.com/feed/rss" },
            new[] { "Hacker News", "https://hnrss.org/frontpage" },
            new[] { "NASA", "https://www.nasa.gov/feed/" },
            new[] { "Science Daily", "https://www.sciencedaily.com/rss/all.xml" },
            new[] { "Nature", "https://www.nature.com/nature.rss" }
        };

        public static readonly string[][] CultureFeeds =
        {
            new[] { "Observador", "https://observador.pt/seccao/cultura/feed/" },
            new[] { "Rotten Tomatoes", "https://editorial.rottentomatoes.com/feed/" },
            new[] { "Variety", "https://variety.com/feed/" },
            new[] { "Rolling Stone", "https://www.rollingstone.com/feed/" },
            new[] { "Pitchfork", "https://pitchfork.com/feed/feed-news/rss" }
        };

        private static string Child(XElement item, params string[] names)
        {
            foreach (string n in names)
            {
                XElement e = item.Elements().FirstOrDefault(x => x.Name.LocalName == n);
                if (e != null && e.Value.Trim().Length > 0) return e.Value.Trim();
            }
            return string.Empty;
        }

        private static readonly Regex ImgSrc = new Regex("<img\\b[^>]*?(?:data-src|src)\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex TagsRx = new Regex("<[^>]+>");

        private static bool Picture(string url, string type, string medium)
        {
            if (string.IsNullOrEmpty(url)) return false;
            string low = url.ToLowerInvariant();
            if (low.Contains("logo") || low.Contains("emoji") || low.Contains("icon") || low.Contains("pixel") || low.EndsWith(".svg", StringComparison.Ordinal) || low.EndsWith(".gif", StringComparison.Ordinal)) return false;
            if ((type ?? string.Empty).StartsWith("image", StringComparison.OrdinalIgnoreCase) || medium == "image") return true;
            return Regex.IsMatch(low, @"\.(jpe?g|png|webp)(\?|$)");
        }

        // the picture of an item: the feed's own thumbnail or enclosure first, then the first picture inside its text
        private static string ThumbOf(XElement item, string html)
        {
            foreach (XElement e in item.Descendants())
            {
                string n = e.Name.LocalName;
                if (n != "thumbnail" && n != "content" && n != "enclosure" && n != "image") continue;
                string url = (string)e.Attribute("url") ?? (string)e.Attribute("href");
                if (n == "image" && string.IsNullOrEmpty(url) && e.Value.StartsWith("http", StringComparison.Ordinal)) url = e.Value.Trim();
                if (n == "thumbnail" ? !string.IsNullOrEmpty(url) : Picture(url, (string)e.Attribute("type"), (string)e.Attribute("medium"))) return url;
            }
            Match m = ImgSrc.Match(html ?? string.Empty);
            return m.Success && Picture(m.Groups[1].Value, null, null) ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) : string.Empty;
        }

        private static string SummaryOf(string html, string title)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string s = WebDecode(TagsRx.Replace(WebDecode(html), " "));
            // the tails that sites add to their feeds are not part of the story
            foreach (string tail in new[] { "The post ", "Continuar a ler", "Continue a ler", "Leia mais", "Read more", "Ler mais", "[…]", "[&#8230;]", "Saiba mais" })
            {
                int cut = s.IndexOf(tail, StringComparison.OrdinalIgnoreCase);
                if (cut > 40) s = s.Substring(0, cut);
            }
            s = s.Trim();
            if (s.Length > 700) s = s.Substring(0, 700).TrimEnd() + "\u2026";
            string a = Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]", string.Empty);
            string b = Regex.Replace((title ?? string.Empty).ToLowerInvariant(), @"[^a-z0-9]", string.Empty);
            return s.Length < 25 || a.StartsWith(b, StringComparison.Ordinal) && a.Length < b.Length + 20 ? string.Empty : s;
        }

        // a feed whose items carry their own publisher ("title - Publisher"), as Google News does, has an empty source here
        private static async Task<List<Headline>> OneFeedAsync(string source, string url)
        {
            List<Headline> list = new List<Headline>();
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                string xml = await GetAsync(url);
                // the parsing and the clean-up of twenty items per feed are real work: not on the screen's thread
                list = await Task.Run(() =>
                {
                    List<Headline> found = new List<Headline>();
                    XDocument doc = XDocument.Parse(xml);
                foreach (XElement item in doc.Descendants().Where(x => x.Name.LocalName == "item" || x.Name.LocalName == "entry").Take(20))
                {
                    string title = Child(item, "title");
                    string from = source;
                    if (source.Length == 0)
                    {
                        int cut = title.LastIndexOf(" - ", StringComparison.Ordinal);
                        if (cut > 0) { from = title.Substring(cut + 3).Trim(); title = title.Substring(0, cut).Trim(); }
                        else from = "Google Notícias";
                    }
                    DateTimeOffset date;
                    string pub = Child(item, "pubDate", "published", "updated", "date");
                    if (string.IsNullOrEmpty(pub) || !DateTimeOffset.TryParse(pub, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) date = DateTimeOffset.Now;
                    string link = Child(item, "link");
                    if (link.Length == 0)
                    {
                        XElement l = item.Elements().FirstOrDefault(x => x.Name.LocalName == "link" && (string)x.Attribute("href") != null && ((string)x.Attribute("rel") == null || (string)x.Attribute("rel") == "alternate"));
                        if (l != null) link = (string)l.Attribute("href");
                    }
                    string html = Child(item, "encoded", "description", "summary", "content");
                    string title2 = WebDecode(title);
                    // Google News gives a list of related links as its description: no summary, no picture
                    bool google = source.Length == 0;
                    if (title2.Length > 0) found.Add(new Headline { Title = title2, Source = from, Link = link, Date = date, Summary = google ? string.Empty : SummaryOf(Child(item, "description", "summary", "encoded", "content"), title2), Thumb = google ? string.Empty : ThumbOf(item, html) });
                }
                    return found;
                });
            }
            catch (Exception ex) { Note(url + " -> " + ex.GetType().Name + ": " + ex.Message); }
            Note(url + ": " + list.Count + " itens em " + clock.ElapsedMilliseconds + " ms");
            return list;
        }

        // the last failures, kept in the app's local folder (feeds.log): a feed that stops answering says why
        public static void Note(string line)
        {
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "feeds.log"), DateTime.Now.ToString("HH:mm:ss") + "  " + line + Environment.NewLine); }
            catch (Exception) { }
        }

        private static string WebDecode(string s)
        {
            // some feeds wrap a title in CDATA twice: the inner wrapper arrives as text
            s = Regex.Replace(s, @"<!\[CDATA\[|\]\]>", string.Empty);
            return Regex.Replace(System.Net.WebUtility.HtmlDecode(s), @"\s+", " ").Trim();
        }

        /// <summary>Headlines kept per list: fewer where the phone gives the app little memory (a Lumia with 1 GB).</summary>
        public static int MaxHeadlines { get { return Windows.System.MemoryManager.AppMemoryUsageLimit < 400UL * 1024 * 1024 ? 24 : 40; } }

        public static async Task<List<Headline>> FeedsAsync(string[][] feeds, int max)
        {
#if DEBUG
            await Task.CompletedTask;
            if (feeds != null) return Fakes.News(feeds.Length);
#endif
            // the slowest feed does not hold the rest back: after the deadline, what has come is what is shown
            Task<List<Headline>>[] tasks = feeds.Select(f => OneFeedAsync(f[0], f[1])).ToArray();
            await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(5000));
            List<Headline>[] all = tasks.Where(t => t.Status == TaskStatus.RanToCompletion).Select(t => t.Result).ToArray();
            List<Headline> merged = new List<Headline>();
            HashSet<string> seen = new HashSet<string>();
            foreach (Headline h in all.SelectMany(l => l).OrderByDescending(h => h.Date))
            {
                string key = Regex.Replace(h.Title.ToLowerInvariant(), @"[^a-z0-9]", string.Empty);
                if (key.Length > 28) key = key.Substring(0, 28);
                if (seen.Add(key)) merged.Add(h);
                if (merged.Count >= max) break;
            }
            return merged;
        }

        // ---- calendar ----

        /// <summary>The last reading of the calendar went well: an empty list is then really nothing booked.</summary>
        internal static bool AgendaRead = true;
        public static async Task<List<Appt>> AgendaAsync(int days)
        {
#if DEBUG
            return await Task.FromResult(Fakes.Agenda());
#else
            List<Appt> list = new List<Appt>();
            try
            {
                AppointmentStore store = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AllCalendarsReadOnly); AgendaRead = true;
                FindAppointmentsOptions options = new FindAppointmentsOptions { MaxCount = 40 };
                options.FetchProperties.Add(AppointmentProperties.Subject);
                options.FetchProperties.Add(AppointmentProperties.StartTime);
                options.FetchProperties.Add(AppointmentProperties.Location);
                options.FetchProperties.Add(AppointmentProperties.Duration);
                options.FetchProperties.Add(AppointmentProperties.AllDay);
                foreach (Appointment a in await store.FindAppointmentsAsync(DateTimeOffset.Now.Date, TimeSpan.FromDays(days), options))
                {
                    DateTime start = a.StartTime.LocalDateTime;
                    string day = start.Date == DateTime.Today ? L.T("hoje", "today") : start.Date == DateTime.Today.AddDays(1) ? L.T("amanhã", "tomorrow") : Palette.DayNames[(int)start.DayOfWeek] + " " + start.Day;
                    list.Add(new Appt { Subject = a.Subject, Where = a.Location, Day = day, When = a.AllDay ? L.T("dia todo", "all day") : start.ToString("HH:mm", CultureInfo.InvariantCulture), Start = start, End = a.AllDay ? DateTime.MinValue : start + (a.Duration > TimeSpan.FromMinutes(15) ? a.Duration : TimeSpan.FromMinutes(15)) });
                }
            }
            catch (Exception) { AgendaRead = false; }
            // the reminders of the Notas in the same list, in their place by time (the late ones first)
            try { list.AddRange(await Lembrar.AgendaAsync(days)); } catch (Exception) { }
            list.Sort((x, y) => x.Start.CompareTo(y.Start));
            return list;
#endif
        }

        // ---- people ----

        public static async Task<List<Person>> PeopleAsync(string query)
        {
            List<Person> list = new List<Person>();
            try
            {
                ContactStore store = await ContactManager.RequestStoreAsync(ContactStoreAccessType.AllContactsReadOnly);
                if (store == null) return list;
                ContactReader reader = store.GetContactReader(new ContactQueryOptions(query, ContactQuerySearchFields.Name));
                ContactBatch batch = await reader.ReadBatchAsync();
                foreach (Contact c in batch.Contacts.Take(8))
                {
                    string phone = c.Phones.Count > 0 ? c.Phones[0].Number : string.Empty;
                    string name = c.DisplayName ?? string.Empty;
                    string[] parts = name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    string ini = parts.Length == 0 ? "?" : parts.Length == 1 ? parts[0].Substring(0, 1) : parts[0].Substring(0, 1) + parts[parts.Length - 1].Substring(0, 1);
                    list.Add(new Person { Name = name, Phone = phone, Initials = ini.ToUpperInvariant() });
                }
            }
            catch (Exception) { }
            return list;
        }

        // ---- the last answer, kept so the app opens at once and the tile has something to show ----

        // a settings value is limited to 8 KB and a day of headlines is more: the last answers live in files
        private static string KeptPath(string key) { return System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, key + ".json"); }

        public static void Keep(string key, string json)
        {
            try { System.IO.File.WriteAllText(KeptPath(key), json); Store.Values["t." + key] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }
            catch (Exception ex) { Note("guardar " + key + ": " + ex.Message); }
        }

        /// <summary>Seconds since this answer was kept; a huge number when it never was.</summary>
        public static long KeptAgeSeconds(string key)
        {
            object v;
            long t = Store.Values.TryGetValue("t." + key, out v) && v is long ? (long)v : 0;
            return t > 0 ? Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - t) : long.MaxValue / 2;
        }

        public static string Kept(string key)
        {
            try { return System.IO.File.Exists(KeptPath(key)) ? System.IO.File.ReadAllText(KeptPath(key)) : null; }
            catch (Exception) { return null; }
        }

        public static string Pack(List<Headline> list)
        {
            JsonArray a = new JsonArray();
            foreach (Headline h in list)
            {
                JsonObject o = new JsonObject();
                o["t"] = JsonValue.CreateStringValue(h.Title);
                o["s"] = JsonValue.CreateStringValue(h.Source);
                o["l"] = JsonValue.CreateStringValue(h.Link ?? string.Empty);
                o["d"] = JsonValue.CreateStringValue(h.Date.ToString("o", CultureInfo.InvariantCulture));
                o["m"] = JsonValue.CreateStringValue(h.Summary ?? string.Empty);
                o["i"] = JsonValue.CreateStringValue(h.Thumb ?? string.Empty);
                a.Add(o);
            }
            return a.Stringify();
        }

        public static List<Headline> Unpack(string json)
        {
            List<Headline> list = new List<Headline>();
            JsonArray a;
            if (json == null || !JsonArray.TryParse(json, out a)) return list;
            foreach (IJsonValue v in a) list.Add(UnpackOne(v.GetObject()));
            return list;
        }

        public static Headline UnpackOne(JsonObject o)
        {
            return new Headline { Title = o.GetNamedString("t"), Source = o.GetNamedString("s"), Link = o.GetNamedString("l"), Date = DateTimeOffset.Parse(o.GetNamedString("d"), CultureInfo.InvariantCulture), Summary = o.GetNamedString("m", string.Empty), Thumb = o.GetNamedString("i", string.Empty) };
        }
    }
}

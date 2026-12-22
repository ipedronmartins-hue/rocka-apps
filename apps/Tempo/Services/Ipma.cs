using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.Storage;

namespace Tempo
{
    internal sealed class City
    {
        public int Id { get; set; }
        public string Name { get; set; }
    }

    internal sealed class Day
    {
        public DateTime Date { get; set; }
        public double Min { get; set; }
        public double Max { get; set; }
        public double RainProb { get; set; }
        public int Type { get; set; }
        public string Wind { get; set; }
    }

    /// <summary>Falha com mensagem pronta a mostrar.</summary>
    internal sealed class TempoException : Exception
    {
        public TempoException(string message) : base(message) { }
    }

    // Previsao oficial do IPMA (api.ipma.pt, sem chave). Guarda a ultima resposta para funcionar sem rede.
    internal static class Ipma
    {
        private const string Base = "https://api.ipma.pt/open-data/";
        public const int DefaultCity = 1131200;   // Porto

        public static bool LastFromCache;
        public static DateTime LastUpdated;

        private static async Task<string> GetAsync(string path, string cacheName)
        {
            string fetched = null;
            Exception failure = null;
            try
            {
                using (HttpClient http = new HttpClient())
                {
                    http.Timeout = TimeSpan.FromSeconds(20);
                    fetched = await http.GetStringAsync(Base + path);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            // so entra na cache o que for JSON valido (portal cativo ou resposta cortada nao a estragam)
            if (fetched != null)
            {
                try { JObject.Parse(fetched); }
                catch (Exception ex) { failure = ex; fetched = null; }
            }

            if (fetched != null)
            {
                await WriteCacheAsync(cacheName, fetched);
                LastFromCache = false;
                LastUpdated = DateTime.Now;
                return fetched;
            }

            // sem rede (ou certificado nao reconhecido): usa a ultima resposta guardada, se existir
            string cached = await ReadCacheAsync(cacheName);
            if (cached != null)
            {
                LastFromCache = true;
                return cached;
            }
            throw new TempoException(Explain(failure));
        }

        // 0x80072F0D = certificado de uma autoridade que o telemovel nao conhece
        private static string Explain(Exception ex)
        {
            Exception root = ex.GetBaseException();
            string m = root.Message ?? string.Empty;
            if (root.HResult == unchecked((int)0x80072F0D) || m.IndexOf("certificate", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("0x80072F0D", StringComparison.OrdinalIgnoreCase) >= 0)
                return "O telemóvel não reconhece o certificado do IPMA.";
            return "o IPMA não respondeu. " + Rocka.Falhas.Say(root);
        }

        private static async Task<string> ReadCacheAsync(string name)
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(name);
                return await FileIO.ReadTextAsync(file);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static async Task WriteCacheAsync(string name, string text)
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(file, text);
            }
            catch (Exception)
            {
            }
        }

        public static async Task<List<City>> CitiesAsync()
        {
            JObject json = JObject.Parse(await GetAsync("distrits-islands.json", "cities.json"));
            return json["data"].OfType<JObject>()
                .Select(c => new City { Id = (int)c["globalIdLocal"], Name = (string)c["local"] })
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static async Task<Dictionary<int, string>> TypesAsync()
        {
            JObject json = JObject.Parse(await GetAsync("weather-type-classe.json", "types.json"));
            Dictionary<int, string> map = new Dictionary<int, string>();
            foreach (JObject t in json["data"].OfType<JObject>()) map[(int)t["idWeatherType"]] = (string)t["descWeatherTypePT"];
            return map;
        }

        public static async Task<List<Day>> ForecastAsync(int cityId)
        {
            JObject json = JObject.Parse(await GetAsync("forecast/meteorology/cities/daily/" + cityId + ".json", "f-" + cityId + ".json"));
            List<Day> days = new List<Day>();
            foreach (JObject d in json["data"].OfType<JObject>())
            {
                days.Add(new Day
                {
                    Date = DateTime.ParseExact((string)d["forecastDate"], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    Min = ParseNumber((string)d["tMin"]),
                    Max = ParseNumber((string)d["tMax"]),
                    RainProb = ParseNumber((string)d["precipitaProb"]),
                    Type = (int)d["idWeatherType"],
                    Wind = (string)d["predWindDir"]
                });
            }
            // com cache antiga o primeiro dia pode ser ontem: nao se mostra como "hoje"
            List<Day> current = days.Where(x => x.Date >= DateTime.Today).ToList();
            return current.Count > 0 ? current : days;
        }

        private static double ParseNumber(string s)
        {
            double v;
            return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        // cidade escolhida (guardada no telemovel)
        public static int SelectedCity
        {
            get
            {
                object v;
                return ApplicationData.Current.LocalSettings.Values.TryGetValue("city", out v) && v is int ? (int)v : DefaultCity;
            }
            set { ApplicationData.Current.LocalSettings.Values["city"] = value; }
        }

        public static string SelectedCityName
        {
            get
            {
                object v;
                return ApplicationData.Current.LocalSettings.Values.TryGetValue("cityName", out v) ? v as string : "Porto";
            }
            set { ApplicationData.Current.LocalSettings.Values["cityName"] = value; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Data.Json;
using Windows.Storage;

namespace Cortana
{
    /// <summary>A country's sources: its own papers and channels, and Google News in its language (which carries every publisher).</summary>
    public sealed class Country
    {
        public string Code, Name, Hl, Gl, Ceid;
        public string[][] News, Sport;

        public string Google(string topic = null)
        {
            string q = "hl=" + Hl + "&gl=" + Gl + "&ceid=" + Ceid;
            return topic == null ? "https://news.google.com/rss?" + q : "https://news.google.com/rss/headlines/section/topic/" + topic + "?" + q;
        }

        public string Search(string words) { return "https://news.google.com/rss/search?q=" + Uri.EscapeDataString(words) + "&hl=" + Hl + "&gl=" + Gl + "&ceid=" + Ceid; }
    }

    // Who uses the assistant: name, country, club and the sources chosen at the first start. Nothing of this leaves the phone.
    // Until it is filled in, the app asks for it (SetupPage); the old settings (city, GPS) are kept as they were.
    internal static class Profile
    {
        public static readonly Country[] Countries =
        {
            new Country { Code = "PT", Name = "Portugal", Hl = "pt-PT", Gl = "PT", Ceid = "PT:pt-150", News = Data.PtNews, Sport = Data.PtSport },
            new Country { Code = "BR", Name = "Brasil", Hl = "pt-BR", Gl = "BR", Ceid = "BR:pt-419",
                News = new[] { new[] { "g1", "https://g1.globo.com/rss/g1/" }, new[] { "Folha", "https://feeds.folha.uol.com.br/emcimadahora/rss091.xml" }, new[] { "BBC Brasil", "https://feeds.bbci.co.uk/portuguese/rss.xml" }, new[] { "CNN Brasil", "https://www.cnnbrasil.com.br/feed/" } },
                Sport = new[] { new[] { "ge", "https://ge.globo.com/rss/ge/" } } },
            new Country { Code = "ES", Name = "España", Hl = "es", Gl = "ES", Ceid = "ES:es",
                News = new[] { new[] { "El País", "https://feeds.elpais.com/mrss-s/pages/ep/site/elpais.com/portada" }, new[] { "RTVE", "https://api2.rtve.es/rss/temas_noticias.xml" }, new[] { "20minutos", "https://www.20minutos.es/rss/" }, new[] { "El Mundo", "https://e00-elmundo.uecdn.es/elmundo/rss/portada.xml" } },
                Sport = new[] { new[] { "Marca", "https://e00-marca.uecdn.es/rss/portada.xml" }, new[] { "AS", "https://feeds.as.com/mrss-s/pages/as/site/as.com/portada/" }, new[] { "Mundo Deportivo", "https://www.mundodeportivo.com/rss/home" } } },
            new Country { Code = "FR", Name = "France", Hl = "fr", Gl = "FR", Ceid = "FR:fr",
                News = new[] { new[] { "Le Monde", "https://www.lemonde.fr/rss/une.xml" }, new[] { "franceinfo", "https://www.francetvinfo.fr/titres.rss" }, new[] { "France 24", "https://www.france24.com/fr/rss" }, new[] { "Le Figaro", "https://www.lefigaro.fr/rss/figaro_actualites.xml" } },
                Sport = new[] { new[] { "L'Équipe", "https://dwh.lequipe.fr/api/edito/rss?path=/" }, new[] { "RMC Sport", "https://rmcsport.bfmtv.com/rss/football/" } } },
            new Country { Code = "GB", Name = "United Kingdom", Hl = "en-GB", Gl = "GB", Ceid = "GB:en",
                News = new[] { new[] { "BBC News", "https://feeds.bbci.co.uk/news/rss.xml" }, new[] { "The Guardian", "https://www.theguardian.com/uk/rss" }, new[] { "Sky News", "https://feeds.skynews.com/feeds/rss/home.xml" } },
                Sport = new[] { new[] { "BBC Sport", "https://feeds.bbci.co.uk/sport/rss.xml" }, new[] { "Sky Sports", "https://www.skysports.com/rss/12040" }, new[] { "The Guardian", "https://www.theguardian.com/football/rss" } } },
            new Country { Code = "US", Name = "United States", Hl = "en-US", Gl = "US", Ceid = "US:en",
                News = new[] { new[] { "NPR", "https://feeds.npr.org/1001/rss.xml" }, new[] { "The New York Times", "https://rss.nytimes.com/services/xml/rss/nyt/HomePage.xml" }, new[] { "CNN", "http://rss.cnn.com/rss/edition.rss" }, new[] { "CBS News", "https://www.cbsnews.com/latest/rss/main" } },
                Sport = new[] { new[] { "ESPN", "https://www.espn.com/espn/rss/news" }, new[] { "CBS Sports", "https://www.cbssports.com/rss/headlines/" } } },
            new Country { Code = "DE", Name = "Deutschland", Hl = "de", Gl = "DE", Ceid = "DE:de",
                News = new[] { new[] { "tagesschau", "https://www.tagesschau.de/xml/rss2/" }, new[] { "Der Spiegel", "https://www.spiegel.de/schlagzeilen/index.rss" }, new[] { "DW", "https://rss.dw.com/xml/rss-de-all" }, new[] { "Zeit", "https://newsfeed.zeit.de/index" } },
                Sport = new[] { new[] { "kicker", "https://newsfeed.kicker.de/news/aktuell" }, new[] { "Sportschau", "https://www.sportschau.de/index~rss2.xml" } } },
            new Country { Code = "IT", Name = "Italia", Hl = "it", Gl = "IT", Ceid = "IT:it",
                News = new[] { new[] { "ANSA", "https://www.ansa.it/sito/notizie/topnews/topnews_rss.xml" }, new[] { "la Repubblica", "https://www.repubblica.it/rss/homepage/rss2.0.xml" }, new[] { "Corriere", "https://xml2.corriereobjects.it/rss/homepage.xml" } },
                Sport = new[] { new[] { "Gazzetta", "https://www.gazzetta.it/rss/home.xml" }, new[] { "Corriere dello Sport", "https://www.corrieredellosport.it/rss/calcio" } } },
            // Ukraine: its own papers and public broadcaster, Ukrainian football, and Google News in Ukrainian
            new Country { Code = "UA", Name = "Україна", Hl = "uk", Gl = "UA", Ceid = "UA:uk",
                News = new[] { new[] { "Суспільне", "https://suspilne.media/rss/all.rss" }, new[] { "Українська правда", "https://www.pravda.com.ua/rss/view_news/" }, new[] { "Укрінформ", "https://www.ukrinform.ua/rss/block-lastnews" }, new[] { "УНІАН", "https://rss.unian.net/site/news_ukr.rss" } },
                Sport = new[] { new[] { "Football.ua", "https://football.ua/rss2.ashx" }, new[] { "Sport.ua", "https://sport.ua/rss/all" }, new[] { "iSport.ua", "https://isport.ua/rss/" } } },            new Country { Code = "XX", Name = L.T("Outro país (internacional)", "Other country (international)"), Hl = "en-US", Gl = "US", Ceid = "US:en",
                News = new[] { new[] { "BBC World", "https://feeds.bbci.co.uk/news/world/rss.xml" }, new[] { "Al Jazeera", "https://www.aljazeera.com/xml/rss/all.xml" }, new[] { "The Guardian", "https://www.theguardian.com/world/rss" }, new[] { "Euronews", "https://www.euronews.com/rss?format=mrss" } },
                Sport = new[] { new[] { "BBC Sport", "https://feeds.bbci.co.uk/sport/rss.xml" }, new[] { "ESPN", "https://www.espn.com/espn/rss/news" } } }
        };

        private static Windows.Foundation.Collections.IPropertySet V { get { return ApplicationData.Current.LocalSettings.Values; } }
        private static string Get(string k, string d) { object v = V["p_" + k]; return v as string ?? d; }
        private static void Set(string k, string v) { V["p_" + k] = v ?? string.Empty; }

        public static bool Done { get { return V["p_done"] is bool && (bool)V["p_done"]; } set { V["p_done"] = value; } }
        public static string Name { get { return Get("name", string.Empty); } set { Set("name", value.Trim()); } }
        public static string Club { get { return Get("club", string.Empty); } set { Set("club", value.Trim()); } }
        // the app's language: Portuguese for Portugal and Brazil, English for the rest, unless chosen otherwise
        // the phone's language unless one was chosen in the Cortana's settings (Rocka.Lingua: Portuguese or English)
        public static string Lang { get { return Get("lang", L.PhoneLanguage()); } set { Set("lang", value); } }
        public static string CountryCode { get { return Get("country", DefaultCountry()); } set { Set("country", value); } }
        /// <summary>Fahrenheit and mph (the US); everyone else gets Celsius and km/h.</summary>
        public static bool Imperial { get { return CountryCode == "US"; } }

        public static Country Country { get { return Countries.FirstOrDefault(c => c.Code == CountryCode) ?? Countries.Last(); } }

        private static string DefaultCountry()
        {
            try
            {
                string r = Windows.System.UserProfile.GlobalizationPreferences.HomeGeographicRegion;
                return Countries.Any(c => c.Code == r) ? r : "XX";
            }
            catch (Exception) { return "XX"; }
        }

        /// <summary>The sources turned off at the start (by address); everything else of the country is on.</summary>
        public static HashSet<string> Off
        {
            get { return new HashSet<string>(Get("off", string.Empty).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)); }
            set { Set("off", string.Join("|", value)); }
        }

        /// <summary>Feeds the person added by address (one per line); the name shown is the site.</summary>
        public static List<string> Custom
        {
            get { return Get("custom", string.Empty).Split(new[] { (char)10 }, StringSplitOptions.RemoveEmptyEntries).ToList(); }
            set { Set("custom", string.Join(((char)10).ToString(), value)); }
        }

        public static string SiteOf(string url) { try { return new Uri(url).Host.Replace("www.", string.Empty); } catch (Exception) { return url; } }

        public static string[][] NewsFeeds()
        {
            Country c = Country;
            HashSet<string> off = Off;
            List<string[]> list = c.News.Where(f => !off.Contains(f[1])).ToList();
            list.AddRange(Custom.Where(u => !off.Contains(u)).Select(u => new[] { SiteOf(u), u }));
            if (!off.Contains("google")) list.Add(new[] { string.Empty, c.Google() });
            return list.Count > 0 ? list.ToArray() : new[] { new[] { string.Empty, c.Google() } };
        }

        public static string[][] SportFeeds()
        {
            Country c = Country;
            HashSet<string> off = Off;
            List<string[]> list = new List<string[]>();
            // the club first: Google News for its name, in the country's language, so its news is always there
            if (Club.Length > 0) list.Add(new[] { string.Empty, c.Search("\"" + Club + "\"") });
            list.AddRange(c.Sport.Where(f => !off.Contains(f[1])));
            list.Add(new[] { string.Empty, c.Google("SPORTS") });
            return list.ToArray();
        }
    }
}

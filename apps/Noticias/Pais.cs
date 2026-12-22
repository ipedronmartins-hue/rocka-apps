using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Storage;

namespace Noticias
{
    /// <summary>
    /// The country whose papers and leagues are shown: chosen in the settings, and at first the phone's own language and region.
    /// Only papers whose stories open as text inside the app (each one read on 22/12/2026 over TLS 1.2, as the phone does); leagues
    /// are the ones ESPN answers for.
    /// </summary>
    public sealed class Pais
    {
        public string Code, Name, Hl, Gl, Ceid;
        public string[][] News, Sport, Leagues;

        /// <summary>A Google News search in the country's language: what the papers say about one club.</summary>
        public string Google(string words)
        {
            return "https://news.google.com/rss/search?q=" + Uri.EscapeDataString(words) + "&hl=" + Hl + "&gl=" + Gl + "&ceid=" + Ceid;
        }

        private static string[] P(string name, string address) { return new[] { name, address }; }

        private static string[][] Uefa(params string[][] own)
        {
            return own.Concat(new[] { P("uefa.champions", Rocka.Lang.L("Liga dos Campeões")), P("uefa.europa", Rocka.Lang.L("Liga Europa")), P("uefa.europa.conf", Rocka.Lang.L("Liga Conferência")) }).ToArray();
        }

        public static readonly Pais[] All =
        {
            new Pais { Code = "PT", Name = "Portugal", Hl = "pt-PT", Gl = "PT", Ceid = "PT:pt-150", News = Rocka.Feeds.Portugal, Sport = Rocka.Feeds.Desporto,
                Leagues = Uefa(P("por.1", "Liga Portugal"), P("por.taca.portugal", "Taça de Portugal")) },
            new Pais { Code = "BR", Name = "Brasil", Hl = "pt-BR", Gl = "BR", Ceid = "BR:pt-419",
                News = new[] { P("g1", "https://g1.globo.com/rss/g1/"), P("Folha", "https://feeds.folha.uol.com.br/emcimadahora/rss091.xml"), P("BBC Brasil", "https://feeds.bbci.co.uk/portuguese/rss.xml"), P("Agência Brasil", "https://agenciabrasil.ebc.com.br/rss/ultimasnoticias/feed.xml") },
                Sport = new[] { P("ge", "https://ge.globo.com/rss/ge/") },
                Leagues = new[] { P("bra.1", "Brasileirão"), P("bra.copa_do_brazil", "Copa do Brasil"), P("conmebol.libertadores", "Libertadores"), P("conmebol.sudamericana", "Sul-Americana") } },
            new Pais { Code = "ES", Name = "España", Hl = "es", Gl = "ES", Ceid = "ES:es",
                News = new[] { P("El País", "https://feeds.elpais.com/mrss-s/pages/ep/site/elpais.com/portada"), P("El Mundo", "https://e00-elmundo.uecdn.es/elmundo/rss/portada.xml"), P("20minutos", "https://www.20minutos.es/rss/") },
                Sport = new[] { P("Marca", "https://e00-marca.uecdn.es/rss/portada.xml"), P("AS", "https://feeds.as.com/mrss-s/pages/as/site/as.com/portada/"), P("Mundo Deportivo", "https://www.mundodeportivo.com/rss/home") },
                Leagues = Uefa(P("esp.1", "LaLiga"), P("esp.copa_del_rey", "Copa del Rey")) },
            new Pais { Code = "FR", Name = "France", Hl = "fr", Gl = "FR", Ceid = "FR:fr",
                News = new[] { P("franceinfo", "https://www.francetvinfo.fr/titres.rss"), P("Le Figaro", "https://www.lefigaro.fr/rss/figaro_actualites.xml"), P("20 Minutes", "https://www.20minutes.fr/feeds/rss-une.xml") },
                Sport = new[] { P("franceinfo sport", "https://www.francetvinfo.fr/sports.rss"), P("RMC Sport", "https://rmcsport.bfmtv.com/rss/football/"), P("20 Minutes Sport", "https://www.20minutes.fr/feeds/rss-sport.xml") },
                Leagues = Uefa(P("fra.1", "Ligue 1"), P("fra.coupe_de_france", "Coupe de France")) },
            new Pais { Code = "GB", Name = "United Kingdom", Hl = "en-GB", Gl = "GB", Ceid = "GB:en",
                News = new[] { P("BBC News", "https://feeds.bbci.co.uk/news/rss.xml"), P("The Guardian", "https://www.theguardian.com/uk/rss") },
                Sport = new[] { P("BBC Sport", "https://feeds.bbci.co.uk/sport/rss.xml"), P("Sky Sports", "https://www.skysports.com/rss/12040"), P("The Guardian", "https://www.theguardian.com/football/rss") },
                Leagues = Uefa(P("eng.1", "Premier League"), P("eng.fa", "FA Cup"), P("eng.league_cup", "League Cup")) },
            new Pais { Code = "US", Name = "United States", Hl = "en-US", Gl = "US", Ceid = "US:en",
                News = new[] { P("NPR", "https://feeds.npr.org/1001/rss.xml"), P("PBS NewsHour", "https://www.pbs.org/newshour/feeds/rss/headlines"), P("CBS News", "https://www.cbsnews.com/latest/rss/main") },
                Sport = new[] { P("NPR Sports", "https://feeds.npr.org/1055/rss.xml"), P("The Guardian", "https://www.theguardian.com/us/sport/rss") },
                Leagues = new[] { P("usa.1", "MLS"), P("eng.1", "Premier League"), P("uefa.champions", "Champions League") } },
            new Pais { Code = "DE", Name = "Deutschland", Hl = "de", Gl = "DE", Ceid = "DE:de",
                News = new[] { P("tagesschau", "https://www.tagesschau.de/index~rss2.xml"), P("DW", "https://rss.dw.com/xml/rss-de-all"), P("n-tv", "https://www.n-tv.de/rss") },
                Sport = new[] { P("Sportschau", "https://www.sportschau.de/index~rss2.xml"), P("n-tv Sport", "https://www.n-tv.de/sport/rss") },
                Leagues = Uefa(P("ger.1", "Bundesliga"), P("ger.dfb_pokal", "DFB-Pokal")) },
            new Pais { Code = "IT", Name = "Italia", Hl = "it", Gl = "IT", Ceid = "IT:it",
                News = new[] { P("ANSA", "https://www.ansa.it/sito/ansait_rss.xml"), P("AGI", "https://www.agi.it/rss") },
                Sport = new[] { P("ANSA Sport", "https://www.ansa.it/sito/notizie/sport/sport_rss.xml"), P("Corriere dello Sport", "https://www.corrieredellosport.it/rss/calcio") },
                Leagues = Uefa(P("ita.1", "Serie A"), P("ita.coppa_italia", "Coppa Italia")) },
            // ESPN does not carry the Ukrainian league: the UEFA ones only
            new Pais { Code = "UA", Name = "Україна", Hl = "uk", Gl = "UA", Ceid = "UA:uk",
                News = new[] { P("Українська правда", "https://www.pravda.com.ua/rss/view_news/"), P("Суспільне", "https://suspilne.media/rss/all.rss"), P("УНІАН", "https://rss.unian.net/site/news_ukr.rss"), P("Укрінформ", "https://www.ukrinform.ua/rss/block-lastnews") },
                Sport = new[] { P("Чемпіон", "https://champion.com.ua/ukr/rss/view_news/"), P("Sport.ua", "https://sport.ua/rss/all"), P("iSport.ua", "https://isport.ua/rss/") },
                Leagues = Uefa() },
            new Pais { Code = "XX", Name = "International (English)", Hl = "en-US", Gl = "US", Ceid = "US:en",
                News = new[] { P("BBC World", "https://feeds.bbci.co.uk/news/world/rss.xml"), P("Al Jazeera", "https://www.aljazeera.com/xml/rss/all.xml"), P("The Guardian", "https://www.theguardian.com/world/rss"), P("DW", "https://rss.dw.com/xml/rss-en-all"), P("Euronews", "https://www.euronews.com/rss?format=mrss") },
                Sport = new[] { P("BBC Sport", "https://feeds.bbci.co.uk/sport/rss.xml"), P("The Guardian", "https://www.theguardian.com/sport/rss") },
                Leagues = new[] { P("uefa.champions", "Champions League"), P("eng.1", "Premier League"), P("esp.1", "LaLiga"), P("ita.1", "Serie A"), P("ger.1", "Bundesliga") } },
        };

        private const string Key = "pais";
        private static Pais _now;

        public static Pais Now
        {
            get
            {
                object v;
                string code = ApplicationData.Current.LocalSettings.Values.TryGetValue(Key, out v) ? v as string : null;
                if (_now != null && (code == null || code == _now.Code)) return _now;   // the setting is read each time: a backup may have put another back
                return _now = Of(code) ?? Of(FromPhone()) ?? All[0];
            }
            set { _now = value; ApplicationData.Current.LocalSettings.Values[Key] = value.Code; }
        }

        /// <summary>What is kept belongs to one country: when the phone's language changed, or the version before only had Portugal, it goes.</summary>
        public static void CheckKept()
        {
            object v;
            string kept = ApplicationData.Current.LocalSettings.Values.TryGetValue("paisGuardado", out v) ? v as string : "PT";
            if (kept != Now.Code) Arquivo.Clear();
            ApplicationData.Current.LocalSettings.Values["paisGuardado"] = Now.Code;
        }

        private static Pais Of(string code) { return All.FirstOrDefault(p => p.Code == code); }

        // the language says most (somebody in Berlin with the phone in Ukrainian reads Ukrainian); the region decides for English and for a
        // language there is nothing in; and what is left reads the international papers
        private static string FromPhone()
        {
            string lang = "pt", region = string.Empty;
            try
            {
                IReadOnlyList<string> langs = Windows.System.UserProfile.GlobalizationPreferences.Languages;
                if (langs != null && langs.Count > 0) lang = langs[0];
                region = Windows.System.UserProfile.GlobalizationPreferences.HomeGeographicRegion ?? string.Empty;
            }
            catch (Exception) { }
#if DEBUG
            object asked;
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue("demo-lang", out asked) && asked is string) { lang = (string)asked; region = string.Empty; }   // the pictures made on the PC
#endif
            lang = lang.ToLowerInvariant();
            switch (lang.Length >= 2 ? lang.Substring(0, 2) : lang)
            {
                case "pt": return lang == "pt-br" || region == "BR" ? "BR" : "PT";
                case "es": return "ES";
                case "fr": return "FR";
                case "de": return "DE";
                case "it": return "IT";
                case "uk": return "UA";
                case "en": return region == "GB" || region == "US" ? region : "XX";
            }
            return region != "PT" && Of(region) != null ? region : "XX";
        }
    }
}

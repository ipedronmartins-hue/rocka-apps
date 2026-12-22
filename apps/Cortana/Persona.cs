using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Cortana
{
    // How Cortana talks to the owner: by their name, as the hour of the day asks, a word of her own before the numbers, and FC Porto as "our club".
    // The app's page and the toasts both speak through here, so they say the same things the same way.
    internal static class Persona
    {
        // the name chosen at the first start; with none, she just leaves it out
        public static string Name { get { return Profile.Name; } }
        private static string Comma { get { return Name.Length > 0 ? ", " + Name : string.Empty; } }

        public static string Greeting(DateTime? at = null)
        {
            int h = (at ?? DateTime.Now).Hour;
            string g = h < 6 ? L.T("Boa noite", "Good evening") : h < 13 ? L.T("Bom dia", "Good morning") : h < 20 ? L.T("Boa tarde", "Good afternoon") : L.T("Boa noite", "Good evening");
            return g + Comma + ".";
        }

        // the same sentence all day (it does not jump at each look), another one tomorrow: she does not repeat herself
        private static string Pick(string[] options, int salt = 0)
        {
            int i = (DateTime.Now.DayOfYear * 7 + DateTime.Now.Year + salt) % options.Length;
            return options[i];
        }

        private static string Pick(string[] pt, string[] en, int salt = 0) { return Pick(L.T(pt, en), salt); }

        /// <summary>What she says under the greeting, before the cards: the hour, the day of the week, and a bit of her.</summary>
        public static string Opening()
        {
            DateTime now = DateTime.Now;
            int h = now.Hour;
            if (h < 6) return Pick(new[] { "Ainda acordado? Não fiques até muito tarde.", "A esta hora? Vê o essencial e vai descansar.", "Noite longa" + Comma + "? Aqui fica o resumo." },
                                   new[] { "Still up? Don't stay up too late.", "At this hour? Check the essentials and get some rest.", "Long night" + Comma + "? Here's the summary." });
            if (h < 13)
            {
                switch (now.DayOfWeek)
                {
                    case DayOfWeek.Monday: return Pick(new[] { "Segunda-feira. Vamos com calma, a semana é longa.", "Nova semana, novas oportunidades. Aqui está o que precisas.", "Segunda outra vez. Eu trato do resumo, tu do café." },
                                                       new[] { "Monday. Easy does it, the week is long.", "New week, new chances. Here's what you need.", "Monday again. I'll do the summary, you do the coffee." });
                    case DayOfWeek.Friday: return Pick(new[] { "Já é sexta! Só falta mais um bocadinho.", "Sexta-feira" + Comma + ". O fim de semana está quase.", "Último esforço da semana. Aqui vai o teu dia." },
                                                       new[] { "It's Friday! Almost there.", "Friday" + Comma + ". The weekend is nearly here.", "Last push of the week. Here's your day." });
                    case DayOfWeek.Saturday:
                    case DayOfWeek.Sunday: return Pick(new[] { "Fim de semana! Aproveita, que mereces.", "Dia de descanso. Deixo-te só o importante.", "Sem pressas hoje. Aqui fica o que se passa." },
                                                       new[] { "Weekend! Enjoy it, you've earned it.", "A day off. Just the important bits.", "No rush today. Here's what's going on." });
                    default: return Pick(new[] { "Aqui está o que precisas para o teu dia.", "Preparei-te o essencial para hoje.", "Já vi tudo por ti. Começamos?", "Um café e o resumo do dia, como gostas." },
                                         new[] { "Here's what you need for your day.", "I've got today's essentials ready.", "I've looked through everything for you. Shall we?", "A coffee and your daily summary, just how you like it." });
                }
            }
            if (h < 20) return Pick(new[] { "Eis como vai a tua tarde.", "A meio do dia, um ponto de situação.", "Como está a correr? Aqui fica o que mudou.", "Pausa rápida? Deixei-te as novidades." },
                                    new[] { "Here's how your afternoon looks.", "Midday check-in.", "How's it going? Here's what changed.", "Quick break? I saved you the news." });
            return Pick(new[] { "Aqui fica o resumo antes de descansares.", "Dia feito. Vê o que perdeste e relaxa.", "Boa noite. O essencial, para fechares o dia.", "Hora de abrandar. Eu fico de olho no resto." },
                        new[] { "Here's the summary before you rest.", "Day done. Catch up and relax.", "The essentials, to close your day.", "Time to slow down. I'll keep an eye on the rest." });
        }

        /// <summary>When the club plays or has news: a line of support, as a fellow fan would say it.</summary>
        public static string PortoLine(IEnumerable<Headline> sport)
        {
            List<Headline> porto = (sport ?? Enumerable.Empty<Headline>()).Where(IsPorto).ToList();
            if (porto.Count == 0) return null;
            string t = porto[0].Title.ToLowerInvariant();
            // FC Porto keeps its own words (the Dragão); any other club is called by its name
            bool dragao = ClubWords().Contains("dragão") && !L.En;
            string c = ClubName;
            if (t.Contains("vence") || t.Contains("vitória") || t.Contains("ganha") || t.Contains("goleia") || t.Contains("win") || t.Contains("beat") || t.Contains("gana"))
                return dragao ? Pick(new[] { "O nosso Porto ganhou! 💙", "Vitória do Porto. Assim é que é!", "Mais três pontos para o Dragão." }, 3)
                              : Pick(new[] { "O " + c + " ganhou! Assim é que é.", "Vitória do nosso clube!" }, new[] { c + " won! That's the way.", "A win for our club!" }, 3);
            if (t.Contains("perde") || t.Contains("derrota") || t.Contains("empate") || t.Contains("lose") || t.Contains("defeat") || t.Contains("draw"))
                return dragao ? Pick(new[] { "Não correu bem ao Porto… para a próxima é nossa.", "Dia difícil para o Dragão. Cabeça erguida." }, 3)
                              : Pick(new[] { "Não correu bem ao " + c + "… para a próxima.", "Dia difícil para o nosso clube. Cabeça erguida." }, new[] { "Not our day for " + c + "… next time.", "Tough day for our club. Heads up." }, 3);
            if (t.Contains("hoje") || t.Contains("joga") || t.Contains("onze") || t.Contains("convocad") || t.Contains("antevisão") || t.Contains("preview") || t.Contains("tonight") || t.Contains("line-up"))
                return dragao ? Pick(new[] { "Hoje há Porto! Vamos, Dragão! 💙", "Dia de jogo do nosso clube. Força Porto!" }, 3)
                              : Pick(new[] { "Hoje joga o " + c + "! Força!", "Dia de jogo do nosso clube." }, new[] { c + " play today! Come on!", "Match day for our club." }, 3);
            return dragao ? Pick(new[] { "Há novidades do nosso Porto.", "Notícias do Dragão para ti.", "O nosso clube está nas notícias." }, 3)
                          : Pick(new[] { "Há novidades do " + c + ".", "O nosso clube está nas notícias." }, new[] { "News about " + c + ".", "Our club is in the news." }, 3);
        }

        // ---- the weather, said as a person would: a word first, the numbers after ----

        public static string WeatherWord(WeatherNow w)
        {
            if (w == null) return string.Empty;
            if (w.RainNext12 >= 60) return Pick(new[] { "Não te esqueças do guarda-chuva, vai chover.", "Hoje o guarda-chuva vai contigo" + Comma + ".", "Chuva à vista. Melhor ir preparado." },
                                                new[] { "Don't forget your umbrella, it's going to rain.", "Umbrella day" + Comma + ".", "Rain ahead. Better be ready." }, 1);
            if (w.RainNext12 >= 40) return Pick(new[] { "Pode chover; leva um casaco que aguente.", "O céu está indeciso. Leva qualquer coisa para a chuva." },
                                                new[] { "It might rain; take a decent jacket.", "The sky can't decide. Bring something for the rain." }, 1);
            int hot = Profile.Imperial ? 90 : 32, warm = Profile.Imperial ? 79 : 26, icy = Profile.Imperial ? 37 : 3, cold = Profile.Imperial ? 46 : 8;
            if (w.Max >= hot) return Pick(new[] { "Vai estar muito calor. Bebe água e procura a sombra.", "Dia de calor a sério. Hidrata-te, por favor." },
                                         new[] { "It's going to be very hot. Drink water and find some shade.", "A proper hot day. Stay hydrated, please." }, 1);
            if (w.Max >= warm) return Pick(new[] { "Está um dia quente, bom para andar leve.", "Dia de t-shirt. Aproveita o sol." }, new[] { "A warm day, dress light.", "T-shirt weather. Enjoy the sun." }, 1);
            if (w.Min <= icy) return Pick(new[] { "Está gelado lá fora, agasalha-te bem.", "Frio a sério hoje. Casaco, cachecol e tudo." }, new[] { "It's freezing out there, wrap up warm.", "Properly cold today. Coat, scarf, the lot." }, 1);
            if (w.Min <= cold) return Pick(new[] { "Está frio, leva um casaco.", "Fresquinho lá fora. Não saias sem casaco." }, new[] { "It's cold, take a coat.", "Chilly out there. Don't leave without a coat." }, 1);
            if (w.Wind >= (Profile.Imperial ? 25 : 40)) return Pick(new[] { "Vai estar muito vento hoje. Cuidado na estrada.", "Ventania hoje, segura bem o que levas." }, new[] { "Very windy today. Careful on the road.", "Gusty today, hold on to your things." }, 1);
            if (w.Night) return Pick(new[] { "Noite tranquila lá fora.", "Está calmo lá fora esta noite." }, new[] { "A quiet night outside.", "It's calm out there tonight." }, 1);
            return Pick(new[] { "Está um bom dia para sair.", "Tempo simpático hoje. Aproveita.", "Nada a apontar ao tempo. Bom dia para passear." },
                        new[] { "A good day to go out.", "Nice weather today. Enjoy it.", "Nothing to complain about. Good day for a walk." }, 1);
        }

        public static string WeatherLine(WeatherNow w)
        {
            if (w == null) return string.Empty;
            return w.Glyph + " " + w.Temp + "°, " + w.Text.ToLowerInvariant() + L.T(". Entre ", ". Between ") + w.Min + L.T("° e ", "° and ") + w.Max + "°.";
        }

        // ---- the calendar: a reminder, not a list ----

        public static string Reminder(Appt a)
        {
            if (a == null) return string.Empty;
            if (a.IsReminder)
            {
                string at = a.Day == L.T("atrasado", "overdue") ? L.T(" (ficou para trás)", " (overdue)") : L.T(" às ", " at ") + a.When + (a.Day == L.T("hoje", "today") ? string.Empty : " (" + a.Day + ")");
                return L.T("Não te esqueças: ", "Don't forget: ") + a.Subject + at + ".";
            }
            string when = string.IsNullOrEmpty(a.When) ? string.Empty : (a.When.Contains(":") ? L.T(" às ", " at ") + a.When : " " + a.When);
            string day = string.IsNullOrEmpty(a.Day) || a.Day.Equals("hoje", StringComparison.OrdinalIgnoreCase) || a.Day.Equals("today", StringComparison.OrdinalIgnoreCase) ? string.Empty : " (" + a.Day + ")";
            return L.T("Não te esqueças que tens ", "Don't forget you have ") + a.Subject + when + day + ".";
        }

        // ---- our club ----

        // the club chosen at the start, with the names its fans and the papers also use for it (the big Portuguese ones known here)
        private static readonly Dictionary<string, string[]> Nicknames = new Dictionary<string, string[]>
        {
            { "porto", new[] { "fc porto", "f.c. porto", "porto", "dragão", "dragões", "portistas", "portista", "azuis e brancos" } },
            { "benfica", new[] { "benfica", "encarnados", "águias", "benfiquistas" } },
            { "sporting", new[] { "sporting", "leões", "leão", "sportinguistas" } },
            { "braga", new[] { "sc braga", "braga", "arsenalistas", "guerreiros do minho" } },
            { "vitória", new[] { "vitória sc", "vitória de guimarães", "vimaranenses" } }
        };
        private static readonly string[] NotPorto = { "porto alegre", "porto rico", "porto santo", "porto de mós", "porto de leixões", "porto de sines", "leixões" };

        public static string ClubName { get { return Profile.Club; } }

        private static string[] ClubWords()
        {
            string club = (Profile.Club ?? string.Empty).ToLowerInvariant().Trim();
            if (club.Length == 0) return new string[0];
            foreach (KeyValuePair<string, string[]> n in Nicknames) if (club.Contains(n.Key)) return n.Value;
            // any other club: its whole name, and its longest word (e.g. "Real Madrid" also finds "Madrid")
            string longest = club.Split(' ').OrderByDescending(w => w.Length).First();
            return longest.Length >= 5 && longest != club ? new[] { club, longest } : new[] { club };
        }

        /// <summary>A headline about the chosen club (none chosen: none is).</summary>
        public static bool IsPorto(Headline h)
        {
            if (h == null || string.IsNullOrEmpty(h.Title)) return false;
            string[] words = ClubWords();
            if (words.Length == 0) return false;
            string t = h.Title.ToLowerInvariant();
            if (words.Contains("porto") && NotPorto.Any(n => t.Contains(n))) return false;
            return words.Any(w => t.Contains(w));
        }

        /// <summary>The sport list with FC Porto's news first (in their own order), then the rest.</summary>
        public static List<Headline> PortoFirst(List<Headline> sport)
        {
            if (sport == null) return new List<Headline>();
            return sport.Where(IsPorto).Concat(sport.Where(h => !IsPorto(h))).ToList();
        }

        // ---- severe weather: IPMA's own warnings for the owner's district ----

        private static readonly Dictionary<string, double[]> Districts = new Dictionary<string, double[]>
        {
            { "VCT", new[] { 41.69, -8.83 } }, { "BRG", new[] { 41.55, -8.42 } }, { "VRL", new[] { 41.30, -7.74 } }, { "BGC", new[] { 41.81, -6.76 } },
            { "PTO", new[] { 41.15, -8.61 } }, { "AVR", new[] { 40.64, -8.65 } }, { "VIS", new[] { 40.66, -7.91 } }, { "GDA", new[] { 40.54, -7.27 } },
            { "CBR", new[] { 40.21, -8.43 } }, { "CBO", new[] { 39.82, -7.49 } }, { "LRA", new[] { 39.74, -8.81 } }, { "STM", new[] { 39.24, -8.69 } },
            { "LSB", new[] { 38.72, -9.14 } }, { "PTG", new[] { 39.29, -7.43 } }, { "STB", new[] { 38.52, -8.89 } }, { "EVR", new[] { 38.57, -7.91 } },
            { "BJA", new[] { 38.02, -7.86 } }, { "FAR", new[] { 37.02, -7.93 } }
        };

        public static string DistrictOf(WeatherNow w)
        {
            if (w == null || (w.Latitude == 0 && w.Longitude == 0)) return "PTO";
            return Districts.OrderBy(d => Math.Pow(d.Value[0] - w.Latitude, 2) + Math.Pow(d.Value[1] - w.Longitude, 2)).First().Key;
        }

        private static readonly Dictionary<string, string> Levels = new Dictionary<string, string> { { "yellow", "amarelo" }, { "orange", "laranja" }, { "red", "vermelho" } };

        /// <summary>The warnings in force (or about to be) for the district: (key, title, text). Green ones are not warnings.</summary>
        public static async Task<List<string[]>> WarningsAsync(WeatherNow w)
        {
            List<string[]> list = new List<string[]>();
            if (Profile.CountryCode != "PT" || w == null) return list;   // IPMA's warnings are Portugal's only; no place, no district
            string area = DistrictOf(w);
            using (Windows.Web.Http.HttpClient http = new Windows.Web.Http.HttpClient())
            {
                string json = await Rocka.Prazo.Within(http.GetStringAsync(new Uri("https://api.ipma.pt/open-data/forecast/warnings/warnings_www.json")), 20);
                JsonArray a;
                if (!JsonArray.TryParse(json, out a)) return list;
                foreach (IJsonValue v in a)
                {
                    if (v.ValueType != JsonValueType.Object) continue;
                    JsonObject o = v.GetObject();
                    string id = o.GetNamedString("idAreaAviso", string.Empty), level = o.GetNamedString("awarenessLevelID", string.Empty);
                    string level_pt;
                    if (id != area || !Levels.TryGetValue(level, out level_pt)) continue;
                    DateTimeOffset end;
                    if (DateTimeOffset.TryParse(o.GetNamedString("endTime", string.Empty), out end) && end < DateTimeOffset.Now) continue;
                    string kind = o.GetNamedString("awarenessTypeName", "tempo").ToLowerInvariant();
                    string start = o.GetNamedString("startTime", string.Empty);
                    string text = o.GetNamedString("text", string.Empty);
                    DateTimeOffset from;
                    string when = DateTimeOffset.TryParse(start, out from) ? " a partir de " + from.ToLocalTime().ToString("ddd HH:mm", L.Culture) : string.Empty;
                    list.Add(new[] { id + level + kind + start, "Aviso " + level_pt + " de " + kind + ", " + Name, (text.Length > 0 ? text : "O IPMA emitiu um aviso para o teu distrito") + when + "." });
                }
            }
            return list;
        }
    }
}
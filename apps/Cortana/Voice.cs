using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Media.SpeechRecognition;
using Windows.Media.SpeechSynthesis;

namespace Cortana
{
    // What was asked, by voice or typed: a small set of intents in every language of the app, and the rest goes to a web search.
    internal enum Intent { Weather, News, Sport, Agenda, Call, Message, Search, Home, Unread, FromPerson, Remind, Reminders, NewEvent, Radio, Music, Video, Navigate, WhereAmI, Clip, Day, Web }

    internal sealed class Ask
    {
        public Intent Intent;
        public string Subject = string.Empty;   // a name to call, or what to search
    }

    internal static class Voice
    {
        private static SpeechRecognizer _rec;
        private static string _recLang;

        // the installed tag for the app's language, the one of the chosen country first (pt-PT before pt-BR, en-GB before en-US)
        private static string Best(IEnumerable<string> tags, string lang)
        {
            List<string> mine = tags.Where(t => t.StartsWith(lang, StringComparison.OrdinalIgnoreCase)).ToList();
            string exact = lang + "-" + (Profile.CountryCode ?? string.Empty);
            return mine.FirstOrDefault(t => string.Equals(t, exact, StringComparison.OrdinalIgnoreCase)) ?? mine.FirstOrDefault();
        }

        public static string Plain(string s)
        {
            string d = (s ?? string.Empty).ToLowerInvariant().Normalize(NormalizationForm.FormD);
            StringBuilder b = new StringBuilder();
            foreach (char c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c);
            return b.ToString().Trim();
        }

        public static Ask Understand(string said)
        {
            string t = Plain(said);
            string rest;
            // said plainly where to look: before everything else, or "procura na internet o tempo em Braga" would be the weather
            if ((rest = Cut(said, WebStarts)) != null) return new Ask { Intent = Intent.Web, Subject = rest };
            if ((rest = Cut(said, FindStarts)) != null) return new Ask { Intent = Intent.Search, Subject = rest };
            // the Notas (docs/ecossistema.md 2.4): "lembra-me de ligar ao Pedro amanhã às 9" first, or "ligar ao" would make it a call.
            // The subject keeps the words as said (capitals and accents), for the note.
            string folded = Rocka.Quando.Fold(said ?? string.Empty);
            foreach (string s in RemindStarts)
            {
                string f = Rocka.Quando.Fold(s);
                int i = folded.IndexOf(f, StringComparison.Ordinal);
                if (i >= 0 && (i == 0 || folded[i - 1] == ' ') && i + f.Length <= said.Length) return new Ask { Intent = Intent.Remind, Subject = said.Substring(i + f.Length).Trim() };
            }
            if (Has(t, "lembretes", "o que tenho de fazer", "o que tenho para fazer", "tarefas", "as minhas notas", "minhas notas", "reminders", "my notes", "to do list", "todo list", "recordatorios", "mis notas", "tareas", "rappels", "mes notes", "taches", "erinnerungen", "meine notizen", "aufgaben", "promemoria", "le mie note", "compiti", "нагадування", "мої нотатки", "завдання")) return new Ask { Intent = Intent.Reminders };
            // the brain of the set (docs/ecossistema.md 2.4): what is unread in every app, and what one person said, in PT and EN
            if (After(t, new[] { "mensagens do ", "mensagens da ", "mensagens de ", "o que disse o ", "o que disse a ", "o que disse ", "novidades do ", "novidades da ", "messages from ", "what did ", "news from ", "mensajes de ", "que dijo ", "messages de ", "qu'a dit ", "nachrichten von ", "messaggi di ", "cosa ha detto ", "повідомлення від ", "що сказав ", "що сказала " }, out rest)) return new Ask { Intent = Intent.FromPerson, Subject = rest.Replace(" say", string.Empty).Trim() };
            if (Has(t, "o meu dia", "meu dia", "resumo do dia", "como vai ser o dia", "my day", "mi dia", "ma journee", "mein tag", "la mia giornata", "мій день")) return new Ask { Intent = Intent.Day };
            if (Has(t, "por ler", "tenho mensagens", "ha mensagens", "mensagens novas", "o que ha de novo", "que ha de novo", "o que perdi", "unread", "what's new", "whats new", "any messages", "new messages", "sin leer", "mensajes nuevos", "que hay de nuevo", "non lus", "nouveaux messages", "quoi de neuf", "ungelesen", "neue nachrichten", "was gibt es neues", "non letti", "nuovi messaggi", "novita", "непрочитан", "нові повідомлення", "що нового")) return new Ask { Intent = Intent.Unread };
            // the other apps of the set: opened where the ask points (before calls: "liga a rádio" is not a call)
            if (Starts(t, new[] { "marca ", "marcar ", "cria um evento ", "novo evento ", "agendar ", "agenda um ", "agenda uma ", "schedule ", "add an event ", "add event ", "book ", "crea un evento ", "planifie ", "ajoute un rendez-vous ", "termin fur ", "fissa ", "запланувати ", "заплануй " }, out rest)) return new Ask { Intent = Intent.NewEvent, Subject = said.Trim() };
            if (After(t, new[] { "poe a radio ", "poe radio ", "liga a radio ", "ligar a radio ", "ouvir a radio ", "radio ", "play the radio ", "play radio ", "pon la radio ", "radio ", "mets la radio ", "spiel radio ", "metti la radio ", "увімкни радіо " }, out rest)) return new Ask { Intent = Intent.Radio, Subject = rest };
            if (Has(t, "a radio", "uma radio", "the radio", "la radio", "das radio", "радіо")) return new Ask { Intent = Intent.Radio };
            if (Has(t, "faz um video", "fazer um video", "montar um video", "make a video", "edit a video", "edita uma foto", "editar uma foto", "edit a photo", "haz un video", "edita una foto")) return new Ask { Intent = Intent.Clip, Subject = Has(t, "foto", "photo") ? "foto" : "video" };
            if (After(t, new[] { "poe um video de ", "poe um video do ", "poe um video da ", "mostra um video de ", "videos de ", "video de ", "play a video of ", "videos of ", "video of ", "pon un video de ", "video sur ", "video von ", "metti un video di ", "відео про " }, out rest)) return new Ask { Intent = Intent.Video, Subject = rest };
            if (Has(t, "onde estou", "where am i", "donde estoy", "ou suis-je", "ou je suis", "wo bin ich", "dove sono", "де я")) return new Ask { Intent = Intent.WhereAmI };
            if (After(t, new[] { "leva-me ao ", "leva-me a ", "leva-me para ", "leva me ao ", "leva me a ", "leva me para ", "como chego ao ", "como chego a ", "como vou para ", "como vou ao ", "navegar para ", "navega para ", "direcoes para ", "caminho para ", "take me to ", "directions to ", "navigate to ", "how do i get to ", "llevame a ", "como llego a ", "emmene-moi a ", "itineraire vers ", "navigiere zu ", "bring mich zu ", "portami a ", "come arrivo a ", "веди до ", "маршрут до " }, out rest)) return new Ask { Intent = Intent.Navigate, Subject = rest };
            if (Has(t, "poe musica", "toca musica", "ouvir musica", "play music", "pon musica", "mets de la musique", "spiel musik", "metti musica", "увімкни музику")) { After(t, new[] { "musica de ", "musica do ", "musica da ", "music by ", "musica di ", "musique de ", "musik von " }, out rest); return new Ask { Intent = Intent.Music, Subject = rest }; }
            if (Starts(t, new[] { "poe a musica ", "toca a musica ", "poe ", "toca ", "play ", "pon ", "metti ", "joue ", "spiel ", "увімкни " }, out rest)) return new Ask { Intent = Intent.Music, Subject = rest };
            if (After(t, new[] { "ligar ao ", "ligar a ", "liga ao ", "liga a ", "telefonar ao ", "telefonar a ", "chamar ", "ligar para ", "liga para ", "call ", "phone ", "llama a ", "llamar a ", "appeler ", "telephone a ", "ruf ", "anrufen ", "chiama la ", "chiama il ", "telefona a ", "подзвони ", "зателефонуй " }, out rest)) return new Ask { Intent = Intent.Call, Subject = rest };
            if (After(t, new[] { "mensagem ao ", "mensagem a ", "sms ao ", "sms a ", "enviar mensagem a ", "escrever ao ", "escrever a ", "text ", "message ", "send a message to ", "mensaje a ", "escribe a ", "message a ", "ecris a ", "nachricht an ", "schreib ", "messaggio a ", "scrivi a ", "напиши ", "повідомлення " }, out rest)) return new Ask { Intent = Intent.Message, Subject = rest };
            if (Has(t, "tempo", "chover", "chuva", "temperatura", "calor", "frio", "guarda-chuva", "previsao", "meteorologia", "weather", "rain", "forecast", "umbrella", "temperature", "clima", "lluvia", "llover", "paraguas", "meteo", "pluie", "pleuvoir", "parapluie", "wetter", "regen", "regnet", "schirm", "pioggia", "piove", "ombrello", "погода", "дощ", "температура", "парасоль")) return new Ask { Intent = Intent.Weather };
            if (Has(t, "futebol", "desporto", "jogo", "golo", "benfica", "porto", "sporting", "liga", "resultado", "football", "soccer", "score", "match", "futbol", "deporte", "foot", "fussball", "spiel", "calcio", "partita", "футбол", "матч", "рахунок", "спорт")) return new Ask { Intent = Intent.Sport };
            if (Has(t, "noticia", "mundo", "atualidade", "aconteceu", "novidade", "news", "headlines", "noticias", "actualidad", "actualites", "infos", "nachrichten", "schlagzeilen", "notizie", "новини")) return new Ask { Intent = Intent.News };
            if (Has(t, "agenda", "calendario", "reuniao", "compromisso", "evento", "marcado", "amanha tenho", "hoje tenho", "calendar", "meeting", "schedule", "appointment", "reunion", "cita", "calendrier", "rendez-vous", "kalender", "termin", "besprechung", "riunione", "appuntamento", "календар", "зустріч", "розклад")) return new Ask { Intent = Intent.Agenda };
            if (t.Length == 0) return new Ask { Intent = Intent.Home };
            // a question is for the Internet; a few words may be something kept in the phone
            return new Ask { Intent = Rocka.Achar.Pergunta(said) ? Intent.Web : Intent.Search, Subject = said.Trim() };
        }

        private static readonly string[] WebStarts =
        {
            "procura na internet", "procurar na internet", "procura na net", "pesquisa na internet", "pesquisar na internet", "pesquisa na net", "procura no google", "pesquisa no google", "google",
            "search the internet for", "search the web for", "search online for", "busca en internet", "cherche sur internet", "suche im internet nach", "cerca su internet", "шукай в інтернеті",
        };
        private static readonly string[] FindStarts =
        {
            "procura no telemovel", "procura por", "procurar por", "procura", "procurar", "pesquisa por", "pesquisa", "pesquisar", "encontra", "search for", "search", "find", "look for",
            "busca", "buscar", "cherche", "suche nach", "suche", "cerca", "шукай", "знайди",
        };

        // what follows one of these at the start, with its capitals and accents; null when it does not start with any, or nothing follows
        private static string Cut(string said, string[] starts)
        {
            string raw = (said ?? string.Empty).Trim().Normalize(NormalizationForm.FormC), s = Rocka.Achar.Simples(raw);
            foreach (string w in starts)
                if (s.StartsWith(w + " ", StringComparison.Ordinal) && raw.Substring(w.Length).Trim().Length > 0) return raw.Substring(w.Length).Trim();
            return null;
        }

        // folded as Rocka.Quando.Fold does (lower case, no accents); the longest first
        private static readonly string[] RemindStarts =
        {
            "lembra-me de ", "lembra-me que ", "lembra-me para ", "lembra me de ", "lembra me que ", "lembra me para ", "lembrar-me de ", "lembrar me de ",
            "lembra-me ", "lembra me ", "cria um lembrete para ", "cria um lembrete de ", "novo lembrete para ", "novo lembrete ", "lembrete para ", "lembrete de ",
            "toma nota de que ", "toma nota de ", "toma nota que ", "toma nota ", "anota que ", "anota ", "nova nota ", "remind me to ", "remind me that ", "remind me ",
            "take a note that ", "take a note ", "note that ", "make a note ",
            "recuerdame que ", "recuerdame ", "apunta que ", "apunta ", "rappelle-moi de ", "rappelle-moi que ", "rappelle-moi ", "note que ", "erinnere mich daran ", "erinnere mich an ", "erinnere mich ", "notiere ",
            "ricordami di ", "ricordami che ", "ricordami ", "prendi nota ", "нагадай мені ", "нагадай ", "запиши ",
        };

        // where a word or phrase starts at the beginning of a word ("rain" is not found in "ukraine", "phone" not in "iphone")
        private static int AtWord(string t, string w)
        {
            int from = 0;
            while (w.Length > 0 && from <= t.Length)
            {
                int i = t.IndexOf(w, from, StringComparison.Ordinal);
                if (i < 0) return -1;
                if (i == 0 || !char.IsLetterOrDigit(t[i - 1])) return i;
                from = i + 1;
            }
            return -1;
        }

        private static bool Has(string t, params string[] words)
        {
            foreach (string w in words) if (AtWord(t, Plain(w)) >= 0) return true;
            return false;
        }

        private static bool After(string t, string[] starts, out string rest)
        {
            foreach (string s in starts)
            {
                string w = Plain(s);
                int from = 0;
                while (from <= t.Length)
                {
                    int i = AtWord(t.Substring(from), w);
                    if (i < 0) break;
                    i += from;
                    int end = i + w.Length;
                    // "marca" is not "marcado", "pon" is not "ponte"
                    if (end >= t.Length || !char.IsLetterOrDigit(t[end])) { rest = t.Substring(end).Trim(); if (rest.Length > 0) return true; break; }
                    from = i + 1;
                }
            }
            rest = string.Empty;
            return false;
        }

        // a bare verb ("põe", "toca", "marca") counts only when the sentence starts with it
        private static bool Starts(string t, string[] starts, out string rest)
        {
            foreach (string s in starts)
            {
                string w = Plain(s);
                if (t.StartsWith(w, StringComparison.Ordinal) && (t.Length == w.Length || !char.IsLetterOrDigit(t[w.Length]))) { rest = t.Substring(w.Length).Trim(); if (rest.Length > 0) return true; }
            }
            rest = string.Empty;
            return false;
        }

        // listens once; null when nothing was understood. The error text says what to fix on the phone.
        public static async Task<string> ListenAsync(Action<string> status)
        {
            try
            {
                if (_rec != null && _recLang != Profile.Lang) { _rec.Dispose(); _rec = null; }
                if (_rec == null)
                {
                    _recLang = Profile.Lang;
                    Language pt = null;
                    string tag = Best(SpeechRecognizer.SupportedGrammarLanguages.Select(l => l.LanguageTag), Profile.Lang);
                    if (tag != null) pt = new Language(tag);
                    _rec = pt != null ? new SpeechRecognizer(pt) : new SpeechRecognizer();
                    _rec.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.WebSearch, "web"));
                    SpeechRecognitionCompilationResult c = await _rec.CompileConstraintsAsync();
                    if (c.Status != SpeechRecognitionResultStatus.Success) { _rec = null; throw new InvalidOperationException(L.F("a voz não ficou pronta ({0})", "voice did not get ready ({0})", c.Status)); }
                    _rec.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
                    _rec.Timeouts.EndSilenceTimeout = TimeSpan.FromSeconds(1.2);
                }
                status(L.T("a ouvir...", "listening..."));
                SpeechRecognitionResult r = await _rec.RecognizeAsync();
                return r.Status == SpeechRecognitionResultStatus.Success && r.Confidence != SpeechRecognitionConfidence.Rejected ? r.Text : null;
            }
            catch (UnauthorizedAccessException) { throw new InvalidOperationException(L.T("sem acesso ao microfone: Definições, Privacidade, Microfone", "no access to the microphone: Settings, Privacy, Microphone")); }
            catch (Exception ex)
            {
                _rec = null;
                if ((uint)ex.HResult == 0x80045509 || (uint)ex.HResult == 0x8004503A || (uint)ex.HResult == 0x80131500)
                    throw new InvalidOperationException(L.T("a voz precisa do reconhecimento de fala em Definições, Hora e idioma, Fala", "voice needs speech recognition in Settings, Time & language, Speech"));
                throw new InvalidOperationException(Rocka.Falhas.Say(ex));
            }
        }

        // reads a line aloud
        public static async Task SpeakAsync(Windows.UI.Xaml.Controls.MediaElement player, string text)
        {
            try
            {
                using (SpeechSynthesizer s = new SpeechSynthesizer())
                {
                    string tag = Best(SpeechSynthesizer.AllVoices.Select(x => x.Language), Profile.Lang);
                    VoiceInformation v = tag == null ? null : SpeechSynthesizer.AllVoices.FirstOrDefault(x => x.Language == tag);
                    if (v != null) s.Voice = v;
                    SpeechSynthesisStream stream = await s.SynthesizeTextToStreamAsync(text);
                    player.SetSource(stream, stream.ContentType);
                    player.Play();
                }
            }
            catch (Exception) { }
        }
    }
}

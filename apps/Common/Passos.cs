using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace Rocka
{
    /// <summary>One step of setting up the ecosystem: what it is, whether it is done, and the link that does it (docs/design.md 13-15).</summary>
    public sealed class Passo
    {
        public string Id;
        public string Title;
        public string Why;
        public string Action;      // the button's word
        public string Link;        // rocka-<app>:?fazer=<id>, or the app itself
        public bool Done;
        /// <summary>It was done, and the network ended the session: the person has to sign in again.</summary>
        public bool Expired;
    }

    /// <summary>
    /// The steps every app shows the same way (the thin line under the header, the sheet, the Eu page in the Cortana). A step is done
    /// when the shared folder proves it (a network's people or posts are there), or when its app said so in passos-&lt;app&gt;.json (one
    /// writer each: what cannot be seen from outside, like Zap's "sempre ligado" or the Google account in YouTube). Read only when asked,
    /// never at app start.
    /// </summary>
    public static class Passos
    {
        // the steps in the phone's language (Rocka.Lingua): id, title, why it matters, the button's word, the link that does it
        private static string[][] Steps
        {
            get
            {
                return new[]
                {
                    new[] { "zap.conta", "WhatsApp", Lingua.T("as tuas conversas neste telemóvel", "your chats on this phone"), Lingua.T("abrir", "open"), "rocka-zap:" },
                    new[] { "zap.contactos", Lingua.T("Contactos do WhatsApp nas Pessoas", "WhatsApp contacts in People"), Lingua.T("os botões de mensagem na ficha de cada contacto", "a message button on each contact card"), Lingua.T("trazer agora", "bring them"), "rocka-zap:?fazer=contactos" },
                    new[] { "zap.sempre", Lingua.T("WhatsApp sempre ligado", "WhatsApp always connected"), Lingua.T("as mensagens chegam na hora, mesmo com o ecrã bloqueado", "messages arrive at once, even with the screen locked"), Lingua.T("ligar", "turn on"), "rocka-zap:?fazer=sempre" },
                    new[] { "gram.entrar", "Instagram", Lingua.T("o feed no Gram, as mensagens no Direct e as fotos no social", "the feed in Gram, messages in Direct, photos in social"), Lingua.T("abrir", "open"), "rocka-gram:" },
                    new[] { "x.entrar", "X", Lingua.T("os posts no social e os avisos de menções", "posts in social and mention alerts"), Lingua.T("abrir", "open"), "rocka-x:" },
                    new[] { "reddit.entrar", "Reddit", Lingua.T("as tuas comunidades no social", "your communities in social"), Lingua.T("abrir", "open"), "rocka-reddit:" },
                    new[] { "tubo.google", Lingua.T("Conta Google no YouTube", "Google account in YouTube"), Lingua.T("as tuas subscrições e os gostos", "your subscriptions and likes"), Lingua.T("entrar", "sign in"), "rocka-tubo:?fazer=google" },
                };
            }
        }

        private static List<Passo> _cache;
        private static DateTime _cacheAt;

        /// <summary>The steps and their state; read from the shared folder at most every 30 seconds.</summary>
        public static async Task<List<Passo>> ReadAsync(bool fresh = false)
        {
            if (!fresh && _cache != null && (DateTime.UtcNow - _cacheAt).TotalSeconds < 30) return _cache;
            Dictionary<string, string> said = new Dictionary<string, string>(StringComparer.Ordinal);
            HashSet<string> files = new HashSet<string>(StringComparer.Ordinal);
            StorageFolder f = Formatos.Folder();
            if (f != null)
            {
                try
                {
                    foreach (StorageFile file in await f.GetFilesAsync())
                    {
                        files.Add(file.Name);
                        if (!file.Name.StartsWith("passos-", StringComparison.Ordinal) || !file.Name.EndsWith(".json", StringComparison.Ordinal)) continue;
                        JsonObject root;
                        if (!JsonObject.TryParse(await FileIO.ReadTextAsync(file), out root) || !Formatos.Readable(root, Formatos.Passos)) continue;
                        foreach (IJsonValue v in root.GetNamedArray("steps", new JsonArray()))
                        {
                            if (v.ValueType != JsonValueType.Object) continue;
                            JsonObject o = v.GetObject();
                            said[o.GetNamedString("id", string.Empty)] = o.GetNamedString("state", string.Empty);
                        }
                    }
                }
                catch (Exception) { }
            }
            List<Passo> list = new List<Passo>();
            foreach (string[] s in Steps)
            {
                string state;
                said.TryGetValue(s[0], out state);
                bool done = state == "done";
                // what the shared folder already proves, without the app having to say it; the app's own word comes first (what it left there
                // stays when the session ends)
                if (state != "todo" && state != Ended)
                {
                    if (s[0] == "zap.conta") done |= files.Contains("zap.json") || files.Contains("pessoas-zap.json");
                    if (s[0] == "zap.contactos") done |= files.Contains("pessoas-zap.json");
                    if (s[0] == "gram.entrar") done |= files.Contains("social-gram.json") || files.Contains("gram.partilha.bin");
                    if (s[0] == "x.entrar") done |= files.Contains("social-x.json");
                    if (s[0] == "reddit.entrar") done |= files.Contains("social-reddit.json");
                }
                list.Add(new Passo { Id = s[0], Title = s[1], Why = s[2], Action = s[3], Link = s[4], Done = done, Expired = state == Ended });
            }
            _cache = list;
            _cacheAt = DateTime.UtcNow;
            return list;
        }

        private const string Ended = "expired";
        private static readonly System.Threading.SemaphoreSlim Writing = new System.Threading.SemaphoreSlim(1, 1);
        private static readonly Dictionary<string, string> Last = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>An app says one of its own steps is done (or undone). Only the app the step belongs to writes its file.</summary>
        public static Task MarkAsync(string app, string id, bool done) { return MarkAsync(app, id, done ? "done" : "todo"); }

        /// <summary>
        /// The network answered this account (true), or said its session ended (false). Called at each answer, from any thread: only a
        /// change is written. Never waits and never throws; a line that fell is neither, and must not come here.
        /// </summary>
        public static void Session(string app, string id, bool alive)
        {
            string state = alive ? "done" : Ended;
            lock (Last)
            {
                string before;
                if (Last.TryGetValue(id, out before) && before == state) return;
                Last[id] = state;
            }
            Task write = MarkAsync(app, id, state);
        }

        private static async Task MarkAsync(string app, string id, string state)
        {
            lock (Last) Last[id] = state;
            await Writing.WaitAsync();
            try
            {
                lock (Last) state = Last[id];   // two at once: what is written is always the last thing said
                JsonObject root = await Formatos.ReadAsync("passos-" + app + ".json", Formatos.Passos) ?? new JsonObject();
                JsonArray old = root.ContainsKey("steps") ? root.GetNamedArray("steps") : new JsonArray();
                JsonArray steps = new JsonArray();
                foreach (IJsonValue v in old)
                {
                    if (v.ValueType != JsonValueType.Object) continue;
                    if (v.GetObject().GetNamedString("id", string.Empty) != id) steps.Add(v);
                    else
                    {
                        string before = v.GetObject().GetNamedString("state", string.Empty);
                        if (before == state) return;                       // said already
                        if (before == "todo" && state == Ended) return;    // the person signed out: a late refusal is no news
                    }
                }
                JsonObject me = new JsonObject();
                me["id"] = JsonValue.CreateStringValue(id);
                me["state"] = JsonValue.CreateStringValue(state);
                me["at"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                steps.Add(me);
                JsonObject next = new JsonObject();
                next["v"] = JsonValue.CreateNumberValue(Formatos.Passos);
                next["app"] = JsonValue.CreateStringValue(app);
                next["updated"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                next["steps"] = steps;
                await Formatos.WriteAsync("passos-" + app + ".json", next);
                _cache = null;
            }
            catch (Exception) { lock (Last) Last.Remove(id); }   // not written: the next answer tries again
            finally { Writing.Release(); }
        }
    }
}

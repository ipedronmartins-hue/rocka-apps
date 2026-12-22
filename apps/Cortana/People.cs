using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.UI.Xaml.Media;

namespace Cortana
{
    /// <summary>
    /// One human across networks (docs/ecossistema.md 2.2 and decision 3): the Cortana is the only writer of pessoas.json. It reads each
    /// network's pessoas-&lt;app&gt;.json and joins by phone number, then by the same name; the owner's own corrections (joins and splits,
    /// kept in pessoas-correcoes.json, also written only here) always win over the automatic ones.
    /// </summary>
    public sealed class Human
    {
        public string Id;
        public string Name;
        public string Photo;
        public readonly List<KeyValuePair<string, Rocka.PessoaRede>> Networks = new List<KeyValuePair<string, Rocka.PessoaRede>>();
        /// <summary>Joined by the name only (weaker than a phone number): asked to confirm before a first message.</summary>
        public bool ByNameOnly;

        public string Line { get { return string.Join(" · ", Networks.Select(n => NetName(n.Key)).Distinct()); } }

        public static string NetName(string app)
        {
            switch (app) { case "zap": return "WhatsApp"; case "gram": return "Instagram"; case "x": return "X"; case "reddit": return "Reddit"; case "tubo": return "YouTube"; default: return app; }
        }
    }

    internal static class People
    {
        public static readonly string[] Apps = { "zap", "gram", "x", "reddit", "tubo" };

        private static string Key(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string k = new string(name.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD).Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray());
            return k.Length < 3 ? null : string.Join(" ", k.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>Every network's people joined into persons, sorted by name. Writes pessoas.json for the other apps to read.</summary>
        public static async Task<List<Human>> JoinAsync()
        {
#if DEBUG
            return await Task.FromResult(Fakes.People());
#else
            var byPhone = new Dictionary<string, Human>();
            var byName = new Dictionary<string, Human>();
            var all = new List<Human>();
            HashSet<string> split = Corrections.Split, confirmed = Corrections.Confirmed;
            foreach (string app in Apps)
            {
                List<Rocka.PessoaRede> list = await Rocka.PessoaRede.ReadAsync(app);
                foreach (Rocka.PessoaRede p in list)
                {
                    Human found = null;
                    string phone = string.IsNullOrEmpty(p.Phone) ? null : p.Phone;
                    string name = Key(p.Name);
                    bool weak = false;
                    bool alone = split.Contains(app + ":" + p.Id);   // the owner said this account is someone else: it joins nobody
                    if (alone) { phone = null; name = null; }
                    if (phone != null) byPhone.TryGetValue(phone, out found);
                    if (found == null && name != null && byName.TryGetValue(name, out found)) weak = phone == null || found.Networks.All(n => string.IsNullOrEmpty(n.Value.Phone));
                    if (found == null)
                    {
                        found = new Human { Id = app + ":" + p.Id, Name = p.Name, Photo = p.Photo };
                        all.Add(found);
                    }
                    else if (weak) found.ByNameOnly = true;
                    found.Networks.Add(new KeyValuePair<string, Rocka.PessoaRede>(app, p));
                    if (string.IsNullOrEmpty(found.Photo)) found.Photo = p.Photo;
                    if (phone != null) byPhone[phone] = found;
                    if (name != null && !byName.ContainsKey(name)) byName[name] = found;
                }
            }
            foreach (Human h in all) if (h.ByNameOnly && confirmed.Contains(h.Id)) h.ByNameOnly = false;   // the owner said yes once
            all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            await WriteAsync(all);
            return all;
#endif
        }

        private static Task WriteAsync(List<Human> all)
        {
            JsonArray a = new JsonArray();
            foreach (Human p in all.Take(3000))
            {
                JsonObject o = new JsonObject();
                o["id"] = JsonValue.CreateStringValue(p.Id);
                o["name"] = JsonValue.CreateStringValue(p.Name ?? string.Empty);
                o["photo"] = JsonValue.CreateStringValue(p.Photo ?? string.Empty);
                o["byName"] = JsonValue.CreateBooleanValue(p.ByNameOnly);
                JsonArray nets = new JsonArray();
                foreach (var n in p.Networks)
                {
                    JsonObject x = new JsonObject();
                    x["app"] = JsonValue.CreateStringValue(n.Key);
                    x["id"] = JsonValue.CreateStringValue(n.Value.Id ?? string.Empty);
                    x["open"] = JsonValue.CreateStringValue(n.Value.Open ?? string.Empty);
                    nets.Add(x);
                }
                o["networks"] = nets;
                a.Add(o);
            }
            JsonObject root = new JsonObject();
            root["v"] = JsonValue.CreateNumberValue(Rocka.Formatos.Pessoas);
            root["updated"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            root["people"] = a;
            return Rocka.Formatos.WriteAsync("pessoas.json", root);
        }
    }

    /// <summary>One app's line in "ligações": when it last left its news, and so how it is (green, amber, red).</summary>
    public sealed class LinkItem
    {
        public string Name;
        public string Line;
        public string Time;
        public Brush State;
        public string Open;
        internal SuiteApp App;

        private static Brush Of(string color)
        {
            return new SolidColorBrush(Windows.UI.ColorHelper.FromArgb(0xFF, Convert.ToByte(color.Substring(3, 2), 16), Convert.ToByte(color.Substring(5, 2), 16), Convert.ToByte(color.Substring(7, 2), 16)));
        }

        public static async Task<List<LinkItem>> LoadAsync()
        {
            var resumos = new Dictionary<string, DateTimeOffset>();
            try { foreach (Rocka.Resumo r in await Rocka.Resumo.ReadAllAsync()) resumos[r.App] = r.Updated; } catch (Exception) { }
            var posts = new Dictionary<string, long>();
            try { foreach (var p in await Rocka.SocialPost.ReadAllAsync()) { long t; posts.TryGetValue(p.App ?? string.Empty, out t); if (p.Time > t) posts[p.App ?? string.Empty] = p.Time; } } catch (Exception) { }
            var list = new List<LinkItem>();
            foreach (SuiteApp app in await SuiteApp.LoadAsync())
            {
                if (!app.Installed)
                {
                    list.Add(new LinkItem { Name = app.Name, Line = app.What + ". " + L.T("Por instalar: toca para a procurar na MetroStore", "Not installed: touch to look for it in the MetroStore"), Time = string.Empty, State = Of("#FF808080"), App = app });
                    continue;
                }
                string watched = app.Package == "Tubo" ? "tubo" : app.Package == "Gram" ? "gram" : app.Summary;
                if (watched == null) { list.Add(new LinkItem { Name = app.Name, Line = app.What, Time = string.Empty, State = app.Back, App = app }); continue; }   // no connection to watch
                DateTimeOffset last = DateTimeOffset.MinValue;
                DateTimeOffset r;
                if (resumos.TryGetValue(watched, out r)) last = r;
                long t;
                if (posts.TryGetValue(watched, out t) && t > 0 && DateTimeOffset.FromUnixTimeSeconds(t) > last) last = DateTimeOffset.FromUnixTimeSeconds(t);
                double hours = last == DateTimeOffset.MinValue ? double.MaxValue : (DateTimeOffset.UtcNow - last).TotalHours;
                list.Add(new LinkItem
                {
                    Name = app.Name,
                    Line = app.What + ". " + (hours == double.MaxValue ? L.T("ainda sem notícias desta app: abre-a uma vez", "no word from this app yet: open it once") : hours < 0.75 ? L.T("ligada", "connected") : hours < 12 ? L.T("sem novidades há algum tempo", "quiet for a while") : L.T("parada: abre-a para voltar a ligar", "stopped: open it to connect again")),
                    Time = hours == double.MaxValue ? string.Empty : hours < 1 ? (int)Math.Max(1, hours * 60) + " min" : hours < 48 ? (int)hours + " h" : (int)(hours / 24) + L.T(" dias", " days"),
                    State = Of(hours < 0.75 ? "#FF25D366" : hours < 12 ? "#FFFFB900" : "#FFE81123"),
                    App = app
                });
            }
            // other apps by the same hand that are not part of the suite: only where they are installed
            foreach (var app in new[] { Tuple.Create("Stream", L.T("rádio e música", "radio and music"), "rocka-som:", "#FF00ABA9", "Som"), Tuple.Create("Clipe", L.T("fotos e vídeos editados", "edited photos and videos"), "rocka-clipe:", "#FFA200FF", "Clipe"), Tuple.Create("Metro", L.T("o navegador", "the browser"), "https://duckduckgo.com/", "#FF0A84FF", "Navegador") })
                if (await Rocka.Links.Installed(new Uri(app.Item3), "Rocka." + app.Item5 + "_dq4cmwdyh1fdt"))
                    list.Add(new LinkItem { Name = app.Item1, Line = app.Item2, Time = string.Empty, Open = app.Item3, State = Of(app.Item4) });
            return list;
        }
    }

    /// <summary>
    /// The owner's corrections to the joins (decision 3: they always win). Split: an account ("app:id") that is someone else and joins
    /// nobody. Confirmed: a person joined only by the name that the owner said is one person (no more questions). Kept on this phone.
    /// </summary>
    internal static class Corrections
    {
        private static HashSet<string> Read(string key)
        {
            object v = Windows.Storage.ApplicationData.Current.LocalSettings.Values[key];
            return new HashSet<string>(((v as string) ?? string.Empty).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        }

        private static void Write(string key, HashSet<string> set) { Windows.Storage.ApplicationData.Current.LocalSettings.Values[key] = string.Join("\n", set); }

        public static HashSet<string> Split { get { return Read("pessoas.separadas"); } }
        public static HashSet<string> Confirmed { get { return Read("pessoas.confirmadas"); } }

        public static void SplitOff(string app, string id) { var s = Split; s.Add(app + ":" + id); Write("pessoas.separadas", s); }
        public static void Confirm(string personId) { var s = Confirmed; s.Add(personId); Write("pessoas.confirmadas", s); }
    }
}
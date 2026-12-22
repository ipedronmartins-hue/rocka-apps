using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace Rocka
{
    /// <summary>
    /// The shared folder's rules (docs/ecossistema.md, 2.2 and 6): every file carries its format version, one app writes each file,
    /// files are written whole (a temporary file renamed over the old one), and a reader skips what a newer app wrote rather than
    /// misreading it. Files: &lt;app&gt;.json (what is unread), social-&lt;app&gt;.json (recent posts), pessoas-&lt;app&gt;.json (the people of
    /// one network), pessoas.json (the people joined across networks, written only by the Cortana).
    /// </summary>
    public static class Formatos
    {
        public const int Resumo = 1;
        public const int Social = 1;
        public const int Pessoas = 1;
        public const int Passos = 1;

        /// <summary>A file this app understands: no version (written before versions existed) or one it knows.</summary>
        public static bool Readable(JsonObject root, int known)
        {
            if (root == null) return false;
            double v = root.GetNamedNumber("v", 0);
            return v <= known;
        }

        /// <summary>The unread summaries are the files that are not of another format.</summary>
        public static bool IsResumoFile(string name)
        {
            return name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith("social-", StringComparison.Ordinal)
                && !name.StartsWith("pessoas", StringComparison.Ordinal)
                && !name.StartsWith("cortana-", StringComparison.Ordinal)
                && !name.StartsWith("ler-", StringComparison.Ordinal)
                && !name.StartsWith("passos-", StringComparison.Ordinal);
        }

        public static StorageFolder Folder()
        {
            try { return ApplicationData.Current.GetPublisherCacheFolder("resumos"); }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// On signing out: what this app left in the shared folder (unread summary, recent posts, people, and for the Gram the
        /// lock screen photo) goes, so nothing of that account stays behind. The first steps are kept.
        /// </summary>
        public static async Task ForgetAsync(string app)
        {
            StorageFolder f = Folder();
            if (f == null) return;
            List<string> names = new List<string> { app + ".json", "social-" + app + ".json", "pessoas-" + app + ".json" };
            if (app == "gram") names.Add("foto.jpg");
            foreach (string name in names)
            {
                try { StorageFile file = await f.TryGetItemAsync(name) as StorageFile; if (file != null) await file.DeleteAsync(StorageDeleteOption.PermanentDelete); }
                catch (Exception) { }
            }
        }

        /// <summary>Writes a whole file at once: a reader never sees half of it.</summary>
        public static async Task WriteAsync(string name, JsonObject root)
        {
            StorageFolder f = Folder();
            if (f == null) return;
            StorageFile tmp = await f.CreateFileAsync(name + ".tmp", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(tmp, root.Stringify());
            await tmp.RenameAsync(name, NameCollisionOption.ReplaceExisting);
        }

        public static async Task<JsonObject> ReadAsync(string name, int known)
        {
            try
            {
                StorageFolder f = Folder();
                StorageFile file = f == null ? null : await f.TryGetItemAsync(name) as StorageFile;
                if (file == null) return null;
                JsonObject root;
                if (!JsonObject.TryParse(await FileIO.ReadTextAsync(file), out root) || !Readable(root, known)) return null;
                return root;
            }
            catch (Exception) { return null; }
        }
    }

    /// <summary>A person as one network knows them (pessoas-&lt;app&gt;.json). The Cortana joins these into one person per human.</summary>
    public sealed class PessoaRede
    {
        /// <summary>The network's own id: phone-number JID, Instagram user id, X handle...</summary>
        public string Id;
        public string Name;
        /// <summary>Phone number in +351... form, when the network knows it (WhatsApp); the strongest key to join on.</summary>
        public string Phone;
        public string Handle;
        public string Photo;
        /// <summary>How to open this person in their app (rocka-zap:?chat=..., rocka-gramdirect:?user=...).</summary>
        public string Open;

        /// <summary>The people of one network, written by that network's app only (one writer per file).</summary>
        public static Task WriteAsync(string app, IEnumerable<PessoaRede> people)
        {
            JsonArray a = new JsonArray();
            int n = 0;
            foreach (PessoaRede p in people)
            {
                if (string.IsNullOrEmpty(p.Id) || n++ >= 2000) continue;   // capped: the file stays small
                JsonObject o = new JsonObject();
                o["id"] = JsonValue.CreateStringValue(p.Id);
                o["name"] = JsonValue.CreateStringValue(p.Name ?? string.Empty);
                o["phone"] = JsonValue.CreateStringValue(p.Phone ?? string.Empty);
                o["handle"] = JsonValue.CreateStringValue(p.Handle ?? string.Empty);
                o["photo"] = JsonValue.CreateStringValue(p.Photo ?? string.Empty);
                o["open"] = JsonValue.CreateStringValue(p.Open ?? string.Empty);
                a.Add(o);
            }
            JsonObject root = new JsonObject();
            root["v"] = JsonValue.CreateNumberValue(Formatos.Pessoas);
            root["app"] = JsonValue.CreateStringValue(app);
            root["updated"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            root["people"] = a;
            return Formatos.WriteAsync("pessoas-" + app + ".json", root);
        }

        public static async Task<List<PessoaRede>> ReadAsync(string app)
        {
            List<PessoaRede> list = new List<PessoaRede>();
            JsonObject root = await Formatos.ReadAsync("pessoas-" + app + ".json", Formatos.Pessoas);
            if (root == null) return list;
            foreach (IJsonValue v in root.GetNamedArray("people", new JsonArray()))
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject o = v.GetObject();
                list.Add(new PessoaRede
                {
                    Id = o.GetNamedString("id", string.Empty), Name = o.GetNamedString("name", string.Empty), Phone = o.GetNamedString("phone", string.Empty),
                    Handle = o.GetNamedString("handle", string.Empty), Photo = o.GetNamedString("photo", string.Empty), Open = o.GetNamedString("open", string.Empty)
                });
            }
            return list;
        }
    }
}

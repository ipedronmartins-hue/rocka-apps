using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Cofre
{
    /// <summary>
    /// What goes in Aura's backup: the vaults this app knows, each as it is, closed with its own password. They live where the person put them,
    /// so on the way back they wait here (vieram.json, and the files in "copia-cofres") until the person chooses a place. A vault is the same
    /// one when its bytes are: an older version comes back apart and never over the file.
    /// </summary>
    internal static class MinhaCopia
    {
        internal sealed class Veio { public string Nome, Ficheiro; }
        private const string List = "vieram.json", Box = "copia-cofres";
        /// <summary>The page, when there is one: something came or went.</summary>
        public static Action Mudou;

        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "cofre", Files = BoxAsync,
                // one that could not be read has no key: it is only there to be counted as missing
                Sections = new List<CopiaSeccao> { new CopiaSeccao { Name = "cofres", Key = o => o.ContainsKey("falta") ? null : o.GetNamedString("f", string.Empty), FileOf = o => o.GetNamedString("f", string.Empty), Read = ReadAsync, Change = ChangeAsync } }
            };
        }

        private static async Task<StorageFolder> BoxAsync() { return await ApplicationData.Current.LocalFolder.CreateFolderAsync(Box, CreationCollisionOption.OpenIfExists); }
        private static JsonObject Item(string name, string file) { JsonObject o = new JsonObject(); o["n"] = JsonValue.CreateStringValue(name); o["f"] = JsonValue.CreateStringValue(file); return o; }

        // the vaults, copied to the app's own folder for the backup to take, and the ones still waiting for a place
        private static async Task<List<JsonObject>> ReadAsync()
        {
            StorageFolder box = await BoxAsync();
            List<JsonObject> all = new List<JsonObject>();
            HashSet<string> seen = new HashSet<string>();
            foreach (var x in Sessao.Conhecidos())
            {
                try
                {
                    byte[] b = await Sessao.LerAsync(await Sessao.BuscarAsync(x.Key));
                    if (b.Length == 0 && Sessao.Copias(x.Key).Count == 0) continue;   // chosen for a new vault that was never made
                    if (b.Length < 100 || b.Length > 64 << 20 || b[0] != 0x03 || b[1] != 0xD9 || b[2] != 0xA2 || b[3] != 0x9A) throw new IOException("not a vault");
                    string file = string.Concat(Cifras.Sha256(b).Take(16).Select(c => c.ToString("x2"))) + ".kdbx";
                    if (!seen.Add(file)) continue;
                    StorageFile there = await box.TryGetItemAsync(file) as StorageFile;
                    if (there == null || (long)(await there.GetBasicPropertiesAsync()).Size != b.Length) await FileIO.WriteBytesAsync(await box.CreateFileAsync(file, CreationCollisionOption.ReplaceExisting), b);
                    all.Add(Item(x.Value, file));
                }
                catch (Exception ex)
                {
                    Falhas.Write("cofre", ex, "backup");
                    JsonObject o = Item(x.Value, "falta-" + Guid.NewGuid().ToString("N")); o["falta"] = JsonValue.CreateBooleanValue(true); all.Add(o);
                }
            }
            foreach (JsonObject o in await Guarda.ListAsync(List, o => o)) if (seen.Add(o.GetNamedString("f", string.Empty))) all.Add(JsonObject.Parse(o.Stringify()));
            return all;
        }

        private static async Task ChangeAsync(List<JsonObject> put, List<string> gone)
        {
            List<JsonObject> now = (await Guarda.ListAsync(List, o => o)).Where(o => !gone.Contains(o.GetNamedString("f", string.Empty))).ToList();
            foreach (JsonObject o in put) if (!now.Any(x => x.GetNamedString("f", string.Empty) == o.GetNamedString("f", string.Empty))) now.Add(o);
            await KeepAsync(now);
            Action m = Mudou; if (m != null) m();
        }

        private static async Task KeepAsync(List<JsonObject> list)
        {
            JsonArray a = new JsonArray(); foreach (JsonObject o in list) a.Add(JsonObject.Parse(o.Stringify()));
            await Guarda.WriteAsync(List, a.Stringify());
        }

        // ---- for the page ----

        /// <summary>The ones waiting for a place, whose file did come.</summary>
        public static async Task<List<Veio>> VieramAsync()
        {
            StorageFolder box = await BoxAsync(); List<Veio> all = new List<Veio>();
            foreach (JsonObject o in await Guarda.ListAsync(List, o => o)) { string f = o.GetNamedString("f", string.Empty); if (Copia.IsBare(f) && await box.TryGetItemAsync(f) != null) all.Add(new Veio { Nome = o.GetNamedString("n", "Cofre.kdbx"), Ficheiro = f }); }
            return all;
        }
        public static async Task<byte[]> BytesAsync(Veio v) { return await Sessao.LerAsync(await (await BoxAsync()).GetFileAsync(v.Ficheiro)); }
        public static async Task TirarAsync(Veio v)
        {
            await KeepAsync((await Guarda.ListAsync(List, o => o)).Where(o => o.GetNamedString("f", string.Empty) != v.Ficheiro).ToList());
            StorageFile f = await (await BoxAsync()).TryGetItemAsync(v.Ficheiro) as StorageFile; if (f != null) await f.DeleteAsync(StorageDeleteOption.PermanentDelete);
        }

        /// <summary>The copies made for a backup go away, some time after it.</summary>
        public static async Task LimparAsync()
        {
            try
            {
                HashSet<string> stay = new HashSet<string>((await Guarda.ListAsync(List, o => o)).Select(o => o.GetNamedString("f", string.Empty)));
                foreach (StorageFile f in await (await BoxAsync()).GetFilesAsync()) if (!stay.Contains(f.Name) && DateTimeOffset.Now - (await f.GetBasicPropertiesAsync()).DateModified > TimeSpan.FromHours(1)) await f.DeleteAsync(StorageDeleteOption.PermanentDelete);
            }
            catch (Exception ex) { Falhas.Write("cofre", ex, "tidy"); }
        }
    }
}

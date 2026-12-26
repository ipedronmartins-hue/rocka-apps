using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace Rocka
{
    /// <summary>
    /// What each of our apps leaves for the lock screen app ("Bloqueio"): a small summary in a folder all apps signed by the same
    /// publisher share (declared "resumos" in each manifest). Written whole to a .tmp file and then put in place, so a reader never
    /// sees half of it. Nothing is written when the folder is not declared (the call does nothing).
    /// </summary>
    public sealed class Resumo
    {
        public string App;                 // "zap", "x", "gram", "cortana"
        public int Count;                  // what is unread
        public string Title;               // e.g. "WhatsApp"
        public List<string> Lines = new List<string>();     // each line full (who and what)
        public List<string> Private = new List<string>();   // the same, without content (e.g. "3 mensagens da Ana")
        public List<string> Chats = new List<string>();     // of a messaging app, the conversation of each line, in the same order: the lock can answer there
        public List<string> Names = new List<string>();     // and whose it is
        public DateTimeOffset Updated = DateTimeOffset.UtcNow;

        private const string Folder = "resumos";

        private static StorageFolder Shared()
        {
            try { return ApplicationData.Current.GetPublisherCacheFolder(Folder); }
            catch (Exception) { return null; }
        }

        public async Task WriteAsync(bool poke = true)
        {
            StorageFolder f = Shared();
            if (f == null || string.IsNullOrEmpty(App)) return;
            try
            {
                JsonObject o = new JsonObject();
                o["v"] = JsonValue.CreateNumberValue(Formatos.Resumo);
                o["app"] = JsonValue.CreateStringValue(App);
                o["count"] = JsonValue.CreateNumberValue(Count);
                o["title"] = JsonValue.CreateStringValue(Title ?? string.Empty);
                o["updated"] = JsonValue.CreateNumberValue(Updated.ToUnixTimeSeconds());
                JsonArray lines = new JsonArray(), priv = new JsonArray();
                foreach (string l in Lines) lines.Add(JsonValue.CreateStringValue(l ?? string.Empty));
                foreach (string l in Private) priv.Add(JsonValue.CreateStringValue(l ?? string.Empty));
                o["lines"] = lines; o["private"] = priv;
                if (Chats.Count > 0 && Chats.Count == Names.Count)
                {
                    JsonArray chats = new JsonArray(), names = new JsonArray();
                    foreach (string c in Chats) chats.Add(JsonValue.CreateStringValue(c ?? string.Empty));
                    foreach (string c in Names) names.Add(JsonValue.CreateStringValue(c ?? string.Empty));
                    o["chats"] = chats; o["names"] = names;
                }
                StorageFile tmp = await f.CreateFileAsync(App + "." + Windows.ApplicationModel.Package.Current.Id.Name + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, o.Stringify());
                await tmp.RenameAsync(App + ".json", NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
            if (poke) await PokeLockAsync();   // the lock screen is drawn again now, not in up to 15 minutes
        }

        private static DateTime _lastPoke = DateTime.MinValue;

        /// <summary>
        /// Asks the lock screen app to draw its panel again, through its app service (apps of the same publisher may talk this way).
        /// At most every 20 seconds from one app; nothing happens when the lock screen app is not installed.
        /// </summary>
        private static bool _pokeQueued;

        public static async Task PokeLockAsync()
        {
            double since = (DateTime.UtcNow - _lastPoke).TotalSeconds;
            if (since < 20)
            {
                // too soon: one more paint at the end of the 20 s, so the last change is never left out
                if (_pokeQueued) return;
                _pokeQueued = true;
                await Task.Delay(TimeSpan.FromSeconds(20 - since));
                _pokeQueued = false;
                await PokeLockAsync();
                return;
            }
            _lastPoke = DateTime.UtcNow;
            try
            {
                using (Windows.ApplicationModel.AppService.AppServiceConnection c = new Windows.ApplicationModel.AppService.AppServiceConnection
                {
                    AppServiceName = "rocka.bloqueio",
                    PackageFamilyName = "Rocka.Bloqueio_dq4cmwdyh1fdt"
                })
                {
                    if (await c.OpenAsync() != Windows.ApplicationModel.AppService.AppServiceConnectionStatus.Success) return;
                    Windows.Foundation.Collections.ValueSet m = new Windows.Foundation.Collections.ValueSet();
                    m["do"] = "paint";
                    await c.SendMessageAsync(m);
                }
            }
            catch (Exception) { }
        }

        public static async Task<List<Resumo>> ReadAllAsync()
        {
            List<Resumo> list = new List<Resumo>();
            StorageFolder f = Shared();
            if (f == null) return list;
            foreach (StorageFile file in await f.GetFilesAsync())
            {
                if (!file.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    JsonObject o;
                    if (!JsonObject.TryParse(await FileIO.ReadTextAsync(file), out o)) continue;
                    if (!Formatos.IsResumoFile(file.Name) || !Formatos.Readable(o, Formatos.Resumo)) continue;   // the folder holds other formats too
                    Resumo r = new Resumo { App = o.GetNamedString("app", string.Empty), Count = (int)o.GetNamedNumber("count", 0), Title = o.GetNamedString("title", string.Empty), Updated = DateTimeOffset.FromUnixTimeSeconds((long)o.GetNamedNumber("updated", 0)) };
                    foreach (IJsonValue v in o.GetNamedArray("lines", new JsonArray())) r.Lines.Add(v.GetString());
                    foreach (IJsonValue v in o.GetNamedArray("private", new JsonArray())) r.Private.Add(v.GetString());
                    foreach (IJsonValue v in o.GetNamedArray("chats", new JsonArray())) r.Chats.Add(v.GetString());
                    foreach (IJsonValue v in o.GetNamedArray("names", new JsonArray())) r.Names.Add(v.GetString());
                    list.Add(r);
                }
                catch (Exception) { }
            }
            return list;
        }

        // ---- the feed photo Gram leaves (already small), and the lock screen app's sign of life ----

        public static async Task WritePhotoAsync(Windows.Storage.Streams.IBuffer jpeg)
        {
            StorageFolder f = Shared();
            if (f == null) return;
            try
            {
                StorageFile tmp = await f.CreateFileAsync("foto.tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBufferAsync(tmp, jpeg);
                await tmp.RenameAsync("foto.jpg", NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
        }

        public static async Task<StorageFile> PhotoAsync()
        {
            StorageFolder f = Shared();
            if (f == null) return null;
            try { return await f.TryGetItemAsync("foto.jpg") as StorageFile; } catch (Exception) { return null; }
        }

        /// <summary>The lock screen app is alive (it wrote this within the last hour): then the others leave the lock image to it.</summary>
        public static async Task<bool> LockAppAliveAsync()
        {
            StorageFolder f = Shared();
            if (f == null) return false;
            try
            {
                StorageFile beat = await f.TryGetItemAsync("bloqueio.pulso") as StorageFile;
                if (beat == null) return false;
                long at;
                return long.TryParse(await FileIO.ReadTextAsync(beat), out at) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - at < 3600;
            }
            catch (Exception) { return false; }
        }

        public static async Task BeatAsync()
        {
            StorageFolder f = Shared();
            if (f == null) return;
            try
            {
                StorageFile beat = await f.CreateFileAsync("bloqueio.pulso", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(beat, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
            }
            catch (Exception) { }
        }
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace Rocka
{
    /// <summary>
    /// The video being watched in the Short, left for our lock screen in the folder our apps share: which one, its title and the second it is
    /// in. Not a .json: the apps that read the unread summaries take every .json there. Old after ten minutes.
    /// </summary>
    internal sealed class VideoAgora
    {
        public string Id = string.Empty, Titulo = string.Empty;
        public int Segundo;

        private const string FileName = "video-short.txt";
        private static readonly SemaphoreSlim Turn = new SemaphoreSlim(1);   // writing and taking away never cross

        private static StorageFolder Shared() { try { return ApplicationData.Current.GetPublisherCacheFolder("resumos"); } catch (Exception) { return null; } }

        /// <summary>null takes it away: nothing is being watched.</summary>
        public static async Task DeixarAsync(VideoAgora v)
        {
            StorageFolder f = Shared();
            if (f == null) return;
            await Turn.WaitAsync();
            try
            {
                if (v == null) { IStorageItem old = await f.TryGetItemAsync(FileName); if (old != null) await old.DeleteAsync(); return; }
                JsonObject o = new JsonObject();
                o["v"] = JsonValue.CreateNumberValue(1);
                o["id"] = JsonValue.CreateStringValue(v.Id);
                o["titulo"] = JsonValue.CreateStringValue(v.Titulo ?? string.Empty);
                o["segundo"] = JsonValue.CreateNumberValue(v.Segundo);
                o["em"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                StorageFile t = await f.CreateFileAsync("video-short.tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(t, o.Stringify());
                await t.RenameAsync(FileName, NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
            finally { Turn.Release(); }
        }

        /// <summary>What was being watched in the last ten minutes; null when nothing was.</summary>
        public static async Task<VideoAgora> LerAsync()
        {
            try
            {
                StorageFolder f = Shared();
                StorageFile file = f == null ? null : await f.TryGetItemAsync(FileName) as StorageFile;
                JsonObject o;
                if (file == null || !JsonObject.TryParse(await FileIO.ReadTextAsync(file), out o) || o.GetNamedNumber("v", 0) != 1) return null;
                double age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - o.GetNamedNumber("em", 0);
                VideoAgora v = new VideoAgora { Id = o.GetNamedString("id", string.Empty), Titulo = o.GetNamedString("titulo", string.Empty), Segundo = Math.Max(0, (int)o.GetNamedNumber("segundo", 0)) };
                return age < 0 || age > 600 || !Valido(v.Id) ? null : v;
            }
            catch (Exception) { return null; }
        }

        /// <summary>It goes into an address: only what an id of YouTube is made of.</summary>
        public static bool Valido(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 20) return false;
            foreach (char c in id) if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_')) return false;
            return true;
        }
    }
}

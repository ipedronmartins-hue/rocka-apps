using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Mapas
{
    /// <summary>What this app puts in the backup the Cortana makes (Common\Copia.cs). No accounts and nothing that can be fetched again.</summary>
    internal static class MinhaCopia
    {
        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "mapas",
                Sections = new List<CopiaSeccao>
                {
                    Copia.FileList("lugares", "places.json", PlaceKey, Store.ReadPlacesAgainAsync),
                    new CopiaSeccao { Name = "percursos", Key = o => ((long)o.GetNamedNumber("s", 0)).ToString(), Read = TracksAsync, Change = ChangeTracksAsync },
                    Copia.Settings("tiles", "voice")
                }
            };
        }

        private static string PlaceKey(JsonObject o)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return o.GetNamedString("n", string.Empty) + "|" + o.GetNamedNumber("a", 0).ToString("0.00000", inv) + "|" + o.GetNamedNumber("o", 0).ToString("0.00000", inv);
        }

        private static async Task<StorageFolder> FolderAsync() { return await ApplicationData.Current.LocalFolder.CreateFolderAsync("tracks", CreationCollisionOption.OpenIfExists); }

        // one file per track; a damaged one is left out (and left where it is), one that cannot be read stops the backup of this app
        private static async Task<List<JsonObject>> TracksAsync()
        {
            List<JsonObject> list = new List<JsonObject>();
            foreach (StorageFile f in await (await FolderAsync()).GetFilesAsync())
            {
                JsonObject o;
                if (!f.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                bool good = JsonObject.TryParse(await FileIO.ReadTextAsync(f), out o);
                Guarda.Mark("tracks/" + f.Name, !good);
                if (good) list.Add(o);
            }
            return list;
        }

        private static async Task ChangeTracksAsync(List<JsonObject> put, List<string> gone)
        {
            StorageFolder dir = await FolderAsync();
            foreach (JsonObject o in put)
            {
                string name = ((long)o.GetNamedNumber("s", 0)) + ".json";
                StorageFile tmp = await dir.CreateFileAsync(name + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, o.Stringify());
                await tmp.RenameAsync(name, NameCollisionOption.ReplaceExisting);
            }
            foreach (string key in gone)
            {
                StorageFile f = await dir.TryGetItemAsync(key + ".json") as StorageFile;
                if (f != null) await f.DeleteAsync();
            }
        }
    }
}

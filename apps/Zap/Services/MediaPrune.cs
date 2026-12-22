using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;

namespace Zap
{
    // Photos, voice notes and files that were opened stay in the app's folder so they open at once next time; so that a year of them does not
    // fill the phone, the oldest are deleted when the folder passes the limit.
    internal static class MediaPrune
    {
        private const long LimitBytes = 150L * 1024 * 1024;

        public static async Task RunAsync()
        {
            try
            {
                StorageFolder folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync("media", CreationCollisionOption.OpenIfExists);
                var files = (await folder.GetFilesAsync()).ToList();
                var info = new System.Collections.Generic.List<Tuple<StorageFile, ulong, DateTimeOffset>>();
                foreach (StorageFile f in files)
                {
                    var p = await f.GetBasicPropertiesAsync();
                    info.Add(Tuple.Create(f, p.Size, p.DateModified));
                }
                long total = info.Sum(i => (long)i.Item2);
                foreach (var i in info.OrderBy(i => i.Item3))
                {
                    if (total <= LimitBytes) break;
                    try { await i.Item1.DeleteAsync(StorageDeleteOption.PermanentDelete); total -= (long)i.Item2; }
                    catch (Exception) { }
                }
            }
            catch (Exception ex) { AppCore.Log.Warn("cache de ficheiros: nao limpou", ex); }
        }
    }
}

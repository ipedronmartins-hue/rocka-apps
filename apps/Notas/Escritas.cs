using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Notas
{
    /// <summary>What was written with a finger on our lock screen (Trinco), taken from the folder our apps share: one note each, with its picture. Taken twice it stays one: the picture keeps its name.</summary>
    internal static class Escritas
    {
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        internal static async Task RecolherAsync()
        {
            await Gate.WaitAsync();
            try
            {
                StorageFolder from = ApplicationData.Current.GetPublisherCacheFolder("resumos"); StorageFolder dir = null;
                foreach (StorageFile f in (await from.GetFilesAsync()).Where(x => x.Name.StartsWith("escrita-", StringComparison.Ordinal) && x.Name.EndsWith(".jpg", StringComparison.Ordinal)).OrderBy(x => x.Name))
                {
                    try
                    {
                        if (!(await Store.AllAsync()).Any(n => n.Photo == f.Name))
                        {
                            if (dir == null) dir = await ApplicationData.Current.LocalFolder.CreateFolderAsync("fotos", CreationCollisionOption.OpenIfExists);
                            await f.CopyAsync(dir, f.Name, NameCollisionOption.ReplaceExisting); await Store.PutAsync(null, Rocka.Lingua.T("Escrito no bloqueio", "Written on the lock screen"), 0, 0, f.Name);
                        }
                        await f.DeleteAsync();
                    }
                    catch (Exception ex) { Rocka.Falhas.Write("notas", ex, "lock"); }   // one that cannot be taken does not hold the others
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("notas", ex, "lock"); }
            finally { Gate.Release(); }
        }
    }
}

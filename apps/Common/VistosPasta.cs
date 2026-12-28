using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Rocka
{
    /// <summary>The files of Vistos. Every step may fail alone: then each app goes on with what it knows, and a notice shows once more.</summary>
    public static partial class Vistos
    {
        private static Dictionary<string, KeyValuePair<long, string>> _all = new Dictionary<string, KeyValuePair<long, string>>();
        private static readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);
        private static string Meu { get { return "vistos-" + Windows.ApplicationModel.Package.Current.Id.Name + ".txt"; } }

        /// <summary>The invented notices of the pictures: nothing of theirs is written.</summary>
        public static bool SoMemoria;

        public static bool Fora(string app, string marca) { return Fora(_all, app, marca); }

        public static async Task LerAsync() { if (SoMemoria) return; await _one.WaitAsync(); try { _all = await TudoAsync(null); } catch (Exception) { } finally { _one.Release(); } }

        /// <summary>Put away with this mark, or (Lido) read since. Kept in memory at once, so that the next look already knows.</summary>
        public static async Task PorAsync(string app, string marca)
        {
            KeyValuePair<long, string> now = new KeyValuePair<long, string>(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), marca), old;
            if (marca == Lido && (!_all.TryGetValue(app, out old) || old.Value == Lido)) return;   // nothing to undo: no writing at every look
            await _one.WaitAsync();
            try
            {
                _all[app] = now; if (SoMemoria) return; StorageFolder f = Formatos.Folder(); if (f == null) return;
                Dictionary<string, KeyValuePair<long, string>> mine = await TudoAsync(Meu); mine[app] = now;
                StorageFile tmp = await f.CreateFileAsync(Meu + ".tmp", CreationCollisionOption.ReplaceExisting); await FileIO.WriteTextAsync(tmp, Escrever(mine)); await tmp.RenameAsync(Meu, NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
            finally { _one.Release(); }
        }

        private static async Task<Dictionary<string, KeyValuePair<long, string>>> TudoAsync(string only)
        {
            List<string> t = new List<string>(); StorageFolder f = Formatos.Folder();
            if (f != null) foreach (string n in only != null ? new[] { only } : new[] { "vistos-Rocka.Trinco.txt", "vistos-Rocka.Casa.txt" })
                    try { StorageFile x = await f.TryGetItemAsync(n) as StorageFile; if (x != null) t.Add(await FileIO.ReadTextAsync(x)); } catch (Exception) { }
            return Juntar(t);
        }
    }
}

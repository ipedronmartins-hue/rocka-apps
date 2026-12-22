using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace Rocka
{
    /// <summary>
    /// The small files where an app keeps what the person made (favourites, places, lists), in LocalFolder.
    /// The one rule: a file that could not be read is not an empty list. Only "there is no file" means empty; any other failure goes up as an
    /// error, so nobody writes an almost empty list over the good one. A file whose text is damaged is first copied aside under a name of its
    /// own ("...-estragado"), and what can still be read is used. Caches do not need any of this.
    /// </summary>
    internal static class Guarda
    {
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        /// <summary>The text of the file; null when there is none. Throws, with words for the person, when it is there and cannot be read.</summary>
        public static async Task<string> ReadAsync(string name)
        {
            await Gate.WaitAsync();
            try
            {
                for (int turn = 1; ; turn++)
                {
                    try
                    {
                        StorageFile f = await FindAsync(name);
                        return f == null ? null : await FileIO.ReadTextAsync(f);
                    }
                    catch (Exception ex)
                    {
                        if (turn >= 2)
                        {
                            Falhas.Write("leitura de " + name, ex, null);
                            throw new InvalidOperationException(Falhas.T("Não consegui ler isto agora. Ficou como estava; tenta outra vez.", "This could not be read now. It was left as it was; try again."));
                        }
                    }
                    await Task.Delay(300);   // once more: something else may have had it open
                }
            }
            finally { Gate.Release(); }
        }

        // the .tmp is the whole new text when the app stopped between taking the old file away and putting the new one in its place
        private static async Task<StorageFile> FindAsync(string name)
        {
            StorageFolder local = ApplicationData.Current.LocalFolder;
            return (await local.TryGetItemAsync(name) ?? await local.TryGetItemAsync(name + ".tmp")) as StorageFile;
        }

        // files of this app that were found damaged and not written since: the backup says so instead of "nothing to keep"
        private static readonly HashSet<string> _damaged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static int Damaged { get { lock (_damaged) return _damaged.Count; } }
        public static void Mark(string name, bool damaged) { lock (_damaged) { if (damaged) _damaged.Add(name); else _damaged.Remove(name); } }

        /// <summary>Copies a damaged file aside, once for each text. If even that fails the error goes up, and nothing is written over it.</summary>
        public static async Task AsideAsync(string name)
        {
            Mark(name, true);
            StorageFile f = await FindAsync(name);
            if (f != null) await AsideAsync(name, f);
        }

        /// <summary>The same, for an app that opened the file itself.</summary>
        public static async Task AsideAsync(string name, StorageFile f)
        {
            string text = await FileIO.ReadTextAsync(f);
            StorageFolder local = ApplicationData.Current.LocalFolder;
            foreach (StorageFile old in await local.GetFilesAsync())
                if (old.Name.StartsWith(name + "-estragado", StringComparison.OrdinalIgnoreCase) && await FileIO.ReadTextAsync(old) == text) return;
            // numbered here: Windows would put its number before the extension, where the search above does not look
            int n = 1;
            while (await local.TryGetItemAsync(name + "-estragado-" + n) != null) n++;
            await f.CopyAsync(local, name + "-estragado-" + n, NameCollisionOption.FailIfExists);
        }

        /// <summary>A file that is a list of objects. An item that is damaged is left out, after the file was copied aside.</summary>
        public static async Task<List<T>> ListAsync<T>(string name, Func<JsonObject, T> read)
        {
            List<T> list = new List<T>();
            string text = await ReadAsync(name);
            Mark(name, false);
            if (string.IsNullOrEmpty(text)) return list;
            JsonArray a;
            bool damaged = !JsonArray.TryParse(text, out a);
            if (!damaged)
                foreach (IJsonValue v in a)
                {
                    try { list.Add(read(v.GetObject())); }
                    catch (Exception) { damaged = true; }
                }
            if (damaged) await AsideAsync(name);
            return list;
        }

        /// <summary>Writes the file whole: to a .tmp first, then in place of the old one. One write at a time. Throws when it was not kept.</summary>
        public static async Task WriteAsync(string name, string text)
        {
            await Gate.WaitAsync();
            try
            {
                StorageFolder local = ApplicationData.Current.LocalFolder;
                StorageFile tmp = await local.CreateFileAsync(name + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, text);
                StorageFile old = await local.TryGetItemAsync(name) as StorageFile;
                if (old != null) await tmp.MoveAndReplaceAsync(old);
                else await tmp.RenameAsync(name, NameCollisionOption.ReplaceExisting);
                Mark(name, false);
            }
            finally { Gate.Release(); }
        }
    }
}

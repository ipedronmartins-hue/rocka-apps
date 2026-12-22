using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Zap.Host.Storage;

namespace Zap
{
    // Armazenamento na pasta local da app. A escrita e feita para um ficheiro temporario e depois renomeada,
    // para uma falha a meio nao deixar um ficheiro de chaves cortado.
    internal sealed class LocalFolderStorage : IStorage
    {
        private const string TempSuffix = ".tmp";

        private readonly StorageFolder _folder = ApplicationData.Current.LocalFolder;
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new ConcurrentDictionary<string, SemaphoreSlim>();

        public async Task<string> ReadTextAsync(string name)
        {
            SemaphoreSlim gate = GateFor(name);
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                StorageFile file = await TryGetFileAsync(name);
                if (file == null) return null;
                return await FileIO.ReadTextAsync(file);
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task WriteTextAsync(string name, string text)
        {
            SemaphoreSlim gate = GateFor(name);
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                StorageFile temp = await _folder.CreateFileAsync(name + TempSuffix, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(temp, text ?? string.Empty);
                await temp.RenameAsync(name, NameCollisionOption.ReplaceExisting);
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task DeleteAsync(string name)
        {
            SemaphoreSlim gate = GateFor(name);
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                StorageFile file = await TryGetFileAsync(name);
                if (file != null) await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<IList<string>> ListAsync(string prefix)
        {
            List<string> names = new List<string>();
            foreach (StorageFile file in await _folder.GetFilesAsync())
            {
                if (file.Name.EndsWith(TempSuffix, StringComparison.Ordinal)) continue;
                if (file.Name.StartsWith(prefix, StringComparison.Ordinal)) names.Add(file.Name);
            }
            return names;
        }

        /// <summary>Apaga todos os ficheiros da app (so a partir do ecra de diagnostico).</summary>
        public async Task DeleteAllAsync()
        {
            foreach (StorageFile file in await _folder.GetFilesAsync())
            {
                try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); }
                catch (Exception) { }
            }
            // tambem as pastas (media descarregada, avatars): ficam com dados pessoais
            foreach (StorageFolder sub in await _folder.GetFoldersAsync())
            {
                try { await sub.DeleteAsync(StorageDeleteOption.PermanentDelete); }
                catch (Exception) { }
            }
        }

        // o Windows Phone 8.1 nao tem TryGetItemAsync: um ficheiro em falta e uma excecao
        private async Task<StorageFile> TryGetFileAsync(string name)
        {
            try
            {
                return await _folder.GetFileAsync(name);
            }
            catch (System.IO.FileNotFoundException)
            {
                return null;
            }
        }

        private SemaphoreSlim GateFor(string name)
        {
            return _locks.GetOrAdd(name, n => new SemaphoreSlim(1, 1));
        }
    }
}

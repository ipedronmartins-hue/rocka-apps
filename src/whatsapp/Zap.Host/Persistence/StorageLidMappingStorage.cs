using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Unison.Socket.Abstractions;
using Zap.Host.Storage;

namespace Zap.Host.Persistence
{
    /// <summary>
    /// Os pares LID/numero de telefone que o protocolo usa para ligar duas moradas da mesma pessoa. Sem os guardar,
    /// um reinicio perde-os e as conversas antigas deixam de abrir ate o servidor os voltar a dizer.
    /// </summary>
    public sealed class StorageLidMappingStorage : ILidMappingStorage
    {
        private const string File = "lid.json";
        private static readonly TimeSpan FlushDelay = TimeSpan.FromSeconds(2);

        private readonly IStorage _storage;
        private readonly object _gate = new object();
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);
        private Task _loading;
        private bool _flushScheduled;

        public StorageLidMappingStorage(IStorage storage)
        {
            if (storage == null) throw new ArgumentNullException("storage");
            _storage = storage;
        }

        public async Task<IDictionary<string, string>> GetAsync(IEnumerable<string> keys)
        {
            await EnsureLoadedAsync().ConfigureAwait(false);
            IDictionary<string, string> found = new Dictionary<string, string>(StringComparer.Ordinal);
            if (keys == null) return found;
            lock (_gate)
            {
                foreach (string key in keys)
                {
                    string value;
                    if (key != null && _values.TryGetValue(key, out value)) found[key] = value;
                }
            }
            return found;
        }

        public async Task SetAsync(IDictionary<string, string> values)
        {
            if (values == null) return;
            await EnsureLoadedAsync().ConfigureAwait(false);
            bool schedule;
            lock (_gate)
            {
                foreach (KeyValuePair<string, string> pair in values)
                {
                    if (pair.Key != null) _values[pair.Key] = pair.Value;
                }
                schedule = !_flushScheduled;
                _flushScheduled = true;
            }

            if (schedule)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(FlushDelay).ConfigureAwait(false);
                    try { await FlushAsync().ConfigureAwait(false); } catch (Exception) { }
                });
            }
        }

        public async Task FlushAsync()
        {
            Dictionary<string, string> snapshot;
            lock (_gate)
            {
                _flushScheduled = false;
                snapshot = new Dictionary<string, string>(_values);
            }
            await _storage.WriteTextAsync(File, JsonConvert.SerializeObject(snapshot)).ConfigureAwait(false);
        }

        private Task EnsureLoadedAsync()
        {
            lock (_gate)
            {
                if (_loading == null) _loading = LoadAsync();
                return _loading;
            }
        }

        private async Task LoadAsync()
        {
            string json = await _storage.ReadTextAsync(File).ConfigureAwait(false);
            if (string.IsNullOrEmpty(json)) return;
            Dictionary<string, string> stored = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
            if (stored == null) return;
            lock (_gate)
            {
                foreach (KeyValuePair<string, string> pair in stored)
                {
                    if (!_values.ContainsKey(pair.Key)) _values[pair.Key] = pair.Value;
                }
            }
        }
    }
}

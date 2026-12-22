using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Proto;
using Unison.Baileys.Client;
using Unison.Baileys.Crypto;
using Zap.Host.Storage;

namespace Zap.Host.Persistence
{
    /// <summary>
    /// Implementacao propria do <see cref="IKeyStore"/> sobre <see cref="IStorage"/>: uma entrada por ficheiro
    /// para sessoes, chaves de grupo, tokens e chaves de estado; as pre-chaves (centenas) num so ficheiro, gravado
    /// com um pequeno atraso para nao reescrever tudo a cada uma que se gasta.
    /// </summary>
    public sealed class JsonKeyStore : IKeyStore
    {
        private const string SessionPrefix = "sess.";
        private const string SenderKeyPrefix = "skey.";
        private const string TcTokenPrefix = "tctk.";
        private const string SyncKeyPrefix = "ssk.";
        private const string CollectionPrefix = "scs.";
        private const string PreKeysFile = "prekeys.json";
        private const string AccountFile = "account.json";

        private static readonly TimeSpan PreKeyFlushDelay = TimeSpan.FromMilliseconds(400);

        private readonly IStorage _storage;
        private readonly ConcurrentDictionary<string, byte> _sessionIndex = new ConcurrentDictionary<string, byte>();
        private readonly object _preKeyLock = new object();
        private Dictionary<int, PreKeyData> _preKeys = new Dictionary<int, PreKeyData>();
        private bool _preKeyFlushScheduled;
        private bool _initialized;

        public JsonKeyStore(IStorage storage)
        {
            if (storage == null) throw new ArgumentNullException("storage");
            _storage = storage;
        }

        // ---- inicializacao ----

        public async Task InitializeAsync()
        {
            if (_initialized) return;

            foreach (string name in await _storage.ListAsync(SessionPrefix).ConfigureAwait(false))
            {
                _sessionIndex[NameCodec.Decode(name.Substring(SessionPrefix.Length))] = 1;
            }

            string json = await _storage.ReadTextAsync(PreKeysFile).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(json))
            {
                Dictionary<int, PreKeyDto> stored = JsonConvert.DeserializeObject<Dictionary<int, PreKeyDto>>(json);
                if (stored != null)
                {
                    lock (_preKeyLock)
                    {
                        _preKeys = stored.ToDictionary(p => p.Key, p => new PreKeyData
                        {
                            Id = p.Key,
                            KeyPair = new KeyPair(Convert.FromBase64String(p.Value.Priv), Convert.FromBase64String(p.Value.Pub))
                        });
                    }
                }
            }

            _initialized = true;
        }

        public async Task ClearAllAsync()
        {
            foreach (string prefix in new[] { SessionPrefix, SenderKeyPrefix, TcTokenPrefix, SyncKeyPrefix, CollectionPrefix })
            {
                foreach (string name in await _storage.ListAsync(prefix).ConfigureAwait(false))
                {
                    await _storage.DeleteAsync(name).ConfigureAwait(false);
                }
            }
            await _storage.DeleteAsync(PreKeysFile).ConfigureAwait(false);
            await _storage.DeleteAsync(AccountFile).ConfigureAwait(false);
            _sessionIndex.Clear();
            lock (_preKeyLock) { _preKeys = new Dictionary<int, PreKeyData>(); }
        }

        // ---- sessoes Signal ----

        public async Task<byte[]> GetSessionAsync(string jid)
        {
            string text = await _storage.ReadTextAsync(SessionPrefix + NameCodec.Encode(jid)).ConfigureAwait(false);
            return text == null ? null : Convert.FromBase64String(text);
        }

        public async Task SetSessionAsync(string jid, byte[] data)
        {
            await _storage.WriteTextAsync(SessionPrefix + NameCodec.Encode(jid), Convert.ToBase64String(data)).ConfigureAwait(false);
            _sessionIndex[jid] = 1;
        }

        public async Task RemoveSessionAsync(string jid)
        {
            byte ignored;
            _sessionIndex.TryRemove(jid, out ignored);
            await _storage.DeleteAsync(SessionPrefix + NameCodec.Encode(jid)).ConfigureAwait(false);
        }

        public Task<IEnumerable<string>> GetAllSessionJidsAsync()
        {
            return Task.FromResult<IEnumerable<string>>(_sessionIndex.Keys.ToList());
        }

        public bool HasSession(string jid)
        {
            return jid != null && _sessionIndex.ContainsKey(jid);
        }

        // ---- pre-chaves de uso unico ----

        public Task<PreKeyData> GetPreKeyAsync(int id)
        {
            lock (_preKeyLock)
            {
                PreKeyData value;
                return Task.FromResult(_preKeys.TryGetValue(id, out value) ? value : null);
            }
        }

        public Task SetPreKeyAsync(int id, PreKeyData data)
        {
            lock (_preKeyLock) { _preKeys[id] = data; }
            SchedulePreKeyFlush();
            return Task.FromResult(true);
        }

        public Task RemovePreKeyAsync(int id)
        {
            lock (_preKeyLock) { _preKeys.Remove(id); }
            SchedulePreKeyFlush();
            return Task.FromResult(true);
        }

        public Task<Dictionary<int, PreKeyData>> GetAllPreKeysAsync()
        {
            lock (_preKeyLock)
            {
                return Task.FromResult(new Dictionary<int, PreKeyData>(_preKeys));
            }
        }

        /// <summary>Grava ja as pre-chaves pendentes (chamar ao suspender a aplicacao).</summary>
        public async Task FlushAsync()
        {
            Dictionary<int, PreKeyDto> snapshot;
            lock (_preKeyLock)
            {
                _preKeyFlushScheduled = false;
                snapshot = _preKeys.ToDictionary(p => p.Key, p => new PreKeyDto
                {
                    Priv = Convert.ToBase64String(p.Value.KeyPair.Private),
                    Pub = Convert.ToBase64String(p.Value.KeyPair.Public)
                });
            }
            await _storage.WriteTextAsync(PreKeysFile, JsonConvert.SerializeObject(snapshot)).ConfigureAwait(false);
        }

        private void SchedulePreKeyFlush()
        {
            lock (_preKeyLock)
            {
                if (_preKeyFlushScheduled) return;
                _preKeyFlushScheduled = true;
            }

            Task.Run(async () =>
            {
                await Task.Delay(PreKeyFlushDelay).ConfigureAwait(false);
                try { await FlushAsync().ConfigureAwait(false); } catch (Exception) { }
            });
        }

        // ---- chaves de grupo ----

        public async Task<byte[]> GetSenderKeyAsync(string groupJid, string senderJid)
        {
            string text = await _storage.ReadTextAsync(SenderKeyName(groupJid, senderJid)).ConfigureAwait(false);
            return text == null ? null : Convert.FromBase64String(text);
        }

        public Task SetSenderKeyAsync(string groupJid, string senderJid, byte[] data)
        {
            return _storage.WriteTextAsync(SenderKeyName(groupJid, senderJid), Convert.ToBase64String(data));
        }

        public async Task<Dictionary<string, byte[]>> GetAllSenderKeysAsync()
        {
            Dictionary<string, byte[]> all = new Dictionary<string, byte[]>();
            foreach (string name in await _storage.ListAsync(SenderKeyPrefix).ConfigureAwait(false))
            {
                string[] parts = name.Substring(SenderKeyPrefix.Length).Split('.');
                if (parts.Length != 2) continue;
                string text = await _storage.ReadTextAsync(name).ConfigureAwait(false);
                if (text != null) all[NameCodec.Decode(parts[0]) + "|" + NameCodec.Decode(parts[1])] = Convert.FromBase64String(text);
            }
            return all;
        }

        private static string SenderKeyName(string groupJid, string senderJid)
        {
            return SenderKeyPrefix + NameCodec.Encode(groupJid) + "." + NameCodec.Encode(senderJid);
        }

        // ---- tokens de contactos de confianca ----

        public async Task<TcTokenData> GetTcTokenAsync(string jid)
        {
            string text = await _storage.ReadTextAsync(TcTokenPrefix + NameCodec.Encode(jid)).ConfigureAwait(false);
            return text == null ? null : JsonConvert.DeserializeObject<TcTokenData>(text);
        }

        public Task SetTcTokenAsync(string jid, TcTokenData data)
        {
            return _storage.WriteTextAsync(TcTokenPrefix + NameCodec.Encode(jid), JsonConvert.SerializeObject(data));
        }

        public Task RemoveTcTokenAsync(string jid)
        {
            return _storage.DeleteAsync(TcTokenPrefix + NameCodec.Encode(jid));
        }

        public async Task<Dictionary<string, TcTokenData>> GetAllTcTokensAsync()
        {
            Dictionary<string, TcTokenData> all = new Dictionary<string, TcTokenData>();
            foreach (string name in await _storage.ListAsync(TcTokenPrefix).ConfigureAwait(false))
            {
                string text = await _storage.ReadTextAsync(name).ConfigureAwait(false);
                if (text != null) all[NameCodec.Decode(name.Substring(TcTokenPrefix.Length))] = JsonConvert.DeserializeObject<TcTokenData>(text);
            }
            return all;
        }

        // ---- conta (identidade de dispositivo assinada) ----

        public async Task<AccountInfo> GetAccountAsync()
        {
            string text = await _storage.ReadTextAsync(AccountFile).ConfigureAwait(false);
            return text == null ? null : JsonConvert.DeserializeObject<AccountInfo>(text);
        }

        public Task SetAccountAsync(AccountInfo account)
        {
            return _storage.WriteTextAsync(AccountFile, JsonConvert.SerializeObject(account));
        }

        // ---- estado da aplicacao (sincronizacao com o telemovel principal) ----

        public async Task<Message.Types.AppStateSyncKeyData> GetAppStateSyncKeyAsync(string keyId)
        {
            string text = await _storage.ReadTextAsync(SyncKeyPrefix + NameCodec.Encode(keyId)).ConfigureAwait(false);
            return text == null ? null : Message.Types.AppStateSyncKeyData.Parser.ParseFrom(Convert.FromBase64String(text));
        }

        public Task SetAppStateSyncKeyAsync(string keyId, Message.Types.AppStateSyncKeyData data)
        {
            return _storage.WriteTextAsync(SyncKeyPrefix + NameCodec.Encode(keyId), Convert.ToBase64String(Google.Protobuf.MessageExtensions.ToByteArray(data)));
        }

        public async Task<Dictionary<string, Message.Types.AppStateSyncKeyData>> GetAllAppStateSyncKeysAsync()
        {
            Dictionary<string, Message.Types.AppStateSyncKeyData> all = new Dictionary<string, Message.Types.AppStateSyncKeyData>();
            foreach (string name in await _storage.ListAsync(SyncKeyPrefix).ConfigureAwait(false))
            {
                string text = await _storage.ReadTextAsync(name).ConfigureAwait(false);
                if (text != null) all[NameCodec.Decode(name.Substring(SyncKeyPrefix.Length))] = Message.Types.AppStateSyncKeyData.Parser.ParseFrom(Convert.FromBase64String(text));
            }
            return all;
        }

        public async Task<AppStateCollectionState> GetAppStateCollectionStateAsync(string name)
        {
            string text = await _storage.ReadTextAsync(CollectionPrefix + NameCodec.Encode(name)).ConfigureAwait(false);
            return text == null ? null : JsonConvert.DeserializeObject<AppStateCollectionState>(text);
        }

        public Task SetAppStateCollectionStateAsync(string name, AppStateCollectionState state)
        {
            return _storage.WriteTextAsync(CollectionPrefix + NameCodec.Encode(name), JsonConvert.SerializeObject(state));
        }

        public Task RemoveAppStateCollectionStateAsync(string name)
        {
            return _storage.DeleteAsync(CollectionPrefix + NameCodec.Encode(name));
        }

        private sealed class PreKeyDto
        {
            public string Priv { get; set; }
            public string Pub { get; set; }
        }
    }
}

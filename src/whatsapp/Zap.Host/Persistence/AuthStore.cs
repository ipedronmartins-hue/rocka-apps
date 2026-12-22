// Portado de Unison.Uwp/Client/AuthStore.cs (PolyForm Noncommercial; ver NOTICE.txt).
// Diferencas: usa IStorage (cifrado pelo anfitriao) em vez de LocalSettings, para nao depender de Windows.Storage
// nem do limite de 8 KB das definicoes locais.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Unison.Baileys.Client;
using Unison.Baileys.Crypto;
using Zap.Host.Storage;

namespace Zap.Host.Persistence
{
    /// <summary>Guarda e le o <see cref="AuthState"/> (chaves de identidade, emparelhamento, conta).</summary>
    public sealed class AuthStore : IAuthPersistence
    {
        private const string AuthFile = "auth.json";
        // "-v2": the record written before a failed encryption stopped counting as "holds the key" is not trusted; it is
        // left behind once (deleted on load) and every group hands its key out once more
        private const string SenderKeyMemoryFile = "sender-key-memory-v2.json";
        private const string OldSenderKeyMemoryFile = "sender-key-memory.json";

        private readonly IStorage _storage;
        private readonly SemaphoreSlim _saveGate = new SemaphoreSlim(1, 1);
        private string _lastSenderKeyMemoryJson;

        /// <summary>
        /// Ha credenciais guardadas mas nao se conseguiram ler. Quem recebe um null cria um estado novo e
        /// vazio, e esse estado nunca pode ser escrito por cima de credenciais que so falhamos em ler:
        /// uma leitura falhada uma vez desligaria o aparelho da conta para sempre.
        /// </summary>
        private bool _credentialsPresentButUnreadable;

        public AuthStore(IStorage storage)
        {
            if (storage == null) throw new ArgumentNullException("storage");
            _storage = storage;
        }

        public bool CredentialsPresentButUnreadable { get { return _credentialsPresentButUnreadable; } }

        public async Task SaveAsync(AuthState state)
        {
            if (state == null) return;

            await _saveGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_credentialsPresentButUnreadable && !state.Registered)
                {
                    return; // recusa escrever um estado nao registado por cima de credenciais ilegiveis
                }

                if (state.NoiseKey == null || state.NoiseKey.Private == null || state.NoiseKey.Public == null ||
                    state.SignedIdentityKey == null || state.SignedIdentityKey.Private == null || state.SignedIdentityKey.Public == null ||
                    state.SignedPreKey == null || state.SignedPreKey.KeyPair == null ||
                    state.SignedPreKey.KeyPair.Private == null || state.SignedPreKey.KeyPair.Public == null ||
                    state.SignedPreKey.Signature == null)
                {
                    return; // incompleto: nao gravar
                }

                AuthStateDto dto = new AuthStateDto
                {
                    NoiseKeyPrivate = B64(state.NoiseKey.Private),
                    NoiseKeyPublic = B64(state.NoiseKey.Public),
                    SignedIdentityKeyPrivate = B64(state.SignedIdentityKey.Private),
                    SignedIdentityKeyPublic = B64(state.SignedIdentityKey.Public),
                    PairingEphemeralPrivate = state.PairingEphemeralKeyPair != null ? B64(state.PairingEphemeralKeyPair.Private) : null,
                    PairingEphemeralPublic = state.PairingEphemeralKeyPair != null ? B64(state.PairingEphemeralKeyPair.Public) : null,
                    SignedPreKeyId = state.SignedPreKey.KeyId,
                    SignedPreKeyPrivate = B64(state.SignedPreKey.KeyPair.Private),
                    SignedPreKeyPublic = B64(state.SignedPreKey.KeyPair.Public),
                    SignedPreKeySignature = B64(state.SignedPreKey.Signature),
                    RegistrationId = state.RegistrationId,
                    AdvSecretKey = state.AdvSecretKey,
                    PairingCode = state.PairingCode,
                    RoutingInfo = B64(state.RoutingInfo),
                    NextPreKeyId = state.NextPreKeyId,
                    MeId = state.Me != null ? state.Me.Id : null,
                    MeName = state.Me != null ? state.Me.Name : null,
                    MePhone = state.Me != null ? ResolvePhone(state.Me.Phone, state.Me.Id) : null,
                    MeLid = state.Me != null ? state.Me.Lid : null,
                    MeAvatarUrl = state.Me != null ? state.Me.AvatarUrl : null,
                    Registered = state.Registered,
                    MyAppStateKeyId = state.MyAppStateKeyId,
                    LastAccountSyncTimestamp = state.LastAccountSyncTimestamp
                };

                await _storage.WriteTextAsync(AuthFile, JsonConvert.SerializeObject(dto)).ConfigureAwait(false);

                // depois das credenciais, e nunca no caminho delas: e so uma cache
                await SaveSenderKeyMemoryAsync(state.SenderKeyMemory).ConfigureAwait(false);
            }
            finally
            {
                _saveGate.Release();
            }
        }

        public async Task<AuthState> LoadAsync()
        {
            string json;
            try
            {
                json = await _storage.ReadTextAsync(AuthFile).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // existe mas nao abre (corrompido, chave errada, adulterado)
                _credentialsPresentButUnreadable = true;
                return null;
            }

            if (string.IsNullOrEmpty(json))
            {
                _credentialsPresentButUnreadable = false;
                return null;
            }

            try
            {
                AuthStateDto dto = JsonConvert.DeserializeObject<AuthStateDto>(json);
                if (dto == null)
                {
                    _credentialsPresentButUnreadable = true;
                    return null;
                }

                AuthState state = new AuthState
                {
                    NoiseKey = new KeyPair(Convert.FromBase64String(dto.NoiseKeyPrivate), Convert.FromBase64String(dto.NoiseKeyPublic)),
                    SignedIdentityKey = new KeyPair(Convert.FromBase64String(dto.SignedIdentityKeyPrivate), Convert.FromBase64String(dto.SignedIdentityKeyPublic)),
                    PairingEphemeralKeyPair = !string.IsNullOrEmpty(dto.PairingEphemeralPrivate) && !string.IsNullOrEmpty(dto.PairingEphemeralPublic)
                        ? new KeyPair(Convert.FromBase64String(dto.PairingEphemeralPrivate), Convert.FromBase64String(dto.PairingEphemeralPublic))
                        : null,
                    SignedPreKey = new SignedPreKeyData
                    {
                        KeyId = dto.SignedPreKeyId,
                        KeyPair = new KeyPair(Convert.FromBase64String(dto.SignedPreKeyPrivate), Convert.FromBase64String(dto.SignedPreKeyPublic)),
                        Signature = Convert.FromBase64String(dto.SignedPreKeySignature)
                    },
                    RegistrationId = dto.RegistrationId,
                    AdvSecretKey = dto.AdvSecretKey,
                    PairingCode = dto.PairingCode,
                    RoutingInfo = !string.IsNullOrEmpty(dto.RoutingInfo) ? Convert.FromBase64String(dto.RoutingInfo) : null,
                    NextPreKeyId = dto.NextPreKeyId,
                    Registered = dto.Registered,
                    MyAppStateKeyId = dto.MyAppStateKeyId,
                    LastAccountSyncTimestamp = dto.LastAccountSyncTimestamp
                };

                state.SenderKeyMemory = await LoadSenderKeyMemoryAsync().ConfigureAwait(false);

                if (!string.IsNullOrEmpty(dto.MeId))
                {
                    state.Me = new UserInfo
                    {
                        Id = dto.MeId,
                        Name = dto.MeName,
                        Phone = ResolvePhone(dto.MePhone, dto.MeId),
                        Lid = dto.MeLid,
                        AvatarUrl = dto.MeAvatarUrl
                    };
                }

                _credentialsPresentButUnreadable = false;
                return state;
            }
            catch (Exception)
            {
                _credentialsPresentButUnreadable = true;
                return null;
            }
        }

        public async Task ClearAsync()
        {
            await _storage.DeleteAsync(AuthFile).ConfigureAwait(false);
            await _storage.DeleteAsync(SenderKeyMemoryFile).ConfigureAwait(false);
            await _storage.DeleteAsync(OldSenderKeyMemoryFile).ConfigureAwait(false);
            _credentialsPresentButUnreadable = false;
            _lastSenderKeyMemoryJson = null;
        }

        private async Task<Dictionary<string, List<string>>> LoadSenderKeyMemoryAsync()
        {
            try { await _storage.DeleteAsync(OldSenderKeyMemoryFile).ConfigureAwait(false); } catch (Exception) { }
            try
            {
                string json = await _storage.ReadTextAsync(SenderKeyMemoryFile).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    Dictionary<string, List<string>> stored = JsonConvert.DeserializeObject<Dictionary<string, List<string>>>(json);
                    if (stored != null)
                    {
                        _lastSenderKeyMemoryJson = json;
                        return stored;
                    }
                }
            }
            catch (Exception)
            {
                // custa um reenvio da chave do grupo, nada mais
            }
            return new Dictionary<string, List<string>>();
        }

        private async Task SaveSenderKeyMemoryAsync(Dictionary<string, List<string>> memory)
        {
            try
            {
                string json;
                if (memory == null) json = JsonConvert.SerializeObject(new Dictionary<string, List<string>>());
                else lock (memory) json = JsonConvert.SerializeObject(memory);   // the send and the events change it meanwhile
                if (string.Equals(json, _lastSenderKeyMemoryJson, StringComparison.Ordinal)) return;
                await _storage.WriteTextAsync(SenderKeyMemoryFile, json).ConfigureAwait(false);
                _lastSenderKeyMemoryJson = json;
            }
            catch (Exception)
            {
                // as credenciais ja foram guardadas; isto so poupa um reenvio
            }
        }

        private static string B64(byte[] bytes)
        {
            return bytes != null ? Convert.ToBase64String(bytes) : null;
        }

        private static string ResolvePhone(string stored, string jid)
        {
            if (!string.IsNullOrWhiteSpace(stored)) return stored.Trim();
            if (string.IsNullOrEmpty(jid)) return null;
            string user = jid;
            int at = user.IndexOf('@');
            if (at > 0) user = user.Substring(0, at);
            int colon = user.IndexOf(':');
            if (colon > 0) user = user.Substring(0, colon);
            int dot = user.IndexOf('.');
            if (dot > 0) user = user.Substring(0, dot);
            return user;
        }

        private sealed class AuthStateDto
        {
            public string NoiseKeyPrivate { get; set; }
            public string NoiseKeyPublic { get; set; }
            public string SignedIdentityKeyPrivate { get; set; }
            public string SignedIdentityKeyPublic { get; set; }
            public string PairingEphemeralPrivate { get; set; }
            public string PairingEphemeralPublic { get; set; }
            public int SignedPreKeyId { get; set; }
            public string SignedPreKeyPrivate { get; set; }
            public string SignedPreKeyPublic { get; set; }
            public string SignedPreKeySignature { get; set; }
            public int RegistrationId { get; set; }
            public string AdvSecretKey { get; set; }
            public string PairingCode { get; set; }
            public string RoutingInfo { get; set; }
            public int NextPreKeyId { get; set; }
            public string MeId { get; set; }
            public string MeName { get; set; }
            public string MePhone { get; set; }
            public string MeLid { get; set; }
            public string MeAvatarUrl { get; set; }
            public bool Registered { get; set; }
            public string MyAppStateKeyId { get; set; }
            public long LastAccountSyncTimestamp { get; set; }
        }
    }
}

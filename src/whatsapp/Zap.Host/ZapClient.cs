// Anfitriao do protocolo: liga a sessao do Unison.Socket aos modulos e guarda o que chega.
// Versao minima, escrita de raiz a partir da cola do SocketBridge do Unison (PolyForm Noncommercial; ver NOTICE.txt).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Unison.Baileys.Client;
using Unison.Baileys.Protocol;
using Unison.Socket.Abstractions;
using Unison.Socket.AppState;
using Unison.Socket.Events;
using Unison.Socket.Groups;
using Unison.Socket.Media;
using Unison.Socket.Messages;
using Unison.Socket.Messages.Content;
using Unison.Socket.Models;
using Unison.Socket.Session;
using Unison.Socket.Signal;
using Unison.Socket.Sync;
using Unison.Socket.UseCases.Auth;
using Unison.Socket.UseCases.Chats;
using Zap.Host.Adapters;
using Zap.Host.Models;
using Zap.Host.Persistence;
using Zap.Host.Storage;

namespace Zap.Host
{
    public enum ZapState
    {
        NotInitialized,
        Disconnected,
        Connecting,
        Connected,
        WaitingForCode
    }

    public sealed partial class ZapClient : IDisposable
    {
        private static readonly Task Done = Task.FromResult(true);
        private static readonly TimeSpan AuthSaveDelay = TimeSpan.FromSeconds(2);
        private static readonly int[] BackoffSeconds = { 1, 3, 6, 15, 30, 60 };

        private readonly IStorage _storage;
        private readonly Func<IWaTransport> _transportFactory;
        private readonly ISocketLog _log;
        private readonly SocketConfig _config;
        private readonly AuthStore _authStore;
        private readonly JsonKeyStore _keyStore;
        private readonly StorageLidMappingStorage _lidStorage;
        private readonly ChatStore _chats;
        private readonly SendQueue _outbox;
        private readonly SemaphoreSlim _connectGate = new SemaphoreSlim(1, 1);
        private readonly object _gate = new object();
        private readonly object _authGate = new object();

        private AuthState _auth;
        private SignalHandler _signal;
        private LidMappingStore _lid;
        private IEncryptedMediaDownloader _downloader;
        private WaEventBuffer _events;
        private AccountInfo _persistedAccount;
        private bool _authSaveScheduled;
        private string _appStateKeyId;

        private WhatsAppSession _session;
        private IWaTransport _transport;
        private MessageModule _messages;
        private MediaModule _media;
        private AppStateModule _appState;
        private GroupsModule _groups;
        private Unison.Socket.UseCases.Profile.FetchProfilePictureUrlUseCase _profilePics;
        private Unison.Socket.UseCases.Chats.PrivacySettingsUseCase _privacy;
        private IDisposable _dirtyRoute;
        private IDisposable _ackRoute;
        private IDisposable _retryRoute;

        // the server's answer to each message we send (its ack): "" when taken, else its error code
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<string>> _acks =
            new System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<string>>(StringComparer.Ordinal);
        private OfflineSyncCoordinator _offline;

        private bool _wantConnected;
        private volatile bool _replaced;   // another device took our place: nothing reconnects by itself until the person asks
        private DateTime _replacedAt = DateTime.MinValue;
        private DateTime _connectingAt = DateTime.MinValue;
        private DateTime _socketAt = DateTime.MinValue;
        private int _replacedTimes;
        private int _closes;   // how many times it was closed on purpose: a look that began before one of them opens nothing after it
        private DateTime _retryDue = DateTime.MinValue;
        private int _retry;
        private Task _looking;
        private int _attempt;
        private bool _disposed;
        private bool _wasPaired;
        private ZapState _state = ZapState.NotInitialized;
        private string _statusText = "nao iniciado";

        public ZapClient(IStorage storage, Func<IWaTransport> transportFactory, ISocketLog log = null, SocketConfig config = null)
        {
            if (storage == null) throw new ArgumentNullException("storage");
            if (transportFactory == null) throw new ArgumentNullException("transportFactory");

            _storage = storage;
            _transportFactory = transportFactory;
            _log = log ?? NullSocketLog.Instance;
            _config = config ?? new SocketConfig();
            _authStore = new AuthStore(storage);
            _keyStore = new JsonKeyStore(storage);
            _lidStorage = new StorageLidMappingStorage(storage);
            _chats = new ChatStore(storage);
            _outbox = new SendQueue(storage);
            _statuses = new StatusStore(storage);
        }

        // ---- estado visivel ----

        public ChatStore Chats { get { return _chats; } }

        /// <summary>The status updates of the last 24 hours.</summary>
        public StatusStore Statuses { get { return _statuses; } }
        private readonly StatusStore _statuses;

        public ZapState State { get { return _state; } }

        public string StatusText { get { return _statusText; } }

        // sincronizacao ao ligar: o servidor despeja o que ficou em espera e as conversas vao enchendo
        private volatile bool _syncing;
        private int _syncChats;
        private int _syncMessages;
        private long _syncTextAt;

        /// <summary>Esta a chegar o que ficou em espera desde a ultima vez (a lista ainda esta a encher).</summary>
        public bool IsSyncing { get { return _syncing; } }

        public bool IsPaired { get { return _auth != null && _auth.Registered; } }

        public string MyJid { get { return _auth != null && _auth.Me != null ? _auth.Me.Id : null; } }

        /// <summary>My linked id (LID), bare, when the account has one.</summary>
        public string MyLid { get { return _auth != null && _auth.Me != null ? PollCrypto.Bare(_auth.Me.Lid) : null; } }

        /// <summary>O WebSocket esta aberto (ja houve troca de chaves), mesmo que ainda sem conta.</summary>
        public bool IsSocketConnected
        {
            get
            {
                WhatsAppSession session = Current;
                return session != null && session.Connection.IsConnected;
            }
        }

        public SocketConfig Config { get { return _config; } }

        /// <summary>Estado ou texto mudou. Pode vir de qualquer thread.</summary>
        public event Action StatusChanged;

        /// <summary>Chegou uma mensagem nova (nao do historico). Pode vir de qualquer thread.</summary>
        public event Action<ZapMessage> MessageReceived;

        /// <summary>O emparelhamento concluiu-se ou desfez-se.</summary>
        public event Action PairedChanged;

        /// <summary>
        /// O servidor entregou um QR de emparelhamento (muda de tempos a tempos ate ser lido). O texto e o
        /// que se codifica no QR. Pode vir de qualquer thread.
        /// </summary>
        public event Action<string> QrChanged;

        /// <summary>O ultimo QR recebido, para quem se junta tarde. Nulo quando nao ha.</summary>
        public string LastQr { get; private set; }

        // ---- arranque ----

        public async Task InitializeAsync()
        {
            AuthState loaded = await _authStore.LoadAsync().ConfigureAwait(false);
            if (loaded == null && _authStore.CredentialsPresentButUnreadable)
            {
                SetState(ZapState.Disconnected, "as credenciais guardadas nao abrem; nao as apago");
                throw new InvalidOperationException("As credenciais guardadas existem mas nao abrem (chave em falta ou ficheiro alterado). Nao as apaguei.");
            }

            _auth = loaded ?? AuthState.Create();
            _wasPaired = _auth.Registered;
            _appStateKeyId = _auth.MyAppStateKeyId;

            await _keyStore.InitializeAsync().ConfigureAwait(false);
            await RestoreDurableCredentialsAsync().ConfigureAwait(false);
            await _chats.LoadAsync().ConfigureAwait(false);
            await _outbox.LoadAsync().ConfigureAwait(false);
            await _statuses.LoadAsync().ConfigureAwait(false);

            _signal = new SignalHandler(_auth, _keyStore);
            _lid = new LidMappingStore(_lidStorage, _log);
            _downloader = new HttpEncryptedMediaDownloader(_log);
            _events = new WaEventBuffer(_log);
            _events.Process(OnEventBatchAsync);

            SetState(ZapState.Disconnected, IsPaired ? "desligado" : "por emparelhar");
        }

        /// <summary>
        /// Repoe o que nunca foi para o ficheiro da conta: a identidade de dispositivo assinada, as pre-chaves e as
        /// sessoes Signal. Sem isto a conta parece ligada mas comporta-se como uma estranha.
        /// </summary>
        private async Task RestoreDurableCredentialsAsync()
        {
            try
            {
                if (_auth.Account == null)
                {
                    AccountInfo account = await _keyStore.GetAccountAsync().ConfigureAwait(false);
                    if (account != null)
                    {
                        _auth.Account = account;
                        _persistedAccount = account;
                    }
                }

                Dictionary<int, PreKeyData> preKeys = await _keyStore.GetAllPreKeysAsync().ConfigureAwait(false);
                foreach (KeyValuePair<int, PreKeyData> pair in preKeys)
                {
                    if (!_auth.PreKeys.ContainsKey(pair.Key)) _auth.PreKeys[pair.Key] = pair.Value;
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Nao consegui repor as credenciais duraveis", ex);
            }

            // as sessoes precisam do SignalHandler, que so existe depois; ver ConnectCoreAsync
        }

        // ---- ligacao ----

        public Task ConnectAsync()
        {
            _attempt = 0;   // um pedido deliberado (abrir a app, voltar a rede) nao herda a espera de falhas antigas
            _replacedTimes = 0;
            return ReopenAsync(null);
        }

        // closes: how many times it had been closed on purpose when whoever asks began to look; closed since then, it stays closed
        private Task ReopenAsync(int? closes)
        {
            EnsureInitialized();
            lock (_gate)
            {
                if (closes.HasValue && closes.Value != _closes) return Done;
                _wantConnected = true;
                _replaced = false;   // asked for on purpose
            }
            SetState(ZapState.Connecting, "a ligar");   // said now: nobody may take the old connection for a good one meanwhile
            // fora da thread da interface: assim nenhuma continuacao do protocolo herda o contexto de sincronizacao dela
            return Task.Run(() => ConnectCoreAsync());
        }

        private int CloseOnPurpose()
        {
            lock (_gate)
            {
                _wantConnected = false;
                _looking = null;   // what is under way opens nothing any more; the next one to ask starts a look of its own
                return ++_closes;
            }
        }

        // onlyIfDown: a retry, which has nothing left to do when the connection is open or its place was taken by another device
        private async Task ConnectCoreAsync(bool onlyIfDown = false)
        {
            DateTime asked = DateTime.UtcNow;
            await _connectGate.WaitAsync().ConfigureAwait(false);
            WhatsAppSession mine = null;
            try
            {
                if (_disposed) return;
                if (!_wantConnected)
                {
                    if (_state == ZapState.Connecting) SetState(ZapState.Disconnected, "desligado");
                    return;
                }
                // opened by another one while this one waited its turn: that is the connection that was asked for
                if (IsSocketConnected && (onlyIfDown || _socketAt > asked)) return;
                if (onlyIfDown && _replaced) return;

                if (_session != null) TearDownSession();

                if (_signal != null && _auth.Registered && _auth.Sessions.Count == 0)
                {
                    try { await _signal.LoadSessionsFromStoreAsync().ConfigureAwait(false); }
                    catch (Exception ex) { _log.Warn("Nao consegui carregar as sessoes Signal", ex); }
                }

                IWaTransport transport = _transportFactory();
                WhatsAppSession session = new WhatsAppSession(transport, _auth, _config, _log, events: _events);
                MessageModule messages = BuildModules(session);

                OfflineSyncCoordinator offline = new OfflineSyncCoordinator(session.Connection, session.Events, _auth, _log);
                offline.Attach();

                session.Opened += () =>
                {
                    Task.Run(() => OnOpenedAsync(session));
                    return Done;
                };

                mine = session;
                lock (_gate)
                {
                    _session = session;
                    _transport = transport;
                    _messages = messages;
                    _offline = offline;
                }

                if (!_wantConnected) { TearDownSession(); SetState(ZapState.Disconnected, "desligado"); return; }   // closed while it was being prepared

                // uma primeira ligacao nao tem atrasados para guardar
                if (_auth.Registered) offline.BeginBuffering();

                SetState(ZapState.Connecting, "a ligar");
                await session.ConnectAsync().ConfigureAwait(false);
                _socketAt = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                // se esta sessao ja foi substituida por outra, o erro e so o eco de a termos fechado: ignora-o
                bool replaced;
                lock (_gate) { replaced = mine != null && !object.ReferenceEquals(_session, mine); }
                if (replaced)
                {
                    _log.Info("ligacao substituida por outra: erro ignorado");
                    if (!_wantConnected && _state == ZapState.Connecting) SetState(ZapState.Disconnected, "desligado");   // closed on purpose just as it began
                    return;
                }

                _log.Warn("Falha a ligar", ex);
                SetState(ZapState.Disconnected, "falha a ligar: " + ex.GetBaseException().Message);
                ScheduleReconnect();
            }
            finally
            {
                _connectGate.Release();
            }
        }

        /// <summary>True when the last connection ended because this account's place was taken elsewhere.</summary>
        public bool Replaced { get { return _replaced; } }

        /// <summary>
        /// The person is using the app (or asked for something): a connection that answers a ping is left alone; otherwise a new
        /// one is opened, also after being replaced.
        /// </summary>
        public async Task ConnectIfNeededAsync()
        {
            if (!IsPaired) return;
            int closes = _closes;
            if (_state == ZapState.Connecting)
            {
                if (_wantConnected && DateTime.UtcNow - _connectingAt < StuckConnecting) return;
                await Task.Run(() => TearDownSession()).ConfigureAwait(false);   // the state says so and nothing is under way, or it hangs
            }
            if (IsSocketConnected && await ProbeAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false)) return;
            _attempt = 0;
            _replacedTimes = 0;
            await ReopenAsync(closes).ConfigureAwait(false);
        }

        /// <summary>A connection is meant to be open (it was asked for and nobody has closed it on purpose since).</summary>
        public bool WantConnected { get { return _wantConnected; } }

        private static readonly TimeSpan StuckConnecting = TimeSpan.FromSeconds(50), ReplacedWait = TimeSpan.FromMinutes(5);

        // two phones with the same account would take the place from each other for ever: each time it waits twice as long (5 min to 80)
        private TimeSpan ReplacedPause { get { return TimeSpan.FromTicks(ReplacedWait.Ticks << Math.Max(0, Math.Min(4, _replacedTimes - 1))); } }

        /// <summary>
        /// Makes sure messages can arrive, with nobody looking: unlike <see cref="EnsureConnectedAsync"/> it does not take an open
        /// socket at its word. After the phone slept or changed network a socket can look open for minutes and be dead. One that
        /// heard from the server within <paramref name="quiet"/> is left alone; otherwise it has to answer, or a new one is opened. It also
        /// ends an opening that hangs, and takes the place back, once in a while, after another device had it.
        /// </summary>
        public Task EnsureLiveAsync(TimeSpan quiet)
        {
            if (!IsPaired || _disposed) return Done;
            lock (_gate)
            {
                // several ask at the same moment (the network's return, a background run, the heartbeat): one look, awaited by all.
                // It ends when the opening has begun (the state says "connecting"), not when it is done: one that hangs is ended by the next look
                int closes = _closes;
                if (_looking == null || _looking.IsCompleted) _looking = Task.Run(() => LookAsync(quiet, closes));
                return _looking;
            }
        }

        private async Task LookAsync(TimeSpan quiet, int closes)
        {
            try
            {
                if (_replaced)
                {
                    if (DateTime.UtcNow - _replacedAt < ReplacedPause) return;
                    _log.Info("ligacao: o lugar foi tomado ha " + (int)(DateTime.UtcNow - _replacedAt).TotalMinutes + " min, a tentar outra vez");
                }
                else if (_state == ZapState.Connecting)
                {
                    if (DateTime.UtcNow - _connectingAt < StuckConnecting) return;
                    _log.Warn("ligacao: a abertura ficou presa, a recomecar");
                    await Task.Run(() => TearDownSession()).ConfigureAwait(false);   // lets go of the gate the hung one holds
                }
                else if (IsSocketConnected)
                {
                    WhatsAppSession session = Current;
                    DateTimeOffset? heard = session != null ? session.Connection.LastReceived : null;
                    if (heard.HasValue && DateTimeOffset.UtcNow - heard.Value < quiet) return;
                    if (await ProbeAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false)) return;
                    _log.Info("ligacao: parecia aberta mas nao responde, a religar");
                }
                Task opening = ReopenAsync(closes);   // it handles its own failures
            }
            catch (Exception ex) { _log.Warn("ligacao: a verificacao falhou", ex); }
        }

        /// <summary>Liga so se nao estiver ligado nem a ligar (por exemplo, quando a rede volta). Reinicia a espera das tentativas.</summary>
        public Task EnsureConnectedAsync()
        {
            if (!IsPaired || IsSocketConnected || _state == ZapState.Connecting || _replaced) return Done;
            _attempt = 0;
            return ConnectAsync();
        }

        public async Task DisconnectAsync()
        {
            CloseOnPurpose();
            await Task.Run(() => TearDownSession()).ConfigureAwait(false);
            SetState(ZapState.Disconnected, IsPaired ? "desligado" : "por emparelhar");
        }

        private void TearDownSession()
        {
            WhatsAppSession session;
            MessageModule messages;
            GroupsModule groups;
            IDisposable dirtyRoute, ackRoute, retryRoute;
            OfflineSyncCoordinator offline;
            IWaTransport transport;

            lock (_gate)
            {
                session = _session;
                messages = _messages;
                groups = _groups;
                dirtyRoute = _dirtyRoute;
                ackRoute = _ackRoute;
                retryRoute = _retryRoute;
                offline = _offline;
                transport = _transport;
                _session = null;
                _messages = null;
                _media = null;
                _appState = null;
                _groups = null;
                _dirtyRoute = null;
                _ackRoute = null;
                _retryRoute = null;
                _offline = null;
                _transport = null;
            }

            if (session != null)
            {
                try { Task.Run(() => session.CloseAsync()).Wait(TimeSpan.FromSeconds(3)); }
                catch (Exception ex) { _log.Warn("Falha a fechar a sessao", ex); }
            }

            if (offline != null) offline.Dispose();
            if (dirtyRoute != null) dirtyRoute.Dispose();
            if (ackRoute != null) ackRoute.Dispose();
            if (retryRoute != null) retryRoute.Dispose();
            if (groups != null) groups.Dispose();
            if (messages != null) messages.Dispose();
            if (session != null) session.Dispose();
            if (transport != null) transport.Dispose();
        }

        private void ScheduleReconnect()
        {
            if (!_wantConnected || _disposed) return;

            TimeSpan delay;
            int mine;
            lock (_gate)
            {
                // One failure is told twice (the socket's end and the attempt's own error), and each used to start a retry of its own:
                // they doubled at every round until, with no network, the phone was trying without a pause. One at a time, the earliest.
                delay = TimeSpan.FromSeconds(BackoffSeconds[Math.Min(_attempt, BackoffSeconds.Length - 1)]);
                DateTime now = DateTime.UtcNow, due = now + delay;
                if (_retryDue > now && _retryDue <= due) return;
                _attempt++;
                _retryDue = due;
                mine = ++_retry;
            }
            Task.Run(async () =>
            {
                await Task.Delay(delay).ConfigureAwait(false);
                lock (_gate)
                {
                    if (mine != _retry) return;   // an earlier one took its place
                    _retryDue = DateTime.MinValue;
                }
                // se entretanto ja ha uma ligacao aberta (por exemplo a espera do QR), nao a deitar abaixo para refazer outra
                if (_wantConnected && !_replaced && !_disposed && !IsSocketConnected && _state != ZapState.Connecting) await ConnectCoreAsync(true).ConfigureAwait(false);
            });
        }

        // ---- emparelhamento por QR ----

        /// <summary>
        /// Liga ao servidor para receber o QR de emparelhamento (evento <see cref="QrChanged"/>). Quem le o QR e a
        /// camara do telemovel principal; este aparelho so o mostra.
        /// </summary>
        public async Task StartQrPairingAsync()
        {
            EnsureInitialized();
            if (IsPaired) throw new InvalidOperationException("Este aparelho ja esta emparelhado.");

            LastQr = null;
            _wantConnected = true;
            if (!IsSocketConnected) await ConnectCoreAsync().ConfigureAwait(false);
        }

        // ---- emparelhamento por codigo ----

        /// <summary>
        /// Pede o codigo de 8 caracteres para escrever no WhatsApp do telemovel principal
        /// (Definicoes, Dispositivos ligados, Ligar com numero de telefone).
        /// O numero e o da conta, com indicativo e so digitos (ex.: 351912345678).
        /// </summary>
        public async Task<string> RequestPairingCodeAsync(string phoneNumber)
        {
            EnsureInitialized();
            if (IsPaired) throw new InvalidOperationException("Este aparelho ja esta emparelhado.");

            string digits = new string((phoneNumber ?? string.Empty).Where(char.IsDigit).ToArray());
            if (digits.Length < 8) throw new ArgumentException("Numero invalido: use o indicativo e so digitos, por exemplo 351912345678.");

            _wantConnected = true;
            WhatsAppSession session = Current;
            if (session == null || !session.Connection.IsConnected)
            {
                await ConnectCoreAsync().ConfigureAwait(false);
                for (int i = 0; i < 40; i++)
                {
                    session = Current;
                    if (session != null && session.Connection.IsConnected) break;
                    await Task.Delay(250).ConfigureAwait(false);
                }
            }

            if (session == null || !session.Connection.IsConnected)
                throw new InvalidOperationException("Nao consegui ligar ao servidor para pedir o codigo.");

            string code = await session.RequestPairingCodeAsync(digits).ConfigureAwait(false);
            SetState(ZapState.WaitingForCode, "a aguardar que escreva o codigo no telemovel principal");
            return code;
        }

        // ---- envio fiavel ----

        /// <summary>
        /// O servidor responde a um ping dentro do prazo: a ligacao esta mesmo viva (depois de o telemovel dormir ou mudar de rede,
        /// o socket pode parecer aberto e estar morto; uma mensagem escrita nele perde-se sem erro).
        /// </summary>
        public async Task<bool> ProbeAsync(TimeSpan timeout)
        {
            WhatsAppSession session = Current;
            if (session == null || !session.Connection.IsConnected) return false;
            try
            {
                BinaryNode ping = new BinaryNode("iq", new Dictionary<string, string>
                {
                    { "id", "zap" + Guid.NewGuid().ToString("N").Substring(0, 12) }, { "to", "s.whatsapp.net" }, { "type", "get" }, { "xmlns", "w:p" }
                }, new List<BinaryNode> { new BinaryNode("ping") });
                Task<BinaryNode> query = session.Connection.QueryAsync(ping, timeout);
                Task first = await Task.WhenAny(query, Task.Delay(timeout + TimeSpan.FromSeconds(1))).ConfigureAwait(false);
                return first == query && query.Status == TaskStatus.RanToCompletion;
            }
            catch (Exception) { return false; }
        }

        // espera ate a ligacao estar aberta e a responder; liga se for preciso, e deita abaixo uma que nao responde
        // closes: as it was when the sending began. The app was left since then: it waits for it to come back, and opens nothing itself
        private Task ReopenUnlessLeftAsync(int closes)
        {
            int now;
            lock (_gate)
            {
                if (_closes != closes && !_wantConnected) return Done;
                now = _closes;
            }
            _attempt = 0;
            _replacedTimes = 0;
            return ReopenAsync(now);
        }

        private async Task<bool> WaitLiveAsync(TimeSpan max, int closes, CancellationToken stop)
        {
            DateTime until = DateTime.UtcNow + max;
            bool forced = false;
            while (DateTime.UtcNow < until && !_disposed)
            {
                if (_state == ZapState.Connected && IsSocketConnected)
                {
                    if (await ProbeAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false)) return true;
                    if (!forced)
                    {
                        forced = true;
                        _log.Info("envio: a ligacao nao responde, a religar");
                        Task again = ReopenUnlessLeftAsync(closes);
                    }
                }
                else if (_state != ZapState.Connecting && IsPaired && (_replaced || !IsSocketConnected)) { Task ensure = ReopenUnlessLeftAsync(closes); }
                await Task.Delay(500, stop).ConfigureAwait(false);
            }
            return false;
        }

        /// <summary>
        /// A new sender key for a group, handed to every member with the next message. Only when there is a reason - the
        /// server refused a message, or someone left - as WhatsApp does: a new key on every run would make the first message
        /// to a big group seal a copy for hundreds of devices.
        /// </summary>
        private void RenewGroupKey(string groupJid, string reason)
        {
            if (string.IsNullOrEmpty(groupJid) || !groupJid.EndsWith("@g.us", StringComparison.Ordinal)) return;
            try
            {
                int renewed = _signal != null && _auth != null && _auth.Me != null ? _signal.RenewOwnSenderKey(groupJid, _auth.Me.Lid, _auth.Me.Id) : 0;
                MessageModule messages;
                lock (_gate) messages = _messages;
                if (messages != null) messages.Relay.ForgetSenderKeyMemory(groupJid);
                _log.Info("grupo: chave de envio nova (" + reason + (renewed == 0 ? "; ainda nao havia chave" : string.Empty) + ")");
            }
            catch (Exception ex) { _log.Warn("grupo: nao renovei a chave", ex); }
        }

        /// <summary>
        /// Envia com um id fixo, depois de confirmar que a ligacao responde, e confirma de novo a seguir. Se a ligacao cair ou nao
        /// responder, religa e volta a enviar com o MESMO id: o WhatsApp descarta o repetido, por isso nunca chega duas vezes.
        /// So devolve quando o servidor respondeu depois do envio; senao lanca "nao enviada".
        /// </summary>
        private async Task<MessageEnvelope> SendReliablyAsync(string jid, OutgoingContent content, string messageId = null, CancellationToken stop = default(CancellationToken), Func<bool> wanted = null)
        {
            string id = messageId ?? MessageContent.GenerateMessageId(MyJid ?? string.Empty);
            Exception last = null;
            int refusals = 0, noDevice = 0, closes = _closes;
            bool flying = false, unsure = false;   // a try with no answer may have reached the server
            bool away = false;   // one left the phone whole and was never answered
            try
            {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                stop.ThrowIfCancellationRequested();   // the caller's time is up: nothing goes on behind its back
                if (flying) { unsure = true; flying = false; }
                if (!await WaitLiveAsync(TimeSpan.FromSeconds(attempt == 0 ? 25 : 35), closes, stop).ConfigureAwait(false))
                {
                    last = new InvalidOperationException("sem ligacao ao WhatsApp");
                    continue;
                }
                if (wanted != null && !wanted()) throw new OperationCanceledException();   // discarded meanwhile
                try
                {
                    // A group message is readable only with our sender key. A try that may not have reached the server still marks
                    // every device as holding it, so on a resend the same key goes to all again (not a new one: nothing says it leaked).
                    if (attempt > 0 && jid != null && jid.EndsWith("@g.us", StringComparison.Ordinal))
                    {
                        RequireMessages().Relay.ForgetSenderKeyMemory(jid);
                        _log.Info("grupo: chave de envio distribuida de novo (reenvio)");
                    }
                    TaskCompletionSource<string> ack = new TaskCompletionSource<string>();
                    _acks[id] = ack;
                    flying = true;
                    MessageEnvelope sent = await RequireMessages().Send.ExecuteAsync(jid, content, id).ConfigureAwait(false);
                    // the server's own answer to this message: taken, or refused with a code (then it reached no one)
                    bool said = await Task.WhenAny(ack.Task, Task.Delay(TimeSpan.FromSeconds(10), stop)).ConfigureAwait(false) == ack.Task, live = false;
                    if (!said)
                    {
                        stop.ThrowIfCancellationRequested();
                        // no answer in time: it counts only if the connection still answers right after, and no refusal came meanwhile
                        live = await ProbeAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
                        said = await Task.WhenAny(ack.Task, Task.Delay(500)).ConfigureAwait(false) == ack.Task;
                    }
                    if (said)
                    {
                        string refused = ack.Task.Result;
                        if (refused.Length == 0) return sent;
                        flying = false;
                        last = new InvalidOperationException(refused == "463"
                            ? "o WhatsApp não te deixa agora escrever primeiro a esta pessoa (erro 463). Se ela te escrever, já deve dar."
                            : "o WhatsApp recusou a mensagem (erro " + refused + ")");
                        if (++refusals >= 2) break;
                        // a stale member list or key is the usual cause: both renewed before the one resend
                        if (jid.EndsWith("@g.us", StringComparison.Ordinal))
                        {
                            try { RequireMessages().GroupMetadata.Invalidate(jid); } catch (Exception) { }
                            RenewGroupKey(jid, "o servidor recusou");
                        }
                        else try { RequireMessages().Devices.InvalidateUser(jid); } catch (Exception) { }   // their list of devices is asked for again
                        await Task.Delay(1000).ConfigureAwait(false);
                        continue;
                    }
                    if (live) return sent;
                    away = true;
                    _log.Info("envio: sem resposta depois de enviar " + id + ", a religar e reenviar");
                    Task again = ReopenUnlessLeftAsync(closes);
                }
                catch (Unison.Socket.UseCases.Messages.RelayMessageUseCase.NobodyToReceiveException) { throw new InvalidOperationException("Não consegui preparar o estado para ninguém; tenta outra vez."); }
                catch (Unison.Socket.UseCases.Messages.RelayMessageUseCase.NoDeviceException ex)
                {
                    flying = false;
                    last = ex;
                    _log.Warn("envio: o WhatsApp nao deu nenhum aparelho desta pessoa");
                    if (++noDevice >= 2) throw new SendRefusedException("O WhatsApp não encontra nenhum aparelho desta pessoa. Vê se o número ainda tem WhatsApp.");
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }   // an upload that took too long comes as one too: that is a failed try
                catch (Exception ex)
                {
                    last = ex;
                    _log.Warn("envio: tentativa " + (attempt + 1) + " falhou", ex);
                }
                await Task.Delay(1000 * (attempt + 1)).ConfigureAwait(false);
            }
            }
            finally { TaskCompletionSource<string> gone; _acks.TryRemove(id, out gone); }
            if (refusals >= 2 && unsure) lock (_doubts) _doubts.Add(id);
            if (refusals >= 2) throw new SendRefusedException("Nao enviada: " + last.Message);
            if (away) throw new MaybeSentException();
            throw new InvalidOperationException("Nao enviada: " + (last != null ? last.GetBaseException().Message : "a ligacao nao respondeu"));
        }

        // ---- envio ----

        /// <summary>It left the phone and WhatsApp never said whether it took it.</summary>
        public sealed class MaybeSentException : InvalidOperationException { public MaybeSentException() : base("O WhatsApp não confirmou; pode ter sido enviado. Vê noutro aparelho antes de repetires.") { } }

        private const string BlockedWords = "Esta pessoa está bloqueada: desbloqueia-a para lhe escreveres.";

        /// <summary>WhatsApp answered no: trying again by itself would only be refused again.</summary>
        public sealed class SendRefusedException : Exception { public SendRefusedException(string message) : base(message) { } }

        /// <summary>It did not go now, is kept on the phone and goes by itself when the connection is back.</summary>
        public sealed class SendLaterException : Exception { public SendLaterException(Exception why) : base(why.GetBaseException().Message, why) { } }

        public Task<ZapMessage> SendTextAsync(string jid, string text)
        {
            return SendTextAsync(jid, text, null);
        }

        /// <summary>Envia texto; com <paramref name="replyTo"/> vai como resposta a essa mensagem (citacao).</summary>
        public Task<ZapMessage> SendTextAsync(string jid, string text, ZapMessage replyTo)
        {
            if (string.IsNullOrWhiteSpace(text)) return Task.FromResult<ZapMessage>(null);
            return SendEntryAsync(Queue(jid, text, replyTo, false, true));
        }

        /// <summary>
        /// Writes the message down before anything is tried (it survives leaving the conversation and closing the app) and
        /// gives it the id it will always have.
        /// </summary>
        public OutboxEntry Queue(string jid, string text, ZapMessage replyTo, bool auto = false, bool typed = false, List<string> mentions = null)
        {
            OutboxEntry entry = new OutboxEntry
            {
                Id = MessageContent.GenerateMessageId(MyJid ?? string.Empty), ChatJid = jid, Text = text,
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Auto = auto, Typed = typed,
                Mentions = mentions != null && mentions.Count > 0 ? mentions : null
            };
            if (replyTo != null && !string.IsNullOrEmpty(replyTo.Id))
            {
                entry.QuotedId = replyTo.Id;
                entry.QuotedSender = replyTo.FromMe ? MyJid : (replyTo.SenderJid ?? replyTo.ChatJid);
                entry.QuotedText = string.IsNullOrEmpty(replyTo.Text) ? "mensagem" : replyTo.Text;
                entry.QuotedFromMe = replyTo.FromMe;
            }
            Task kept = _outbox.AddAsync(entry);
            return entry;
        }

        /// <summary>True when WhatsApp refused that answer: it waits for a touch. One no longer in the queue has gone, and was not refused.</summary>
        public bool Refused(string id) { OutboxEntry e = _outbox.Find(id); return e != null && e.Failed && !e.Auto && !e.Typed; }

        private readonly HashSet<string> _doubts = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Refused in the end, but an earlier try had no answer: it may be there.</summary>
        public bool InDoubt(string id) { lock (_doubts) return _doubts.Contains(id); }

        /// <summary>Texts of this conversation not yet taken by WhatsApp.</summary>
        public List<OutboxEntry> Unsent(string jid) { return _outbox.For(jid); }

        public string Draft(string jid) { return _outbox.Draft(jid); }

        public Task SetDraftAsync(string jid, string text) { return _outbox.SetDraftAsync(jid, text); }

        public Task DiscardAsync(string id) { return _outbox.RemoveAsync(id); }

        /// <summary>The caller gave up waiting: kept as failed, so it shows with "tap to send again" next time.</summary>
        public Task SendQueueFailedAsync(string id) { return _outbox.MarkAsync(id, true); }

        /// <summary>Tries a waiting message again, with the same id. Null when it is no longer waiting or already on its way.</summary>
        public async Task<ZapMessage> RetryAsync(string id)
        {
            await _outbox.AgainAsync(id, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ConfigureAwait(false);
            OutboxEntry entry = _outbox.Find(id);
            return entry == null ? null : await SendEntryAsync(entry).ConfigureAwait(false);
        }

        /// <summary>A reply that had failed got through later, by itself (its conversation).</summary>
        public event Action<string> LateReplySent;

        /// <summary>
        /// True while the app is in front of the person. Photos and films wait for it: a background run has seconds and little memory.
        /// </summary>
        public static Func<bool> InFront;

        private int _lateWaiting;

        // The connection may be up and only one try have failed: then no reopening would send it. One wait at a time.
        private void LateAgain()
        {
            if (Interlocked.Exchange(ref _lateWaiting, 1) == 1) return;
            Task later = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
                Interlocked.Exchange(ref _lateWaiting, 0);
                if (!_disposed && IsSocketConnected) await SendLateRepliesAsync().ConfigureAwait(false);
            });
        }

        private const long LateReplySeconds = 2 * 60 * 60;   // an answer older than this may no longer make sense: it waits for a touch

        /// <summary>
        /// Sends the replies given in an alert that did not get through. Called when the connection opens and by the background
        /// runs. The ids are kept, so one that had arrived after all is not shown twice. One that fails again stays waiting.
        /// </summary>
        public async Task SendLateRepliesAsync(CancellationToken stop = default(CancellationToken))
        {
            foreach (OutboxEntry entry in _outbox.Due(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), LateReplySeconds))
            {
                if (stop.IsCancellationRequested) return;
                if (entry.MediaType != null && (stop.CanBeCanceled || InFront == null || !InFront())) continue;
                try
                {
                    if (await SendEntryAsync(entry, stop).ConfigureAwait(false) == null) continue;   // already on its way
                    _log.Info("resposta em atraso enviada");
                    Action<string> told = LateReplySent;
                    if (told != null) told(entry.ChatJid);
                }
                catch (SendRefusedException ex) { _log.Warn("resposta em atraso: recusada", ex); }   // the others may still go
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    _log.Warn("resposta em atraso: ainda nao foi", ex);
                    LateAgain();
                    if (!IsSocketConnected) return;   // with a connection, what is wrong is with this one only
                }
            }
        }

        private readonly Dictionary<string, TaskCompletionSource<ZapMessage>> _sending = new Dictionary<string, TaskCompletionSource<ZapMessage>>(StringComparer.Ordinal);

        /// <summary>True while that message is being sent right now.</summary>
        public bool IsSending(string id) { lock (_sending) return _sending.ContainsKey(id); }

        /// <summary>
        /// Sends what is written in the queue. Asked twice at once (the opening of the connection and the run that wrote it, say), it
        /// is sent once and both hear how it ended: before, the second was told nothing and closed the connection under the first.
        /// </summary>
        public async Task<ZapMessage> SendEntryAsync(OutboxEntry entry, CancellationToken stop = default(CancellationToken), byte[] data = null, Task kept = null)
        {
            TaskCompletionSource<ZapMessage> flying, own = null;
            lock (_sending)
            {
                if (!_sending.TryGetValue(entry.Id, out flying)) _sending[entry.Id] = own = new TaskCompletionSource<ZapMessage>();
            }
            if (own == null)
            {
                await Task.WhenAny(flying.Task, Task.Delay(-1, stop)).ConfigureAwait(false);
                if (!flying.Task.IsCompleted) throw new OperationCanceledException();
                return await flying.Task.ConfigureAwait(false);
            }
            ZapMessage done = null;
            Exception failed = null;
            try { done = await SendEntryNowAsync(entry, stop, data, kept).ConfigureAwait(false); }
            catch (Exception ex) { failed = ex; }
            lock (_sending) _sending.Remove(entry.Id);
            // told on another thread: whoever waits must not go on inside this one
            Task tell = Task.Run(() => { if (failed == null) own.TrySetResult(done); else own.TrySetException(failed); });
            if (failed == null) return done;
            Task seen = own.Task.ContinueWith(t => t.Exception);   // nobody may be waiting: the fault is this caller's to hear
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
            return null;
        }

        private async Task<ZapMessage> SendEntryNowAsync(OutboxEntry entry, CancellationToken stop, byte[] data, Task kept)
        {
            // the connection is waited for in SendReliablyAsync: no failure here only because it is still opening
            try
            {
                if (!await _outbox.BeginAsync(entry.Id).ConfigureAwait(false)) return null;   // discarded while it waited its turn
                if (IsBlocked(entry.ChatJid)) throw new SendRefusedException(BlockedWords);   // blocked after it was written: it does not go behind the person's back
                OutgoingContent content = entry.MediaType == null ? TextOf(entry) : await MediaOfAsync(entry, data).ConfigureAwait(false);
                data = null;   // held by the content only
                int life = await TimerAsync(entry.ChatJid).ConfigureAwait(false);   // the conversation's own rule goes with every message
                content.EphemeralExpiration = life;

                MessageEnvelope sent = await SendReliablyAsync(entry.ChatJid, content, entry.Id, stop, () => _outbox.Find(entry.Id) != null).ConfigureAwait(false);
                ZapMessage message = new ZapMessage
                {
                    Id = sent.Key.Id,
                    ChatJid = entry.ChatJid,
                    FromMe = true,
                    SenderJid = MyJid,
                    Text = entry.MediaType == null ? entry.Text : (sent.Message != null ? MessageText.Describe(sent.Message) : null) ?? entry.Text,
                    Media = entry.MediaType == null ? null : MediaIn(entry, sent),
                    Timestamp = sent.MessageTimestamp > 0 ? sent.MessageTimestamp : DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    Status = "enviada",
                    QuotedId = entry.QuotedId,
                    QuotedSender = entry.QuotedSender,
                    QuotedText = entry.QuotedText
                };
                if (life > 0) message.Expires = message.Timestamp + life;
                _chats.AddMessage(message, false);
                if (kept != null) try { await kept.ConfigureAwait(false); } catch (Exception) { }   // or its last pieces would be written after they were deleted
                await _outbox.RemoveAsync(entry.Id).ConfigureAwait(false);
                return message;
            }
            catch (SendRefusedException ex)
            {
                _log.Warn("Recusada", ex);
                await _outbox.StopAsync(entry.Id).ConfigureAwait(false);
                throw;
            }
            catch (Exception ex)
            {
                _log.Warn("Falha a enviar", ex);
                if (_outbox.Find(entry.Id) == null) return null;   // discarded: nothing to say
                await _outbox.MarkAsync(entry.Id, true).ConfigureAwait(false);
                if (stop.IsCancellationRequested || !_outbox.Safe || !_outbox.WillGo(entry.Id, DateTimeOffset.UtcNow.ToUnixTimeSeconds())) throw;
                LateAgain();
                throw new SendLaterException(ex);
            }
        }

        private static TextContent TextOf(OutboxEntry entry)
        {
            TextContent content = new TextContent(entry.Text);
            if (entry.Mentions != null) foreach (string who in entry.Mentions) content.Mentions.Add(who);
            if (!string.IsNullOrEmpty(entry.QuotedId))
            {
                content.Quoted = new Unison.Socket.Messages.Content.QuotedMessage
                {
                    Key = new MessageEnvelopeKey { Id = entry.QuotedId, RemoteJid = entry.ChatJid, FromMe = entry.QuotedFromMe, Participant = entry.QuotedSender },
                    Participant = entry.QuotedSender,
                    Message = new global::Proto.Message { Conversation = entry.QuotedText }
                };
            }
            return content;
        }

        private async Task<MediaContent> MediaOfAsync(OutboxEntry entry, byte[] data)
        {
            if (data == null) data = await _outbox.BytesAsync(entry).ConfigureAwait(false);
            if (data == null) throw new SendRefusedException("o ficheiro ja nao esta guardado: escolhe-o outra vez");
            return new MediaContent(data, entry.MediaType)
            {
                Mimetype = entry.Mime, FileName = entry.FileName, Caption = entry.Caption, Width = entry.Width, Height = entry.Height, Seconds = entry.Seconds,
                Thumbnail = entry.Thumb == null ? null : Convert.FromBase64String(entry.Thumb)
            };
        }

        private static ZapMedia MediaIn(OutboxEntry entry, MessageEnvelope sent)
        {
            ZapMedia media = sent.Message != null ? MessageText.ExtractMedia(sent.Message) : null;
            if (media == null) media = new ZapMedia { Kind = entry.MediaType == Unison.Socket.Media.MediaType.Ptt ? "audio" : entry.MediaType, MimeType = entry.Mime, FileName = entry.FileName, Caption = entry.Caption };
            if (entry.Thumb != null && entry.MediaType == Unison.Socket.Media.MediaType.Image) media.Thumb = entry.Thumb;
            return media;
        }

        /// <summary>
        /// Envia uma foto JPEG (ja reduzida) com a miniatura. A cifra e o envio para os servidores de media fazem-se na
        /// biblioteca de protocolo; aqui so se entrega o ficheiro e se regista a mensagem na conversa.
        /// </summary>
        public Task<ZapMessage> SendPhotoAsync(string jid, byte[] jpeg, byte[] thumbnail, int width, int height, string caption)
        {
            return SendMediaAsync(jid, jpeg, Unison.Socket.Media.MediaType.Image, "image/jpeg", null, caption, thumbnail, width, height, 0);
        }

        /// <summary>
        /// A photo, film, file or voice note. It is in the queue from the first moment, as a text is, with its bytes kept on the phone:
        /// with no network, or with the app closed meanwhile, it goes later by itself, always with the same id.
        /// </summary>
        private async Task<ZapMessage> SendMediaAsync(string jid, byte[] data, string type, string mime, string fileName, string caption, byte[] thumbnail, int width, int height, int seconds)
        {
            if (data == null || data.Length == 0) return null;
            string words = string.IsNullOrWhiteSpace(caption) || type == Unison.Socket.Media.MediaType.Audio || type == Unison.Socket.Media.MediaType.Ptt ? null : caption.Trim();
            string label = type == Unison.Socket.Media.MediaType.Sticker ? "[sticker]" : type == Unison.Socket.Media.MediaType.Image ? "[foto]" : type == Unison.Socket.Media.MediaType.Video ? "[vídeo]" : type == Unison.Socket.Media.MediaType.Ptt || type == Unison.Socket.Media.MediaType.Audio ? "[áudio]" : "[ficheiro] " + fileName;
            OutboxEntry entry = new OutboxEntry
            {
                Id = MessageContent.GenerateMessageId(MyJid ?? string.Empty), ChatJid = jid, Text = words == null ? label : label + " " + words,
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Typed = true,
                MediaType = type, Mime = mime, FileName = fileName, Caption = words, Width = width, Height = height, Seconds = seconds, Pieces = SendQueue.PiecesOf(data),
                Thumb = thumbnail != null && thumbnail.Length > 0 ? Convert.ToBase64String(thumbnail) : null
            };
            await _outbox.AddAsync(entry).ConfigureAwait(false);
            Task kept = Task.Run(() => _outbox.KeepBytesAsync(entry.Id, data));   // beside the sending, not before it
            Exception failed;
            try { return await SendEntryAsync(entry, default(CancellationToken), data, kept).ConfigureAwait(false); }
            catch (Exception ex) { failed = ex; }
            try { await kept.ConfigureAwait(false); }
            catch (Exception ex)
            {
                // not sent and not kept (a full phone): it cannot go later, and must not be said that it will
                _log.Warn("fila: o ficheiro nao ficou guardado", ex);
                await _outbox.RemoveAsync(entry.Id).ConfigureAwait(false);
                throw new InvalidOperationException("sem ligação, e não coube no telemóvel para sair mais tarde");
            }
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
            return null;
        }

        /// <summary>Descarrega e decifra o anexo de uma mensagem (so quando a pessoa toca nele).</summary>
        public async Task<byte[]> DownloadMediaAsync(ZapMedia media)
        {
            if (media == null || !media.CanDownload) throw new InvalidOperationException("Esta mensagem nao tem anexo para descarregar.");
            IEncryptedMediaDownloader downloader = _downloader;
            if (downloader == null) throw new InvalidOperationException("A ligacao ainda nao esta pronta.");

            return await Task.Run(() => downloader.DownloadAsync(new EncryptedMediaRequest
            {
                DirectPath = media.DirectPath,
                Url = media.Url,
                MediaKey = Convert.FromBase64String(media.MediaKey),
                MediaType = media.MediaType,
                ExpectedLength = media.Length
            })).ConfigureAwait(false);
        }

        /// <summary>The server answered, and the answer was no (not a lack of connection).</summary>
        public sealed class PhotoRefusedException : Exception { public PhotoRefusedException(string message) : base(message) { } }

        /// <summary>
        /// A foto de perfil (miniatura JPEG) de uma pessoa ou grupo. Devolve null quando nao tem foto ou nao a mostra a ti;
        /// lanca quando nao ha ligacao ou o servidor recusou por outro motivo.
        /// <paramref name="large"/>: the whole picture (about 640 px) instead of the 96 px thumbnail.
        /// </summary>
        public async Task<byte[]> FetchProfilePhotoAsync(string jid, bool large = false)
        {
            Unison.Socket.UseCases.Profile.FetchProfilePictureUrlUseCase fetch = _profilePics;
            if (fetch == null || !IsSocketConnected) throw new InvalidOperationException("Sem ligacao ao WhatsApp.");

            Unison.Socket.UseCases.Profile.ProfilePictureResult result = await fetch.ExecuteAsync(jid, large ? "image" : "preview").ConfigureAwait(false);
            if (result == null || result.IsNotFound) return null;
            if (!result.HasUrl) throw new PhotoRefusedException("O servidor recusou a foto" + (string.IsNullOrEmpty(result.FailureReason) ? string.Empty : " (" + result.FailureReason + ")") + ".");

            using (System.Net.Http.HttpClient http = new System.Net.Http.HttpClient())
            {
                http.Timeout = TimeSpan.FromSeconds(20);
                return await http.GetByteArrayAsync(result.Url).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Abriu a conversa: limpa os nao lidos aqui e avisa o WhatsApp de que as mensagens foram lidas (o telemovel principal
        /// tambem limpa o contador). Se a tua definicao de privacidade esconde os recibos de leitura, o remetente nao ve o visto azul.
        /// </summary>
        public void MarkChatRead(string jid)
        {
            MessageModule messages = _messages;
            if (messages == null || !IsSocketConnected)
            {
                _chats.MarkRead(jid);
                return;
            }

            List<ZapMessage> toAck = _chats.TakeUnreadIncoming(jid);
            ZapChat before = _chats.GetChat(jid);
            bool hadUnread = toAck.Count > 0 || (before != null && before.Unread > 0);
            IList<ZapMessage> history = _chats.GetMessages(jid);
            ZapMessage newest = history == null ? null : history.OrderByDescending(m => m.Timestamp).FirstOrDefault();
            _chats.MarkRead(jid);
            if (!hadUnread) return;

            Task.Run(async delegate
            {
                try
                {
                    if (toAck.Count == 0) throw new InvalidOperationException("sem recibos");
                    List<Unison.Socket.UseCases.Messages.ReceiptTarget> targets = toAck.Select(m => new Unison.Socket.UseCases.Messages.ReceiptTarget
                    {
                        RemoteJid = m.ChatJid,
                        Id = m.Id,
                        FromMe = false,
                        Participant = m.ChatJid != null && m.ChatJid.EndsWith("@g.us", StringComparison.Ordinal) ? m.SenderJid : null
                    }).ToList();
                    await messages.Receipts.MarkReadAsync(targets).ConfigureAwait(false);
                }
                catch (InvalidOperationException) { }
                catch (Exception ex)
                {
                    _log.Warn("Falha a enviar os recibos de leitura", ex);
                }

                // os recibos dizem ao remetente que se leu; quem limpa o contador no telemovel principal e a marca de leitura da conversa,
                // guardada no estado da conta (e o que o WhatsApp Web faz ao abrir uma conversa)
                try
                {
                    AppStateModule appState;
                    lock (_gate) { appState = _appState; }
                    if (appState != null && newest != null)
                    {
                        bool group = jid.EndsWith("@g.us", StringComparison.Ordinal);
                        List<RangeMessage> range = new List<RangeMessage>
                        {
                            new RangeMessage { Id = newest.Id, FromMe = newest.FromMe, Participant = group && !newest.FromMe ? newest.SenderJid : null, Timestamp = newest.Timestamp }
                        };
                        await appState.Patch.ExecuteAsync(AppStatePatchFactory.MarkRead(jid, true, range)).ConfigureAwait(false);
                        _log.Info("lido no telemovel principal: " + jid);
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn("Falha a marcar a conversa como lida no telemovel principal", ex);
                }
            });
        }

        private bool? _readReceiptsPublic;

        // le (uma vez por sessao) a definicao de privacidade do WhatsApp; na duvida, nao revela que se leu
        private async Task<bool> ReadReceiptsPublicAsync()
        {
            if (_readReceiptsPublic.HasValue) return _readReceiptsPublic.Value;
            try
            {
                Unison.Socket.UseCases.Chats.PrivacySettingsUseCase privacy = _privacy;
                if (privacy == null) return false;
                Dictionary<string, string> settings = await privacy.FetchAsync().ConfigureAwait(false);
                string value;
                bool open = !(settings.TryGetValue("readreceipts", out value) && value == "none");
                _readReceiptsPublic = open;
                return open;
            }
            catch (Exception ex)
            {
                _log.Warn("Nao consegui ler a privacidade dos recibos de leitura", ex);
                return false;
            }
        }

        // ---- fim de sessao ----

        /// <summary>Desliga este aparelho da conta (no servidor) e apaga o que guardou localmente.</summary>
        public async Task UnlinkAsync()
        {
            _wantConnected = false;
            WhatsAppSession session = Current;
            if (session != null)
            {
                try { await session.LogoutAsync().ConfigureAwait(false); }
                catch (Exception ex) { _log.Warn("O aviso de logout falhou", ex); }
            }

            await WipeLocalAsync().ConfigureAwait(false);
        }

        /// <summary>Apaga tudo o que este aparelho guardou da conta (credenciais, chaves, conversas) e volta a "por emparelhar".</summary>
        private async Task WipeLocalAsync()
        {
            CloseOnPurpose();
            await Task.Run(() => TearDownSession()).ConfigureAwait(false);
            await _keyStore.ClearAllAsync().ConfigureAwait(false);
            await _authStore.ClearAsync().ConfigureAwait(false);
            await _chats.ClearAsync().ConfigureAwait(false);
            await _outbox.ClearAsync().ConfigureAwait(false);
            await _statuses.ClearAsync().ConfigureAwait(false);
            _blocked = null;
            _auth = AuthState.Create();
            _signal = new SignalHandler(_auth, _keyStore);
            _persistedAccount = null;
            _replaced = false;   // of the account that is gone: a new pairing starts clean
            _replacedTimes = 0;
            NotifyPairedIfChanged();
            SetState(ZapState.Disconnected, "por emparelhar");
        }

        /// <summary>Grava ja tudo o que estiver pendente (chamar ao suspender a aplicacao).</summary>
        public async Task FlushAsync()
        {
            if (_auth != null && !(_authStore.CredentialsPresentButUnreadable && !_auth.Registered))
            {
                await _authStore.SaveAsync(_auth).ConfigureAwait(false);
            }
            await _keyStore.FlushAsync().ConfigureAwait(false);
            await _lidStorage.FlushAsync().ConfigureAwait(false);
            await _chats.FlushAsync().ConfigureAwait(false);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _wantConnected = false;
            TearDownSession();
            if (_events != null) _events.Destroy();
        }

        // ---- montagem dos modulos ----

        private MessageModule BuildModules(WhatsAppSession session)
        {
            SignalRepositoryAdapter repository = new SignalRepositoryAdapter(_signal, _lid);
            AuthStatePreKeyProvider preKeys = new AuthStatePreKeyProvider(_auth, _keyStore, ScheduleAuthSave);

            MediaModule media = new MediaModule(session, () => _auth.Me != null ? _auth.Me.Id : null, _downloader);

            MessageModule module = new MessageModule(
                session,
                _auth,
                repository,
                preKeys,
                media.Downloader,
                _lid,
                new NullMessageLookup());

            // some people take messages only with the token WhatsApp gave us for them: without it the server refuses, for them alone
            module.Relay.GetTrustedContactToken = TokenBytesAsync;

            module.Attach();
            media.Attach(module);

            if (module.History != null)
            {
                // so o historico recente: o completo custaria demasiada memoria ao telemovel
                module.History.ShouldProcess = notification =>
                    notification.SyncType != global::Proto.Message.Types.HistorySyncType.Full || _config.SyncFullHistory;
            }

            module.Notifications.UploadPreKeys = () => UploadPreKeysAsync(session);

            AppStateModule appState = new AppStateModule(
                session,
                new KeyStoreAppStateStore(_keyStore),
                new KeyStoreAppStateKeyStore(_keyStore),
                module.Peer,
                CurrentAppStateKeyId,
                media.Downloader);

            appState.PrimaryKeyIdChanged = RememberAppStateKeyId;
            appState.Actions.PushNameChanged = name => { SetMyName(name); return Done; };
            appState.Attach(module);

            GroupsModule groups = new GroupsModule(session, module.GroupMetadata);
            _profilePics = new Unison.Socket.UseCases.Profile.FetchProfilePictureUrlUseCase(session.Connection);
            _privacy = new Unison.Socket.UseCases.Chats.PrivacySettingsUseCase(session.Connection);
            _blocklist = new Unison.Socket.UseCases.Chats.BlocklistUseCase(session.Connection);
            _readReceiptsPublic = null;
            module.Receipts.AreReadReceiptsPublic = ReadReceiptsPublicAsync;
            _presence = new Unison.Socket.UseCases.Chats.SendPresenceUseCase(session.Connection, () => _auth.Me != null ? _auth.Me.Id : null, () => _auth.Me != null ? _auth.Me.Lid : null, () => _auth.Me != null ? _auth.Me.Name : null);
            IDisposable dirtyRoute = session.Connection.Dispatcher.Register("ib,,dirty", OnDirtyNodeAsync);
            IDisposable ackRoute = session.Connection.Dispatcher.Register("ack", OnAckAsync);
            IDisposable retryRoute = session.Connection.Dispatcher.Register("receipt,type:retry", OnRetryReceiptAsync);

            lock (_gate)
            {
                _media = media;
                _appState = appState;
                _groups = groups;
                _dirtyRoute = dirtyRoute;
                _ackRoute = ackRoute;
                _retryRoute = retryRoute;
            }

            return module;
        }

        private async Task OnOpenedAsync(WhatsAppSession session)
        {
            try
            {
                await UploadPreKeysAsync(session).ConfigureAwait(false);
                await new SendPassiveIqUseCase(session.Connection).ExecuteAsync(true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Error("A preparacao depois do login falhou", ex);
            }

            Task looking = WatchAgainAsync();   // the conversation that is open goes on being told who is there
            Task swept = Task.Run(() => { try { _chats.Sweep(); } catch (Exception ex) { _log.Warn("temporarias: nao limpei", ex); } });

            Task blocked = ReadBlockedAsync();

            Task late = SendLateRepliesAsync();   // what was answered in an alert and did not get through

            await EnsureAppStateKeyIdAsync().ConfigureAwait(false);

            AppStateModule appState;
            lock (_gate) { appState = _appState; }
            if (appState != null)
            {
                try { await appState.SyncAllAsync().ConfigureAwait(false); }
                catch (Exception ex) { _log.Warn("A sincronizacao do estado da aplicacao falhou", ex); }
            }
        }

        private async Task UploadPreKeysAsync(WhatsAppSession session)
        {
            UploadPreKeysUseCase upload = new UploadPreKeysUseCase(
                session.Connection, _auth, new AuthStatePreKeyProvider(_auth, _keyStore), _log);

            int uploaded = await new UploadPreKeysIfRequiredUseCase(session.Connection, upload, _config, _log)
                .ExecuteAsync().ConfigureAwait(false);

            if (uploaded > 0) ScheduleAuthSave();
        }

        /// <summary>
        /// The server answers every message stanza with an ack; an "error" in it means the message was refused and reached
        /// no one, although it left this phone. Written to the log (the reason a "sent" message never arrives) and handed
        /// to the send waiting for it.
        /// </summary>
        private Task OnAckAsync(BinaryNode node)
        {
            if (node == null || node.GetAttribute("class") != "message") return Done;
            string id = node.GetAttribute("id");
            string error = node.GetAttribute("error");
            bool group = (node.GetAttribute("from") ?? string.Empty).EndsWith("@g.us", StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(error))
            {
                string attrs = node.Attrs == null ? string.Empty
                    : string.Join(" ", node.Attrs.Where(a => a.Key != "from" && a.Key != "participant" && a.Key != "id").Select(a => a.Key + "=" + a.Value));
                _log.Warn("o servidor recusou a mensagem " + id + (group ? " (grupo)" : string.Empty) + ": " + attrs);
            }
            else if (group) _log.Info("o servidor aceitou a mensagem " + id + " (grupo)");

            TaskCompletionSource<string> waiting;
            if (!string.IsNullOrEmpty(id) && _acks.TryRemove(id, out waiting))
            {
                string result = error ?? string.Empty;
                Task.Run(() => waiting.TrySetResult(result));   // the waiting send must not run on the node dispatch chain
            }
            return Done;
        }

        /// <summary>A member's phone could not open a message of ours and asks for it again: logged, so a group failure is visible.</summary>
        private Task OnRetryReceiptAsync(BinaryNode node)
        {
            if (node == null) return Done;
            BinaryNode retry = node.GetChildren("retry").FirstOrDefault();
            bool group = (node.GetAttribute("from") ?? string.Empty).EndsWith("@g.us", StringComparison.Ordinal);
            _log.Info("um telemovel pediu de novo a mensagem " + node.GetAttribute("id") + (group ? " (grupo)" : string.Empty)
                + (retry != null ? ", tentativa " + retry.GetAttribute("count") : string.Empty));
            return Done;
        }

        private async Task OnDirtyNodeAsync(BinaryNode node)
        {
            BinaryNode dirty = node.GetChild("dirty");
            if (dirty == null) return;

            string type = dirty.GetAttribute("type") ?? string.Empty;
            string timestamp = dirty.GetAttribute("timestamp") ?? string.Empty;
            if (type != "account_sync" || string.IsNullOrEmpty(timestamp) || _auth.LastAccountSyncTimestamp <= 0) return;

            try
            {
                WhatsAppSession session = Current;
                if (session != null)
                {
                    await new CleanDirtyBitsUseCase(session.Connection).ExecuteAsync(type, _auth.LastAccountSyncTimestamp).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Nao consegui limpar a marca account_sync", ex);
            }

            AppStateModule appState;
            lock (_gate) { appState = _appState; }
            if (appState != null)
            {
                try { await appState.SyncAllAsync().ConfigureAwait(false); }
                catch (Exception ex) { _log.Warn("A nova sincronizacao falhou", ex); }
            }
        }

        /// <summary>
        /// Asks the main phone for its chat settings (pins, archive, mute, read) again from scratch: what is kept here is dropped and
        /// the next sync starts from a snapshot. For when a first sync failed (a key not yet shared) and left this phone behind.
        /// Returns a short report for the settings page.
        /// </summary>
        public async Task<string> RefetchChatSettingsAsync()
        {
            AppStateModule appState;
            lock (_gate) { appState = _appState; }
            if (appState == null || State != ZapState.Connected) return "Sem ligação: liga-te primeiro.";
            await EnsureAppStateKeyIdAsync().ConfigureAwait(false);
            KeyStoreAppStateStore store = new KeyStoreAppStateStore(_keyStore);
            foreach (string name in WaPatchName.All) await store.SetAsync(name, null).ConfigureAwait(false);
            int before = _chats.GetChats(true).Count(c => c.Pinned);
            await appState.SyncAllAsync().ConfigureAwait(false);
            await Task.Delay(2000).ConfigureAwait(false);   // the changes reach the store through the event queue, a moment later
            await FlushAsync().ConfigureAwait(false);
            int after = _chats.GetChats(true).Count(c => c.Pinned);
            // pins that landed on a conversation known only by its new id (@lid) and never matched to a number
            int ghosts = _chats.GetChats(true).Count(c => c.Pinned && c.Jid.EndsWith("@lid", StringComparison.Ordinal) && string.IsNullOrEmpty(c.LastText));
            if (ghosts > 0) _log.Warn("[AppState] " + ghosts + " afixada(s) numa conversa so com o id novo (@lid), sem numero conhecido");
            string key = string.IsNullOrEmpty(CurrentAppStateKeyId()) ? " (ainda sem a chave do telemóvel principal: abre o WhatsApp lá e tenta daqui a um minuto)" : string.Empty;
            return "Recebido. Conversas afixadas: " + after + " (antes " + before + ")." + key;
        }

        private string CurrentAppStateKeyId()
        {
            return !string.IsNullOrEmpty(_auth.MyAppStateKeyId) ? _auth.MyAppStateKeyId : _appStateKeyId;
        }

        private void RememberAppStateKeyId(string keyId)
        {
            if (string.IsNullOrEmpty(keyId)) return;
            _appStateKeyId = keyId;
            if (string.Equals(_auth.MyAppStateKeyId, keyId, StringComparison.Ordinal)) return;
            _auth.MyAppStateKeyId = keyId;
            ScheduleAuthSave();
        }

        private async Task EnsureAppStateKeyIdAsync()
        {
            if (!string.IsNullOrEmpty(CurrentAppStateKeyId()))
            {
                RememberAppStateKeyId(CurrentAppStateKeyId());
                return;
            }

            try
            {
                Dictionary<string, global::Proto.Message.Types.AppStateSyncKeyData> keys = await _keyStore.GetAllAppStateSyncKeysAsync().ConfigureAwait(false);
                string newestId = null;
                long newest = long.MinValue;
                foreach (KeyValuePair<string, global::Proto.Message.Types.AppStateSyncKeyData> pair in keys)
                {
                    if (string.IsNullOrEmpty(pair.Key) || pair.Value == null) continue;
                    long timestamp = pair.Value.HasTimestamp ? pair.Value.Timestamp : 0;
                    if (newestId == null || timestamp >= newest)
                    {
                        newestId = pair.Key;
                        newest = timestamp;
                    }
                }
                if (!string.IsNullOrEmpty(newestId)) RememberAppStateKeyId(newestId);
            }
            catch (Exception ex)
            {
                _log.Warn("Nao consegui repor o id da chave do estado da aplicacao", ex);
            }
        }

        // ---- eventos do protocolo ----

        private async Task OnEventBatchAsync(WaEventBatch batch)
        {
            try
            {
                // so os tipos de evento, nunca o conteudo
                string kinds = string.Join(",", batch.Kinds.Select(k => k.ToString()));
                if (kinds != "PresenceUpdate") _log.Info("eventos: " + kinds);

                ConnectionUpdate connection;
                if (batch.TryGet(WaEventKind.ConnectionUpdate, out connection))
                {
                    ApplyConnection(connection);
                }

                // someone left or was removed: our group key is replaced, so they cannot read what comes next (as WhatsApp does)
                GroupParticipantsUpdate members;
                if (batch.TryGet(WaEventKind.GroupParticipantsUpdate, out members) && members.Action == GroupParticipantAction.Remove)
                {
                    RenewGroupKey(members.Id, "saiu alguem do grupo");
                }

                Unison.Socket.Models.BlocklistUpdate blocks;
                if (batch.TryGet(WaEventKind.BlocklistUpdate, out blocks)) { Task read = ReadBlockedAsync(); }   // the whole list: one event may hide another

                PresenceUpdate presence;
                if (batch.TryGet(WaEventKind.PresenceUpdate, out presence)) ApplyPresence(presence);

                AuthState creds;
                if (batch.TryGet(WaEventKind.CredsUpdate, out creds))
                {
                    await PersistAccountAsync().ConfigureAwait(false);
                    ScheduleAuthSave();
                    NotifyPairedIfChanged();
                }

                _chats.Suspend();
                try
                {
                    MessagesUpsert upsert;
                    if (batch.TryGet(WaEventKind.MessagesUpsert, out upsert)) ApplyMessages(upsert);

                    MessagingHistorySet history;
                    if (batch.TryGet(WaEventKind.MessagingHistorySet, out history)) ApplyHistory(history);

                    IList<ChatUpdate> chatUpdates;
                    if (batch.TryGet(WaEventKind.ChatsUpdate, out chatUpdates)) ApplyChatUpdates(chatUpdates);

                    // entregue / lida: nas conversas a dois vem em MessagesUpdate, nos grupos em MessageReceiptUpdate
                    IList<MessageUpdate> receipts;
                    if (batch.TryGet(WaEventKind.MessagesUpdate, out receipts)) ApplyReceipts(receipts);
                    if (batch.TryGet(WaEventKind.MessageReceiptUpdate, out receipts)) ApplyReceipts(receipts);

                    IList<ContactUpdate> contacts;
                    if (batch.TryGet(WaEventKind.ContactsUpsert, out contacts)) ApplyContacts(contacts);
                    if (batch.TryGet(WaEventKind.ContactsUpdate, out contacts)) ApplyContacts(contacts);

                    IList<GroupMetadata> groupsCreated;
                    if (batch.TryGet(WaEventKind.GroupsUpsert, out groupsCreated))
                    {
                        foreach (GroupMetadata g in groupsCreated)
                        {
                            if (g == null) continue;
                            if (!string.IsNullOrEmpty(g.Subject)) _chats.SetName(g.Id, g.Subject);
                            if (g.EphemeralDuration.HasValue) _chats.SetTimer(g.Id, g.EphemeralDuration.Value);
                        }
                    }

                    IList<GroupUpdate> groupsUpdated;
                    if (batch.TryGet(WaEventKind.GroupsUpdate, out groupsUpdated))
                    {
                        foreach (GroupUpdate g in groupsUpdated)
                        {
                            if (g == null) continue;
                            if (!string.IsNullOrEmpty(g.Subject)) _chats.SetName(g.Id, g.Subject);
                            if (g.EphemeralDuration.HasValue) _chats.SetTimer(g.Id, g.EphemeralDuration.Value);
                        }
                    }

                    IList<string> deleted;
                    if (batch.TryGet(WaEventKind.ChatsDelete, out deleted))
                    {
                        foreach (string jid in deleted) _chats.RemoveChat(jid);
                    }
                }
                finally
                {
                    _chats.Resume();
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Falha a tratar um lote de eventos", ex);
            }
        }

        private void ApplyConnection(ConnectionUpdate update)
        {
            if (!string.IsNullOrEmpty(update.Qr) && !IsPaired)
            {
                LastQr = update.Qr;
                SetState(ZapState.WaitingForCode, "a aguardar a leitura do QR no telemovel principal");
                Action<string> qrHandler = QrChanged;
                if (qrHandler != null) qrHandler(update.Qr);
            }

            if (update.ReceivedPendingNotifications == true && _syncing)
            {
                _syncing = false;
                if (_state == ZapState.Connected) SetState(ZapState.Connected, "ligado");
            }

            if (!update.Connection.HasValue) return;

            switch (update.Connection.Value)
            {
                case ConnectionStatus.Open:
                    _attempt = 0;
                    _replaced = false;
                    _syncChats = 0;
                    _syncMessages = 0;
                    _syncing = IsPaired;   // um aparelho conhecido vai receber o que ficou em espera
                    SetState(ZapState.Connected, _syncing ? "a sincronizar..." : "ligado");
                    break;

                case ConnectionStatus.Close:
                    DisconnectReason? reason = update.LastDisconnect != null ? update.LastDisconnect.Reason : null;

                    if (reason == DisconnectReason.LoggedOut)
                    {
                        // o telemovel principal removeu este aparelho: esta conta ja nao serve, apaga-se tudo e pede-se novo emparelhamento
                        _wantConnected = false;
                        SetState(ZapState.Disconnected, "o telemovel principal terminou esta sessao");
                        Task.Run(async () =>
                        {
                            try { await WipeLocalAsync().ConfigureAwait(false); }
                            catch (Exception ex) { _log.Warn("Nao consegui limpar os dados locais", ex); }
                        });
                        break;
                    }

                    if (reason == DisconnectReason.RestartRequired)
                    {
                        // normal logo a seguir ao emparelhamento: volta a ligar ja, agora com a conta registada
                        SetState(ZapState.Connecting, "a reiniciar a ligacao");
                        Task.Run(() => ConnectCoreAsync());
                        break;
                    }

                    if (reason == DisconnectReason.ConnectionReplaced)
                    {
                        // reconnecting at once only takes the place back and starts again: it waits for the person
                        _replaced = true;
                        _replacedAt = DateTime.UtcNow;
                        _replacedTimes++;
                        SetState(ZapState.Disconnected, "ligacao usada noutro sitio: toca para voltar a ligar");
                        break;
                    }

                    SetState(ZapState.Disconnected, "desligado" + (reason.HasValue ? " (" + (int)reason.Value + ")" : string.Empty));
                    ScheduleReconnect();
                    break;
            }
        }

        // durante a sincronizacao o estado mostra o que ja chegou (no maximo duas vezes por segundo)
        private void NoteSyncProgress(int chats, int messages)
        {
            if (!_syncing) return;
            _syncChats += chats;
            _syncMessages += messages;
            long now = Environment.TickCount;
            if (now - _syncTextAt < 500) return;
            _syncTextAt = now;
            if (_state == ZapState.Connected)
                SetState(ZapState.Connected, "a sincronizar... " + _syncMessages + (_syncMessages == 1 ? " mensagem" : " mensagens")
                    + (_syncChats > 0 ? ", " + _syncChats + (_syncChats == 1 ? " conversa" : " conversas") : string.Empty));
        }

        private void ApplyMessages(MessagesUpsert upsert)
        {
            NoteSyncProgress(0, upsert.Messages.Count);
            int stubs = upsert.Messages.Count(e => e.IsCiphertextStub);
            _log.Info("mensagens: " + upsert.Messages.Count + " (" + upsert.Reason + "), por abrir: " + stubs);

            foreach (MessageEnvelope envelope in upsert.Messages)
            {
                if (envelope.IsCiphertextStub || envelope.IsPeerMessage || envelope.Message == null) continue;
                if (envelope.Key.RemoteJid == StatusStore.Jid) { ApplyStatus(envelope); continue; }
                if (ApplyChange(envelope)) continue;

                string text = MessageText.Describe(envelope.Message);
                if (text == null) continue;

                string chat = envelope.Key.RemoteJid;
                string sender = envelope.Key.FromMe ? MyJid : (envelope.Key.Participant ?? chat);

                if (!string.IsNullOrEmpty(envelope.PushName) && !envelope.Key.FromMe) _chats.SetNotify(sender, envelope.PushName);
                if (envelope.Key.FromMe) SetMyName(envelope.PushName, false);
                if (!string.IsNullOrEmpty(envelope.Key.RemoteJidAlt) && chat != null && chat.EndsWith("@lid", StringComparison.Ordinal))
                    _chats.SetAlias(chat, envelope.Key.RemoteJidAlt);

                ZapMessage message = new ZapMessage
                {
                    Id = envelope.Key.Id,
                    ChatJid = chat,
                    FromMe = envelope.Key.FromMe,
                    SenderJid = sender,
                    SenderName = envelope.PushName,
                    Text = text,
                    Timestamp = envelope.MessageTimestamp > 0 ? envelope.MessageTimestamp : DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    Status = envelope.Key.FromMe ? "enviada" : null,
                    Media = MessageText.ExtractMedia(envelope.Message),
                    Place = MessageText.ExtractPlace(envelope.Message),
                    People = MessageText.ExtractPeople(envelope.Message)
                };
                int life = MessageText.Lifetime(envelope.Message);
                if (life > 0) message.Expires = message.Timestamp + life;
                if (life > 0 && message.Expires <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) continue;   // its time ran out before it got here
                ZapQuote quote = MessageText.ExtractQuote(envelope.Message);
                if (quote != null) { message.QuotedId = quote.Id; message.QuotedSender = quote.Sender; message.QuotedText = quote.Text; }
                AttachPoll(message, envelope);

                bool notify = upsert.Reason == MessageUpsertReason.Notify;
                message.ReadSent = !notify || message.FromMe;   // so as mensagens que chegam ao vivo geram recibo de leitura
                bool added = _chats.AddMessage(message, notify);
                if (added && life > 0 && notify) _chats.SetTimer(chat, life, message.Timestamp);
                if (added && !message.FromMe) StoppedTyping(chat, sender);
                if (added && notify && !message.FromMe)
                {
                    Action<ZapMessage> handler = MessageReceived;
                    if (handler != null) handler(message);
                }
            }
        }

        // a status update goes to its own list, never to a conversation and never as an alert
        private void ApplyStatus(MessageEnvelope envelope)
        {
            string sender = envelope.Key.FromMe ? MyJid : envelope.Key.Participant;
            if (string.IsNullOrEmpty(sender)) return;
            global::Proto.Message.Types.ProtocolMessage p = envelope.Message.ProtocolMessage;
            if (p != null)
            {
                if (p.Key != null && p.Type == global::Proto.Message.Types.ProtocolMessage.Types.Type.Revoke) _statuses.Remove(p.Key.Id, sender);
                return;
            }
            if (envelope.Message.ReactionMessage != null) return;
            string text = MessageText.Describe(envelope.Message);
            if (text == null) return;
            if (!string.IsNullOrEmpty(envelope.PushName) && !envelope.Key.FromMe) _chats.SetNotify(sender, envelope.PushName);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _statuses.Add(new ZapMessage
            {
                Id = envelope.Key.Id,
                ChatJid = StatusStore.Jid,
                FromMe = envelope.Key.FromMe,
                SenderJid = sender,
                SenderName = envelope.PushName,
                Text = text,
                Timestamp = envelope.MessageTimestamp > 0 ? envelope.MessageTimestamp : now,
                Media = MessageText.ExtractMedia(envelope.Message),
                Back = envelope.Message.ExtendedTextMessage != null && envelope.Message.ExtendedTextMessage.HasBackgroundArgb ? envelope.Message.ExtendedTextMessage.BackgroundArgb : 0
            }, now);
        }

        // reacoes, edicoes e "apagada para todos" nao sao mensagens novas: mudam uma que ja ca esta
        private bool ApplyChange(MessageEnvelope envelope)
        {
            global::Proto.Message m = envelope.Message;
            string chat = envelope.Key.RemoteJid;
            if (string.IsNullOrEmpty(chat)) return false;

            if (m.PollUpdateMessage != null)
            {
                ApplyVote(envelope, m.PollUpdateMessage);
                return true;
            }

            if (m.ReactionMessage != null && m.ReactionMessage.Key != null)
            {
                string sender = envelope.Key.FromMe ? MyJid : (envelope.Key.Participant ?? chat);
                string emoji = m.ReactionMessage.Text;
                _chats.Mutate(chat, m.ReactionMessage.Key.Id, x => x.SetReaction(sender, emoji));
                return true;
            }

            global::Proto.Message.Types.ProtocolMessage p = m.ProtocolMessage;
            if (p == null && m.EditedMessage != null && m.EditedMessage.Message != null) p = m.EditedMessage.Message.ProtocolMessage;
            if (p != null && p.Type == global::Proto.Message.Types.ProtocolMessage.Types.Type.EphemeralSetting)
            {
                _chats.SetTimer(chat, (int)Math.Min(p.EphemeralExpiration, 366u * 86400), envelope.MessageTimestamp);
                return true;
            }
            if (m.KeepInChatMessage != null && m.KeepInChatMessage.Key != null)
            {
                // "keep in chat": that one message stays after all (or no longer does: it goes when the others do)
                bool keep = m.KeepInChatMessage.KeepType == global::Proto.KeepType.KeepForAll;
                int life = _chats.TimerOf(chat);
                _chats.Mutate(chat, m.KeepInChatMessage.Key.Id, x =>
                {
                    long was = x.Expires;
                    x.Expires = keep || life == 0 ? 0 : x.Timestamp + life;
                    return x.Expires != was;
                });
                return true;
            }
            if (p == null || p.Key == null) return false;

            if (p.Type == global::Proto.Message.Types.ProtocolMessage.Types.Type.Revoke)
            {
                _chats.Mutate(chat, p.Key.Id, MarkDeleted);
                return true;
            }
            if (p.Type == global::Proto.Message.Types.ProtocolMessage.Types.Type.MessageEdit && p.EditedMessage != null)
            {
                string edited = MessageText.Describe(p.EditedMessage);
                if (edited != null) _chats.Mutate(chat, p.Key.Id, x => SetEdited(x, edited));
                return true;
            }
            return false;
        }

        private string[] Me()
        {
            string lid = _auth != null && _auth.Me != null ? _auth.Me.Lid : null;
            return new[] { PollCrypto.Bare(MyJid), PollCrypto.Bare(lid) };
        }

        // a poll keeps its options and its secret, so later votes can be read and ours sent
        private void AttachPoll(ZapMessage message, MessageEnvelope envelope)
        {
            global::Proto.Message m = envelope.Message;
            global::Proto.Message.Types.PollCreationMessage poll = m.PollCreationMessage ?? m.PollCreationMessageV2 ?? m.PollCreationMessageV3;
            if (poll == null) return;
            byte[] secret = m.MessageContextInfo != null && m.MessageContextInfo.HasMessageSecret ? m.MessageContextInfo.MessageSecret.ToByteArray() : null;
            string[] me = Me();
            message.Poll = new ZapPoll
            {
                Name = poll.Name,
                Options = poll.Options.Select(o => o.OptionName ?? string.Empty).ToList(),
                Multi = poll.SelectableOptionsCount != 1,
                Secret = secret != null && secret.Length > 0 ? Convert.ToBase64String(secret) : null,
                Creator = envelope.Key.FromMe ? me[0] : PollCrypto.Bare(message.SenderJid),
                CreatorAlt = envelope.Key.FromMe ? me[1] : PollCrypto.Bare(envelope.Key.ParticipantAlt ?? envelope.Key.RemoteJidAlt)
            };
            message.Text = message.Poll.Render(me);
        }

        // a vote: decrypt it with the poll's secret (trying both forms of each JID), keep it, redraw the poll
        private void ApplyVote(MessageEnvelope envelope, global::Proto.Message.Types.PollUpdateMessage update)
        {
            if (update.PollCreationMessageKey == null || update.Vote == null) return;
            string chat = envelope.Key.RemoteJid;
            string pollId = update.PollCreationMessageKey.Id;
            string[] me = Me();
            string[] voters = envelope.Key.FromMe ? me
                : new[] { PollCrypto.Bare(envelope.Key.Participant ?? chat), PollCrypto.Bare(envelope.Key.ParticipantAlt ?? envelope.Key.RemoteJidAlt) };
            byte[] payload = update.Vote.EncPayload.ToByteArray();
            byte[] iv = update.Vote.EncIv.ToByteArray();
            bool found = _chats.Mutate(chat, pollId, x =>
            {
                ZapPoll p = x.Poll;
                if (p == null || p.Secret == null) return false;
                byte[] secret = Convert.FromBase64String(p.Secret);
                foreach (string creator in new[] { p.Creator, p.CreatorAlt })
                    foreach (string voter in voters)
                    {
                        if (string.IsNullOrEmpty(creator) || string.IsNullOrEmpty(voter)) continue;
                        byte[] plain;
                        try { plain = PollCrypto.Decrypt(secret, pollId, creator, voter, payload, iv); }
                        catch (Exception) { continue; }
                        global::Proto.Message.Types.PollVoteMessage vote = global::Proto.Message.Types.PollVoteMessage.Parser.ParseFrom(plain);
                        List<int> picks = new List<int>();
                        foreach (Google.Protobuf.ByteString h in vote.SelectedOptions)
                            for (int i = 0; i < p.Options.Count; i++)
                                if (PollCrypto.OptionHash(p.Options[i]).SequenceEqual(h.ToByteArray()) && !picks.Contains(i)) picks.Add(i);
                        picks.Sort();
                        if (p.Votes != null) foreach (string v in voters) if (!string.IsNullOrEmpty(v) && v != voters[0]) p.Votes.Remove(v);
                        bool changed = p.SetVote(voters[0], picks);
                        x.Text = p.Render(me);
                        return changed;
                    }
                _log.Warn("voto numa sondagem que nao consegui abrir: " + pollId);
                return false;
            });
            if (!found) _log.Info("voto sem mudanca ou numa sondagem que nao esta ca: " + pollId);
        }

        /// <summary>Votes in a poll: the indexes of the options picked (empty takes the vote back).</summary>
        public async Task VotePollAsync(ZapMessage target, IList<int> picks)
        {
            if (target == null || target.Poll == null || target.Poll.Secret == null) throw new InvalidOperationException("Esta sondagem nao pode ser votada daqui (falta a chave).");
            MessageModule messages = RequireMessages();
            ZapPoll p = target.Poll;
            string[] me = Me();
            bool lid = (p.Creator ?? string.Empty).EndsWith("@lid", StringComparison.Ordinal) && !string.IsNullOrEmpty(me[1]);
            string voter = lid ? me[1] : me[0];
            var vote = new global::Proto.Message.Types.PollVoteMessage();
            List<int> sorted = picks.Distinct().Where(i => i >= 0 && i < p.Options.Count).OrderBy(i => i).ToList();
            foreach (int i in sorted) vote.SelectedOptions.Add(Google.Protobuf.ByteString.CopyFrom(PollCrypto.OptionHash(p.Options[i])));
            byte[] iv = new byte[12];
            new Org.BouncyCastle.Security.SecureRandom().NextBytes(iv);
            byte[] enc = PollCrypto.Encrypt(Convert.FromBase64String(p.Secret), target.Id, p.Creator, voter, Google.Protobuf.MessageExtensions.ToByteArray(vote), iv);
            var key = new global::Proto.MessageKey { Id = target.Id, RemoteJid = target.ChatJid, FromMe = target.FromMe };
            string participant = KeyOf(target).Participant;
            if (!string.IsNullOrEmpty(participant)) key.Participant = participant;
            var msg = new global::Proto.Message
            {
                PollUpdateMessage = new global::Proto.Message.Types.PollUpdateMessage
                {
                    PollCreationMessageKey = key,
                    Vote = new global::Proto.Message.Types.PollEncValue { EncPayload = Google.Protobuf.ByteString.CopyFrom(enc), EncIv = Google.Protobuf.ByteString.CopyFrom(iv) },
                    SenderTimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                }
            };
            try
            {
                await messages.Send.ExecuteAsync(target.ChatJid, new RawContent(msg), null).ConfigureAwait(false);
                _chats.Mutate(target.ChatJid, target.Id, x =>
                {
                    if (x.Poll == null) return false;
                    if (x.Poll.Votes != null) foreach (string v in me) if (!string.IsNullOrEmpty(v)) x.Poll.Votes.Remove(v);
                    x.Poll.SetVote(voter, sorted);
                    x.Text = x.Poll.Render(me);
                    return true;
                });
            }
            catch (Exception ex)
            {
                _log.Warn("Falha a votar", ex);
                throw;
            }
        }

        private static bool MarkDeleted(ZapMessage m)
        {
            if (m.Deleted) return false;
            m.Deleted = true;
            m.Text = "mensagem apagada";
            m.Media = null;
            m.Reactions = null;
            m.QuotedId = null;
            return true;
        }

        private static bool SetEdited(ZapMessage m, string text)
        {
            if (m.Deleted || (m.Edited && m.Text == text)) return false;
            m.Edited = true;
            if (m.Media != null) m.Media.Caption = text; else m.Text = text;
            return true;
        }

        // a chave com que o WhatsApp identifica uma mensagem ja enviada (num grupo, a de outra pessoa leva quem a escreveu)
        private static MessageEnvelopeKey KeyOf(ZapMessage m)
        {
            bool group = m.ChatJid != null && m.ChatJid.EndsWith("@g.us", StringComparison.Ordinal);
            return new MessageEnvelopeKey { Id = m.Id, RemoteJid = m.ChatJid, FromMe = m.FromMe, Participant = group && !m.FromMe ? m.SenderJid : null };
        }

        /// <summary>Reage a uma mensagem com um emoji; vazio tira a reacao.</summary>
        public async Task ReactAsync(ZapMessage target, string emoji)
        {
            if (target == null || string.IsNullOrEmpty(target.Id) || target.Deleted) return;
            MessageModule messages = RequireMessages();
            try
            {
                await messages.Send.ExecuteAsync(target.ChatJid, new ReactionContent(KeyOf(target), emoji ?? string.Empty), null).ConfigureAwait(false);
                string me = MyJid;
                _chats.Mutate(target.ChatJid, target.Id, x => x.SetReaction(me, emoji));
            }
            catch (Exception ex)
            {
                _log.Warn("Falha a reagir", ex);
                throw;
            }
        }

        /// <summary>Apaga para todos uma mensagem enviada daqui.</summary>
        public async Task DeleteForEveryoneAsync(ZapMessage target)
        {
            if (target == null || string.IsNullOrEmpty(target.Id) || !target.FromMe || target.Deleted) return;
            MessageModule messages = RequireMessages();
            try
            {
                await messages.Send.ExecuteAsync(target.ChatJid, new DeleteContent(KeyOf(target)), null).ConfigureAwait(false);
                _chats.Mutate(target.ChatJid, target.Id, MarkDeleted);
            }
            catch (Exception ex)
            {
                _log.Warn("Falha a apagar para todos", ex);
                throw;
            }
        }

        /// <summary>Troca o texto de uma mensagem de texto enviada daqui (o WhatsApp aceita-o durante 15 minutos).</summary>
        public async Task EditTextAsync(ZapMessage target, string text, List<string> mentions = null)
        {
            if (target == null || string.IsNullOrEmpty(target.Id) || !target.FromMe || target.Deleted || target.Media != null || string.IsNullOrWhiteSpace(text)) return;
            MessageModule messages = RequireMessages();
            try
            {
                EditContent edit = new EditContent(KeyOf(target), text);
                if (mentions != null) foreach (string who in mentions) edit.Mentions.Add(who);
                await messages.Send.ExecuteAsync(target.ChatJid, edit, null).ConfigureAwait(false);
                _chats.Mutate(target.ChatJid, target.Id, x => SetEdited(x, text));
            }
            catch (Exception ex)
            {
                _log.Warn("Falha a editar", ex);
                throw;
            }
        }

        /// <summary>
        /// Envia um ficheiro qualquer: video e audio vao como tal (tocam no WhatsApp de quem recebe), o resto como documento
        /// com o seu nome. Sem miniatura: o telemovel nao a sabe fazer para tudo, e o ficheiro chega na mesma.
        /// </summary>
        public Task<ZapMessage> SendFileAsync(string jid, byte[] data, string fileName, string mimeType, string caption)
        {
            return SendFileAsync(jid, data, fileName, mimeType, caption, null, 0, 0, 0);
        }

        /// <summary>A video goes with its picture, size and length, so it does not arrive as a grey square.</summary>
        public Task<ZapMessage> SendFileAsync(string jid, byte[] data, string fileName, string mimeType, string caption, byte[] thumbnail, int width, int height, int seconds)
        {
            string mime = string.IsNullOrEmpty(mimeType) ? "application/octet-stream" : mimeType;
            string type = mime == "image/webp" && string.IsNullOrEmpty(fileName) ? Unison.Socket.Media.MediaType.Sticker   // a sticker passed on
                : mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ? Unison.Socket.Media.MediaType.Video
                : mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ? Unison.Socket.Media.MediaType.Audio
                : Unison.Socket.Media.MediaType.Document;
            return SendMediaAsync(jid, data, type, mime, fileName, caption, thumbnail, width, height, seconds);
        }

        /// <summary>Envia uma nota de voz (Ogg/Opus, ver <see cref="OpusVoice.WavToOgg"/>).</summary>
        public Task<ZapMessage> SendVoiceAsync(string jid, byte[] ogg, int seconds)
        {
            return SendMediaAsync(jid, ogg, Unison.Socket.Media.MediaType.Ptt, "audio/ogg; codecs=opus", null, null, null, 0, 0, seconds);
        }

        private void ApplyHistory(MessagingHistorySet history)
        {
            NoteSyncProgress(history.Chats.Count, history.Messages.Count);
            _log.Info("historico: tipo " + history.SyncType + ", " + history.Chats.Count + " conversas, " + history.Messages.Count
                + " mensagens, " + history.Contacts.Count + " contactos, progresso " + (history.Progress.HasValue ? history.Progress.Value.ToString() : "?"));

            foreach (global::Proto.Conversation c in history.Chats)
            {
                string jid = c.Id;
                if (string.IsNullOrEmpty(jid)) continue;

                string name = !string.IsNullOrWhiteSpace(c.Name) ? c.Name : c.DisplayName;
                _chats.UpsertChat(jid, chat =>
                {
                    if (!string.IsNullOrWhiteSpace(name)) chat.Name = name;
                    chat.Unread = (int)c.UnreadCount;
                    long ts = (long)c.ConversationTimestamp;
                    if (ts > chat.LastTimestamp) chat.LastTimestamp = ts;
                    if (c.HasEphemeralExpiration && c.EphemeralSettingTimestamp >= chat.TimerAt)
                    {
                        chat.Timer = (int)Math.Min(c.EphemeralExpiration, 366u * 86400);
                        chat.TimerAt = c.EphemeralSettingTimestamp;
                    }
                    if (!chat.LocalPrefs)
                    {
                        chat.Archived = c.Archived;
                        chat.Pinned = c.Pinned > 0;
                    }
                });

                if (jid.EndsWith("@lid", StringComparison.Ordinal) && !string.IsNullOrEmpty(c.PnJid)) _chats.SetAlias(jid, c.PnJid);
                if (c.TcToken != null && c.TcToken.Length > 0) KeepToken(jid, c.TcToken.ToByteArray(), (long)c.TcTokenTimestamp);
            }

            foreach (HistoryContact contact in history.Contacts)
            {
                if (!string.IsNullOrWhiteSpace(contact.Notify)) _chats.SetNotify(contact.Id, contact.Notify);
            }

            foreach (LidMapping mapping in history.LidMappings)
            {
                if (!string.IsNullOrEmpty(mapping.Lid) && !string.IsNullOrEmpty(mapping.Pn)) _chats.SetAlias(mapping.Lid, mapping.Pn);
            }

            // so as ultimas de cada conversa: o resto nao cabe no telemovel nem faz falta
            foreach (IGrouping<string, global::Proto.WebMessageInfo> group in history.Messages
                         .Where(m => m != null && m.Key != null && !string.IsNullOrEmpty(m.Key.RemoteJid))
                         .GroupBy(m => m.Key.RemoteJid))
            {
                foreach (global::Proto.WebMessageInfo m in group.OrderByDescending(x => x.MessageTimestamp).Take(50).Reverse())
                {
                    string text = MessageText.Describe(m.Message);
                    if (text == null) continue;
                    bool kept = m.KeepInChat != null && m.KeepInChat.KeepType == global::Proto.KeepType.KeepForAll;
                    int life = kept ? 0 : MessageText.Lifetime(m.Message);
                    long expires = life == 0 ? 0 : (long)m.MessageTimestamp + life;
                    if (expires > 0 && expires <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) continue;
                    // no historico o autor de uma mensagem de grupo vem em m.Participant (a chave costuma vir sem ele)
                    string sender = m.Key.FromMe ? MyJid
                        : (!string.IsNullOrEmpty(m.Key.Participant) ? m.Key.Participant
                        : (!string.IsNullOrEmpty(m.Participant) ? m.Participant : m.Key.RemoteJid));
                    if (!m.Key.FromMe && !string.IsNullOrEmpty(m.PushName) && sender != m.Key.RemoteJid) _chats.SetNotify(sender, m.PushName);
                    ZapQuote hq = MessageText.ExtractQuote(m.Message);
                    _chats.AddMessage(new ZapMessage
                    {
                        Id = m.Key.Id,
                        ChatJid = m.Key.RemoteJid,
                        FromMe = m.Key.FromMe,
                        SenderJid = sender,
                        SenderName = m.PushName,
                        Text = text,
                        Timestamp = (long)m.MessageTimestamp,
                        Status = m.Key.FromMe ? "enviada" : null,
                        ReadSent = true,
                        Media = MessageText.ExtractMedia(m.Message),
                        Place = MessageText.ExtractPlace(m.Message),
                        People = MessageText.ExtractPeople(m.Message),
                        Expires = expires,
                        QuotedId = hq != null ? hq.Id : null,
                        QuotedSender = hq != null ? hq.Sender : null,
                        QuotedText = hq != null ? hq.Text : null
                    }, false);
                }
            }
        }

        private void ApplyReceipts(IList<MessageUpdate> updates)
        {
            if (updates == null) return;
            foreach (MessageUpdate u in updates)
            {
                if (u != null && u.RemoteJid == StatusStore.Jid)
                {
                    if (u.FromMe && u.Status == ReceiptStatus.Read && !string.IsNullOrEmpty(u.Participant) && !_chats.Same(u.Participant, PollCrypto.Bare(MyJid))) _statuses.SeenBy(u.MessageId, _chats.MainJid(u.Participant));
                    continue;
                }
                // so interessam as nossas mensagens e os avisos com significado de entrega
                if (u == null || !u.FromMe || !u.Status.HasValue || string.IsNullOrEmpty(u.RemoteJid) || string.IsNullOrEmpty(u.MessageId)) continue;

                string status;
                switch (u.Status.Value)
                {
                    case ReceiptStatus.DeliveryAck: status = "entregue"; break;
                    case ReceiptStatus.Read:
                    case ReceiptStatus.Played: status = "lida"; break;
                    default: continue;
                }
                _chats.UpdateStatus(u.RemoteJid, u.MessageId, status);
            }
        }

        private void ApplyChatUpdates(IList<ChatUpdate> updates)
        {
            foreach (ChatUpdate u in updates)
            {
                if (u == null || string.IsNullOrEmpty(u.Id)) continue;
                ChatUpdate update = u;
                if (u.TcToken != null && u.TcToken.Length > 0) KeepToken(u.Id, u.TcToken, u.TcTokenTimestamp ?? 0);
                _chats.UpsertChat(update.Id, chat =>
                {
                    if (!string.IsNullOrWhiteSpace(update.Name)) chat.Name = update.Name;
                    if (update.UnreadCount.HasValue) chat.Unread = Math.Max(0, update.UnreadCount.Value);
                    if (update.ConversationTimestamp.HasValue && update.ConversationTimestamp.Value > chat.LastTimestamp)
                        chat.LastTimestamp = update.ConversationTimestamp.Value;
                    if (update.Archived.HasValue) chat.Archived = update.Archived.Value;
                    if (update.AppliesPin) chat.Pinned = update.Pinned.HasValue;
                    if (update.EphemeralExpiration.HasValue) chat.Timer = Math.Max(0, update.EphemeralExpiration.Value);
                });
            }
        }

        private void ApplyContacts(IList<ContactUpdate> updates)
        {
            foreach (ContactUpdate u in updates)
            {
                if (u == null || string.IsNullOrEmpty(u.Id)) continue;

                if (!string.IsNullOrWhiteSpace(u.Name)) _chats.SetName(u.Id, u.Name);
                if (!string.IsNullOrWhiteSpace(u.Notify)) _chats.SetNotify(u.Id, u.Notify);

                string pn = !string.IsNullOrEmpty(u.PhoneNumber) ? u.PhoneNumber : (u.Id.EndsWith("@s.whatsapp.net", StringComparison.Ordinal) ? u.Id : null);
                string lid = !string.IsNullOrEmpty(u.Lid) ? u.Lid : (u.Id.EndsWith("@lid", StringComparison.Ordinal) ? u.Id : null);
                if (pn != null && lid != null) _chats.SetAlias(lid, pn);
            }
        }

        // ---- credenciais ----

        private async Task PersistAccountAsync()
        {
            AccountInfo account = _auth.Account;
            if (account == null || ReferenceEquals(account, _persistedAccount)) return;

            try
            {
                await _keyStore.SetAccountAsync(account).ConfigureAwait(false);
                _persistedAccount = account;
            }
            catch (Exception ex)
            {
                _log.Warn("Nao consegui guardar a identidade de dispositivo assinada", ex);
            }
        }

        /// <summary>Pede a gravacao das credenciais, no maximo uma vez a cada poucos segundos.</summary>
        private void ScheduleAuthSave()
        {
            lock (_authGate)
            {
                if (_authSaveScheduled) return;
                _authSaveScheduled = true;
            }

            Task.Run(async () =>
            {
                await Task.Delay(AuthSaveDelay).ConfigureAwait(false);
                lock (_authGate) { _authSaveScheduled = false; }
                try { await _authStore.SaveAsync(_auth).ConfigureAwait(false); }
                catch (Exception ex) { _log.Warn("Nao consegui gravar as credenciais", ex); }
            });
        }

        private void NotifyPairedIfChanged()
        {
            bool now = IsPaired;
            if (now == _wasPaired) return;
            _wasPaired = now;
            Action handler = PairedChanged;
            if (handler != null) handler();
        }

        // ---- ajudas ----

        private WhatsAppSession Current
        {
            get { lock (_gate) { return _session; } }
        }

        private MessageModule RequireMessages()
        {
            lock (_gate)
            {
                if (_messages == null) throw new InvalidOperationException("Nao ha ligacao ativa.");
                return _messages;
            }
        }

        private void EnsureInitialized()
        {
            if (_auth == null) throw new InvalidOperationException("Chame InitializeAsync primeiro.");
        }

        private void SetState(ZapState state, string text)
        {
            if (state == ZapState.Connecting) _connectingAt = DateTime.UtcNow;
            _state = state;
            _statusText = text;
            Action handler = StatusChanged;
            if (handler != null) handler();
        }

        private sealed class NullMessageLookup : IMessageLookup
        {
            public Task<global::Proto.Message> GetMessageAsync(global::Proto.MessageKey key)
            {
                return Task.FromResult<global::Proto.Message>(null);
            }
        }
    }
}

using System;
using System.Linq;
using System.Threading.Tasks;
using Unison.Socket.Session;
using Zap.Host;

namespace Zap
{
    // O que a app inteira partilha: o cliente do protocolo, o registo e o armazenamento.
    internal static class AppCore
    {
        public static readonly LogBuffer Log = new LogBuffer();
        public static readonly LocalFolderStorage Folder = new LocalFolderStorage();

        public static ZapClient Client { get; private set; }

        /// <summary>Se o arranque falhou, porque.</summary>
        public static string StartError { get; private set; }

        public static bool MasterKeyWasCreated { get; private set; }

        private static Task _start;
        private static readonly object _startGate = new object();

        public static Task StartAsync()
        {
            // an alert and the opening of the app may ask at the same moment: one start only, or there would be two clients of one account
            lock (_startGate) return _start ?? (_start = StartCoreAsync());
        }

        private static async Task StartCoreAsync()
        {
            // quando algo falha, junta ao registo as ultimas linhas do registo da app (sem conteudo de mensagens)
            WpCommon.AppCrash.Extra = delegate
            {
                string[] lines = Log.Dump().Split('\n');
                return string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 30)));
            };
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                bool created;
                byte[] key = KeyVault.GetOrCreateMasterKey(out created);
                MasterKeyWasCreated = created;

                Zap.Host.Storage.IStorage storage = new Zap.Host.Storage.EncryptedStorage(Folder, key);

                SocketConfig config = new SocketConfig();
                // sem esperar pela rede: usa a ultima versao guardada (ou a de recurso) e atualiza-a em segundo plano
                config.Version = CachedVersion() ?? (int[])WaVersion.Fallback.Clone();
                Task refresh = Task.Run(async delegate
                {
                    int[] fresh = await WaVersion.FetchAsync().ConfigureAwait(false);
                    try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["waVersion"] = string.Join(".", fresh); }
                    catch (Exception) { }
                });
                config.SyncFullHistory = false;
                config.CountryCode = "PT";

                Log.Info("versao do cliente: " + string.Join(".", config.Version));

                ZapClient client = new ZapClient(storage, () => new MessageWebSocketTransport(), Log, config);
                await client.InitializeAsync().ConfigureAwait(false);
                await AvatarCache.InitializeAsync().ConfigureAwait(false);
                Client = client;
                Log.Info("arranque: " + clock.ElapsedMilliseconds + " ms");

                // quando a rede volta (Wi-Fi para dados, fim de um tunel...), liga logo em vez de esperar pela proxima tentativa
                Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += delegate
                {
                    try
                    {
                        Windows.Networking.Connectivity.ConnectionProfile profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                        if (profile == null || profile.GetNetworkConnectivityLevel() != Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess) return;
                        ZapClient now = Client;
                        if (now == null || !now.WantConnected) return;   // closed on purpose (the app was put to sleep): nothing is opened behind its back
                        Log.Info("a rede mudou: a ver se a ligacao responde");
                        // the open socket may belong to the network that is gone: it has to answer
                        Task ignore = now.EnsureLiveAsync(TimeSpan.Zero);
                    }
                    catch (Exception ex) { Log.Warn("rede: falhou a reagir", ex); }
                };
                TileService.Attach(client);
                Task prune = Task.Run(() => MediaPrune.RunAsync());
                client.MessageReceived += Notify.Live;
                client.LateReplySent += Notify.LateSent;
                Notify.PickUp(client);   // answers typed in an alert whose run was closed before they reached the queue
            }
            catch (Exception ex)
            {
                Exception root = ex;
                while (root.InnerException != null) root = root.InnerException;
                StartError = root.GetType().Name + ": " + root.Message;
                Log.Error("o arranque falhou", ex);
            }
        }

        private static int[] CachedVersion()
        {
            try
            {
                object stored;
                if (!Windows.Storage.ApplicationData.Current.LocalSettings.Values.TryGetValue("waVersion", out stored)) return null;
                string[] parts = ((string)stored).Split('.');
                if (parts.Length != 3) return null;
                return new[] { int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]) };
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Forca um novo arranque (depois de apagar os dados locais).</summary>
        public static void ResetStart()
        {
            Client = null;
            StartError = null;
            _start = null;
        }
    }
}

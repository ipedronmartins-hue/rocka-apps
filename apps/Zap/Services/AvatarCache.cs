using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Windows.Storage;
using Zap.Host;
using Zap.Host.Storage;

namespace Zap
{
    // Fotos de perfil: pedem-se ao WhatsApp devagar (um pedido de cada vez, com pausa) e guardam-se no telemovel.
    // Quem nao tem foto, ou a esconde de ti, tambem fica registado, para nao se perguntar de novo todos os dias.
    internal static class AvatarCache
    {
        private sealed class Entry
        {
            public string File;      // nome do ficheiro em avatars\ (nulo se nao ha foto)
            public long Checked;     // ticks UTC da ultima consulta
        }

        private const int MaxPerSession = 80;                                      // limite de pedidos por abertura da app
        private const int MaxLargePerSession = 60, MaxCardsPerSession = 60;        // the same, for the whole pictures: on the screen, and for the cards in People
        // The thumbnail WhatsApp hands out is 96 px: right for a list, blurred on a tile. What is shown large is kept whole too,
        // as an entry of its own under the jid with this mark (no jid has a '#').
        private const string LargeMark = "#g";
        private static readonly TimeSpan PhotoTtl = TimeSpan.FromDays(14);
        private static readonly TimeSpan NoneTtl = TimeSpan.FromDays(7);
        private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(1500);  // entre pedidos: nada de rajadas

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Entry> Index = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private static readonly Queue<string> Pending = new Queue<string>();
        private static readonly Queue<string> PendingLarge = new Queue<string>();   // served first: they are on the screen
        private static readonly Queue<string> PendingCards = new Queue<string>();   // served last: nobody is looking at them
        private static readonly HashSet<string> Refused = new HashSet<string>(StringComparer.Ordinal);   // the server said no: not asked again in this run
        private static readonly HashSet<string> Queued = new HashSet<string>(StringComparer.Ordinal);
        private static bool _running;
        private static int _requests, _largeRequests, _cardRequests;
        private static DateTime _day = DateTime.MinValue;

        /// <summary>Chamado (fora da thread da UI) quando chega uma foto nova.</summary>
        public static event Action Updated;

        public static async Task InitializeAsync()
        {
            try
            {
                StorageFile file = null;
                try { file = await ApplicationData.Current.LocalFolder.GetFileAsync("avatars.json"); }
                catch (System.IO.FileNotFoundException) { }
                if (file == null) return;

                Dictionary<string, Entry> loaded = JsonConvert.DeserializeObject<Dictionary<string, Entry>>(await FileIO.ReadTextAsync(file));
                if (loaded == null) return;
                lock (Gate)
                {
                    foreach (KeyValuePair<string, Entry> p in loaded) Index[p.Key] = p.Value;
                }
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("fotos: cache ilegivel", ex);
            }
        }

        /// <summary>Endereco da foto guardada (para o Image.Source), ou null se nao ha.</summary>
        public static string PathFor(string jid)
        {
            Entry e;
            lock (Gate)
            {
                if (!Index.TryGetValue(jid, out e) || e.File == null) return null;
                return "ms-appdata:///local/avatars/" + e.File;
            }
        }

        /// <summary>The whole picture for something shown large; the thumbnail until it arrives, null when there is none.</summary>
        public static string LargePathFor(string jid)
        {
            return jid == null ? null : PathFor(jid + LargeMark) ?? PathFor(jid);
        }

        /// <summary>The whole picture arrived after this moment (ticks UTC).</summary>
        public static bool LargeSince(string jid, long ticks)
        {
            Entry e;
            lock (Gate) return jid != null && Index.TryGetValue(jid + LargeMark, out e) && e.File != null && e.Checked > ticks;
        }

        /// <summary>Asks (slowly) for the whole pictures of what is on the screen; whoever is known to have none is not asked about.</summary>
        public static void RequestLarge(IEnumerable<string> jids, ZapClient client, bool onScreen = true)
        {
            List<string> marked = new List<string>();
            long now = DateTime.UtcNow.Ticks;
            lock (Gate)
            {
                foreach (string jid in jids)
                {
                    Entry e;
                    if (string.IsNullOrEmpty(jid)) continue;
                    if (Index.TryGetValue(jid, out e) && e.File == null && now - e.Checked < NoneTtl.Ticks) continue;
                    marked.Add(jid + LargeMark);
                }
            }
            Ask(marked, client, onScreen ? PendingLarge : PendingCards);
        }

        /// <summary>Pede (devagar) as fotos que faltam ou que ja estao velhas.</summary>
        public static void Request(IEnumerable<string> jids, ZapClient client) { Ask(jids, client, Pending); }

        private static void Ask(IEnumerable<string> jids, ZapClient client, Queue<string> queue)
        {
            if (client == null || !client.IsSocketConnected) return;   // the pages ask again once it is connected
            long now = DateTime.UtcNow.Ticks;
            lock (Gate)
            {
                // always connected, a run lasts for days: the limits are for each of them
                if (_day != DateTime.UtcNow.Date) { _day = DateTime.UtcNow.Date; _requests = _largeRequests = _cardRequests = 0; Refused.Clear(); }
                foreach (string jid in jids)
                {
                    if (string.IsNullOrEmpty(jid) || Refused.Contains(jid)) continue;
                    if (Queued.Contains(jid))
                    {
                        // waiting among the cards and now on the screen: it goes ahead (its other place in line is skipped later)
                        if (queue == PendingLarge && PendingCards.Contains(jid) && !PendingLarge.Contains(jid)) PendingLarge.Enqueue(jid);
                        continue;
                    }
                    Entry e;
                    if (Index.TryGetValue(jid, out e))
                    {
                        TimeSpan ttl = e.File == null ? NoneTtl : PhotoTtl;
                        if (now - e.Checked < ttl.Ticks) continue;
                    }
                    queue.Enqueue(jid);
                    Queued.Add(jid);
                }
                if (_running || Pending.Count + PendingLarge.Count + PendingCards.Count == 0) return;
                _running = true;
            }
            Task ignore = Task.Run(() => LoopAsync(client));
        }

        private static async Task LoopAsync(ZapClient client)
        {
            try
            {
                StorageFolder folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync("avatars", CreationCollisionOption.OpenIfExists);
                while (true)
                {
                    string jid;
                    if (!client.IsSocketConnected) break;
                    lock (Gate)
                    {
                        if (PendingLarge.Count > 0 && _largeRequests < MaxLargePerSession) { jid = PendingLarge.Dequeue(); if (!Queued.Contains(jid)) continue; _largeRequests++; }
                        else if (Pending.Count > 0 && _requests < MaxPerSession) { jid = Pending.Dequeue(); _requests++; }
                        else if (PendingCards.Count > 0 && _cardRequests < MaxCardsPerSession) { jid = PendingCards.Dequeue(); if (!Queued.Contains(jid)) continue; _cardRequests++; }
                        else break;
                    }

                    bool large = jid.EndsWith(LargeMark, StringComparison.Ordinal);
                    string who = large ? jid.Substring(0, jid.Length - LargeMark.Length) : jid;
                    string file = null;
                    bool retryLater = false;
                    try
                    {
                        byte[] bytes = await client.FetchProfilePhotoAsync(who, large);
                        if (bytes != null && bytes.Length > 0)
                        {
                            file = NameCodec.Encode(who) + (large ? ".g.jpg" : ".jpg");
                            StorageFile target = await folder.CreateFileAsync(file, CreationCollisionOption.ReplaceExisting);
                            await FileIO.WriteBytesAsync(target, bytes);
                        }
                    }
                    catch (Exception ex)
                    {
                        // sem ligacao ou recusa: tenta-se outra vez noutra altura, nao se marca como "sem foto"
                        retryLater = true;
                        if (ex is ZapClient.PhotoRefusedException) lock (Gate) { Refused.Add(jid); }   // a slow network is not a no
                        AppCore.Log.Warn("fotos: " + ex.GetBaseException().Message);
                    }

                    lock (Gate)
                    {
                        Queued.Remove(jid);
                        if (!retryLater) Index[jid] = new Entry { File = file, Checked = DateTime.UtcNow.Ticks };
                    }

                    if (!retryLater)
                    {
                        await SaveIndexAsync();
                        if (file != null)
                        {
                            Action handler = Updated;
                            if (handler != null) handler();
                        }
                    }
                    await Task.Delay(Pause);
                }
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("fotos: o carregamento parou", ex);
            }
            finally
            {
                lock (Gate)
                {
                    _running = false;
                    foreach (string jid in Pending.Concat(PendingLarge).Concat(PendingCards)) Queued.Remove(jid);
                    Pending.Clear();
                    PendingLarge.Clear();
                    PendingCards.Clear();
                }
            }
        }

        private static async Task SaveIndexAsync()
        {
            try
            {
                string json;
                lock (Gate) { json = JsonConvert.SerializeObject(Index); }
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync("avatars.json", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(file, json);
            }
            catch (Exception)
            {
                // a cache e um extra
            }
        }

        /// <summary>Apaga as fotos guardadas (fim de sessao).</summary>
        public static async Task ClearAsync()
        {
            lock (Gate) { Index.Clear(); Pending.Clear(); PendingLarge.Clear(); PendingCards.Clear(); Refused.Clear(); Queued.Clear(); }
            try
            {
                StorageFolder folder = await ApplicationData.Current.LocalFolder.GetFolderAsync("avatars");
                await folder.DeleteAsync();
            }
            catch (Exception) { }
            await SaveIndexAsync();
        }
    }
}

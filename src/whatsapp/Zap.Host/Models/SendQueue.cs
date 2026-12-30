using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Zap.Host.Storage;

namespace Zap.Host.Models
{
    /// <summary>A text written here and not yet taken by WhatsApp. Its id is kept, so a resend never arrives twice.</summary>
    public sealed class OutboxEntry
    {
        public string Id { get; set; }
        public string ChatJid { get; set; }
        public string Text { get; set; }
        public string QuotedId { get; set; }
        public string QuotedSender { get; set; }
        public string QuotedText { get; set; }
        public bool QuotedFromMe { get; set; }
        /// <summary>The people named with @ in the text, as their group knows them.</summary>
        public List<string> Mentions { get; set; }
        public long Created { get; set; }
        public bool Failed { get; set; }
        /// <summary>Answered from an alert or from the Cortana: "enviar" was touched there and no page is open to touch again.</summary>
        public bool Auto { get; set; }
        /// <summary>Sent by the person in a conversation: a failure of the network does not ask for a second touch.</summary>
        public bool Typed { get; set; }
        public int Tries { get; set; }
        public long Since { get; set; }   // touched to go again at this time: the day counts from here

        // a photo, film, file or voice note: what goes with it. Its bytes are beside the queue, in pieces ("fila-...").
        public string MediaType { get; set; }
        public string Mime { get; set; }
        public string FileName { get; set; }
        public string Caption { get; set; }
        public string Thumb { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Seconds { get; set; }
        public int Pieces { get; set; }
    }

    /// <summary>
    /// What waits to be sent, and the half-written drafts, kept on the phone (encrypted, like the messages) so leaving a
    /// conversation or closing the app loses nothing. What was interrupted comes back as "failed" and goes only when the person asks,
    /// except a reply given in an alert (Auto) and what was sent in a conversation (Typed): those are tried again by themselves for a
    /// while, always with the same id, unless WhatsApp itself refused them.
    /// </summary>
    public sealed class SendQueue
    {
        private const string FileName = "outbox.json";
        private readonly IStorage _storage;
        private readonly object _gate = new object();
        private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);
        private readonly List<OutboxEntry> _entries = new List<OutboxEntry>();
        private readonly Dictionary<string, string> _drafts = new Dictionary<string, string>(StringComparer.Ordinal);
        private bool _unreadable;   // the file is there and cannot be read: it is never written over

        public SendQueue(IStorage storage)
        {
            if (storage == null) throw new ArgumentNullException("storage");
            _storage = storage;
        }

        private sealed class Dto
        {
            public List<OutboxEntry> Entries { get; set; }
            public Dictionary<string, string> Drafts { get; set; }
        }

        public async Task LoadAsync()
        {
            Dto dto = null;
            try
            {
                string json = await _storage.ReadTextAsync(FileName).ConfigureAwait(false);
                if (json != null) dto = JsonConvert.DeserializeObject<Dto>(json);
            }
            catch (Exception) { _unreadable = true; return; }
            if (dto == null) { await SweepAsync().ConfigureAwait(false); return; }
            lock (_gate)
            {
                foreach (OutboxEntry e in dto.Entries ?? new List<OutboxEntry>())
                {
                    if (e == null || string.IsNullOrEmpty(e.Id) || _entries.Any(x => x.Id == e.Id)) continue;
                    e.Failed = true;   // whatever was on its way when the app stopped
                    _entries.Add(e);
                }
                foreach (KeyValuePair<string, string> d in dto.Drafts ?? new Dictionary<string, string>()) _drafts[d.Key] = d.Value;
            }
            await SweepAsync().ConfigureAwait(false);
        }

        // ---- the bytes of a photo or a note that waits ----

        private const string PiecePrefix = "fila-";
        private const int PieceBytes = 384 * 1024;   // small, so that a film never needs several times its size in memory
        private static string PieceName(string id, int n) { return PiecePrefix + NameCodec.Encode(id) + "." + n; }
        public static int PiecesOf(byte[] data) { return (data.Length + PieceBytes - 1) / PieceBytes; }

        public async Task KeepBytesAsync(string id, byte[] data)
        {
            for (int n = 0; n < PiecesOf(data); n++)
            {
                if (Find(id) == null) return;   // gone meanwhile (sent, or given up)
                int from = n * PieceBytes;
                await _storage.WriteTextAsync(PieceName(id, n), Convert.ToBase64String(data, from, Math.Min(PieceBytes, data.Length - from))).ConfigureAwait(false);
            }
        }

        /// <summary>Null when a piece is missing: the app was closed while it was being written.</summary>
        public async Task<byte[]> BytesAsync(OutboxEntry entry)
        {
            System.IO.MemoryStream all = new System.IO.MemoryStream();
            for (int n = 0; n < entry.Pieces; n++)
            {
                string piece = await _storage.ReadTextAsync(PieceName(entry.Id, n)).ConfigureAwait(false);   // one that fails to be read may be read later: thrown
                if (piece == null) return null;
                byte[] part = Convert.FromBase64String(piece);
                all.Write(part, 0, part.Length);
            }
            return all.Length == 0 ? null : all.ToArray();
        }

        // pieces whose message is no longer in the queue
        private async Task SweepAsync()
        {
            try
            {
                foreach (string name in (await _storage.ListAsync(PiecePrefix).ConfigureAwait(false)).ToList())
                {
                    int dot = name.LastIndexOf('.');
                    if (dot > PiecePrefix.Length && Find(NameCodec.Decode(name.Substring(PiecePrefix.Length, dot - PiecePrefix.Length))) != null) continue;
                    await _storage.DeleteAsync(name).ConfigureAwait(false);
                }
            }
            catch (Exception) { }   // tidying only: the next start tries again
        }

        public List<OutboxEntry> For(string chatJid)
        {
            lock (_gate) return _entries.Where(e => e.ChatJid == chatJid).OrderBy(e => e.Created).Select(Copy).ToList();
        }

        public OutboxEntry Find(string id)
        {
            lock (_gate)
            {
                OutboxEntry e = _entries.FirstOrDefault(x => x.Id == id);
                return e == null ? null : Copy(e);
            }
        }

        /// <summary>The replies given in an alert that did not get through and are still recent enough to make sense.</summary>
        public List<OutboxEntry> Due(long now, long maxAgeSeconds)
        {
            lock (_gate) return _entries.Where(e => e.Failed && (e.Auto && e.Tries < MaxTries && now - e.Created <= maxAgeSeconds || Goes(e, now))).OrderBy(e => e.Created).Select(Copy).ToList();
        }

        private static bool Goes(OutboxEntry e, long now) { return e.Typed && e.Tries < (e.MediaType == null ? MaxTries : MediaTries) && now - Math.Max(e.Created, e.Since) <= TypedSeconds; }

        /// <summary>True when that message will still be tried without a touch.</summary>
        public bool WillGo(string id, long now)
        {
            lock (_gate) { OutboxEntry e = _entries.FirstOrDefault(x => x.Id == id); return e != null && Goes(e, now); }
        }

        /// <summary>
        /// A try begins. It is counted now and not when it fails: one that takes the app down with it must not be tried for ever.
        /// False when the message is no longer in the queue (given up meanwhile).
        /// </summary>
        public async Task<bool> BeginAsync(string id)
        {
            lock (_gate)
            {
                OutboxEntry e = _entries.FirstOrDefault(x => x.Id == id);
                if (e == null) return false;
                e.Failed = false;
                e.Tries++;
            }
            await SaveAsync().ConfigureAwait(false);
            return true;
        }

        private const int MaxTries = 30, MediaTries = 8;
        private const long TypedSeconds = 24 * 60 * 60;

        /// <summary>WhatsApp refused it, or its file is gone: it waits for a touch.</summary>
        public Task StopAsync(string id)
        {
            lock (_gate)
            {
                OutboxEntry e = _entries.FirstOrDefault(x => x.Id == id);
                if (e == null) return Task.FromResult(true);
                e.Failed = true;
                e.Auto = e.Typed = false;
            }
            return SaveAsync();
        }

        /// <summary>Touched to go again: from here on it is tried as when it was new.</summary>
        public Task AgainAsync(string id, long now)
        {
            lock (_gate)
            {
                OutboxEntry e = _entries.FirstOrDefault(x => x.Id == id);
                if (e == null) return Task.FromResult(true);
                e.Typed = true;
                e.Tries = 0;
                e.Since = now;
            }
            return SaveAsync();
        }

        public Task AddAsync(OutboxEntry entry)
        {
            lock (_gate)
            {
                _entries.RemoveAll(x => x.Id == entry.Id);
                _entries.Add(Copy(entry));
            }
            return SaveAsync();
        }

        public Task MarkAsync(string id, bool failed)
        {
            lock (_gate)
            {
                OutboxEntry e = _entries.FirstOrDefault(x => x.Id == id);
                if (e == null) return Task.FromResult(true);
                e.Failed = failed;
            }
            return SaveAsync();
        }

        public async Task RemoveAsync(string id)
        {
            OutboxEntry e = Find(id);
            if (e == null) return;
            lock (_gate) _entries.RemoveAll(x => x.Id == id);
            await SaveAsync().ConfigureAwait(false);
            for (int n = 0; n < e.Pieces; n++)
            {
                try { await _storage.DeleteAsync(PieceName(id, n)).ConfigureAwait(false); }
                catch (Exception) { }   // swept at the next start
            }
        }

        public string Draft(string chatJid)
        {
            lock (_gate)
            {
                string text;
                return chatJid != null && _drafts.TryGetValue(chatJid, out text) ? text : null;
            }
        }

        public Task SetDraftAsync(string chatJid, string text)
        {
            if (string.IsNullOrEmpty(chatJid)) return Task.FromResult(true);
            lock (_gate)
            {
                string old;
                _drafts.TryGetValue(chatJid, out old);
                if (string.IsNullOrWhiteSpace(text))
                {
                    if (!_drafts.Remove(chatJid)) return Task.FromResult(true);
                }
                else
                {
                    if (old == text) return Task.FromResult(true);
                    _drafts[chatJid] = text;
                }
            }
            return Task.Run(() => SaveAsync());   // the whole file is written: not on the thread that is being typed on
        }

        public async Task ClearAsync()
        {
            await _writeGate.WaitAsync().ConfigureAwait(false);   // a write on its way must not bring the file back
            try
            {
                lock (_gate) { _entries.Clear(); _drafts.Clear(); }
                _unreadable = false;
                await _storage.DeleteAsync(FileName).ConfigureAwait(false);
            }
            finally { _writeGate.Release(); }
            await SweepAsync().ConfigureAwait(false);   // the bytes that waited, too
        }

        /// <summary>False when the last change is only in memory (a full phone): nothing may be promised for later.</summary>
        public bool Safe { get; private set; } = true;

        // written whole, one write at a time; the snapshot is taken inside the gate so an older one never lands last
        private async Task SaveAsync()
        {
            if (_unreadable) { Safe = false; return; }
            await _writeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                string json;
                lock (_gate) json = JsonConvert.SerializeObject(new Dto { Entries = _entries.Select(Copy).ToList(), Drafts = new Dictionary<string, string>(_drafts) });
                await _storage.WriteTextAsync(FileName, json).ConfigureAwait(false);
                Safe = true;
            }
            catch (Exception) { Safe = false; /* kept in memory; the next change writes it again */ }
            finally { _writeGate.Release(); }
        }

        private static OutboxEntry Copy(OutboxEntry e)
        {
            return new OutboxEntry
            {
                Id = e.Id, ChatJid = e.ChatJid, Text = e.Text, QuotedId = e.QuotedId, QuotedSender = e.QuotedSender,
                QuotedText = e.QuotedText, QuotedFromMe = e.QuotedFromMe, Created = e.Created, Failed = e.Failed, Auto = e.Auto,
                Typed = e.Typed, Tries = e.Tries, Since = e.Since, MediaType = e.MediaType, Mime = e.Mime, FileName = e.FileName, Caption = e.Caption, Thumb = e.Thumb,
                Width = e.Width, Height = e.Height, Seconds = e.Seconds, Pieces = e.Pieces,
                Mentions = e.Mentions == null ? null : new List<string>(e.Mentions)
            };
        }
    }
}

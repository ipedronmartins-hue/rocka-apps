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
        public long Created { get; set; }
        public bool Failed { get; set; }
        /// <summary>Answered from an alert or from the Cortana: "enviar" was touched there and no page is open to touch again.</summary>
        public bool Auto { get; set; }
    }

    /// <summary>
    /// What waits to be sent, and the half-written drafts, kept on the phone (encrypted, like the messages) so leaving a
    /// conversation or closing the app loses nothing. What was interrupted comes back as "failed" and goes only when the person asks,
    /// except a reply given in an alert (Auto): that one is tried again by itself for a while, always with the same id.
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
            if (dto == null) return;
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
            lock (_gate) return _entries.Where(e => e.Auto && e.Failed && now - e.Created <= maxAgeSeconds).OrderBy(e => e.Created).Select(Copy).ToList();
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

        public Task RemoveAsync(string id)
        {
            lock (_gate)
            {
                if (_entries.RemoveAll(x => x.Id == id) == 0) return Task.FromResult(true);
            }
            return SaveAsync();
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
            return SaveAsync();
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
        }

        // written whole, one write at a time; the snapshot is taken inside the gate so an older one never lands last
        private async Task SaveAsync()
        {
            if (_unreadable) return;
            await _writeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                string json;
                lock (_gate) json = JsonConvert.SerializeObject(new Dto { Entries = _entries.Select(Copy).ToList(), Drafts = new Dictionary<string, string>(_drafts) });
                await _storage.WriteTextAsync(FileName, json).ConfigureAwait(false);
            }
            catch (Exception) { /* kept in memory; the next change writes it again */ }
            finally { _writeGate.Release(); }
        }

        private static OutboxEntry Copy(OutboxEntry e)
        {
            return new OutboxEntry
            {
                Id = e.Id, ChatJid = e.ChatJid, Text = e.Text, QuotedId = e.QuotedId, QuotedSender = e.QuotedSender,
                QuotedText = e.QuotedText, QuotedFromMe = e.QuotedFromMe, Created = e.Created, Failed = e.Failed, Auto = e.Auto
            };
        }
    }
}

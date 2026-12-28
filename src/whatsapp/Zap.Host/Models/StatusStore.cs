using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Zap.Host.Storage;

namespace Zap.Host.Models
{
    /// <summary>
    /// The status updates ("Estados") of the last 24 hours, apart from the conversations. Seeing one here tells nobody:
    /// no receipt is ever sent for them.
    /// </summary>
    public sealed class StatusStore
    {
        public const string Jid = "status@broadcast";
        private const string FileName = "statuses.json";
        private const long Day = 24 * 3600;
        private const int Most = 300;

        private readonly IStorage _storage;
        private readonly object _gate = new object();
        private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);
        private readonly List<ZapMessage> _items = new List<ZapMessage>();
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _sent = new Dictionary<string, List<string>>(StringComparer.Ordinal);    // own ones: to whom
        private readonly Dictionary<string, List<string>> _views = new Dictionary<string, List<string>>(StringComparer.Ordinal);   // own ones: who saw them
        private bool _loaded, _dirty;

        public StatusStore(IStorage storage)
        {
            if (storage == null) throw new ArgumentNullException("storage");
            _storage = storage;
        }

        /// <summary>One arrived, was taken back or was seen.</summary>
        public event Action Changed;

        private sealed class Dto
        {
            public List<ZapMessage> Items { get; set; }
            public List<string> Seen { get; set; }
            public Dictionary<string, List<string>> Sent { get; set; }
            public Dictionary<string, List<string>> Views { get; set; }
        }

        /// <summary>To whom one of our own goes, so that taking it back reaches the same people.</summary>
        public void SentTo(string id, IList<string> people) { lock (_gate) { _sent[id] = people.ToList(); _dirty = true; } }

        /// <summary>Null: published on another device.</summary>
        public List<string> ReachedBy(string id) { lock (_gate) { List<string> all; return _sent.TryGetValue(id, out all) ? all.ToList() : null; } }

        /// <summary>That person saw one of our own.</summary>
        public void SeenBy(string id, string person)
        {
            lock (_gate)
            {
                if (string.IsNullOrEmpty(id) || !_items.Any(m => m.Id == id && m.FromMe)) return;
                List<string> all;
                if (!_views.TryGetValue(id, out all)) _views[id] = all = new List<string>();
                if (all.Contains(person)) return;
                all.Add(person);
                _dirty = true;
            }
            Tell();
        }

        public List<string> Viewers(string id) { lock (_gate) { List<string> all; return _views.TryGetValue(id, out all) ? all.ToList() : new List<string>(); } }

        public async Task LoadAsync()
        {
            Dto dto = null;
            try
            {
                string json = await _storage.ReadTextAsync(FileName).ConfigureAwait(false);
                if (json != null) dto = JsonConvert.DeserializeObject<Dto>(json);
            }
            catch (Exception) { }   // they last a day: what cannot be read is let go
            lock (_gate)
            {
                _loaded = true;
                if (dto == null) return;
                foreach (string id in (dto.Sent ?? new Dictionary<string, List<string>>()).Keys.ToList())
                    if (dto.Items == null || !dto.Items.Any(m => m != null && m.Id == id)) dto.Sent.Remove(id);   // their day is over
                foreach (ZapMessage m in dto.Items ?? new List<ZapMessage>())
                    if (m != null && !string.IsNullOrEmpty(m.Id) && !_items.Any(x => x.Id == m.Id)) _items.Add(m);
                foreach (string id in dto.Seen ?? new List<string>()) if (id != null) _seen.Add(id);
                foreach (KeyValuePair<string, List<string>> p in dto.Sent ?? new Dictionary<string, List<string>>()) if (p.Value != null && !_sent.ContainsKey(p.Key)) _sent[p.Key] = p.Value;
                foreach (KeyValuePair<string, List<string>> p in dto.Views ?? new Dictionary<string, List<string>>()) if (p.Value != null && !_views.ContainsKey(p.Key)) _views[p.Key] = p.Value;
            }
        }

        /// <summary>True when it is new and still within its day.</summary>
        public bool Add(ZapMessage message, long now)
        {
            if (message == null || string.IsNullOrEmpty(message.Id) || string.IsNullOrEmpty(message.SenderJid) || message.Timestamp < now - Day) return false;
            lock (_gate)
            {
                if (_items.Any(m => m.Id == message.Id)) return false;
                _items.Add(message);
                TrimLocked(now);
                _dirty = true;
            }
            Tell();
            return true;
        }

        /// <summary>Taken back by who posted it, and only by them.</summary>
        public void Remove(string id, string senderJid)
        {
            int gone;
            lock (_gate)
            {
                gone = _items.RemoveAll(m => m.Id == id && m.SenderJid == senderJid);
                if (gone > 0) { _sent.Remove(id); _dirty = true; }
            }
            if (gone > 0) Tell();
        }

        public void MarkSeen(string id)
        {
            lock (_gate)
            {
                if (string.IsNullOrEmpty(id) || !_seen.Add(id)) return;
                _dirty = true;
            }
            Tell();
        }

        public bool IsSeen(string id) { lock (_gate) return _seen.Contains(id); }

        /// <summary>Each person's updates, oldest first; the person who posted last comes first, those with something unseen on top.</summary>
        public List<List<ZapMessage>> ByPerson(long now)
        {
            lock (_gate)
            {
                TrimLocked(now);
                return _items.GroupBy(m => m.SenderJid)
                    .Select(g => g.OrderBy(m => m.Timestamp).ToList())
                    .OrderByDescending(g => g.Any(m => !m.FromMe && !_seen.Contains(m.Id)))
                    .ThenByDescending(g => g[g.Count - 1].Timestamp).ToList();
            }
        }

        private void TrimLocked(long now)
        {
            _items.RemoveAll(m => m.Timestamp < now - Day);
            if (_items.Count > Most) { _items.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp)); _items.RemoveRange(0, _items.Count - Most); }
            if (_seen.Count > 0) _seen.RemoveWhere(id => !_items.Any(m => m.Id == id));
            foreach (string id in _views.Keys.Where(k => !_items.Any(m => m.Id == k)).ToList()) _views.Remove(id);
        }

        private void Tell()
        {
            Task save = FlushAsync();
            Action handler = Changed;
            if (handler != null) handler();
        }

        public async Task FlushAsync()
        {
            await _writeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                while (true)
                {
                    Dto dto;
                    lock (_gate)
                    {
                        if (!_dirty || !_loaded) return;
                        _dirty = false;
                        dto = new Dto { Items = _items.ToList(), Seen = _seen.ToList(), Sent = _sent.ToDictionary(p => p.Key, p => p.Value.ToList()), Views = _views.ToDictionary(p => p.Key, p => p.Value.ToList()) };
                    }
                    await _storage.WriteTextAsync(FileName, JsonConvert.SerializeObject(dto)).ConfigureAwait(false);
                }
            }
            catch (Exception) { lock (_gate) _dirty = true; }   // tried again with the next change
            finally { _writeGate.Release(); }
        }

        public async Task ClearAsync()
        {
            await _writeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                lock (_gate) { _items.Clear(); _seen.Clear(); _sent.Clear(); _views.Clear(); _dirty = false; }
                await _storage.WriteTextAsync(FileName, JsonConvert.SerializeObject(new Dto { Items = new List<ZapMessage>(), Seen = new List<string>() })).ConfigureAwait(false);
            }
            finally { _writeGate.Release(); }
        }
    }
}

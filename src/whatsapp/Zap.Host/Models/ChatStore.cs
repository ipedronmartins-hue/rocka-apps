using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Zap.Host.Storage;

namespace Zap.Host.Models
{
    /// <summary>
    /// Conversas e mensagens guardadas no telemovel (cifradas pelo <see cref="IStorage"/>): so as ultimas
    /// <see cref="MaxMessagesPerChat"/> de cada conversa. Gravar e adiado um pouco para nao escrever a cada mensagem.
    /// </summary>
    public sealed class ChatStore
    {
        public const int MaxMessagesPerChat = 800;

        private const string IndexFile = "chats.json";
        private const string MessagesPrefix = "msgs.";
        // messages of a conversation whose file cannot be read right now: kept apart, never written over the unreadable file
        private const string ExtraPrefix = "extra.";
        private static readonly TimeSpan RetryRead = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1.5);

        private readonly IStorage _storage;
        private readonly object _gate = new object();
        private readonly Dictionary<string, ZapChat> _chats = new Dictionary<string, ZapChat>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ZapMessage>> _messages = new Dictionary<string, List<ZapMessage>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.Ordinal);   // nome da agenda ou do grupo
        private readonly Dictionary<string, string> _notify = new Dictionary<string, string>(StringComparer.Ordinal);  // nome que a pessoa usa
        private readonly Dictionary<string, string> _alias = new Dictionary<string, string>(StringComparer.Ordinal);   // jid -> numero de telefone (jid)
        private readonly Dictionary<string, int> _colors = new Dictionary<string, int>(StringComparer.Ordinal);       // pessoa/grupo -> numero da cor
        // As mensagens de uma conversa so se leem do disco quando alguem as pede, e as menos usadas voltam a sair da memoria:
        // com centenas de conversas e fotos, ler tudo ao arrancar enchia a memoria de um telemovel de 1 GB.
        private const int KeepLoaded = 6;
        private readonly HashSet<string> _stored = new HashSet<string>(StringComparer.Ordinal);       // conversas com ficheiro de mensagens
        private readonly Dictionary<string, long> _touchedAt = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly HashSet<string> _extra = new HashSet<string>(StringComparer.Ordinal);        // conversations with a side file
        private readonly Dictionary<string, DateTime> _unreadable = new Dictionary<string, DateTime>(StringComparer.Ordinal);   // jid -> last failed read
        private readonly HashSet<string> _merged = new HashSet<string>(StringComparer.Ordinal);       // side file read and joined: may go
        private readonly HashSet<string> _badExtra = new HashSet<string>(StringComparer.Ordinal);     // side file that cannot be read: not written over
        private readonly System.Threading.SemaphoreSlim _flushGate = new System.Threading.SemaphoreSlim(1, 1);   // writes never overlap

        private bool TryMessagesLocked(string jid, out List<ZapMessage> list)
        {
            _touchedAt[jid] = DateTime.UtcNow.Ticks;
            DateTime failed;
            bool wasUnreadable = _unreadable.TryGetValue(jid, out failed);
            bool cached = _messages.TryGetValue(jid, out list);
            if (cached && (!wasUnreadable || DateTime.UtcNow - failed < RetryRead)) return true;
            if (!cached && !_stored.Contains(jid) && !_extra.Contains(jid)) return false;

            bool error = false;
            List<ZapMessage> main = _stored.Contains(jid) ? ReadMessagesFile(MessagesPrefix, jid, out error) : null;
            if (error)
            {
                // The file is there but cannot be read: it stays as it is. What arrives meanwhile goes to the side list
                // (and the side file), and the main file is tried again later.
                _unreadable[jid] = DateTime.UtcNow;
                if (cached) return true;
                bool extraError = false;
                list = _extra.Contains(jid) ? ReadMessagesFile(ExtraPrefix, jid, out extraError) : null;
                if (extraError) { _badExtra.Add(jid); return false; }
                _badExtra.Remove(jid);
                if (list == null) list = new List<ZapMessage>();
                _messages[jid] = list;
                return true;
            }
            if (main == null) _stored.Remove(jid);
            _unreadable.Remove(jid);

            List<ZapMessage> side = cached ? list : null;
            if (side == null && _extra.Contains(jid))
            {
                bool extraError;
                side = ReadMessagesFile(ExtraPrefix, jid, out extraError);
                if (extraError) _badExtra.Add(jid);
            }
            if (main == null && side == null) { _messages.Remove(jid); return false; }
            if (side != null)
            {
                if (main == null) main = new List<ZapMessage>();
                foreach (ZapMessage m in side)
                    if (!main.Any(x => x.Id == m.Id && x.FromMe == m.FromMe)) main.Add(m);
                main.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
                while (main.Count > MaxMessagesPerChat) main.RemoveAt(0);
                _dirtyMessages.Add(jid);   // merged: written to the main file, then the side file goes
                _merged.Add(jid);
                _badExtra.Remove(jid);
            }
            list = main;
            _messages[jid] = list;
            return true;
        }

        // a leitura corre noutra linha: quem chama pode ser a da interface, e o armazenamento nao deve esperar por ela
        // null with error=false: there is nothing there. error=true: it is there and could not be read.
        private List<ZapMessage> ReadMessagesFile(string prefix, string jid, out bool error)
        {
            error = false;
            try
            {
                string name = prefix + NameCodec.Encode(jid);
                string text = Task.Run(() => _storage.ReadTextAsync(name)).GetAwaiter().GetResult();
                if (text == null) return null;
                List<ZapMessage> list = JsonConvert.DeserializeObject<List<ZapMessage>>(text);
                if (list == null) error = true;   // an empty or half-written file: not the same as no file
                return list;
            }
            catch (Exception) { error = true; return null; }
        }

        // depois de gravar: as conversas alem das mais recentes saem da memoria (as que tem mudancas por gravar ficam)
        private void EvictLocked()
        {
            while (_messages.Count > KeepLoaded)
            {
                string victim = null;
                long oldest = long.MaxValue;
                foreach (string k in _messages.Keys)
                {
                    if (_dirtyMessages.Contains(k)) continue;
                    long t;
                    _touchedAt.TryGetValue(k, out t);
                    if (t < oldest) { oldest = t; victim = k; }
                }
                if (victim == null) break;
                _messages.Remove(victim);
            }
        }

        // conversas apagadas -> segundos Unix do momento em que foram apagadas: o que e mais antigo que isso nao as traz de volta
        private readonly Dictionary<string, long> _deleted = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly HashSet<string> _dirtyMessages = new HashSet<string>(StringComparer.Ordinal);
        private bool _dirtyIndex;
        private bool _saveScheduled;
        private int _suspended;
        private bool _changedWhileSuspended;

        public ChatStore(IStorage storage)
        {
            if (storage == null) throw new ArgumentNullException("storage");
            _storage = storage;
        }

        public event Action Changed;

        // ---- leitura ----

        // A mesma pessoa pode chegar por dois enderecos: o numero (@s.whatsapp.net) e um identificador interno (@lid).
        // O WhatsApp diz-nos a equivalencia (alias lid -> numero); a conversa e o numero, e tudo o que for da mesma pessoa junta-se nela.
        private string Canon(string jid)
        {
            string phone;
            return jid != null && _alias.TryGetValue(jid, out phone) && !string.IsNullOrEmpty(phone) ? phone : jid;
        }

        private List<string> MembersLocked(string canon)
        {
            List<string> members = new List<string>();
            foreach (string key in _chats.Keys)
            {
                if (Canon(key) == canon) members.Add(key);
            }
            return members;
        }

        public IList<ZapChat> GetChats(bool includeArchived = false)
        {
            lock (_gate)
            {
                List<ZapChat> merged = new List<ZapChat>();
                foreach (IGrouping<string, ZapChat> group in _chats.Values.GroupBy(c => Canon(c.Jid)))
                {
                    List<ZapChat> parts = group.ToList();
                    if (parts.Count == 1 && parts[0].Jid == group.Key)
                    {
                        merged.Add(parts[0]);
                        continue;
                    }

                    ZapChat newest = parts.OrderByDescending(p => p.LastTimestamp).First();
                    ZapChat chat = new ZapChat
                    {
                        Jid = group.Key,
                        Name = parts.Select(p => p.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
                        LastText = newest.LastText,
                        LastTimestamp = newest.LastTimestamp,
                        Unread = parts.Sum(p => p.Unread),
                        IsGroup = parts.Any(p => p.IsGroup),
                        Archived = parts.All(p => p.Archived),
                        Pinned = parts.Any(p => p.Pinned),
                        Timer = parts.Max(p => p.Timer)
                    };
                    merged.Add(chat);
                }

                return merged
                    .Where(c => includeArchived || !c.Archived)
                    .OrderByDescending(c => c.Pinned)
                    .ThenByDescending(c => c.LastTimestamp)
                    .ToList();
            }
        }

        /// <summary>Fixa (ou desafixa) a conversa no topo da lista. So vale neste telemovel: nao se escreve nada no WhatsApp.</summary>
        public void SetPinned(string jid, bool pinned)
        {
            lock (_gate)
            {
                foreach (string key in MembersLocked(Canon(jid))) { _chats[key].Pinned = pinned; _chats[key].LocalPrefs = true; }
                _dirtyIndex = true;
            }
            Touched();
        }

        /// <summary>Arquiva (ou desarquiva) a conversa: sai da lista principal. So vale neste telemovel.</summary>
        public void SetArchived(string jid, bool archived)
        {
            lock (_gate)
            {
                foreach (string key in MembersLocked(Canon(jid)))
                {
                    _chats[key].Archived = archived;
                    _chats[key].LocalPrefs = true;
                    if (archived) _chats[key].Pinned = false;   // arquivar tira o alfinete, como no WhatsApp
                }
                _dirtyIndex = true;
            }
            Touched();
        }

        /// <summary>Um numero estavel por conversa (atribuido a primeira vez que se pergunta): a app escolhe a cor do bloco com ele.</summary>
        public int ColorSlot(string jid)
        {
            lock (_gate)
            {
                string key = Canon(jid);
                int slot;
                if (_colors.TryGetValue(key, out slot)) return slot;
                slot = _colors.Count;
                _colors[key] = slot;
                _dirtyIndex = true;   // grava-se com o resto; nao e uma mudanca visivel, por isso nao dispara Changed
                return slot;
            }
        }

        public int Count
        {
            get { lock (_gate) { return _chats.Count; } }
        }

        public ZapChat GetChat(string jid)
        {
            lock (_gate)
            {
                ZapChat chat;
                return _chats.TryGetValue(jid, out chat) ? chat : null;
            }
        }

        /// <summary>The messages of one conversation to look through once: nothing read for this stays in memory, and nothing is changed.</summary>
        public IList<ZapMessage> Peek(string jid)
        {
            List<ZapMessage> all = new List<ZapMessage>();
            List<string[]> files = new List<string[]>();
            lock (_gate)
            {
                List<string> members = MembersLocked(Canon(jid));
                if (!members.Contains(jid)) members.Add(jid);
                foreach (string member in members)
                {
                    List<ZapMessage> list;
                    if (_messages.TryGetValue(member, out list)) { all.AddRange(list); continue; }
                    if (_stored.Contains(member)) files.Add(new[] { MessagesPrefix, member });
                    if (_extra.Contains(member)) files.Add(new[] { ExtraPrefix, member });
                }
            }
            // the disk is read with nothing held, so the page never waits for a search; a file being replaced meanwhile is left out this time
            foreach (string[] f in files)
            {
                bool error;
                List<ZapMessage> list = ReadMessagesFile(f[0], f[1], out error);
                if (list != null) all.AddRange(list);
            }
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            long now = NowSeconds();
            all = all.Where(m => m != null && (m.Expires <= 0 || m.Expires > now) && seen.Add(m.Id + "|" + m.FromMe)).ToList();
            all.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
            return all;
        }

        /// <summary>Messages that ran out of time and were taken away (their ids): what was kept of them goes too. Any thread.</summary>
        public static Action<IList<string>> Expired;

        /// <summary>Takes away what was meant to disappear by now, from one conversation. The list line follows.</summary>
        public void DropExpired(string jid)
        {
            List<string> gone = new List<string>();
            lock (_gate)
            {
                long now = NowSeconds();
                List<string> members = MembersLocked(Canon(jid));
                if (!members.Contains(jid)) members.Add(jid);
                foreach (string member in members)
                {
                    List<ZapMessage> list;
                    if (!TryMessagesLocked(member, out list)) continue;
                    int before = gone.Count;
                    ZapChat chat;
                    _chats.TryGetValue(member, out chat);
                    for (int i = list.Count - 1; i >= 0; i--)
                        if (list[i].Expires > 0 && list[i].Expires <= now) { gone.Add(list[i].Id); list.RemoveAt(i); }
                    long next = list.Where(x => x.Expires > 0).Select(x => x.Expires).DefaultIfEmpty(0).Min();
                    if (chat != null && chat.NextExpiry != next) { chat.NextExpiry = next; _dirtyIndex = true; }
                    if (gone.Count == before) continue;
                    _dirtyMessages.Add(member);
                    if (chat != null) { chat.LastText = list.Count == 0 ? string.Empty : list[list.Count - 1].Text; _dirtyIndex = true; }
                }
            }
            if (gone.Count == 0) return;
            Action<IList<string>> told = Expired;
            if (told != null) told(gone);
            Touched();
        }

        /// <summary>Takes away what ran out in every conversation. Only the ones with something due are opened, and none is kept in memory for it.</summary>
        public void Sweep()
        {
            List<string> due;
            long now = NowSeconds();
            lock (_gate) due = _chats.Values.Where(c => c.NextExpiry > 0 && c.NextExpiry <= now).Select(c => c.Jid).ToList();
            foreach (string jid in due)
            {
                DropExpired(jid);
                lock (_gate) EvictLocked();
            }
        }

        /// <summary>Seconds a message lives in this conversation (0: for ever).</summary>
        public int TimerOf(string jid)
        {
            lock (_gate)
            {
                int most = 0;
                ZapChat chat;
                foreach (string member in MembersLocked(Canon(jid))) if (_chats.TryGetValue(member, out chat)) most = Math.Max(most, chat.Timer);
                return most;
            }
        }

        /// <summary>Set for every address of the same person, so none keeps an old value.</summary>
        public void SetTimer(string jid, int seconds, long said = 0)
        {
            if (string.IsNullOrEmpty(jid)) return;
            if (seconds < 0) seconds = 0;
            bool changed = false;
            lock (_gate)
            {
                foreach (string member in MembersLocked(Canon(jid)))
                {
                    ZapChat chat = _chats[member];
                    if (said > 0 && said < chat.TimerAt) continue;   // from before the last change
                    if (chat.Timer == seconds) continue;
                    chat.Timer = seconds;
                    chat.TimerAt = said > 0 ? said : NowSeconds();
                    changed = _dirtyIndex = true;
                }
            }
            if (changed) Touched();
        }

        /// <summary>True when both addresses are the same conversation (a number and its inner identifier).</summary>
        public bool Same(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            lock (_gate) return Canon(a) == Canon(b);
        }

        /// <summary>The address a conversation goes by: the phone number when it is known.</summary>
        public string MainJid(string jid) { lock (_gate) return Canon(jid); }

        private static readonly System.Text.RegularExpressions.Regex At = new System.Text.RegularExpressions.Regex(@"(?<![\w@])@(\d{6,20})(?!\d)");

        /// <summary>A text as people read it: "@351912345678" (how a mention travels) with the person's name, between the marks given.</summary>
        public string WithNames(string text, string[] me, string you = "tu", string open = "", string close = "")
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('@') < 0) return text;
            return At.Replace(text, m =>
            {
                string user = m.Groups[1].Value;
                foreach (string server in new[] { "@lid", "@s.whatsapp.net" })
                {
                    string jid = user + server;
                    if (me != null && me.Contains(jid)) return open + "@" + you + close;
                    string name = DisplayName(jid);
                    if (!string.IsNullOrEmpty(name) && name != FormatJid(jid) && name != "Contacto") return open + "@" + name + close;
                }
                return m.Value;
            });
        }

        public IList<ZapMessage> GetMessages(string jid)
        {
            DropExpired(jid);
            lock (_gate)
            {
                // todas as mensagens da mesma pessoa, venham por onde vierem, sem repetidas, por ordem
                List<ZapMessage> all = new List<ZapMessage>();
                HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                List<string> members = MembersLocked(Canon(jid));
                if (!members.Contains(jid)) members.Add(jid);
                foreach (string member in members)
                {
                    List<ZapMessage> list;
                    if (!TryMessagesLocked(member, out list)) continue;
                    foreach (ZapMessage m in list)
                    {
                        if (seen.Add(m.Id + "|" + m.FromMe)) all.Add(m);
                    }
                }
                all.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
                return all;
            }
        }

        /// <summary>
        /// The people of the address book as WhatsApp knows them: phone-number JID, the name saved in the main phone, and the LID
        /// the same person goes by (null if unknown). For the phone's People app.
        /// </summary>
        public List<string[]> AddressBook()
        {
            lock (_gate)
            {
                var lidOf = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, string> a in _alias) if (a.Key.EndsWith("@lid", StringComparison.Ordinal)) lidOf[a.Value] = a.Key;
                var list = new List<string[]>();
                foreach (KeyValuePair<string, string> n in _names)
                {
                    if (!n.Key.EndsWith("@s.whatsapp.net", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(n.Value)) continue;
                    string lid;
                    lidOf.TryGetValue(n.Key, out lid);
                    list.Add(new[] { n.Key, n.Value.Trim(), lid });
                }
                return list;
            }
        }

        /// <summary>
        /// The people with a saved name, each once: address (the number when it is known) and name, by name. Groups are not in it.
        /// </summary>
        public List<string[]> Contacts()
        {
            var all = new Dictionary<string, string>(StringComparer.Ordinal);
            lock (_gate)
            {
                foreach (KeyValuePair<string, string> n in _names)
                {
                    if (string.IsNullOrWhiteSpace(n.Value) || !(n.Key.EndsWith("@s.whatsapp.net", StringComparison.Ordinal) || n.Key.EndsWith("@lid", StringComparison.Ordinal))) continue;
                    string main = Canon(n.Key);
                    if (!all.ContainsKey(main) || main == n.Key) all[main] = n.Value.Trim();
                }
            }
            return all.OrderBy(p => p.Value, StringComparer.CurrentCultureIgnoreCase).Select(p => new[] { p.Key, p.Value }).ToList();
        }

        /// <summary>Takes one message out as if it had never been here: it was shown before it was known that it did not go.</summary>
        public void Forget(string chatJid, string messageId)
        {
            if (Mutate(chatJid, messageId, m => { m.Expires = 1; return true; })) DropExpired(chatJid);
        }

        /// <summary>O nome a mostrar: agenda, depois o nome que a pessoa usa, depois o numero.</summary>
        public string DisplayName(string jid)
        {
            lock (_gate)
            {
                string name;
                ZapChat chat;
                if (_chats.TryGetValue(jid, out chat) && !string.IsNullOrWhiteSpace(chat.Name)) return chat.Name;
                foreach (string member in MembersLocked(Canon(jid)))
                {
                    if (_chats.TryGetValue(member, out chat) && !string.IsNullOrWhiteSpace(chat.Name)) return chat.Name;
                }
                if (_names.TryGetValue(jid, out name) && !string.IsNullOrWhiteSpace(name)) return name;

                string phone;
                if (_alias.TryGetValue(jid, out phone))
                {
                    if (_names.TryGetValue(phone, out name) && !string.IsNullOrWhiteSpace(name)) return name;
                    if (_notify.TryGetValue(phone, out name) && !string.IsNullOrWhiteSpace(name)) return name;
                }
                if (_notify.TryGetValue(jid, out name) && !string.IsNullOrWhiteSpace(name)) return name;

                return FormatJid(phone ?? jid);
            }
        }

        /// <summary>Formata um jid de pessoa como "+351912345678"; para grupos devolve "Grupo".</summary>
        public static string FormatJid(string jid)
        {
            if (string.IsNullOrEmpty(jid)) return "?";
            if (jid.EndsWith("@g.us", StringComparison.Ordinal)) return "Grupo";
            if (jid.EndsWith("@broadcast", StringComparison.Ordinal)) return "Difusao";
            if (jid.EndsWith("@lid", StringComparison.Ordinal)) return "Contacto";
            string user = jid;
            int at = user.IndexOf('@');
            if (at > 0) user = user.Substring(0, at);
            int colon = user.IndexOf(':');
            if (colon > 0) user = user.Substring(0, colon);
            return user.Length > 0 && user.All(char.IsDigit) ? "+" + user : user;
        }

        // ---- escrita ----

        public void SetName(string jid, string name)
        {
            if (string.IsNullOrWhiteSpace(jid) || string.IsNullOrWhiteSpace(name)) return;
            lock (_gate)
            {
                _names[jid] = name;
                ZapChat chat;
                if (_chats.TryGetValue(jid, out chat) && string.IsNullOrWhiteSpace(chat.Name)) chat.Name = name;
                _dirtyIndex = true;
            }
            Touched();
        }

        public void SetNotify(string jid, string name)
        {
            if (string.IsNullOrWhiteSpace(jid) || string.IsNullOrWhiteSpace(name) || name == "~") return;
            lock (_gate)
            {
                _notify[jid] = name;
                _dirtyIndex = true;
            }
            Touched();
        }

        public void SetAlias(string jid, string phoneJid)
        {
            if (string.IsNullOrWhiteSpace(jid) || string.IsNullOrWhiteSpace(phoneJid) || jid == phoneJid) return;
            lock (_gate)
            {
                _alias[jid] = phoneJid;
                _dirtyIndex = true;
            }
            Touched();
        }

        private static long NowSeconds()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        // apagada e sem nada de novo desde entao?
        private bool IsDeletedLocked(string jid)
        {
            long at;
            return _deleted.TryGetValue(jid, out at) || _deleted.TryGetValue(Canon(jid), out at);
        }

        public void UpsertChat(string jid, Action<ZapChat> apply)
        {
            if (string.IsNullOrEmpty(jid) || jid == "status@broadcast") return;
            lock (_gate)
            {
                // a sincronizacao do historico fala de conversas que a pessoa ja apagou: ficam apagadas ate chegar uma mensagem nova
                if (IsDeletedLocked(jid)) return;
                ZapChat chat;
                if (!_chats.TryGetValue(jid, out chat))
                {
                    chat = new ZapChat { Jid = jid, IsGroup = jid.EndsWith("@g.us", StringComparison.Ordinal) };
                    _chats[jid] = chat;
                }
                apply(chat);
                _dirtyIndex = true;
            }
            Touched();
        }

        /// <summary>Acrescenta (ou ignora se ja existe) uma mensagem. Devolve true se for nova.</summary>
        public bool AddMessage(ZapMessage message, bool countUnread)
        {
            if (message == null || string.IsNullOrEmpty(message.ChatJid) || message.ChatJid == "status@broadcast") return false;

            lock (_gate)
            {
                long deletedAt;
                if (_deleted.TryGetValue(message.ChatJid, out deletedAt) || _deleted.TryGetValue(Canon(message.ChatJid), out deletedAt))
                {
                    // o historico antigo nao ressuscita a conversa; uma mensagem mais nova sim
                    if (message.Timestamp <= deletedAt) return false;
                    _deleted.Remove(message.ChatJid);
                    _deleted.Remove(Canon(message.ChatJid));
                }

                List<ZapMessage> list;
                if (!TryMessagesLocked(message.ChatJid, out list))
                {
                    list = new List<ZapMessage>();
                    _messages[message.ChatJid] = list;
                }

                if (list.Any(m => m.Id == message.Id && m.FromMe == message.FromMe)) return false;

                list.Add(message);
                list.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
                while (list.Count > MaxMessagesPerChat) list.RemoveAt(0);
                _dirtyMessages.Add(message.ChatJid);

                ZapChat chat;
                if (!_chats.TryGetValue(message.ChatJid, out chat))
                {
                    chat = new ZapChat { Jid = message.ChatJid, IsGroup = message.ChatJid.EndsWith("@g.us", StringComparison.Ordinal) };
                    _chats[message.ChatJid] = chat;
                }

                if (message.Expires > 0 && (chat.NextExpiry == 0 || message.Expires < chat.NextExpiry)) chat.NextExpiry = message.Expires;
                if (message.Timestamp >= chat.LastTimestamp)
                {
                    chat.LastTimestamp = message.Timestamp;
                    chat.LastText = message.Text;
                }
                if (countUnread && !message.FromMe) chat.Unread++;
                _dirtyIndex = true;
            }
            Touched();
            return true;
        }

        /// <summary>
        /// Muda uma mensagem ja guardada (reacao, edicao, apagada para todos). <paramref name="change"/> devolve true se mexeu
        /// nela. Devolve true se alguma mudou; uma mensagem que nao esta ca (antiga, conversa apagada) e ignorada.
        /// </summary>
        public bool Mutate(string chatJid, string messageId, Func<ZapMessage, bool> change)
        {
            if (string.IsNullOrEmpty(chatJid) || string.IsNullOrEmpty(messageId) || change == null) return false;
            bool changed = false;
            lock (_gate)
            {
                List<string> members = MembersLocked(Canon(chatJid));
                if (!members.Contains(chatJid)) members.Add(chatJid);
                foreach (string member in members)
                {
                    List<ZapMessage> list;
                    if (!TryMessagesLocked(member, out list)) continue;
                    ZapMessage m = list.LastOrDefault(x => x.Id == messageId);
                    if (m == null || !change(m)) continue;
                    _dirtyMessages.Add(member);
                    changed = true;

                    // se era a ultima, a lista de conversas mostra o texto novo
                    ZapChat chat;
                    if (list[list.Count - 1] == m && _chats.TryGetValue(member, out chat) && chat.LastText != m.Text)
                    {
                        chat.LastText = m.Text;
                        _dirtyIndex = true;
                    }
                }
            }
            if (changed) Touched();
            return changed;
        }

        public void UpdateStatus(string chatJid, string messageId, string status)
        {
            bool changed = false;
            lock (_gate)
            {
                // a mensagem pode estar guardada sob qualquer dos enderecos da mesma pessoa
                List<string> members = MembersLocked(Canon(chatJid));
                if (!members.Contains(chatJid)) members.Add(chatJid);
                foreach (string member in members)
                {
                    List<ZapMessage> list;
                    if (!TryMessagesLocked(member, out list)) continue;
                    ZapMessage m = list.LastOrDefault(x => x.Id == messageId && x.FromMe);
                    if (m == null) continue;

                    // o estado so avanca: enviada -> entregue -> lida (um aviso atrasado nunca o faz recuar)
                    if (Rank(status) > Rank(m.Status))
                    {
                        m.Status = status;
                        _dirtyMessages.Add(member);
                        changed = true;
                    }
                }
            }
            if (changed) Touched();
        }

        private static int Rank(string status)
        {
            switch (status)
            {
                case "lida": return 3;
                case "entregue": return 2;
                case "enviada": return 1;
                default: return 0;   // nulo, "enviando", "falhou"
            }
        }

        /// <summary>
        /// As mensagens recebidas ao vivo e ainda sem recibo de leitura (ate 3 dias): marca-as como tratadas e devolve-as,
        /// para se enviar o recibo uma so vez. O historico e as mensagens antigas nunca geram recibos.
        /// </summary>
        public List<ZapMessage> TakeUnreadIncoming(string jid)
        {
            List<ZapMessage> result = new List<ZapMessage>();
            long cutoff = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds - 3 * 24 * 3600;
            lock (_gate)
            {
                List<string> members = MembersLocked(Canon(jid));
                if (!members.Contains(jid)) members.Add(jid);
                foreach (string member in members)
                {
                    List<ZapMessage> list;
                    if (!TryMessagesLocked(member, out list)) continue;
                    foreach (ZapMessage m in list)
                    {
                        if (m.FromMe || m.ReadSent || m.Timestamp < cutoff) continue;
                        m.ReadSent = true;
                        result.Add(m);
                        _dirtyMessages.Add(member);
                    }
                }
            }
            return result;
        }

        public void MarkRead(string jid)
        {
            bool changed = false;
            lock (_gate)
            {
                List<string> members = MembersLocked(Canon(jid));
                if (!members.Contains(jid)) members.Add(jid);
                foreach (string member in members)
                {
                    ZapChat chat;
                    if (_chats.TryGetValue(member, out chat) && chat.Unread != 0)
                    {
                        chat.Unread = 0;
                        _dirtyIndex = true;
                        changed = true;
                    }
                }
            }
            if (changed) Touched();
        }

        /// <summary>
        /// Apaga a conversa deste telemovel. A mesma pessoa pode estar guardada por dois enderecos (o numero e o @lid): saem os dois,
        /// com as mensagens, e fica lembrado que foi apagada, para o historico que o WhatsApp volta a mandar nao a trazer de volta.
        /// </summary>
        public void RemoveChat(string jid)
        {
            if (string.IsNullOrEmpty(jid)) return;
            List<string> gone = new List<string>();
            lock (_gate)
            {
                string canon = Canon(jid);
                HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
                keys.Add(jid);
                keys.Add(canon);
                foreach (string k in MembersLocked(canon)) keys.Add(k);
                foreach (string k in _messages.Keys.Concat(_stored).ToList()) if (Canon(k) == canon) keys.Add(k);

                long now = NowSeconds();
                foreach (string k in keys)
                {
                    _chats.Remove(k);
                    _messages.Remove(k);
                    _stored.Remove(k);
                    _extra.Remove(k);
                    _merged.Remove(k);
                    _badExtra.Remove(k);
                    _unreadable.Remove(k);
                    _touchedAt.Remove(k);
                    _dirtyMessages.Remove(k);
                    _deleted[k] = now;
                    gone.Add(k);
                }
                _dirtyIndex = true;
            }
            foreach (string k in gone)
            {
                _storage.DeleteAsync(MessagesPrefix + NameCodec.Encode(k));
                _storage.DeleteAsync(ExtraPrefix + NameCodec.Encode(k));
            }
            Touched();
        }

        /// <summary>Esquece todas as conversas, na memoria e no armazenamento (fim de sessao).</summary>
        public async Task ClearAsync()
        {
            // a write already on its way must not bring a file back after it was deleted
            await _flushGate.WaitAsync().ConfigureAwait(false);
            try { await ClearAllAsync().ConfigureAwait(false); }
            finally { _flushGate.Release(); }
        }

        private async Task ClearAllAsync()
        {
            lock (_gate)
            {
                _chats.Clear();
                _deleted.Clear();
                _messages.Clear();
                _stored.Clear();
                _extra.Clear();
                _merged.Clear();
                _badExtra.Clear();
                _unreadable.Clear();
                _touchedAt.Clear();
                _names.Clear();
                _notify.Clear();
                _alias.Clear();
                _colors.Clear();
                _dirtyMessages.Clear();
                _dirtyIndex = false;
            }

            try
            {
                await _storage.DeleteAsync(IndexFile).ConfigureAwait(false);
                foreach (string name in await _storage.ListAsync(MessagesPrefix).ConfigureAwait(false))
                {
                    await _storage.DeleteAsync(name).ConfigureAwait(false);
                }
                foreach (string name in await _storage.ListAsync(ExtraPrefix).ConfigureAwait(false))
                {
                    await _storage.DeleteAsync(name).ConfigureAwait(false);
                }
            }
            finally
            {
                Action handler = Changed;
                if (handler != null) handler();
            }
        }

        // ---- persistencia ----

        public async Task LoadAsync()
        {
            string json = await _storage.ReadTextAsync(IndexFile).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(json))
            {
                IndexDto index = JsonConvert.DeserializeObject<IndexDto>(json);
                if (index != null)
                {
                    lock (_gate)
                    {
                        foreach (ZapChat c in index.Chats ?? new List<ZapChat>()) _chats[c.Jid] = c;
                        foreach (KeyValuePair<string, string> p in index.Names ?? new Dictionary<string, string>()) _names[p.Key] = p.Value;
                        foreach (KeyValuePair<string, string> p in index.Notify ?? new Dictionary<string, string>()) _notify[p.Key] = p.Value;
                        foreach (KeyValuePair<string, string> p in index.Alias ?? new Dictionary<string, string>()) _alias[p.Key] = p.Value;
                        foreach (KeyValuePair<string, int> p in index.Colors ?? new Dictionary<string, int>()) _colors[p.Key] = p.Value;
                        foreach (KeyValuePair<string, long> p in index.Deleted ?? new Dictionary<string, long>()) _deleted[p.Key] = p.Value;
                    }
                }
            }

            foreach (string name in await _storage.ListAsync(MessagesPrefix).ConfigureAwait(false))
            {
                lock (_gate) { _stored.Add(NameCodec.Decode(name.Substring(MessagesPrefix.Length))); }
            }
            foreach (string name in await _storage.ListAsync(ExtraPrefix).ConfigureAwait(false))
            {
                lock (_gate) { _extra.Add(NameCodec.Decode(name.Substring(ExtraPrefix.Length))); }
            }
        }

        /// <summary>Grava ja o que estiver pendente (chamar ao suspender a aplicacao).</summary>
        public async Task FlushAsync()
        {
            await _flushGate.WaitAsync().ConfigureAwait(false);
            try { await WritePendingAsync().ConfigureAwait(false); }
            finally { _flushGate.Release(); }
        }

        private async Task WritePendingAsync()
        {
            IndexDto index = null;
            // each copy remembers where it belongs as it was taken: a list that held only what arrived while the main file could
            // not be read must never land on the main file, even if that file reads again a moment later
            List<Tuple<string, List<ZapMessage>, bool, bool>> pending = new List<Tuple<string, List<ZapMessage>, bool, bool>>();

            lock (_gate)
            {
                _saveScheduled = false;
                if (_dirtyIndex)
                {
                    index = new IndexDto
                    {
                        Chats = _chats.Values.ToList(),
                        Names = new Dictionary<string, string>(_names),
                        Notify = new Dictionary<string, string>(_notify),
                        Alias = new Dictionary<string, string>(_alias),
                        Colors = new Dictionary<string, int>(_colors),
                        Deleted = new Dictionary<string, long>(_deleted)
                    };
                    _dirtyIndex = false;
                }
                foreach (string jid in _dirtyMessages)
                {
                    List<ZapMessage> list;
                    if (_messages.TryGetValue(jid, out list))
                        pending.Add(Tuple.Create(jid, list.ToList(), _unreadable.ContainsKey(jid), _merged.Contains(jid)));
                }
                _dirtyMessages.Clear();
            }

            Exception failure = null;
            if (index != null)
            {
                try { await _storage.WriteTextAsync(IndexFile, JsonConvert.SerializeObject(index)).ConfigureAwait(false); }
                catch (Exception ex) { failure = ex; lock (_gate) { _dirtyIndex = true; } }
            }
            foreach (Tuple<string, List<ZapMessage>, bool, bool> p in pending)
            {
                string jid = p.Item1;
                bool aside = p.Item3, merged = p.Item4;
                bool blocked;
                lock (_gate) { blocked = aside && _badExtra.Contains(jid); }
                if (blocked) { lock (_gate) { _dirtyMessages.Add(jid); } continue; }   // both files unreadable: kept in memory
                try
                {
                    string name = NameCodec.Encode(jid);
                    await _storage.WriteTextAsync((aside ? ExtraPrefix : MessagesPrefix) + name, JsonConvert.SerializeObject(p.Item2)).ConfigureAwait(false);
                    bool dropSide = false;
                    lock (_gate)
                    {
                        if (aside) _extra.Add(jid);
                        else
                        {
                            _stored.Add(jid);
                            // only a side file that was read and is inside what was just written goes
                            if (merged && _merged.Remove(jid)) dropSide = _extra.Remove(jid);
                        }
                    }
                    if (dropSide) await _storage.DeleteAsync(ExtraPrefix + name).ConfigureAwait(false);
                }
                catch (Exception ex) { failure = ex; lock (_gate) { _dirtyMessages.Add(jid); } }
            }
            lock (_gate) { EvictLocked(); }
            if (failure != null) throw failure;
        }

        private void Touched()
        {
            bool schedule;
            lock (_gate)
            {
                schedule = !_saveScheduled;
                _saveScheduled = true;
            }

            if (schedule)
            {
                Task.Run(async () =>
                {
                    await Task.Delay(SaveDelay).ConfigureAwait(false);
                    // what could not be written stays marked: tried again a few times, not only at the next change
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        try { await FlushAsync().ConfigureAwait(false); break; }
                        catch (Exception) { await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false); }
                    }
                });
            }

            lock (_gate)
            {
                if (_suspended > 0)
                {
                    _changedWhileSuspended = true;
                    return;
                }
            }

            Action handler = Changed;
            if (handler != null) handler();
        }

        /// <summary>Agrupa alteracoes: o evento <see cref="Changed"/> so sai uma vez, ao <see cref="Resume"/>.</summary>
        public void Suspend()
        {
            lock (_gate) { _suspended++; }
        }

        public void Resume()
        {
            bool fire = false;
            lock (_gate)
            {
                if (_suspended > 0) _suspended--;
                if (_suspended == 0 && _changedWhileSuspended)
                {
                    _changedWhileSuspended = false;
                    fire = true;
                }
            }

            if (fire)
            {
                Action handler = Changed;
                if (handler != null) handler();
            }
        }

        private sealed class IndexDto
        {
            public List<ZapChat> Chats { get; set; }
            public Dictionary<string, string> Names { get; set; }
            public Dictionary<string, string> Notify { get; set; }
            public Dictionary<string, string> Alias { get; set; }
            public Dictionary<string, int> Colors { get; set; }
            public Dictionary<string, long> Deleted { get; set; }
        }
    }
}

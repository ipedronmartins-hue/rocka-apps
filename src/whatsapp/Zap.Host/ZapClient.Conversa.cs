using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unison.Baileys.Client;
using Unison.Socket.Models;
using Unison.Socket.UseCases.Chats;
using Zap.Host.Models;

namespace Zap.Host
{
    // The open conversation: who is there, who is writing, who belongs to the group, how long messages live.
    public sealed partial class ZapClient
    {
        private SendPresenceUseCase _presence;
        private readonly ConcurrentDictionary<string, Seen> _seen = new ConcurrentDictionary<string, Seen>(StringComparer.Ordinal);
        private volatile string _watched;   // the conversation in front of the person
        private volatile bool _there;       // we said "available"
        private volatile string _typingIn;
        private long _typingAt;

        private sealed class Seen { public ZapPresence What; public long At; }

        // "typing" is said again every ten seconds or so while it lasts; one that is not followed by anything was cut short
        private const long TypingSeconds = 20;

        /// <summary>Someone came, left or began to write in that conversation. Any thread.</summary>
        public event Action<string> PresenceChanged;

        /// <summary>
        /// False: nobody is told that this person is here or writing. WhatsApp gives in kind: then the others are not shown either.
        /// </summary>
        public static Func<bool> SharePresence = () => true;

        /// <summary>What is known of the conversation right now; null when nothing is.</summary>
        public ZapPresence PresenceOf(string jid)
        {
            Seen best = null;
            foreach (KeyValuePair<string, Seen> p in _seen) if (_chats.Same(p.Key, jid) && (best == null || p.Value.At > best.At)) best = p.Value;
            if (best == null) return null;
            bool writing = best.What.Doing == "typing" || best.What.Doing == "recording";
            if (!writing || NowSeconds() - best.At <= TypingSeconds) return best.What;
            return IsGroup(jid) ? null : new ZapPresence { Doing = "online" };
        }

        private static long NowSeconds() { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }
        private static bool IsGroup(string jid) { return jid != null && jid.EndsWith("@g.us", StringComparison.Ordinal); }

        private void ApplyPresence(PresenceUpdate update)
        {
            if (update == null || string.IsNullOrEmpty(update.Id)) return;
            foreach (KeyValuePair<string, PresenceData> p in update.Presences)
            {
                if (p.Value == null) continue;
                string doing = p.Value.LastKnownPresence == WaPresence.Composing ? "typing" : p.Value.LastKnownPresence == WaPresence.Recording ? "recording"
                    : p.Value.LastKnownPresence == WaPresence.Available ? "online" : null;
                bool group = IsGroup(update.Id);
                if (group && doing == "online") doing = null;   // in a group only the writing matters
                if (_seen.Count > 200) _seen.Clear();
                _seen[update.Id] = new Seen { At = NowSeconds(), What = new ZapPresence { Doing = doing, Who = group ? p.Key : null, LastSeen = p.Value.LastSeen ?? 0 } };
            }
            TellPresence(update.Id);
        }

        // the message arrived: its writing is over, even if nothing says so
        private void StoppedTyping(string chat, string sender)
        {
            foreach (KeyValuePair<string, Seen> p in _seen)
            {
                if (!_chats.Same(p.Key, chat) || (p.Value.What.Doing != "typing" && p.Value.What.Doing != "recording")) continue;
                if (p.Value.What.Who != null && !_chats.Same(p.Value.What.Who, sender)) continue;
                _seen[p.Key] = new Seen { At = NowSeconds(), What = new ZapPresence { Doing = IsGroup(chat) ? null : "online" } };
                TellPresence(chat);
            }
        }

        private void TellPresence(string jid)
        {
            Action<string> h = PresenceChanged;
            if (h != null) try { h(jid); } catch (Exception ex) { _log.Warn("presenca: quem ouve falhou", ex); }
        }

        /// <summary>
        /// A conversation is in front of the person (null: none is any more). Only then are we "available": while a linked device is,
        /// the main phone stays quiet, so it must end with the page or the app.
        /// </summary>
        public Task WatchAsync(string jid)
        {
            _watched = jid;
            return WatchAgainAsync();
        }

        private async Task WatchAgainAsync()
        {
            string jid = _watched;
            SendPresenceUseCase presence = _presence;
            if (presence == null || !IsPaired || !IsSocketConnected) { _there = false; return; }
            try
            {
                if (jid == null || !SharePresence())
                {
                    if (!_there) return;
                    _there = false;
                    _seen.Clear();
                    await presence.ExecuteAsync(PresenceState.Unavailable).ConfigureAwait(false);
                    return;
                }
                if (_auth == null || _auth.Me == null || string.IsNullOrEmpty(_auth.Me.Name)) _log.Info("presenca: ainda sem o nome da conta, nada se diz");
                _there = true;
                await presence.ExecuteAsync(PresenceState.Available).ConfigureAwait(false);
                if (_watched != jid)   // left meanwhile: that call may have found nothing to undo yet
                {
                    if (_watched == null) { _there = false; await presence.ExecuteAsync(PresenceState.Unavailable).ConfigureAwait(false); }
                    return;
                }
                if (IsGroup(jid)) return;   // a group says who is writing without being asked
                TcTokenData token = await TokenAsync(jid).ConfigureAwait(false);
                await presence.SubscribeAsync(jid, token != null ? token.Token : null).ConfigureAwait(false);
            }
            catch (Exception ex) { _log.Warn("presenca: nao foi", ex); }
        }

        /// <summary>The person is writing (or recording) in that conversation, or stopped. Said at most every eight seconds.</summary>
        public async Task TypingAsync(string jid, bool on, bool recording = false)
        {
            SendPresenceUseCase presence = _presence;
            if (presence == null || jid == null || !_there || !IsSocketConnected || !SharePresence()) return;
            if (!on && _typingIn != jid) return;
            long now = NowSeconds();
            if (on && _typingIn == jid && now - _typingAt < 8) return;
            _typingAt = now;
            _typingIn = on ? jid : null;
            try { await presence.ExecuteAsync(!on ? PresenceState.Paused : recording ? PresenceState.Recording : PresenceState.Composing, jid).ConfigureAwait(false); }
            catch (Exception ex) { _log.Warn("presenca: a escrever nao foi", ex); }
        }

        // some people show themselves only to who has this token of theirs
        private async Task<TcTokenData> TokenAsync(string jid)
        {
            try { return await _keyStore.GetTcTokenAsync(jid).ConfigureAwait(false) ?? await _keyStore.GetTcTokenAsync(_chats.MainJid(jid)).ConfigureAwait(false); }
            catch (Exception) { return null; }
        }

        private const long TokenSeconds = 28 * 24 * 3600;   // WhatsApp's own life for them: an old one is not sent

        // the token may be kept under the person's number or under their hidden address
        private async Task<byte[]> TokenBytesAsync(string jid)
        {
            try
            {
                TcTokenData token = await TokenAsync(jid).ConfigureAwait(false);
                if (!Good(token) && _lid != null && jid != null)
                {
                    string other = jid.EndsWith("@lid", StringComparison.Ordinal) ? await _lid.GetPnForLidAsync(jid).ConfigureAwait(false) : await _lid.GetLidForPnAsync(jid).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(other)) token = await _keyStore.GetTcTokenAsync(Unison.Socket.WABinary.JidUtils.NormalizedUser(other)).ConfigureAwait(false);
                }
                return Good(token) ? token.Token : null;
            }
            catch (Exception ex) { _log.Warn("envio: sem a chave do contacto", ex); return null; }
        }

        private static bool Good(TcTokenData t)
        {
            return t != null && t.Token != null && t.Token.Length > 0 && (!t.Timestamp.HasValue || t.Timestamp.Value <= 0 || NowSeconds() - t.Timestamp.Value < TokenSeconds);
        }

        private void KeepToken(string jid, byte[] token, long at)
        {
            Task kept = Task.Run(async () =>
            {
                try
                {
                    TcTokenData have = await _keyStore.GetTcTokenAsync(jid).ConfigureAwait(false);
                    if (have != null && have.Timestamp > at) return;
                    await _keyStore.SetTcTokenAsync(jid, new TcTokenData { Token = token, Timestamp = at, SenderTimestamp = have != null ? have.SenderTimestamp : null }).ConfigureAwait(false);
                }
                catch (Exception ex) { _log.Warn("presenca: nao guardei a chave de um contacto", ex); }
            });
        }

        // WhatsApp takes no "available" without the account's name; it comes with the settings of the account or in our own messages
        private void SetMyName(string name, bool sure = true)
        {
            if (string.IsNullOrWhiteSpace(name) || name == "~" || _auth == null || _auth.Me == null || _auth.Me.Name == name) return;
            bool had = !string.IsNullOrEmpty(_auth.Me.Name);
            if (had && !sure) return;
            _auth.Me.Name = name;
            ScheduleAuthSave();
            if (!had && _watched != null) { Task again = WatchAgainAsync(); }
        }

        // ---- disappearing messages ----

        private async Task<int> TimerAsync(string jid)
        {
            if (!IsGroup(jid)) return _chats.TimerOf(jid);
            try
            {
                if (IsSocketConnected)
                {
                    Task<GroupMetadata> asked = RequireMessages().GroupMetadata.GetAsync(jid);   // the sending asks for it anyway, and it is kept
                    if (await Task.WhenAny(asked, Task.Delay(6000)).ConfigureAwait(false) == asked)
                    {
                        int seconds = (await asked.ConfigureAwait(false)).EphemeralDuration ?? 0;
                        _chats.SetTimer(jid, seconds);
                        return Math.Max(0, seconds);
                    }
                    Task seen = asked.ContinueWith(t => t.Exception);
                }
            }
            catch (Exception ex) { _log.Warn("temporarias: nao li o grupo", ex); }
            return _chats.TimerOf(jid);
        }

        // ---- a group ----

        /// <summary>The group as it is now: its people, by name, administrators first. Throws when WhatsApp does not answer.</summary>
        public async Task<ZapGroup> GroupAsync(string jid)
        {
            GroupMetadata data = await RequireMessages().GroupMetadata.GetAsync(jid).ConfigureAwait(false);
            string[] me = Me();
            _chats.Suspend();
            try { foreach (GroupParticipant p in data.Participants) Known(p); }
            finally { _chats.Resume(); }
            if (!string.IsNullOrEmpty(data.Subject)) _chats.SetName(jid, data.Subject);
            _chats.SetTimer(jid, data.EphemeralDuration ?? 0);
            List<ZapMember> members = data.Participants.Where(p => p != null && !string.IsNullOrEmpty(p.Id)).Select(p =>
            {
                string main = _chats.MainJid(p.Id);
                bool mine = me.Contains(PollCrypto.Bare(p.Id)) || me.Contains(PollCrypto.Bare(main));
                return new ZapMember { Jid = p.Id, ChatJid = main, Name = _chats.DisplayName(p.Id), IsAdmin = p.IsAdmin, IsMe = mine, IsOwner = p.Role == GroupParticipantRole.SuperAdmin };
            }).ToList();
            return new ZapGroup
            {
                Name = data.Subject, Description = data.Description, OnlyAdmins = data.Announce, Timer = data.EphemeralDuration ?? 0,
                Locked = data.Restrict, AllAdd = data.MemberAddMode, IAmIn = members.Any(m => m.IsMe),
                IAmAdmin = members.Any(m => m.IsMe && m.IsAdmin),
                Members = members.OrderByDescending(m => m.IsMe).ThenByDescending(m => m.IsAdmin).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
            };
        }

        private void Known(GroupParticipant p)
        {
            if (p == null || string.IsNullOrEmpty(p.Id)) return;
            if (p.Id.EndsWith("@lid", StringComparison.Ordinal) && !string.IsNullOrEmpty(p.PhoneNumber)) _chats.SetAlias(p.Id, p.PhoneNumber);
            else if (!string.IsNullOrEmpty(p.Lid)) _chats.SetAlias(p.Lid, p.Id);
        }

        /// <summary>A text as people read it: mentions with names, "@tu" (or the word given) for this person.</summary>
        public string Readable(string text, string you = "tu", string open = "", string close = "") { return _chats.WithNames(text, _auth != null && _auth.Me != null ? Me() : null, you, open, close); }
    }
}

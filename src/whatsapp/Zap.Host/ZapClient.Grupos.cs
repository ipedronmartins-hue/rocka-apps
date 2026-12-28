using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Unison.Baileys.Protocol;
using Unison.Socket.Groups;
using Unison.Socket.Messages;
using Unison.Socket.Messages.Content;
using Unison.Socket.Models;
using Unison.Socket.Session;
using Unison.Socket.UseCases.Chats;
using Unison.Socket.UseCases.Groups;
using Zap.Host.Models;
using GroupAction = Unison.Socket.UseCases.Groups.GroupParticipantAction;

namespace Zap.Host
{
    // Polls made here, people blocked, and what the administrators of a group do.
    public sealed partial class ZapClient
    {
        /// <summary>WhatsApp answered no to something asked of it; the text says why, in plain words.</summary>
        public sealed class NotAllowedException : InvalidOperationException { public NotAllowedException(string message) : base(message) { } }

        // ---- polls ----

        public const int MostPollOptions = 12;

        /// <summary>A new poll in that conversation. It goes now or not at all: it is not kept to go later.</summary>
        public async Task<ZapMessage> CreatePollAsync(string jid, string question, IList<string> options, bool several)
        {
            if (IsBlocked(jid)) throw new InvalidOperationException(BlockedWords);
            byte[] secret = new byte[32];
            new Org.BouncyCastle.Security.SecureRandom().NextBytes(secret);
            int life = await TimerAsync(jid).ConfigureAwait(false);
            global::Proto.Message made = PollMessage(question, options, several, secret, life);
            RawContent content = new RawContent(made)
            {
                Nodes = new List<BinaryNode> { new BinaryNode("meta", new Dictionary<string, string> { { "polltype", "creation" } }) }
            };
            string id = MessageContent.GenerateMessageId(MyJid ?? string.Empty);
            MessageEnvelope sent;
            try { sent = await SendReliablyAsync(jid, content, id).ConfigureAwait(false); }
            catch (MaybeSentException) { throw; }   // it may be there: what is shown stays
            catch (Exception ex)
            {
                _log.Warn("Falha a criar a sondagem", ex);
                _chats.Forget(jid, id);   // the engine shows what it sends before the answer: a poll that did not go must not stay
                throw;
            }
            ZapMessage message = new ZapMessage
            {
                Id = id, ChatJid = jid, FromMe = true, SenderJid = MyJid, Text = question, Status = "enviada",
                Timestamp = sent.MessageTimestamp > 0 ? sent.MessageTimestamp : NowSeconds()
            };
            if (life > 0) message.Expires = message.Timestamp + life;
            AttachPoll(message, sent);
            _chats.AddMessage(message, false);
            return message;
        }

        /// <summary>The poll as WhatsApp wants it. Throws when it has no question or fewer than two different options.</summary>
        public static global::Proto.Message PollMessage(string question, IList<string> options, bool several, byte[] secret, int life)
        {
            string name = (question ?? string.Empty).Trim();
            List<string> clean = (options ?? new List<string>()).Select(o => (o ?? string.Empty).Trim()).Where(o => o.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (name.Length == 0) throw new InvalidOperationException("Falta a pergunta.");
            if (clean.Count < 2) throw new InvalidOperationException("Faltam opções: são precisas pelo menos duas, diferentes.");
            if (clean.Count > MostPollOptions) throw new InvalidOperationException("São opções a mais: no máximo doze.");
            var poll = new global::Proto.Message.Types.PollCreationMessage { Name = name, SelectableOptionsCount = several ? 0u : 1u };
            foreach (string o in clean) poll.Options.Add(new global::Proto.Message.Types.PollCreationMessage.Types.Option { OptionName = o });
            if (life > 0) poll.ContextInfo = new global::Proto.ContextInfo { Expiration = (uint)life };
            var message = new global::Proto.Message
            {
                MessageContextInfo = new global::Proto.MessageContextInfo
                {
                    MessageSecret = Google.Protobuf.ByteString.CopyFrom(secret), DeviceListMetadata = new global::Proto.DeviceListMetadata(), DeviceListMetadataVersion = 2
                }
            };
            if (several) message.PollCreationMessage = poll; else message.PollCreationMessageV3 = poll;
            return message;
        }

        // ---- blocked people ----

        private BlocklistUseCase _blocklist;
        private volatile List<string> _blocked;   // as WhatsApp keeps them (numbers or inner identifiers); null: not known yet

        /// <summary>The list of blocked people was read again or changed. Any thread.</summary>
        public event Action BlockedChanged;

        /// <summary>The people blocked in this account; null while WhatsApp has not said.</summary>
        public List<string> Blocked { get { List<string> all = _blocked; return all == null ? null : all.Select(j => _chats.MainJid(j)).Distinct().ToList(); } }

        public bool IsBlocked(string jid)
        {
            List<string> all = _blocked;
            return all != null && !IsGroup(jid) && all.Any(b => _chats.Same(b, jid));
        }

        /// <summary>Reads the list again; the one known stays when there is no answer (false).</summary>
        public async Task<bool> ReadBlockedAsync()
        {
            BlocklistUseCase list = _blocklist;
            if (list == null || !IsSocketConnected) return false;
            try
            {
                List<string> all = await list.FetchAsync().ConfigureAwait(false);
                foreach (string b in all) await LearnNumberAsync(b).ConfigureAwait(false);
                SetBlocked(all);
                return true;
            }
            catch (Exception ex) { _log.Warn("bloqueados: nao li a lista", ex); return false; }
        }

        private void SetBlocked(List<string> all)
        {
            _blocked = all;
            Action h = BlockedChanged;
            if (h != null) try { h(); } catch (Exception ex) { _log.Warn("bloqueados: quem ouve falhou", ex); }
        }

        public async Task BlockAsync(string jid, bool block)
        {
            BlocklistUseCase list = _blocklist;
            if (list == null || !IsSocketConnected) throw new InvalidOperationException("Sem ligação ao WhatsApp.");
            string main = PollCrypto.Bare(_chats.MainJid(jid));
            string lid = main.EndsWith("@lid", StringComparison.Ordinal) ? main : null, number = lid == null ? main : await NumberOfAsync(main).ConfigureAwait(false);
            if (lid == null) try { lid = PollCrypto.Bare(await _lid.GetLidForPnAsync(main).ConfigureAwait(false)); } catch (Exception ex) { _log.Warn("bloqueados: sem o identificador interno", ex); }
            await AskAsync(() => list.UpdateAsync(lid ?? number, block, null, lid != null && block ? number : null), "O WhatsApp não aceitou").ConfigureAwait(false);
            List<string> now = (_blocked ?? new List<string>()).Where(b => !_chats.Same(b, main) && b != lid).ToList();
            if (block) now.Add(main);
            SetBlocked(now);
            Task again = ReadBlockedAsync();   // what the server has is what counts
        }

        private async Task<string> NumberOfAsync(string lid)
        {
            string main = _chats.MainJid(lid);
            if (!main.EndsWith("@lid", StringComparison.Ordinal)) return main;
            try { return PollCrypto.Bare(await _lid.GetPnForLidAsync(lid).ConfigureAwait(false)); } catch (Exception) { return null; }
        }

        private async Task LearnNumberAsync(string jid)
        {
            if (jid == null || !jid.EndsWith("@lid", StringComparison.Ordinal) || _chats.MainJid(jid) != jid || _lid == null) return;
            string number = await NumberOfAsync(jid).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(number)) _chats.SetAlias(jid, number);
        }

        // ---- groups ----

        private GroupsModule RequireGroups()
        {
            GroupsModule groups;
            lock (_gate) groups = _groups;
            if (groups == null || !IsSocketConnected) throw new InvalidOperationException("Sem ligação ao WhatsApp.");
            return groups;
        }

        /// <summary>The group read again from WhatsApp, not from what was kept.</summary>
        public Task<ZapGroup> GroupAgainAsync(string jid)
        {
            RequireMessages().GroupMetadata.Invalidate(jid);
            return GroupAsync(jid);
        }

        private async Task ChangeGroupAsync(string jid, Func<GroupsModule, Task> change)
        {
            GroupsModule groups = RequireGroups();
            try { await AskAsync(() => change(groups), "O WhatsApp não aceitou").ConfigureAwait(false); }
            finally { groups.Invalidate(jid); }   // also after a time out: it may have been done
        }

        public async Task RenameGroupAsync(string jid, string name)
        {
            string clean = (name ?? string.Empty).Trim();
            if (clean.Length == 0) throw new InvalidOperationException("O grupo precisa de um nome.");
            await ChangeGroupAsync(jid, g => g.Settings.UpdateSubjectAsync(jid, clean)).ConfigureAwait(false);
            RenameChat(jid, clean);
        }

        // SetName leaves a conversation that already has a name as it is
        private void RenameChat(string jid, string name)
        {
            _chats.SetName(jid, name);
            if (_chats.GetChat(jid) != null) _chats.UpsertChat(jid, c => c.Name = name);
        }

        public Task DescribeGroupAsync(string jid, string text)
        {
            RequireMessages().GroupMetadata.Invalidate(jid);   // the change names the description it replaces: it must be the present one
            return ChangeGroupAsync(jid, g => g.Settings.UpdateDescriptionAsync(jid, (text ?? string.Empty).Trim()));
        }

        /// <summary>Only the administrators write.</summary>
        public Task OnlyAdminsWriteAsync(string jid, bool on) { return ChangeGroupAsync(jid, g => g.Settings.UpdateAnnouncementAsync(jid, on)); }

        /// <summary>Only the administrators change the name, the description and the timer.</summary>
        public Task OnlyAdminsEditAsync(string jid, bool on) { return ChangeGroupAsync(jid, g => g.Settings.UpdateLockedAsync(jid, on)); }

        public async Task GroupTimerAsync(string jid, int seconds)
        {
            await ChangeGroupAsync(jid, g => g.Settings.UpdateEphemeralAsync(jid, seconds)).ConfigureAwait(false);
            _chats.SetTimer(jid, seconds);
        }

        /// <summary>The address anyone can join by; null when WhatsApp gives none. renew: the one there was stops working.</summary>
        public async Task<string> GroupLinkAsync(string jid, bool renew = false)
        {
            GroupsModule groups = RequireGroups();
            string code = null;
            await AskAsync(async () => { code = await (renew ? groups.Invites.RevokeAsync(jid) : groups.Invites.FetchCodeAsync(jid)).ConfigureAwait(false); }, "O WhatsApp não deu a ligação").ConfigureAwait(false);
            return string.IsNullOrEmpty(code) ? null : "https://chat.whatsapp.com/" + code;
        }

        /// <summary>Adds, removes, makes or unmakes administrator. Null when all went well, else what did not, person by person.</summary>
        public async Task<string> GroupPeopleAsync(string jid, IList<string> people, GroupDo what)
        {
            GroupAction action = what == GroupDo.Add ? GroupAction.Add : what == GroupDo.Remove ? GroupAction.Remove : what == GroupDo.Promote ? GroupAction.Promote : GroupAction.Demote;
            List<GroupParticipantResult> results = null;
            await ChangeGroupAsync(jid, async g => { results = await g.Participants.ExecuteAsync(jid, people, action).ConfigureAwait(false); }).ConfigureAwait(false);
            // whoever left must not read what comes next; WhatsApp says it too, but our next message may be quicker
            if (what == GroupDo.Remove && (results == null || results.Count == 0 || results.Any(r => r.Succeeded))) RenewGroupKey(jid, "tirei alguem do grupo");
            return Refusals(results, j => _chats.DisplayName(j));
        }

        public static string Refusals(IList<GroupParticipantResult> results, Func<string, string> name)
        {
            if (results == null) return null;
            List<string> lines = results.Where(r => r != null && !r.Succeeded).Select(r => name(r.Jid) + ": " + WhyNot(r.Status)).ToList();
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        private static string WhyNot(string code)
        {
            switch (code)
            {
                case "401": return "bloqueou-te";
                case "403": return "só entra com um convite; manda-lhe a ligação do grupo";
                case "404": return "não tem WhatsApp ou já não está no grupo";
                case "408": return "saiu há pouco tempo; manda-lhe a ligação do grupo";
                case "409": return "já está no grupo";
                case "419": return "o grupo está cheio";
                default: return "o WhatsApp não aceitou (" + code + ")";
            }
        }

        public async Task LeaveGroupAsync(string jid)
        {
            await ChangeGroupAsync(jid, g => g.Settings.LeaveAsync(jid)).ConfigureAwait(false);
        }

        /// <summary>A new group. Its address, and what was said of whoever could not be put in it (null: all are there).</summary>
        public async Task<ZapNewGroup> CreateGroupAsync(string name, IList<string> people)
        {
            string clean = (name ?? string.Empty).Trim();
            if (clean.Length == 0) throw new InvalidOperationException("O grupo precisa de um nome.");
            if (people == null || people.Count == 0) throw new InvalidOperationException("Escolhe pelo menos uma pessoa.");
            GroupsModule groups = RequireGroups();
            GroupMetadata made = null;
            await AskAsync(async () => { made = await groups.Create.ExecuteAsync(clean, people).ConfigureAwait(false); }, "O WhatsApp não criou o grupo").ConfigureAwait(false);
            if (made == null || string.IsNullOrEmpty(made.Id)) throw new InvalidOperationException("O WhatsApp não confirmou o grupo. Vê na lista se ele apareceu antes de tentares outra vez.");
            string jid = made.Id;
            _chats.UpsertChat(jid, c => { c.Name = clean; if (c.LastTimestamp == 0) c.LastTimestamp = NowSeconds(); });
            _chats.SetName(jid, clean);
            string missing = null;
            try
            {
                ZapGroup there = await GroupAgainAsync(jid).ConfigureAwait(false);
                List<string> out_ = people.Where(p => !there.Members.Any(m => _chats.Same(m.Jid, p) || _chats.Same(m.ChatJid, p))).Select(p => _chats.DisplayName(p)).ToList();
                if (out_.Count > 0) missing = string.Join(", ", out_);
            }
            catch (Exception ex) { _log.Warn("grupo novo: nao confirmei quem esta", ex); }
            return new ZapNewGroup { Jid = jid, Missing = missing };
        }

        // a refusal comes as "not-authorized (code 401) answering ..."; nobody should have to read that
        private async Task AskAsync(Func<Task> ask, string failed)
        {
            try { await ask().ConfigureAwait(false); }
            catch (WaConnectionException ex)
            {
                _log.Warn("pedido recusado ou sem resposta", ex);
                throw new NotAllowedException(Plain(ex.Message, failed));
            }
        }

        public static string Plain(string refusal, string failed)
        {
            Match code = Regex.Match(refusal ?? string.Empty, @"\(code (\d+)\)");
            switch (code.Success ? code.Groups[1].Value : null)
            {
                case null: return failed + ": não respondeu. Vê se há ligação; pode ter ficado feito.";
                case "401": case "403": return failed + ": não tens permissão para isto (talvez só os administradores possam).";
                case "404": case "410": return failed + ": já não existe, ou já não fazes parte.";
                case "406": return failed + ": há qualquer coisa no que escreveste que não é permitida.";
                case "429": return failed + ": foram pedidos a mais em pouco tempo; espera um pouco.";
                default: return failed + " (" + code.Groups[1].Value + ").";
            }
        }
    }

    public enum GroupDo { Add, Remove, Promote, Demote }
}

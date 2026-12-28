using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unison.Baileys.Protocol;
using Unison.Socket.Messages;
using Unison.Socket.Messages.Content;
using Unison.Socket.Session;
using Unison.Socket.Signal;
using Zap.Host.Models;

namespace Zap.Host
{
    // Status updates of this person. They reach only the people that the main phone's own setting allows; when that cannot be
    // known for sure, nothing is published.
    public sealed partial class ZapClient
    {
        /// <summary>Who would get a status now, by the setting made in WhatsApp. Throws when it cannot be known.</summary>
        public async Task<ZapAudience> StatusAudienceAsync()
        {
            // back from choosing a photo the connection may still be opening
            bool live = await WaitLiveAsync(TimeSpan.FromSeconds(25), _closes, System.Threading.CancellationToken.None).ConfigureAwait(false);
            WhatsAppSession session = Current;
            if (!live || session == null || !IsSocketConnected) throw new InvalidOperationException("Sem ligação ao WhatsApp.");
            BinaryNode answer = await session.Connection.QueryAllowingErrorAsync(new BinaryNode("iq",
                new Dictionary<string, string> { { "to", "s.whatsapp.net" }, { "type", "get" }, { "xmlns", "status" } },
                new List<BinaryNode> { new BinaryNode("privacy") })).ConfigureAwait(false);
            ZapAudience rule = ReadAudience(answer);
            // read now, never from memory: someone blocked on the main phone while this one slept must not get it
            List<string> blocked = await ReadBlockedAsync().ConfigureAwait(false) ? _blocked : null;
            if (blocked == null) throw new InvalidOperationException("Não consegui confirmar quem tens bloqueado; tenta outra vez.");

            // a person has a number and an inner identifier, and the two lists may name them by either: both are looked up, and learned
            List<string> contacts = _chats.Contacts().Select(c => c[0]).ToList();
            List<string> outside = rule.Kind == "blacklist" ? rule.People.Concat(blocked).ToList() : blocked, wanted = rule.Kind == "whitelist" ? rule.People : contacts;
            foreach (string j in outside.Concat(wanted).Where(Nameless).Distinct().ToList()) await LearnNumberAsync(j).ConfigureAwait(false);
            HashSet<string> paired = new HashSet<string>(StringComparer.Ordinal);
            List<string> ask = new List<string>();
            if (outside.Any(Nameless)) ask.AddRange(wanted.Where(IsNumber));
            if (wanted.Any(Nameless)) ask.AddRange(outside.Where(IsNumber));
            if (ask.Count > 0)
            {
                try
                {
                    IReadOnlyList<LidMapping> found = await _lid.GetLidsForPnsAsync(ask.Distinct().ToList()).ConfigureAwait(false);
                    foreach (LidMapping m in found ?? new List<LidMapping>())
                    {
                        if (string.IsNullOrEmpty(m.Lid) || string.IsNullOrEmpty(m.Pn)) continue;
                        _chats.SetAlias(PollCrypto.Bare(m.Lid), PollCrypto.Bare(m.Pn));
                        paired.Add(PollCrypto.Bare(m.Pn));
                    }
                }
                catch (Exception ex) { _log.Warn("estados: nao resolvi os contactos", ex); }
            }
            rule.People = Recipients(rule, contacts, blocked, PollCrypto.Bare(MyJid), _chats.Same, j => IsNumber(j) ? paired.Contains(j) : !Nameless(j));
            if (rule.People.Count == 0 && wanted.Count > 1 && outside.Count > 0) throw new InvalidOperationException("Há alguém a quem escondes os estados que não consigo identificar aqui. Publica pelo telemóvel principal.");
            return rule;
        }

        private static bool IsNumber(string jid) { return jid.EndsWith("@s.whatsapp.net", StringComparison.Ordinal); }

        private bool Nameless(string jid) { return jid.EndsWith("@lid", StringComparison.Ordinal) && _chats.MainJid(jid) == jid; }

        /// <summary>The rule in force. No rule was ever made: the contacts. One not understood: refused, never guessed.</summary>
        public static ZapAudience ReadAudience(BinaryNode answer)
        {
            BinaryNode error = answer != null ? answer.GetChild("error") : null;
            if (error != null && error.GetAttribute("code") == "404") return new ZapAudience { Kind = "contacts", People = new List<string>() };
            BinaryNode privacy = answer != null ? answer.GetChild("privacy") : null;
            if (error != null || privacy == null) throw new InvalidOperationException("O WhatsApp não disse quem pode ver os teus estados; tenta outra vez.");
            List<BinaryNode> lists = (privacy.GetChildren("list") ?? Enumerable.Empty<BinaryNode>()).ToList();
            if (lists.Count == 0) return new ZapAudience { Kind = "contacts", People = new List<string>() };
            BinaryNode rule = lists.FirstOrDefault(l => l.GetAttribute("default") == "true") ?? lists[0];
            string kind = rule.GetAttribute("type");
            if (kind != "contacts" && kind != "blacklist" && kind != "whitelist") throw new InvalidOperationException("Não percebi a tua definição de quem vê os estados. Publica pelo telemóvel principal.");
            return new ZapAudience
            {
                Kind = kind,
                People = (rule.GetChildren("user") ?? Enumerable.Empty<BinaryNode>()).Select(u => PollCrypto.Bare(u.GetAttribute("jid"))).Where(j => !string.IsNullOrEmpty(j)).ToList()
            };
        }

        /// <summary>
        /// Who gets it. <paramref name="known"/> says whether both names of a person (number and inner identifier) are known: someone
        /// who cannot be told apart from one left out does not get it.
        /// </summary>
        public static List<string> Recipients(ZapAudience rule, IList<string> contacts, IList<string> blocked, string me, Func<string, string, bool> same, Func<string, bool> known)
        {
            List<string> outside = (rule.Kind == "blacklist" ? rule.People.Concat(blocked) : blocked).ToList();
            Func<string, string, bool> apart = (x, p) => !same(x, p) && (IsNumber(x) == IsNumber(p) || known(x) || known(p));
            return (rule.Kind == "whitelist" ? rule.People : contacts).Where(p => !same(p, me) && outside.All(x => apart(x, p))).Distinct(StringComparer.Ordinal).ToList();
        }

        public static global::Proto.Message WrittenStatus(string text, uint back)
        {
            return new global::Proto.Message
            {
                ExtendedTextMessage = new global::Proto.Message.Types.ExtendedTextMessage
                {
                    Text = text, BackgroundArgb = back, TextArgb = 0xFFFFFFFF, Font = global::Proto.Message.Types.ExtendedTextMessage.Types.FontType.SystemText
                }
            };
        }

        /// <summary>A written status, white on that colour (0xAARRGGBB).</summary>
        public Task PublishTextAsync(string text, uint back, ZapAudience to)
        {
            string clean = (text ?? string.Empty).Trim();
            if (clean.Length == 0) throw new InvalidOperationException("Escreve alguma coisa.");
            return PublishAsync(new RawContent(WrittenStatus(clean, back)), to);
        }

        public Task PublishPhotoAsync(byte[] jpeg, byte[] thumbnail, int width, int height, string caption, ZapAudience to)
        {
            return PublishAsync(new MediaContent(jpeg, Unison.Socket.Media.MediaType.Image)
            { Mimetype = "image/jpeg", Caption = Words(caption), Width = width, Height = height, Thumbnail = thumbnail }, to);
        }

        public Task PublishVideoAsync(byte[] data, byte[] thumbnail, int width, int height, int seconds, string caption, ZapAudience to)
        {
            return PublishAsync(new MediaContent(data, Unison.Socket.Media.MediaType.Video)
            { Mimetype = "video/mp4", Caption = Words(caption), Width = width, Height = height, Seconds = seconds, Thumbnail = thumbnail }, to);
        }

        private static string Words(string caption) { return string.IsNullOrWhiteSpace(caption) ? null : caption.Trim(); }

        private async Task PublishAsync(OutgoingContent content, ZapAudience to)
        {
            if (to == null || to.People == null || to.People.Count == 0) throw new InvalidOperationException("Não há ninguém a quem mostrar o estado.");
            List<string> people = to.People.Where(p => !IsBlocked(p)).ToList();   // blocked since the question was asked
            if (people.Count == 0) throw new InvalidOperationException("Não há ninguém a quem mostrar o estado.");
            content.Recipients = WithMe(people);
            string id = MessageContent.GenerateMessageId(MyJid ?? string.Empty);
            _statuses.SentTo(id, people);   // before: taking it back must reach the same people, whatever happens now
            try
            {
                MessageEnvelope sent = await SendReliablyAsync(StatusStore.Jid, content, id).ConfigureAwait(false);
                ApplyStatus(sent);
            }
            catch (MaybeSentException) { throw; }   // it may be out there: it stays here, so that it can be taken back
            catch (Exception ex)
            {
                _log.Warn("Falha a publicar o estado", ex);
                _statuses.Remove(id, MyJid);
                throw;
            }
        }

        private List<string> WithMe(IList<string> people)
        {
            List<string> all = people.ToList();
            string me = PollCrypto.Bare(MyJid);
            if (!string.IsNullOrEmpty(me)) all.Add(me);   // the main phone and the other devices show it too
            return all;
        }

        /// <summary>Takes back one of this person's own. False: published on another device, it may not reach everyone who got it.</summary>
        public async Task<bool> DeleteStatusAsync(ZapMessage status)
        {
            if (status == null || !status.FromMe || string.IsNullOrEmpty(status.Id)) throw new InvalidOperationException("Não há ninguém a quem mostrar o estado.");
            List<string> people = _statuses.ReachedBy(status.Id);
            bool sure = people != null;
            // one published on another device: this phone does not know to whom, and asks the rule as it is now
            if (people == null) people = (await StatusAudienceAsync().ConfigureAwait(false)).People;
            DeleteContent content = new DeleteContent(new MessageEnvelopeKey { Id = status.Id, RemoteJid = StatusStore.Jid, FromMe = true }) { Recipients = WithMe(people) };
            await SendReliablyAsync(StatusStore.Jid, content).ConfigureAwait(false);
            _statuses.Remove(status.Id, status.SenderJid);
            return sure;
        }
    }
}

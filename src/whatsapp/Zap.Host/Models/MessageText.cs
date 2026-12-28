using System.Linq;
using Proto;

namespace Zap.Host.Models
{
    public sealed class ZapQuote
    {
        public string Id { get; set; }
        public string Sender { get; set; }
        public string Text { get; set; }
    }

    /// <summary>Extrai o texto que se mostra de uma mensagem do protocolo. Para o que nao e texto, uma etiqueta.</summary>
    public static class MessageText
    {
        /// <summary>O texto a mostrar, ou null para mensagens que nao se mostram (reacoes, protocolo).</summary>
        public static string Describe(Message message)
        {
            if (message == null) return null;

            // mensagens "embrulhadas": efemeras, ver uma vez, enviadas por outro dispositivo, edicoes
            for (int depth = 0; depth < 5; depth++)
            {
                Message inner = Unwrap(message);
                if (inner == null) break;
                message = inner;
            }

            if (!string.IsNullOrEmpty(message.Conversation)) return message.Conversation;

            if (message.ExtendedTextMessage != null && !string.IsNullOrEmpty(message.ExtendedTextMessage.Text))
                return message.ExtendedTextMessage.Text;

            if (message.ImageMessage != null) return Tag("[foto]", message.ImageMessage.Caption);
            if (message.VideoMessage != null) return Tag("[video]", message.VideoMessage.Caption);
            if (message.AudioMessage != null) return message.AudioMessage.Ptt ? "[mensagem de voz]" : "[audio]";
            if (message.DocumentMessage != null) return Tag("[documento]", message.DocumentMessage.FileName);
            if (message.StickerMessage != null) return "[sticker]";
            if (message.ContactMessage != null) return Tag("[contacto]", message.ContactMessage.DisplayName);
            if (message.LocationMessage != null) return "[localizacao]";

            // o que o WhatsApp mostra de outra forma: videos redondos, sondagens, conversas com empresas, convites, localizacao em direto...
            if (message.PtvMessage != null) return Tag("[video]", message.PtvMessage.Caption);

            Message.Types.PollCreationMessage poll = message.PollCreationMessage ?? message.PollCreationMessageV2 ?? message.PollCreationMessageV3;
            if (poll != null)
            {
                // every option (WhatsApp allows 12), one per line, as the phone app lists them; voting is not here yet
                string options = string.Join("\n", poll.Options.Select(o => o.OptionName).Where(n => !string.IsNullOrEmpty(n)).Take(12).Select(n => "\u25CB " + n));
                string kind = poll.SelectableOptionsCount == 1 ? "escolhe uma" : "podes escolher várias";
                return "\U0001F4CA Sondagem: " + poll.Name + (options.Length > 0 ? "\n" + options : string.Empty) + "\n(" + kind + " · vota no WhatsApp do telemóvel principal)";
            }

            if (message.ButtonsMessage != null) return First(message.ButtonsMessage.ContentText, message.ButtonsMessage.Text, "[mensagem com botoes]");
            if (message.ListMessage != null) return First(message.ListMessage.Title, message.ListMessage.Description, "[lista]");
            if (message.TemplateMessage != null)
            {
                Message.Types.TemplateMessage.Types.HydratedFourRowTemplate h = message.TemplateMessage.HydratedTemplate ?? message.TemplateMessage.HydratedFourRowTemplate;
                return First(h != null ? h.HydratedContentText : null, h != null ? h.HydratedTitleText : null, "[mensagem de empresa]");
            }
            if (message.InteractiveMessage != null)
                return First(message.InteractiveMessage.Body != null ? message.InteractiveMessage.Body.Text : null, message.InteractiveMessage.Header != null ? message.InteractiveMessage.Header.Title : null, "[mensagem interativa]");
            if (message.ButtonsResponseMessage != null) return First(message.ButtonsResponseMessage.SelectedDisplayText, null, "[resposta]");
            if (message.ListResponseMessage != null) return First(message.ListResponseMessage.Title, message.ListResponseMessage.Description, "[resposta]");
            if (message.TemplateButtonReplyMessage != null) return First(message.TemplateButtonReplyMessage.SelectedDisplayText, null, "[resposta]");
            if (message.GroupInviteMessage != null) return Tag("[convite para grupo]", message.GroupInviteMessage.GroupName);
            if (message.LiveLocationMessage != null) return Tag("[localizacao em direto]", message.LiveLocationMessage.Caption);
            if (message.ContactsArrayMessage != null) return Tag("[contactos]", message.ContactsArrayMessage.DisplayName);
            if (message.EventMessage != null) return Tag("[evento]", message.EventMessage.Name);
            if (message.ProductMessage != null) return Tag("[produto]", message.ProductMessage.Body);
            if (message.OrderMessage != null) return Tag("[encomenda]", message.OrderMessage.OrderTitle);
            if (message.CallLogMesssage != null) return "[chamada]";

            // o que nao e conversa: reacoes, apagar/editar, fixar, votos, chaves, parte de um album (as fotos chegam a parte)
            if (message.ReactionMessage != null || message.EncReactionMessage != null) return null;
            if (message.ProtocolMessage != null) return null;
            if (message.PollUpdateMessage != null || message.KeepInChatMessage != null || message.PinInChatMessage != null) return null;
            if (message.SenderKeyDistributionMessage != null || message.FastRatchetKeySenderKeyDistributionMessage != null) return null;
            if (message.AlbumMessage != null || message.PlaceholderMessage != null || message.SecretEncryptedMessage != null) return null;
            if (message.EncEventResponseMessage != null || message.EncCommentMessage != null) return null;

            // sem texto conhecido: diz-se o tipo, para se perceber o que falta suportar
            string which = Which(message);
            return which == null ? "[mensagem nao suportada]" : "[mensagem nao suportada: " + which + "]";
        }

        private static string First(string a, string b, string fallback)
        {
            if (!string.IsNullOrEmpty(a)) return a;
            if (!string.IsNullOrEmpty(b)) return b;
            return fallback;
        }

        // o nome do campo do protocolo que a mensagem traz (para a etiqueta de "nao suportada")
        private static string Which(Message message)
        {
            try
            {
                foreach (Google.Protobuf.Reflection.FieldDescriptor f in Message.Descriptor.Fields.InFieldNumberOrder())
                {
                    if (f.Name == "messageContextInfo" || f.Name == "message_context_info") continue;
                    if (f.Accessor.HasValue(message)) return f.JsonName;
                }
            }
            catch (System.Exception) { }
            return null;
        }

        /// <summary>A referencia ao anexo (foto, video, audio, documento) da mensagem, ou null se nao tiver.</summary>
        public static ZapMedia ExtractMedia(Message message)
        {
            if (message == null) return null;
            for (int depth = 0; depth < 5; depth++)
            {
                Message inner = Unwrap(message);
                if (inner == null) break;
                message = inner;
            }

            string kind = null, caption = null, fileName = null;
            Google.Protobuf.ByteString thumb = null;
            if (message.ImageMessage != null) { kind = "image"; caption = message.ImageMessage.Caption; thumb = message.ImageMessage.JpegThumbnail; }
            else if (message.VideoMessage != null) { kind = "video"; caption = message.VideoMessage.Caption; thumb = message.VideoMessage.JpegThumbnail; }
            else if (message.PtvMessage != null) { kind = "video"; caption = message.PtvMessage.Caption; thumb = message.PtvMessage.JpegThumbnail; }
            else if (message.AudioMessage != null) { kind = "audio"; }
            else if (message.DocumentMessage != null) { kind = "document"; fileName = message.DocumentMessage.FileName; caption = message.DocumentMessage.Caption; }
            else if (message.StickerMessage != null) { kind = "sticker"; }
            if (kind == null) return null;

            Unison.Socket.Media.MediaAttachment attachment = Unison.Socket.Media.MediaAttachment.TryRead(message);
            if (attachment == null || !attachment.CanDownload) return null;

            int seconds = 0, width = 0, height = 0;
            string wave = null;
            if (message.ImageMessage != null) { width = (int)message.ImageMessage.Width; height = (int)message.ImageMessage.Height; }
            else if (message.VideoMessage != null) { width = (int)message.VideoMessage.Width; height = (int)message.VideoMessage.Height; seconds = (int)message.VideoMessage.Seconds; }
            else if (message.PtvMessage != null) { width = (int)message.PtvMessage.Width; height = (int)message.PtvMessage.Height; seconds = (int)message.PtvMessage.Seconds; }
            else if (message.StickerMessage != null) { width = (int)message.StickerMessage.Width; height = (int)message.StickerMessage.Height; }
            else if (message.AudioMessage != null)
            {
                seconds = (int)message.AudioMessage.Seconds;
                Google.Protobuf.ByteString w = message.AudioMessage.Waveform;
                if (w != null && w.Length > 0 && w.Length <= 256) wave = System.Convert.ToBase64String(w.ToByteArray());
            }

            return new ZapMedia
            {
                Seconds = seconds < 0 ? 0 : seconds,
                Width = width < 0 ? 0 : width,
                Height = height < 0 ? 0 : height,
                Wave = wave,
                Kind = kind,
                MimeType = attachment.Mimetype,
                FileName = fileName,
                Caption = caption,
                Thumb = thumb != null && thumb.Length > 0 ? System.Convert.ToBase64String(thumb.ToByteArray()) : null,
                MediaKey = System.Convert.ToBase64String(attachment.MediaKey),
                DirectPath = attachment.DirectPath,
                Url = attachment.Url,
                MediaType = attachment.MediaType,
                Length = attachment.FileLength
            };
        }

        /// <summary>Se a mensagem e uma resposta, devolve quem e o que foi citado; senao nulo.</summary>
        public static ZapQuote ExtractQuote(Message message)
        {
            if (message == null) return null;
            for (int depth = 0; depth < 5; depth++)
            {
                Message inner = Unwrap(message);
                if (inner == null) break;
                message = inner;
            }

            ContextInfo ctx = ContextOf(message);
            if (ctx == null || string.IsNullOrEmpty(ctx.StanzaId)) return null;

            string text = ctx.QuotedMessage != null ? Describe(ctx.QuotedMessage) : null;
            return new ZapQuote { Id = ctx.StanzaId, Sender = ctx.Participant, Text = string.IsNullOrEmpty(text) ? "mensagem" : text };
        }

        private static Message Open(Message message)
        {
            for (int depth = 0; depth < 5 && message != null; depth++)
            {
                Message inner = Unwrap(message);
                if (inner == null) break;
                message = inner;
            }
            return message;
        }

        // what a message carries beside its content: the one it answers, who it mentions, how long it lives
        private static ContextInfo ContextOf(Message m)
        {
            if (m.ExtendedTextMessage != null) return m.ExtendedTextMessage.ContextInfo;
            if (m.ImageMessage != null) return m.ImageMessage.ContextInfo;
            if (m.VideoMessage != null) return m.VideoMessage.ContextInfo;
            if (m.PtvMessage != null) return m.PtvMessage.ContextInfo;
            if (m.AudioMessage != null) return m.AudioMessage.ContextInfo;
            if (m.DocumentMessage != null) return m.DocumentMessage.ContextInfo;
            if (m.StickerMessage != null) return m.StickerMessage.ContextInfo;
            if (m.ContactMessage != null) return m.ContactMessage.ContextInfo;
            if (m.ContactsArrayMessage != null) return m.ContactsArrayMessage.ContextInfo;
            if (m.LocationMessage != null) return m.LocationMessage.ContextInfo;
            if (m.LiveLocationMessage != null) return m.LiveLocationMessage.ContextInfo;
            global::Proto.Message.Types.PollCreationMessage poll = m.PollCreationMessage ?? m.PollCreationMessageV2 ?? m.PollCreationMessageV3;
            return poll != null ? poll.ContextInfo : null;
        }

        /// <summary>Seconds this message lives in a conversation with disappearing messages; 0 when it stays.</summary>
        public static int Lifetime(Message message)
        {
            message = Open(message);
            ContextInfo c = message == null ? null : ContextOf(message);
            return c == null || c.Expiration == 0 || c.Expiration > 366u * 86400 ? 0 : (int)c.Expiration;
        }

        /// <summary>The place in a message, or null.</summary>
        public static ZapPlace ExtractPlace(Message message)
        {
            message = Open(message);
            if (message == null) return null;
            ZapPlace p;
            Google.Protobuf.ByteString thumb;
            if (message.LocationMessage != null)
            {
                Message.Types.LocationMessage l = message.LocationMessage;
                p = new ZapPlace { Latitude = l.DegreesLatitude, Longitude = l.DegreesLongitude, Name = l.Name, Address = l.Address, Live = l.IsLive };
                thumb = l.JpegThumbnail;
            }
            else if (message.LiveLocationMessage != null)
            {
                Message.Types.LiveLocationMessage l = message.LiveLocationMessage;
                p = new ZapPlace { Latitude = l.DegreesLatitude, Longitude = l.DegreesLongitude, Name = l.Caption, Live = true };
                thumb = l.JpegThumbnail;
            }
            else return null;
            if (!(p.Latitude >= -90 && p.Latitude <= 90 && p.Longitude >= -180 && p.Longitude <= 180)) return null;
            if (thumb != null && thumb.Length > 0 && thumb.Length < 200000) p.Thumb = System.Convert.ToBase64String(thumb.ToByteArray());
            return p;
        }

        /// <summary>The people in a contact message, or null.</summary>
        public static System.Collections.Generic.List<ZapPerson> ExtractPeople(Message message)
        {
            message = Open(message);
            if (message == null) return null;
            System.Collections.Generic.List<ZapPerson> all = new System.Collections.Generic.List<ZapPerson>();
            if (message.ContactMessage != null) all.Add(Person(message.ContactMessage));
            else if (message.ContactsArrayMessage != null) foreach (Message.Types.ContactMessage c in message.ContactsArrayMessage.Contacts.Take(50)) all.Add(Person(c));
            return all.Count == 0 ? null : all;
        }

        private static ZapPerson Person(Message.Types.ContactMessage c)
        {
            ZapPerson p = new ZapPerson { Name = c.DisplayName, Phones = new System.Collections.Generic.List<string>() };
            // a line that begins with a space goes on from the one before (RFC 2426)
            string card = (c.Vcard ?? string.Empty).Replace("\r\n", "\n").Replace("\n ", string.Empty).Replace("\n\t", string.Empty);
            foreach (string line in card.Split('\n'))
            {
                int at = line.IndexOf(':');
                if (at <= 0) continue;
                string head = line.Substring(0, at), value = line.Substring(at + 1).Trim();
                string[] parts = head.Split(';');
                string name = parts[0].Substring(parts[0].IndexOf('.') + 1).ToUpperInvariant();   // "item1.TEL"
                if (name == "FN" && string.IsNullOrWhiteSpace(p.Name)) p.Name = value.Replace("\\,", ",").Replace("\\;", ";");
                if (name != "TEL" || value.Length == 0 || value.Length > 40 || p.Phones.Count >= 8) continue;
                if (!p.Phones.Contains(value)) p.Phones.Add(value);
                foreach (string part in parts)
                    if (p.WhatsApp == null && part.StartsWith("waid=", System.StringComparison.OrdinalIgnoreCase))
                    {
                        string digits = new string(part.Substring(5).Where(ch => ch >= '0' && ch <= '9').ToArray());
                        if (digits.Length >= 6 && digits.Length <= 16) p.WhatsApp = digits;
                    }
            }
            return p;
        }

        private static Message Unwrap(Message m)
        {
            if (m.EphemeralMessage != null && m.EphemeralMessage.Message != null) return m.EphemeralMessage.Message;
            if (m.ViewOnceMessage != null && m.ViewOnceMessage.Message != null) return m.ViewOnceMessage.Message;
            if (m.ViewOnceMessageV2 != null && m.ViewOnceMessageV2.Message != null) return m.ViewOnceMessageV2.Message;
            if (m.DeviceSentMessage != null && m.DeviceSentMessage.Message != null) return m.DeviceSentMessage.Message;
            if (m.DocumentWithCaptionMessage != null && m.DocumentWithCaptionMessage.Message != null) return m.DocumentWithCaptionMessage.Message;
            if (m.EditedMessage != null && m.EditedMessage.Message != null) return m.EditedMessage.Message;
            if (m.ViewOnceMessageV2Extension != null && m.ViewOnceMessageV2Extension.Message != null) return m.ViewOnceMessageV2Extension.Message;
            if (m.BotInvokeMessage != null && m.BotInvokeMessage.Message != null) return m.BotInvokeMessage.Message;
            if (m.GroupMentionedMessage != null && m.GroupMentionedMessage.Message != null) return m.GroupMentionedMessage.Message;
            if (m.AssociatedChildMessage != null && m.AssociatedChildMessage.Message != null) return m.AssociatedChildMessage.Message;
            if (m.LimitSharingMessage != null && m.LimitSharingMessage.Message != null) return m.LimitSharingMessage.Message;
            return null;
        }

        private static string Tag(string tag, string text)
        {
            return string.IsNullOrEmpty(text) ? tag : tag + " " + text;
        }
    }
}

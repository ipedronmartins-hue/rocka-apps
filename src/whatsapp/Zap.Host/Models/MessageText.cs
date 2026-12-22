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
            if (kind == null) return null;

            Unison.Socket.Media.MediaAttachment attachment = Unison.Socket.Media.MediaAttachment.TryRead(message);
            if (attachment == null || !attachment.CanDownload) return null;

            return new ZapMedia
            {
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

            ContextInfo ctx = null;
            if (message.ExtendedTextMessage != null) ctx = message.ExtendedTextMessage.ContextInfo;
            else if (message.ImageMessage != null) ctx = message.ImageMessage.ContextInfo;
            else if (message.VideoMessage != null) ctx = message.VideoMessage.ContextInfo;
            else if (message.AudioMessage != null) ctx = message.AudioMessage.ContextInfo;
            else if (message.DocumentMessage != null) ctx = message.DocumentMessage.ContextInfo;
            else if (message.StickerMessage != null) ctx = message.StickerMessage.ContextInfo;
            else if (message.ContactMessage != null) ctx = message.ContactMessage.ContextInfo;
            else if (message.LocationMessage != null) ctx = message.LocationMessage.ContextInfo;
            if (ctx == null || string.IsNullOrEmpty(ctx.StanzaId)) return null;

            string text = ctx.QuotedMessage != null ? Describe(ctx.QuotedMessage) : null;
            return new ZapQuote { Id = ctx.StanzaId, Sender = ctx.Participant, Text = string.IsNullOrEmpty(text) ? "mensagem" : text };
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

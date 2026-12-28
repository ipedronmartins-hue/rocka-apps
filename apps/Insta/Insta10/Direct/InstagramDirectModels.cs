using Insta10.ProtocolProbe.Imaging;
using System;
using System.Collections.Generic;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Direct
{
    /// <summary>
    /// Uma conversa da caixa de entrada. Esta fase (5.5) so LISTA — abrir a
    /// conversa e enviar mensagem sao as fases 5.6 e 5.7.
    /// </summary>
    public sealed class InstagramDirectThread
    {
        public string ThreadId { get; set; }
        public string UserId { get; set; }
        public string Username { get; set; }
        public string Title { get; set; }
        public string Preview { get; set; }
        public string AvatarUrl { get; set; }
        public DateTimeOffset LastActivity { get; set; }
        public bool IsUnread { get; set; }
        public bool IsGroup { get; set; }
        /// <summary>Rocka — silenced by the owner, on every device of the account.</summary>
        public bool IsMuted { get; set; }
        /// <summary>Instagram's own split of the inbox: 0 primary, 1 general (and pending requests come from their own list).</summary>
        public int Folder { get; set; }
        public int ParticipantCount { get; set; }

        public BitmapImage AvatarSource
        {
            get { return RemoteImage.Create(AvatarUrl, RemoteImage.SmallAvatarWidth); }
        }

        public Visibility UnreadVisibility
        {
            get { return IsUnread ? Visibility.Visible : Visibility.Collapsed; }
        }

        /// <summary>Prévia em negrito quando não lida, como no aplicativo oficial.</summary>
        public FontWeight PreviewWeight
        {
            get
            {
                return IsUnread
                    ? Windows.UI.Text.FontWeights.SemiBold
                    : Windows.UI.Text.FontWeights.Normal;
            }
        }

        public string RelativeTime
        {
            get
            {
                if (LastActivity == DateTimeOffset.MinValue) return string.Empty;
                var delta = DateTimeOffset.UtcNow - LastActivity;
                if (delta.TotalMinutes < 1) return "agora";
                if (delta.TotalMinutes < 60) return ((int)delta.TotalMinutes) + " min";
                if (delta.TotalHours < 24) return ((int)delta.TotalHours) + " h";
                if (delta.TotalDays < 7) return ((int)delta.TotalDays) + " d";
                return ((int)(delta.TotalDays / 7)) + " sem";
            }
        }
    }

    /// <summary>Uma mensagem dentro de uma conversa.</summary>
    public sealed class InstagramDirectMessage
    {
        public string Id { get; set; }
        public string UserId { get; set; }
        public string Text { get; set; }
        public string ItemType { get; set; }
        // Rocka — what the conversation shows besides the words
        public string ClientContext { get; set; }
        public string VideoUrl { get; set; }
        /// <summary>Rocka — a voice message: its audio (m4a) and length.</summary>
        public string AudioUrl { get; set; }
        public int AudioMs { get; set; }
        /// <summary>The emojis under the message, one per person (as "❤️ 😂").</summary>
        public string Reactions { get; set; }
        /// <summary>The owner's own reaction, if any (so a second touch takes it back).</summary>
        public string MyReaction { get; set; }
        public string ReplyText { get; set; }
        public bool ReplyMine { get; set; }
        public bool IsMine { get; set; }
        public bool IsPlaceholder { get; set; }
        public DateTimeOffset Timestamp { get; set; }

        // Fase 5.10 — midia recebida na conversa.
        public string MediaUrl { get; set; }
        /// <summary>Rocka — where a shared post, reel or link leads, and whose it is, when the answer says.</summary>
        public string LinkUrl { get; set; }
        /// <summary>The engine's own object of a shared reel or post (an InstagramFeedItem), so it can be opened without the browser.</summary>
        public object SharedMedia { get; set; }
        public string SharedFrom { get; set; }
        public int MediaWidth { get; set; }
        public int MediaHeight { get; set; }

        public bool HasMedia { get { return !string.IsNullOrWhiteSpace(MediaUrl); } }

        public BitmapImage MediaSource
        {
            get { return RemoteImage.Create(MediaUrl, RemoteImage.MediaWidth); }
        }

        public Visibility MediaVisibility
        {
            get { return HasUsableMedia ? Visibility.Visible : Visibility.Collapsed; }
        }

        // Com imagem, o texto vira legenda opcional: se ele for so o rotulo
        // generico ("Enviou uma foto"), a propria imagem ja diz isso e repetir
        // seria ruido.
        // Fase 5.16: um balão de mídia sem imagem carregada aparecia como um
        // retângulo roxo vazio — pior que o rótulo de texto, porque não informa
        // nada. Se não há imagem, o texto volta.
        public Visibility TextVisibility
        {
            get
            {
                if (!HasUsableMedia) return Visibility.Visible;
                return IsPlaceholder ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        /// <summary>Confirma que a URL da mídia é utilizável pelo BitmapImage.</summary>
        public bool HasUsableMedia
        {
            get
            {
                if (!HasMedia) return false;
                Uri uri;
                if (!Uri.TryCreate(MediaUrl, UriKind.Absolute, out uri)) return false;
                return uri.Scheme == "https" || uri.Scheme == "http" || uri.Scheme == "ms-appdata";
            }
        }

        /// <summary>Altura de exibicao preservando a proporcao numa largura fixa.</summary>
        public double MediaDisplayHeight
        {
            get
            {
                if (MediaWidth <= 0 || MediaHeight <= 0) return 200;
                var altura = 210.0 * MediaHeight / MediaWidth;
                return Math.Max(80, Math.Min(280, altura));
            }
        }

        // Minha mensagem alinha a direita; a do outro, a esquerda. E o que
        // torna a conversa legivel sem precisar repetir o nome em cada balao.
        public HorizontalAlignment BubbleAlignment
        {
            get { return IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left; }
        }

        public Brush BubbleBackground
        {
            get
            {
                return IsMine
                    ? new SolidColorBrush(Color.FromArgb(255, 138, 58, 226))
                    : new SolidColorBrush(Color.FromArgb(255, 38, 38, 38));
            }
        }

        public Thickness BubblePadding
        {
            get { return HasMedia ? new Thickness(5, 5, 5, 6) : new Thickness(13, 8, 13, 8); }
        }

        public Thickness BubbleMargin
        {
            get { return IsMine ? new Thickness(60, 3, 8, 3) : new Thickness(8, 3, 60, 3); }
        }

        public double TextOpacity { get { return IsPlaceholder ? 0.75 : 1.0; } }

        public string TimeLabel
        {
            get
            {
                return Timestamp == DateTimeOffset.MinValue
                    ? string.Empty
                    : Timestamp.ToLocalTime().ToString("HH:mm");
            }
        }
    }

    public sealed class InstagramDirectThreadPage
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public InstagramDirectThread Thread { get; set; }
        public IList<InstagramDirectMessage> Messages { get; set; } = new List<InstagramDirectMessage>();
        public string OldestCursor { get; set; }
        /// <summary>Rocka — the newest of the owner's messages the other person has seen (null: unknown or none).</summary>
        public string SeenItemId { get; set; }
        public bool HasOlder { get; set; }

        public int RawItemCount { get; set; }
        public int DroppedCount { get; set; }
        public IList<string> RootKeys { get; set; } = new List<string>();
        public string RawBodyPreview { get; set; }

        public bool IsSuccess
        {
            get
            {
                return StatusCode >= 200 && StatusCode < 300 &&
                       !string.Equals(Status, "fail", StringComparison.OrdinalIgnoreCase);
            }
        }

        public string ToSafeLog()
        {
            var text = "Conversa: HTTP " + StatusCode + " | mensagens: " + Messages.Count +
                       " | bruto: " + RawItemCount;
            if (DroppedCount > 0) text += " | descartadas: " + DroppedCount;
            if (HasOlder) text += " | há mensagens mais antigas";
            if (Thread == null) text += " | thread não encontrada";
            if (RootKeys.Count > 0) text += " | raiz: " + string.Join(", ", RootKeys);
            if (!string.IsNullOrWhiteSpace(RawBodyPreview)) text += "\nResposta: " + RawBodyPreview;
            return text;
        }
    }

    public sealed class InstagramDirectSendResult
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public string ItemId { get; set; }
        /// <summary>Rocka — the conversation just made, when the call makes one.</summary>
        public string ThreadId { get; set; }
        public DateTimeOffset Timestamp { get; set; }
        public int AttemptCount { get; set; }
        public string FormVariant { get; set; }
        public IList<string> AttemptLog { get; set; } = new List<string>();
        public string RawBodyPreview { get; set; }

        public bool IsSuccess
        {
            get
            {
                return StatusCode >= 200 && StatusCode < 300 &&
                       !string.Equals(Status, "fail", StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>Rocka: it stopped before the step that puts it in the conversation (the file did not go up): surely not there.</summary>
        public bool NotPosted { get; set; }

        /// <summary>Rocka: Instagram itself said that it took the message. A page of another kind (maintenance, a check of the account) is also a 200.</summary>
        public bool IsProved
        {
            get { return IsSuccess && (string.Equals(Status, "ok", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(ItemId)); }
        }

        public string ToSafeLog()
        {
            var text = "Enviar mensagem: HTTP " + StatusCode + " | " + (IsSuccess ? "OK" : "falhou");
            if (AttemptCount > 1) text += " | tentativas: " + AttemptCount;
            if (!string.IsNullOrWhiteSpace(FormVariant)) text += " | formato: " + FormVariant;
            foreach (var linha in AttemptLog) text += "\n  · " + linha;
            if (!string.IsNullOrWhiteSpace(ItemId)) text += " | item: " + ItemId;
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            if (!string.IsNullOrWhiteSpace(RawBodyPreview)) text += "\nResposta: " + RawBodyPreview;
            return text;
        }
    }

    public sealed class InstagramDirectInbox
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public IList<InstagramDirectThread> Threads { get; set; } = new List<InstagramDirectThread>();

        public int PendingRequests { get; set; }
        public bool IsPending { get; set; }
        public int UnseenCount { get; set; }
        public string Seq { get; set; }          // where the inbox stands, for the live connection
        public string SnapshotAt { get; set; }
        public string OldestCursor { get; set; }
        public bool HasOlder { get; set; }

        // A instrumentacao que virou padrao do projeto desde a 4.5.1. Quatro
        // envelopes diferentes ja mudaram de formato sem aviso; sem estes
        // contadores, "0 conversas" nao distingue caixa vazia de parser errado.
        public int RawThreadCount { get; set; }
        public int DroppedCount { get; set; }
        public IList<string> RootKeys { get; set; } = new List<string>();
        public IList<string> InboxKeys { get; set; } = new List<string>();
        public string RawBodyPreview { get; set; }

        public bool IsSuccess
        {
            get
            {
                return StatusCode >= 200 && StatusCode < 300 &&
                       !string.Equals(Status, "fail", StringComparison.OrdinalIgnoreCase);
            }
        }

        public string ToSafeLog()
        {
            var text = (IsPending ? "Direct/pedidos" : "Direct") + ": HTTP " + StatusCode +
                       " | conversas: " + Threads.Count +
                       " | bruto: " + RawThreadCount;
            if (DroppedCount > 0) text += " | descartadas: " + DroppedCount;
            if (UnseenCount > 0) text += " | não lidas: " + UnseenCount;
            if (PendingRequests > 0) text += " | pedidos: " + PendingRequests;
            if (HasOlder) text += " | há conversas mais antigas";
            if (RootKeys.Count > 0) text += " | raiz: " + string.Join(", ", RootKeys);
            if (Threads.Count == 0 && InboxKeys.Count > 0)
                text += " | inbox: " + string.Join(", ", InboxKeys);
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            if (!string.IsNullOrWhiteSpace(RawBodyPreview)) text += "\nResposta: " + RawBodyPreview;
            return text;
        }
    }
}

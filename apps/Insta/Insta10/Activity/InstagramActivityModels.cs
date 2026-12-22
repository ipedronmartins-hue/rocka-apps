using Insta10.ProtocolProbe.Imaging;
using System;
using System.Collections.Generic;
using System.Globalization;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Activity
{
    /// <summary>
    /// Uma linha da tela de Atividade (curtida, comentario, novo seguidor,
    /// pedido de seguir). O texto ja vem montado pelo servidor em `args.text`,
    /// entao nao tentamos remontar a frase — so a exibimos.
    /// </summary>
    public sealed class InstagramActivityItem
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string ProfileId { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string ProfileImageUrl { get; set; }
        public string MediaThumbnailUrl { get; set; }
        public string MediaId { get; set; }
        public string ActionUrl { get; set; }
        public string RawType { get; set; }
        public string SourceBucket { get; set; }
        public DateTimeOffset Timestamp { get; set; }
        public bool IsNew { get; set; }

        // Fase 5.50 — a linha passa a conhecer as acoes que o Android mostra
        // diretamente na aba de notificacoes. Nao inferimos toda a semantica pelo
        // texto: friend_request_stories e os campos de friendship_status tem
        // prioridade; o texto e so fallback para envelopes antigos.
        public bool IsFollowRequest { get; set; }
        public bool CanFollow { get; set; }
        public bool IsFollowing { get; set; }
        public bool IsSuggestion { get; set; }

        // Cabecalho de secao e preenchido pela UI depois de ordenar a pagina.
        // Fica no proprio item para manter a ListView virtualizada, sem criar um
        // segundo ItemsControl aninhado (mais leve e mais seguro no W10M 15063).
        public string SectionLabel { get; set; }

        public BitmapImage ProfileImageSource
        {
            get { return RemoteImage.Create(ProfileImageUrl, RemoteImage.SmallAvatarWidth); }
        }

        public BitmapImage MediaThumbnailSource
        {
            get { return RemoteImage.Create(MediaThumbnailUrl, RemoteImage.GridThumbWidth); }
        }

        public Visibility MediaThumbnailVisibility
        {
            get { return string.IsNullOrWhiteSpace(MediaThumbnailUrl) ? Visibility.Collapsed : Visibility.Visible; }
        }

        public Visibility UnreadVisibility
        {
            get { return IsNew ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility SectionVisibility
        {
            get { return string.IsNullOrWhiteSpace(SectionLabel) ? Visibility.Collapsed : Visibility.Visible; }
        }

        public Visibility RequestActionsVisibility
        {
            get { return IsFollowRequest ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility FollowActionVisibility
        {
            get { return !IsFollowRequest && CanFollow ? Visibility.Visible : Visibility.Collapsed; }
        }

        public string FollowButtonText
        {
            get { return IsFollowing ? "Seguindo" : "Seguir"; }
        }

        public string RelativeTime
        {
            get
            {
                if (Timestamp == DateTimeOffset.MinValue) return string.Empty;
                var delta = DateTimeOffset.UtcNow - Timestamp;
                if (delta.TotalSeconds < 0) delta = TimeSpan.Zero;
                if (delta.TotalMinutes < 1) return "agora";
                if (delta.TotalMinutes < 60) return ((int)delta.TotalMinutes) + " min";
                if (delta.TotalHours < 24) return ((int)delta.TotalHours) + " h";
                if (delta.TotalDays < 7) return ((int)delta.TotalDays) + " d";
                if (delta.TotalDays < 35) return ((int)(delta.TotalDays / 7)) + " sem";
                return Timestamp.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture);
            }
        }
    }

    public sealed class InstagramActivityPage
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public IList<InstagramActivityItem> Items { get; set; } = new List<InstagramActivityItem>();

        public int NewCount { get; set; }
        public int OldCount { get; set; }
        public int FriendRequestCount { get; set; }
        public string NextMaxId { get; set; }

        /// <summary>Soma dos contadores de `counts` — o que vai para o bloco dinamico.</summary>
        public int BadgeCount { get; set; }

        // Mesma instrumentacao que resolveu o Feed na 4.5.1 e os Reels na 5.0.1.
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
            var text = "Atividade: HTTP " + StatusCode + " | itens: " + Items.Count +
                       " | novos: " + NewCount + " | anteriores: " + OldCount +
                       " | bruto: " + RawItemCount;
            if (FriendRequestCount > 0) text += " | solicitacoes: " + FriendRequestCount;
            if (!string.IsNullOrWhiteSpace(NextMaxId)) text += " | proxima pagina disponivel";
            if (DroppedCount > 0) text += " | descartados: " + DroppedCount;
            if (BadgeCount > 0) text += " | bloco: " + BadgeCount;
            if (RootKeys.Count > 0) text += " | raiz: " + string.Join(", ", RootKeys);
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            if (!string.IsNullOrWhiteSpace(RawBodyPreview)) text += "\nResposta: " + RawBodyPreview;
            return text;
        }
    }
}

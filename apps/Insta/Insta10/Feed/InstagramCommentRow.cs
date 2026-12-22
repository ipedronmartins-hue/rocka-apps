using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Feed
{
    /// <summary>
    /// Modelo leve apenas para a tela. Mantem InstagramComment como DTO de
    /// protocolo e concentra aqui estado visual (recuo, autor, thread aberta,
    /// curtir otimista), evitando recriar controles em StackPanel.
    /// </summary>
    public sealed class InstagramCommentRow : INotifyPropertyChanged
    {
        private bool _threadExpanded;
        private bool _threadLoading;
        private bool _showingTranslation;

        public InstagramComment Comment { get; set; }
        public bool IsReply { get; set; }
        public string ParentCommentId { get; set; }
        public bool IsAuthor { get; set; }

        public string Id { get { return Comment == null ? null : Comment.Id; } }
        public string Username { get { return Comment == null ? string.Empty : Comment.Username ?? string.Empty; } }
        public string Text
        {
            get
            {
                if (Comment == null) return string.Empty;
                if (_showingTranslation && !string.IsNullOrWhiteSpace(Comment.TranslatedText))
                    return Comment.TranslatedText;
                return Comment.Text ?? string.Empty;
            }
        }
        public string UserId { get { return Comment == null ? null : Comment.UserId; } }
        public BitmapImage ProfileImageSource { get { return Comment == null ? null : Comment.ProfileImageSource; } }
        public string CreatedText { get { return Comment == null ? string.Empty : Comment.CreatedText; } }
        public long ChildCommentCount { get { return Comment == null ? 0 : Comment.ChildCommentCount; } }

        public Thickness ContentMargin
        {
            get { return new Thickness(IsReply ? 36 : 0, 0, 0, 0); }
        }

        public Visibility VerifiedVisibility { get { return Comment != null && Comment.IsVerified ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility StoryRingVisibility { get { return Comment != null && Comment.HasActiveStory ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility AuthorVisibility { get { return IsAuthor ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility EditedVisibility { get { return Comment != null && Comment.IsEdited ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility TranslationVisibility
        {
            get
            {
                return Comment != null && !string.IsNullOrWhiteSpace(Comment.TranslatedText)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }
        public string TranslationActionText { get { return _showingTranslation ? Insta10.ProtocolProbe.Localization.LocalizationService.Text("Ver original") : Insta10.ProtocolProbe.Localization.LocalizationService.Text("Ver tradução"); } }

        public void ToggleTranslation()
        {
            if (Comment == null || string.IsNullOrWhiteSpace(Comment.TranslatedText)) return;
            _showingTranslation = !_showingTranslation;
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(TranslationActionText));
        }

        public Visibility ReplyActionVisibility { get { return Visibility.Visible; } }
        public Visibility ThreadActionVisibility
        {
            get
            {
                return !IsReply && ChildCommentCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public string ThreadActionText
        {
            get
            {
                if (_threadLoading) return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Carregando respostas...");
                if (_threadExpanded) return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Ocultar respostas");
                var n = ChildCommentCount;
                if (n == 1) return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Ver mais 1 resposta");
                return Insta10.ProtocolProbe.Localization.LocalizationService.Formato("Ver mais {0} respostas", n);
            }
        }

        public bool ThreadExpanded
        {
            get { return _threadExpanded; }
            set
            {
                if (_threadExpanded == value) return;
                _threadExpanded = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ThreadActionText));
            }
        }

        public bool ThreadLoading
        {
            get { return _threadLoading; }
            set
            {
                if (_threadLoading == value) return;
                _threadLoading = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ThreadActionText));
            }
        }

        public bool HasLiked { get { return Comment != null && Comment.HasLiked; } }
        public Visibility LikedVisibility { get { return HasLiked ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NotLikedVisibility { get { return HasLiked ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility LikeCountVisibility { get { return LikeCount > 0 ? Visibility.Visible : Visibility.Collapsed; } }
        public long LikeCount { get { return Comment == null ? 0 : Comment.LikeCount; } }
        public string LikeCountText { get { return FormatCount(LikeCount); } }

        private static string FormatCount(long value)
        {
            // Fase 5.76 — ver Formatacao.Contadores.
            if (value <= 0) return string.Empty;
            return Formatacao.Contadores.Abreviado(value);
        }

        public void NoteChildAdded()
        {
            if (Comment == null) return;
            Comment.ChildCommentCount++;
            _threadExpanded = true;
            OnPropertyChanged(nameof(ChildCommentCount));
            OnPropertyChanged(nameof(ThreadActionVisibility));
            OnPropertyChanged(nameof(ThreadExpanded));
            OnPropertyChanged(nameof(ThreadActionText));
        }

        public void ApplyLiked(bool liked)
        {
            if (Comment == null || Comment.HasLiked == liked) return;
            Comment.HasLiked = liked;
            Comment.LikeCount = Math.Max(0, Comment.LikeCount + (liked ? 1 : -1));
            OnPropertyChanged(nameof(HasLiked));
            OnPropertyChanged(nameof(LikedVisibility));
            OnPropertyChanged(nameof(NotLikedVisibility));
            OnPropertyChanged(nameof(LikeCount));
            OnPropertyChanged(nameof(LikeCountText));
            OnPropertyChanged(nameof(LikeCountVisibility));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}

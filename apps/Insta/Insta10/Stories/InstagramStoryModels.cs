using Insta10.ProtocolProbe.Imaging;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Stories
{
    public sealed class InstagramStoryTray : INotifyPropertyChanged
    {
        public string UserId { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string ProfileImageUrl { get; set; }
        public bool IsVerified { get; set; }
        public bool HasUnseen { get; set; }
        public ObservableCollection<InstagramStoryItem> Items { get; } = new ObservableCollection<InstagramStoryItem>();
        public BitmapImage ProfileImageSource { get { return RemoteImage.Create(ProfileImageUrl, RemoteImage.SmallAvatarWidth); } }
        public Visibility VerifiedVisibility { get { return IsVerified ? Visibility.Visible : Visibility.Collapsed; } }
        public string CountText { get { return Items.Count == 1 ? Insta10.ProtocolProbe.Localization.LocalizationService.Text("1 story") : Insta10.ProtocolProbe.Localization.LocalizationService.Formato("{0} stories", Items.Count); } }

        // =============================================================
        // Fase 5.109 - conta sugerida na faixa.
        //
        // O Android mostra, entre os Stories, contas que a pessoa AINDA NAO
        // SEGUE. E as desenha diferente: sem anel colorido, e com um selo
        // "+pessoa" no rodape do avatar. O nosso cliente desenhava todas
        // iguais, entao uma sugestao parecia Story de alguem conhecido.
        //
        // O sinal e `friendship_status.following` do proprio usuario da
        // bandeja. `true` por padrao: sem o campo, e melhor NAO marcar
        // ninguem do que marcar quem a pessoa segue.
        // =============================================================
        private bool _viewerSegue = true;

        public bool ViewerSegue
        {
            get { return _viewerSegue; }
            set
            {
                if (_viewerSegue == value) return;
                _viewerSegue = value;
                OnPropertyChanged();
                // Seguir tira o selo e devolve o anel. Sem estes avisos a
                // tela so mudaria na proxima carga da faixa.
                OnPropertyChanged(nameof(EhSugestao));
                OnPropertyChanged(nameof(SugestaoVisibility));
                OnPropertyChanged(nameof(UnseenVisibility));
                OnPropertyChanged(nameof(SeenVisibility));
            }
        }

        public bool EhSugestao { get { return !ViewerSegue; } }

        public Visibility SugestaoVisibility
        {
            get { return EhSugestao ? Visibility.Visible : Visibility.Collapsed; }
        }

        // Fase 4.3: o anel colorido so aparece quando ha story nao visto.
        // Depois de visto, o Instagram mostra um anel cinza fino.
        //
        // Fase 5.109: sugestao nao leva anel nenhum dos dois - no Android o
        // circulo dela e liso. Por isso as duas visibilidades passam a
        // depender tambem de `EhSugestao`.
        public Visibility UnseenVisibility { get { return HasUnseen && !EhSugestao ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility SeenVisibility { get { return !HasUnseen && !EhSugestao ? Visibility.Visible : Visibility.Collapsed; } }

        public void MarkSeen()
        {
            HasUnseen = false;
            OnPropertyChanged("HasUnseen");
            OnPropertyChanged("UnseenVisibility");
            OnPropertyChanged("SeenVisibility");
            OnPropertyChanged("SugestaoVisibility");
        }
        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }

    public sealed class InstagramStoryItem
    {
        public string Id { get; set; }
        public string Pk { get; set; }
        public int MediaType { get; set; }
        public string ImageUrl { get; set; }
        public string VideoUrl { get; set; }
        public DateTimeOffset TakenAt { get; set; }
        public int ExpiringAtUnix { get; set; }
        public bool HasAudio { get; set; }

        // Fase 5.44 — metadados usados pelo viewer Android.
        public bool HasLiked { get; set; }
        public bool RepliesDisabled { get; set; }
        public bool CommentsDisabled { get; set; }
        public bool IsSponsored { get; set; }
        public string AttributionText { get; set; }
        public string CtaText { get; set; }
        public string CtaUrl { get; set; }
        public BitmapImage ImageSource { get { return RemoteImage.Create(ImageUrl, RemoteImage.StoryWidth); } }
        public Visibility ImageVisibility { get { return string.IsNullOrWhiteSpace(VideoUrl) ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility VideoVisibility { get { return string.IsNullOrWhiteSpace(VideoUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public string TimeText
        {
            get
            {
                if (TakenAt == DateTimeOffset.MinValue) return string.Empty;
                var elapsed = DateTimeOffset.Now - TakenAt.ToLocalTime();
                if (elapsed.TotalMinutes < 1) return "agora";
                if (elapsed.TotalHours < 1) return ((int)elapsed.TotalMinutes) + " min";
                return ((int)Math.Min(23, elapsed.TotalHours)) + " h";
            }
        }
    }

    public sealed class InstagramStoriesPage
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public string ErrorType { get; set; }
        public string Status { get; set; }
        public string RequestMode { get; set; }
        public bool HasPayload { get; set; }
        public int RawTrayCount { get; set; }

        /// <summary>
        /// Fase 5.74 — bandejas sugeridas pelo algoritmo, descartadas. Fica no
        /// log para que "a bandeja sumiu" tenha explicacao verificavel.
        /// </summary>
        public int RecommendedTrayCount { get; set; }
        public int ParsedItemCount { get; set; }
        public ObservableCollection<InstagramStoryTray> Trays { get; } = new ObservableCollection<InstagramStoryTray>();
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
            return "Stories: HTTP " + StatusCode +
                   " | via: " + (string.IsNullOrWhiteSpace(RequestMode) ? "desconhecida" : RequestMode) +
                   " | bandejas: " + Trays.Count + "/" + RawTrayCount +
                   (RecommendedTrayCount > 0 ? " | sugeridas descartadas: " + RecommendedTrayCount : string.Empty) +
                   " | mídias: " + ParsedItemCount +
                   " | payload: " + (HasPayload ? "sim" : "não") +
                   (string.IsNullOrWhiteSpace(Status) ? string.Empty : " | status: " + Status) +
                   (string.IsNullOrWhiteSpace(ErrorType) ? string.Empty : " | erro: " + ErrorType) +
                   (string.IsNullOrWhiteSpace(Message) ? string.Empty : " | " + Message);
        }
    }
}

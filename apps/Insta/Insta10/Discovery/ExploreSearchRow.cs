using Insta10.ProtocolProbe.Imaging;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Discovery
{
    /// <summary>
    /// Fase 5.48 — linha unificada da pesquisa do Explorar.
    /// O Android mistura perfis, termos recentes e sugestões de texto na mesma
    /// lista. Manter um modelo único evita criar ListViews concorrentes num Lumia.
    /// </summary>
    public sealed class ExploreSearchRow
    {
        public InstagramUserSummary User { get; set; }
        public string Query { get; set; }
        public bool IsRecent { get; set; }
        public bool IsQuerySuggestion { get; set; }

        public string Title
        {
            get
            {
                if (User != null) return User.Username ?? string.Empty;
                return Query ?? string.Empty;
            }
        }

        public string Subtitle
        {
            get
            {
                if (User != null) return User.DisplayName;
                return IsRecent ? "Pesquisa recente" : string.Empty;
            }
        }

        public BitmapImage ProfileImageSource
        {
            get { return User == null ? null : User.ProfileImageSource; }
        }

        public Visibility AvatarVisibility
        {
            get { return User != null ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility SearchGlyphVisibility
        {
            get { return User == null && !IsRecent ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility ClockVisibility
        {
            get { return User == null && IsRecent ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility VerifiedVisibility
        {
            get { return User != null && User.IsVerified ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility RemoveVisibility
        {
            get { return IsRecent ? Visibility.Visible : Visibility.Collapsed; }
        }
    }
}

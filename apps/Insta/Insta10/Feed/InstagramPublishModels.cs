using System;
using System.Collections.Generic;
using System.Globalization;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;
using Insta10.ProtocolProbe.Imaging;

namespace Insta10.ProtocolProbe.Protocol
{
    // =====================================================================
    // Fase 5.29 — modelos da tela "Novo post".
    //
    // Cada tipo aqui corresponde a um campo REAL do endpoint
    // `api/v1/media/configure/`, confirmado no binário oficial do Instagram
    // 440.1.0.46.86 (varredura de strings dos classes*.dex):
    //
    //   location                        -> InstagramLocation
    //   usertags                        -> PhotoUserTag
    //   audience (default|besties)      -> FeedPublishOptions.CloseFriendsOnly
    //   disable_comments                -> FeedPublishOptions.DisableComments
    //   like_and_view_counts_disabled   -> FeedPublishOptions.HideLikeCount
    //   custom_accessibility_caption    -> FeedPublishOptions.AltText
    //   share_to_facebook               -> FeedPublishOptions.ShareToFacebook
    //
    // Nada aqui é enfeite: se um campo não pôde ser ligado ao servidor, ele
    // não existe neste arquivo nem na interface (decisão da 5.29).
    // =====================================================================

    /// <summary>
    /// Local retornado por `location_search/`. O `configure` só precisa de
    /// `Pk` + `Name`; os demais campos alimentam o subobjeto `location`.
    /// </summary>
    public sealed class InstagramLocation
    {
        public string Pk { get; set; }
        public string Name { get; set; }
        public string Address { get; set; }
        public string City { get; set; }
        public string ShortName { get; set; }
        public double Lat { get; set; }
        public double Lng { get; set; }
        public string ExternalSource { get; set; }
        public string FacebookPlacesId { get; set; }

        public string SubtitleText
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Address)) return Address;
                if (!string.IsNullOrWhiteSpace(City)) return City;
                return string.Empty;
            }
        }

        public Visibility SubtitleVisibility
        {
            get { return string.IsNullOrWhiteSpace(SubtitleText) ? Visibility.Collapsed : Visibility.Visible; }
        }
    }

    /// <summary>
    /// Uma pessoa marcada na foto. O Instagram posiciona a etiqueta com uma
    /// coordenada normalizada (0..1). Sem interface de arrastar, marcamos
    /// todas no centro (0.5, 0.5) — o servidor aceita, e a etiqueta fica
    /// reposicionável depois pelo app oficial.
    /// </summary>
    public sealed class PhotoUserTag
    {
        public string UserId { get; set; }
        public string Username { get; set; }
        public string ProfilePictureUrl { get; set; }
        public double X { get; set; }
        public double Y { get; set; }

        public PhotoUserTag()
        {
            X = 0.5;
            Y = 0.5;
        }

        public string UsernameText { get { return "@" + (Username ?? string.Empty); } }
        public BitmapImage ProfileImageSource { get { return RemoteImage.Create(ProfilePictureUrl, RemoteImage.SmallAvatarWidth); } }
    }

    /// <summary>
    /// Tudo o que a tela "Novo post" + "Mais opções" coleta antes de publicar.
    /// Passado inteiro para `PublishFeedPhotoAsync`.
    /// </summary>
    public sealed class FeedPublishOptions
    {
        public string Caption { get; set; }
        public InstagramLocation Location { get; set; }
        public IList<PhotoUserTag> UserTags { get; private set; }

        /// <summary>audience = "besties" quando ligado; senão "default".</summary>
        public bool CloseFriendsOnly { get; set; }
        public bool DisableComments { get; set; }
        public bool HideLikeCount { get; set; }
        public bool ShareToFacebook { get; set; }
        public string AltText { get; set; }

        public FeedPublishOptions()
        {
            Caption = string.Empty;
            UserTags = new List<PhotoUserTag>();
        }
    }
}

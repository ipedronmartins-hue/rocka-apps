using Insta10.ProtocolProbe.Imaging;
using System;
using System.Collections.Generic;
using Windows.UI.Xaml.Media.Imaging;

namespace Insta10.ProtocolProbe.Feed
{
    public sealed class InstagramComment
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string Username { get; set; }
        public string UserId { get; set; }
        public string ProfilePictureUrl { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public long LikeCount { get; set; }
        public bool HasLiked { get; set; }
        public bool IsVerified { get; set; }
        public bool HasActiveStory { get; set; }

        // Fase 5.41 — dados que o endpoint comments_v2 ja devolve e que a UI
        // antiga descartava. Eles permitem montar a mesma hierarquia visual do
        // Instagram Android sem criar uma requisicao por linha da lista.
        public long ChildCommentCount { get; set; }
        public IList<InstagramComment> PreviewChildComments { get; set; } = new List<InstagramComment>();
        public bool IsEdited { get; set; }
        public bool HasTranslation { get; set; }
        public string TranslatedText { get; set; }

        public BitmapImage ProfileImageSource
        {
            get
            {
                return RemoteImage.Create(ProfilePictureUrl, RemoteImage.SmallAvatarWidth);
            }
        }

        public string CreatedText
        {
            get
            {
                if (CreatedAt == DateTimeOffset.MinValue) return string.Empty;
                var elapsed = DateTimeOffset.Now - CreatedAt.ToLocalTime();
                if (elapsed.TotalMinutes < 1) return "agora";
                if (elapsed.TotalHours < 1) return ((int)elapsed.TotalMinutes) + " min";
                if (elapsed.TotalDays < 1) return ((int)elapsed.TotalHours) + " h";
                return ((int)elapsed.TotalDays) + " d";
            }
        }
    }
}

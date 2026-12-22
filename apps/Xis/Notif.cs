using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Xis
{
    /// <summary>One line of X's notifications: who (their faces), what (X's own sentence), and the post it is about.</summary>
    public sealed class Notif
    {
        public string Text { get; set; }
        public string Icon { get; set; }
        public string Url { get; set; }
        public string TweetId { get; set; }
        public string Quote { get; set; }
        public DateTimeOffset Time { get; set; }
        public List<string> Avatars { get; set; } = new List<string>();

        public string When { get { return XApi.Ago(Time); } }

        /// <summary>Someone's post to me (a reply, a mention): one that can be answered or liked from the toast. A like, a follow or a
        /// repost points at my own post, where that makes no sense.</summary>
        public bool CanAnswer
        {
            get
            {
                string i = (Icon ?? string.Empty).ToLowerInvariant();
                return !string.IsNullOrEmpty(TweetId) && !i.Contains("heart") && !i.Contains("like") && !i.Contains("person") && !i.Contains("follow") && !i.Contains("retweet") && !i.Contains("repost");
            }
        }
        public Visibility QuoteVisibility { get { return string.IsNullOrEmpty(Quote) ? Visibility.Collapsed : Visibility.Visible; } }

        // the faces in a row, small (as in the phone app)
        public IEnumerable<ImageSource> Faces
        {
            get
            {
                foreach (string a in Avatars.Take(4))
                {
                    Uri u;
                    if (Uri.TryCreate(a, UriKind.Absolute, out u)) yield return new BitmapImage(u) { DecodePixelWidth = 64, DecodePixelType = DecodePixelType.Logical };
                }
            }
        }

        // the mark on the left: a heart for likes, a person for follows, the two arrows for reposts, a bubble for replies
        public string Glyph
        {
            get
            {
                string i = (Icon ?? string.Empty).ToLowerInvariant();
                if (i.Contains("heart") || i.Contains("like")) return "";
                if (i.Contains("person") || i.Contains("follow")) return "";
                if (i.Contains("retweet") || i.Contains("repost")) return "";
                if (i.Contains("reply") || i.Contains("mention")) return "";
                if (i.Contains("bird") || i.Contains("x_") || i.Contains("logo")) return "";
                return "";
            }
        }

        public Brush GlyphBrush
        {
            get
            {
                string i = (Icon ?? string.Empty).ToLowerInvariant();
                if (i.Contains("heart") || i.Contains("like")) return new SolidColorBrush(Color.FromArgb(255, 0xF9, 0x18, 0x80));
                if (i.Contains("retweet") || i.Contains("repost")) return new SolidColorBrush(Color.FromArgb(255, 0x00, 0xBA, 0x7C));
                return new SolidColorBrush(Color.FromArgb(255, 0x1D, 0x9B, 0xF0));
            }
        }
    }
}

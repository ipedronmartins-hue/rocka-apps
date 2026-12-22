using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Xaml.Media;

namespace Cortana
{
    /// <summary>One post of the social tab, in the shape the shared PostCard wants (docs/ecossistema.md 2.4: Social lives in the Cortana).</summary>
    public sealed class SocialItem
    {
        public readonly Rocka.SocialPost Post;
        public SocialItem(Rocka.SocialPost p) { Post = p; }

        private static readonly Dictionary<string, Color> Colours = new Dictionary<string, Color>
        {
            { "x", Color.FromArgb(255, 0x1D, 0x9B, 0xF0) }, { "gram", Color.FromArgb(255, 0xE1, 0x30, 0x6C) },
            { "reddit", Color.FromArgb(255, 0xFF, 0x45, 0x00) }, { "zap", Color.FromArgb(255, 0x25, 0xD3, 0x66) }, { "tubo", Color.FromArgb(255, 0xFF, 0x00, 0x33) },
            { "bluesky", Color.FromArgb(255, 0x00, 0x85, 0xFF) }, { "mastodon", Color.FromArgb(255, 0x63, 0x64, 0xFF) }
        };
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string> { { "x", "X" }, { "gram", "Instagram" }, { "reddit", "Reddit" }, { "zap", "WhatsApp" }, { "tubo", "YouTube" }, { "bluesky", "Bluesky" }, { "mastodon", "Mastodon" } };
        private static readonly Dictionary<string, string> Marks = new Dictionary<string, string> { { "x", "X" }, { "gram", "" }, { "reddit", "r" }, { "zap", "" }, { "tubo", "" } };
        private static readonly Dictionary<string, Brush> Brushes = new Dictionary<string, Brush>();

        public string Who { get { return string.IsNullOrWhiteSpace(Post.Who) ? Post.Handle : Post.Who; } }
        public string Meta
        {
            get
            {
                string n; Names.TryGetValue(Post.App ?? string.Empty, out n);
                // WhatsApp: the group's name beside who wrote it ("grupo"/"conversa" alone say nothing)
                bool zapPlain = Post.App == "zap" && (Post.Handle == "grupo" || Post.Handle == "conversa");
                string handle = !string.IsNullOrEmpty(Post.Handle) && Post.Handle != Who && !zapPlain ? " · " + Post.Handle : string.Empty;
                return (n ?? Post.App) + handle + " · " + Ago(Post.Time);
            }
        }
        public string Body { get { return Post.Text; } }
        // rows of a list are not reached by the translator of the page
        public string ReplyWord { get { return L.T("responder", "reply"); } }
        public string LikeWord { get { return L.T("gosto", "like"); } }

        // ---- what can be done from the card itself (answered by the Zap and the X in the background) ----

        /// <summary>The WhatsApp conversation of a Zap message (null for the other networks).</summary>
        public string ZapChat
        {
            get
            {
                const string Prefix = "rocka-zap:?chat=";
                string link = Post.Link ?? string.Empty;
                return Post.App == "zap" && link.StartsWith(Prefix, StringComparison.Ordinal) ? Uri.UnescapeDataString(link.Substring(Prefix.Length)) : null;
            }
        }

        /// <summary>The post's number on the X (null for the other networks).</summary>
        public string TweetId
        {
            get
            {
                if (Post.App != "x") return null;
                Match m = Regex.Match(Post.Link ?? string.Empty, @"/status/(\d+)");
                return m.Success ? m.Groups[1].Value : null;
            }
        }

        /// <summary>Who an answer goes to: the group for a group message, otherwise the person.</summary>
        public string ReplyTo { get { return Post.App == "zap" && Post.Handle != "conversa" && Post.Handle != "grupo" && !string.IsNullOrEmpty(Post.Handle) ? Post.Handle : Who; } }

        public Windows.UI.Xaml.Visibility ReplyVisibility { get { return ZapChat != null || TweetId != null ? Windows.UI.Xaml.Visibility.Visible : Windows.UI.Xaml.Visibility.Collapsed; } }
        public Windows.UI.Xaml.Visibility LikeVisibility { get { return TweetId != null ? Windows.UI.Xaml.Visibility.Visible : Windows.UI.Xaml.Visibility.Collapsed; } }
        public string PhotoUrl { get { return string.IsNullOrEmpty(Post.Face) ? null : Post.Face; } }
        public string PictureUrl { get { return string.IsNullOrEmpty(Post.Image) ? null : Post.Image; } }
        public string Badge { get { string m; return Marks.TryGetValue(Post.App ?? string.Empty, out m) ? m : null; } }
        public Brush Accent
        {
            get
            {
                string key = Post.App ?? string.Empty;
                Brush b;
                if (!Brushes.TryGetValue(key, out b))
                {
                    Color c;
                    b = new SolidColorBrush(Colours.TryGetValue(key, out c) ? c : Color.FromArgb(255, 0x1E, 0x9B, 0xF0));
                    Brushes[key] = b;
                }
                return b;
            }
        }

        // "agora", "12 min", "3 h", "ontem", "27 nov" (docs/design.md, rule 10)
        private static string Ago(long unix)
        {
            if (unix <= 0) return string.Empty;
            DateTimeOffset when = DateTimeOffset.FromUnixTimeSeconds(unix);
            TimeSpan t = DateTimeOffset.UtcNow - when;
            if (t.TotalMinutes < 1) return L.T("agora", "now");
            if (t.TotalMinutes < 60) return (int)t.TotalMinutes + " min";
            if (t.TotalHours < 24) return (int)t.TotalHours + " h";
            if (t.TotalHours < 48) return L.T("ontem", "yesterday");
            return when.ToLocalTime().ToString("d MMM", L.Culture).Replace(".", string.Empty);
        }

        /// <summary>The post in its own app; the web page in our browser when that app is not there.</summary>
        public async Task OpenAsync()
        {
            Uri own = InApp(), web;
            if (own != null && await Windows.System.Launcher.LaunchUriAsync(own)) return;
            if (!string.IsNullOrEmpty(Post.Link) && Post.Link.StartsWith("http", StringComparison.Ordinal) && Uri.TryCreate(Post.Link, UriKind.Absolute, out web))
                await Rocka.Links.OpenAsync(web, false);
        }

        private Uri InApp()
        {
            string link = Post.Link ?? string.Empty;
            Match m;
            Uri u;
            if (link.StartsWith("rocka-", StringComparison.Ordinal)) return Uri.TryCreate(link, UriKind.Absolute, out u) ? u : null;
            if (Post.App == "x" && (m = Regex.Match(link, @"/status/(\d+)")).Success) return new Uri("rocka-x:?status=" + m.Groups[1].Value);
            if (Post.App == "gram" && link.Length > 0) return new Uri("rocka-gram:?url=" + Uri.EscapeDataString(link));
            if (Post.App == "reddit" && (m = Regex.Match(link, @"/comments/([a-z0-9]+)")).Success) return new Uri("rocka-reddit:?post=" + m.Groups[1].Value);
            return null;
        }

        /// <summary>Every app's recent posts, newest first, at most 150 (the list stays light).</summary>
        public static async Task<List<SocialItem>> LoadAsync()
        {
#if DEBUG
            return await Task.FromResult(Fakes.Social());
#else
            List<Rocka.SocialPost> all;
            try { all = await Rocka.SocialPost.ReadAllAsync(); } catch (Exception) { all = new List<Rocka.SocialPost>(); }
            return all.Take(150).Select(p => new SocialItem(p)).ToList();
#endif
        }
    }
}

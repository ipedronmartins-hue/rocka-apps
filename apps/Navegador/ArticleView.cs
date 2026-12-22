using System;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Navegador
{
    // The article drawn as text, shared by the apps that read in their own page (Cortana, Hub): the same look and the same two settings
    // (size of the text and the colours) everywhere, kept in each app's own settings.
    internal static class ArticleView
    {
        private static readonly string[][] Themes =
        {
            new[] { "#FF111111", "#FFE6E6E6", "#FF9A9AA0" },
            new[] { "#FFF4ECD8", "#FF3B3126", "#FF8A7A63" },
            new[] { "#FFFFFFFF", "#FF1A1A1A", "#FF6E6E6E" }
        };

        public static int Size
        {
            get { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue("rsize", out v) && v is int ? (int)v : 19; }
            set { ApplicationData.Current.LocalSettings.Values["rsize"] = Math.Max(14, Math.Min(32, value)); }
        }

        public static int Theme
        {
            get { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue("rtheme", out v) && v is int ? (int)v % Themes.Length : Application.Current.RequestedTheme == ApplicationTheme.Light ? 2 : 0; }
            set { ApplicationData.Current.LocalSettings.Values["rtheme"] = value % Themes.Length; }
        }

        private static Brush B(string hex)
        {
            uint v = Convert.ToUInt32(hex.Substring(1), 16);
            return new SolidColorBrush(Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v));
        }

        public static Brush Background { get { return B(Themes[Theme][0]); } }
        public static Brush Ink { get { return B(Themes[Theme][1]); } }
        public static Brush Muted { get { return B(Themes[Theme][2]); } }

        // fills the panel with the article: who wrote it, the title, then every piece in order
        public static void Build(Panel body, Article a)
        {
            string[] t = Themes[Theme];
            int size = Size;
            Brush ink = B(t[1]), muted = B(t[2]);
            body.Children.Clear();
            body.Children.Add(new TextBlock { Text = a.Site.ToUpperInvariant() + " · " + a.Minutes + Rocka.Lingua.T(" min de leitura", " min read"), FontFamily = new FontFamily("Segoe UI"), FontSize = 13, Foreground = muted, Margin = new Thickness(0, 0, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis });
            body.Children.Add(new TextBlock { Text = a.Title, FontFamily = new FontFamily("Segoe UI Semibold"), FontSize = size + 9, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18), LineHeight = (size + 9) * 1.2 });
            foreach (Piece p in a.Pieces)
            {
                switch (p.Kind)
                {
                    case "img":
                        Image img = new Image { Stretch = Stretch.Uniform, MaxHeight = 340, Margin = new Thickness(0, 6, 0, 16), HorizontalAlignment = HorizontalAlignment.Left };
                        Uri u;
                        if (Uri.TryCreate(p.Text, UriKind.Absolute, out u)) img.Source = new BitmapImage(u) { DecodePixelWidth = 480 };
                        body.Children.Add(img);
                        break;
                    case "h":
                        body.Children.Add(new TextBlock { Text = p.Text, FontFamily = new FontFamily("Segoe UI Semibold"), FontSize = size + 3, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 8) });
                        break;
                    case "q":
                        body.Children.Add(new Border { BorderBrush = muted, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(14, 0, 0, 0), Margin = new Thickness(0, 4, 0, 16), Child = new TextBlock { Text = p.Text, FontFamily = new FontFamily("Segoe UI"), FontStyle = Windows.UI.Text.FontStyle.Italic, FontSize = size, Foreground = muted, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.5 } });
                        break;
                    case "li":
                        body.Children.Add(new TextBlock { Text = "•  " + p.Text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 10), LineHeight = size * 1.5 });
                        break;
                    default:
                        body.Children.Add(new TextBlock { Text = p.Text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16), LineHeight = size * 1.5 });
                        break;
                }
            }
        }

        // what is shown while the article comes, or when there is none: the headline and the summary the feed gave, so the person is never left on a blank page
        public static void BuildPlain(Panel body, string source, string title, string summary, string picture)
        {
            string[] t = Themes[Theme];
            int size = Size;
            Brush ink = B(t[1]), muted = B(t[2]);
            body.Children.Clear();
            body.Children.Add(new TextBlock { Text = (source ?? string.Empty).ToUpperInvariant(), FontFamily = new FontFamily("Segoe UI"), FontSize = 13, Foreground = muted, Margin = new Thickness(0, 0, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis });
            Uri u;
            if (!string.IsNullOrEmpty(picture) && Uri.TryCreate(picture, UriKind.Absolute, out u))
                body.Children.Add(new Image { Source = new BitmapImage(u) { DecodePixelWidth = 480 }, Stretch = Stretch.Uniform, MaxHeight = 300, Margin = new Thickness(0, 0, 0, 14), HorizontalAlignment = HorizontalAlignment.Left });
            body.Children.Add(new TextBlock { Text = title, FontFamily = new FontFamily("Segoe UI Semibold"), FontSize = size + 9, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14), LineHeight = (size + 9) * 1.2 });
            if (!string.IsNullOrWhiteSpace(summary))
                body.Children.Add(new TextBlock { Text = summary, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.5 });
        }
    }
}

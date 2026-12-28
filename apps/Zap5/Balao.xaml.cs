using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media;

namespace Zap
{
    public sealed partial class Balao : UserControl
    {
        public Balao() { this.InitializeComponent(); }
    }

    /// <summary>
    /// Writes a message's text: addresses to touch, names of who is mentioned, *bold*, _italic_, ~struck~ and ```code``` as WhatsApp marks
    /// them, and at the end the time again, invisible, so the visible one (drawn over the corner) always has its room on the last line.
    /// </summary>
    public static class Rico
    {
        // around the name of who is mentioned (Bubble.Text); nobody can type them
        public const string Open = "\u0001", Close = "\u0002";

        private static readonly Regex Parts = new Regex(
            "(?<link>\\bhttps?://[^\\s<>\"\\u0001\\u0002]+|\\bwww\\.[^\\s<>\"\\u0001\\u0002]+)" +
            "|\\u0001(?<who>[^\\u0001\\u0002]+)\\u0002" +
            "|```(?<code>[^`]+)```" +
            "|(?<![\\w*])\\*(?<bold>[^\\s*](?:[^*\\n]*[^\\s*])?)\\*(?![\\w*])" +
            "|(?<![\\w_])_(?<slant>[^\\s_](?:[^_\\n]*[^\\s_])?)_(?![\\w_])" +
            "|(?<![\\w~])~(?<gone>[^\\s~](?:[^~\\n]*[^\\s~])?)~(?![\\w~])", RegexOptions.IgnoreCase);

        public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached("Of", typeof(object), typeof(Rico), new PropertyMetadata(null, OnOf));
        public static object GetOf(DependencyObject o) { return o.GetValue(OfProperty); }
        public static void SetOf(DependencyObject o, object value) { o.SetValue(OfProperty, value); }

        /// <summary>The text without the marks around names: to copy, to answer, to search.</summary>
        public static string Plain(string text) { return text == null ? null : text.Replace(Open, string.Empty).Replace(Close, string.Empty); }

        private static void OnOf(DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            TextBlock block = o as TextBlock;
            Bubble b = e.NewValue as Bubble;
            if (block == null) return;
            block.Inlines.Clear();
            bool none = b == null || b.IsDay || (string.IsNullOrEmpty(b.Text) && b.FootOver);
            block.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
            if (none) return;
            block.FontSize = string.IsNullOrEmpty(b.Text) ? 12 : b.TextSize;
            block.Foreground = b.Quiet ? b.Faint : b.Ink;
            block.FontStyle = b.Quiet ? FontStyle.Italic : FontStyle.Normal;
            if (!string.IsNullOrEmpty(b.Text))
            {
                try { Write(block, b); }
                catch (Exception) { block.Inlines.Clear(); block.Inlines.Add(new Run { Text = Plain(b.Text) }); }
                if (b.Jumbo) block.Inlines.Add(new LineBreak());
            }
            string foot = "\u00A0\u00A0\u00A0" + (b.Time ?? string.Empty).Replace(' ', '\u00A0') + (string.IsNullOrEmpty(b.Ticks) ? string.Empty : "\u00A0\u00A0" + b.Ticks);
            block.Inlines.Add(new Run { Text = (string.IsNullOrEmpty(b.Text) || b.Jumbo ? string.Empty : " ") + foot, FontSize = 12, FontStyle = FontStyle.Normal, Foreground = Ui.Clear });
        }

        private static void Write(TextBlock block, Bubble b)
        {
            string text = b.Text;
            int at = 0;
            if (!b.Quiet && !b.Jumbo)
                foreach (Match m in Parts.Matches(text))
                {
                    if (m.Index > at) block.Inlines.Add(new Run { Text = Plain(text.Substring(at, m.Index - at)) });
                    at = m.Index + m.Length;
                    if (m.Groups["link"].Success)
                    {
                        string shown = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '\'');
                        at = m.Index + shown.Length;
                        Uri uri;
                        if (!Uri.TryCreate(shown.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + shown : shown, UriKind.Absolute, out uri)) { block.Inlines.Add(new Run { Text = shown }); continue; }
                        Hyperlink link = new Hyperlink { Foreground = b.LinkBrush };
                        link.Inlines.Add(new Run { Text = shown });
                        link.Click += (s, a) => { Task opening = Rocka.Links.OpenAsync(uri); };
                        block.Inlines.Add(link);
                    }
                    else if (m.Groups["who"].Success) block.Inlines.Add(new Run { Text = m.Groups["who"].Value, FontWeight = FontWeights.SemiBold, Foreground = b.LinkBrush });
                    else if (m.Groups["code"].Success) block.Inlines.Add(new Run { Text = Plain(m.Groups["code"].Value), FontFamily = new FontFamily("Consolas") });
                    else if (m.Groups["bold"].Success) block.Inlines.Add(new Run { Text = Plain(m.Groups["bold"].Value), FontWeight = FontWeights.Bold });
                    else if (m.Groups["slant"].Success) block.Inlines.Add(new Run { Text = Plain(m.Groups["slant"].Value), FontStyle = FontStyle.Italic });
                    else block.Inlines.Add(new Run { Text = Plain(m.Groups["gone"].Value), TextDecorations = TextDecorations.Strikethrough });
                }
            if (at < text.Length) block.Inlines.Add(new Run { Text = Plain(text.Substring(at)) });
        }
    }
}

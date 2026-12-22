using System;
using Windows.UI;
using Windows.UI.Xaml.Media;

namespace Bluesky
{
    // the round avatar's stand-in: a colour and the initials, shown until the picture is there (or when it never comes)
    internal static class Look
    {
        private static readonly Color[] Colours =
        {
            Color.FromArgb(255, 0, 133, 255), Color.FromArgb(255, 193, 53, 132), Color.FromArgb(255, 16, 124, 16), Color.FromArgb(255, 216, 59, 1),
            Color.FromArgb(255, 0, 130, 153), Color.FromArgb(255, 104, 33, 122), Color.FromArgb(255, 180, 0, 0), Color.FromArgb(255, 80, 80, 90)
        };

        public static Brush Tint(string key)
        {
            int sum = 0;
            foreach (char c in key ?? string.Empty) sum += c;
            return new SolidColorBrush(Colours[sum % Colours.Length]);
        }

        public static string Initials(string name)
        {
            string[] parts = (name ?? string.Empty).Trim().TrimStart('@').Split(new[] { ' ', '.', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            string first = parts[0].Substring(0, 1);
            return (parts.Length == 1 ? first : first + parts[parts.Length - 1].Substring(0, 1)).ToUpperInvariant();
        }
    }
}

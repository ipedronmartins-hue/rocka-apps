using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Zap
{
    // what the person chose, kept in the app's settings
    internal static class Prefs
    {
        private static T Get<T>(string key, T fallback)
        {
            object v;
            return ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out v) && v is T ? (T)v : fallback;
        }

        private static void Set(string key, object value) { ApplicationData.Current.LocalSettings.Values[key] = value; }

        /// <summary>0 follows the phone, 1 light, 2 dark. Read once, when the app starts.</summary>
        public static int Theme { get { return Get("theme", 0); } set { Set("theme", value); } }
        public static bool EnterSends { get { return Get("enterSends", false); } set { Set("enterSends", value); } }
        public static int TextSize { get { return Math.Max(13, Math.Min(22, Get("textSize", 15))); } set { Set("textSize", value); } }
    }

    public interface IKeyed
    {
        /// <summary>Identity and visible state: a row whose key did not change is left alone.</summary>
        string Key { get; }
    }

    internal static class Ui
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly System.Globalization.CultureInfo InPt = new System.Globalization.CultureInfo("pt-PT");
        /// <summary>Dates and decimals as the app speaks: English on a phone that is not in Portuguese (list rows are bound, so Lang never reaches them).</summary>
        private static System.Globalization.CultureInfo Pt { get { return Rocka.Lang.English ? System.Globalization.CultureInfo.InvariantCulture : InPt; } }

        // a theme brush by its name; if the phone's theme does not have it, a plain grey rather than a crash
        public static Brush Res(string key)
        {
            try
            {
                object found;
                if (Application.Current.Resources.TryGetValue(key, out found) && found is Brush) return (Brush)found;
            }
            catch (Exception) { }
            return _grey ?? (_grey = new SolidColorBrush(Color.FromArgb(255, 118, 118, 118)));
        }

        private static Brush _grey;

        public static Brush Accent { get { return Res("SystemControlHighlightAccentBrush"); } }
        public static Brush Green { get { return Res("ZapGreenBrush"); } }
        public static Brush GreenDark { get { return Res("ZapGreenDarkBrush"); } }
        public static Brush Ink { get { return Res("SystemControlForegroundBaseHighBrush"); } }
        public static Brush Faint { get { return Res("SystemControlForegroundBaseMediumBrush"); } }
        public static Brush Card { get { return Res("SystemControlBackgroundChromeMediumBrush"); } }

        // bubbles: tinted green for mine, the card colour for the others; the theme decides how dark
        public static bool IsDark { get { try { return Application.Current.RequestedTheme == ApplicationTheme.Dark; } catch (Exception) { return true; } } }
        private static Brush _mineDark, _mineLight, _otherDark, _otherLight, _inkLight, _inkLightFaint, _tickBlue;
        private static Brush Solid(ref Brush slot, uint argb) { return slot ?? (slot = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb))); }
        public static Brush MineFill { get { return IsDark ? Solid(ref _mineDark, 0xFF005C4B) : Solid(ref _mineLight, 0xFFD9FDD3); } }
        // what arrives: Metro's neutral grey (no WhatsApp blue tint), so only the app's green carries colour (docs/design.md)
        public static Brush OtherFill { get { return IsDark ? Solid(ref _otherDark, 0xFF262628) : Solid(ref _otherLight, 0xFFE6E6E6); } }   // light: 1709 ChromeMedium, so it shows on a white page
        public static Brush MineInk { get { return IsDark ? White : Solid(ref _inkLight, 0xFF111B21); } }
        public static Brush MineFaint { get { return IsDark ? WhiteFaint : Solid(ref _inkLightFaint, 0xFF667781); } }
        public static Brush TickBlue { get { return Solid(ref _tickBlue, 0xFF34B7F1); } }

        private static Brush _clear;
        public static Brush Clear { get { return _clear ?? (_clear = new SolidColorBrush(Colors.Transparent)); } }

        /// <summary>True when the text is only emoji (at most <paramref name="max"/> of them, spaces allowed): such a message is shown large.</summary>
        public static bool IsEmojiOnly(string text, int max)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 40) return false;
            int count = 0;
            System.Globalization.TextElementEnumerator e = System.Globalization.StringInfo.GetTextElementEnumerator(text.Trim());
            while (e.MoveNext())
            {
                string el = (string)e.Current;
                if (string.IsNullOrWhiteSpace(el)) continue;
                int cp = char.IsSurrogatePair(el, 0) ? char.ConvertToUtf32(el, 0) : el[0];
                // joiners and variation selectors glue the parts of one emoji together (a family, a skin tone): not counted
                if (cp == 0x200D || (cp >= 0xFE00 && cp <= 0xFE0F) || (cp >= 0x1F3FB && cp <= 0x1F3FF)) continue;
                bool emoji = cp >= 0x1F000 || (cp >= 0x2600 && cp <= 0x27BF) || (cp >= 0x2B00 && cp <= 0x2BFF) || cp == 0x2764 || cp == 0x00A9 || cp == 0x00AE;
                if (!emoji) return false;
                if (++count > max) return false;
            }
            return count > 0;
        }

        private static Brush _white, _whiteFaint, _red;
        public static Brush White { get { return _white ?? (_white = new SolidColorBrush(Colors.White)); } }
        public static Brush WhiteFaint { get { return _whiteFaint ?? (_whiteFaint = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255))); } }
        public static Brush Red { get { return _red ?? (_red = new SolidColorBrush(Color.FromArgb(255, 232, 17, 35))); } }

        // a steady colour per person, for the names inside a group
        private static readonly uint[] Palette = { 0xE74856, 0x0099BC, 0x10893E, 0xF7630C, 0x8764B8, 0x00B7C3, 0xE3008C, 0x8E8CD8, 0x498205, 0xCA5010 };
        private static Brush[] _slots;

        public static Brush Slot(int slot)
        {
            if (_slots == null) _slots = new Brush[Palette.Length];
            int i = Math.Abs(slot) % Palette.Length;
            uint c = Palette[i];
            return _slots[i] ?? (_slots[i] = new SolidColorBrush(Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c)));
        }

        /// <summary>What fills a round picture: the photo when there is one, else the person's colour.</summary>
        public static Brush Face(ImageSource photo, int slot)
        {
            if (photo != null) return new ImageBrush { ImageSource = photo, Stretch = Stretch.UniformToFill };
            return Slot(slot);
        }

        /// <summary>Up to two letters for a picture with no photo; nothing for a bare phone number.</summary>
        public static string Initials(string name)
        {
            string first = null, second = null;
            foreach (string word in (name ?? string.Empty).Split(' '))
            {
                if (word.Length == 0 || !char.IsLetter(word[0])) continue;
                if (first == null) first = word.Substring(0, 1);
                else { second = word.Substring(0, 1); break; }
            }
            return first == null ? "#" : (first + second).ToUpper();
        }

        public static DateTime FromUnix(long seconds) { return Epoch.AddSeconds(seconds).ToLocalTime(); }

        public static string Clock(long seconds) { return seconds <= 0 ? string.Empty : FromUnix(seconds).ToString("HH:mm"); }

        /// <summary>Today the time, yesterday "ontem", this week the weekday, else the date.</summary>
        public static string When(long seconds)
        {
            if (seconds <= 0) return string.Empty;
            DateTime t = FromUnix(seconds);
            int days = (DateTime.Today - t.Date).Days;
            if (days <= 0) return t.ToString("HH:mm");
            if (days == 1) return Rocka.Lang.L("ontem");
            if (days < 7) return t.ToString("ddd", Pt);
            return t.ToString(t.Year == DateTime.Today.Year ? "d MMM" : "dd/MM/yy", Pt);
        }

        public static string Day(DateTime day)
        {
            int days = (DateTime.Today - day.Date).Days;
            if (days == 0) return Rocka.Lang.L("hoje");
            if (days == 1) return Rocka.Lang.L("ontem");
            return day.ToString(day.Year == DateTime.Today.Year ? "dddd, d 'de' MMMM" : "d 'de' MMMM 'de' yyyy", Pt);
        }

        public static string Size(long bytes)
        {
            if (bytes <= 0) return string.Empty;
            if (bytes < 1024 * 1024) return Math.Max(1, bytes / 1024) + " KB";
            return (bytes / 1048576.0).ToString("0.0", Pt) + " MB";
        }

        /// <summary>Makes the list show <paramref name="built"/> touching only the rows that changed, so nothing blinks.</summary>
        public static int Sync<T>(ObservableCollection<T> target, IList<T> built) where T : class, IKeyed
        {
            int added = 0;
            for (int i = 0; i < built.Count; i++)
            {
                if (i < target.Count)
                {
                    if (target[i].Key != built[i].Key) target[i] = built[i];
                }
                else
                {
                    target.Add(built[i]);
                    added++;
                }
            }
            while (target.Count > built.Count) target.RemoveAt(target.Count - 1);
            return added;
        }

        public static async Task<bool> ConfirmAsync(string title, string text, string yes)
        {
            ContentDialog d = new ContentDialog { Title = title, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, PrimaryButtonText = yes, SecondaryButtonText = "cancelar" };
            try { return await d.ShowAsync() == ContentDialogResult.Primary; }
            catch (Exception) { return false; }   // another dialog is already up
        }

        /// <summary>The digits of what was typed, as a WhatsApp address; null if it is not a phone number.</summary>
        public static string JidFromNumber(string typed)
        {
            System.Text.StringBuilder digits = new System.Text.StringBuilder();
            foreach (char c in typed ?? string.Empty) if (c >= '0' && c <= '9') digits.Append(c);
            string n = digits.ToString().TrimStart('0');
            if (n.Length == 9 && n[0] == '9') n = "351" + n;   // a Portuguese mobile number written without the country
            return n.Length < 8 || n.Length > 15 ? null : n + "@s.whatsapp.net";
        }
    }
}

using System;
using System.Globalization;

namespace Rocka.Ui
{
    /// <summary>
    /// The rules of a conversation shared by every app that talks (docs/design.md, regra 17), so the Zap, the Direct and the Telegram
    /// group and size their messages the same way: what makes one run of messages, and what is a message of emoji only.
    /// </summary>
    public static class Conversa
    {
        /// <summary>Two messages in a row belong to one run when the same person sent both within three minutes.</summary>
        public const int RunSeconds = 180;

        public static bool SameRun(bool mineA, string fromA, long secondsA, bool mineB, string fromB, long secondsB)
        {
            if (mineA != mineB) return false;
            if (!mineA && !string.Equals(fromA ?? string.Empty, fromB ?? string.Empty, StringComparison.Ordinal)) return false;
            return Math.Abs(secondsB - secondsA) <= RunSeconds;
        }

        /// <summary>A message made only of up to <paramref name="max"/> emoji (a family or a skin tone counts as one): shown large, with no bubble.</summary>
        public static bool IsEmojiOnly(string text, int max)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 40) return false;
            int count = 0;
            TextElementEnumerator e = StringInfo.GetTextElementEnumerator(text.Trim());
            while (e.MoveNext())
            {
                string el = (string)e.Current;
                if (string.IsNullOrWhiteSpace(el)) continue;
                int cp = char.IsSurrogatePair(el, 0) ? char.ConvertToUtf32(el, 0) : el[0];
                if (cp == 0x200D || (cp >= 0xFE00 && cp <= 0xFE0F) || (cp >= 0x1F3FB && cp <= 0x1F3FF)) continue;
                bool emoji = cp >= 0x1F000 || (cp >= 0x2600 && cp <= 0x27BF) || (cp >= 0x2B00 && cp <= 0x2BFF) || cp == 0x2764 || cp == 0x00A9 || cp == 0x00AE;
                if (!emoji) return false;
                if (++count > max) return false;
            }
            return count > 0;
        }

        /// <summary>The words of the day line, as the Zap writes them: "hoje", "ontem", "terça-feira, 9 de dezembro".</summary>
        public static string DayLine(DateTime day, DateTime today)
        {
            bool pt = Lingua.Pt;
            int days = (today.Date - day.Date).Days;
            if (days == 0) return Lingua.T("hoje", "today");
            if (days == 1) return Lingua.T("ontem", "yesterday");
            CultureInfo c = Lingua.Culture;
            return day.ToString(day.Year == today.Year ? (pt ? "dddd, d 'de' MMMM" : "dddd d MMMM") : (pt ? "d 'de' MMMM 'de' yyyy" : "d MMMM yyyy"), c);
        }
    }
}

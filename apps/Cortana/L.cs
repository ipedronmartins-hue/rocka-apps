using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Cortana
{
    // The app's languages. Every sentence the person sees goes through T, with the Portuguese and the English side by side in the code;
    // every other language is looked up from the English in lang\<code>.txt (one "english<TAB>translation" per line, \n for a new line).
    // A sentence missing in a file shows in English, never empty. Plain file read and split: nothing .NET Native could strip.
    internal static class L
    {
        /// <summary>The languages offered, in the order of the picker: code and the language's own name.</summary>
        public static readonly string[][] Languages =
        {
            new[] { "pt", "Português" }, new[] { "en", "English" }, new[] { "es", "Español" }, new[] { "fr", "Français" },
            new[] { "de", "Deutsch" }, new[] { "it", "Italiano" }, new[] { "uk", "Українська" }
        };

        public static bool Pt { get { return Profile.Lang == "pt"; } }
        /// <summary>Not Portuguese: every other language starts from the English text.</summary>
        public static bool En { get { return !Pt; } }

        public static string T(string pt, string en)
        {
            string lang = Profile.Lang;
            if (lang == "pt") return pt;
            if (lang == "en") return en;
            return Of(en, lang);
        }

        public static string[] T(string[] pt, string[] en)
        {
            string lang = Profile.Lang;
            if (lang == "pt") return pt;
            if (lang == "en") return en;
            return en.Select(e => Of(e, lang)).ToArray();
        }

        /// <summary>A sentence with blanks: T first, then {0}, {1}... filled in, so each language keeps its own word order.</summary>
        public static string F(string pt, string en, params object[] args) { return string.Format(Culture, T(pt, en), args); }

        private static string _loaded;
        private static Dictionary<string, string> _words;

        private static Dictionary<string, string> Words(string lang)
        {
            if (_loaded == lang && _words != null) return _words;
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                string path = Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "lang", lang + ".txt");
                foreach (string line in File.ReadAllLines(path, System.Text.Encoding.UTF8))
                {
                    int tab = line.IndexOf('\t');
                    if (tab <= 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                    string key = line.Substring(0, tab).Replace("\\n", "\n"), value = line.Substring(tab + 1).Replace("\\n", "\n");
                    if (value.Length > 0) d[key] = value;
                }
            }
            catch (Exception) { }
            _words = d;
            _loaded = lang;
            return d;
        }

        public static string Of(string en, string lang)
        {
            if (string.IsNullOrEmpty(en)) return en;
            Dictionary<string, string> words = Words(lang);
            string t;
            if (words.TryGetValue(en, out t)) return t;
            // a piece the code builds around: the spaces stay where they were
            string core = en.Trim();
            if (core.Length > 0 && core.Length != en.Length && words.TryGetValue(core, out t))
            {
                int at = en.IndexOf(core, StringComparison.Ordinal);
                return en.Substring(0, at) + t + en.Substring(at + core.Length);
            }
            // the same sentence with another capital letter (a word that starts a line in one place and sits mid-sentence in another)
            foreach (KeyValuePair<string, string> w in words)
                if (string.Equals(w.Key, en, StringComparison.OrdinalIgnoreCase))
                    return char.IsUpper(en[0]) ? char.ToUpper(w.Value[0]) + w.Value.Substring(1) : char.ToLower(w.Value[0]) + w.Value.Substring(1);
            return en;
        }

        /// <summary>The phone's language when it is one of ours, else English.</summary>
        public static string PhoneLanguage()
        {
#if DEBUG
            object asked = null;
            try { asked = Windows.Storage.ApplicationData.Current.LocalSettings.Values["demo-lang"]; } catch (Exception) { }   // the pictures made on the PC (Retratos)
            if (asked is string) return (string)asked;
#endif
            try
            {
                foreach (string tag in Windows.System.UserProfile.GlobalizationPreferences.Languages)
                {
                    string two = tag.Split('-')[0].ToLowerInvariant();
                    if (Languages.Any(l => l[0] == two)) return two;
                }
            }
            catch (Exception) { }
            return "en";
        }

        /// <summary>Dates, day names and numbers in the language chosen (and the country's variant where it matters).</summary>
        public static CultureInfo Culture
        {
            get
            {
                string c = Profile.CountryCode;
                string tag;
                switch (Profile.Lang)
                {
                    case "pt": tag = c == "BR" ? "pt-BR" : "pt-PT"; break;
                    case "en": tag = c == "US" ? "en-US" : "en-GB"; break;
                    case "es": tag = "es-ES"; break;
                    case "fr": tag = "fr-FR"; break;
                    case "de": tag = "de-DE"; break;
                    case "it": tag = "it-IT"; break;
                    case "uk": tag = "uk-UA"; break;
                    default: tag = "en-GB"; break;
                }
                try { return new CultureInfo(tag); } catch (Exception) { return CultureInfo.InvariantCulture; }
            }
        }
    }
}

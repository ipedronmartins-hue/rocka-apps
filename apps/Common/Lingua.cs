using System;

namespace Rocka
{
    /// <summary>
    /// The language of every app follows the phone's (Settings &gt; Time &amp; language): Portuguese when the phone is in Portuguese,
    /// otherwise its own language when the app has it, and English when not. Each sentence is written in both, side by side where it is used:
    /// <c>Lingua.T("guardar", "save")</c>. No resource files and no reflection, so .NET Native keeps it as it is.
    /// </summary>
    public static class Lingua
    {
        private static bool? _pt;

        /// <summary>The phone speaks Portuguese (pt-PT, pt-BR...).</summary>
        public static bool Pt
        {
            get
            {
                if (_pt == null)
                {
                    try
                    {
                        var langs = Windows.System.UserProfile.GlobalizationPreferences.Languages;
                        string first = langs.Count > 0 ? langs[0] : "pt";
                        _pt = first.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
                    }
                    catch (Exception) { _pt = true; }
#if DEBUG
                    object asked = null;
                    try { asked = Windows.Storage.ApplicationData.Current.LocalSettings.Values["demo-lang"]; } catch (Exception) { }   // the pictures made on the PC (Retratos)
                    if (asked is string) _pt = (string)asked == "pt";
#endif
                }
                return _pt.Value;
            }
        }

        public static string T(string pt, string en) { return Pt ? pt : Own(en); }

        // Any other language starts from the English and is looked up in the app's "lang\<code>.txt" (one "English TAB translation" per line,
        // made by tools/linguas.py). A sentence missing there shows in English, never empty.
        private static System.Collections.Generic.Dictionary<string, string> _own;

        private static string Own(string en)
        {
            if (string.IsNullOrEmpty(en)) return en;
            if (_own == null)
            {
                System.Collections.Generic.Dictionary<string, string> d = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
                try
                {
                    string code = Code;
                    string path = code == "en" ? string.Empty : System.IO.Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "lang", code + ".txt");
                    if (path.Length > 0 && System.IO.File.Exists(path))
                        foreach (string raw in System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8))
                        {
                            int tab = raw.IndexOf('\t');
                            if (tab > 0 && tab < raw.Length - 1) d[raw.Substring(0, tab).Replace("\\n", "\n")] = raw.Substring(tab + 1).Replace("\\n", "\n");
                        }
                }
                catch (Exception) { }
                _own = d;
            }
            string mine;
            if (_own.TryGetValue(en, out mine)) return mine;
            // a piece the code builds around (" characters", "Not sent: "): the spaces stay where they were
            string core = en.Trim();
            if (core.Length > 0 && core.Length != en.Length && _own.TryGetValue(core, out mine))
            {
                int at = en.IndexOf(core, StringComparison.Ordinal);
                return en.Substring(0, at) + mine + en.Substring(at + core.Length);
            }
            return en;
        }

        /// <summary>For dates and numbers. The apps only declare Portuguese, so the system's "current culture" is always that.</summary>
        public static System.Globalization.CultureInfo Culture
        {
            get
            {
                string code = Pt ? "pt-PT" : Code;
                if (!Pt && code != "de" && code != "es" && code != "fr" && code != "it" && code != "uk") code = "en-GB";
                try { return new System.Globalization.CultureInfo(code); } catch (Exception) { return System.Globalization.CultureInfo.InvariantCulture; }
            }
        }

        /// <summary>The phone's language, two letters ("pt", "en", "de"...).</summary>
        public static string Code
        {
            get
            {
#if DEBUG
                object asked = null;
                try { asked = Windows.Storage.ApplicationData.Current.LocalSettings.Values["demo-lang"]; } catch (Exception) { }
                if (asked is string) return (string)asked;
#endif
                try
                {
                    var langs = Windows.System.UserProfile.GlobalizationPreferences.Languages;
                    if (langs.Count > 0 && langs[0].Length >= 2) return langs[0].Substring(0, 2).ToLowerInvariant();
                }
                catch (Exception) { }
                return "en";
            }
        }
    }
}

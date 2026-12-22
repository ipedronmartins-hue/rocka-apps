using System;

namespace Rocka
{
    /// <summary>
    /// The language of every app follows the phone's (Settings &gt; Time &amp; language): Portuguese when the phone is in Portuguese,
    /// English otherwise (decided 29/11/2026: PT and EN). Each sentence is written in both, side by side where it is used:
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

        public static string T(string pt, string en) { return Pt ? pt : en; }
    }
}

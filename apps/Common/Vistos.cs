using System;
using System.Collections.Generic;
using System.Globalization;

namespace Rocka
{
    /// <summary>
    /// What was put away in one place is away in all: the lock (Trinco) and the home (Casa) each write one file of their own in the folder our apps share,
    /// and read both; of what they say about an app, the newest counts. A mark is how many and a number made from the words, never the words
    /// (apps/Trinco/Deslize.cs); "-" means that app was read since, so nothing of it is away. This half has nothing of Windows (tests/Casa.Tests).
    /// </summary>
    public static partial class Vistos
    {
        public const string Lido = "-";

        /// <summary>app, tab, when (ms), tab, mark; a line that is not that is left out.</summary>
        public static Dictionary<string, KeyValuePair<long, string>> Juntar(IEnumerable<string> textos)
        {
            Dictionary<string, KeyValuePair<long, string>> all = new Dictionary<string, KeyValuePair<long, string>>(StringComparer.Ordinal);
            foreach (string t in textos) foreach (string line in (t ?? string.Empty).Split('\n'))
                {
                    string[] p = line.Trim('\r').Split('\t'); long at; KeyValuePair<long, string> old;
                    if (p.Length != 3 || p[0].Length == 0 || p[2].Length == 0 || !long.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out at)) continue;
                    if (!all.TryGetValue(p[0], out old) || old.Key < at) all[p[0]] = new KeyValuePair<long, string>(at, p[2]);
                }
            return all;
        }
        public static string Escrever(Dictionary<string, KeyValuePair<long, string>> d)
        {
            List<string> l = new List<string>(); foreach (KeyValuePair<string, KeyValuePair<long, string>> e in d) l.Add(e.Key + "\t" + e.Value.Key.ToString(CultureInfo.InvariantCulture) + "\t" + e.Value.Value);
            return string.Join("\n", l);
        }
        public static bool Fora(Dictionary<string, KeyValuePair<long, string>> d, string app, string marca) { KeyValuePair<long, string> v; return d != null && d.TryGetValue(app, out v) && v.Value != Lido && v.Value == marca; }
    }
}

using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Rocka
{
    /// <summary>
    /// The bytes of a page or a feed as text: by the charset the server says, else by the one written in its first lines, else UTF-8. The
    /// phone's own ReadAsString takes a page that says nothing for Latin ("Ã©"), and .NET Native has no windows-1252.
    /// </summary>
    internal static class Letras
    {
        // what windows-1252 has where Latin-1 has nothing (0x80 to 0x9F): the euro, the quotes, the dashes
        private const string Mid = "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178";

        public static string Ler(byte[] body, string charset)
        {
            string name = (charset ?? string.Empty).Trim('"', '\'', ' ').ToLowerInvariant();
            if (name.Length == 0)
            {
                string head = Encoding.UTF8.GetString(body, 0, Math.Min(2048, body.Length));
                Match m = Regex.Match(head, "(?:<\\?xml[^>]*encoding|<meta[^>]*charset)\\s*=\\s*[\"']?\\s*([\\w-]+)", RegexOptions.IgnoreCase);
                name = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "utf-8";
            }
            if (name == "windows-1252" || name == "cp1252" || name == "iso-8859-1" || name == "latin1" || name == "iso-8859-15")
            {
                StringBuilder b = new StringBuilder(body.Length);
                foreach (byte c in body) b.Append(c >= 0x80 && c <= 0x9F ? Mid[c - 0x80] : name == "iso-8859-15" && c == 0xA4 ? '\u20AC' : (char)c);
                return b.ToString();
            }
            Encoding e;
            try { e = Encoding.GetEncoding(name); } catch (Exception) { e = Encoding.UTF8; }
            return e.GetString(body, 0, body.Length).TrimStart('\uFEFF');
        }
    }
}

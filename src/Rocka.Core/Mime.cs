using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rocka.Core
{
    // Decoding of e-mail headers and bodies (RFC 2047, quoted-printable, base64). Ported from the WP8.1 Gmail app.
    public static class Mime
    {
        // windows-1252, positions 0x80..0x9F
        private const string Cp1252 = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008DŽ\u008F\u0090‘’“”•–—˜™š›œ\u009DžŸ";

        public static string Decode(byte[] b, string charset)
        {
            string cs = (charset ?? "").ToLowerInvariant();
            if (cs == "" || cs == "utf-8" || cs == "utf8" || cs == "us-ascii")
                return Encoding.UTF8.GetString(b, 0, b.Length);

            // iso-8859-1 / windows-1252; other charsets are approximated
            StringBuilder sb = new StringBuilder(b.Length);
            foreach (byte x in b)
            {
                if (x >= 0x80 && x < 0xA0) sb.Append(Cp1252[x - 0x80]);
                else sb.Append((char)x);
            }
            return sb.ToString();
        }

        public static string DecodeWords(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"(\?=)\s+(=\?)", "$1$2");
            return Regex.Replace(s, @"=\?([^?\s]+)\?([bBqQ])\?([^?\s]*)\?=", m =>
            {
                try
                {
                    string cs = m.Groups[1].Value;
                    int star = cs.IndexOf('*');
                    if (star > 0) cs = cs.Substring(0, star);
                    byte[] data;
                    if (m.Groups[2].Value.ToLowerInvariant() == "b")
                        data = Convert.FromBase64String(PadBase64(m.Groups[3].Value));
                    else
                        data = QuotedPrintable(AsciiBytes(m.Groups[3].Value), true);
                    return Decode(data, cs);
                }
                catch (Exception)
                {
                    return m.Value;
                }
            });
        }

        public static Dictionary<string, string> ParseHeaders(byte[] raw)
        {
            string t = Encoding.UTF8.GetString(raw, 0, raw.Length);
            t = Regex.Replace(t, @"\r?\n[ \t]+", " ");
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string line in t.Split('\n'))
            {
                int i = line.IndexOf(':');
                if (i <= 0) continue;
                string k = line.Substring(0, i).Trim().ToLowerInvariant();
                if (!d.ContainsKey(k)) d[k] = line.Substring(i + 1).Trim();
            }
            return d;
        }

        // "Name" <a@b.c>  ->  Name ; with no name the address is kept
        public static string DisplayFrom(string raw)
        {
            string s = DecodeWords(raw).Trim();
            Match m = Regex.Match(s, "^\"?(.*?)\"?\\s*<([^>]+)>$");
            if (m.Success)
            {
                string name = m.Groups[1].Value.Trim();
                return name.Length > 0 ? name : m.Groups[2].Value;
            }
            return s;
        }

        public static bool TryParseDate(string raw, out DateTimeOffset date)
        {
            date = DateTimeOffset.MinValue;
            if (string.IsNullOrEmpty(raw)) return false;
            string s = Regex.Replace(raw, @"\s*\([^)]*\)", "").Trim();
            s = Regex.Replace(s, @"\s(GMT|UTC|UT)$", " +0000");
            return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }

        public static string DecodeBody(byte[] raw, string transferEncoding, string charset, bool isHtml)
        {
            byte[] bytes = DecodeTransfer(raw, transferEncoding);
            string text = Decode(bytes, charset);
            if (isHtml) text = HtmlToText(text);
            return text.Replace("\r\n", "\n").Replace("\r", "\n").Trim();
        }

        private static byte[] DecodeTransfer(byte[] raw, string enc)
        {
            string e = (enc ?? "").ToLowerInvariant();
            if (e == "base64")
            {
                StringBuilder sb = new StringBuilder(raw.Length);
                foreach (byte b in raw)
                {
                    char c = (char)b;
                    if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/')
                        sb.Append(c);
                }
                // the '=' padding was dropped above, so restore it; a part cut off in the middle ends in a partial group
                string clean = sb.ToString();
                int rem = clean.Length % 4;
                if (rem == 1) clean = clean.Substring(0, clean.Length - 1);
                else if (rem == 2) clean += "==";
                else if (rem == 3) clean += "=";
                try
                {
                    return Convert.FromBase64String(clean);
                }
                catch (FormatException)
                {
                    return new byte[0];
                }
            }
            if (e == "quoted-printable") return QuotedPrintable(raw, false);
            return raw;
        }

        private static byte[] QuotedPrintable(byte[] input, bool header)
        {
            List<byte> o = new List<byte>(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                byte b = input[i];
                if (b == (byte)'_' && header)
                {
                    o.Add(0x20);
                }
                else if (b == (byte)'=')
                {
                    if (i + 2 < input.Length && Hex(input[i + 1]) >= 0 && Hex(input[i + 2]) >= 0)
                    {
                        o.Add((byte)(Hex(input[i + 1]) * 16 + Hex(input[i + 2])));
                        i += 2;
                    }
                    else if (i + 1 < input.Length && input[i + 1] == (byte)'\n')
                    {
                        i += 1;
                    }
                    else if (i + 2 < input.Length && input[i + 1] == (byte)'\r' && input[i + 2] == (byte)'\n')
                    {
                        i += 2;
                    }
                    else
                    {
                        o.Add(b);
                    }
                }
                else
                {
                    o.Add(b);
                }
            }
            return o.ToArray();
        }

        private static int Hex(byte b)
        {
            if (b >= '0' && b <= '9') return b - '0';
            if (b >= 'A' && b <= 'F') return b - 'A' + 10;
            if (b >= 'a' && b <= 'f') return b - 'a' + 10;
            return -1;
        }

        private static byte[] AsciiBytes(string s)
        {
            byte[] b = new byte[s.Length];
            for (int i = 0; i < s.Length; i++) b[i] = (byte)s[i];
            return b;
        }

        private static string PadBase64(string s)
        {
            int r = s.Length % 4;
            return r == 0 ? s : s + new string('=', 4 - r);
        }

        private static string HtmlToText(string html)
        {
            html = Regex.Replace(html, @"<(script|style)[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            html = Regex.Replace(html, @"<br\s*/?>|</(p|div|tr|li|h\d)>", "\n", RegexOptions.IgnoreCase);
            html = Regex.Replace(html, @"<[^>]+>", "");
            html = html.Replace("&nbsp;", " ").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&#39;", "'");
            html = Regex.Replace(html, @"&#(\d+);", m =>
            {
                try { return ((char)int.Parse(m.Groups[1].Value)).ToString(); }
                catch (Exception) { return ""; }
            });
            html = html.Replace("&amp;", "&");
            html = Regex.Replace(html, @"[ \t]+\n", "\n");
            html = Regex.Replace(html, @"\n{3,}", "\n\n");
            return html;
        }
    }
}

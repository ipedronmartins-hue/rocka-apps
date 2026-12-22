using System.Text.RegularExpressions;

namespace Insta10.ProtocolProbe.Diagnostics
{
    public static class Redactor
    {
        // A key that names something secret (also inside a longer name, such as ig-set-authorization), in plain JSON or in JSON
        // escaped inside another string. "mid" only as a whole name: it is part of many harmless ones.
        private static readonly Regex SensitiveJson = new Regex(
            "(\\\\?\"(?:[A-Za-z0-9_\\-]*(?:authorization|sessionid|session_id|csrftoken|password|token|secret|cookie|two_factor_identifier)[A-Za-z0-9_\\-]*|mid)\\\\?\"\\s*:\\s*\\\\?\")(?:\\\\[^\"]|[^\"\\\\])+",
            RegexOptions.IgnoreCase);

        public static string SafePreview(string value, int maximumLength = 800)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var cleaned = SensitiveJson.Replace(value, "$1[REDACTED]");
            // the session token as Instagram writes it, wherever it stands (it has colons in it)
            cleaned = Regex.Replace(cleaned, "IGT:\\d+:[A-Za-z0-9._~+/=%\\-]+", "[REDACTED]");
            cleaned = Regex.Replace(cleaned, "(?i)(sessionid|csrftoken|authorization|enc_password|two_factor_identifier)=([^;\\s&]+)", "$1=[REDACTED]");
            cleaned = Regex.Replace(cleaned, "(?i)Bearer\\s+[A-Za-z0-9._~+/=:%\\-]+", "Bearer [REDACTED]");
            cleaned = Regex.Replace(cleaned, "(?i)#PWD_INSTAGRAM:\\d+:[^\\s&\"]+", "#PWD_INSTAGRAM:[REDACTED]");
            return cleaned.Length <= maximumLength ? cleaned : cleaned.Substring(0, maximumLength) + "…";
        }
    }
}

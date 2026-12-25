using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.System;

namespace Rocka
{
    // Web links of every app of the set open in our own browser (apps/Navegador), which answers to http and https.
    // When it is not installed, the phone's own browser takes the link, as before.
    internal static class Links
    {
        // the browser's package family name: its name and the hash of the signing publisher
        private const string Ours = "Rocka.Navegador_dq4cmwdyh1fdt";
        // the YouTube app of the set, which plays a video inside itself
        private const string Tube = "Rocka.Tubo_dq4cmwdyh1fdt";

        private static readonly Regex InText = new Regex(@"\bhttps?://[^\s<>""]+|\bwww\.[^\s<>""]+", RegexOptions.IgnoreCase);

        /// <summary>The id of the video an address stands for, for the forms of a YouTube link that name one; null otherwise.</summary>
        public static string YouTubeId(Uri uri)
        {
            if (uri == null) return null;
            string host = uri.Host.ToLowerInvariant();
            string id = null;
            if (host == "youtu.be") id = uri.AbsolutePath.Trim('/').Split('/')[0];
            else if (host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal))
            {
                string[] parts = uri.AbsolutePath.Trim('/').Split('/');
                if (parts.Length >= 2 && (parts[0] == "shorts" || parts[0] == "embed" || parts[0] == "live" || parts[0] == "v")) id = parts[1];
                else if (parts.Length >= 1 && parts[0] == "watch")
                    foreach (string q in uri.Query.TrimStart('?').Split('&'))
                        if (q.StartsWith("v=", StringComparison.Ordinal)) id = Uri.UnescapeDataString(q.Substring(2));
            }
            if (string.IsNullOrEmpty(id) || id.Length < 6 || id.Length > 20) return null;
            foreach (char c in id) if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_')) return null;
            return id;
        }


        // is that app on the phone? Asking first: launching a missing package makes the phone offer the Store instead
        internal static async Task<bool> Installed(Uri uri, string family)
        {
            try { return await Launcher.QueryUriSupportAsync(uri, LaunchQuerySupportType.Uri, family) == LaunchQuerySupportStatus.Available; }
            catch (Exception) { return false; }
        }

        /// <summary>Opens in our browser and nowhere else; false when it is not on the phone.</summary>
        public static async Task<bool> MetroAsync(string address)
        {
            Uri uri = new Uri(address);
            try { return await Installed(uri, Ours) && await Launcher.LaunchUriAsync(uri, new LauncherOptions { TargetApplicationPackageFamilyName = Ours }); }
            catch (Exception) { return false; }
        }

        public static Task<bool> OpenAsync(Uri uri) { return OpenAsync(uri, true); }

        /// <param name="youtubeApp">False to open a YouTube address in the browser instead of the YouTube app (used by that app itself).</param>
        public static async Task<bool> OpenAsync(Uri uri, bool youtubeApp)
        {
            if (uri == null) return false;
            string video = youtubeApp ? YouTubeId(uri) : null;
            if (video != null)
            {
                try
                {
                    Uri tube = new Uri("rocka-tubo:?v=" + Uri.EscapeDataString(video));
                    LauncherOptions options = new LauncherOptions { TargetApplicationPackageFamilyName = Tube };
                    if (await Installed(tube, Tube) && await Launcher.LaunchUriAsync(tube, options)) return true;
                }
                catch (Exception) { }   // not installed: the browser takes it
            }
            try
            {
                if (uri.Scheme == "http" || uri.Scheme == "https")
                {
                    LauncherOptions options = new LauncherOptions { TargetApplicationPackageFamilyName = Ours };
                    if (await Installed(uri, Ours) && await Launcher.LaunchUriAsync(uri, options)) return true;
                }
            }
            catch (Exception) { }
            try { return await Launcher.LaunchUriAsync(uri); }
            catch (Exception) { return false; }
        }

        public static Task<bool> OpenAsync(string address)
        {
            Uri uri;
            return Uri.TryCreate(address ?? string.Empty, UriKind.Absolute, out uri) ? OpenAsync(uri, true) : Task.FromResult(false);
        }

        /// <summary>The web addresses written in a text, in order, without the punctuation that ends a sentence.</summary>
        public static List<Uri> Find(string text, int most = 3)
        {
            List<Uri> found = new List<Uri>();
            if (string.IsNullOrEmpty(text)) return found;
            foreach (Match m in InText.Matches(text))
            {
                string address = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '\'');
                if (address.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) address = "https://" + address;
                Uri uri;
                if (Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Host.Contains(".")) found.Add(uri);
                if (found.Count >= most) break;
            }
            return found;
        }
    }
}

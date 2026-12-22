using System;
using System.Threading.Tasks;
using Windows.System;

namespace Cortana
{
    internal static class Web
    {
        // the browser of this set of apps (its package family name: name and the hash of the signing publisher)
        private const string Ours = "Rocka.Navegador_dq4cmwdyh1fdt";

        // article: our browser opens it in its reading mode (the mark tells it so); a browser that is not ours would only see an odd page address
        public static async Task OpenAsync(Uri uri, bool article = false)
        {
            try
            {
                LauncherOptions options = new LauncherOptions { TargetApplicationPackageFamilyName = Ours };
                Uri target = article ? new Uri(uri.AbsoluteUri.Split('#')[0] + "#leitura") : uri;
                // without our browser (it is optional), the phone's own takes the plain address, with no Store prompt
                if (await Launcher.QueryUriSupportAsync(target, LaunchQuerySupportType.Uri, Ours) == LaunchQuerySupportStatus.Available
                    && await Launcher.LaunchUriAsync(target, options)) return;
            }
            catch (Exception) { }
            await Launcher.LaunchUriAsync(uri);
        }
    }
}

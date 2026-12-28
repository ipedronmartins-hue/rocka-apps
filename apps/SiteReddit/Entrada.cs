using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Security.Credentials;
using Windows.Storage;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Navegador
{
    /// <summary>What the Reddit package adds to the site app: links from the other apps, the Share list, and the end of what the native version kept (docs/reddit.md).</summary>
    public sealed partial class App
    {
        // the post that waits: a file, as an address can be longer than a setting holds
        private static string Waiting { get { return Path.Combine(ApplicationData.Current.LocalFolder.Path, "partilha.txt"); } }

        static partial void SiteAddress(ref string url)
        {
            string asked = url ?? string.Empty;
            // rocka-reddit: links become pages of Reddit; no other address comes in from outside
            url = asked.StartsWith("rocka-reddit:", StringComparison.OrdinalIgnoreCase) ? Rotas.DaLigacao(asked) : string.Empty;
            try
            {
                if (File.Exists(Waiting))
                {
                    // one of long ago is forgotten: it would come up out of nowhere
                    if (url.Length == 0 && Math.Abs((DateTime.UtcNow - File.GetLastWriteTimeUtc(Waiting)).TotalMinutes) < 60) url = File.ReadAllText(Waiting);
                    File.Delete(Waiting);
                }
            }
            catch (Exception ex) { Log.Write("partilha: " + ex.Message); }
            var old = Task.Run(() => ForgetOldAsync());
        }

        // Reddit's own page for a new post opens in the app with what was shared; nothing goes out without the touch on its button. The share
        // window has no engine and Windows may not let it open an app: the post is kept until the Reddit opens
        protected override async void OnShareTargetActivated(ShareTargetActivatedEventArgs args)
        {
            var op = args.ShareOperation;
            TextBlock say = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 40, 16, 0) };
            Window.Current.Content = new Grid { Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x0E, 0x11, 0x13)), Children = { say } };
            Window.Current.Activate();
            try
            {
                string link = null, text = null, title = op.Data.Properties.Title;
                if (op.Data.Contains(StandardDataFormats.WebLink)) link = (await op.Data.GetWebLinkAsync()).AbsoluteUri;
                else if (op.Data.Contains(StandardDataFormats.Text)) text = await op.Data.GetTextAsync();
                File.WriteAllText(Waiting, Rotas.Publicar(title, link, text));
                bool opened = false;
                try { opened = await Launcher.LaunchUriAsync(new Uri("rocka-reddit:")); } catch (Exception) { }
                if (!opened) { say.Text = Rocka.Lang.L("Guardado. Abre o Reddit para acabar a publicação."); await Task.Delay(3500); }
                op.ReportCompleted();
            }
            catch (Exception ex) { say.Text = Rocka.Falhas.Say(ex); }
        }

        // until 4.0.47 the app read Reddit with a session copied from a browser. That session, its cookies and what was read with it leave the
        // phone, once; what fails is tried again at the next start
        private static async Task ForgetOldAsync()
        {
            var kept = ApplicationData.Current.LocalSettings.Values;
            if (kept.ContainsKey("limpo5")) return;
            bool all = true;
            try { PasswordVault v = new PasswordVault(); foreach (PasswordCredential c in v.RetrieveAll().Where(c => c.Resource == "RockaReddit").ToList()) v.Remove(c); } catch (Exception) { all = false; }
            try
            {
                using (HttpBaseProtocolFilter f = new HttpBaseProtocolFilter())
                    foreach (string at in new[] { "https://www.reddit.com/", "https://old.reddit.com/" })
                        foreach (HttpCookie c in f.CookieManager.GetCookies(new Uri(at)).ToList()) f.CookieManager.DeleteCookie(c);
            }
            catch (Exception) { all = false; }
            try
            {
                foreach (StorageFile f in await ApplicationData.Current.LocalFolder.GetFilesAsync())
                    if (f.Name.StartsWith("home.", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("cache-", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".rss", StringComparison.OrdinalIgnoreCase) || f.Name == "entrada.txt") await f.DeleteAsync();
                string shared = ApplicationData.Current.GetPublisherCacheFolder("resumos").Path;
                foreach (string name in new[] { "reddit.json", "social-reddit.json", "pessoas-reddit.json", "passos-reddit.json" }) File.Delete(Path.Combine(shared, name));
                Windows.UI.Notifications.TileUpdateManager.CreateTileUpdaterForApplication().Clear();
            }
            catch (Exception) { all = false; }
            if (all) kept["limpo5"] = true;
        }
    }
}

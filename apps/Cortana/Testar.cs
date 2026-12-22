using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Cortana
{
    /// <summary>
    /// "Eu > testar ligações": one bare request to the main server of each network, with no account and no cookies. It says what the PC
    /// cannot: whether this phone still trusts each certificate and still finds a common way to talk.
    /// </summary>
    internal static class Testar
    {
        private static readonly string[][] Servers =
        {
            new[] { "WhatsApp", "https://web.whatsapp.com/" }, new[] { "Instagram", "https://i.instagram.com/" }, new[] { "X", "https://x.com/" },
            new[] { "Reddit", "https://www.reddit.com/" }, new[] { "YouTube", "https://www.youtube.com/" }, new[] { "Google", "https://www.googleapis.com/" },
            new[] { "Google News", "https://news.google.com/" }, new[] { "Open-Meteo", "https://api.open-meteo.com/" }, new[] { "ESPN", "https://site.api.espn.com/" },
            new[] { "OpenStreetMap", "https://www.openstreetmap.org/" }, new[] { "MetroStore", "https://www.metrostore.my.id/" }
        };

        public static UIElement Build()
        {
            StackPanel page = new StackPanel { Padding = new Thickness(14, 4, 14, 24) };
            page.Children.Add(new TextBlock { Text = L.T("Vê se este telemóvel ainda consegue falar com cada serviço. Não usa as tuas contas.", "Checks whether this phone can still talk to each service. It does not use your accounts."), Style = Look("RkBody"), TextWrapping = TextWrapping.Wrap, MaxLines = 0, Margin = new Thickness(0, 0, 0, 12) });
            Button go = new Button { Content = L.T("testar", "test"), Style = Look("RkButton"), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 14) };
            StackPanel list = new StackPanel();
            go.Click += async (s, e) =>
            {
                go.IsEnabled = false;
                list.Children.Clear();
                try { await Task.WhenAll(Servers.Select(x => OneAsync(x, list))); }
                finally { go.IsEnabled = true; }
            };
            page.Children.Add(go);
            page.Children.Add(list);
            return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        }

        private static Style Look(string name) { return (Style)Application.Current.Resources[name]; }

        private static async Task OneAsync(string[] server, StackPanel list)
        {
            StackPanel row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            row.Children.Add(new TextBlock { Text = server[0], Style = Look("RkName") });
            TextBlock line = new TextBlock { Text = "…", Style = Look("RkMeta"), TextWrapping = TextWrapping.Wrap, MaxLines = 0 };
            row.Children.Add(line);
            list.Children.Add(row);
            string wrong = await TryAsync(new Uri(server[1]));
            line.Text = wrong ?? L.T("ligação boa", "connection good");
            if (wrong != null) line.Foreground = (Brush)Application.Current.Resources["RkError"];
        }

        // any answer is a good one, even a refusal: to get it, the phone and the server had to agree and the certificate had to be trusted
        private static async Task<string> TryAsync(Uri at)
        {
            HttpBaseProtocolFilter bare = new HttpBaseProtocolFilter { AllowAutoRedirect = false, AllowUI = false, CookieUsageBehavior = HttpCookieUsageBehavior.NoCookies };
            bare.CacheControl.ReadBehavior = HttpCacheReadBehavior.NoCache;
            bare.CacheControl.WriteBehavior = HttpCacheWriteBehavior.NoCache;
            using (bare)
            using (HttpClient http = new HttpClient(bare))
            using (CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            {
                try
                {
                    using (await http.GetAsync(at, HttpCompletionOption.ResponseHeadersRead).AsTask(stop.Token)) return null;
                }
                catch (OperationCanceledException) { return L.T("não respondeu em 15 segundos", "no answer in 15 seconds"); }
                catch (Exception ex)
                {
                    uint hr = unchecked((uint)ex.HResult);
                    string code = " (" + hr.ToString("X8") + ")";
                    switch (hr)
                    {
                        case 0x80072F05: return L.T("certificado fora de prazo: vê a data do telemóvel", "certificate out of date: check the phone's date") + code;
                        case 0x80072F06: case 0x80072F0D: case 0x80072F17: case 0x80072F8F: case 0x800B0109: case 0x80072F19: return L.T("o telemóvel recusa o certificado", "the phone refuses the certificate") + code;
                        case 0x80072F7D: case 0x80090326: case 0x80090331: return L.T("sem uma forma segura em comum com o servidor", "no secure way in common with the server") + code;
                        case 0x80072EE7: case 0x80072EFD: case 0x80072EE2: case 0x80072EFE: return L.T("sem ligação à internet, ou o servidor está parado", "no internet, or the server is down") + code;
                        default: return L.T("falhou", "failed") + code;
                    }
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml.Media;

namespace Cortana
{
    /// <summary>
    /// The apps that go with this one. It is their centre: they are listed here, opened from here, and the ones missing are looked
    /// for in the MetroStore. Each works without the others.
    /// </summary>
    internal sealed class SuiteApp
    {
        // the packages are all signed by the same publisher, so their family names end alike
        private const string Family = "_dq4cmwdyh1fdt";
        private const string Search = "https://www.metrostore.my.id/search?q=";

        public string Package, Open, Color, Summary;
        private string _name;
        /// <summary>Written in Portuguese below, read in the language of the Aura.</summary>
        public string Name { get { return Rocka.Nomes.De(_name, Profile.Lang); } set { _name = value; } }
        public string Pt, En, News = string.Empty;
        /// <summary>False: shown only where it is already installed, never offered.</summary>
        public bool Offered;
        public bool Installed;

        public string What { get { return L.T(Pt, En); } }
        public Uri Picture { get { return new Uri("ms-appx:///Assets/Suite/" + Package + ".png"); } }
        /// <summary>The dark plate every icon of the set stands on, the same as on its tile.</summary>
        public static Brush Plate { get { return new SolidColorBrush(Windows.UI.Color.FromArgb(255, 27, 34, 48)); } }
        public Brush Back
        {
            get { return new SolidColorBrush(Windows.UI.ColorHelper.FromArgb(0xFF, Convert.ToByte(Color.Substring(1, 2), 16), Convert.ToByte(Color.Substring(3, 2), 16), Convert.ToByte(Color.Substring(5, 2), 16))); }
        }

        private static readonly SuiteApp[] All =
        {
            // Relay is not offered to anyone before the author of its engine agrees to it being given out (docs/zap-plano.md)
            new SuiteApp { Package = "Zap5", Name = "Relay", Pt = "conversas do WhatsApp", En = "WhatsApp chats", Open = "rocka-zap:", Color = "#128C5E", Summary = "zap" },
            new SuiteApp { Package = "GramDirect", Name = "Ping", Pt = "mensagens do Instagram", En = "Instagram messages", Open = "rocka-gramdirect:", Color = "#6A00FF", Summary = "gram", Offered = true },
            new SuiteApp { Package = "Gram", Name = "Shutter", Pt = "Instagram", En = "Instagram", Open = "rocka-gram:", Color = "#D80073", Offered = true },
            new SuiteApp { Package = "Xis", Name = "Flock", Pt = "X", En = "X", Open = "rocka-x:", Color = "#1477B8", Summary = "x", Offered = true },
            new SuiteApp { Package = "Reddit", Name = "Reddit", Pt = "comunidades e comentários", En = "communities and comments", Open = "rocka-reddit:", Color = "#D13A00", Summary = "reddit", Offered = true },
            new SuiteApp { Package = "Tubo", Name = "Short", Pt = "vídeos do YouTube", En = "YouTube videos", Open = "rocka-tubo:", Color = "#A20025", Offered = true },
            new SuiteApp { Package = "Notas", Name = "Notas", Pt = "notas e lembretes", En = "notes and reminders", Open = "rocka-notas:", Color = "#A66A00", Offered = true },
            new SuiteApp { Package = "Agenda", Name = "Agenda", Pt = "eventos e calendário", En = "events and calendar", Open = "rocka-agenda:", Color = "#C43501", Offered = true },
            // the rest of the set, shown where it is installed
            new SuiteApp { Package = "Gmail", Name = "Gmail", Pt = "o teu correio", En = "your mail", Open = "rocka-gmail:", Color = "#C5221F", Summary = "gmail" },
            new SuiteApp { Package = "Bluesky", Name = "Bluesky", Pt = "Bluesky", En = "Bluesky", Open = "rocka-bluesky:", Color = "#0063B1", Summary = "bluesky", News = "?avisos=1" },
            new SuiteApp { Package = "Mastodon", Name = "Mastodon", Pt = "Mastodon", En = "Mastodon", Open = "rocka-mastodon:", Color = "#5B4BD6", Summary = "mastodon", News = "?avisos=1" },
            new SuiteApp { Package = "Noticias", Name = "Notícias", Pt = "jogos, desporto e notícias", En = "games, sport and news", Open = "rocka-noticias:", Color = "#C50F1F" },
            new SuiteApp { Package = "Som", Name = "Stream", Pt = "rádio e música", En = "radio and music", Open = "rocka-som:", Color = "#00767A" },
            new SuiteApp { Package = "Fotos", Name = "Fotos", Pt = "as fotografias do telemóvel", En = "the phone's photos", Open = "rocka-fotos:", Color = "#881798" },
            new SuiteApp { Package = "Clipe", Name = "Clipe", Pt = "fotos e vídeos editados", En = "edited photos and videos", Open = "rocka-clipe:", Color = "#B24A09" },
            new SuiteApp { Package = "Nuvem", Name = "Nuvem", Pt = "ficheiros no Google Drive", En = "files in Google Drive", Open = "rocka-nuvem:", Color = "#0063B1" },
            new SuiteApp { Package = "Tempo", Name = "Tempo", Pt = "a previsão", En = "the forecast", Open = "rocka-tempo:", Color = "#2D7D9A" },
            new SuiteApp { Package = "Mapas", Name = "Mapas", Pt = "mapas e caminhos", En = "maps and routes", Open = "rocka-mapas:", Color = "#0B6E3F" }
        };

        /// <summary>The app that left a summary; null when it is not one of the set.</summary>
        public static SuiteApp Of(string summary) { return All.FirstOrDefault(a => a.Summary != null && a.Summary == summary); }

        /// <summary>Opened at what is new, when the app has a place for it.</summary>
        public async Task GoNewsAsync()
        {
            try { await Windows.System.Launcher.LaunchUriAsync(new Uri(Open + News)); } catch (Exception) { }
        }

        /// <summary>Installed ones first, in the order above; then the ones that can be had.</summary>
        public static async Task<List<SuiteApp>> LoadAsync()
        {
            foreach (SuiteApp a in All)
            {
#if DEBUG
                a.Installed = a.Package != "Agenda";   // on the PC the other apps are not there: one missing, to see how that looks
#else
                a.Installed = await Rocka.Links.Installed(new Uri(a.Open), "Rocka." + a.Package + Family);
#endif
            }
            await Task.CompletedTask;
            return All.Where(a => a.Installed).Concat(All.Where(a => !a.Installed && a.Offered)).ToList();
        }

        /// <summary>The app, or its place in the MetroStore when it is not on the phone. False when neither opened.</summary>
        public async Task<bool> GoAsync()
        {
            try { return await Windows.System.Launcher.LaunchUriAsync(new Uri(Installed ? Open : Search + Uri.EscapeDataString(Name))); }
            catch (Exception) { return false; }
        }
    }
}

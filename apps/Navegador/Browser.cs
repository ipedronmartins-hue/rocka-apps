using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml.Media;

namespace Navegador
{
    /// <summary>
    /// The live tile of a site app (Claude, ChatGPT...): the last five pages opened there, by their titles, in turn - on those sites a
    /// page's title is the conversation's name. Only titles kept, in the app's settings; nothing of the page itself.
    /// </summary>
    internal static class SiteTile
    {
        private const string Key = "siteTile";
        private static string _last;

        public static void Note(string title, string url)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(title) || title == _last) return;
                string name = SiteConfig.Name;
                if (name == "Reddit" || name == "Galeria") return;   // what somebody reads there, or the names of their albums, is not for the Start screen
                // the site's own home title ("Claude", "ChatGPT") says nothing new; a conversation's title does
                string clean = title.Replace(" - " + name, string.Empty).Replace(" | " + name, string.Empty).Trim();
                if (clean.Length == 0 || string.Equals(clean, name, StringComparison.OrdinalIgnoreCase) || (url ?? string.Empty).StartsWith("about:")) return;
                _last = title;
                List<string> list = ((ApplicationData.Current.LocalSettings.Values[Key] as string) ?? string.Empty)
                    .Split('\n').Where(s => s.Length > 0 && s != clean).ToList();
                list.Insert(0, clean);
                if (list.Count > 5) list.RemoveRange(5, list.Count - 5);
                ApplicationData.Current.LocalSettings.Values[Key] = string.Join("\n", list);
                Show(name, list);
            }
            catch (Exception) { }   // the tile is an extra: it never stops the page
        }

        private static void Show(string name, List<string> titles)
        {
            Windows.UI.Notifications.TileUpdater u = Windows.UI.Notifications.TileUpdateManager.CreateTileUpdaterForApplication();
            u.EnableNotificationQueue(true);
            u.Clear();
            int n = 0;
            foreach (string t in titles)
            {
                string e = Esc(t.Length > 90 ? t.Substring(0, 90) + "…" : t);
                Windows.Data.Xml.Dom.XmlDocument x = new Windows.Data.Xml.Dom.XmlDocument();
                x.LoadXml("<tile><visual>"
                    + "<binding template=\"TileMedium\" branding=\"name\"><text hint-style=\"captionSubtle\">recente</text><text hint-style=\"caption\" hint-wrap=\"true\" hint-maxLines=\"3\">" + e + "</text></binding>"
                    + "<binding template=\"TileWide\" branding=\"nameAndLogo\"><text hint-style=\"captionSubtle\">conversa recente</text><text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"2\">" + e + "</text></binding>"
                    + "<binding template=\"TileLarge\" branding=\"nameAndLogo\"><text hint-style=\"captionSubtle\">conversa recente</text><text hint-style=\"subtitle\" hint-wrap=\"true\">" + e + "</text></binding>"
                    + "</visual></tile>");
                u.Update(new Windows.UI.Notifications.TileNotification(x) { Tag = "c" + n++ });
            }
        }

        private static string Esc(string s) { return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }
    }

    // one tab of the engine, as the bar and the tab list show it
    public sealed class Tab : INotifyPropertyChanged
    {
        private string _title = Rocka.Lang.L("Novo separador");
        private string _url = string.Empty;

        public int Id;
        public bool CanForward;
        /// <summary>Its page was let go of to give memory back; it loads again when shown.</summary>
        public bool Unloaded;

        private bool _active, _loading;

        public string Title
        {
            get { return _title; }
            set { _title = string.IsNullOrWhiteSpace(value) ? Host : value; Changed("Title"); Changed("Shown"); }
        }

        public string Url
        {
            get { return _url; }
            set { _url = value ?? string.Empty; Changed("Url"); Changed("Host"); Changed("Shown"); Changed("Sub"); Changed("Letter"); Changed("Fill"); }
        }

        public bool IsBlank { get { return _url.Length == 0 || _url.StartsWith("about:", StringComparison.OrdinalIgnoreCase); } }

        public string Host { get { return IsBlank ? Rocka.Lang.L("início") : Browser.Host(_url); } }

        // what the tab list shows
        public string Shown { get { return IsBlank ? Rocka.Lang.L("novo separador") : _title; } }
        public string Sub { get { return _loading ? Rocka.Lang.L("a carregar...") : IsBlank ? Rocka.Lang.L("página inicial") : Host; } }
        public string Letter { get { string h = Host; return h.Length == 0 ? "?" : h.Substring(0, 1).ToUpperInvariant(); } }
        public Brush Fill { get { return new SolidColorBrush(IsBlank ? Browser.BrandColor : Browser.ColorForHost(Host)); } }

        public bool Active
        {
            get { return _active; }
            set { if (_active == value) return; _active = value; Changed("Edge"); Changed("EdgeWidth"); }
        }

        public bool Loading
        {
            get { return _loading; }
            set { if (_loading == value) return; _loading = value; Changed("Sub"); }
        }

        // the open tab is outlined in the brand colour
        public Brush Edge { get { return Browser.Resource(_active ? "Brand" : "Hairline"); } }
        public Windows.UI.Xaml.Thickness EdgeWidth { get { return new Windows.UI.Xaml.Thickness(_active ? 2 : 1); } }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    // a shortcut on the start page
    public sealed class Site
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public string Letter { get { return string.IsNullOrEmpty(Name) ? "?" : Name.Substring(0, 1).ToUpperInvariant(); } }
        public Brush Fill { get { return new SolidColorBrush(Browser.ColorForSite(Name, Url)); } }
    }

    // a page visited lately, shown on the start page
    public sealed class Recent
    {
        public string Title { get; set; }
        public string Url { get; set; }
        public string Host { get { return Browser.Host(Url); } }
        public string Letter { get { string h = Host; return h.Length == 0 ? "?" : h.Substring(0, 1).ToUpperInvariant(); } }
        public Brush Fill { get { return new SolidColorBrush(Browser.ColorForHost(Host)); } }
    }

    internal static class Browser
    {
        // device pixels per CSS pixel; the phone's own 4 leaves only 360 of width
        // the width of the page, in CSS pixels, for each text size: small, medium, large (the phone's own is 360 on a 950 XL)
        public static readonly double[] Widths = { 480, 411, 360 };
        public static readonly string[] ScaleNames = { "pequeno", "médio", "grande" };

        public static int ScaleIndex
        {
            get { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue("scale", out v) && v is int && (int)v >= 0 && (int)v < 3 ? (int)v : 1; }
            set { ApplicationData.Current.LocalSettings.Values["scale"] = value; }
        }

        // device pixels per CSS pixel: 3.5 on a 1440-wide screen, 1.75 on a 720-wide one, so a page looks the same on both
        public static string PageScale
        {
            get
            {
                var d = Windows.Graphics.Display.DisplayInformation.GetForCurrentView();
                double narrow = Math.Min(d.ScreenWidthInRawPixels, d.ScreenHeightInRawPixels);
                return (narrow / Widths[ScaleIndex]).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        // the search engines the settings offer: name, search address, home page
        public static readonly string[][] Engines =
        {
            new[] { "Google", "https://www.google.pt/search?q=%s", "https://www.google.pt/" },
            new[] { "DuckDuckGo", "https://duckduckgo.com/?q=%s", "https://duckduckgo.com/" },
            new[] { "Bing", "https://www.bing.com/search?q=%s", "https://www.bing.com/" },
            new[] { "Ecosia", "https://www.ecosia.org/search?q=%s", "https://www.ecosia.org/" },
            new[] { "Yandex", "https://yandex.com/search/?text=%s", "https://yandex.com/" }   // new ones at the end: the choice is kept by its place
        };

        /// <summary>The phone's first language, as "pt-PT".</summary>
        public static string Language
        {
            get
            {
                try { return Windows.System.UserProfile.GlobalizationPreferences.Languages[0]; }
                catch (Exception) { return "en-US"; }
            }
        }

        /// <summary>The languages sites can be asked for; the first is the phone's own. Each has its (empty) file in locales, or the engine asks for English.</summary>
        public static readonly string[] SiteLanguages = { "", "ar", "bg", "cs", "da", "de", "el", "en-GB", "en-US", "es", "fa", "fi", "fr", "he", "hi", "hr", "hu", "id", "it", "ja", "ko", "lt", "lv", "nl", "pl", "pt-BR", "pt-PT", "ro", "ru", "sk", "sl", "sr", "sv", "th", "tr", "uk", "vi", "zh-CN", "zh-TW" };

        public static string SiteLanguage
        {
            get { return ApplicationData.Current.LocalSettings.Values["sitelang"] as string ?? string.Empty; }
            set { ApplicationData.Current.LocalSettings.Values["sitelang"] = value; }
        }

        /// <summary>The language the engine has to be told, or nothing when it finds the right one by itself: the one chosen, or the phone's when its region speaks another.</summary>
        public static string WantedLanguage()
        {
            if (SiteLanguage.Length > 0) return SiteLanguage;
            string mine = Language, two = mine.Split('-')[0];
            if (Engine.Region().Split('-')[0].Equals(two, StringComparison.OrdinalIgnoreCase)) return string.Empty;
            return SiteLanguages.FirstOrDefault(l => l.Length > 0 && l.Equals(mine, StringComparison.OrdinalIgnoreCase)) ?? SiteLanguages.FirstOrDefault(l => l == two) ?? (two == "en" ? "en-US" : string.Empty);
        }

        public static string LanguageName(string code)
        {
            if (code.Length == 0) return Rocka.Lang.L("a do telemóvel");
            try { return new Windows.Globalization.Language(code).NativeName; } catch (Exception) { return code; }
        }

        /// <summary>Windows' own words in the app (the on and off of a switch) in the phone's language, not in the one the package was made in.</summary>
        public static void UsePhoneLanguage()
        {
            try { Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = Language; }
            catch (Exception ex) { Log.Write("lingua: " + ex.Message); }
        }

        private static bool Portuguese { get { return Language.StartsWith("pt", StringComparison.OrdinalIgnoreCase); } }

        public static string SearchFor(string words) { return SearchTemplate.Replace("%s", Uri.EscapeDataString(words)); }

        /// <summary>What was typed, as an address: one already, a site's name, or a search. Always a real address: the engine's own search is taken by MainPage.Page.cs.</summary>
        public static string Resolve(string typed)
        {
            string t = (typed ?? string.Empty).Trim();
            if (t.Length == 0) return "about:blank";
            string low = t.ToLowerInvariant();
            Uri u;
            if (low.StartsWith("about:") || low.StartsWith("data:") || low.StartsWith("blob:")) return t;
            if ((low.StartsWith("http://") || low.StartsWith("https://") || low.StartsWith("file:")) && Uri.TryCreate(t, UriKind.Absolute, out u)) return t;
            bool number = t.All(c => char.IsDigit(c) || c == '.' || c == ':' || c == ',') && t.Count(c => c == '.') != 3;   // 3.14 and 12:30 are looked for; 192.168.1.1 is a place
            if (!number && !low.StartsWith("javascript:") && t.IndexOf(' ') < 0 && t.IndexOf("://", StringComparison.Ordinal) < 0 && (t.IndexOf('.') > 0 || t.IndexOf(':') > 0 || low.StartsWith("localhost"))
                && !t.EndsWith(".") && Uri.TryCreate("http://" + t, UriKind.Absolute, out u) && u.Host.Length > 0) return "http://" + t;
            return SearchFor(t);
        }

        public static int EngineIndex
        {
            get { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue("engine", out v) && v is int && (int)v >= 0 && (int)v < Engines.Length ? (int)v : 0; }
            set { ApplicationData.Current.LocalSettings.Values["engine"] = value; }
        }

        public static string SearchTemplate { get { return EngineIndex == 0 && !Portuguese ? "https://www.google.com/search?q=%s" : Engines[EngineIndex][1]; } }

        /// <summary>Downloads finished by the engine and not yet copied to the phone's own folder (file names).</summary>
        public static string[] Unsaved { get { return ((ApplicationData.Current.LocalSettings.Values["unsaved"] as string) ?? string.Empty).Split('|').Where(n => n.Length > 0).ToArray(); } }

        public static void SetUnsaved(string name, bool on)
        {
            IEnumerable<string> all = Unsaved.Where(n => n != name);
            ApplicationData.Current.LocalSettings.Values["unsaved"] = string.Join("|", (on ? new[] { name }.Concat(all) : all).Take(12));   // a setting holds 8 KB
        }

        // the sites whose sound goes on with the screen off, chosen one by one in the menu
        public static bool KeepsSound(string host) { return ("|" + (ApplicationData.Current.LocalSettings.Values["sound"] as string) + "|").Contains("|" + host + "|"); }

        public static void KeepSound(string host, bool on)
        {
            List<string> all = ((ApplicationData.Current.LocalSettings.Values["sound"] as string) ?? string.Empty).Split('|').Where(h => h.Length > 0 && h != host).ToList();
            if (on) all.Insert(0, host);
            ApplicationData.Current.LocalSettings.Values["sound"] = string.Join("|", all.Take(120));
        }

        /// <summary>0 as the other apps of the set (their shared choice, else the phone's), 1 dark, 2 light.</summary>
        public static int Theme
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["theme"]; return v is int && (int)v >= 0 && (int)v < 3 ? (int)v : 0; }
            set { ApplicationData.Current.LocalSettings.Values["theme"] = value; }
        }

        /// <summary>The look of this run. A site's own package stays dark, as its site was made for it.</summary>
        public static bool ReadDark()
        {
            if (IsSite) return true;
            int t = Theme;
            if (t == 0)
                try
                {
                    // written by the other apps (Common/Ui/Aparencia.cs): lines of name=number
                    string file = System.IO.Path.Combine(ApplicationData.Current.GetPublisherCacheFolder("Rocka").Path, "aparencia.txt");
                    if (System.IO.File.Exists(file))
                        foreach (string line in System.IO.File.ReadAllLines(file))
                            if (line.Trim() == "tema=1") t = 1; else if (line.Trim() == "tema=2") t = 2;
                }
                catch (Exception) { }
            if (t != 0) return t == 1;
            try { return new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Background).R < 128; }
            catch (Exception) { return true; }
        }

        public static bool Dark { get { return Windows.UI.Xaml.Application.Current.RequestedTheme == Windows.UI.Xaml.ApplicationTheme.Dark; } }

        /// <summary>Opens on the last page seen instead of the start page.</summary>
        public static bool OpenLast
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["openlast"]; return v is bool && (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["openlast"] = value; }
        }

        /// <summary>A file is only kept after the person says so.</summary>
        public static bool AskDownloads
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["askdown"]; return !(v is bool) || (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["askdown"] = value; }
        }

        /// <summary>The engine never lets go of the page of a tab behind, whatever is short.</summary>
        public static bool KeepTabs
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["keeptabs"]; return v is bool && (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["keeptabs"] = value; }
        }

        /// <summary>The start page was what the person had in front.</summary>
        public static bool AtHome
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["athome"]; return v is bool && (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["athome"] = value; }
        }

        /// <summary>The phone closed the app behind the person's back: it comes back on the page that was open.</summary>
        public static bool ClosedByPhone;

        /// <summary>Every site in its computer version.</summary>
        public static bool AlwaysDesktop
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["desktop"]; return v is bool && (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["desktop"] = value; }
        }

        /// <summary>Where the browser opens and where the home button goes.</summary>
        public static string HomeUrl { get { return EngineIndex == 0 && !Portuguese ? "https://www.google.com/" : Engines[EngineIndex][2]; } }

        // a phone with 1 GB gives an app about half of what a 3 GB one does; the engine is told to ask for less
        public static bool IsLowRam
        {
            get
            {
                try { return Windows.System.MemoryManager.AppMemoryUsageLimit < 1300UL * 1024 * 1024; }
                catch (Exception) { return false; }
            }
        }

        // a site's own package has no bar: the site is the whole app
        public static readonly bool IsSite = SiteConfig.Url.Length > 0;

        // Chromium's background work that a phone pays for and nobody here uses, and a tile budget sized to the phone's memory
        public static string Tuning
        {
            get
            {
                string common = " --enable-low-res-tiling --disable-background-networking --disable-component-update --disable-sync --disable-default-apps --no-first-run --disable-breakpad"
                    + " --disable-domain-reliability --disable-client-side-phishing-detection --no-pings"
                    // videos (mostly ads and news clips) start only when touched: on heavy news sites they were the biggest cost
                    + " --autoplay-policy=user-gesture-required"
                    + " --disable-features=Translate,OptimizationHints,MediaRouter,DialMediaRouteProvider,AutofillServerCommunication";
                // 1 GB: no page kept alive behind the back button (back still works, it reloads from cache) and no animated scrolling to compute
                string lean = " --disable-back-forward-cache --disable-smooth-scrolling";
                // 64 MB of tiles and the page's scripts held to a smaller heap on 1 GB, 192 MB on a roomy phone
                return (IsLowRam ? " --force-gpu-mem-available-mb=64 --js-flags=--max-old-space-size=128 --vw-diagnostics" + lean + common : " --force-gpu-mem-available-mb=192" + common) + (KeepTabs && !IsSite ? " --vw-discard=off" : string.Empty) + AdBlock;
            }
        }

        // ---- ad and tracker blocking, at the name lookup: these hosts do not exist for the engine, so nothing of theirs is ever
        // downloaded (data, memory and battery spared). Off with the "AdBlock" setting set to false; takes effect on the next start.
        public static bool AdBlockOn
        {
            get { object v = Windows.Storage.ApplicationData.Current.LocalSettings.Values["AdBlock"]; return !(v is bool) || (bool)v; }
            set { Windows.Storage.ApplicationData.Current.LocalSettings.Values["AdBlock"] = value; }
        }

        private static readonly string[] AdHosts =
        {
            // Google ads and measurement
            "doubleclick.net", "googlesyndication.com", "googleadservices.com", "google-analytics.com", "googletagmanager.com", "googletagservices.com",
            "adservice.google.com", "adservice.google.pt", "pagead2.googlesyndication.com", "imasdk.googleapis.com", "app-measurement.com",
            // exchanges and networks
            "adnxs.com", "adsrvr.org", "rubiconproject.com", "pubmatic.com", "openx.net", "criteo.com", "criteo.net", "casalemedia.com", "indexww.com",
            "smartadserver.com", "taboola.com", "outbrain.com", "teads.tv", "33across.com", "sharethrough.com", "triplelift.com", "yieldmo.com",
            "media.net", "amazon-adsystem.com", "adform.net", "adition.com", "bidswitch.net", "contextweb.com", "lijit.com", "sovrn.com",
            "spotxchange.com", "spotx.tv", "springserve.com", "smaato.net", "inmobi.com", "mopub.com", "applovin.com", "unityads.unity3d.com",
            "adcolony.com", "vungle.com", "chartboost.com", "ironsrc.com", "moatads.com", "doubleverify.com", "adsafeprotected.com",
            "serving-sys.com", "flashtalking.com", "advertising.com", "yieldlab.net", "richaudience.com", "seedtag.com", "gumgum.com",
            "zemanta.com", "mgid.com", "revcontent.com", "adskeeper.com", "propellerads.com", "popads.net", "popcash.net", "exoclick.com",
            "juicyads.com", "trafficjunky.net", "adsterra.com", "hilltopads.net", "onclickads.net", "admixer.net", "adhese.com", "e-planning.net",
            "stickyadstv.com", "improvedigital.com", "360yield.com", "emxdgt.com", "districtm.io", "connatix.com", "primis.tech", "vidazoo.com",
            "nativo.com", "kargo.com", "undertone.com", "quantserve.com", "quantcount.com", "scorecardresearch.com", "imrworldwide.com",
            // trackers and session recorders
            "hotjar.com", "mouseflow.com", "crazyegg.com", "fullstory.com", "clarity.ms", "mixpanel.com", "segment.io", "segment.com",
            "amplitude.com", "adjust.com", "appsflyer.com", "kochava.com", "bluekai.com", "demdex.net", "omtrdc.net",
            "everesttech.net", "krxd.net", "exelator.com", "rlcdn.com", "agkn.com", "tapad.com", "eyeota.net", "lotame.com", "crwdcntrl.net",
            "addthis.com", "sharethis.com", "chartbeat.com", "chartbeat.net", "newrelic.com", "nr-data.net", "bugsnag.com",
            "mc.yandex.ru", "ads.yahoo.com", "analytics.yahoo.com", "ads.linkedin.com", "px.ads.linkedin.com", "analytics.tiktok.com",
            "ads-api.tiktok.com", "ads.twitter.com", "static.ads-twitter.com", "an.facebook.com", "pixel.facebook.com",
            "bat.bing.com", "ads.pinterest.com", "ct.pinterest.com", "ads.reddit.com", "events.reddit.com", "sc-static.net", "tr.snapchat.com",
            "onesignal.com", "pushwoosh.com", "pushcrew.com", "subscribers.com"
            // left out on purpose: consent windows (sites that wait for them stay blank), Facebook's login script, link redirectors
        };

        // The engine splits its switches at spaces and does not honour quotes, so the rules cannot be written as host-resolver rules
        // ("MAP host ~NOTFOUND" has spaces). They go in as a proxy script instead, inside a data: address in base64 (no spaces): for an ad
        // host it answers a proxy that does not exist, so the request fails at once; for everything else, DIRECT.
        private static string AdBlock
        {
            get
            {
                if (!AdBlockOn) return string.Empty;
                System.Text.StringBuilder js = new System.Text.StringBuilder("var B={");
                for (int i = 0; i < AdHosts.Length; i++) js.Append(i == 0 ? string.Empty : ",").Append('"').Append(AdHosts[i]).Append("\":1");
                // the host and every parent of it are looked up: ads.example.com, example.com
                js.Append("};function FindProxyForURL(u,h){var d=h;for(;;){if(B[d])return \"PROXY 127.0.0.1:9\";var i=d.indexOf(\".\");if(i<0)return \"DIRECT\";d=d.substring(i+1);}}");
                string b64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(js.ToString()));
                return " --proxy-pac-url=data:application/x-ns-proxy-autoconfig;base64," + b64;
            }
        }

        private static readonly Color[] Palette =
        {
            Color.FromArgb(255, 0, 120, 215), Color.FromArgb(255, 193, 53, 132), Color.FromArgb(255, 16, 124, 16), Color.FromArgb(255, 216, 59, 1),
            Color.FromArgb(255, 104, 33, 122), Color.FromArgb(255, 0, 130, 153), Color.FromArgb(255, 180, 0, 0), Color.FromArgb(255, 80, 80, 90)
        };

        // the brand blue, as in App.xaml
        public static readonly Color BrandColor = Color.FromArgb(255, 10, 132, 255);

        // well-known sites keep their own colour; the rest get one from their host name
        private static readonly string[][] KnownColors =
        {
            new[] { "instagram", "#FFC13584" }, new[] { "facebook", "#FF1877F2" }, new[] { "x.com", "#FF3A3F47" }, new[] { "twitter", "#FF1D9BF0" },
            new[] { "youtube", "#FFD6281E" }, new[] { "google", "#FF4285F4" }, new[] { "wikip", "#FF5B6270" }, new[] { "reddit", "#FFE64A19" },
            new[] { "chatgpt", "#FF10A37F" }, new[] { "openai", "#FF10A37F" }, new[] { "claude", "#FFC96442" }, new[] { "github", "#FF3D444D" },
            new[] { "whatsapp", "#FF1FA855" }, new[] { "telegram", "#FF229ED9" }, new[] { "linkedin", "#FF0A66C2" }, new[] { "spotify", "#FF1DA851" },
            new[] { "netflix", "#FFC40812" }, new[] { "amazon", "#FFD97F00" }, new[] { "bing", "#FF008373" }, new[] { "duckduckgo", "#FFDE5833" },
            new[] { "twitch", "#FF9146FF" }, new[] { "tiktok", "#FFE02A4F" }, new[] { "pinterest", "#FFE60023" }, new[] { "bsky", "#FF0085FF" },
            new[] { "mastodon", "#FF6364FF" }, new[] { "gmail", "#FFD93025" }, new[] { "outlook", "#FF0A64AD" }, new[] { "microsoft", "#FF0078D7" },
            new[] { "msn", "#FF0078D7" }, new[] { "olx", "#FF23A087" }, new[] { "maps", "#FF34A853" }
        };

        public static Color ColorForHost(string host)
        {
            host = (host ?? string.Empty).ToLowerInvariant();
            foreach (string[] k in KnownColors)
                if (host.Contains(k[0]))
                {
                    uint v = Convert.ToUInt32(k[1].Substring(1), 16);
                    return Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
                }
            int sum = 0;
            foreach (char c in host) sum += c;
            return Palette[sum % Palette.Length];
        }

        // the site's own host when it has a link, else its name
        public static Color ColorForSite(string name, string url)
        {
            string host = Host(url);
            return host.Length > 0 && host != url ? ColorForHost(host) : ColorForHost(name);
        }

        // a brush from App.xaml (Brand, Hairline...)
        public static Brush Resource(string key)
        {
            // the indexer looks into the theme's own dictionary; it throws when the name is not there
            try { Brush b = Windows.UI.Xaml.Application.Current.Resources[key] as Brush; if (b != null) return b; }
            catch (Exception) { }
            return new SolidColorBrush(BrandColor);
        }

        // the last pages visited: a handful, kept as JSON in the settings
        public const int RecentMax = 5;

        public static List<Recent> LoadRecents()
        {
            object raw;
            JsonArray a;
            try
            {
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue("recent", out raw) && JsonArray.TryParse(raw as string ?? string.Empty, out a))
                    return a.Select(v => v.GetObject()).Select(o => new Recent { Title = o.GetNamedString("t"), Url = o.GetNamedString("u") }).ToList();
            }
            catch (Exception) { }
            return new List<Recent>();
        }

        public static void SaveRecents(IEnumerable<Recent> items)
        {
            JsonArray a = new JsonArray();
            foreach (Recent r in items)
            {
                JsonObject o = new JsonObject();
                o["t"] = JsonValue.CreateStringValue(r.Title ?? string.Empty);
                o["u"] = JsonValue.CreateStringValue(r.Url ?? string.Empty);
                a.Add(o);
            }
            ApplicationData.Current.LocalSettings.Values["recent"] = a.Stringify();
        }

        public static string Host(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url ?? string.Empty, UriKind.Absolute, out u)) return url ?? string.Empty;
            string h = u.Host;
            return h.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? h.Substring(4) : h;
        }

        private static readonly Site[] Defaults =
        {
            new Site { Name = "Instagram", Url = "https://www.instagram.com/" },
            new Site { Name = "Facebook", Url = "https://m.facebook.com/" },
            new Site { Name = "X", Url = "https://x.com/" },
            new Site { Name = "YouTube", Url = "https://m.youtube.com/" },
            new Site { Name = "Google", Url = "https://www.google.pt/" },
            new Site { Name = "Wikipédia", Url = "https://pt.m.wikipedia.org/" },
            new Site { Name = "Reddit", Url = "https://www.reddit.com/" },
            new Site { Name = "ChatGPT", Url = "https://chatgpt.com/" }
        };

        /// <summary>A backup changed the list under the open page: it reads it again, or its next change would write the old one over.</summary>
        public static event Action SitesPutBack;
        public static void TellSitesPutBack() { Action a = SitesPutBack; if (a != null) a(); }

        public static List<Site> LoadSites()
        {
            object raw;
            JsonArray a;
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue("sites", out raw) && JsonArray.TryParse(raw as string ?? string.Empty, out a))
                return a.Select(v => v.GetObject()).Select(o => new Site { Name = o.GetNamedString("n"), Url = o.GetNamedString("u") }).ToList();
            if (Portuguese) return Defaults.ToList();
            string l = Language.Substring(0, 2).ToLowerInvariant();
            return Defaults.Select(s => s.Name == "Google" ? new Site { Name = s.Name, Url = "https://www.google.com/" } : s.Url.Contains("wikipedia") ? new Site { Name = "Wikipedia", Url = "https://" + l + ".m.wikipedia.org/" } : s).ToList();
        }

        public static void SaveSites(IEnumerable<Site> sites)
        {
            JsonArray a = new JsonArray();
            foreach (Site s in sites)
            {
                JsonObject o = new JsonObject();
                o["n"] = JsonValue.CreateStringValue(s.Name);
                o["u"] = JsonValue.CreateStringValue(s.Url);
                a.Add(o);
            }
            ApplicationData.Current.LocalSettings.Values["sites"] = a.Stringify();
        }

        public static string LastUrl
        {
            get { object raw; return ApplicationData.Current.LocalSettings.Values.TryGetValue("last", out raw) ? raw as string ?? string.Empty : string.Empty; }
            set { ApplicationData.Current.LocalSettings.Values["last"] = value ?? string.Empty; }
        }
    }
}

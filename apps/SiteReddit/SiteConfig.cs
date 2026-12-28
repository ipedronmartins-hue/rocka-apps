namespace Navegador
{
    // what makes this package this site; the rest of the code is in apps/Navegador
    internal static class SiteConfig
    {
        public const string Name = "Reddit";
        public const string Url = "https://www.reddit.com/";
        public const string Splash = "#FFFF6A33";
        public const string Background = "#0E1113";
        // the site is asked for its dark look (--force-dark-mode, as in every site app); a page that has none is darkened by the engine
        public const string Switches = "--blink-settings=forceDarkModeEnabled=true";
    }
}

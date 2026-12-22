using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Xaml.Media;

namespace Cortana
{
    /// <summary>
    /// "ler mais tarde" (the Hub now lives here, docs/ecossistema.md 2.4): stories kept from the Cortana's own news ("guardar") or
    /// shared from any app (a link, a text). Kept in the app's folder as headlines, so they open in the same reader as the news.
    /// </summary>
    internal static class ReadLater
    {
        private const string FileName = "ler-mais-tarde.json";
        private static List<Headline> _items;

        public static async Task<List<Headline>> AllAsync()
        {
            if (_items != null) return _items;
            // throws when the list is there and could not be read: it is asked again next time, never taken for an empty one
            _items = await Rocka.Guarda.ListAsync(FileName, Data.UnpackOne);
            return _items;
        }

        /// <summary>The file changed under us (a backup put back).</summary>
        public static Task ReadAgainAsync() { _items = null; return Task.FromResult(0); }

        public static async Task<bool> ContainsAsync(string link)
        {
            return !string.IsNullOrEmpty(link) && (await AllAsync()).Any(h => h.Link == link);
        }

        /// <summary>Keeps a story (newest first); a second time takes it out. Returns true when it is now kept.</summary>
        public static async Task<bool> ToggleAsync(Headline h)
        {
            List<Headline> list = await AllAsync();
            Headline had = list.FirstOrDefault(x => x.Link == h.Link);
            if (had != null) list.Remove(had);
            else
            {
                if (h.Date.Year < 2000) h.Date = DateTimeOffset.Now;
                list.Insert(0, h);
            }
            await SaveAsync();
            return had == null;
        }

        private static async Task SaveAsync()
        {
            try { await Rocka.Guarda.WriteAsync(FileName, Data.Pack(_items)); }
            catch (Exception) { _items = null; throw; }   // not kept: the list goes back to what the file has
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace Rocka
{
    /// <summary>One face of a live tile: who or where (Head), what (Body), and an optional picture behind.</summary>
    public sealed class TileItem
    {
        public string Head;
        public string Body;
        public string ImageUrl;
    }

    /// <summary>
    /// The live tile of an app, as Windows Phone's own (People, Photos): up to five faces in turn, each a picture with a line of text over it,
    /// or text alone. The pictures are fetched once and kept small (360 px) in the app's folder: the system refuses big ones and the tile
    /// costs nothing to draw. Called when the app already has the content (no background task of its own).
    /// </summary>
    public static class LiveTile
    {
        private static int _turn;   // a later Show or Clear ends the one still fetching its pictures: what it had to say is old

        public static async Task ShowAsync(IList<TileItem> items)
        {
            int turn = System.Threading.Interlocked.Increment(ref _turn);
            try
            {
                TileUpdater updater = TileUpdateManager.CreateTileUpdaterForApplication();
                updater.EnableNotificationQueue(true);
                updater.Clear();
                if (items == null || items.Count == 0) return;
                StorageFolder folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync("mosaico", CreationCollisionOption.OpenIfExists);
                int n = 0;
                foreach (TileItem item in items)
                {
                    if (n >= 5) break;
                    string image = null;
                    if (!string.IsNullOrEmpty(item.ImageUrl))
                    {
                        try
                        {
                            // a new name each round: the tile keeps a picture by its address
                            string name = "m" + n + "_" + (DateTime.UtcNow.Ticks % 100000) + ".jpg";
                            await SmallCopyAsync(item.ImageUrl, folder, name);
                            image = "ms-appdata:///local/mosaico/" + name;
                        }
                        catch (Exception) { image = null; }
                    }
                    if (turn != _turn) return;
                    XmlDocument x = new XmlDocument();
                    x.LoadXml(Xml(item, image));
                    updater.Update(new TileNotification(x) { Tag = "t" + n });
                    n++;
                }
                Tidy(folder);
            }
            catch (Exception) { /* the tile is an extra: it never stops the app */ }
        }

        /// <summary>A tile already written as XML (an app with its own design), put at the front of the queue.</summary>
        public static void ShowXml(string xml, string tag)
        {
            try
            {
                XmlDocument x = new XmlDocument();
                x.LoadXml(xml);
                TileUpdateManager.CreateTileUpdaterForApplication().Update(new TileNotification(x) { Tag = tag });
            }
            catch (Exception) { }
        }

        public static void Clear()
        {
            System.Threading.Interlocked.Increment(ref _turn);
            try { TileUpdateManager.CreateTileUpdaterForApplication().Clear(); } catch (Exception) { }
        }

        private static string Xml(TileItem item, string image)
        {
            string head = Esc(item.Head), body = Esc(item.Body);
            string pic = image == null ? string.Empty : "<image placement=\"background\" src=\"" + Esc(image) + "\" hint-overlay=\"45\"/>";
            string bodyText = body.Length == 0 ? string.Empty : "<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"3\">" + body + "</text>";
            string medium = "<binding template=\"TileMedium\" branding=\"name\" hint-textStacking=\"bottom\">" + pic
                + "<text hint-style=\"caption\" hint-wrap=\"true\" hint-maxLines=\"2\">" + (head.Length > 0 ? head : body) + "</text></binding>";
            string wide = "<binding template=\"TileWide\" branding=\"nameAndLogo\" hint-textStacking=\"bottom\">" + pic
                + "<text hint-style=\"base\">" + head + "</text>" + bodyText + "</binding>";
            string large = "<binding template=\"TileLarge\" branding=\"nameAndLogo\" hint-textStacking=\"bottom\">" + pic
                + "<text hint-style=\"subtitle\" hint-wrap=\"true\">" + head + "</text>" + bodyText + "</binding>";
            return "<tile><visual>" + medium + wide + large + "</visual></tile>";
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (s.Length > 140) s = s.Substring(0, 140);
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        public static async Task SmallCopyAsync(string url, StorageFolder folder, string name)
        {
            Windows.Storage.Streams.IBuffer bytes;
            using (Windows.Web.Http.HttpClient http = new Windows.Web.Http.HttpClient())
                bytes = await Rocka.Prazo.Within(http.GetBufferAsync(new Uri(url)), 20);
            using (Windows.Storage.Streams.InMemoryRandomAccessStream input = new Windows.Storage.Streams.InMemoryRandomAccessStream())
            {
                await input.WriteAsync(bytes);
                input.Seek(0);
                var dec = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(input);
                StorageFile file = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                using (var output = await file.OpenAsync(FileAccessMode.ReadWrite))
                {
                    var enc = await Windows.Graphics.Imaging.BitmapEncoder.CreateForTranscodingAsync(output, dec);
                    uint w = dec.PixelWidth, h = dec.PixelHeight, side = 360;
                    if (w > side && h > side)
                    {
                        double k = (double)side / Math.Min(w, h);
                        enc.BitmapTransform.ScaledWidth = (uint)(w * k);
                        enc.BitmapTransform.ScaledHeight = (uint)(h * k);
                        enc.BitmapTransform.InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant;
                    }
                    await enc.FlushAsync();
                }
            }
        }

        // pictures of earlier rounds go: only the newest ten stay
        private static async void Tidy(StorageFolder folder)
        {
            try
            {
                var files = await folder.GetFilesAsync();
                var list = new List<StorageFile>(files);
                list.Sort((a, b) => b.DateCreated.CompareTo(a.DateCreated));
                for (int i = 10; i < list.Count; i++) await list[i].DeleteAsync();
            }
            catch (Exception) { }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace Gram
{
    // The lock screen, as the Facebook app did on Windows Phone: a photo of the feed as its picture (changed at most every 30 minutes,
    // when the feed is fresh), and the number of unread conversations next to the app's icon. Both can be turned off in the menu.
    internal static class LockScreenPhotos
    {
        public static bool On
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["lockPhotos2"]; return v is bool && (bool)v; }   // off unless asked for: the lock screen is Cortana's (Bloqueio)
            set { ApplicationData.Current.LocalSettings.Values["lockPhotos2"] = value; }
        }

        private static DateTime _last = DateTime.MinValue;
        private static int _turn;

        /// <summary>From a fresh feed: the first photo (not a video), upright or square, that was not used last time.</summary>
        public static async Task FromFeedAsync(IEnumerable<Post> feed)
        {
            if (!On || (DateTime.UtcNow - _last).TotalMinutes < 30) return;
            try
            {
                if (!Windows.System.UserProfile.UserProfilePersonalizationSettings.IsSupported()) { Ui.Trace("bloqueio: não suportado"); return; }
                string lastUrl = ApplicationData.Current.LocalSettings.Values["lockLast"] as string;
                Post pick = feed.FirstOrDefault(p => p.Slides.Count > 0 && !p.First.IsVideo && !string.IsNullOrEmpty(p.First.ImageUrl) && p.First.Ratio >= 0.9 && p.First.ImageUrl != lastUrl);
                if (pick == null) return;
                _last = DateTime.UtcNow;
                // two names in turn: the system keeps the picture by its file, a new name makes it take the new one
                string name = "lock" + (_turn++ % 2) + ".jpg";
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                using (Windows.Web.Http.HttpClient http = new Windows.Web.Http.HttpClient())
                {
                    Windows.Storage.Streams.IBuffer bytes = await Rocka.Prazo.Within(http.GetBufferAsync(new Uri(pick.First.ImageUrl)), 30);
                    await FileIO.WriteBufferAsync(file, bytes);
                }
                // the lock screen app is alive: it draws the lock screen with this photo behind its cards; it gets a small copy
                if (await Rocka.Resumo.LockAppAliveAsync())
                {
                    await Rocka.Resumo.WritePhotoAsync(await SmallAsync(file, 720));
                    ApplicationData.Current.LocalSettings.Values["lockLast"] = pick.First.ImageUrl;
                    Ui.Trace("bloqueio: foto entregue à app Bloqueio");
                    return;
                }
                bool done = await Windows.System.UserProfile.UserProfilePersonalizationSettings.Current.TrySetLockScreenImageAsync(file);
                if (done) ApplicationData.Current.LocalSettings.Values["lockLast"] = pick.First.ImageUrl;
                Ui.Trace("bloqueio: foto de " + pick.User.Username + (done ? " posta" : " recusada pelo sistema"));
            }
            catch (Exception ex) { Ui.Trace("bloqueio: falhou " + ex.HResult.ToString("X")); }
        }

        // the photo at most `width` pixels wide, as JPEG: what the lock screen app draws from (a full photo would cost it memory)
        private static async Task<Windows.Storage.Streams.IBuffer> SmallAsync(StorageFile file, uint width)
        {
            using (Windows.Storage.Streams.IRandomAccessStream input = await file.OpenReadAsync())
            {
                Windows.Graphics.Imaging.BitmapDecoder dec = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(input);
                Windows.Storage.Streams.InMemoryRandomAccessStream output = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                Windows.Graphics.Imaging.BitmapEncoder enc = await Windows.Graphics.Imaging.BitmapEncoder.CreateForTranscodingAsync(output, dec);
                if (dec.PixelWidth > width)
                {
                    enc.BitmapTransform.ScaledWidth = width;
                    enc.BitmapTransform.ScaledHeight = (uint)(dec.PixelHeight * (double)width / dec.PixelWidth);
                    enc.BitmapTransform.InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant;
                }
                await enc.FlushAsync();
                Windows.Storage.Streams.Buffer buffer = new Windows.Storage.Streams.Buffer((uint)output.Size);
                output.Seek(0);
                return await output.ReadAsync(buffer, (uint)output.Size, Windows.Storage.Streams.InputStreamOptions.None);
            }
        }

        /// <summary>For the lock screen app: who wrote (and the start of what), without the text in its default.</summary>
        public static void Conversations(IList<Thread> threads)
        {
            Rocka.Resumo r = new Rocka.Resumo { App = "gram", Title = "Instagram", Count = threads.Count(t => t.Unread) };
            foreach (Thread t in threads.Where(t => t.Unread).Take(3))
            {
                r.Lines.Add(t.Title + ": " + (t.Preview ?? string.Empty));
                r.Private.Add("mensagem de " + t.Title);
            }
            Task w = r.WriteAsync();
        }

        /// <summary>The unread conversations, next to the app's icon on the lock screen (and on its tile).</summary>
        public static void Unread(int count)
        {
            try
            {
                BadgeUpdater b = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
                if (count <= 0) { b.Clear(); return; }
                XmlDocument x = new XmlDocument();
                x.LoadXml("<badge value=\"" + Math.Min(count, 99) + "\"/>");
                b.Update(new BadgeNotification(x));
            }
            catch (Exception) { }
        }
    }
}

using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.Background;
using Windows.Foundation.Collections;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Som
{
    /// <summary>The service "rocka.som": what plays, and play, next and previous, for our lock screen. Only our own apps are answered.</summary>
    internal static class Comando
    {
        internal static void Serve(BackgroundActivatedEventArgs args)
        {
            AppServiceTriggerDetails details = args.TaskInstance.TriggerDetails as AppServiceTriggerDetails; if (details == null || details.Name != "rocka.som") return;
            BackgroundTaskDeferral deferral = args.TaskInstance.GetDeferral(); int done = 0;
            Action finish = () => { if (System.Threading.Interlocked.Exchange(ref done, 1) == 0) try { deferral.Complete(); } catch (Exception) { } };
            args.TaskInstance.Canceled += (s, r) => finish(); details.AppServiceConnection.ServiceClosed += (s, e) => finish();
            bool ours = (details.CallerPackageFamilyName ?? string.Empty).StartsWith("Rocka.", StringComparison.Ordinal) && details.CallerPackageFamilyName.EndsWith("_dq4cmwdyh1fdt", StringComparison.Ordinal);
            details.AppServiceConnection.RequestReceived += async (c, e) =>
            {
                AppServiceDeferral d = e.GetDeferral();
                try { await e.Request.SendResponseAsync(ours ? await AnswerAsync(e.Request.Message) : new ValueSet()); } catch (Exception) { } finally { d.Complete(); }
            };
        }

        private static async Task<ValueSet> AnswerAsync(ValueSet m)
        {
            object v; string what = m.TryGetValue("do", out v) ? v as string : null; ValueSet r = new ValueSet(); 
            // closed while it played: the word it left is no longer true
            if (Player.Current == null) { await new Rocka.Resumo { App = "som", Title = "Stream" }.WriteAsync(); return r; }
            if (what == "tocar") Player.Toggle(); else if (what == "seguinte") await Player.NextAsync(); else if (what == "anterior") await Player.PreviousAsync();
            Track t = Player.Current; if (t == null) return r;
            r["titulo"] = t.Title ?? string.Empty; r["quem"] = t.Artist ?? string.Empty; r["vai"] = Number(Player.Position); r["dura"] = Number(Player.Length); r["anda"] = Player.Playing; r["capa"] = Cover(t); return r;
        }
        private static double Number(double d) { return double.IsNaN(d) || double.IsInfinity(d) || d < 0 ? 0 : d; }

        // ---- the cover, left as a small file in the shared folder: the lock has no network of its own ----

        private static string _for, _file = string.Empty; private static int _turn;
        private static string Cover(Track t) { string key = t.Id + "|" + t.Title; if (_for != key) { _for = key; _file = string.Empty; var go = CoverAsync(t, key); } return _file; }
        private static async Task CoverAsync(Track t, string key)
        {
            try
            {
                IBuffer b = null;
                if (t.File != null) using (Windows.Storage.FileProperties.StorageItemThumbnail s = await t.File.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.MusicView, 200)) { if (s == null || s.Type != Windows.Storage.FileProperties.ThumbnailType.Image || s.Size > 1000000) return; b = await s.ReadAsync(new Windows.Storage.Streams.Buffer((uint)s.Size), (uint)s.Size, InputStreamOptions.None); }
                else if (!string.IsNullOrEmpty(t.Cover) && t.Cover.StartsWith("https:", StringComparison.OrdinalIgnoreCase)) using (Windows.Web.Http.HttpClient h = new Windows.Web.Http.HttpClient()) b = await h.GetBufferAsync(new Uri(t.Cover)).AsTask(new System.Threading.CancellationTokenSource(8000).Token);
                if (b == null || b.Length == 0 || b.Length > 3000000 || _for != key) return;
                StorageFolder dir = ApplicationData.Current.GetPublisherCacheFolder("resumos"); string name = "som-capa" + (_turn++ % 2) + ".jpg"; StorageFile f = await dir.CreateFileAsync(name + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBufferAsync(f, b); await f.RenameAsync(name, NameCollisionOption.ReplaceExisting); if (_for == key) _file = name;
            }
            catch (Exception) { }
        }
    }
}

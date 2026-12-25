using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Graphics.Display;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System.UserProfile;
using Windows.UI.Xaml.Media.Imaging;

namespace Fundos
{
    /// <summary>The files: reading a photo, keeping the pictures made here, and giving them to the phone.</summary>
    internal static class Fundo
    {
        internal static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        /// <summary>What the next page works on; null for a drawing.</summary>
        public static StorageFile Foto;
        private static ApplicationDataContainer S { get { return ApplicationData.Current.LocalSettings; } }

        /// <summary>The screen in real pixels, standing up. On a PC a phone's.</summary>
        public static void Ecra(out int w, out int h)
        {
            w = 1080; h = 1920; if (Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily != "Windows.Mobile") return;
            try { DisplayInformation d = DisplayInformation.GetForCurrentView(); int a = (int)d.ScreenWidthInRawPixels, b = (int)d.ScreenHeightInRawPixels; if (a > 200 && b > 200) { w = Math.Min(a, b); h = Math.Max(a, b); } } catch (Exception) { }
        }

        /// <summary>How many pixels of a photo may be read here: each takes 8 bytes on the way (the system's copy and ours), and half of what is free stays free.</summary>
        public static double Cabe { get { try { double free = (double)Windows.System.MemoryManager.AppMemoryUsageLimit - Windows.System.MemoryManager.AppMemoryUsage; return Math.Max(2e6, Math.Min(12e6, free * .5 / 8)); } catch (Exception) { return 4e6; } } }

        /// <summary>The photo standing as it should, no bigger than `most` pixels in all; `scale` is what is wanted of its own size.</summary>
        public static async Task<Pixeis> LerAsync(StorageFile f, double scale, double most)
        {
            using (IRandomAccessStream s = await f.OpenReadAsync())
            {
                BitmapDecoder d = await BitmapDecoder.CreateAsync(s); double all = (double)d.PixelWidth * d.PixelHeight; scale = Math.Min(1, Math.Min(scale, Math.Sqrt(most / all))); uint w = (uint)Math.Max(1, Math.Round(d.PixelWidth * scale)), h = (uint)Math.Max(1, Math.Round(d.PixelHeight * scale)); bool turned = d.OrientedPixelWidth != d.PixelWidth;
                PixelDataProvider p = await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform { ScaledWidth = w, ScaledHeight = h, InterpolationMode = BitmapInterpolationMode.Fant }, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage); byte[] b = p.DetachPixelData(); for (int i = 3; i < b.Length; i += 4) b[i] = 255; return turned ? new Pixeis((int)h, (int)w, b) : new Pixeis((int)w, (int)h, b);
            }
        }
        public static async Task<Windows.Foundation.Size> TamanhoAsync(StorageFile f) { using (IRandomAccessStream s = await f.OpenReadAsync()) { BitmapDecoder d = await BitmapDecoder.CreateAsync(s); return new Windows.Foundation.Size(d.OrientedPixelWidth, d.OrientedPixelHeight); } }
        public static WriteableBitmap Mostrar(Pixeis p) { WriteableBitmap b = new WriteableBitmap(p.W, p.H); p.B.CopyTo(b.PixelBuffer); b.Invalidate(); return b; }

        // ---- the ones made here ----

        private static async Task<StorageFolder> PastaAsync() { return await ApplicationData.Current.LocalFolder.CreateFolderAsync("feitos", CreationCollisionOption.OpenIfExists); }
        public static async Task<List<StorageFile>> FeitosAsync() { return (await (await PastaAsync()).GetFilesAsync()).Where(f => f.Name.EndsWith(".jpg", StringComparison.Ordinal)).OrderByDescending(f => f.Name, StringComparer.Ordinal).ToList(); }
        public static bool EmUso(string name) { return S.Values["inicio"] as string == name || S.Values["bloqueio"] as string == name; }

        /// <summary>What a save cut short left behind.</summary>
        public static async Task LimparAsync() { foreach (StorageFile f in await (await PastaAsync()).GetFilesAsync()) if (f.Name.EndsWith(".novo", StringComparison.Ordinal)) try { await f.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { } }

        /// <summary>A new file each time: the phone keeps the picture by its file. The oldest go, never the ones in use.</summary>
        public static async Task<StorageFile> GuardarAsync(Pixeis p)
        {
            StorageFolder at = await PastaAsync(); StorageFile f = await at.CreateFileAsync(DateTime.UtcNow.Ticks.ToString("D20") + ".novo", CreationCollisionOption.ReplaceExisting);
            try
            {
                using (IRandomAccessStream s = await f.OpenAsync(FileAccessMode.ReadWrite)) { BitmapPropertySet how = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(.95, Windows.Foundation.PropertyType.Single) } }; BitmapEncoder e = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, s, how); e.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)p.W, (uint)p.H, 96, 96, p.B); await e.FlushAsync(); }
                await f.RenameAsync(Path.GetFileNameWithoutExtension(f.Name) + ".jpg");
            }
            catch (Exception) { try { await f.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { } throw; }
            foreach (StorageFile old in (await FeitosAsync()).Skip(12).Where(x => !EmUso(x.Name))) try { await old.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
            return f;
        }

        /// <summary>Puts it on the start screen, the lock screen or both, and says what came of it.</summary>
        public static async Task<string> PorAsync(StorageFile f, bool start, bool locked)
        {
            if (!UserProfilePersonalizationSettings.IsSupported()) return T("Este telemóvel não deixa as apps mudar os fundos. Guarda a imagem e escolhe-a nas Definições, em Personalização.", "This phone does not let apps change the backgrounds. Save the picture and choose it in Settings, Personalization."); string say = "";
            if (start)
            {
                bool ok = await UserProfilePersonalizationSettings.Current.TrySetWallpaperImageAsync(f); if (ok) S.Values["inicio"] = f.Name; say = ok ? T("Posto no ecrã inicial.", "On the start screen.") : T("O telemóvel recusou a imagem do ecrã inicial. Guarda-a e escolhe-a nas Definições, em Personalização.", "The phone refused the start screen's picture. Save it and choose it in Settings, Personalization.");
            }
            if (locked)
            {
                bool ok = await UserProfilePersonalizationSettings.Current.TrySetLockScreenImageAsync(f); if (ok) S.Values["bloqueio"] = f.Name; say += (say.Length > 0 ? " " : "") + (ok ? T("Posto no ecrã de bloqueio.", "On the lock screen.") : T("O telemóvel recusou a imagem do ecrã de bloqueio.", "The phone refused the lock screen's picture."));
                if (ok && await Rocka.Resumo.LockAppAliveAsync()) say += " " + T("Mas a app Bloqueio está ligada e volta a pôr lá os cartões dela. Desliga-a se quiseres ficar com este fundo.", "But the Bloqueio app is on and will put its own cards back there. Turn it off to keep this background.");
            }
            return say;
        }
        public static async Task<string> CopiarAsync(StorageFile f)
        {
            FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, SuggestedFileName = T("Fundo ", "Background ") + DateTime.Now.ToString("yyyy-MM-dd HHmm") }; p.FileTypeChoices.Add("JPEG", new List<string> { ".jpg" }); StorageFile to = await p.PickSaveFileAsync(); if (to == null) return ""; await f.CopyAndReplaceAsync(to); return T("Guardado em ", "Saved in ") + to.Name + ".";
        }
        public static async Task ApagarAsync(StorageFile f) { await f.DeleteAsync(StorageDeleteOption.PermanentDelete); foreach (string k in new[] { "inicio", "bloqueio" }) if (S.Values[k] as string == f.Name) S.Values.Remove(k); }
    }
}

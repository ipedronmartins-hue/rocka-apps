using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Popups;
using Windows.UI.Xaml.Media.Imaging;

namespace Documentos
{
    /// <summary>A page that has something to close before the phone's back button leaves it.</summary>
    internal interface IVolta { bool Back(); }

    /// <summary>What the phone itself does: pictures in and out, reading letters in a picture, sharing.</summary>
    internal static class Telemovel
    {
        internal static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        internal static async Task DizAsync(string what) { try { await new MessageDialog(what).ShowAsync(); } catch (Exception) { } }

        /// <summary>The picture upright, its longest side no more than "most".</summary>
        public static async Task<Imagem> LerAsync(IRandomAccessStream s, int most)
        {
            BitmapDecoder d = await BitmapDecoder.CreateAsync(s);
            double k = Math.Min(1, most / (double)Math.Max(d.PixelWidth, d.PixelHeight)); uint w = Math.Max(1, (uint)(d.PixelWidth * k)), h = Math.Max(1, (uint)(d.PixelHeight * k));
            // the scale is asked for as the sensor saw it, and the answer comes already turned
            PixelDataProvider p = await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform { ScaledWidth = w, ScaledHeight = h, InterpolationMode = BitmapInterpolationMode.Fant }, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            bool turned = d.OrientedPixelWidth != d.PixelWidth; return new Imagem((int)(turned ? h : w), (int)(turned ? w : h), p.DetachPixelData());
        }

        public static async Task<byte[]> JpegAsync(Imagem m, double quality)
        {
            using (InMemoryRandomAccessStream s = new InMemoryRandomAccessStream())
            {
                BitmapPropertySet how = new BitmapPropertySet(); how.Add("ImageQuality", new BitmapTypedValue((float)quality, Windows.Foundation.PropertyType.Single));
                BitmapEncoder e = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, s, how); e.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)m.L, (uint)m.A, 190, 190, m.Px); await e.FlushAsync();
                byte[] b = new byte[s.Size]; s.Seek(0); await s.ReadAsync(b.AsBuffer(), (uint)b.Length, InputStreamOptions.None); return b;
            }
        }

        public static WriteableBitmap Mostrar(Imagem m) { WriteableBitmap w = new WriteableBitmap(m.L, m.A); m.Px.CopyTo(w.PixelBuffer); w.Invalidate(); return w; }

        /// <summary>The words in a picture, read by the phone; null when it has no language for it.</summary>
        public static async Task<string> LetrasAsync(IRandomAccessStream s)
        {
            OcrEngine o = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.AvailableRecognizerLanguages.Select(l => OcrEngine.TryCreateFromLanguage(l)).FirstOrDefault(e => e != null); if (o == null) return null;
            Imagem m = await LerAsync(s, (int)Math.Min(2600, OcrEngine.MaxImageDimension));
            using (SoftwareBitmap b = SoftwareBitmap.CreateCopyFromBuffer(m.Px.AsBuffer(), BitmapPixelFormat.Bgra8, m.L, m.A, BitmapAlphaMode.Ignore)) return string.Join("\n", (await o.RecognizeAsync(b)).Lines.Select(l => l.Text));
        }

        /// <summary>Reads the letters, copies them and says how it went.</summary>
        public static async Task CopiarLetrasAsync(IRandomAccessStream s)
        {
            string text = await LetrasAsync(s);
            if (text == null) await DizAsync(T("O telemóvel não tem nenhuma língua com leitura de texto instalada.", "The phone has no language installed that can read text."));
            else if (text.Trim().Length == 0) await DizAsync(T("Não encontrei letras aqui.", "I found no letters here."));
            else { Copiar(text); await DizAsync(T("Texto copiado. Confirma-o, porque a leitura pode ter enganos.", "Text copied. Check it, because the reading can have mistakes.")); }
        }

        public static void Copiar(string text) { DataPackage p = new DataPackage(); p.SetText(text); Clipboard.SetContent(p); try { Clipboard.Flush(); } catch (Exception) { } }

        /// <summary>Writes a file over the one the person chose; true only when it is there whole. What failed does not stay as an empty file with a good name.</summary>
        public static async Task<bool> GravarAsync(StorageFile from, StorageFile to)
        {
            try
            {
                CachedFileManager.DeferUpdates(to); await from.CopyAndReplaceAsync(to); Windows.Storage.Provider.FileUpdateStatus s = await CachedFileManager.CompleteUpdatesAsync(to);
                return (s == Windows.Storage.Provider.FileUpdateStatus.Complete || s == Windows.Storage.Provider.FileUpdateStatus.CompleteAndRenamed) && (await to.GetBasicPropertiesAsync()).Size == (await from.GetBasicPropertiesAsync()).Size;
            }
            catch (Exception) { try { if ((await to.GetBasicPropertiesAsync()).Size == 0) await to.DeleteAsync(); } catch (Exception) { } throw; }
        }

        public static void Partilhar(StorageFile f)
        {
            DataTransferManager m = DataTransferManager.GetForCurrentView(); Windows.Foundation.TypedEventHandler<DataTransferManager, DataRequestedEventArgs> go = null;
            go = (s, a) => { m.DataRequested -= go; a.Request.Data.Properties.Title = f.Name; a.Request.Data.SetStorageItems(new[] { f }); };
            m.DataRequested += go; DataTransferManager.ShowShareUI();
        }
    }
}

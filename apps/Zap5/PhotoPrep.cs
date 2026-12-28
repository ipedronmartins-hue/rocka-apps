using System;
using System.Threading.Tasks;
using Windows.Foundation.Collections;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Zap
{
    // Reduz a foto (lado maior ate 1600 px, JPEG a 80%) e cria a miniatura de 96 px, como o WhatsApp faz.
    internal static class PhotoPrep
    {
        private const int MaxSide = 1600;
        private const int ThumbSide = 96;

        public sealed class Ready { public byte[] Main, Thumb; public int Width, Height; }

        // in memory only: with a shared file, two photos prepared at once could be taken one for the other
        public static async Task<Ready> PrepareAsync(StorageFile source)
        {
            using (IRandomAccessStream stream = await source.OpenReadAsync())
            {
                BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
                Encoded main = await EncodeAsync(decoder, MaxSide, 0.8f);
                Encoded thumb = await EncodeAsync(decoder, ThumbSide, 0.7f);
                return new Ready { Main = main.Bytes, Thumb = thumb.Bytes, Width = main.Width, Height = main.Height };
            }
        }

        private sealed class Encoded
        {
            public byte[] Bytes;
            public int Width, Height;
        }

        private static async Task<Encoded> EncodeAsync(BitmapDecoder decoder, int maxSide, float quality)
        {
            int width, height;
            uint oriented = Math.Max(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight);
            double scale = oriented > maxSide ? (double)maxSide / oriented : 1.0;
            uint sw = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale));
            uint sh = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale));

            BitmapTransform transform = new BitmapTransform { ScaledWidth = sw, ScaledHeight = sh, InterpolationMode = BitmapInterpolationMode.Fant };
            PixelDataProvider pixels;
            try
            {
                pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
            }
            catch (Exception)
            {
                // a picture whose colour profile cannot be applied (a screenshot, a PNG from an app): read as it is
                pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            }
            byte[] raw = pixels.DetachPixelData();

            // The size of what was read is taken from what was read, not from a sum: with the orientation applied the scaled size may
            // come back turned, and a buffer that does not match its size is what stops the encoder.
            long count = raw.Length / 4;
            bool swapped = decoder.OrientedPixelWidth != decoder.PixelWidth;
            width = (int)(swapped ? sh : sw);
            height = (int)(swapped ? sw : sh);
            if ((long)width * height != count)
            {
                if ((long)height * width == count) { }
                else if ((long)sw * sh == count) { width = (int)sw; height = (int)sh; }
                else if ((long)sh * sw == count) { width = (int)sh; height = (int)sw; }
                else throw new InvalidOperationException("A imagem veio com um tamanho que não percebo (" + raw.Length + " bytes).");
            }

            using (InMemoryRandomAccessStream output = new InMemoryRandomAccessStream())
            {
                BitmapPropertySet options = new BitmapPropertySet();
                options.Add("ImageQuality", new BitmapTypedValue(quality, Windows.Foundation.PropertyType.Single));
                BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)width, (uint)height, 96, 96, raw);
                await encoder.FlushAsync();

                byte[] bytes = new byte[output.Size];
                output.Seek(0);
                await output.ReadAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes), (uint)output.Size, InputStreamOptions.None);
                return new Encoded { Bytes = bytes, Width = width, Height = height };
            }
        }
    }
}

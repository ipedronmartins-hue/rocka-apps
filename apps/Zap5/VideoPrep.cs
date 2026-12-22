using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Zap
{
    // A video as WhatsApp plays it everywhere (MP4) and small enough to go: the camera's own files are ten times what a chat needs.
    // One that already fits goes untouched.
    internal static class VideoPrep
    {
        public const long Fits = 16L * 1024 * 1024;
        private const double LongSide = 848;

        public sealed class Ready
        {
            public StorageFile File;
            public byte[] Thumb;
            public int Width, Height, Seconds;
            public bool Temporary;
        }

        /// <summary>Told in the page as it is: these are for the person, not faults.</summary>
        public sealed class Refused : Exception { public Refused(string why) : base(why) { } }

        public static async Task<Ready> PrepareAsync(StorageFile source, Action<int> progress)
        {
            VideoProperties about = await source.Properties.GetVideoPropertiesAsync();
            Ready r = new Ready { File = source, Width = (int)about.Width, Height = (int)about.Height, Seconds = (int)Math.Round(about.Duration.TotalSeconds) };
            r.Thumb = await ThumbAsync(source);
            long size = (long)(await source.GetBasicPropertiesAsync()).Size;
            string kind = (source.FileType ?? string.Empty).ToLowerInvariant();
            if (size <= Fits && (kind == ".mp4" || kind == ".m4v"))
            {
                // sent as it is, with its own turn mark: the size told is the one seen, upright
                if (about.Orientation == VideoOrientation.Rotate90 || about.Orientation == VideoOrientation.Rotate270) { int side = r.Width; r.Width = r.Height; r.Height = side; }
                return r;
            }

            // what fits in 16 MB at the lowest quality still worth seeing
            if (r.Seconds > 180) throw new Refused(Rocka.Lang.L("O vídeo tem mais de 3 minutos: corta-o primeiro nas Fotos."));
            if (about.Width == 0 || about.Height == 0) throw new Refused(Rocka.Lang.L("Este vídeo não se consegue ler. Tenta um MP4 da câmara."));
            double scale = Math.Min(1.0, LongSide / Math.Max(about.Width, about.Height));
            uint width = Even(about.Width * scale), height = Even(about.Height * scale);
            MediaEncodingProfile profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Vga);
            profile.Video.Width = width;
            profile.Video.Height = height;
            profile.Video.Bitrate = (uint)Math.Max(500000, Math.Min(1500000, Fits * 8 * 0.85 / Math.Max(1, r.Seconds) - 96000));
            profile.Audio = AudioEncodingProperties.CreateAac(44100, 2, 96000);

            StorageFile target = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("video-a-enviar.mp4", CreationCollisionOption.GenerateUniqueName);
            bool done = false;
            try
            {
                PrepareTranscodeResult made = await new MediaTranscoder { HardwareAccelerationEnabled = true }.PrepareFileTranscodeAsync(source, target, profile);
                if (!made.CanTranscode) throw new Refused(Rocka.Lang.L("Este vídeo não se consegue converter. Tenta um MP4 da câmara."));
                await made.TranscodeAsync().AsTask(new Progress<double>(p => progress((int)p)));
                done = true;
            }
            finally { if (!done) await DropAsync(target); }
            r.File = target;
            r.Width = (int)width;
            r.Height = (int)height;
            r.Temporary = true;
            return r;
        }

        public static async Task DropAsync(StorageFile file)
        {
            try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
        }

        private static uint Even(double side) { uint v = (uint)Math.Max(2, Math.Round(side)); return v % 2 == 0 ? v : v - 1; }

        // the small picture that is seen before the video is fetched
        private static async Task<byte[]> ThumbAsync(StorageFile file)
        {
            try
            {
                using (StorageItemThumbnail thumb = await file.GetThumbnailAsync(ThumbnailMode.VideosView, 190))
                {
                    if (thumb == null || thumb.Type == ThumbnailType.Icon) return null;
                    BitmapDecoder from = await BitmapDecoder.CreateAsync(thumb);
                    double scale = Math.Min(1.0, 96.0 / Math.Max(from.PixelWidth, from.PixelHeight));
                    BitmapTransform to = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, from.PixelWidth * scale), ScaledHeight = (uint)Math.Max(1, from.PixelHeight * scale) };
                    PixelDataProvider pixels = await from.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, to, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
                    using (InMemoryRandomAccessStream output = new InMemoryRandomAccessStream())
                    {
                        BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output);
                        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, to.ScaledWidth, to.ScaledHeight, 96, 96, pixels.DetachPixelData());
                        await enc.FlushAsync();
                        output.Seek(0);
                        byte[] bytes = new byte[output.Size];
                        await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
                        return bytes;
                    }
                }
            }
            catch (Exception) { return null; }   // it goes without a picture
        }
    }
}

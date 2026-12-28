using System;
using System.Threading.Tasks;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Xis
{
    // A video as X takes it (MP4, up to 2 min 20 s) and small enough to go over a phone's network. One that already fits goes untouched.
    internal static class VideoPrep
    {
        private const long Fits = 25L * 1024 * 1024;
        private const double LongSide = 1280;

        /// <summary>The file to send: the same one, or a smaller copy the caller deletes afterwards.</summary>
        public static async Task<StorageFile> PrepareAsync(StorageFile source, Action<int> progress)
        {
            VideoProperties about = await source.Properties.GetVideoPropertiesAsync();
            if (about.Width == 0 || about.Height == 0) throw new XException(Rocka.Lang.L("Este vídeo não se consegue ler. Tenta um MP4 da câmara."));
            if (about.Duration.TotalSeconds > 140.5) throw new XException(Rocka.Lang.L("O X só aceita vídeos até 2 minutos e 20 segundos. Corta-o primeiro nas Fotos."));
            long size = (long)(await source.GetBasicPropertiesAsync()).Size;
            string kind = source.FileType.ToLowerInvariant();
            if (size <= Fits && Math.Max(about.Width, about.Height) <= 1920 && (kind == ".mp4" || kind == ".m4v")) return source;

            // left by an app the system ended half way: only one is ever made at a time
            foreach (StorageFile old in await ApplicationData.Current.TemporaryFolder.GetFilesAsync()) if (old.Name.StartsWith("video-a-enviar", StringComparison.Ordinal)) await DropAsync(old);

            double scale = Math.Min(1.0, LongSide / Math.Max(about.Width, about.Height));
            MediaEncodingProfile profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
            profile.Video.Width = Even(about.Width * scale);
            profile.Video.Height = Even(about.Height * scale);
            profile.Video.Bitrate = 3500000;
            profile.Audio = AudioEncodingProperties.CreateAac(44100, 2, 128000);

            StorageFile target = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("video-a-enviar.mp4", CreationCollisionOption.GenerateUniqueName);
            bool done = false;
            try
            {
                PrepareTranscodeResult made = await new MediaTranscoder { HardwareAccelerationEnabled = true }.PrepareFileTranscodeAsync(source, target, profile);
                if (!made.CanTranscode) throw new XException(Rocka.Lang.L("Este vídeo não se consegue converter. Tenta um MP4 da câmara."));
                await made.TranscodeAsync().AsTask(new Progress<double>(p => progress((int)p)));
                done = true;
                return target;
            }
            finally { if (!done) await DropAsync(target); }
        }

        public static async Task DropAsync(StorageFile file)
        {
            try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
        }

        private static uint Even(double side) { uint v = (uint)Math.Max(2, Math.Round(side)); return v % 2 == 0 ? v : v - 1; }
    }
}

using System.Linq;
using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    // attachments: fetched once into LocalState\media (which MediaPrune keeps under its size limit) and read from there afterwards
    internal static class Media
    {
        private static async Task<StorageFolder> FolderAsync()
        {
            return await ApplicationData.Current.LocalFolder.CreateFolderAsync("media", CreationCollisionOption.OpenIfExists);
        }

        private static string Safe(string name)
        {
            System.Text.StringBuilder s = new System.Text.StringBuilder();
            foreach (char c in name ?? string.Empty) s.Append(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_' ? c : '_');
            return s.Length > 60 ? s.ToString(s.Length - 60, 60) : s.ToString();
        }

        private static string Extension(ZapMedia media)
        {
            if (!string.IsNullOrEmpty(media.FileName) && media.FileName.LastIndexOf('.') > 0) return media.FileName.Substring(media.FileName.LastIndexOf('.'));
            string mime = (media.MimeType ?? string.Empty).ToLowerInvariant();
            if (mime.Contains("jpeg")) return ".jpg";
            if (mime.Contains("png")) return ".png";
            if (mime.Contains("webp")) return ".webp";
            if (mime.Contains("mp4")) return media.Kind == "audio" ? ".m4a" : ".mp4";
            if (mime.Contains("ogg")) return ".ogg";
            if (mime.Contains("mpeg")) return ".mp3";
            if (mime.Contains("pdf")) return ".pdf";
            switch (media.Kind)
            {
                case "image": return ".jpg";
                case "video": return ".mp4";
                case "audio": return ".ogg";
                default: return ".bin";
            }
        }

        /// <summary>The attachment of a message as a file, downloading and decrypting it the first time.</summary>
        public static async Task<StorageFile> FileAsync(ZapClient client, ZapMessage message)
        {
            ZapMedia media = message.Media;
            StorageFolder folder = await FolderAsync();
            string name = Safe(message.Id) + Extension(media);
            IStorageItem have = await folder.TryGetItemAsync(name);
            StorageFile file = have as StorageFile;
            if (file != null && (await file.GetBasicPropertiesAsync()).Size > 0) return file;

            if (!media.CanDownload) throw new InvalidOperationException("o ficheiro já não está disponível no WhatsApp");
            // a download is whole in memory while it is decrypted (about three times its size): beyond this the phone would close the app
            const long MaxDownload = 40L * 1024 * 1024;
            if (media.Length > MaxDownload)
                throw new InvalidOperationException("o ficheiro tem " + (media.Length / (1024 * 1024)) + " MB, demais para este telemóvel (máximo " + (MaxDownload / (1024 * 1024)) + " MB)");
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            byte[] data = await Task.Run(() => client.DownloadMediaAsync(media));
            if (data == null || data.Length == 0) throw new InvalidOperationException("o ficheiro veio vazio");
            AppCore.Log.Info("anexo: " + media.Kind + " " + (data.Length / 1024) + " KB em " + clock.ElapsedMilliseconds + " ms");
            file = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBytesAsync(file, data);
            return file;
        }

        /// <summary>A file the phone can play: voice notes are Ogg/Opus, which it cannot, so they are turned into WAV once.</summary>
        public static async Task<StorageFile> PlayableAsync(StorageFile file)
        {
            byte[] head = new byte[4];
            using (Stream s = await file.OpenStreamForReadAsync()) await s.ReadAsync(head, 0, 4);
            if (!(head[0] == (byte)'O' && head[1] == (byte)'g' && head[2] == (byte)'g' && head[3] == (byte)'S')) return file;

            StorageFolder folder = await FolderAsync();
            string wavName = file.Name + ".v2.wav";   // v2: the old ones from the 16 kHz decoder were silent
            StorageFile wav = await folder.TryGetItemAsync(wavName) as StorageFile;
            // a WAV from an earlier try that was cut short (or empty) is made again, not handed to the player forever
            if (wav != null && (await wav.GetBasicPropertiesAsync()).Size > 44) return wav;
            IBuffer buffer = await FileIO.ReadBufferAsync(file);
            byte[] ogg = buffer.ToArray();
            byte[] pcm = await Task.Run(() => OpusVoice.OggToWav(ogg));
            wav = await folder.CreateFileAsync(wavName, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBytesAsync(wav, pcm);
            return wav;
        }

        private static readonly System.Threading.SemaphoreSlim _one = new System.Threading.SemaphoreSlim(1);   // one sticker at a time: each is a megabyte while it is opened

        /// <summary>
        /// A sticker as a PNG the phone can show: WebP, which it cannot, is opened by our own decoder and kept small. Null when it is of a kind
        /// that has no picture inside (a drawn animation).
        /// </summary>
        public static async Task<StorageFile> StickerAsync(ZapClient client, ZapMessage message)
        {
            if ((message.Media.MimeType ?? string.Empty).IndexOf("was", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            StorageFolder folder = await FolderAsync();
            string name = Safe(message.Id) + ".sticker.png";
            StorageFile png = await folder.TryGetItemAsync(name) as StorageFile;
            if (png != null && (await png.GetBasicPropertiesAsync()).Size > 0) return png;
            await _one.WaitAsync();
            try
            {
                StorageFile file = await FileAsync(client, message);
                byte[] data = (await FileIO.ReadBufferAsync(file)).ToArray();
                if (data.Length < 12 || data[0] != 'R' || data[8] != 'W') return file;   // a PNG or a JPEG sent as one: as it is
                WebP picture = await Task.Run(() => WebP.Decode(data));
                using (InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream())
                {
                    Windows.Graphics.Imaging.BitmapEncoder encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
                    encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Straight, (uint)picture.Width, (uint)picture.Height, 96, 96, picture.Pixels);
                    double less = 480.0 / Math.Max(picture.Width, picture.Height);
                    if (less < 1)
                    {
                        encoder.BitmapTransform.ScaledWidth = (uint)Math.Max(1, picture.Width * less);
                        encoder.BitmapTransform.ScaledHeight = (uint)Math.Max(1, picture.Height * less);
                        encoder.BitmapTransform.InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant;
                    }
                    await encoder.FlushAsync();
                    byte[] small = new byte[stream.Size];
                    stream.Seek(0);
                    await stream.ReadAsync(small.AsBuffer(), (uint)small.Length, InputStreamOptions.None);
                    png = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteBytesAsync(png, small);
                }
                return png;
            }
            finally { _one.Release(); }
        }

        /// <summary>What was kept of messages that disappeared goes with them.</summary>
        public static async void Forget(System.Collections.Generic.IList<string> ids)
        {
            try
            {
                StorageFolder folder = await FolderAsync();
                System.Collections.Generic.HashSet<string> gone = new System.Collections.Generic.HashSet<string>(ids.Where(i => !string.IsNullOrEmpty(i)).Select(Safe));
                foreach (StorageFile file in await folder.GetFilesAsync())
                {
                    int dot = file.Name.IndexOf('.');
                    if (dot > 0 && gone.Contains(file.Name.Substring(0, dot))) await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
                }
            }
            catch (Exception ex) { AppCore.Log.Warn("temporarias: ficheiros por apagar", ex); }
        }

        public static async Task<BitmapImage> ThumbAsync(string base64)
        {
            byte[] bytes = Convert.FromBase64String(base64);
            InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            BitmapImage image = new BitmapImage();
            await image.SetSourceAsync(stream);
            return image;
        }
    }

    // a voice note: the microphone to WAV in memory, then to Ogg/Opus, which is what WhatsApp plays as one
    internal sealed class VoiceRecorder
    {
        private MediaCapture _capture;
        private InMemoryRandomAccessStream _stream;

        public DateTime Started { get; private set; }

        public async Task StartAsync()
        {
            _capture = new MediaCapture();
            await _capture.InitializeAsync(new MediaCaptureInitializationSettings { StreamingCaptureMode = StreamingCaptureMode.Audio });
            MediaEncodingProfile profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
            profile.Audio = AudioEncodingProperties.CreatePcm(16000, 1, 16);
            _stream = new InMemoryRandomAccessStream();
            await _capture.StartRecordToStreamAsync(profile, _stream);
            Started = DateTime.UtcNow;
        }

        /// <summary>Stops; with <paramref name="keep"/> returns the note as Ogg/Opus and its length in seconds.</summary>
        public async Task<Tuple<byte[], int>> StopAsync(bool keep)
        {
            MediaCapture capture = _capture;
            InMemoryRandomAccessStream stream = _stream;
            _capture = null;
            _stream = null;
            if (capture == null) return null;
            try
            {
                await capture.StopRecordAsync();
                if (!keep) return null;
                byte[] wav = new byte[stream.Size];
                using (DataReader reader = new DataReader(stream.GetInputStreamAt(0)))
                {
                    await reader.LoadAsync((uint)wav.Length);
                    reader.ReadBytes(wav);
                }
                return await Task.Run(() =>
                {
                    int seconds;
                    byte[] ogg = OpusVoice.WavToOgg(wav, out seconds);
                    return Tuple.Create(ogg, seconds);
                });
            }
            finally
            {
                capture.Dispose();
                stream.Dispose();
            }
        }
    }
}

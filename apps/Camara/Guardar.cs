using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Camara
{
    /// <summary>
    /// What was taken becomes a file, one after the other, while the camera is free for the next: the sharpest of the three, or the six
    /// joined, a little edge, a good JPEG, and the moment before it as a video in the same file. Whatever goes wrong with the video, the photograph is kept.
    /// </summary>
    internal static class Guardar
    {
        private static Task _tail = Task.FromResult(0);
        private static int _pending;

        public static int Pending { get { return _pending; } }
        /// <summary>All that was asked until now is written.</summary>
        public static Task Tudo { get { return _tail; } }
        /// <summary>Told on the page's own thread: a file is ready (or null and why it is not).</summary>
        public static event Action<StorageFile, Exception> Feito;

        /// <summary>Called on the page's thread, and goes on there between the heavy parts.</summary>
        public static void Add(Disparo d) { _pending++; _tail = NextAsync(_tail, d); }

        private static async Task NextAsync(Task before, Disparo d)
        {
            try { await before; } catch (Exception) { }
            StorageFile file = null; Exception why = null;
            System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew(); LastFilm = string.Empty; int n = d.Quadros.Count, k = d.Antes.Count;
            try { file = await SaveAsync(d); } catch (Exception ex) { why = ex; } finally { _pending--; }
            _diary.Add(d.Quando.ToString("HH:mm:ss") + " " + d.Modo + ": " + (n > 0 ? n + " imagens" : "JPEG da câmara") + " em " + d.Ms + " ms, gravada em " + t.ElapsedMilliseconds + " ms; antes: " + k + " imagens" + (LastFilm.Length > 0 ? ", " + LastFilm : string.Empty) + (why == null ? string.Empty : "; FALHOU " + why.Message.Trim()));
            if (_diary.Count > 20) _diary.RemoveAt(0);
#if DEBUG
            try { System.IO.File.WriteAllLines(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "diario.txt"), _diary); } catch (Exception) { }
#endif
            d.Quadros.Clear(); d.Antes.Clear(); d.Jpeg = null;
            if (Windows.System.MemoryManager.AppMemoryUsage * 2 > Windows.System.MemoryManager.AppMemoryUsageLimit) GC.Collect();   // big pieces, seldom looked at by the collector itself
            try { Feito?.Invoke(file, why); } catch (Exception) { }   // a page that stumbles does not stop the next picture
        }

        private static async Task<StorageFile> SaveAsync(Disparo d)
        {
            if (d.Quadros.Count == 0 && d.Jpeg == null) throw new InvalidOperationException(Rocka.Lingua.T("a câmara não entregou a fotografia", "the camera gave no picture"));
            // first to the disk, then better: each step writes a new file and only then drops the one before, so that an app closed half way loses nothing
            string name = "MI_" + d.Quando.ToString("yyyyMMdd_HHmmss");
            StorageFile f = null;
            byte[] jpeg;
            if (d.Jpeg != null) jpeg = await TurnedAsync(d.Jpeg, d.Cw);
            else
            {
                Quadro first = d.Quadros[0];
                bool full = Range(d.Camara, first);
                if (d.Modo == Modo.Noite && d.Quadros.Count > 1) try { f = await WriteAsync(name + "_1", await EncodeAsync(first, full, d), null); } catch (Exception) { }
                try { jpeg = await EncodeAsync(await Task.Run(() => One(d)), full, d); }
                catch (Exception) { d.Quadros.Clear(); GC.Collect(); if (f != null) return f; jpeg = await EncodeAsync(first, full, d); }   // as the camera gave it
            }
            f = await WriteAsync(name, jpeg, f);
            if (d.Antes.Count >= 5)
                try
                {
                    TimeSpan still; byte[] mp4;
                    still = TimeSpan.FromMilliseconds(d.Antes[d.Antes.Count - 1].Ms - d.Antes[0].Ms);
                    mp4 = await FilmAsync(d.Antes, d.CwAntes);
                    LastFilm = "vídeo de " + mp4.Length / 1024 + " KB";
                    if (Viva.IsMp4(mp4)) f = await WriteAsync(name + "_MP", Viva.Join(jpeg, mp4, still), f);   // the ending other readers look for
                }
                catch (Exception ex) { LastFilm = "sem vídeo: " + ex.Message.Trim() + " (0x" + ex.HResult.ToString("X8") + ")"; }
            return f;
        }

        private static async Task<byte[]> EncodeAsync(Quadro q, bool full, Disparo d) { return await JpegAsync(await Task.Run(() => Juntar.ToBgra(q, full)), q.W, q.H, d.Cw, d.Quando); }

        private static async Task<StorageFile> WriteAsync(string name, byte[] jpeg, StorageFile old)
        {
            StorageFile f = await Rolo.CreateFileAsync(name + ".jpg", CreationCollisionOption.GenerateUniqueName);
            try { await FileIO.WriteBytesAsync(f, jpeg); }
            catch (Exception) { try { await f.DeleteAsync(); } catch (Exception) { } throw; }   // no half file (a full phone)
            if (old != null) try { await old.DeleteAsync(); } catch (Exception) { }
            return f;
        }

        /// <summary>The phone's camera folder (Imagens > Imagens da câmara); for the pictures made on the PC, one of the app's own.</summary>
        internal static StorageFolder Rolo
        {
            get
            {
#if DEBUG
                if (Maquina.Demo) return ApplicationData.Current.LocalFolder.CreateFolderAsync("rolo", CreationCollisionOption.OpenIfExists).AsTask().ConfigureAwait(false).GetAwaiter().GetResult();
#endif
                return KnownFolders.CameraRoll;
            }
        }

        // how long the last ones took and what came of their videos: the test page writes it in its report
        private static readonly List<string> _diary = new List<string>();
        public static string Diario { get { return _diary.Count == 0 ? "nenhuma desde que a app abriu" : string.Join("\n", _diary); } }
        private static string LastFilm = string.Empty;

        private static Quadro One(Disparo d)
        {
            List<Quadro> all = d.Quadros;
            if (d.Modo == Modo.Noite && all.Count > 1)
            {
                string how; int best;
                Quadro m = Juntar.Merge(all.ToArray(), out how, out best), sharp = all[best];
                all.Clear();
                return Juntar.Sharpen(Juntar.Texture(m, sharp), 0.8);
            }
            // the first is the moment the person chose: another one only when it is clearly sharper
            int use = 0; double top = Juntar.Sharpness(all[0]) * 1.08;
            for (int i = 1; i < all.Count; i++) { double s = Juntar.Sharpness(all[i]); if (s > top) { top = s; use = i; } }
            Quadro q = all[use];
            all.Clear();
            return Juntar.Sharpen(q, 0.8);
        }

        // Does this camera's light go from 0 to 255 (the Mi 4's does) or from 16 to 235? One picture past those limits settles it for good; until
        // then it is taken as the first, and as the second only after three pictures in a row that never went past them.
        private static bool Range(string camera, Quadro q)
        {
            try
            {
                IDictionary<string, object> set = ApplicationData.Current.LocalSettings.Values;
                string key = "luz-" + (camera.Length > 200 ? camera.Substring(camera.Length - 200) : camera);
                object was; int n = set.TryGetValue(key, out was) && was is int ? (int)was : 0;
                if (n < 0) return true;
                if (Juntar.FullRange(q)) { set[key] = -1; return true; }
                set[key] = n = Math.Min(1000, n + 1);
                return n < 3;
            }
            catch (Exception) { return true; }
        }

        private static async Task<byte[]> AllAsync(IRandomAccessStream s)
        {
            byte[] b = new byte[s.Size];
            using (DataReader r = new DataReader(s.GetInputStreamAt(0))) { await r.LoadAsync((uint)b.Length); r.ReadBytes(b); }
            return b;
        }

        private static async Task<byte[]> JpegAsync(byte[] px, int w, int h, int cw, DateTime when)
        {
            using (InMemoryRandomAccessStream o = new InMemoryRandomAccessStream())
            {
                BitmapPropertySet set = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(0.95f, PropertyType.Single) } };
                BitmapEncoder e = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, o, set);
                e.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)w, (uint)h, 96, 96, px);
                await e.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet { { "System.Photo.Orientation", new BitmapTypedValue(Viva.Tag(cw), PropertyType.UInt16) } });
                try
                {
                    await e.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet
                    {
                        { "System.Photo.DateTaken", new BitmapTypedValue(new DateTimeOffset(when), PropertyType.DateTime) },
                        { "System.ApplicationName", new BitmapTypedValue("Mi Camara", PropertyType.String) }
                    });
                }
                catch (Exception) { }
                await e.FlushAsync();
                return await AllAsync(o);
            }
        }

        // the camera's own JPEG: the picture inside is not made again, only what it says about how to hold it
        private static async Task<byte[]> TurnedAsync(byte[] jpeg, int cw)
        {
            if (cw == 0) return jpeg;
            try
            {
                using (InMemoryRandomAccessStream i = new InMemoryRandomAccessStream())
                using (InMemoryRandomAccessStream o = new InMemoryRandomAccessStream())
                {
                    await i.WriteAsync(jpeg.AsBuffer());
                    i.Seek(0);
                    BitmapDecoder d = await BitmapDecoder.CreateAsync(i);
                    BitmapEncoder e = await BitmapEncoder.CreateForTranscodingAsync(o, d);
                    await e.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet { { "System.Photo.Orientation", new BitmapTypedValue(Viva.Tag(cw), PropertyType.UInt16) } });
                    await e.FlushAsync();
                    return await AllAsync(o);
                }
            }
            catch (Exception) { return jpeg; }   // on its side, but there
        }

        // ---- the moment before, as a video ----

        private static async Task<byte[]> FilmAsync(List<Instante> all, int cw)
        {
            // a video's light goes from 16 to 235: frames that use the whole scale are brought into it, or the video would show harder than the photograph
            bool whole = await Task.Run(() => all.Any(i => Juntar.FullRange(i.Q)));
            List<byte[]> frames = await Task.Run(() => all.Select(i => { Quadro t = Viva.Turn(i.Q, cw); if (whole) t = Viva.ToVideo(t); byte[] b = new byte[t.Y.Length + t.UV.Length]; System.Buffer.BlockCopy(t.Y, 0, b, 0, t.Y.Length); System.Buffer.BlockCopy(t.UV, 0, b, t.Y.Length, t.UV.Length); return b; }).ToList());
            long first = all[0].Ms; int n = all.Count;
            long[] at = all.Select(i => i.Ms - first).ToArray();
            bool side = cw == 90 || cw == 270; uint w = (uint)(side ? all[0].Q.H : all[0].Q.W), h = (uint)(side ? all[0].Q.W : all[0].Q.H);
            uint rate = (uint)Math.Max(5, Math.Min(30, Math.Round((n - 1) * 1000.0 / Math.Max(1, at[n - 1]))));
            VideoEncodingProperties raw = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, w, h);
            raw.FrameRate.Numerator = rate; raw.FrameRate.Denominator = 1;
            MediaStreamSource source = new MediaStreamSource(new VideoStreamDescriptor(raw)) { CanSeek = false, BufferTime = TimeSpan.Zero, Duration = TimeSpan.FromMilliseconds(at[n - 1] + 1000 / rate) };
            int next = 0;
            source.Starting += (s, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
            source.SampleRequested += (s, e) =>
            {
                if (next >= n) { e.Request.Sample = null; return; }
                int i = next++;
                MediaStreamSample one = MediaStreamSample.CreateFromBuffer(frames[i].AsBuffer(), TimeSpan.FromMilliseconds(at[i]));
                one.Duration = TimeSpan.FromMilliseconds(i + 1 < n ? at[i + 1] - at[i] : 1000 / rate);
                one.KeyFrame = true;
                e.Request.Sample = one;
            };
            MediaEncodingProfile to = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Vga);
            to.Audio = null;
            to.Video.Width = w; to.Video.Height = h; to.Video.Bitrate = 3000000;
            to.Video.FrameRate.Numerator = rate; to.Video.FrameRate.Denominator = 1;
            using (InMemoryRandomAccessStream o = new InMemoryRandomAccessStream())
            {
                PrepareTranscodeResult ready = await new MediaTranscoder { HardwareAccelerationEnabled = true }.PrepareMediaStreamSourceTranscodeAsync(source, o, to);
                if (!ready.CanTranscode) throw new InvalidOperationException("video: " + ready.FailureReason);
                IAsyncActionWithProgress<double> run = ready.TranscodeAsync();
                Task done = run.AsTask();
                if (await Task.WhenAny(done, Task.Delay(15000)) != done) { run.Cancel(); try { await Task.WhenAny(done, Task.Delay(2000)); } catch (Exception) { } var late = done.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); throw new TimeoutException("video"); }
                await done;
                return await AllAsync(o);
            }
        }

        /// <summary>The video inside a living picture, or null.</summary>
        public static async Task<byte[]> FilmOfAsync(StorageFile f)
        {
            try
            {
                using (IRandomAccessStream s = await f.OpenAsync(FileAccessMode.Read))
                {
                    byte[] head = new byte[Math.Min(131072UL, s.Size)];
                    using (DataReader r = new DataReader(s.GetInputStreamAt(0))) { await r.LoadAsync((uint)head.Length); r.ReadBytes(head); }
                    long n = Viva.VideoLength(head, head.Length);
                    if (n < 100 || n > 60000000 || (ulong)n >= s.Size) return null;
                    byte[] b = new byte[n];
                    using (DataReader r = new DataReader(s.GetInputStreamAt(s.Size - (ulong)n))) { await r.LoadAsync((uint)n); r.ReadBytes(b); }
                    return Viva.IsMp4(b) ? b : null;
                }
            }
            catch (Exception) { return null; }
        }
    }
}

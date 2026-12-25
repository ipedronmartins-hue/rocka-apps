using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Media.Capture;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Controls;

namespace Camara
{
    internal enum Modo { Normal, Hdr, Noite }

    /// <summary>One frame of what was on the screen, and when (milliseconds of one clock).</summary>
    internal sealed class Instante { public long Ms; public Quadro Q; }

    /// <summary>What one touch of the shutter brought: the pictures as the camera gave them (or its JPEG), and the moment before. Guardar makes the file.</summary>
    internal sealed class Disparo
    {
        public Modo Modo;
        public List<Quadro> Quadros = new List<Quadro>();
        public byte[] Jpeg;
        public List<Instante> Antes = new List<Instante>();
        public int Cw;            // how much to turn it clockwise to be seen upright
        public int CwAntes;       // the same for the moment before: the picture on the screen may already come turned
        public DateTime Quando;
        public long Ms;           // how long the taking held the shutter
        public string Camara;     // which one took it: what is learnt about its light is kept by name
    }

    /// <summary>
    /// The camera while the app is on screen: the picture on the screen, focus, flash, the last second and a half kept for the living
    /// picture, and the shutter. What was measured on the Mi 4 (docs/camara.md) chose the ways: no compression by the driver, the largest
    /// size, three in a row when there is little light, HDR by Windows, six joined at night. One action at a time (_gate).
    /// </summary>
    internal sealed class Maquina
    {
        public const int AntesMs = 1600, EntreMs = 66;

        /// <summary>The phone lends its camera to one at a time: whoever opens it waits for the one before (another page, the test) to let go.</summary>
        public static readonly SemaphoreSlim Uma = new SemaphoreSlim(1);
        private int _mine;
        private volatile bool _quit;
        /// <summary>It is no longer wanted: an opening under way stops at the next step.</summary>
        public void Desistir() { _quit = true; }
        private void Alive() { if (_quit || _closed) throw new OperationCanceledException(); }

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1);
        private MediaCapture _cap;
        private CaptureElement _view;
        private LowLagPhotoCapture _low;
        private AdvancedPhotoCapture _adv;
        private Modo _modo;
        private bool _nv12, _shooting;
        private volatile bool _closed, _broken;
        private string _id = string.Empty;

        public bool Frente { get; private set; }
        public bool TemOutra { get; private set; }
        public bool TemHdr { get; private set; }
        public bool TemFlash { get; private set; }
        public bool TemLuz { get; private set; }
        public float LuzMin { get; private set; }
        public float LuzMax { get; private set; }
        public float LuzPasso { get; private set; }
        public bool Viva = true;            // keep the moment before
        public int Flash;                   // 0 off, 1 automatic, 2 on
        public bool Pronta { get { return _low != null || _adv != null || Demo; } }
        /// <summary>The camera stopped by itself: it has to be opened again.</summary>
        public event Action Falhou;

#if DEBUG
        public static bool Demo { get { return Rocka.Ui.Retratos.On; } }
#else
        public const bool Demo = false;
#endif

        // ---- on and off ----

        public async Task OpenAsync(CaptureElement view, bool front, Modo modo)
        {
            await _gate.WaitAsync();
            try
            {
                _view = view; Frente = front; _modo = modo;
                if (Demo) { TemHdr = TemFlash = TemOutra = true; _before = AntesAsync(); return; }
                if (!await Uma.WaitAsync(12000)) throw new TimeoutException(Rocka.Lingua.T("a câmara ainda está ocupada", "the camera is still busy"));
                _mine = 1;
                Alive();
                DeviceInformationCollection all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
                Func<Windows.Devices.Enumeration.Panel, DeviceInformation> at = p => all.FirstOrDefault(d => d.EnclosureLocation != null && d.EnclosureLocation.Panel == p);
                DeviceInformation back = at(Windows.Devices.Enumeration.Panel.Back), face = at(Windows.Devices.Enumeration.Panel.Front), use = (front ? face : back) ?? back ?? face ?? all.FirstOrDefault();
                if (use == null) throw new InvalidOperationException(Rocka.Lingua.T("não há nenhuma câmara", "there is no camera"));
                TemOutra = back != null && face != null;
                Frente = face != null && use.Id == face.Id;
                _id = use.Id;
                MediaCapture c = new MediaCapture();
                c.Failed += (s, e) => { if (_closed) return; _broken = true; Falhou?.Invoke(); };
                _cap = c;
                await In(Done(c.InitializeAsync(new MediaCaptureInitializationSettings { VideoDeviceId = use.Id, StreamingCaptureMode = StreamingCaptureMode.Video, PhotoCaptureSource = PhotoCaptureSource.Auto }).AsTask()), 90);   // the first time it waits for the person to allow it
                Alive();
                VideoDeviceController v = c.VideoDeviceController;
                Try(() => v.PrimaryUse = CaptureUse.Photo);
                IMediaEncodingProperties photo = Largest(v);
                await TryAsync(() => ScreenAsync(v, photo));
                view.Source = c;
                await In(Done(c.StartPreviewAsync().AsTask()));
                Alive();
                if (photo != null) await TryAsync(() => v.SetMediaStreamPropertiesAsync(MediaStreamType.Photo, photo).AsTask());
                Try(() => TemHdr = v.AdvancedPhotoControl.Supported && v.AdvancedPhotoControl.SupportedModes.Contains(AdvancedPhotoMode.Hdr));
                Try(() => TemFlash = v.FlashControl.Supported);
                Try(() => { ExposureCompensationControl l = v.ExposureCompensationControl; TemLuz = l.Supported; LuzMin = l.Min; LuzMax = l.Max; LuzPasso = l.Step; });
                // by hand from an earlier app or from the test page: back to automatic
                await TryAsync(async () => { if (v.IsoSpeedControl.Supported && !v.IsoSpeedControl.Auto) await v.IsoSpeedControl.SetAutoAsync(); });
                await TryAsync(async () => { if (v.ExposureControl.Supported && !v.ExposureControl.Auto) await v.ExposureControl.SetAutoAsync(true); });
                ApplyFlash();
                if (_modo == Modo.Hdr && !TemHdr) _modo = Modo.Normal;
                await PrepareOrNormalAsync();
                Alive();
                var going = FollowAsync();
                _before = AntesAsync();
            }
            finally { _gate.Release(); }
        }

        /// <summary>Lets go of the camera. What is being taken gets a moment to end.</summary>
        public async Task CloseAsync()
        {
            if (_closed) return;
            _closed = true;
            bool mine = await _gate.WaitAsync(_shooting ? 5000 : 3000);
            try
            {
                MediaCapture c = _cap; _cap = null;
                if (c != null)
                {
                    await Soon(_before, 500);
                    await Soon(FinishAsync(), 1000);
                    await Soon(TryAsync(() => c.StopPreviewAsync().AsTask()), 1000);
                    Try(() => { if (_view.Source == c) _view.Source = null; });
                    Try(c.Dispose);
                }
                lock (_ring) { _ring.Clear(); _free.Clear(); }
            }
            finally { if (mine) _gate.Release(); if (Interlocked.Exchange(ref _mine, 0) == 1) Uma.Release(); }
        }

        private static async Task<bool> Done(Task t) { await t; return true; }

        private static void Try(Action a) { try { a(); } catch (Exception) { } }
        private static async Task TryAsync(Func<Task> a) { try { await a(); } catch (Exception) { } }
        private static async Task Soon(Task t, int ms) { try { if (await Task.WhenAny(t, Task.Delay(ms)) == t) await t; else { var late = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted); } } catch (Exception) { } }

        // a camera that does not answer ends the wait instead of holding the shutter for ever
        private async Task<T> In<T>(Task<T> work, int seconds = 15)
        {
            if (await Task.WhenAny(work, Task.Delay(seconds * 1000)) == work) return await work;
            var late = work.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            _broken = true;
            throw new TimeoutException(Rocka.Lingua.T("a câmara deixou de responder", "the camera stopped answering"));
        }

        private static uint W(IMediaEncodingProperties p) { ImageEncodingProperties i = p as ImageEncodingProperties; VideoEncodingProperties v = p as VideoEncodingProperties; return i != null ? i.Width : v != null ? v.Width : 0; }
        private static uint H(IMediaEncodingProperties p) { ImageEncodingProperties i = p as ImageEncodingProperties; VideoEncodingProperties v = p as VideoEncodingProperties; return i != null ? i.Height : v != null ? v.Height : 0; }

        // the largest picture, without compression when the camera gives it so
        private IMediaEncodingProperties Largest(VideoDeviceController v)
        {
            List<IMediaEncodingProperties> all;
            try { all = v.GetAvailableMediaStreamProperties(MediaStreamType.Photo).OrderByDescending(p => (long)W(p) * H(p)).ToList(); } catch (Exception) { return null; }
            if (all.Count == 0) return null;
            IMediaEncodingProperties raw = all.FirstOrDefault(p => string.Equals(p.Subtype, "NV12", StringComparison.OrdinalIgnoreCase));
            // a camera whose largest pictures only come as JPEG: the size wins
            _nv12 = raw != null && (long)W(raw) * H(raw) * 10 >= (long)W(all[0]) * H(all[0]) * 9;
            return _nv12 ? raw : all[0];
        }

        // the picture on the screen: the shape of the photograph, no larger than the screen can show, as many a second as there are up to 30
        private async Task ScreenAsync(VideoDeviceController v, IMediaEncodingProperties photo)
        {
            double shape = photo == null || H(photo) == 0 ? 4 / 3.0 : (double)W(photo) / H(photo);
            VideoEncodingProperties best = v.GetAvailableMediaStreamProperties(MediaStreamType.VideoPreview).OfType<VideoEncodingProperties>()
                .Where(p => p.Height >= 480 && p.Height <= 1080 && Math.Abs((double)p.Width / p.Height - shape) < 0.03 && Rate(p) <= 31)
                .OrderByDescending(p => p.Height).ThenByDescending(Rate).ThenByDescending(p => string.Equals(p.Subtype, "NV12", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
            if (best != null) await v.SetMediaStreamPropertiesAsync(MediaStreamType.VideoPreview, best);
        }

        // For the test page only: the camera page lies down instead (MainPage.Lie). Only a note for whoever draws it. SetPreviewRotation turns every frame and puts it, small, inside the lying one (Mi 4, 22/12/2026).
        // Has to come after the picture is running.
        internal static async Task RodarAsync(MediaCapture c, int cw)
        {
            IMediaEncodingProperties p = c.VideoDeviceController.GetMediaStreamProperties(MediaStreamType.VideoPreview);
            p.Properties[new Guid("C380465D-2271-428C-9B83-ECEA3B4A85C1")] = (uint)cw;   // MF_MT_VIDEO_ROTATION
            await c.SetEncodingPropertiesAsync(MediaStreamType.VideoPreview, p, null);
        }

        private static double Rate(VideoEncodingProperties p) { return p.FrameRate == null || p.FrameRate.Denominator == 0 ? 0 : (double)p.FrameRate.Numerator / p.FrameRate.Denominator; }

        // ---- ways of taking ----

        public async Task ModoAsync(Modo m)
        {
            await _gate.WaitAsync();
            try
            {
                if (_modo == m || _closed) return;
                _modo = m;
                if (_cap == null) return;
                _shooting = true;
                await QuietAsync();
                await PrepareOrNormalAsync();
            }
            finally { _shooting = false; _gate.Release(); }
        }

        /// <summary>The way it is taking now: a phone that refuses the HDR stays in the normal one.</summary>
        public Modo Agora { get { return _modo; } }

        private async Task PrepareOrNormalAsync()
        {
            try { await PrepareAsync(); return; }
            catch (Exception) when (_modo == Modo.Hdr && !_broken) { }
            _modo = Modo.Normal; TemHdr = false;
            await PrepareAsync();
        }

        // a frame of the screen on its way ends first
        private async Task QuietAsync() { for (int i = 0; i < 25 && _grabbing; i++) await Task.Delay(10); }

        private async Task FinishAsync()
        {
            LowLagPhotoCapture l = _low; AdvancedPhotoCapture a = _adv; _low = null; _adv = null;
            if (l != null) await TryAsync(() => l.FinishAsync().AsTask());
            if (a != null) await TryAsync(() => a.FinishAsync().AsTask());
        }

        // kept ready, so that the shutter only has to ask
        private async Task PrepareAsync()
        {
            await FinishAsync();
            if (_modo == Modo.Hdr)
            {
                _cap.VideoDeviceController.AdvancedPhotoControl.Configure(new AdvancedPhotoCaptureSettings { Mode = AdvancedPhotoMode.Hdr });
                _adv = await In(_cap.PrepareAdvancedPhotoCaptureAsync(ImageEncodingProperties.CreateJpeg()).AsTask());   // with a size written it refuses (0xC00D36B4)
                return;
            }
            if (_nv12)
                try
                {
                    ImageEncodingProperties e = ImageEncodingProperties.CreateUncompressed(MediaPixelFormat.Nv12);
                    IMediaEncodingProperties now = _cap.VideoDeviceController.GetMediaStreamProperties(MediaStreamType.Photo);
                    e.Width = W(now); e.Height = H(now);
                    _low = await In(_cap.PrepareLowLagPhotoCaptureAsync(e).AsTask());
                    return;
                }
                catch (Exception) when (!_broken) { _nv12 = false; }
            _low = await In(_cap.PrepareLowLagPhotoCaptureAsync(ImageEncodingProperties.CreateJpeg()).AsTask());
        }

        public void ApplyFlash()
        {
            if (_cap == null || !TemFlash) return;
            FlashControl f = _cap.VideoDeviceController.FlashControl;
            Try(() => { f.Enabled = Flash != 0; f.Auto = Flash == 1; });
        }

        public async Task LuzAsync(float v)
        {
            if (_cap == null || !TemLuz) return;
            await TryAsync(() => _cap.VideoDeviceController.ExposureCompensationControl.SetValueAsync(v).AsTask());
        }

        /// <summary>How near it can go (1: not at all). Zero when this camera does not do it by itself.</summary>
        public float ZoomMax { get { try { ZoomControl z = _cap == null ? null : _cap.VideoDeviceController.ZoomControl; return z != null && z.Supported ? z.Max : 0; } catch (Exception) { return 0; } } }
        public void Zoom(float f)
        {
            if (_cap == null) return;
            Try(() => { ZoomControl z = _cap.VideoDeviceController.ZoomControl; if (z.Supported) z.Value = Math.Max(z.Min, Math.Min(z.Max, f)); });
        }

        // ---- focus ----

        private int _asked;   // the last focus asked for with a finger

        // follows what is in front of it
        private async Task FollowAsync()
        {
            if (_cap == null) return;
            VideoDeviceController v = _cap.VideoDeviceController;
            await TryAsync(async () => { if (v.RegionsOfInterestControl.MaxRegions > 0) await v.RegionsOfInterestControl.ClearRegionsAsync(); });
            await TryAsync(async () =>
            {
                FocusControl f = v.FocusControl;
                if (!f.Supported) return;
                FocusMode m = f.SupportedFocusModes.Contains(FocusMode.Continuous) ? FocusMode.Continuous : FocusMode.Auto;
                f.Configure(Ask(f, m));
                await Soon(f.FocusAsync().AsTask(), 3000);
            });
        }

        private static FocusSettings Ask(FocusControl f, FocusMode m)
        {
            FocusSettings s = new FocusSettings { Mode = m };
            Try(() => { if (f.SupportedFocusRanges.Contains(AutoFocusRange.FullRange)) s.AutoFocusRange = AutoFocusRange.FullRange; });
            return s;
        }

        /// <summary>Focus and light by the thing touched; x and y from 0 to 1 on the picture as the person sees it. After ten seconds it follows by itself again.</summary>
        public async Task<bool> FocarAsync(double x, double y)
        {
            if (Demo) return true;
            MediaCapture c = _cap;
            if (c == null || _shooting) return false;
            int me = ++_asked;
            VideoDeviceController v = c.VideoDeviceController;
            // from the screen to the camera's own picture, which lies on its side
            double sx = Frente ? 1 - y : y, sy = 1 - x;   // the front one is shown as in a mirror
            const double S = 0.16;
            Rect at = new Rect(Math.Max(0, Math.Min(1 - S, sx - S / 2)), Math.Max(0, Math.Min(1 - S, sy - S / 2)), S, S);
            await TryAsync(async () =>
            {
                RegionsOfInterestControl r = v.RegionsOfInterestControl;
                if (r.MaxRegions > 0) await r.SetRegionsAsync(new[] { new RegionOfInterest { Bounds = at, BoundsNormalized = true, Type = RegionOfInterestType.Unknown, Weight = 100, AutoFocusEnabled = r.AutoFocusSupported, AutoExposureEnabled = r.AutoExposureSupported } });
            });
            bool sharp = false;
            await TryAsync(async () =>
            {
                FocusControl f = v.FocusControl;
                if (!f.Supported) { sharp = true; return; }
                if (f.SupportedFocusModes.Contains(FocusMode.Single)) f.Configure(Ask(f, FocusMode.Single));
                await Soon(f.FocusAsync().AsTask(), 3500);
                sharp = f.FocusState == MediaCaptureFocusState.Focused;
            });
            var later = BackAsync(me);
            return sharp;
        }

        private async Task BackAsync(int me) { await Task.Delay(10000); if (me == _asked && !_closed && !_shooting) await FollowAsync(); }

        // ---- the moment before ----

        private readonly List<Instante> _ring = new List<Instante>();
        private readonly Stack<Quadro> _free = new Stack<Quadro>();   // used again: half a megabyte fifteen times a second would keep the collector busy
        private volatile bool _grabbing;
        private Task _before = Task.FromResult(0);
        private bool _turned;                                          // the frames of the screen come already turned upright
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private async Task AntesAsync()
        {
            int w = 640, h = 480, bad = 0;
            VideoFrame frame = null;
            try
            {
                if (!Demo)
                {
                    VideoEncodingProperties p = _cap.VideoDeviceController.GetMediaStreamProperties(MediaStreamType.VideoPreview) as VideoEncodingProperties;
                    if (p != null && p.Width > 0) h = Math.Max(240, Math.Min(640, ((int)(640 * p.Height / p.Width) + 8) / 16 * 16));   // sizes in sixteens: what the phone's encoder likes
                    // one as it comes says if the turn asked for the screen is already in it: taller than wide
                    await TryAsync(async () =>
                    {
                        using (VideoFrame own = await _cap.GetPreviewFrameAsync())
                        {
                            int ow = own.SoftwareBitmap != null ? own.SoftwareBitmap.PixelWidth : own.Direct3DSurface != null ? own.Direct3DSurface.Description.Width : 0;
                            int oh = own.SoftwareBitmap != null ? own.SoftwareBitmap.PixelHeight : own.Direct3DSurface != null ? own.Direct3DSurface.Description.Height : 0;
                            _turned = oh > ow;
                        }
                    });
                    if (_turned) { int side = w; w = h; h = side; }
                    frame = new VideoFrame(BitmapPixelFormat.Nv12, w, h);
                }
                while (!_closed && !_broken && bad < 5)
                {
                    if (!Viva || _shooting) { await Task.Delay(100); continue; }
                    long t = Clock.ElapsedMilliseconds;
                    Quadro q = null;
                    lock (_ring) if (_free.Count > 0) q = _free.Pop();
                    if (q == null) q = new Quadro(w, h);
                    _grabbing = true;
                    try
                    {
                        if (Demo) { Quadro into = q; await Task.Run(() => Cena(into, t / 1000.0)); }
                        else
                        {
                            MediaCapture c = _cap;
                            if (c == null) return;
                            await c.GetPreviewFrameAsync(frame);
                            Quadro into = q;
                            await Task.Run(() => Prova.Copy(frame.SoftwareBitmap, into));
                        }
                        bad = 0;
                        lock (_ring)
                        {
                            _ring.Add(new Instante { Ms = t, Q = q });
                            while (_ring.Count > 0 && t - _ring[0].Ms > AntesMs) { _free.Push(_ring[0].Q); _ring.RemoveAt(0); }
                        }
                    }
                    catch (Exception) { bad++; }
                    finally { _grabbing = false; }
                    if (bad > 0) await Task.Delay(200);
                    int left = EntreMs - (int)(Clock.ElapsedMilliseconds - t);
                    if (left > 0) await Task.Delay(left);
                }
            }
            catch (Exception) { }   // no moment before: the photograph is what matters
            finally { if (frame != null) frame.Dispose(); }
        }

        private List<Instante> TakeBefore()
        {
            lock (_ring)
            {
                List<Instante> all = new List<Instante>(_ring);
                _ring.Clear();
                long now = Clock.ElapsedMilliseconds;
                all.RemoveAll(i => now - i.Ms > AntesMs + 300);
                return all;
            }
        }

        // ---- the shutter ----

        private static ulong Free() { ulong most = Windows.System.MemoryManager.AppMemoryUsageLimit, now = Windows.System.MemoryManager.AppMemoryUsage; return now >= most ? 0 : most - now; }

        /// <summary>Takes it. "taken" is told once, when the picture that counts is in: the person can move. ccw: how the phone is turned.</summary>
        public async Task<Disparo> DispararAsync(int ccw, Action taken)
        {
            await _gate.WaitAsync();
            _shooting = true;
            Disparo d = null; Stopwatch held = Stopwatch.StartNew();
            try
            {
                if (_closed || !Pronta) throw new OperationCanceledException();
                d = new Disparo { Modo = _modo, Quando = DateTime.Now, Cw = Frente ? (270 + ccw) % 360 : (450 - ccw) % 360, Camara = _id };
                if (Viva) d.Antes = TakeBefore();
                d.CwAntes = _turned ? (d.Cw + 360 - (Frente ? 270 : 90)) % 360 : d.Cw;
                if (Demo) { await Task.Run(() => { for (int i = 0; i < (_modo == Modo.Noite ? 6 : 3); i++) { Quadro q = new Quadro(4208, 3156); Cena(q, Clock.ElapsedMilliseconds / 1000.0, i + 1); d.Quadros.Add(q); } }); taken(); return d; }
                await QuietAsync();
                await SettledAsync();
                if (_modo == Modo.Hdr)
                {
                    AdvancedCapturedPhoto p = await In(_adv.CaptureAsync().AsTask());
                    taken();
                    using (CapturedFrame f = p.Frame) d.Jpeg = await BytesAsync(f);
                    return d;
                }
                int many = _modo == Modo.Noite ? 6 : Many();
                for (int i = 0; i < many; i++)
                {
                    if (_closed && i > 0) break;
                    // room for this one, and for what the saving needs: about nine bytes for each point when they are joined, five when not
                    if (i > 0 && Free() < (ulong)(d.Quadros[0].Y.Length * (_modo == Modo.Noite ? 11.0 : 7.0))) break;
                    try
                    {
                        CapturedPhoto p = await In(_low.CaptureAsync().AsTask());
                        using (CapturedFrame f = p.Frame)
                        {
                            if (i == 0 && _modo == Modo.Normal) taken();
                            if (!_nv12) { d.Jpeg = await BytesAsync(f); break; }
                            d.Quadros.Add(await Prova.QuadroOf(f));
                        }
                    }
                    catch (Exception) when (i > 0) { break; }   // what is already here is kept
                }
                if (_modo == Modo.Noite) taken();
                return d;
            }
            finally
            {
                if (d != null) d.Ms = held.ElapsedMilliseconds;
                _shooting = false;
                _gate.Release();
                if (_asked > 0 && !_closed) { _asked = 0; var f = FollowAsync(); }
                if (_broken && !_closed) Falhou?.Invoke();
            }
        }

        // in good light the picture is fast and clean: one is enough. With the flash too: it would fire three times
        private int Many()
        {
            if (Flash != 0 && TemFlash) return 1;
            try { IsoSpeedControl i = _cap.VideoDeviceController.IsoSpeedControl; if (i.Supported && i.Value > 0 && i.Value < 300) return 1; } catch (Exception) { }
            return 3;
        }

        // a focus on its way gets a moment to arrive
        private async Task SettledAsync()
        {
            try
            {
                FocusControl f = _cap.VideoDeviceController.FocusControl;
                if (!f.Supported) return;
                for (int i = 0; i < 12 && f.FocusState == MediaCaptureFocusState.Searching; i++) await Task.Delay(50);
            }
            catch (Exception) { }
        }

        private static async Task<byte[]> BytesAsync(IRandomAccessStream s)
        {
            byte[] b = new byte[s.Size];
            s.Seek(0);
            using (DataReader r = new DataReader(s.GetInputStreamAt(0))) { await r.LoadAsync((uint)b.Length); r.ReadBytes(b); }
            return b;
        }

        // ---- invented scene, for the pictures made on the PC ----

        private static void Cena(Quadro q, double t, int seed = 0)
        {
            int w = q.W, h = q.H; double k = w / 640.0, bx = (0.15 + 0.7 * (0.5 + 0.5 * Math.Sin(t * 1.7))) * w, by = 0.6 * h, r2 = 40 * k * 40 * k;
            Parallel.For(0, h, y =>
            {
                Random r = seed == 0 ? null : new Random(seed * 7919 + y);
                for (int x = 0; x < w; x++)
                {
                    double v = 60 + 110.0 * x / w + (((int)(x / (24 * k)) ^ (int)(y / (24 * k))) & 1) * 14, a = x - bx, b = y - by;
                    if (a * a + b * b < r2) v = 230;
                    q.Y[y * w + x] = (byte)(r == null ? v : Math.Max(0, Math.Min(255, v + r.Next(-5, 6))));
                }
                if (y < h / 2) for (int x = 0; x < w; x += 2) { q.UV[y * w + x] = (byte)(110 + 40.0 * y / h); q.UV[y * w + x + 1] = (byte)(150 - 50.0 * x / w); }
            });
        }
    }
}

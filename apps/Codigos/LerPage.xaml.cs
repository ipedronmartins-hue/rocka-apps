using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Graphics.Display;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Media.Capture;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Codigos
{
    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal unsafe interface IMemoryBufferByteAccess { void GetBuffer(out byte* buffer, out uint capacity); }

    /// <summary>The camera, looking for a code. It holds the camera only while it is on the screen, and gives back the first code it is sure of.</summary>
    public sealed partial class LerPage : Page
    {
        private static TaskCompletionSource<Lido> _wanted;
        /// <summary>Opens the camera and waits. Null when the person goes back.</summary>
        internal static Task<Lido> PedirAsync(Frame frame)
        {
            _wanted = new TaskCompletionSource<Lido>();
            if (!frame.Navigate(typeof(LerPage))) _wanted.TrySetResult(null);
            return _wanted.Task;
        }

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);   // opening and closing, one at a time
        private MediaCapture _cap;
        private Task _loop = Task.FromResult(0);
        private volatile bool _here, _stop;
        private bool _done, _lamp;
        private readonly Windows.System.Display.DisplayRequest _awake = new Windows.System.Display.DisplayRequest();
        private bool _held;

        public LerPage()
        {
            this.InitializeComponent();
            CloseButton.Content = Textos.T("voltar", "back"); LampButton.Content = Textos.T("luz", "light");
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Window.Current.VisibilityChanged += Seen;
            _here = true;
            var go = SyncAsync();
        }
        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            Window.Current.VisibilityChanged -= Seen;
            Lie(false);
            if (!_done) { _done = true; _wanted.TrySetResult(null); }
            var go = LeaveAsync();
        }
        private void Seen(object sender, VisibilityChangedEventArgs e) { _here = e.Visible; var go = SyncAsync(); }

        internal Task LeaveAsync() { _here = false; return SyncAsync(); }

        private void Close_Click(object sender, RoutedEventArgs e) { Back(); }
        internal void Back() { if (Frame.CanGoBack && Frame.Content == this) Frame.GoBack(); }

        private void Say(string text) { Hint.Text = text; }

        private static bool Demo
        {
            get
            {
#if DEBUG
                return Rocka.Ui.Retratos.On;
#else
                return false;
#endif
            }
        }

        // the camera follows whether the page is on the screen, whatever the order things happened in
        private async Task SyncAsync()
        {
            await _gate.WaitAsync();
            try
            {
                if (_here && _cap == null) await OpenAsync();
                else if (!_here && _cap != null) await ShutAsync();
                if (!_here && _cap != null) await ShutAsync();   // left while it opened
            }
            catch (UnauthorizedAccessException) { await ShutAsync(); Lie(false); Say(Textos.T("A app não tem licença para usar a câmara. Dá-lha em Definições > Privacidade > Câmara.", "The app may not use the camera. Allow it in Settings > Privacy > Camera.")); }
            catch (Exception ex) { await ShutAsync(); Lie(false); Say(Textos.T("A câmara não abriu. ", "The camera did not open. ") + (ex is Aviso ? ex.Message : Rocka.Falhas.Say(ex))); }
            finally { _gate.Release(); }
        }

        private async Task OpenAsync()
        {
            Say(Textos.T("Aponta para o código. Aproxima devagar.", "Point at the code. Move closer slowly."));
            if (Demo) { Lie(true); return; }
            var all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            DeviceInformation use = all.FirstOrDefault(d => d.EnclosureLocation != null && d.EnclosureLocation.Panel == Windows.Devices.Enumeration.Panel.Back) ?? all.FirstOrDefault();
            if (use == null) throw new Aviso("Não encontrei nenhuma câmara.", "I found no camera.");
            MediaCapture c = _cap = new MediaCapture();
            c.Failed += (s, e) => { var go = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (_cap == c) { _stop = true; Say(Textos.T("A câmara parou. Volta atrás e abre outra vez.", "The camera stopped. Go back and open it again.")); } }); };
            // the first time the system asks, and that box is for a phone standing up: only then does the page lie down
            await c.InitializeAsync(new MediaCaptureInitializationSettings { VideoDeviceId = use.Id, StreamingCaptureMode = StreamingCaptureMode.Video });
            if (!_here) return;
            Lie(true);
            VideoDeviceController v = c.VideoDeviceController;
            try
            {
                VideoEncodingProperties best = v.GetAvailableMediaStreamProperties(MediaStreamType.VideoPreview).OfType<VideoEncodingProperties>()
                    .Where(p => p.Width >= 1024 && p.Width <= 1920 && p.Height >= 700).OrderBy(p => p.Width).ThenByDescending(p => string.Equals(p.Subtype, "NV12", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
                if (best != null) await v.SetMediaStreamPropertiesAsync(MediaStreamType.VideoPreview, best);
            }
            catch (Exception) { }
            View.Source = c;
            await c.StartPreviewAsync();
            if (!_held) { try { _awake.RequestActive(); _held = true; } catch (Exception) { } }
            try { LampButton.Visibility = v.TorchControl.Supported ? Visibility.Visible : Visibility.Collapsed; } catch (Exception) { }
            _lamp = false; _stop = false;
            await FollowAsync();
            _loop = LookAsync(c);
        }

        private async Task ShutAsync()
        {
            MediaCapture c = _cap; _cap = null; _stop = true;
            if (_held) { _held = false; try { _awake.RequestRelease(); } catch (Exception) { } }
            if (c == null) return;
            await Task.WhenAny(_loop, Task.Delay(1500));
            try { await Task.WhenAny(c.StopPreviewAsync().AsTask(), Task.Delay(1500)); } catch (Exception) { }
            try { if (View.Source == c) View.Source = null; } catch (Exception) { }
            try { c.Dispose(); } catch (Exception) { }
        }

        private static FocusSettings Ask(FocusControl f, FocusMode m)
        {
            FocusSettings s = new FocusSettings { Mode = m };
            try { if (f.SupportedFocusRanges.Contains(AutoFocusRange.FullRange)) s.AutoFocusRange = AutoFocusRange.FullRange; } catch (Exception) { }
            return s;
        }
        private async Task FollowAsync()
        {
            try
            {
                FocusControl f = _cap == null ? null : _cap.VideoDeviceController.FocusControl;
                if (f == null || !f.Supported) return;
                if (f.SupportedFocusModes.Contains(FocusMode.Continuous)) { f.Configure(Ask(f, FocusMode.Continuous)); await f.FocusAsync(); }
                else if (f.SupportedFocusModes.Contains(FocusMode.Single)) { f.Configure(Ask(f, FocusMode.Single)); var go = f.FocusAsync().AsTask().ContinueWith(t => t.Exception); }
            }
            catch (Exception) { }
        }
        private bool _focusing;
        private async void Ui_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_focusing || _cap == null) return;
            _focusing = true;
            try { FocusControl f = _cap.VideoDeviceController.FocusControl; if (f.Supported) { if (f.SupportedFocusModes.Contains(FocusMode.Single)) f.Configure(Ask(f, FocusMode.Single)); await Task.WhenAny(f.FocusAsync().AsTask(), Task.Delay(3500)); } }
            catch (Exception) { }
            _focusing = false;
        }
        private void Lamp_Click(object sender, RoutedEventArgs e) { try { _cap.VideoDeviceController.TorchControl.Enabled = _lamp = !_lamp; } catch (Exception) { } }

        // ---- looking ----

        private async Task LookAsync(MediaCapture c)
        {
            VideoFrame frame = null; string last = null; int bad = 0; bool side = true;
            try
            {
                VideoEncodingProperties p = c.VideoDeviceController.GetMediaStreamProperties(MediaStreamType.VideoPreview) as VideoEncodingProperties;
                int w = 1280, h = 720;
                if (p != null && p.Width > 0) { w = (int)Math.Min(1280, p.Width) / 16 * 16; h = (int)((long)w * p.Height / p.Width + 8) / 16 * 16; }   // sizes in sixteens, as phones like them
                frame = new VideoFrame(BitmapPixelFormat.Nv12, w, h);
                byte[] light = new byte[w * h], turned = new byte[w * h];
                while (!_stop && bad < 20)
                {
                    long t = Environment.TickCount;
                    Lido got = null;
                    try
                    {
                        await c.GetPreviewFrameAsync(frame);
                        bool now = side; side = !side;   // a barcode held across the screen lies along the camera's short side: each frame is tried one way
                        got = await Task.Run(() => { Light(frame.SoftwareBitmap, light, w, h); if (!now) return Desenho.Ler(light, w, w, h, false); Virar(light, turned, w, h); return Desenho.Ler(turned, h, h, w, false); });
                        bad = 0;
                    }
                    catch (Exception) { bad++; }
                    if (_stop) return;
                    if (got != null)
                    {
                        string is_ = got.Formato + "|" + got.Texto;
                        if (Desenho.Seguro(got.Formato) || last == is_) { Found(got); return; }
                        last = is_;   // no check of its own: it has to come twice the same
                    }
                    await Task.Delay(Math.Max(20, 120 - (Environment.TickCount - (int)t)));
                }
                if (bad >= 20) Say(Textos.T("Este telemóvel não me deixa ver a imagem da câmara. Tira uma fotografia ao código e usa \"escolher uma imagem\".", "This phone does not let me see the camera's picture. Photograph the code and use \"choose a picture\"."));
            }
            catch (Exception) { }
            finally { if (frame != null) frame.Dispose(); }
        }

        private void Found(Lido l)
        {
            if (_done || !_here) return;
            _done = true; _stop = true;
            TaskCompletionSource<Lido> to = _wanted;
            Back();
            to.TrySetResult(l);
        }

        internal static void Virar(byte[] a, byte[] to, int w, int h) { for (int y = 0; y < h; y++) for (int x = 0, at = h - 1 - y; x < w; x++, at += h) to[at] = a[y * w + x]; }

        private static unsafe void Light(SoftwareBitmap b, byte[] to, int w, int h)
        {
            using (BitmapBuffer buf = b.LockBuffer(BitmapBufferAccessMode.Read))
            using (Windows.Foundation.IMemoryBufferReference r = buf.CreateReference())
            {
                byte* p; uint n; ((IMemoryBufferByteAccess)r).GetBuffer(out p, out n);
                BitmapPlaneDescription y = buf.GetPlaneDescription(0);
                if (y.Width < w || y.Height < h || y.StartIndex + (long)y.Stride * (h - 1) + w > n) throw new Exception("short");
                for (int i = 0; i < h; i++) Marshal.Copy((IntPtr)(p + y.StartIndex + (long)y.Stride * i), to, i * w, w);
            }
        }

        // ---- standing on a page that lies ----

        private static readonly bool Phone = DisplayInformation.GetForCurrentView().NativeOrientation == DisplayOrientations.Portrait;
        private static void Lie(bool on) { try { DisplayInformation.AutoRotationPreferences = on && Phone ? DisplayOrientations.Landscape : DisplayOrientations.Portrait; } catch (Exception) { } }

        private void Room_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double w = e.NewSize.Width, h = e.NewSize.Height; bool lying = w > h && Phone;
            Ui.Width = lying ? h : w; Ui.Height = lying ? w : h; UiTurn.Angle = lying ? -90 : 0;
            Canvas.SetLeft(Ui, (w - Ui.Width) / 2); Canvas.SetTop(Ui, (h - Ui.Height) / 2);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Controls;

namespace Camara
{
    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal unsafe interface IMemoryBufferByteAccess { void GetBuffer(out byte* buffer, out uint capacity); }

    /// <summary>What the camera's driver allows, written down, and the same picture taken in each way it accepts. One way that fails is noted and the next goes on.</summary>
    internal sealed class Prova
    {
        private readonly Action<string> _tell;
        private readonly StringBuilder _log = new StringBuilder();
        private MediaCapture _cap;
        private StorageFolder _to;
        private string _made = string.Empty;
        private volatile bool _closed;
        private float _iso; private TimeSpan _exp;   // what the automatic one chose
        private Quadro _one;                          // the automatic one with no compression, to compare the light of the others
        private bool _full;

        public Prova(Action<string> tell) { _tell = tell; }

        private Task _now = Task.FromResult(0);        // the proof under way
        private volatile bool _broken;                 // the camera stopped answering: it has to be turned on again
        public bool Broken { get { return _broken; } }

        /// <summary>Lets go of the camera: what is under way gets a moment to end, and the camera goes back to automatic first.</summary>
        public async Task CloseAsync(CaptureElement view)
        {
            if (_closed) return;
            try { await LetGoAsync(view); }
            finally { if (System.Threading.Interlocked.Exchange(ref _mine, 0) == 1) Maquina.Uma.Release(); }
        }

        private int _mine;   // the camera is ours (Maquina.Uma)

        private async Task LetGoAsync(CaptureElement view)
        {
            _closed = true;
            MediaCapture c = _cap;
            await Task.WhenAny(_now, Task.Delay(2000));
            _cap = null;
            if (c == null) { view.Source = null; return; }
            try { await Task.WhenAny(BackToAutoAsync(c.VideoDeviceController), Task.Delay(700)); } catch (Exception) { }   // never got to start
            try { await Task.WhenAny(c.StopPreviewAsync().AsTask(), Task.Delay(1000)); } catch (Exception) { }
            view.Source = null;
            try { c.Dispose(); } catch (Exception) { }
        }

        // a camera that does not answer ends the proof instead of holding it for ever
        private async Task<T> In<T>(Task<T> work, string what)
        {
            if (await Task.WhenAny(work, Task.Delay(20000)) == work) return await work;
            var later = work.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            _broken = true;
            throw new TimeoutException("a câmara não respondeu em 20 s (" + what + ")");
        }

        private async Task In(Task work, string what) { await In(work.ContinueWith(t => { t.GetAwaiter().GetResult(); return 0; }), what); }

        private void Log(string line) { lock (_log) { _log.AppendLine(line); _tell(_log.ToString()); } }
        private static string F(double v) { return v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); }
        private static string Ms(TimeSpan t) { return F(t.TotalMilliseconds) + " ms"; }

        // ---- the camera ----

        public async Task OpenAsync(CaptureElement view)
        {
            Log("A ligar a câmara...");
            DeviceInformationCollection all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            DeviceInformation back = all.FirstOrDefault(d => d.EnclosureLocation != null && d.EnclosureLocation.Panel == Windows.Devices.Enumeration.Panel.Back) ?? all.FirstOrDefault();
            if (back == null) throw new Exception("não há nenhuma câmara");
            if (!await Maquina.Uma.WaitAsync(12000)) throw new TimeoutException("a câmara ainda está ocupada");
            _mine = 1;
            Alive();
            MediaCapture c = new MediaCapture();
            c.Failed += (s, e) => { if (!_closed) { _broken = true; Log("A câmara falhou: " + e.Message + " (0x" + e.Code.ToString("X8") + ")"); } };
            _cap = c;
            await c.InitializeAsync(new MediaCaptureInitializationSettings { VideoDeviceId = back.Id, StreamingCaptureMode = StreamingCaptureMode.Video, PhotoCaptureSource = PhotoCaptureSource.Auto });
            Alive();
            await BackToAutoAsync(c.VideoDeviceController);   // in case an earlier exit left it by hand
            try { c.VideoDeviceController.PrimaryUse = CaptureUse.Photo; } catch (Exception) { }
            foreach (DeviceInformation d in all) Log("Câmara: " + d.Name + ", " + (d.EnclosureLocation == null ? "?" : d.EnclosureLocation.Panel + ", " + d.EnclosureLocation.RotationAngleInDegreesClockwise + " graus") + (d.Id == back.Id ? " (esta)" : string.Empty));
            view.Source = c;
            await c.StartPreviewAsync();
            try { await Maquina.RodarAsync(c, 90); } catch (Exception) { }
            Alive();
            Log("Pronta. Pousa o telemóvel encostado a alguma coisa, virado para um sítio parado (sem televisão), e toca em \"tirar as fotografias\".");
        }

        private void Alive() { if (_closed) throw new OperationCanceledException(); }

        private async Task Step(string name, Func<Task> work)
        {
            Alive();
            _step = name;
            Log("\n[" + name + "]");
            await SaveLogAsync(false);   // if the camera brings the app down, this says where
            System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
            try { await work(); }
            catch (Exception ex) { if (_closed) throw; Log("FALHOU: " + ex.Message.Trim() + " (0x" + ex.HResult.ToString("X8") + ")"); }
            Log("tempo: " + F(t.Elapsed.TotalSeconds) + " s, memória " + Windows.System.MemoryManager.AppMemoryUsage / 1048576 + " MB");
            await SaveLogAsync(false);
            if (_broken) throw new Exception("a câmara deixou de responder");
        }

        private string _step = string.Empty;

        // ---- the whole proof ----

        public Task RunAsync() { Task t = AllAsync(); _now = t.ContinueWith(x => x.Exception); return t; }

        private async Task AllAsync()
        {
            lock (_log) _log.Clear();
            _iso = 0; _exp = TimeSpan.Zero; _one = null; _oneJpeg = null; _full = true; _known = false;
            _made = DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
            try { _to = await (await KnownFolders.PicturesLibrary.CreateFolderAsync("Prova da camara", CreationCollisionOption.OpenIfExists)).CreateFolderAsync(_made, CreationCollisionOption.OpenIfExists); }
            catch (Exception ex) { throw new Exception("não consigo gravar na pasta Imagens: " + ex.Message.Trim()); }
            VideoDeviceController v = _cap.VideoDeviceController;
            Log("Mi Câmara " + _made + ", memória para a app: " + Windows.System.MemoryManager.AppMemoryUsageLimit / 1048576 + " MB");
            try
            {
                await Step("o que a câmara deixa fazer", () => { Report(v); return Task.FromResult(0); });
                await Step("as últimas fotografias da app", () => { Log(Guardar.Diario); return Task.FromResult(0); });
                await Step("focar", () => FocusAsync(v));
                await Step("1 automática, JPEG do controlador", JpegAsync);
                await Step("2 a mesma sem compressão", PlainAsync);
                await Step("3 e 4, seis juntas", ManyAsync);
                await Step("5 ISO 800", () => LowIsoAsync(v, 800));
                await Step("5b ISO 400", () => LowIsoAsync(v, 400));
                await Step("5c ISO mais baixo", () => LowIsoAsync(v, 0));
                await Step("5d ISO mais baixo, com a imagem do ecrã parada", () => StillAsync(v));
                await Step("6 modos do Windows", () => AdvancedAsync(v));
            }
            catch (Exception ex) { if (!_closed) Log("\nINTERROMPIDA em [" + _step + "]: " + ex.Message.Trim()); await SaveLogAsync(true); throw; }
            await BackToAutoAsync(v);
            Log("\nAcabou. Já podes mexer no telemóvel.\nImagens > Prova da camara > " + _made);
            await SaveLogAsync(true);
        }

        private bool _noText;

        private async Task SaveLogAsync(bool last)
        {
            string t; lock (_log) t = _log.ToString();
            if (!_noText)
                try { await FileIO.WriteTextAsync(await _to.CreateFileAsync("relatorio.txt", CreationCollisionOption.ReplaceExisting), t); return; }
                catch (Exception) { _noText = true; }
            try { await FileIO.WriteTextAsync(await ApplicationData.Current.LocalFolder.CreateFileAsync("relatorio.txt", CreationCollisionOption.ReplaceExisting), t); } catch (Exception) { }
            if (last) Log("O relatório não ficou nas Imagens: tira capturas deste ecrã.");
        }

        // ---- what there is ----

        private void Say(string name, Func<string> read)
        {
            string s;
            try { s = read(); } catch (Exception ex) { s = "erro 0x" + ex.HResult.ToString("X8"); }
            Log(name + ": " + s);
        }

        private static string Many<T>(IEnumerable<T> all) { return string.Join(", ", all.Select(x => x.ToString()).Distinct()); }

        private void Report(VideoDeviceController v)
        {
            Say("fotografia", () => Sizes(v, MediaStreamType.Photo));
            Say("imagem no ecrã", () => Sizes(v, MediaStreamType.VideoPreview));
            Say("exposição", () => { var c = v.ExposureControl; return c.Supported ? Ms(c.Min) + " a " + Ms(c.Max) + ", passo " + Ms(c.Step) + ", agora " + Ms(c.Value) + (c.Auto ? " (auto)" : string.Empty) : "não"; });
            Say("ISO", () => { var c = v.IsoSpeedControl; return c.Supported ? c.Min + " a " + c.Max + ", passo " + c.Step + ", agora " + c.Value + (c.Auto ? " (auto)" : string.Empty) : "não"; });
            Say("compensação", () => { var c = v.ExposureCompensationControl; return c.Supported ? F(c.Min) + " a " + F(c.Max) + ", agora " + F(c.Value) : "não"; });
            Say("foco", () => { var c = v.FocusControl; return c.Supported ? c.Min + " a " + c.Max + "; modos " + Many(c.SupportedFocusModes) + "; distâncias " + Many(c.SupportedFocusRanges) + (c.FocusChangedSupported ? "; avisa quando foca" : string.Empty) : "não"; });
            Say("branco", () => { var c = v.WhiteBalanceControl; return c.Supported ? c.Min + " a " + c.Max + " K, agora " + c.Value + " (" + c.Preset + ")" : "não"; });
            Say("flash", () => v.FlashControl.Supported ? "sim" + (v.FlashControl.PowerSupported ? ", com força" : string.Empty) : "não");
            Say("estabilizador", () => v.OpticalImageStabilizationControl.Supported ? Many(v.OpticalImageStabilizationControl.SupportedModes) : "não");
            Say("cenas", () => Many(v.SceneModeControl.SupportedModes));
            Say("modos do Windows", () => v.AdvancedPhotoControl.Supported ? Many(v.AdvancedPhotoControl.SupportedModes) : "não");
            Say("HDR de vídeo", () => v.HdrVideoControl.Supported ? Many(v.HdrVideoControl.SupportedModes) : "não");
            Say("rajada variável", () =>
            {
                var c = v.VariablePhotoSequenceController;
                if (!c.Supported) return "não";
                var f = c.FrameCapabilities;
                return "sim, até " + F(c.MaxPhotosPerSecond) + "/s; exposição " + f.Exposure.Supported + ", ISO " + f.IsoSpeed.Supported + ", foco " + f.Focus.Supported;
            });
            Say("rajada", () => v.LowLagPhotoSequence.Supported ? "sim, até " + F(v.LowLagPhotoSequence.MaxPhotosPerSecond) + "/s, " + v.LowLagPhotoSequence.MaxPastPhotos + " de antes" : "não");
            Say("regiões", () => v.RegionsOfInterestControl.MaxRegions + " (foco " + v.RegionsOfInterestControl.AutoFocusSupported + ", exposição " + v.RegionsOfInterestControl.AutoExposureSupported + ")");
            Say("contraste e nitidez", () => Old(v.Contrast) + "; brilho " + Old(v.Brightness));
        }

        private static string Old(MediaDeviceControl c) { var k = c.Capabilities; return k.Supported ? F(k.Min) + " a " + F(k.Max) + " (normal " + F(k.Default) + ")" : "não"; }

        private static uint[] Size(IMediaEncodingProperties p)
        {
            ImageEncodingProperties i = p as ImageEncodingProperties; if (i != null) return new[] { i.Width, i.Height };
            VideoEncodingProperties k = p as VideoEncodingProperties; return k != null ? new[] { k.Width, k.Height } : new uint[] { 0, 0 };
        }

        private static string Sizes(VideoDeviceController v, MediaStreamType what)
        {
            return string.Join("; ", v.GetAvailableMediaStreamProperties(what).GroupBy(p => p.Subtype).Select(g => g.Key + " " + string.Join(" ", g.Select(p => Size(p)).OrderByDescending(s => s[0] * s[1]).Select(s => s[0] + "x" + s[1]).Distinct().Take(6))));
        }

        // ---- getting ready ----

        // the biggest picture of the kind asked for. When the camera has no such kind the report says so: the comparison is then another one
        private async Task<ImageEncodingProperties> StreamAsync(bool jpeg)
        {
            VideoDeviceController v = _cap.VideoDeviceController;
            string kind = jpeg ? "JPEG" : "NV12";
            List<IMediaEncodingProperties> all = v.GetAvailableMediaStreamProperties(MediaStreamType.Photo).OrderByDescending(p => (long)Size(p)[0] * Size(p)[1]).ToList();
            IMediaEncodingProperties big = all.FirstOrDefault(p => string.Equals(p.Subtype, kind, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault();
            ImageEncodingProperties o = jpeg ? ImageEncodingProperties.CreateJpeg() : ImageEncodingProperties.CreateUncompressed(MediaPixelFormat.Nv12);
            if (big == null) { Log("a câmara não diz que tamanhos tem"); return o; }
            await In(v.SetMediaStreamPropertiesAsync(MediaStreamType.Photo, big).AsTask(), "tamanho");
            IMediaEncodingProperties now = v.GetMediaStreamProperties(MediaStreamType.Photo);
            Log("a câmara entrega " + now.Subtype + " " + string.Join("x", Size(now)));
            if (!string.Equals(now.Subtype, kind, StringComparison.OrdinalIgnoreCase)) Log("ATENÇÃO: não tem " + kind + "; " + (jpeg ? "o JPEG é feito pelo Windows" : "a imagem sem compressão pode vir de um JPEG"));
            o.Width = Size(now)[0]; o.Height = Size(now)[1];
            return o;
        }

        private async Task<LowLagPhotoCapture> PrepareAsync(bool jpeg)
        {
            ImageEncodingProperties how = await StreamAsync(jpeg);
            try { return await In(_cap.PrepareLowLagPhotoCaptureAsync(how).AsTask(), "preparar"); }
            catch (Exception ex) when (!_broken && !_closed)
            {
                Log("não aceitou o tamanho escrito (0x" + ex.HResult.ToString("X8") + "); fica ao critério dela");
                return await In(_cap.PrepareLowLagPhotoCaptureAsync(jpeg ? ImageEncodingProperties.CreateJpeg() : ImageEncodingProperties.CreateUncompressed(MediaPixelFormat.Nv12)).AsTask(), "preparar");
            }
        }

        private async Task FocusAsync(VideoDeviceController v)
        {
            try { if (v.FlashControl.Supported) { v.FlashControl.Auto = false; v.FlashControl.Enabled = false; } } catch (Exception) { Log("não deixa desligar o flash"); }
            await Task.Delay(1500);   // the light settles
            FocusControl c = v.FocusControl;
            if (!c.Supported) { Log("sem controlo de foco"); return; }
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    if (i == 0 && c.SupportedFocusModes.Contains(FocusMode.Single))
                    {
                        FocusSettings f = new FocusSettings { Mode = FocusMode.Single };
                        if (c.SupportedFocusRanges.Contains(AutoFocusRange.FullRange)) f.AutoFocusRange = AutoFocusRange.FullRange;
                        c.Configure(f);
                    }
                }
                catch (Exception ex) { Log("não aceitou o modo de foco (0x" + ex.HResult.ToString("X8") + ")"); }
                try
                {
                    Task go = c.FocusAsync().AsTask();
                    if (await Task.WhenAny(go, Task.Delay(6000)) == go) await go; else Log("o foco não respondeu em 6 s");
                }
                catch (Exception ex) { Log("focar deu erro (0x" + ex.HResult.ToString("X8") + ")"); }
                Log("foco: " + c.FocusState + ", posição " + c.Value);
                if (c.FocusState == MediaCaptureFocusState.Focused) return;
            }
            Log("ATENÇÃO: não confirmou o foco; o pormenor das fotografias pode não valer");
        }

        // ---- the pictures ----

        private Quadro _oneJpeg;   // the brightness of the driver's own picture, read back from its file
        private bool _known;       // whether the camera's scale of brightness (0-255 or 16-235) is settled

        private async Task JpegAsync()
        {
            LowLagPhotoCapture low = await PrepareAsync(true);
            try
            {
                CapturedPhoto p = await In(low.CaptureAsync().AsTask(), "fotografar");
                using (CapturedFrame f = p.Frame) { Used(f, true); _oneJpeg = await SaveRawAsync(f, "1 automatica"); }
            }
            finally { await In(low.FinishAsync().AsTask(), "acabar"); }
        }

        private async Task PlainAsync()
        {
            Quadro q;
            LowLagPhotoCapture low = await PrepareAsync(false);
            try
            {
                CapturedPhoto p = await In(low.CaptureAsync().AsTask(), "fotografar");
                using (CapturedFrame f = p.Frame) { Used(f, _iso <= 0); q = await QuadroOf(f); }
            }
            finally { await In(low.FinishAsync().AsTask(), "acabar"); }
            Range(q);
            _one = q;
            Measure(q);
            await SaveAsync(q, "2 sem compressao");
            // the same edge that the joined one gets, to tell what comes from joining and what from sharpening
            q = await Task.Run(() => Juntar.Sharpen(_one, 0.8));
            Measure(q);
            await SaveAsync(q, "2b sem compressao e nitida");
        }

        // The camera does not say if its brightness goes from 0 to 255 or from 16 to 235: the contrast is compared with that of its own JPEG,
        // which always goes from 0 to 255; without one, what the picture itself shows decides.
        private void Range(Quadro q)
        {
            if (_known) return;
            _known = true;
            double lo, hi, a = Spread(q, out lo, out hi);
            string by = "pela imagem";
            _full = Juntar.FullRange(q);
            if (_oneJpeg != null) { double x, y, b = Spread(_oneJpeg, out x, out y); if (a > 3 && b > 3) { _full = b / a < 1.08; by = "contraste " + F(a) + ", no JPEG " + F(b) + " (" + F(x) + " a " + F(y) + ")"; } }
            Log("luz de " + F(lo) + " a " + F(hi) + "; conta como " + (_full ? "0-255" : "16-235") + ", " + by);
        }

        // how far the brightness spreads (standard deviation), and between what values nearly all of it is
        private static double Spread(Quadro q, out double lo, out double hi)
        {
            int[] n = new int[256]; int all = 0; double s = 0, s2 = 0;
            for (int i = 0; i < q.Y.Length; i += 13) { int v = q.Y[i]; n[v]++; all++; s += v; s2 += v * v; }
            int c = 0; lo = 0; hi = 255;
            for (int i = 0; i < 256; i++) { int was = c; c += n[i]; if (was <= all / 1000 && c > all / 1000) lo = i; if (was < all - all / 1000 && c >= all - all / 1000) hi = i; }
            s /= all; return Math.Sqrt(Math.Max(0, s2 / all - s * s));
        }

        private async Task ManyAsync()
        {
            List<Quadro> all = new List<Quadro>();
            LowLagPhotoCapture low = await PrepareAsync(false);
            System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                for (int i = 0; i < 6; i++)
                {
                    Alive();
                    // room for the joining as well: about 9 bytes for each point of the picture
                    ulong free = Windows.System.MemoryManager.AppMemoryUsageLimit - Math.Min(Windows.System.MemoryManager.AppMemoryUsageLimit, Windows.System.MemoryManager.AppMemoryUsage);
                    if (all.Count > 1 && free < (ulong)(all[0].W * all[0].H) * 9) { Log("só " + all.Count + ": falta memória"); break; }
                    CapturedPhoto p = await In(low.CaptureAsync().AsTask(), "fotografar");
                    using (CapturedFrame f = p.Frame) all.Add(await QuadroOf(f));
                }
            }
            finally { await In(low.FinishAsync().AsTask(), "acabar"); }
            if (all.Count == 0) return;
            Range(all[0]);
            Log(all.Count + " tiradas em " + F(t.Elapsed.TotalSeconds) + " s");
            t.Restart();
            string how = null;
            Quadro one = await Task.Run(() => Juntar.Merge(all.ToArray(), out how));
            all.Clear();
            Log("juntas em " + F(t.Elapsed.TotalSeconds) + " s; " + how);
            Measure(one);
            await SaveAsync(one, "3 juntas");
            one = await Task.Run(() => Juntar.Sharpen(one, 0.8));
            Measure(one);
            await SaveAsync(one, "4 juntas e nitida");
        }

        // a lower ISO (0: the lowest), with the time made longer to keep the same light: less noise, if the driver obeys
        private async Task LowIsoAsync(VideoDeviceController v, uint asked, string more = "")
        {
            if (!v.IsoSpeedControl.Supported || !v.ExposureControl.Supported) { Log("esta câmara não deixa escolher ISO e tempo"); return; }
            if (_iso <= 0 || _exp <= TimeSpan.Zero) { _iso = v.IsoSpeedControl.Value; _exp = v.ExposureControl.Value; Log("o controlador não disse o que usou; conto com ISO " + _iso + " e " + Ms(_exp)); }
            uint iso = Math.Max(asked, v.IsoSpeedControl.Min);
            if (_iso <= 0 || _exp <= TimeSpan.Zero || iso == 0) { Log("sem valores de partida"); return; }
            if (iso >= _iso) { Log("a automática já usou menos (ISO " + F(_iso) + ")"); return; }
            double want = _exp.TotalMilliseconds * _iso / iso, t = Math.Max(v.ExposureControl.Min.TotalMilliseconds, Math.Min(Math.Min(v.ExposureControl.Max.TotalMilliseconds, 1000), want));
            try
            {
                await v.IsoSpeedControl.SetValueAsync(iso);
                await v.ExposureControl.SetAutoAsync(false);
                await v.ExposureControl.SetValueAsync(TimeSpan.FromMilliseconds(t));
                Log("pedido: ISO " + iso + ", " + F(t) + " ms" + (t < want * 0.9 ? " (o certo era " + F(want) + ")" : string.Empty));
                LowLagPhotoCapture low = await PrepareAsync(false);
                await Task.Delay((int)Math.Max(1200, 4 * t + 500));   // the pictures already on their way still have the old values
                Log("ficou ISO " + v.IsoSpeedControl.Value + ", " + Ms(v.ExposureControl.Value));
                try
                {
                    CapturedPhoto p = await In(low.CaptureAsync().AsTask(), "fotografar");
                    using (CapturedFrame f = p.Frame)
                    {
                        float hadIso = _iso; TimeSpan hadExp = _exp; _iso = 0;
                        Used(f, true);
                        if (_iso > 0 && (Math.Abs(_iso - iso) > iso * 0.2 || Math.Abs(_exp.TotalMilliseconds - t) > t * 0.2)) Log("ATENÇÃO: o controlador não obedeceu");
                        _iso = hadIso; _exp = hadExp;
                        Quadro q = await QuadroOf(f);
                        Range(q);
                        Measure(q);
                        if (_one != null) Log("luz média " + F(Mean(q)) + ", na automática " + F(Mean(_one)));
                        await SaveAsync(q, "5 iso " + iso + more);
                    }
                }
                finally { await In(low.FinishAsync().AsTask(), "acabar"); }
            }
            finally { await BackToAutoAsync(v); }
        }

        // does the picture on the screen, thirty a second, hold the long time back? The same again with it stopped
        private async Task StillAsync(VideoDeviceController v)
        {
            await In(_cap.StopPreviewAsync().AsTask(), "parar a imagem");
            try { await LowIsoAsync(v, 0, " parada"); }
            finally { await In(_cap.StartPreviewAsync().AsTask(), "ligar a imagem"); }
        }

        private static async Task BackToAutoAsync(VideoDeviceController v)
        {
            try { if (v.IsoSpeedControl.Supported) await v.IsoSpeedControl.SetAutoAsync(); } catch (Exception) { }
            try { if (v.ExposureControl.Supported) await v.ExposureControl.SetAutoAsync(true); } catch (Exception) { }
        }

        // this one refuses a size written in the request (0xC00D36B4): it uses the one the camera is set to
        private static ImageEncodingProperties JpegOf(ImageEncodingProperties sized) { return ImageEncodingProperties.CreateJpeg(); }

        private async Task AdvancedAsync(VideoDeviceController v)
        {
            if (!v.AdvancedPhotoControl.Supported) { Log("não há"); return; }
            await Task.Delay(3000);   // back to automatic, after what may have been a long exposure
            foreach (AdvancedPhotoMode mode in v.AdvancedPhotoControl.SupportedModes)
            {
                if (mode != AdvancedPhotoMode.Hdr && mode != AdvancedPhotoMode.LowLight) continue;
                Alive();
                AdvancedPhotoCapture adv = null;
                try
                {
                    v.AdvancedPhotoControl.Configure(new AdvancedPhotoCaptureSettings { Mode = mode });
                    adv = await In(_cap.PrepareAdvancedPhotoCaptureAsync(JpegOf(await StreamAsync(true))).AsTask(), "preparar");
                    AdvancedCapturedPhoto p = await In(adv.CaptureAsync().AsTask(), "fotografar");
                    using (CapturedFrame f = p.Frame) { Log(mode + ":"); Used(f, false); await SaveRawAsync(f, "6 " + mode); }
                }
                catch (Exception ex) { if (_closed || _broken) throw; Log(mode + " falhou: " + ex.Message.Trim() + " (0x" + ex.HResult.ToString("X8") + ")"); }
                if (adv != null) try { await In(adv.FinishAsync().AsTask(), "acabar"); } catch (Exception) { }
            }
        }

        // ---- a picture in, a picture out ----

        // what the camera itself says it used for this one
        private void Used(CapturedFrame f, bool keep)
        {
            Log("tamanho " + f.Width + "x" + f.Height);
            try
            {
                CapturedFrameControlValues c = f.ControlValues;
                if (c == null) { Log("não diz o que usou"); return; }
                Log("usou: ISO " + (c.IsoSpeed.HasValue ? c.IsoSpeed.Value.ToString() : "?") + ", " + (c.Exposure.HasValue ? Ms(c.Exposure.Value) : "?") + ", foco " + (c.Focus.HasValue ? c.Focus.Value.ToString() : "?") + ", ganho " + (c.IsoAnalogGain.HasValue ? F(c.IsoAnalogGain.Value) : "?") + " x " + (c.IsoDigitalGain.HasValue ? F(c.IsoDigitalGain.Value) : "?") + ", flash " + (c.Flashed.HasValue ? c.Flashed.Value.ToString() : "?"));
                if (keep && c.IsoSpeed.HasValue && c.Exposure.HasValue) { _iso = c.IsoSpeed.Value; _exp = c.Exposure.Value; }
            }
            catch (Exception ex) { Log("não diz o que usou (0x" + ex.HResult.ToString("X8") + ")"); }
        }

        // always in steps of 0 to 255, so that every picture is judged on one scale
        private void Measure(Quadro q, bool screen = false) { double k = _full || screen ? 1 : 255.0 / 219; Log("ruído " + F(Juntar.Noise(q) * k) + ", pormenor " + F(Juntar.Sharpness(q) * k * k)); }

        private static double Mean(Quadro q) { long s = 0; int n = 0; for (int i = 0; i < q.Y.Length; i += 17) { s += q.Y[i]; n++; } return (double)s / n; }

        internal static async Task<Quadro> QuadroOf(CapturedFrame f)
        {
            SoftwareBitmap b = f.SoftwareBitmap;
            if (b == null) throw new Exception("o controlador entregou " + f.ContentType + " em vez da imagem sem compressão");
            return await Task.Run(() =>
            {
                SoftwareBitmap n = b.BitmapPixelFormat == BitmapPixelFormat.Nv12 ? b : SoftwareBitmap.Convert(b, BitmapPixelFormat.Nv12);
                try { return Copy(n); } finally { if (n != b) n.Dispose(); b.Dispose(); }
            });
        }

        internal static unsafe Quadro Copy(SoftwareBitmap b, Quadro into = null)
        {
            Quadro q = into ?? new Quadro(b.PixelWidth & ~1, b.PixelHeight & ~1);
            if (q.W > b.PixelWidth || q.H > b.PixelHeight) throw new Exception("a imagem veio mais pequena do que o pedido");
            using (BitmapBuffer buf = b.LockBuffer(BitmapBufferAccessMode.Read))
            using (Windows.Foundation.IMemoryBufferReference r = buf.CreateReference())
            {
                byte* p; uint n;
                ((IMemoryBufferByteAccess)r).GetBuffer(out p, out n);
                BitmapPlaneDescription y = buf.GetPlaneDescription(0), uv = buf.GetPlaneDescription(1);
                if (y.StartIndex + (long)y.Stride * (q.H - 1) + q.W > n || uv.StartIndex + (long)uv.Stride * (q.H / 2 - 1) + q.W > n) throw new Exception("a imagem veio mais curta do que diz");
                for (int i = 0; i < q.H; i++) Marshal.Copy((IntPtr)(p + y.StartIndex + (long)y.Stride * i), q.Y, i * q.W, q.W);
                for (int i = 0; i < q.H / 2; i++) Marshal.Copy((IntPtr)(p + uv.StartIndex + (long)uv.Stride * i), q.UV, i * q.W, q.W);
            }
            return q;
        }

        // exactly what the driver gave, byte for byte
        private async Task<Quadro> SaveRawAsync(CapturedFrame f, string name)
        {
            StorageFile file = await _to.CreateFileAsync(name + ".jpg", CreationCollisionOption.ReplaceExisting);
            using (IRandomAccessStream o = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                f.Seek(0);
                await RandomAccessStream.CopyAsync(f, o);
                Log("ficheiro: " + o.Size / 1024 + " KB (" + f.ContentType + ")");
                o.Seek(0);
                BitmapDecoder d = await BitmapDecoder.CreateAsync(o);
                byte[] px = (await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
                await ExifAsync(d);
                Quadro q = await Task.Run(() =>
                {
                    Quadro l = new Quadro((int)d.PixelWidth, (int)d.PixelHeight);
                    for (int i = 0, a = 0; i < l.Y.Length; i++, a += 4) l.Y[i] = (byte)((px[a] * 7471 + px[a + 1] * 38470 + px[a + 2] * 19595 + 32768) >> 16);
                    return l;
                });
                Measure(q, true);
                return q;
            }
        }

        // this camera only tells what it used inside the file it makes (ControlValues answers 0x80004002)
        private async Task ExifAsync(BitmapDecoder d)
        {
            try
            {
                BitmapPropertySet set = await d.BitmapProperties.GetPropertiesAsync(new[] { "System.Photo.ExposureTime", "System.Photo.ISOSpeed" });
                double t = set.ContainsKey("System.Photo.ExposureTime") ? Convert.ToDouble(set["System.Photo.ExposureTime"].Value) * 1000 : 0;
                double iso = set.ContainsKey("System.Photo.ISOSpeed") ? Convert.ToDouble(set["System.Photo.ISOSpeed"].Value) : 0;
                Log("no ficheiro: ISO " + F(iso) + ", " + F(t) + " ms");
                if (_iso <= 0 && iso > 0 && t > 0) { _iso = (float)iso; _exp = TimeSpan.FromMilliseconds(t); }
            }
            catch (Exception ex) { Log("o ficheiro não diz o que usou (0x" + ex.HResult.ToString("X8") + ")"); }
        }

        private async Task SaveAsync(Quadro q, string name)
        {
            byte[] px = await Task.Run(() => Juntar.ToBgra(q, _full));
            StorageFile file = await _to.CreateFileAsync(name + ".jpg", CreationCollisionOption.ReplaceExisting);
            using (IRandomAccessStream o = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                BitmapPropertySet set = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(0.95f, Windows.Foundation.PropertyType.Single) } };
                BitmapEncoder e = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, o, set);
                e.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)q.W, (uint)q.H, 96, 96, px);
                await e.FlushAsync();
                Log("ficheiro: " + o.Size / 1024 + " KB (nosso, " + (_full ? "0-255" : "16-235") + ")");
            }
        }
    }
}

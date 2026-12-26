using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Panel = Windows.UI.Xaml.Controls.Panel;

namespace Rocka
{
    /// <summary>
    /// The torch, by whichever way the phone gives it to apps: the lamp when there is one, the light of the camera when not
    /// (the Mi 4 has no lamp for apps, though the action center lights it). The second needs the "webcam" capability, and the camera is held
    /// while it is lit. Some phones light it only while a video is being taken (Microsoft says so), so a tiny one goes to memory and is thrown away:
    /// nothing is seen, kept or sent. It goes out by itself after ten minutes.
    /// </summary>
    internal sealed class Lanterna
    {
        internal enum Fim { Acesa, Apagada, SemLuz, SemLicenca, Falhou }

        internal bool Acesa { get; private set; }
        /// <summary>For the app's own log: which way, and error names.</summary>
        internal Action<string> Nota = s => { };
        /// <summary>It went out by itself: another app took the camera, for one.</summary>
        internal Action Apagou = () => { };

        private Lamp _lamp; private MediaCapture _cap; private CaptureElement _view; private Panel _in; private Windows.Storage.Streams.InMemoryRandomAccessStream _film; private bool _busy, _light, _plain; private int _turn; private Task _closing = Task.CompletedTask, _opening = Task.CompletedTask;

        /// <summary>Lights it or puts it out. "into" is any panel on screen: some phones light it only while the camera shows a picture, which stays one pixel there.</summary>
        internal async Task<Fim> MudarAsync(Panel into)
        {
            if (Acesa) { Apagar(); return Fim.Apagada; }
            if (_busy) { Apagar(); return Fim.Apagada; }   // touched again while it was lighting: given up, also when the camera never answers
            _busy = true; int turn = ++_turn;
            try
            {
                Lamp l = await LampAsync();
                if (l != null) { if (turn != _turn) { l.Dispose(); return Fim.Apagada; } 
                    try { l.IsEnabled = true; _lamp = l; Acesa = true; Nota("lanterna: candeeiro"); return Fim.Acesa; } catch (Exception x) { Nota("lanterna: candeeiro, " + x.GetType().Name); try { l.Dispose(); } catch (Exception) { } }
                }
                await Task.WhenAny(Fechada, Task.Delay(3000)); if (turn != _turn) return Fim.Apagada;   // the camera of the time before is let go first
                Task<Fim> t = CameraAsync(into, turn); _opening = t; return await t;
            }
            catch (UnauthorizedAccessException) { if (turn == _turn) Apagar(); Nota("lanterna: sem licenca"); return Fim.SemLicenca; }
            catch (Exception x) { if (turn != _turn) return Fim.Apagada; Apagar(); Nota("lanterna: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); return Fim.Falhou; }
            finally { if (turn == _turn) _busy = false; }
        }

        private static async Task<Lamp> LampAsync()
        {
            Lamp l = await Lamp.GetDefaultAsync(); if (l != null) return l;
            foreach (DeviceInformation d in await DeviceInformation.FindAllAsync(Lamp.GetDeviceSelector())) try { l = await Lamp.FromIdAsync(d.Id); if (l != null) return l; } catch (Exception) { }
            return null;
        }

        private async Task<Fim> CameraAsync(Panel into, int turn, bool film = true)
        {
            var all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture); if (turn != _turn) return Fim.Apagada;
            DeviceInformation use = all.FirstOrDefault(d => d.EnclosureLocation != null && d.EnclosureLocation.Panel == Windows.Devices.Enumeration.Panel.Back) ?? all.FirstOrDefault();
            if (use == null) { Nota("lanterna: sem candeeiro nem camara"); return Fim.SemLuz; }
            MediaCapture c = new MediaCapture();
            try { await c.InitializeAsync(new MediaCaptureInitializationSettings { VideoDeviceId = use.Id, StreamingCaptureMode = StreamingCaptureMode.Video }); }
            catch (Exception) { c.Dispose(); throw; }
            if (turn != _turn) { c.Dispose(); return Fim.Apagada; }
            _cap = c;
            bool filming = false, broke = false;
            c.Failed += (s, e) =>
            {
                Nota("lanterna: a camara parou 0x" + e.Code.ToString("X8"));
                // the video that goes nowhere is only a help: when it is what failed, the light is tried again without it
                if (filming) _plain = true;
                if (filming) { broke = true; return; }
                var go = into.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { if (_cap != c) return; Apagar(); Apagou(); });
            };
            try { c.VideoDeviceController.PrimaryUse = Windows.Media.Devices.CaptureUse.Video; } catch (Exception x) { Nota("lanterna: uso, " + What(x)); }
            var torch = c.VideoDeviceController.TorchControl; var flash = c.VideoDeviceController.FlashControl; bool can = torch.Supported, help = false; try { help = flash.Supported && flash.AssistantLightSupported; } catch (Exception x) { Nota("lanterna: auxiliar, " + What(x)); }
            Nota("lanterna: camaras " + all.Count + (use.EnclosureLocation == null ? ", sem lugar" : ", de tras") + ", luz " + can + ", auxiliar " + help);
            if (!can && !help) { Apagar(); return Fim.SemLuz; }
            // the smallest picture is enough: nobody sees it
            try
            {
                var small = c.VideoDeviceController.GetAvailableMediaStreamProperties(MediaStreamType.VideoPreview).OfType<VideoEncodingProperties>().Where(p => p.Width >= 320).OrderBy(p => p.Width * p.Height).FirstOrDefault();
                if (small != null) await c.VideoDeviceController.SetMediaStreamPropertiesAsync(MediaStreamType.VideoPreview, small);
            }
            catch (Exception x) { Nota("lanterna: imagem, " + What(x)); }
            if (turn != _turn) return Fim.Apagada;
            _in = into; _view = new CaptureElement { Width = 1, Height = 1, Opacity = .01, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Source = c }; into.Children.Add(_view);
            await c.StartPreviewAsync(); if (turn != _turn) return Fim.Apagada;
            bool lit = false;
            if (can)
            {
                // the order Microsoft gives: the picture, the light, the video; and the light again, for the phones that forget it when the video starts
                if (torch.PowerSupported) try { torch.PowerPercent = 100; } catch (Exception x) { Nota("lanterna: forca, " + What(x)); }
                lit = On(torch); Nota("lanterna: com a imagem, " + lit);
                if (film && !_plain)
                {
                    var tape = new Windows.Storage.Streams.InMemoryRandomAccessStream(); filming = true;
                    try
                    {
                        MediaEncodingProfile p = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Qvga); p.Audio = null; p.Video.Bitrate = 100000;
                        await c.StartRecordToStreamAsync(p, tape);
                        if (turn != _turn) { try { await Task.WhenAny(c.StopRecordAsync().AsTask(), Task.Delay(1000)); } catch (Exception) { } tape.Dispose(); return Fim.Apagada; }
                        _film = tape; await Task.Delay(300); if (turn != _turn) return Fim.Apagada;
                    }
                    catch (Exception x) { broke = true; if (_film == null) tape.Dispose(); Nota("lanterna: filmar, " + What(x)); }
                    filming = false; if (turn != _turn) return Fim.Apagada;
                    if (broke) { Apagar(); int next = ++_turn; _busy = true; await Task.WhenAny(_closing, Task.Delay(3000)); if (next != _turn) return Fim.Apagada; try { return await CameraAsync(into, next, false); } catch (Exception x) { Nota("lanterna: outra vez, " + What(x)); if (next == _turn) Apagar(); return Fim.Falhou; } finally { if (next == _turn) _busy = false; } }
                    try { torch.Enabled = false; } catch (Exception) { }
                    lit = On(torch); Nota("lanterna: a filmar, " + lit);
                }
            }
            if (!lit && help) try { flash.AssistantLightEnabled = true; _light = true; lit = true; Nota("lanterna: luz auxiliar"); } catch (Exception x) { Nota("lanterna: auxiliar, " + What(x)); }
            if (!lit) { Apagar(); return Fim.Falhou; }
            Acesa = true; Ten(turn, into); return Fim.Acesa;
        }

        private static string What(Exception x) { return x.GetType().Name + " 0x" + x.HResult.ToString("X8"); }
        private bool On(Windows.Media.Devices.TorchControl t) { try { t.Enabled = true; return t.Enabled; } catch (Exception x) { Nota("lanterna: ligar, " + What(x)); return false; } }

        private async void Ten(int turn, Panel into)
        {
            await Task.Delay(TimeSpan.FromMinutes(10));
            if (turn == _turn && Acesa) { Nota("lanterna: dez minutos"); Apagar(); Apagou(); }
        }

        /// <summary>Out, and the camera let go. Also while it is still being lit.</summary>
        internal void Apagar() { Task before = _closing; Task now = CloseAsync(); _closing = before.IsCompleted ? now : Task.WhenAll(before, now); }
        /// <summary>Done when the camera is let go: a suspended app waits for it.</summary>
        internal Task Fechada { get { return Task.WhenAll(_closing, Quieta(_opening)); } }
        private static async Task Quieta(Task t) { try { await t; } catch (Exception) { } }

        private async Task CloseAsync()
        {
            _turn++; _busy = false; Acesa = false; Lamp l = _lamp; _lamp = null; MediaCapture c = _cap; _cap = null; CaptureElement v = _view; _view = null; Panel p = _in; _in = null; var film = _film; _film = null; bool light = _light; _light = false;
            if (l != null) { try { l.IsEnabled = false; } catch (Exception) { } try { l.Dispose(); } catch (Exception) { } }
            if (c == null) return;
            try { c.VideoDeviceController.TorchControl.Enabled = false; } catch (Exception) { }
            if (light) try { c.VideoDeviceController.FlashControl.AssistantLightEnabled = false; } catch (Exception) { }
            if (film != null) { try { await Task.WhenAny(c.StopRecordAsync().AsTask(), Task.Delay(1000)); } catch (Exception) { } }
            try { await Task.WhenAny(c.StopPreviewAsync().AsTask(), Task.Delay(1000)); } catch (Exception) { }
            try { if (v != null) { v.Source = null; p.Children.Remove(v); } } catch (Exception) { }
            try { c.Dispose(); } catch (Exception) { }
            if (film != null) try { film.Dispose(); } catch (Exception) { }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Devices.Sensors;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Rocka;

namespace Camara
{
    /// <summary>The camera: touch to focus, one shutter, three ways of taking. The page only asks; Maquina takes and Guardar writes.</summary>
    public sealed partial class MainPage : Page, ISai
    {
        private Maquina _cam;
        private Modo _modo;
        private bool _front, _here, _syncing, _again, _taking, _light;
        private int _ccw;
        private SimpleOrientationSensor _sensor;
        private readonly Windows.System.Display.DisplayRequest _awake = new Windows.System.Display.DisplayRequest();
        private bool _held;
        private readonly DispatcherTimer _tip = new DispatcherTimer(), _mark = new DispatcherTimer();
        private readonly bool _button = Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.Phone.UI.Input.HardwareButtons");

        private static IDictionary<string, object> Set { get { return ApplicationData.Current.LocalSettings.Values; } }
        private static int Kept(string key, int other) { object o; return Set.TryGetValue(key, out o) && o is int ? (int)o : other; }

        public MainPage()
        {
            this.InitializeComponent();
            WayNormal.Content = Lingua.T("normal", "normal");
            WayNight.Content = Lingua.T("noite", "night");
            LiveText.Text = Lingua.T("viva", "living");
            GridText.Text = Lingua.T("linhas de ajuda", "guide lines");
            TestItem.Content = Lingua.T("medir a câmara", "measure the camera");
            ThanksItem.Content = Obrigado.Titulo;
            AutomationProperties.SetName(Shutter, Lingua.T("tirar a fotografia", "take the picture"));
            AutomationProperties.SetName(TurnButton, Lingua.T("trocar de câmara", "switch camera"));
            AutomationProperties.SetName(LastButton, Lingua.T("ver as fotografias", "see the pictures"));
            AutomationProperties.SetName(MoreButton, Lingua.T("mais", "more"));
            AutomationProperties.SetName(LightSlider, Lingua.T("mais claro ou mais escuro", "lighter or darker"));
            Lines();
            _modo = (Modo)Math.Max(0, Math.Min(2, Kept("modo", 0)));
            _tip.Interval = TimeSpan.FromSeconds(3); _tip.Tick += (s, e) => { _tip.Stop(); Tip.Visibility = Visibility.Collapsed; };
            _mark.Interval = TimeSpan.FromSeconds(4); _mark.Tick += (s, e) => { _mark.Stop(); Mark.Visibility = LightBox.Visibility = Visibility.Collapsed; };
            Stage.SizeChanged += (s, e) => Fit();
            Show();
        }

        // ---- the camera follows the page: on while it is seen, off when not ----

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Guardar.Feito += Saved;
            SystemNavigationManager.GetForCurrentView().BackRequested += Back;
            if (_button) Buttons(true);
            Return();
            var go = LastAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            Guardar.Feito -= Saved;
            SystemNavigationManager.GetForCurrentView().BackRequested -= Back;
            Menu.Visibility = Visibility.Collapsed;
            if (_button) Buttons(false);
            Lie(false);
            try { ApplicationView.GetForCurrentView().ExitFullScreenMode(); } catch (Exception) { }
            var go = LeaveAsync();
        }

        // in a method of its own: the type is not on every device
        private void Buttons(bool on)
        {
            try
            {
                if (on) { Windows.Phone.UI.Input.HardwareButtons.CameraPressed += Pressed; Windows.Phone.UI.Input.HardwareButtons.CameraHalfPressed += Half; }
                else { Windows.Phone.UI.Input.HardwareButtons.CameraPressed -= Pressed; Windows.Phone.UI.Input.HardwareButtons.CameraHalfPressed -= Half; }
            }
            catch (Exception) { }
        }
        private void Pressed(object s, Windows.Phone.UI.Input.CameraEventArgs e) { var go = Dispatcher.RunAsync(CoreDispatcherPriority.High, () => Shoot()); }
        private void Half(object s, Windows.Phone.UI.Input.CameraEventArgs e) { var go = Dispatcher.RunAsync(CoreDispatcherPriority.High, () => Focus(new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2))); }

        /// <summary>The app is on screen again.</summary>
        public void Return()
        {
            if (Frame != null && Frame.Content != null && Frame.Content != this) return;
            _here = true;
            if (!_thanks && Kept("aberta", 0) == 1) Lie(true);   // the first time it stands: the system asks whether the camera may be used
            if (!Maquina.Demo) try { ApplicationView.GetForCurrentView().TryEnterFullScreenMode(); } catch (Exception) { }
            if (_sensor == null) try { _sensor = SimpleOrientationSensor.GetDefault(); } catch (Exception) { }
            if (_sensor != null) { _sensor.OrientationChanged -= Tilted; _sensor.OrientationChanged += Tilted; try { Tilt(_sensor.GetCurrentOrientation()); } catch (Exception) { } }
            var go = SyncAsync();
        }

        /// <summary>The app, or this page, leaves the screen.</summary>
        public Task LeaveAsync()
        {
            _here = false;
            if (_sensor != null) _sensor.OrientationChanged -= Tilted;
            return SyncAsync();
        }

        private Task _sync = Task.FromResult(0);
        private readonly List<Maquina> _olds = new List<Maquina>();

        // no longer wanted: SyncAsync closes it, before anything is opened
        private void Drop() { if (_cam == null) return; _cam.Desistir(); _olds.Add(_cam); _cam = null; }

        // one change at a time, and always towards what is wanted last; who asks meanwhile waits for the same end
        private Task SyncAsync()
        {
            if (!_here) Drop();
            if (_syncing) { _again = true; return _sync; }
            return _sync = RunAsync();
        }

        private async Task RunAsync()
        {
            _syncing = true;
            try
            {
                do
                {
                    _again = false;
                    if (!_here) Drop();
                    while (_olds.Count > 0) { Maquina c = _olds[0]; _olds.RemoveAt(0); await c.CloseAsync(); }
                    if (_cam == null) Awake(false);
                    if (_here && _cam == null) await OpenAsync();
                }
                while (_again || _olds.Count > 0 || (!_here && _cam != null));
            }
            finally { _syncing = false; Show(); }
        }

        private async Task OpenAsync()
        {
            Trouble.Visibility = Visibility.Collapsed;
            Maquina c = new Maquina { Viva = Kept("viva", 1) == 1, Flash = Kept("flash", 0) };
            c.Falhou += () => { var go = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () => { if (_cam != c) return; Drop(); if (_here) Say(Lingua.T("A câmara parou. A ligar outra vez.", "The camera stopped. Turning it on again.")); await SyncAsync(); }); };
            _cam = c;
            try
            {
                Fit();   // the mirror of the front one is there before its picture
                await c.OpenAsync(View, _front, _modo);
                if (_here && !_thanks && Kept("aberta", 0) == 0) { Set["aberta"] = 1; Lie(true); }
                if (c.Frente != _front) _front = c.Frente;
                _modo = c.Agora;
                Fit();
                _light = false;
                if (c.TemLuz) { LightSlider.Minimum = c.LuzMin; LightSlider.Maximum = c.LuzMax; LightSlider.StepFrequency = c.LuzPasso > 0 ? c.LuzPasso : 0.5; LightSlider.Value = 0; }
                _light = true;
                Awake(true);
#if DEBUG
                if (Maquina.Demo) await PretendAsync();
#endif
            }
            catch (Exception ex)
            {
                if (_cam == c) _cam = null;
                await c.CloseAsync();
                _olds.Remove(c);
                if (!_here || ex is OperationCanceledException) return;
                bool shut = ex is UnauthorizedAccessException;
                TroubleText.Text = shut ? Lingua.T("A câmara está fechada a esta app. Abre as definições de privacidade, liga \"Mi Câmara\" e volta aqui.", "The camera is closed to this app. Open the privacy settings, turn on \"Mi Câmara\" and come back.")
                    : Lingua.T("Não consegui ligar a câmara. Outra app pode estar a usá-la.", "I could not turn the camera on. Another app may be using it.") + "\n\n" + ex.Message.Trim() + " (0x" + ex.HResult.ToString("X8") + ")";
                TroubleButton.Content = shut ? Lingua.T("abrir as definições", "open the settings") : Lingua.T("tentar outra vez", "try again");
                TroubleButton.Tag = shut;
                Trouble.Visibility = Visibility.Visible;
            }
        }

        private async void Trouble_Click(object sender, RoutedEventArgs e)
        {
            if (TroubleButton.Tag is bool && (bool)TroubleButton.Tag) { try { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-webcam")); } catch (Exception) { } return; }
            await SyncAsync();
        }

        private void Awake(bool on)
        {
            if (on == _held) return;
            try { if (on) _awake.RequestActive(); else _awake.RequestRelease(); _held = on; } catch (Exception) { }
        }

        // ---- what the screen says ----

        private void Show()
        {
            bool on = _cam != null && _cam.Pronta && !_syncing;
            Shutter.IsEnabled = on && !_taking;
            ShutterDot.Opacity = on ? 1 : 0.4;
            Taking.IsActive = _taking && _modo != Modo.Normal;
            Saving.IsActive = Guardar.Pending > 0;
            FlashButton.Visibility = FlashText.Visibility = _cam == null || _cam.TemFlash ? Visibility.Visible : Visibility.Collapsed;
            TurnButton.Visibility = _cam == null || _cam.TemOutra ? Visibility.Visible : Visibility.Collapsed;
            WayHdr.Visibility = _cam == null || _cam.TemHdr ? Visibility.Visible : Visibility.Collapsed;
            int flash = Kept("flash", 0); bool live = Kept("viva", 1) == 1;
            FlashText.Text = flash == 0 ? Lingua.T("desligado", "off") : flash == 1 ? "auto" : Lingua.T("ligado", "on");
            FlashButton.Opacity = flash == 0 ? 0.7 : 1;
            AutomationProperties.SetName(FlashButton, "flash: " + FlashText.Text);
            LiveDot.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            LiveButton.Opacity = live ? 1 : 0.55;
            AutomationProperties.SetName(LiveButton, Lingua.T("fotografias vivas: ", "living pictures: ") + (live ? Lingua.T("ligadas", "on") : Lingua.T("desligadas", "off")));
            foreach (Button b in new[] { WayNormal, WayHdr, WayNight })
            {
                bool me = (string)b.Tag == ((int)_modo).ToString();
                b.Foreground = new SolidColorBrush(me ? Colors.White : Color.FromArgb(0xB3, 255, 255, 255));
                b.FontWeight = me ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal;
                b.BorderBrush = new SolidColorBrush(Colors.White);
                b.BorderThickness = new Thickness(0, 0, 0, me ? 2 : 0);
                AutomationProperties.SetName(b, (string)b.Content + (me ? Lingua.T(", escolhido", ", chosen") : string.Empty));
            }
        }

        private void Say(string text)
        {
            TipText.Text = text;
            Tip.Visibility = Visibility.Visible;
            _tip.Stop(); _tip.Start();
        }

        private void Tilted(SimpleOrientationSensor s, SimpleOrientationSensorOrientationChangedEventArgs e) { var go = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => Tilt(e.Orientation)); }

        // lying on a table it keeps the last one
        private void Tilt(SimpleOrientation o)
        {
            if (o == SimpleOrientation.Faceup || o == SimpleOrientation.Facedown) return;
            _ccw = o == SimpleOrientation.Rotated90DegreesCounterclockwise ? 90 : o == SimpleOrientation.Rotated180DegreesCounterclockwise ? 180 : o == SimpleOrientation.Rotated270DegreesCounterclockwise ? 270 : 0;
            foreach (Button b in new[] { FlashButton, TurnButton }) ((RotateTransform)b.RenderTransform).Angle = _ccw;
        }

        // ---- the shutter ----

        private void Shutter_Click(object sender, RoutedEventArgs e) { Shoot(); }

        private async void Shoot()
        {
            Maquina c = _cam;
            if (c == null || !c.Pronta || _syncing || _taking) return;
            if (Guardar.Pending >= 3) { Say(Lingua.T("A gravar as últimas. Só um momento.", "Saving the last ones. One moment.")); return; }
            _taking = true;
            Show();
            Modo m = _modo;
            if (m != Modo.Normal) Say(m == Modo.Hdr ? Lingua.T("Não mexas o telemóvel.", "Hold the phone still.") : Lingua.T("Não mexas o telemóvel: estou a tirar seis.", "Hold the phone still: I am taking six."));
            if (m == Modo.Normal) Blink();
            try
            {
                Disparo d = await c.DispararAsync(_ccw, () => { var go = Dispatcher.RunAsync(CoreDispatcherPriority.High, () => { if (m != Modo.Normal) { Blink(); Tip.Visibility = Visibility.Collapsed; } }); });
                await SmallAsync(d);
                Guardar.Add(d);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Say(Lingua.T("Esta não saiu. Tenta outra vez.", "That one failed. Try again.") + "\n" + ex.Message.Trim() + " (0x" + ex.HResult.ToString("X8") + ")"); }
            finally { _taking = false; Show(); }
        }

        private void Blink()
        {
            DoubleAnimation a = new DoubleAnimation { From = 0.85, To = 0, Duration = TimeSpan.FromMilliseconds(180) };
            Storyboard.SetTarget(a, Shade); Storyboard.SetTargetProperty(a, "Opacity");
            Storyboard s = new Storyboard(); s.Children.Add(a); s.Begin();
        }

        // what was just taken, small, at once: the file takes a little longer
        private async Task SmallAsync(Disparo d)
        {
            if (d.Quadros.Count == 0) return;
            try
            {
                Quadro big = d.Quadros[0];
                Quadro q = await Task.Run(() => Viva.Turn(Viva.Shrink(big, 192, 144), d.Cw));
                WriteableBitmap b = new WriteableBitmap(q.W, q.H);
                Juntar.ToBgra(q, true).CopyTo(b.PixelBuffer);
                LastImage.Source = b;
            }
            catch (Exception) { }
        }

        private async void Saved(StorageFile f, Exception why)
        {
            Show();
            if (why != null) { Say((((uint)why.HResult) & 0xFFFF) == 0x70 ? Lingua.T("O telemóvel está cheio: a fotografia não ficou guardada.", "The phone is full: the picture was not saved.") : Lingua.T("A fotografia não ficou guardada: ", "The picture was not saved: ") + why.Message.Trim()); return; }
            if (Guardar.Pending == 0) await SmallOfAsync(f);
        }

        private async Task LastAsync()
        {
            try
            {
                List<StorageFile> all = await VerPage.FilesAsync(1);
                if (all.Count == 0) LastImage.Source = null; else await SmallOfAsync(all[0]);
            }
            catch (Exception) { }
        }

        private async Task SmallOfAsync(StorageFile f)
        {
            try
            {
                using (StorageItemThumbnail t = await f.GetThumbnailAsync(ThumbnailMode.SingleItem, 160))
                {
                    if (t == null || t.Type != ThumbnailType.Image) return;
                    BitmapImage b = new BitmapImage();
                    await b.SetSourceAsync(t);
                    LastImage.Source = b;
                }
            }
            catch (Exception) { }
        }

        // ---- focus, light, nearer ----

        // where the picture is inside the space it has (the space may have another shape)
        private Rect Seen()
        {
            double w = Stage.ActualWidth, h = Stage.ActualHeight, k = Math.Min(w / 3, h / 4);
            return new Rect((w - 3 * k) / 2, (h - 4 * k) / 2, 3 * k, 4 * k);
        }

        // the sensor lies on its side: with the page lying too, nothing has to turn the picture (what the phone's driver did badly, leaving it
        // small). The other pages stand. A PC does not turn its window.
        private static void Lie(bool on) { try { DisplayInformation.AutoRotationPreferences = on ? DisplayOrientations.Landscape : DisplayOrientations.Portrait; } catch (Exception) { } }

        // a wide window on a PC is not a phone lying down
        private static readonly bool Turns = Maquina.Demo || DisplayInformation.GetForCurrentView().NativeOrientation == DisplayOrientations.Portrait;
        private bool Lying { get { return Room.ActualWidth > Room.ActualHeight && Turns; } }

        private void Room_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double w = e.NewSize.Width, h = e.NewSize.Height;
            bool lying = Lying;
            Ui.Width = lying ? h : w; Ui.Height = lying ? w : h;
            UiTurn.Rotation = lying ? -90 : 0;
            UiTurn.TranslateY = lying ? h : 0;
            Fit();
        }

        private void Fit()
        {
            if (Room.ActualWidth <= 0 || Stage.ActualWidth <= 0) return;
            Rect r = Seen();
            Thirds.Width = Demo.Width = r.Width; Thirds.Height = Demo.Height = r.Height;
            Point at = Stage.TransformToVisual(Ui).TransformPoint(new Point(r.X, r.Y));   // on the standing piece
            View.Width = r.Height; View.Height = r.Width;
            // the front one as in a mirror
            if (Lying)
            {
                Canvas.SetLeft(View, at.Y); Canvas.SetTop(View, Room.ActualHeight - at.X - r.Width);
                ViewTurn.Rotation = 0; ViewTurn.ScaleX = 1;
                View.FlowDirection = _front ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            }
            else
            {
                // a page that stands (the moment before it lies down, a PC): the picture is mirrored first and turned after
                Canvas.SetLeft(View, at.X + (r.Width - r.Height) / 2); Canvas.SetTop(View, at.Y + (r.Height - r.Width) / 2);
                ViewTurn.Rotation = 90; ViewTurn.ScaleX = _front ? -1 : 1;
                View.FlowDirection = FlowDirection.LeftToRight;
            }
        }

        private void Stage_Tapped(object sender, TappedRoutedEventArgs e)
        {
            for (DependencyObject o = e.OriginalSource as DependencyObject; o != null && o != Stage; o = VisualTreeHelper.GetParent(o)) if (o == Ways || o == LightBox || o == Trouble) return;
            Focus(e.GetPosition(Stage));
        }

        private async void Focus(Point p)
        {
            Maquina c = _cam;
            Rect r = Seen();
            if (c == null || !c.Pronta || _taking || !r.Contains(p)) return;
            Canvas.SetLeft(Mark, p.X - Mark.Width / 2); Canvas.SetTop(Mark, p.Y - Mark.Height / 2);
            Mark.Opacity = 0.6; Mark.Visibility = Visibility.Visible;
            LightBox.Visibility = c.TemLuz ? Visibility.Visible : Visibility.Collapsed;
            _mark.Stop();
            bool sharp = await c.FocarAsync((p.X - r.X) / r.Width, (p.Y - r.Y) / r.Height);
            Mark.Opacity = sharp ? 1 : 0.4;
            _mark.Start();
        }

        private async void Light_Changed(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (!_light || _cam == null) return;
            _mark.Stop(); _mark.Start();
            await _cam.LuzAsync((float)e.NewValue);
        }

        private float _near = 1, _most;
        private void Stage_Start(object sender, ManipulationStartedRoutedEventArgs e) { _most = _cam == null ? 0 : _cam.ZoomMax; }
        private void Stage_Pinch(object sender, ManipulationDeltaRoutedEventArgs e)
        {
            if (_cam == null || _most <= 1 || e.Delta.Scale == 1) return;
            _near = Math.Max(1, Math.Min(_most, _near * e.Delta.Scale));
            _cam.Zoom(_near);
            Say(_near.ToString("0.0") + "×");
        }

        // ---- the choices ----

        private async void Way_Click(object sender, RoutedEventArgs e)
        {
            Modo m = (Modo)int.Parse((string)((Button)sender).Tag);
            if (m == _modo || _taking) return;
            _modo = m;
            Say(m == Modo.Hdr ? Lingua.T("Para janelas, céu e contraluz", "For windows, sky and light from behind") : m == Modo.Noite ? Lingua.T("Seis fotografias numa, para pouca luz. O que se mexe pode ficar com mais grão.", "Six pictures in one, for little light. What moves may show more grain.") : Lingua.T("A mais nítida de três", "The sharpest of three"));
            Maquina c = _cam;
            if (c == null) return;
            _taking = true; Show();
            try { await c.ModoAsync(m); _modo = c.Agora; Set["modo"] = (int)_modo; if (_modo != m) Say(Lingua.T("Este telemóvel não deixa usar o HDR.", "This phone does not allow HDR.")); }
            catch (Exception) { _modo = Modo.Normal; if (_cam == c) Drop(); await SyncAsync(); }
            finally { _taking = false; Show(); }
        }

        private void Flash_Click(object sender, RoutedEventArgs e)
        {
            int f = (Kept("flash", 0) + 1) % 3;
            Set["flash"] = f;
            if (_cam != null) { _cam.Flash = f; _cam.ApplyFlash(); }
            Show();
        }

        private void Live_Click(object sender, RoutedEventArgs e)
        {
            bool on = Kept("viva", 1) != 1;
            Set["viva"] = on ? 1 : 0;
            if (_cam != null) _cam.Viva = on;
            Show();
            Say(on ? Lingua.T("Fotografias vivas: guarda também o segundo e meio antes de cada uma", "Living pictures: the second and a half before each one is kept too") : Lingua.T("Só a fotografia", "Only the picture"));
        }

        private async void Turn_Click(object sender, RoutedEventArgs e)
        {
            Maquina c = _cam;
            if (c == null || _taking || _syncing) return;
            _front = !_front; _near = 1;
            Drop();
            Show();
            await SyncAsync();
        }

        private void More_Click(object sender, RoutedEventArgs e) { Menu.Visibility = Visibility.Visible; }
        private void Menu_Tapped(object sender, TappedRoutedEventArgs e) { Menu.Visibility = Visibility.Collapsed; }
        private void Back(object sender, BackRequestedEventArgs e) { if (e.Handled || Menu.Visibility == Visibility.Collapsed) return; Menu.Visibility = Visibility.Collapsed; e.Handled = true; }

        private void Lines()
        {
            bool on = Kept("linhas", 0) == 1;
            Thirds.Visibility = GridCheck.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(GridItem, GridText.Text + ": " + (on ? Lingua.T("ligadas", "on") : Lingua.T("desligadas", "off")));
        }
        private void Grid_Click(object sender, RoutedEventArgs e) { Set["linhas"] = Kept("linhas", 0) == 1 ? 0 : 1; Lines(); Menu.Visibility = Visibility.Collapsed; }

        private void Test_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(ProvaPage)); }
        private void Thanks_Click(object sender, RoutedEventArgs e) { Menu.Visibility = Visibility.Collapsed; var go = ThanksAsync(); }

        // the system's box always follows the page: it stands while the thanks are read
        private bool _thanks;
        private async Task ThanksAsync()
        {
            if (_thanks) return;
            _thanks = true;
            try { Lie(false); await Task.Delay(400); await Obrigado.MostrarAsync(); }
            finally { _thanks = false; if (Frame != null && Frame.Content == this) Lie(true); }
        }
        private void Last_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(VerPage)); }

#if DEBUG
        private async Task PretendAsync()
        {
            StorageFile f = await StorageFile.GetFileFromPathAsync(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "demo", "2.jpg"));
            BitmapImage b = new BitmapImage();
            using (var s = await f.OpenReadAsync()) await b.SetSourceAsync(s);
            Demo.Source = b; Demo.Visibility = Visibility.Visible;
        }
#endif
    }
}

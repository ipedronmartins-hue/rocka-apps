using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;

namespace Fundos
{
    /// <summary>The background as it will be on the screen: moved with the fingers, blurred, darkened, or drawn from two colours.</summary>
    public sealed partial class AjustarPage : Page
    {
        private const double W = 360; private double _h = 640; private int _sw, _sh, _seed = Environment.TickCount & 0xFFFFFF, _turn; private Pixeis _small; private Corte _cut; private StorageFile _file; private double _photoW; private bool _ready, _busy; private DispatcherTimer _wait;
        /// <summary>A background is being made: leaving waits for it.</summary>
        internal static bool Ocupada;
        /// <summary>What to say on the first page after coming back.</summary>
        internal static string Dito; private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        private static readonly uint[] Cores = { 0x000000, 0x1F2A44, 0x0063B1, 0x00B7C3, 0x00677A, 0x10893E, 0x498205, 0xFFB900, 0xF7630C, 0xD13438, 0x8A2B4F, 0xC239B3, 0x744DA9, 0x7A7574, 0xC8C6C4, 0xFFFFFF };

        private static string[] Nomes() { return T("preto,azul noite,azul,turquesa,petróleo,verde,verde azeitona,amarelo,laranja,vermelho,bordéus,magenta,roxo,cinzento,cinzento claro,branco", "black,night blue,blue,turquoise,teal,green,olive green,yellow,orange,red,burgundy,magenta,purple,grey,light grey,white").Split(','); }

        public AjustarPage()
        {
            this.InitializeComponent(); SetButton.Label = T("usar", "use"); ViewButton.Label = T("ver com", "view with"); AgainButton.Label = T("outro", "another"); StartItem.Text = T("no ecrã inicial", "on the start screen"); LockItem.Text = T("no ecrã de bloqueio", "on the lock screen"); BothItem.Text = T("nos dois", "on both"); KeepItem.Text = T("só guardar na app", "just keep it in the app"); foreach (var n in new[] { new KeyValuePair<DependencyObject, string>(BlurBar, T("desfocar", "blur")), new KeyValuePair<DependencyObject, string>(ShadeBar, T("escurecer", "darken")), new KeyValuePair<DependencyObject, string>(ShapeBox, T("forma do desenho", "kind of drawing")) }) Windows.UI.Xaml.Automation.AutomationProperties.SetName(n.Key, n.Value); this.Loaded += (s, e) => this.Focus(FocusState.Programmatic);
#if DEBUG
            if (Rocka.Ui.Retratos.On) { AgainButton.Click += (s, e) => { if (_cut != null) Move(-40, 25, 1.7, 180, 320); }; SetButton.Click += (s, e) => { SetButton.Flyout.Hide(); Use(false, false); }; }   // for the pictures: a zoom, and the whole road of a save
#endif
            foreach (string s in new[] { T("cor lisa", "plain colour"), T("degradê", "gradient"), T("ondas", "waves"), T("círculos", "circles") }) ShapeBox.Items.Add(s); foreach (ListView l in new[] { OneList, TwoList }) { l.ItemsPanel = (ItemsPanelTemplate)Windows.UI.Xaml.Markup.XamlReader.Load("<ItemsPanelTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><ItemsStackPanel Orientation=\"Horizontal\" /></ItemsPanelTemplate>"); ScrollViewer.SetHorizontalScrollMode(l, ScrollMode.Enabled); ScrollViewer.SetHorizontalScrollBarVisibility(l, ScrollBarVisibility.Hidden); ScrollViewer.SetVerticalScrollMode(l, ScrollMode.Disabled); }
            for (int i = 0; i < Cores.Length; i++) { OneList.Items.Add(Swatch(i, T("cor 1", "colour 1"))); TwoList.Items.Add(Swatch(i, T("cor 2", "colour 2"))); }
            _wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; _wait.Tick += async (s, e) => { _wait.Stop(); await PaintAsync(); };
        }
        private static ListViewItem Swatch(int i, string name) { ListViewItem v = new ListViewItem { MinWidth = 44, MinHeight = 44, Width = 44, Height = 44, Padding = new Thickness(5), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Content = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(255, (byte)(Cores[i] >> 16), (byte)(Cores[i] >> 8), (byte)Cores[i])), Stroke = new SolidColorBrush(Colors.Gray), StrokeThickness = 1 } }; Windows.UI.Xaml.Automation.AutomationProperties.SetName(v, name + ", " + Nomes()[i]); return v; }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            Dito = null; Fundo.Ecra(out _sw, out _sh); _h = W * _sh / _sw; Screen.Height = _h; ScreenClip.Rect = new Windows.Foundation.Rect(0, 0, W, _h); _file = Fundo.Foto; bool photo = _file != null; Head.AppName = photo ? T("Fotografia", "Photo") : T("Desenhar", "Draw"); DrawPanel.Visibility = photo ? Visibility.Collapsed : Visibility.Visible; BlurPanel.Visibility = photo ? Visibility.Visible : Visibility.Collapsed; AgainButton.Visibility = photo ? Visibility.Collapsed : Visibility.Visible; ClockText.Text = DateTime.Now.ToString("HH:mm"); DayText.Text = DateTime.Now.ToString(T("dddd, d 'de' MMMM", "dddd, d MMMM"), new System.Globalization.CultureInfo(T("pt-PT", "en-GB"))); Tiles(); SetButton.IsEnabled = false; Texts();
            try
            {
                if (photo) { StorageFile f = _file; SayText.Text = T("a abrir a fotografia…", "opening the photo…"); Windows.Foundation.Size size = await Fundo.TamanhoAsync(f); _photoW = size.Width; _small = await Fundo.LerAsync(f, 1, .7e6); _cut = new Corte(_small.W, _small.H, W, _h); SayText.Text = ""; }
                else { ShapeBox.SelectedIndex = 2; OneList.SelectedIndex = 1; TwoList.SelectedIndex = 3; }
                _ready = true; await PaintAsync(); SetButton.IsEnabled = true;
            }
            catch (Exception ex) { Rocka.Falhas.Write("fundos", ex, "open"); SayText.Text = T("Não consegui abrir esta fotografia. O telemóvel pode não conhecer o formato.", "I could not open this photo. The phone may not know its format."); }
        }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { _ready = false; _wait.Stop(); _small = null; Picture.Source = null; }

        // ---- what is seen ----

        private async Task PaintAsync()
        {
            if (!_ready) return; int turn = ++_turn; Pixeis p;
            try
            {
                if (_file == null) { Forma f = (Forma)Math.Max(0, ShapeBox.SelectedIndex); uint a = Cor(OneList), b = Cor(TwoList); int seed = _seed, h = (int)Math.Round(_h); p = await Task.Run(() => Imagem.Desenhar(f, a, b, seed, (int)W, h)); if (turn != _turn || !_ready) return; Picture.Source = Fundo.Mostrar(p); Picture.Width = W; Picture.Height = _h; Canvas.SetLeft(Picture, 0); Canvas.SetTop(Picture, 0); return; }
                // the blur follows the zoom, so that what is seen is what is made
                Pixeis small = _small; double blur = BlurBar.Value / 100 * _cut.Largura / small.W; p = await Task.Run(() => Imagem.Desfocar(small, blur)); if (turn != _turn || !_ready) return; Picture.Source = Fundo.Mostrar(p); Place();
            }
            catch (Exception ex) { Rocka.Falhas.Write("fundos", ex, "paint"); }
        }
        private void Place() { double s = _cut.Escala; Picture.Width = _small.W * s; Picture.Height = _small.H * s; Canvas.SetLeft(Picture, -_cut.Esquerda * s); Canvas.SetTop(Picture, -_cut.Topo * s); }
        private static uint Cor(ListView l) { return Cores[Math.Max(0, l.SelectedIndex)]; }
        private void Soon() { if (_ready) { _wait.Stop(); _wait.Start(); } }

        private void Screen_Moved(object sender, ManipulationDeltaRoutedEventArgs e) { if (!_ready || _busy || _cut == null) return; e.Handled = true; GeneralTransform to = Touch.TransformToVisual(Screen); Windows.Foundation.Point p = to.TransformPoint(e.Position), q = to.TransformPoint(new Windows.Foundation.Point(e.Position.X + 100, e.Position.Y)); double k = (q.X - p.X) / 100; Move(e.Delta.Translation.X * k, e.Delta.Translation.Y * k, e.Delta.Scale, p.X, p.Y); }
        private void Screen_Wheel(object sender, PointerRoutedEventArgs e) { if (!_ready || _busy || _cut == null) return; Windows.UI.Input.PointerPoint p = e.GetCurrentPoint(Screen); e.Handled = true; Move(0, 0, p.Properties.MouseWheelDelta > 0 ? 1.1 : 1 / 1.1, p.Position.X, p.Position.Y); }
        private void Move(double dx, double dy, double scale, double x, double y) { double was = _cut.Zoom; _cut.Mexer(dx, dy, scale, x, y); Place(); if (_cut.Zoom != was && BlurBar.Value > 0) Soon(); }

        private void Texts() { BlurText.Text = T("desfocar: ", "blur: ") + (int)BlurBar.Value + "%"; ShadeText.Text = T("escurecer: ", "darken: ") + (int)ShadeBar.Value + "%"; }
        private void Blur_Changed(object sender, RangeBaseValueChangedEventArgs e) { if (ShadeBar == null || ShadeText == null) return; Texts(); Soon(); }
        private void Shade_Changed(object sender, RangeBaseValueChangedEventArgs e) { if (ShadeText == null || ShadeBar == null) return; Texts(); Shade.Opacity = e.NewValue / 100; }
        private void Shape_Changed(object sender, SelectionChangedEventArgs e) { bool two = ShapeBox.SelectedIndex != 0; TwoList.Visibility = two ? Visibility.Visible : Visibility.Collapsed; AgainButton.IsEnabled = two; Soon(); }
        private void Colour_Changed(object sender, SelectionChangedEventArgs e) { Soon(); }
        private void Again_Click(object sender, RoutedEventArgs e) { if (_busy) return; _seed = (_seed * 31 + 7) & 0xFFFFFF; Soon(); }
        private void View_Click(object sender, RoutedEventArgs e) { bool start = StartView.Visibility == Visibility.Visible, lockV = LockView.Visibility == Visibility.Visible; LockView.Visibility = !start && !lockV ? Visibility.Visible : Visibility.Collapsed; StartView.Visibility = lockV ? Visibility.Visible : Visibility.Collapsed; }   // clock, tiles, nothing

        /// <summary>Tiles as the start screen has them, to see how much of the picture is left and whether they read well.</summary>
        private void Tiles()
        {
            StartView.Children.Clear(); double u = (W - 16 - 5 * 4) / 6; Canvas c = new Canvas(); StartView.Children.Add(c); Brush b = new SolidColorBrush(Color.FromArgb(170, 0x8A, 0x2B, 0x4F));
            foreach (int[] t in new[] { new[] { 0, 0, 2, 2 }, new[] { 2, 0, 2, 2 }, new[] { 4, 0, 1, 1 }, new[] { 5, 0, 1, 1 }, new[] { 4, 1, 1, 1 }, new[] { 5, 1, 1, 1 }, new[] { 0, 2, 4, 2 }, new[] { 4, 2, 2, 2 }, new[] { 0, 4, 2, 2 }, new[] { 2, 4, 4, 2 } }) { Border x = new Border { Width = t[2] * u + (t[2] - 1) * 4, Height = t[3] * u + (t[3] - 1) * 4, Background = b }; Canvas.SetLeft(x, t[0] * (u + 4)); Canvas.SetTop(x, t[1] * (u + 4)); c.Children.Add(x); }
        }

        // ---- making it ----

        private void Start_Click(object sender, RoutedEventArgs e) { Use(true, false); }
        private void Lock_Click(object sender, RoutedEventArgs e) { Use(false, true); }
        private void Both_Click(object sender, RoutedEventArgs e) { Use(true, true); }
        private void Keep_Click(object sender, RoutedEventArgs e) { Use(false, false); }

        private async void Use(bool start, bool locked)
        {
            if (_busy || !_ready) return; _busy = Ocupada = true; SetButton.IsEnabled = false; SayText.Text = T("a fazer o fundo…", "making the background…");
            Windows.ApplicationModel.ExtendedExecution.ExtendedExecutionSession more = null; try { more = new Windows.ApplicationModel.ExtendedExecution.ExtendedExecutionSession { Reason = Windows.ApplicationModel.ExtendedExecution.ExtendedExecutionReason.SavingData }; more.Revoked += (s, e) => { }; await more.RequestExtensionAsync(); } catch (Exception) { }   // who goes to look at the start screen at once still gets it
            try { StorageFile f = await Fundo.GuardarAsync(await FazerAsync()); string say = start || locked ? await Fundo.PorAsync(f, start, locked) : T("Guardado na app.", "Kept in the app."); Dito = say; Ocupada = false; if (Frame != null && Frame.Content == this && Frame.CanGoBack) Frame.GoBack(); }
            catch (Exception ex) { Rocka.Falhas.Write("fundos", ex, "use"); SayText.Text = ex is OutOfMemoryException ? T("A fotografia é grande demais para a memória do telemóvel.", "The photo is too big for the phone's memory.") : Rocka.Falhas.Say(ex); }
            finally { _busy = Ocupada = false; if (more != null) more.Dispose(); SetButton.IsEnabled = true; }
        }

        internal async Task<Pixeis> FazerAsync()
        {
            int w = _sw, h = _sh; double shade = ShadeBar.Value / 100, blur = BlurBar.Value / 100;
            if (_file == null) { Forma f = (Forma)Math.Max(0, ShapeBox.SelectedIndex); uint a = Cor(OneList), b = Cor(TwoList); int seed = _seed; return await Task.Run(() => { Pixeis d = Imagem.Desenhar(f, a, b, seed, w, h); Imagem.Escurecer(d, shade); return d; }); }
            // the whole photo is read only as big as the part in use needs
            double use = _cut.Largura / _small.W, left = _cut.Esquerda / _small.W, top = _cut.Topo / _small.H, tall = _cut.Altura / _small.H; Pixeis all = await Fundo.LerAsync(_file, w / (use * _photoW), Fundo.Cabe);
            return await Task.Run(() => { Pixeis p = Imagem.Cortar(all, left * all.W, top * all.H, use * all.W, tall * all.H, w, h); all = null; p = Imagem.Desfocar(p, blur); Imagem.Escurecer(p, shade); return p; });
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Casa;
using Windows.ApplicationModel.LockScreen;
using Windows.Foundation.Collections;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;
using Conversa = Rocka.Conversa;
using Ida = Rocka.Ida;

namespace Trinco
{
    /// <summary>The lock: the hour, what waits, what plays, the pen, the Aura. A slide up asks the system for the unlock. Private words show only when the person chose it.</summary>
    public sealed partial class MainPage : Page
    {
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private LockScreenInfo _info; private int _count; private bool _reading, _asking; private Toca _song;
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        public MainPage()
        {
            this.InitializeComponent();
            // while the list of notices moves under the finger nothing is drawn again, and the face is not a cached picture
            NewsScroll.DirectManipulationStarted += (s, e) => { _scrolling = true; Flat(false); };
            NewsScroll.DirectManipulationCompleted += (s, e) => { _scrolling = false; if (_drawn == null) Draw(_last); };
            _tick.Tick += (s, e) => Tick();
            this.AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) => { _slid = _sliding = false; Stay(); App.Touched(); Flat(true); }), true);   // the picture of the face is made under the still finger, not at the first step of the slide
            Hint.Text = T("deslizar para abrir", "slide up to open"); Throw.Content = T("deitar fora", "discard"); Save.Content = T("guardar nas Notas", "save in Notes"); AuraClose.Content = T("fechar", "close"); AllClose.Content = T("fechar", "close"); AllGone.Content = T("tirar todos", "dismiss all"); AllHead.Text = T("avisos", "notifications"); Mic.Content = T("falar", "speak"); Asked.Text = T("Diz ou toca.", "Say it or tap."); AuraNote.Text = T("Mensagens, emails e notas antigas só depois de desbloquear.", "Messages, mail and old notes only after unlocking.");
            Named(FilmClose, T("fechar o vídeo", "close the video")); ReplyClose.Content = T("fechar", "close"); Send.Content = T("enviar", "send"); Named(ReplyMic, T("ditar", "dictate")); Box.PlaceholderText = T("escreve a resposta", "write your answer");
            Named(Torch, T("lanterna", "torch")); Named(Aura, "Aura"); Named(Pen, T("escrever", "write")); Named(Photo, T("câmara", "camera")); Named(Prev, T("anterior", "previous")); Named(Next, T("seguinte", "next")); Named(Undo, T("desfazer", "undo"));
            foreach (Color c in new[] { Colors.White, Color.FromArgb(255, 255, 226, 89), Color.FromArgb(255, 255, 107, 96), Color.FromArgb(255, 86, 208, 255) }) Colour(c);
            Named(FilmOpen, T("abrir no Loop", "open in Loop"));
            foreach (UIElement u in new UIElement[] { Torch, Aura, Photo, Pen, Prev, Play, Next, FilmGo, FilmOpen, FilmClose, Player, Film }) u.ManipulationMode = ManipulationModes.TranslateY | ManipulationModes.TranslateInertia;   // the thumb lands on these too: from there it still opens the phone
            Quick.ItemWidth = Math.Floor((Math.Min(Window.Current.Bounds.Width, 520) - 33) / 2);
            Say(T("o tempo", "the weather")); Say(T("o meu dia", "my day")); Say(T("lanterna", "torch")); Say(T("que horas são", "what time is it"));
            try
            {
                Window.Current.VisibilityChanged += (s, e) => { if (e.Visible) { Begin(); if (_under && Inicio.Source == null) { var go = HomeAsync(); } } else { _tick.Stop(); Dark(); Forget(); } };
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, e) =>
                {
                    if (ReplyPanel.Visibility == Visibility.Visible) { e.Handled = true; CloseReply(); }
                    else if (AuraPanel.Visibility == Visibility.Visible) { e.Handled = true; CloseAura(); }
                    else if (AllPanel.Visibility == Visibility.Visible) { e.Handled = true; CloseAll(); }
                    else if (PenPanel.Visibility == Visibility.Visible) { e.Handled = true; PenPanel.Visibility = Visibility.Collapsed; }
                    else if (App.AsLock) { e.Handled = true; Ask("voltar", null); }
                    else if (Options.Visibility == Visibility.Collapsed) { e.Handled = true; ShowOptions(); }
                };
            }
            catch (Exception x) { App.Note("pagina: " + x.GetType().Name); }
            Restore();
        }

        /// <summary>The screen went off, or the person changed what may be shown: nothing said or read before is there when it lights again.</summary>
        private void Forget()
        {
            _sliding = false; CloseReply(); StopFilm(); Film1(null); CloseAura(); CloseAll(); AllNews.Children.Clear(); PenPanel.Visibility = Visibility.Collapsed;   // the ink stays: it is there when the pen is touched again
            Asked.Text = string.Empty; Answer.Text = string.Empty; News.Children.Clear(); NewsScroll.ChangeView(null, 0, null, true); _scrolling = false; _menu = null; _menuTurn++; _drawn = null; _held = null; _away.Clear(); _last = new List<Aviso>(); Put(Meet, null); Put(Weather, null); _count = 0;
            if (App.Host() != null && !Window.Current.Visible) Options.Visibility = Visibility.Collapsed;
        }

        private static void Named(Button b, string name) { AutomationProperties.SetName(b, name); }

        internal void Start(LockScreenInfo info)
        {
            bool locked = App.AsLock;
            App.Note("bloqueio: " + locked + ", host: " + (App.Host() != null) + ", info: " + (info != null) + ", " + (int)Window.Current.Bounds.Width + "x" + (int)Window.Current.Bounds.Height);
            if (info != null && info != _info) { if (_info != null) try { _info.BadgesChanged -= Badges; } catch (Exception) { } _info = info; try { info.BadgesChanged += Badges; } catch (Exception x) { App.Note("contadores: " + x.GetType().Name); } }
            if (locked) Options.Visibility = Visibility.Collapsed; else ShowOptions();
            Picture(); Begin(); var go2 = UnderAsync();
        }

        private void Badges(LockScreenInfo sender, object e) { var no = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { var go = LookAsync(); }); }

        // the phone's own lock picture when the system gives it, ours when not
        private async void Picture()
        {
            Vestir();
            try { if (_info != null && _info.LockScreenImage != null) { BitmapImage b = new BitmapImage { DecodePixelHeight = 1280 }; await b.SetSourceAsync(_info.LockScreenImage); Back.Source = b; return; } } catch (Exception x) { App.Note("imagem: " + x.GetType().Name); }
            if (Back.Source == null) Back.Source = new BitmapImage(new Uri("ms-appx:///Assets/Fundo.jpg")) { DecodePixelHeight = 1280 };
        }

        private static DateTime Agora
        {
            get
            {
#if DEBUG
                int h; string at = System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "hora.txt"); if (System.IO.File.Exists(at) && int.TryParse(System.IO.File.ReadAllText(at), out h)) return DateTime.Today.AddHours(h).AddMinutes(DateTime.Now.Minute);
#endif
                return DateTime.Now;
            }
        }
        /// <summary>White or black over the accent colour, whichever reads; the rest is the same at every hour, as in Windows.</summary>
        private void Vestir() { Color a = ((SolidColorBrush)Accent).Color; ((SolidColorBrush)Resources["NaCor"]).Color = Nucleo.Claro(a.R, a.G, a.B) ? Colors.Black : Colors.White; }
        private Brush Tint(string name) { return (Brush)Resources[name]; }

        // Windows does not let an app be seen through, so what is under the lock is a picture: the one chosen in the options, or Casa as it left itself when it is Casa that opens
        private const string Under = "inicio.png"; private bool _under;
        private async Task UnderAsync(bool again = false)
        {
            if (_under && !again) return; _under = true;
            try
            {
                var f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(Under) as StorageFile; if (f == null) { Inicio.Source = null; await HomeAsync(); return; }
                _home++; Home1.Visibility = Visibility.Collapsed; Home1.Largar();
                BitmapImage b = new BitmapImage { DecodePixelHeight = (int)Math.Max(1280, Math.Min(1920, Window.Current.Bounds.Height * Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel)) }; using (var s = await f.OpenReadAsync()) await b.SetSourceAsync(s); _home++; Inicio.Source = b; Home1.Visibility = Visibility.Collapsed; Home1.Largar(); Below.Visibility = Visibility.Visible;
            }
            catch (Exception x) { Below.Visibility = Visibility.Collapsed; Inicio.Source = null; App.Note("inicio: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            finally { StartNames(); }
        }
        private int _home; private Task _homes = Task.CompletedTask;
        // one at a time, and only what the last one saw is shown: the screen lights, the options change and the page starts at about the same moment
        private Task HomeAsync() { int turn = ++_home; Task before = _homes; return _homes = HomeAsync(before, turn); }
        private async Task HomeAsync(Task before, int turn)
        {
            await before; if (turn != _home) return; bool there = false; try { there = Fontes.Opcao("casa") && await Home1.LerAsync(); } catch (Exception x) { App.Note("casa por baixo: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            if (turn != _home || Inicio.Source != null) return;   // a picture was chosen meanwhile, or another look comes behind this one
            if (there) Under1(); else Home1.Largar(); Home1.Visibility = Below.Visibility = there ? Visibility.Visible : Visibility.Collapsed;
        }
        private void Under1() { Home1.Horas(Agora, Today.Text, Weather.Visibility == Visibility.Visible ? Weather.Text : null); }
        /// <summary>The phone is opening: after a slide the lock is up and the Start screen's picture stays; opened by a touch, the bare lock picture does, as the system draws it behind this one.</summary>
        internal async Task LeaveAsync()
        {
            bool again = _leaving; _leaving = true; if (again) return;   // Windows says it twice: the second time there is nothing left to wait for
            if (_asked) await Task.WhenAny(_moved, Task.Delay(Away));   // the face goes up to the end, which is short
            if (!_leaving) return; Halt(); if (!_asked) Place(0); CloseReply(); StopFilm(); Face1.Visibility = PenPanel.Visibility = AuraPanel.Visibility = AllPanel.Visibility = Visibility.Collapsed; Veil.Visibility = Night.Visibility = Visibility.Collapsed;
            await DrawnAsync();   // drawn like that before the system goes on
        }
        // ---- how it moves: by itself on the drawing side of Windows, so a busy app does not make it stutter. What is set is always
        // the end: a movement that does not run leaves the page as it should be. ----

        private Storyboard _move; private Task _moved = Task.CompletedTask; private const int Away = 140, Home = 220;
        private static readonly bool Lively = Animated();
        private static bool Animated() { try { return new Windows.UI.ViewManagement.UISettings().AnimationsEnabled; } catch (Exception) { return true; } }
        private static void Go(Storyboard s, DependencyObject on, string what, double from, double to, int ms, EasingMode how)
        {
            var a = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = new CubicEase { EasingMode = how } };
            Storyboard.SetTarget(a, on); Storyboard.SetTargetProperty(a, what); s.Children.Add(a);
        }
        /// <summary>The face, from where it is to there.</summary>
        private void Move(double y, double face, double veil, int ms)
        {
            double y0 = Slide.Y, f0 = Face1.Opacity, v0 = Veil.Opacity, r0 = Rise.Y, g0 = Grow.ScaleX, d0 = Dusk.Opacity; Halt(); Place(y); double r = Rise.Y; Face1.Opacity = face; Veil.Opacity = veil;
            if (!Lively || y0 == y && f0 == face && v0 == veil && r0 == r) { _moved = Task.CompletedTask; return; }
            Flat(true); var s = new Storyboard { FillBehavior = FillBehavior.Stop }; Go(s, Slide, "Y", y0, y, ms, EasingMode.EaseOut); Go(s, Face1, "Opacity", f0, face, ms, EasingMode.EaseOut); Go(s, Veil, "Opacity", v0, veil, ms, EasingMode.EaseOut); if (r0 != r) Go(s, Rise, "Y", r0, r, ms, EasingMode.EaseOut);
            if (Below.Visibility == Visibility.Visible && g0 != Grow.ScaleX) { Go(s, Grow, "ScaleX", g0, Grow.ScaleX, ms, EasingMode.EaseOut); Go(s, Grow, "ScaleY", g0, Grow.ScaleX, ms, EasingMode.EaseOut); Go(s, Dusk, "Opacity", d0, Dusk.Opacity, ms, EasingMode.EaseOut); }
            var done = new TaskCompletionSource<bool>(); _moved = done.Task; _move = s; s.Completed += (a, b) => { done.TrySetResult(true); if (_move == s) _move = null; }; s.Begin();   // the picture stays: taking it away at the end was a jump of its own
        }
        /// <summary>The face there, and the picture with it when it goes up (never down: there is nothing above it).</summary>
        private void Place(double y)
        {
            Slide.Y = y; Rise.Y = Math.Min(0, y); double up = Root.ActualHeight > 0 ? Math.Min(1, -Rise.Y / Root.ActualHeight) : 0;
            Grow.ScaleX = Grow.ScaleY = .9 + .1 * up; Dusk.Opacity = .65 * (1 - up);
        }
        /// <summary>Stopped where it was heading.</summary>
        private void Halt() { Storyboard s = _move; _move = null; if (s != null) s.Stop(); }
        // the face is one picture from the touch on; a video, or a notice that moves by itself, cannot be in it. What is underneath is one too: it grows at every step
        private void Flat(bool on) { if (on && Below.Visibility == Visibility.Visible && Below.CacheMode == null) Below.CacheMode = new BitmapCache(); if (_web != null) on = false; if (on != (Face1.CacheMode != null)) Face1.CacheMode = on ? new BitmapCache() : null; }
        /// <summary>The face is moving: whatever is written in it now is drawn whole again, and the slide stutters. A slide that never said its end holds nothing for more than 3 seconds.</summary>
        private bool Moving { get { return _move != null || _sliding && Math.Abs((DateTime.UtcNow - _slidAt).TotalSeconds) < 3; } }
        private DateTime _slidAt;
        private async Task StillAsync() { for (int i = 0; i < 20 && Moving; i++) await Task.Delay(100); }
        /// <summary>A panel that opens: it comes up a little and appears.</summary>
        private static void Enter(FrameworkElement p)
        {
            bool was = p.Visibility == Visibility.Visible; p.Visibility = Visibility.Visible; if (was || !Lively) return;
            TranslateTransform t = p.RenderTransform as TranslateTransform; if (t == null) p.RenderTransform = t = new TranslateTransform();
            var s = new Storyboard { FillBehavior = FillBehavior.Stop }; Go(s, t, "Y", 40, 0, 200, EasingMode.EaseOut); Go(s, p, "Opacity", 0, 1, 160, EasingMode.EaseOut); s.Begin();
        }

        private bool _leaving, _asked; private int _ups;
        /// <summary>Two frames of the screen, and never more than 80 ms.</summary>
        private static async Task DrawnAsync()
        {
            var done = new TaskCompletionSource<bool>(); int n = 0; EventHandler<object> f = (s, e) => { if (++n >= 2) done.TrySetResult(true); };
            CompositionTarget.Rendering += f; try { await Task.WhenAny(done.Task, Task.Delay(80)); } finally { CompositionTarget.Rendering -= f; }
        }
        /// <summary>Everything back: shown again, or the unlock was given up.</summary>
        internal void Stay() { bool back = _asked || _leaving; _asked = false; _ups++; if (!back) return; _leaving = false; Halt(); Flat(false); Place(0); Face1.Opacity = Veil.Opacity = 1; Face1.Visibility = Veil.Visibility = Night.Visibility = Visibility.Visible; if (_drawn == null) Draw(_last); }

        /// <summary>The page was shown whole at least since the screen last lit.</summary>
        internal bool Ready { get; private set; }
        private void Begin() { Ready = false; Stay(); Halt(); Place(24); Face1.Opacity = 0; _count = 0; Tick(); TellAgain(); Move(0, 1, 1, Home); _tick.Start(); Ready = true; }   // written first, moved after

        private void Tick()
        {
            if (Moving) return;   // a second later is soon enough
            DateTime now = Agora; string h = now.ToString("HH:mm");
            if (Clock.Text != h) { Clock.Text = h; Today.Text = now.ToString(T("dddd, d 'de' MMMM", "dddd, d MMMM"), new CultureInfo(T("pt-PT", "en-GB"))); AutomationProperties.SetName(Today, h + ". " + Today.Text); if (Home1.Visibility == Visibility.Visible) Under1(); }
            if (_song != null && _song.Anda) { _song.Vai = _song.Dura > 0 ? Math.Min(_song.Vai + 1, _song.Dura) : _song.Vai + 1; Progress(); }
            if (_count++ % 20 == 0) { Vestir(); Night.Opacity = Fontes.Opcao("noite") && (now.Hour >= 22 || now.Hour < 7) ? .45 : 0; Battery(); var go = LookAsync(); }
        }

        // said only when it matters: on the cable, or nearly empty
        private void Battery()
        {
            string s = null;
            try
            {
                int left = Windows.System.Power.PowerManager.RemainingChargePercent; Windows.System.Power.BatteryStatus b = Windows.System.Power.PowerManager.BatteryStatus;
                if (b != Windows.System.Power.BatteryStatus.NotPresent)
                    if (Windows.System.Power.PowerManager.PowerSupplyStatus != Windows.System.Power.PowerSupplyStatus.NotPresent) s = left >= 100 ? T("Bateria cheia", "Battery full") : left + (b == Windows.System.Power.BatteryStatus.Charging ? T("%, a carregar", "%, charging") : T("%, ligado ao cabo", "%, plugged in"));
                    else if (left <= 20) s = left + T("% de bateria", "% battery");
            }
            catch (Exception x) { if (!_noPower) App.Note("bateria: " + x.GetType().Name); _noPower = true; }
#if DEBUG
            if (Fontes.Demo) s = T("64%, a carregar", "64%, charging");
#endif
            Put(Power, s);
        }

        private async Task LookAsync()
        {
            // a read that Windows never answered must not stop the notices for good: after half a minute another one takes its place
            if (_reading && Math.Abs((DateTime.UtcNow - _readAt).TotalSeconds) < 30) { _again = true; return; }
            if (_reading) App.Note("ler: sem resposta, outra vez"); _reading = true; _readAt = DateTime.UtcNow; int turn = ++_reads;
            try
            {
                List<Aviso> l = await Fontes.AvisosAsync(_info); await StillAsync(); if (turn != _reads || !Window.Current.Visible && !Unseen()) return; Draw(l);
                string[] w = Nucleo.Tempo(Fontes.DaAura(3)); Put(Weather, w == null ? null : w[0] + ", " + w[1] + (w[2].Length > 0 ? ", " + w[2] + T("% de chuva", "% rain") : string.Empty)); if (Home1.Visibility == Visibility.Visible) Under1();
                Put(Meet, Fontes.Opcao("agenda") ? Fontes.DaAura(1) : null);
                Toca song = await Fontes.MusicaAsync("estado"); await StillAsync(); if (turn != _reads) return; Song1(song); Rocka.VideoAgora film = await FilmAsync(); if (turn != _reads) return; Film1(film);
                if (Window.Current.Visible || Unseen()) Draw(_last);   // with the player there is room for fewer
            }
            catch (Exception x) { App.Note("ler: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            finally { if (turn == _reads) _reading = false; }
            if (turn == _reads && _again) { _again = false; if (Window.Current.Visible) { var go = LookAsync(); } }   // the screen went off and on during the read
        }
        private bool _again, _noPower; private DateTime _readAt; private int _reads;
        // pictures of the page on the PC are taken with the window behind others: only the Debug build draws then
        private static bool Unseen()
        {
#if DEBUG
            if (Fontes.Demo) { App.Note("desenhar sem janela a vista"); return true; }
#endif
            return false;
        }
        private static void Put(TextBlock t, string s) { t.Text = s ?? string.Empty; t.Visibility = t.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

        // ---- the notices ----

        private string _drawn; private List<Aviso> _last = new List<Aviso>();
        private void Draw(List<Aviso> l)
        {
            if (_held != null || _sliding || _scrolling || Face1.Visibility != Visibility.Visible && AllPanel.Visibility != Visibility.Visible) { _drawn = null; return; }   // nothing leaves from under a finger
            // a read that began before it was put away still brings it
            if (_away.Count > 0) l = l.Where(x => !_away.Any(w => w.Chave == x.Chave && x.Em <= w.Em && x.Quantos <= w.Quantos)).ToList(); _last = l;
            bool pills = !Watching && l.Count > 0 && CanReply(l[0]); int room = Watching ? 1 : _song != null || _film != null ? 2 : pills ? 3 : 4; if (room == 2 && (Root.ActualHeight > 0 && Root.ActualHeight < 636 || Hint.ActualHeight > 24)) pills = false;   // the answer button beside the card stays
            string now = room + (pills ? "+" : "") + string.Join("|", l.Select(a => a.Nome + a.Diz + When(a) + string.Join(",", a.Conversas.Select(c => c.Id + c.Diz)))); if (now == _drawn) return; _drawn = now;
            // beyond the room it is the list that moves under the finger; the phone still opens by sliding anywhere else
            bool scrolls = l.Count > room; News.Children.Clear(); foreach (Aviso a in l.Take(12)) News.Children.Add(Row(a.Icone, a.Nome, a.Diz, a, scrolls, pills && a == l[0]));
            if (scrolls) News.Children.Add(Row(null, T("todos os avisos", "all the news"), l.Count + T(" apps com avisos", " apps with news"), null, true));
            AllNews.Children.Clear(); foreach (Aviso a in l) AllNews.Children.Add(Row(a.Icone, a.Nome, a.Diz, a, true));
            if (l.Count == 0) CloseAll();
            Fit(scrolls ? room : 0);
        }
        private void CloseAll() { AllPanel.Visibility = Visibility.Collapsed; if (_menu != null) Menu(null); }
        /// <summary>The height the face gives to the notices: what fits, and the edge of the next one so that one knows there is more.</summary>
        private void Fit(int room)
        {
            NewsScroll.VerticalScrollMode = room == 0 ? ScrollMode.Disabled : ScrollMode.Enabled;
            if (room == 0) { NewsScroll.MaxHeight = double.PositiveInfinity; NewsScroll.ChangeView(null, 0, null, true); return; }
            News.UpdateLayout(); double h = 0, top = 0, at = -1, tall = 0; int i = 0, whole = Math.Max(1, room - 1);
            foreach (FrameworkElement c in News.Children)
            {
                double all = c.ActualHeight + c.Margin.Top + c.Margin.Bottom; if (i++ < whole) h += all;
                if (_menu != null && (string)c.Tag == _menu) { at = top; tall = all; }
                top += all;
            }
            if (room > 1) h += 30;
            // one with its actions open is seen whole, wherever it is in the list
            NewsScroll.MaxHeight = h = Math.Max(h, tall); NewsScroll.UpdateLayout();
            if (at >= 0 && (at < NewsScroll.VerticalOffset || at + tall > NewsScroll.VerticalOffset + h)) NewsScroll.ChangeView(null, at + tall - h, null, true);
        }
        // ---- what can be done with a notice: one touch shows it, another does it ----
        private string _menu; private int _menuTurn; private DateTime _menuAt; private bool _scrolling;
        private async void Menu(string key)
        {
            int turn = ++_menuTurn; _menu = key; _menuAt = DateTime.UtcNow; _drawn = null; Draw(_last); if (key == null) return;
            do await Task.Delay(8000); while (turn == _menuTurn && (_scrolling || _held != null));
            if (turn == _menuTurn) Menu(null);
        }
        private FrameworkElement Actions(Aviso a, bool list)
        {
            Grid g = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            Action<string, string, Action> add = (glyph, words, then) =>
            {
                StackPanel p = new StackPanel { Orientation = Orientation.Horizontal }; p.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Margin = new Thickness(0, 0, 8, 0) }); p.Children.Add(new TextBlock { Text = words, FontSize = 14, FontFamily = this.FontFamily, VerticalAlignment = VerticalAlignment.Center });
                Button b = new Button { Style = (Style)Resources["Frase"], Content = p, MinHeight = 44, Padding = new Thickness(4, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(g.Children.Count == 0 ? 0 : 4, 0, 0, 0) };
                Named(b, words + " " + a.Nome);
                // as Touch() does: a slide that begins here is not a touch; and the second of two quick touches, meant for the notice, does nothing
                bool moved = false; b.ManipulationMode = ManipulationModes.TranslateX | (list ? ManipulationModes.System : ManipulationModes.TranslateY);
                b.AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) => moved = false), true); b.ManipulationDelta += (s, e) => { if (Math.Abs(e.Cumulative.Translation.X) > 8 || Math.Abs(e.Cumulative.Translation.Y) > 8) moved = true; };
                b.Click += (s, e) => { if (!_slid && !moved && Math.Abs((DateTime.UtcNow - _menuAt).TotalMilliseconds) > 700) then(); }; Grid.SetColumn(b, g.Children.Count); g.ColumnDefinitions.Add(new ColumnDefinition()); g.Children.Add(b);
            };
            add("\uE8A7", T("abrir", "open"), () => { Menu(null); Open(a); });
            if (CanReply(a)) { Conversa[] who = a.Conversas.ToArray(); add("\uE97A", T("responder", "answer"), () => { Menu(null); ShowReply(who); }); }
            add("\uE74D", T("tirar", "dismiss"), () => { Menu(null); PutAway(a); });
            return g;
        }
        private void AllClose_Click(object sender, RoutedEventArgs e) { CloseAll(); }
        private FrameworkElement Row(ImageSource icon, string name, string says, Aviso a, bool list = false, bool pills = false)
        {
            Grid g = new Grid { Height = 54, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, pills ? 48 : 0) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            if (icon != null) g.Children.Add(new Image { Source = icon, Width = 28, Height = 28 });
            StackPanel p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }; Grid.SetColumn(p, 1); g.Children.Add(p); Style t = (Style)Resources["Texto"];
            string when = a == null ? string.Empty : When(a); if (when.Length > 0) { g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); TextBlock w = new TextBlock { Style = t, FontFamily = this.FontFamily, Text = when, FontSize = 13, Foreground = Tint("Leve"), Margin = new Thickness(0, 9, 12, 0) }; Grid.SetColumn(w, 2); g.Children.Add(w); }
            p.Children.Add(new TextBlock { Style = t, FontFamily = this.FontFamily, Text = name, FontWeight = Windows.UI.Text.FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis }); p.Children.Add(new TextBlock { Style = t, FontFamily = this.FontFamily, Text = says, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis });
            Button b = new Button { Style = (Style)Resources["Tecla"], Content = g, Background = Tint("Cartao"), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            char way = ' '; bool finger = false; int press = 0;
            // a finger that moved is not a touch, though Windows still says the button was pressed when it leaves inside it
            b.AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) => { press++; finger = true; if (_held != b) way = ' '; }), true); b.ManipulationDelta += (s, e) => { if (way == ' ') way = Deslize.Eixo(e.Cumulative.Translation.X, e.Cumulative.Translation.Y); };
            // a touch that ended in no click is forgotten, but only after the click it may still bring
            PointerEventHandler over = async (s, e) => { int n = press; await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => { if (n != press) return; finger = false; if (_held != b) way = ' '; }); };
            b.AddHandler(PointerReleasedEvent, over, true); b.AddHandler(PointerCanceledEvent, over, true);
            Named(b, name + ". " + says + (when.Length > 0 ? ". " + when : string.Empty)); b.Click += (s, e) =>
            {
                // a touch does not open the app (one happens by accident in a pocket): it shows what can be done. The Narrator still opens it
                bool touch = finger; finger = false; if (way != ' ') return;
                if (a == null) Enter(AllPanel); else if (!touch) Open(a); else if (_held == null) Menu(_menu == a.Chave ? null : a.Chave);
            };
            // a slide may begin on a notice: up is the face's (in the list, it scrolls), to the sides is the notice's
            Grid host = new Grid { Margin = new Thickness(0, 0, 0, 6) }; if (a == null) { b.ManipulationMode = list ? ManipulationModes.System : ManipulationModes.TranslateY; host.Children.Add(b); return host; }
            b.ManipulationMode = ManipulationModes.TranslateX | (list ? ManipulationModes.System : ManipulationModes.TranslateY);
            Border under = new Border { Opacity = 0 }; TextBlock word = new TextBlock { Style = t, FontFamily = this.FontFamily, FontWeight = Windows.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) }; under.Child = word;
            TranslateTransform move = new TranslateTransform(); b.RenderTransform = move; host.Children.Add(under); host.Children.Add(b);
            if (pills) { FrameworkElement p2 = Pills(a, list); p2.RenderTransform = move; host.Children.Add(p2); }
            Button reply = pills ? null : ReplyButton(a, list); if (reply != null) { host.ColumnDefinitions.Add(new ColumnDefinition()); host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Grid.SetColumn(reply, 1); host.Children.Add(reply); }
            b.ManipulationDelta += (s, e) =>
            {
                double x = e.Cumulative.Translation.X, y = Math.Abs(e.Cumulative.Translation.Y); if (way != 'x') return;
                if (!list && y >= 30 && y > Math.Abs(x)) { way = 'y'; _held = null; move.X = 0; under.Opacity = 0; return; }   // it began sideways and went up: the phone opens
                e.Handled = true; _held = b; Halt(); Flat(false); Place(0); Face1.Opacity = Veil.Opacity = 1; move.X = x; under.Opacity = 1; under.Background = x > 0 ? Accent : new SolidColorBrush(Color.FromArgb(255, 74, 82, 96));
                word.Foreground = x > 0 ? Tint("NaCor") : new SolidColorBrush(Colors.White); word.Text = x > 0 ? T("abrir", "open") : T("tirar", "dismiss"); word.HorizontalAlignment = x > 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            };
            b.ManipulationCompleted += (s, e) =>
            {
                if (way != 'x') return; e.Handled = true; _sliding = false; int end = Deslize.Fim(e.Cumulative.Translation.X, e.Velocities.Linear.X, b.ActualWidth);
                Glide(move, end * b.ActualWidth, () =>
                {
                    _held = null; way = ' '; under.Opacity = 0;
                    if (end < 0) PutAway(a); else { move.X = 0; if (end > 0) Open(a); if (_drawn == null) { var go = LookAsync(); } }
                });
            };
            if (_menu != a.Chave) { host.Tag = a.Chave; return host; }
            StackPanel open = new StackPanel { Tag = a.Chave, Margin = host.Margin }; host.Margin = new Thickness(0); open.Children.Add(host); open.Children.Add(Actions(a, list)); return open;
        }
        private readonly List<Aviso> _away = new List<Aviso>(); private Button _held;   // under the finger: nothing is drawn again until it is let go
        private static void Glide(TranslateTransform t, double to, Action then)
        {
            var a = new Windows.UI.Xaml.Media.Animation.DoubleAnimation { To = to, Duration = TimeSpan.FromMilliseconds(130), EnableDependentAnimation = true, EasingFunction = new Windows.UI.Xaml.Media.Animation.QuadraticEase { EasingMode = Windows.UI.Xaml.Media.Animation.EasingMode.EaseOut } };
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(a, t); Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(a, "X");
            var s = new Windows.UI.Xaml.Media.Animation.Storyboard(); s.Children.Add(a); s.Completed += (x, y) => { s.Stop(); t.X = to; then(); }; s.Begin();
        }
        // only the phone's own list says when each arrived; a summary says when the app last looked
        private static string When(Aviso a) { return a.Ids.Count == 0 ? string.Empty : Fala.Ha(DateTimeOffset.Now - a.Em, Rocka.Lingua.Pt); }
        private void Photo_Click(object sender, RoutedEventArgs e) { if (_slid) return; Dark(); Ask("camara", async () => { await Task.WhenAny(_lamp.Fechada, Task.Delay(800)); return await Fontes.CamaraAsync(); }); }
        private void Open(Aviso a) { Ask("aviso", () => Fontes.AbrirAsync(a)); }
        private void AllGone_Click(object sender, RoutedEventArgs e) { PutAway(_last.ToArray()); CloseAll(); }
        private async void PutAway(params Aviso[] all)
        {
            _menu = null; _away.AddRange(all); _drawn = null; Draw(_last);   // gone at once
            foreach (Aviso a in all) try { await Fontes.TirarAsync(a); } catch (Exception x) { App.Note("tirar: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            await LookAsync();
        }

        // ---- the Stream ----

        private string _cover;
        private async void Song1(Toca t)
        {
            bool had = _song != null; _song = t; Player.Visibility = t != null && !Watching && (_film == null || t.Anda) ? Visibility.Visible : Visibility.Collapsed; if (t != null && t.Anda && !Watching) Film1(null); if (had != (t != null)) _drawn = null; if (t == null) { _cover = null; return; }
            Song.Text = t.Titulo; Singer.Text = t.Dura > 0 ? t.Quem : (string.IsNullOrEmpty(t.Quem) ? string.Empty : t.Quem + ", ") + T("em direto", "live"); Play.Content = t.Anda ? "\uE769" : "\uE768"; Named(Play, t.Anda ? T("pausa", "pause") : T("tocar", "play")); Progress();
            string key = t.Capa + t.Titulo; if (key == _cover) return; _cover = key; Cover.ImageSource = null; if (string.IsNullOrEmpty(t.Capa)) return;
            ImageSource s = await Fontes.CapaAsync(t.Capa); if (_cover == key) { Cover.ImageSource = s; if (s == null) _cover = null; }
        }
        private void Progress() { BarScale.ScaleX = _song.Dura > 0 ? Math.Min(1, _song.Vai / _song.Dura) : 0; }
        private async Task MusicAsync(string what) { try { Song1(await Fontes.MusicaAsync(what)); await Task.Delay(700); Song1(await Fontes.MusicaAsync("estado")); } catch (Exception x) { App.Note("musica: " + x.GetType().Name); } }
        private async void Play_Click(object sender, RoutedEventArgs e) { if (_slid) return; await MusicAsync("tocar"); }
        private async void Prev_Click(object sender, RoutedEventArgs e) { if (_slid) return; await MusicAsync("anterior"); }
        private async void Next_Click(object sender, RoutedEventArgs e) { if (_slid) return; await MusicAsync("seguinte"); }

        // ---- out ----

        private void Ask(string why, Func<Task<bool>> then) { if (!App.Open(why, then)) { _asked = false; Move(0, 1, 1, Home); if (!App.AsLock) Hint.Text = T("aqui não bloqueia nada", "nothing is locked here"); } }
        private void Face_Moved(object sender, ManipulationDeltaRoutedEventArgs e)
        {
            if (_asked) return;   // on its way already
            if (_move != null) { double y = Slide.Y; Halt(); Place(y); }   // taken by the finger where it is
            _sliding = true; _slidAt = DateTime.UtcNow; if (Math.Abs(e.Cumulative.Translation.Y) > 8) _slid = true; Flat(true); Place(Math.Min(0, Slide.Y + e.Delta.Translation.Y)); Face1.Opacity = Veil.Opacity = 1;
        }
        private void Face_Inertia(object sender, ManipulationInertiaStartingRoutedEventArgs e)
        {
            e.TranslationBehavior.DesiredDeceleration = Slow; double v = Math.Min(0, e.Velocities.Linear.Y);
            // decided when the finger leaves, by where the throw would end: waiting for it to stop is a delay that is felt
            if (e.Velocities.Linear.Y < .3 && Slide.Y - v * v / (2 * Slow) < -90) Up();
        }
        private const double Slow = .02;
        private bool _sliding, _slid;   // the face is under a finger; this touch became a slide, so the button it began on was not touched
        private async void Up()
        {
            if (_asked) return; _asked = true; int n = ++_ups;
            // the movement first: asking the system takes this thread for a moment, and that was felt as the finger left
            try { Move(-Root.ActualHeight, 1, 1, Away); await DrawnAsync(); } catch (Exception x) { App.Note("subir: " + x.GetType().Name); } if (n != _ups) return; Ask("deslizar", null); if (!_asked) return; await Task.Delay(1500);
            // a refused or slow unlock leaves the face where it can be slid again
            if (n == _ups && _asked && !_leaving) { App.Renew(); _asked = false; Move(0, 1, 1, Home); }
        }
        private void Face_Done(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            _sliding = false;
            double v = Math.Min(0, e.Velocities.Linear.Y);   // from a notice there is no throw before this
            if (e.Velocities.Linear.Y < .3 && Math.Min(Slide.Y, e.Cumulative.Translation.Y) - v * v / (2 * Slow) < -90) Up();
            if (_asked) return;   // on its way: it does not come back down
            if (_drawn == null) try { Draw(_last); } catch (Exception x) { App.Note("desenhar: " + x.GetType().Name); }   // after the decision: a notice that fails must not cost the unlock
            Move(0, 1, 1, Home);
        }

        // ---- the torch ----

        private readonly Rocka.Lanterna _lamp = new Rocka.Lanterna();
        private async Task<string> LightAsync()
        {
            _lamp.Nota = App.Note; _lamp.Apagou = Dark; Rocka.Lanterna.Fim f = await _lamp.MudarAsync(Root); App.Note("lanterna: " + f + (App.AsLock ? ", no bloqueio" : ", na app")); if (_lamp.Acesa && !Window.Current.Visible) { Dark(); return string.Empty; }
            Torch.Background = _lamp.Acesa ? Accent : new SolidColorBrush(Colors.Transparent); Torch.Foreground = Tint(_lamp.Acesa ? "NaCor" : "Tinta");
            switch (f)
            {
                case Rocka.Lanterna.Fim.Acesa: return T("Lanterna acesa.", "The torch is on.");
                case Rocka.Lanterna.Fim.Apagada: return T("Lanterna apagada.", "The torch is off.");
                case Rocka.Lanterna.Fim.SemLuz: return T("Este telemóvel não deixa as apps acender a lanterna.", "This phone does not let apps light the torch.");
                case Rocka.Lanterna.Fim.SemLicenca: return T("Abre o Latch na lista e experimenta a lanterna lá, uma vez.", "Open Latch from the list and try the torch there once.");
                default: return T("A lanterna não acendeu.", "The torch did not light.");
            }
        }
        private static Brush Accent { get { return (Brush)Application.Current.Resources["SystemControlBackgroundAccentBrush"]; } }
        private void Dark() { _lamp.Apagar(); Torch.Background = new SolidColorBrush(Colors.Transparent); Torch.Foreground = Tint("Tinta"); }
        private async void Torch_Click(object sender, RoutedEventArgs e)
        {
            if (_slid) return;
            string s = await LightAsync(); if (!_lamp.Acesa && s.Length > 0) { Hint.Text = s; await Task.Delay(4000); if (Hint.Text != s) return; }
            Hint.Text = T("deslizar para abrir", "slide up to open");
        }
        /// <summary>The app is being put to sleep: the camera behind the torch is let go before.</summary>
        internal async Task SleepAsync() { Dark(); await Task.WhenAny(_lamp.Fechada, Task.Delay(2500)); }
        private async void OptTorch_Click(object sender, RoutedEventArgs e) { OptSay.Text = await LightAsync(); LogText.Text = App.Notes(); }

        // ---- the pen: a finger writes; nothing written before can be read from here ----

        private readonly Dictionary<uint, Polyline> _lines = new Dictionary<uint, Polyline>(); private Color _ink = Color.FromArgb(255, 255, 226, 89); private bool _saving;
        private void Colour(Color c)
        {
            Button b = new Button { Style = (Style)Resources["Tecla"], Width = 48, Content = new Border { Width = 26, Height = 26, Background = new SolidColorBrush(c), BorderBrush = new SolidColorBrush(Colors.White), BorderThickness = new Thickness(c == _ink ? 3 : 0) } }; Named(b, T("cor ", "colour ") + (Colours.Children.Count + 1));
            b.Click += (s, e) => { _ink = c; foreach (Button o in Colours.Children.OfType<Button>()) ((Border)o.Content).BorderThickness = new Thickness(o == b ? 3 : 0); }; Colours.Children.Add(b);
        }
        private void Pen_Click(object sender, RoutedEventArgs e) { if (sender != null && _slid) return; Enter(PenPanel); }
        private void Ink_Down(object sender, PointerRoutedEventArgs e)
        {
            _stroke = DateTime.UtcNow; if (_saving) return; Windows.Foundation.Point p = e.GetCurrentPoint(Ink).Position; Polyline l = Stroke(_ink);
            l.Points.Add(p); l.Points.Add(new Windows.Foundation.Point(p.X + .5, p.Y)); _lines[e.Pointer.PointerId] = l; Ink.Children.Add(l); Ink.CapturePointer(e.Pointer); e.Handled = true;
        }
        private void Ink_Move(object sender, PointerRoutedEventArgs e)
        {
            Polyline l; if (!_lines.TryGetValue(e.Pointer.PointerId, out l)) return; App.Touched();
            foreach (Windows.UI.Input.PointerPoint p in e.GetIntermediatePoints(Ink).Reverse()) { Windows.Foundation.Point q = p.Position; q.Y = Math.Max(0, Math.Min(q.Y, Ink.ActualHeight)); l.Points.Add(q); } e.Handled = true;
        }
        private void Ink_Up(object sender, PointerRoutedEventArgs e) { if (_lines.Remove(e.Pointer.PointerId)) Keep(); }

        /// <summary>Something is written and not saved or sent yet, or a video is being watched: the lock does not open by itself.</summary>
        internal bool Writing { get { return Answering || Watching || PenPanel.Visibility == Visibility.Visible && Ink.Children.Count > 0 && (DateTime.UtcNow - _stroke).TotalSeconds < 60; } }
        private DateTime _stroke; private string _name;
        // kept at every stroke, in this app only: an unlock or the system may end the lock while the person writes
        private static readonly string Draft = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "tinta.txt");
        private void Keep()
        {
            try
            {
                if (Ink.Children.Count == 0) { System.IO.File.Delete(Draft); return; }
                CultureInfo i = CultureInfo.InvariantCulture; System.IO.File.WriteAllLines(Draft, Ink.Children.OfType<Polyline>().Select(l => { Color c = ((SolidColorBrush)l.Stroke).Color; return c.R + " " + c.G + " " + c.B + " " + string.Join(" ", l.Points.Select(p => p.X.ToString("0.#", i) + " " + p.Y.ToString("0.#", i))); }));
            }
            catch (Exception x) { App.Note("tinta: " + x.GetType().Name); }
        }
        private void Restore()
        {
            try
            {
                if (!System.IO.File.Exists(Draft)) return;
                foreach (string s in System.IO.File.ReadAllLines(Draft))
                {
                    double[] v = s.Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray(); if (v.Length < 7) continue;
                    Polyline l = Stroke(Color.FromArgb(255, (byte)v[0], (byte)v[1], (byte)v[2])); for (int n = 3; n + 1 < v.Length; n += 2) l.Points.Add(new Windows.Foundation.Point(v[n], v[n + 1])); Ink.Children.Add(l);
                }
            }
            catch (Exception x) { App.Note("tinta: " + x.GetType().Name); }
        }
        private static Polyline Stroke(Color c) { return new Polyline { Stroke = new SolidColorBrush(c), StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }; }
        private void Undo_Click(object sender, RoutedEventArgs e) { if (!_saving && Ink.Children.Count > 0) { Ink.Children.RemoveAt(Ink.Children.Count - 1); Keep(); } }
        private void Throw_Click(object sender, RoutedEventArgs e) { if (_saving) return; _name = null; Ink.Children.Clear(); Keep(); PenPanel.Visibility = Visibility.Collapsed; }
        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_saving) return; if (Ink.Children.Count == 0) { PenPanel.Visibility = Visibility.Collapsed; return; }
            _saving = true; try { Task save = Fontes.GuardarAsync(Paper, _name ?? (_name = "escrita-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())); if (await Task.WhenAny(save, Task.Delay(5000)) != save) throw new TimeoutException(); await save; App.Note("escrita guardada"); _name = null; Ink.Children.Clear(); Keep(); PenPanel.Visibility = Visibility.Collapsed; Hint.Text = T("guardado nas Notas", "saved in Notes"); }
            catch (Exception x) { App.Note("escrita: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); Save.Content = T("não ficou, tenta outra vez", "not saved, try again"); return; }
            finally { _saving = false; }
            Save.Content = T("guardar nas Notas", "save in Notes"); await Task.Delay(4000); Hint.Text = T("deslizar para abrir", "slide up to open");
        }

        // ---- the Aura ----

        private void Say(string s) { Button b = new Button { Style = (Style)Resources["Frase"], Content = s, Margin = new Thickness(0, 0, 8, 8) }; b.Click += async (o, e) => await AnswerAsync(s, false); Quick.Children.Add(b); }
        private void Aura_Click(object sender, RoutedEventArgs e) { if (sender != null && _slid) return; Asked.Text = T("Diz ou toca.", "Say it or tap."); Answer.Text = T("Digo-te o tempo e o teu dia, acendo a lanterna, comando a música e aponto notas (“aponta comprar pão”).", "The weather, your day, the torch, the music, and notes (“note buy bread”)."); Enter(AuraPanel); }
        private void AuraClose_Click(object sender, RoutedEventArgs e) { CloseAura(); }
        private void CloseAura() { AuraPanel.Visibility = Visibility.Collapsed; Hush(); }
        private void Hush() { try { Voice.Stop(); } catch (Exception) { } Fala2.Parar(); }
        private async void Mic_Click(object sender, RoutedEventArgs e)
        {
            if (_asking) { Hush(); return; } _asking = true; Mic.Content = T("a ouvir…", "listening…"); try { Voice.Stop(); } catch (Exception) { }
            try { string said = await Fala2.OuvirAsync(); if (AuraPanel.Visibility != Visibility.Visible) return; if (said.Length == 0) Answer.Text = T("Não ouvi nada.", "I heard nothing."); else await AnswerAsync(said, true); }
            catch (Exception x) { App.Note("voz: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); Answer.Text = Fala2.Porque(x); }
            finally { _asking = false; Mic.Content = T("falar", "speak"); }
        }
        private async Task AnswerAsync(string q, bool aloud)
        {
            string text, a; Asked.Text = "“" + q + "”"; Pedido p = Fala.Entender(q, out text);
            switch (p)
            {
                case Pedido.Horas: a = T("São ", "It is ") + DateTime.Now.ToString("HH:mm") + "."; break;
                case Pedido.Tempo: { string[] w = Nucleo.Tempo(Fontes.DaAura(3)); a = w == null ? T("Não tenho o tempo de hoje. Abre a Aura uma vez para o ir buscar.", "I do not have today's weather. Open the Aura once to fetch it.") : w[0] + ", " + w[1] + "." + (w[2].Length > 0 ? T(" Leva guarda-chuva: ", " Take an umbrella: ") + w[2] + "%." : string.Empty); break; }
                case Pedido.Dia: { string m = Fontes.DaAura(1); a = !Fontes.Opcao("agenda") ? T("O teu dia só aparece aqui se o deixares, nas opções do Latch.", "Your day shows here only if you allow it, in Latch's options.") : m.Length > 0 ? m : T("Não tenho nada marcado que saiba dizer.", "Nothing booked that I know of."); break; }
                case Pedido.Lanterna: a = await LightAsync(); break;
                case Pedido.Tocar: case Pedido.Seguinte: case Pedido.Anterior: if (_song == null) a = T("Não há nada a tocar no Stream.", "Nothing is playing in Stream."); else { await MusicAsync(p == Pedido.Tocar ? "tocar" : p == Pedido.Seguinte ? "seguinte" : "anterior"); a = _song == null ? T("Parou.", "Stopped.") : _song.Titulo; } break;
                case Pedido.Nota: { ValueSet r = await Fontes.PedirAsync("Notas", "rocka.notas", new ValueSet { { "do", "guardar" }, { "texto", text } }); object ok; a = r != null && r.TryGetValue("ok", out ok) && ok is bool && (bool)ok ? T("Apontado nas Notas.", "Kept in Notes.") : T("Não consegui guardar. Tens as Notas instaladas?", "I could not save it. Is Notes installed?"); break; }
                default: Answer.Text = T("Desbloqueia e eu respondo.", "Unlock and I will answer."); Ask("aura", () => Windows.System.Launcher.LaunchUriAsync(new Uri(Nucleo.Pergunta(q))).AsTask()); return;
            }
            Answer.Text = a; if (aloud) try { await Fala2.DizerAsync(Voice, a); } catch (Exception x) { App.Note("dizer: " + x.GetType().Name); }
        }

        // ---- opened from the list ----

        private bool _set;
        private void ShowOptions()
        {
            Options.Visibility = Visibility.Visible; LogText.Text = App.Notes(); if (_set) { OptProof.IsOn = App.Proof; return; } _set = true; OptHead.Text = "Latch"; OptSay.Text = T("O nosso ecrã de bloqueio. Aqui escolhes o que ele mostra com o telemóvel bloqueado.", "Our lock screen. Choose what it shows while the phone is locked.");
            Switch(OptText, T("mostrar quem escreve e o quê", "show who writes and what"), "texto"); Switch(OptReply, T("responder às mensagens daqui", "answer messages from here"), "responder"); Switch(OptFilm, T("continuar aqui o vídeo do Loop", "go on here with Loop's video"), "video"); Switch(OptMeet, T("mostrar o próximo compromisso", "show the next appointment"), "agenda"); Switch(OptPhone, T("contar os avisos das outras apps", "count the other apps' notifications"), "telemovel"); Switch(OptNight, T("escurecer das 22h às 7h", "darker from 22:00 to 7:00"), "noite"); Switch(OptHome, T("abrir a Casa ao desbloquear", "open Casa when unlocking"), "casa"); Switch(OptProof, T("prova: abrir sozinho a cada 20 segundos", "proof: open by itself every 20 seconds"), null);
            // nobody is answered without a name: the one asks for the other
            OptReply.Toggled += (s, e) => { if (OptReply.IsOn) { OptText.IsOn = true; OptSay.Text = T("Quem pegar no telemóvel bloqueado também pode responder por ti.", "Whoever holds the locked phone can answer in your name too."); } }; OptText.Toggled += (s, e) => { if (!OptText.IsOn) OptReply.IsOn = false; };
            OptPhone.Toggled += async (s, e) => { if (OptPhone.IsOn && !await Fontes.PedirAvisosAsync()) { OptPhone.IsOn = false; OptSay.Text = T("O telemóvel não deixou ler os avisos das outras apps.", "The phone does not let the other apps' notifications be read."); } };
            OptHome.Toggled += async (s, e) => { if (Inicio.Source == null) { var go = HomeAsync(); } if (!OptHome.IsOn) return; if (await Fontes.TemCasaAsync()) OptSay.Text = T("Quando deslizas para abrir, aparece a Casa. Vê-se por baixo enquanto deslizas, com os mosaicos mas sem mensagens, números nem as últimas apps abertas. A app que estava aberta fica por trás dela.", "When you slide to open, Casa appears. It is seen underneath as you slide, with its tiles but no messages, counts or last apps opened. The app that was open stays behind it."); else { OptHome.IsOn = false; OptSay.Text = T("A Casa não está neste telemóvel. Instala-a primeiro.", "Casa is not on this phone. Install it first."); } };
            OptVoice.Content = T("experimentar a voz", "try the voice"); OptTorch.Content = T("experimentar a lanterna", "try the torch"); OptSee.Content = T("ver o ecrã", "see the screen"); OptWall.Content = T("pôr este fundo também no Windows", "use Latch's picture in Windows");
        }
        private void Switch(ToggleSwitch t, string name, string key) { t.Header = name; t.IsOn = key == null ? App.Proof : Fontes.Opcao(key); t.Toggled += (s, e) => { if (key == null) App.Proof = t.IsOn; else { Fontes.Opcao(key, t.IsOn); Forget(); } }; }
        private void OptSee_Click(object sender, RoutedEventArgs e) { Options.Visibility = Visibility.Collapsed; _count = 0; Tick(); }
        // the lock picture of Windows becomes ours, only when asked: then both are the same at the unlock
        private async void OptWall_Click(object sender, RoutedEventArgs e)
        {
            string say;
            try
            {
                var f = await (await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Fundo.jpg"))).CopyAsync(Windows.Storage.ApplicationData.Current.LocalFolder, "bloqueio.jpg", Windows.Storage.NameCollisionOption.GenerateUniqueName);
                bool ok = Windows.System.UserProfile.UserProfilePersonalizationSettings.IsSupported() && await Windows.System.UserProfile.UserProfilePersonalizationSettings.Current.TrySetLockScreenImageAsync(f);
                say = ok ? T("Fundo posto. Para mudar: Definições, ecrã de bloqueio.", "Picture set. To change it: Settings, lock screen.") : T("O telemóvel não deixou mudar o fundo.", "The phone does not let the picture be changed."); App.Note("fundo: " + ok); if (ok) Picture();
                // the one of before goes only once the new one is taken; the refused one goes too
                foreach (var o in await Windows.Storage.ApplicationData.Current.LocalFolder.GetFilesAsync()) if (o.Name.StartsWith("bloqueio", StringComparison.Ordinal) && ok != (o.Name == f.Name) && (ok || o.Name == f.Name)) try { await o.DeleteAsync(); } catch (Exception) { }
            }
            catch (Exception x) { App.Note("fundo: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); say = T("O telemóvel não deixou mudar o fundo.", "The phone does not let the picture be changed."); }
            OptSay.Text = say;
        }
        private void StartNames() { bool has = Inicio.Source != null; OptStart.Content = has ? T("trocar a captura do ecrã inicial", "change the Start screenshot") : T("escolher captura do ecrã inicial", "choose a Start screenshot"); OptStartGone.Content = T("tirar a captura do ecrã inicial", "remove the Start screenshot"); OptStartGone.Visibility = has ? Visibility.Visible : Visibility.Collapsed; }
        private async void OptStart_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var p = new Windows.Storage.Pickers.FileOpenPicker { ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail, SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary }; foreach (string x in new[] { ".png", ".jpg", ".jpeg" }) p.FileTypeFilter.Add(x);
                StorageFile f = await p.PickSingleFileAsync(); if (f == null) return; App.FromList(); ShowOptions();   // the picker hid the window: this is still the app, not the lock
                using (var s = await f.OpenReadAsync()) await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(s);   // a file that is no picture stops here, and the one of before stays
                await f.CopyAsync(ApplicationData.Current.LocalFolder, Under, NameCollisionOption.ReplaceExisting); await UnderAsync(true);
                OptSay.Text = Inicio.Source != null ? T("Feito. Aparece por baixo quando deslizas para abrir.", "Done. It appears underneath as you slide to open.") : T("Não consegui abrir essa imagem.", "That picture could not be opened.");
            }
            catch (Exception x) { App.Note("inicio: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); OptSay.Text = T("Não consegui abrir essa imagem.", "That picture could not be opened."); }
        }
        private async void OptStartGone_Click(object sender, RoutedEventArgs e)
        {
            try { var f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(Under); if (f != null) await f.DeleteAsync(); } catch (Exception x) { App.Note("inicio: " + x.GetType().Name); }
            await UnderAsync(true);
        }
        private void OptVoice_Click(object sender, RoutedEventArgs e) { Options.Visibility = Visibility.Collapsed; Aura_Click(null, null); Mic_Click(null, null); }
#if DEBUG
        private static Task<Rocka.VideoAgora> FilmAsync() { return Fontes.Demo ? Task.FromResult(System.IO.File.Exists(System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "video.demo")) ? new Rocka.VideoAgora { Id = "aqz-KE-bpKQ", Titulo = "Big Buck Bunny", Segundo = 40 } : null) : Rocka.VideoAgora.LerAsync(); }
        internal void Shot(string which) { Picture(); Options.Visibility = Visibility.Collapsed; if (which == "casa") { Face1.Visibility = Glass.Visibility = Visibility.Collapsed; Grow.ScaleX = Grow.ScaleY = 1; Dusk.Opacity = 0; } if (which == "pen") Pen_Click(null, null); if (which == "aura") { Aura_Click(null, null); Later(); } Snap(which); }
        // the whole way to the other app, on a PC where it has no account: "Nao" is the right answer
        internal async void Shut() { FilmClose_Click(null, null); await Task.Delay(300); App.Note("prova: janela " + Film.Visibility + ", aceso " + (_lit != null)); }
        // empty words: the Shutter answers "nao" without asking Instagram anything
        internal async void WayGram() { Fontes.Opcao("demo", false); Ida r = await Fontes.ResponderAsync(new Conversa { App = "gram", Pela = "Ping", Id = "0", Nome = "x", Diz = "" }, string.Empty); App.Note("prova: servico gram " + r); }
        internal async void Way() { System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); Fontes.Opcao("demo", false); Ida r = await Fontes.ResponderAsync(new Conversa { App = "zap", Pela = "Relay", Id = "0@demo", Nome = "x", Diz = "" }, "prova"); App.Note("prova: servico " + r + " em " + w.ElapsedMilliseconds + " ms"); }
        private async void Later() { await Task.Delay(1500); await AnswerAsync("o tempo", false); }
        private async void Snap(string which)
        {
            Root.Width = 360; Root.Height = 640; Quick.ItemWidth = 164; await Task.Delay(which == "pen" ? 800 : 3000);
            if (which == "pen") { Polyline l = new Polyline { Stroke = new SolidColorBrush(_ink), StrokeThickness = 4 }; for (int i = 0; i < 260; i += 4) l.Points.Add(new Windows.Foundation.Point(40 + i, 120 + 30 * Math.Sin(i / 14.0))); Ink.Children.Add(l); await Task.Delay(500); }
            if (which == "reply") { ShowReply(_last.First(a => a.Conversas.Count > 0).Conversas.ToArray()); foreach (string s in new[] { "Agora não posso.", "Já foi?", "Sim." })
                { Fill(s); await Task.Delay(300); App.Note("prova: enviar " + Send.IsEnabled + (Send.IsEnabled ? string.Empty : " MAL")); Send_Click(null, null); bool stop = !Send.IsEnabled && !Box.IsEnabled; await Task.Delay(1800); App.Note("prova: parado " + stop + ", ficou " + Box.Text.Length + ", " + ReplyNote.Text); if (ReplyPanel.Visibility == Visibility.Visible) await Task.Delay(1500); if (ReplyPanel.Visibility == Visibility.Collapsed) { App.Note("prova: fechou"); ShowReply(_last.First(a => a.Conversas.Count > 0).Conversas.ToArray()); } }
                Fill("a meio"); CloseReply(); ShowReply(_last.First(a => a.Conversas.Count > 0).Conversas.ToArray()); App.Note("prova: rascunho " + (Box.Text == "a meio") + ", escreve " + Writing); Forget(); App.Note("prova: apagado " + (ReplyPanel.Visibility == Visibility.Collapsed && ReplyTo.Text.Length == 0)); await LookAsync(); ShowReply(_last.First(a => a.Conversas.Count > 0).Conversas.ToArray()); await Task.Delay(400); }
            if (which == "film") { FilmGo_Click(null, null); await Task.Delay(20000); }
            if (which == "all") AllPanel.Visibility = Visibility.Visible;
            if (which == "menu") { Menu(_last.Last(a => a.Conversas.Count > 0).Chave); await Task.Delay(400); }
            if (which == "list") { App.Note("prova: avisos " + _last.Count + ", altura " + NewsScroll.ActualHeight + " de " + NewsScroll.ExtentHeight); NewsScroll.ChangeView(null, NewsScroll.ScrollableHeight, null, true); await Task.Delay(400); }
            if (which == "options") ShowOptions(); await Task.Delay(400);
            RenderTargetBitmap r = new RenderTargetBitmap(); await r.RenderAsync(Root); var p = await r.GetPixelsAsync(); byte[] px = new byte[p.Length]; using (var d = Windows.Storage.Streams.DataReader.FromBuffer(p)) d.ReadBytes(px);
            var f = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync("shot-" + which + ".png", Windows.Storage.CreationCollisionOption.ReplaceExisting);
            using (var s = await f.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite)) { var e = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, s); e.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore, (uint)r.PixelWidth, (uint)r.PixelHeight, 96, 96, px); await e.FlushAsync(); }
            if (which == "pen") Save_Click(null, null);
        }
#else
        private static Task<Rocka.VideoAgora> FilmAsync() { return Rocka.VideoAgora.LerAsync(); }
#endif
    }
}

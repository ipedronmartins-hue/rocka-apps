using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Trinco;
using Windows.ApplicationModel.AppService;
using Windows.Devices.Radios;
using Windows.Foundation.Collections;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;

namespace Casa
{
    /// <summary>
    /// The action center of the home (docs/shell-plano.md): what is touched most, what plays, what is new, with the gestures of the lock:
    /// to the right it opens, to the left it goes away, here and on the lock.
    /// </summary>
    public sealed partial class Centro : UserControl
    {
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        private readonly Rocka.Lanterna _lamp = new Rocka.Lanterna(); private readonly Dictionary<RadioKind, Radio> _radios = new Dictionary<RadioKind, Radio>();
        private readonly Button _wifi, _bt, _torch, _fly, _dark; private bool _asked, _busy, _held; private string _drawn;
        /// <summary>Asked to look again, after something was put away; and to go to the page of the other quick settings.</summary>
        internal Func<Task> Outra = () => Task.FromResult(0); internal Action Mais = () => { };
        internal bool Aberto { get; private set; }

        public Centro()
        {
            this.InitializeComponent();
            _wifi = Add(0, "\uE701", "Wi-Fi", () => RadioAsync(RadioKind.WiFi, "ms-settings:network-wifi")); _bt = Add(1, "\uE702", "Bluetooth", () => RadioAsync(RadioKind.Bluetooth, "ms-settings:bluetooth"));
            _torch = Add(2, "\uE754", T("Lanterna", "Torch"), TorchAsync); _fly = Add(3, "\uE709", T("Modo voo", "Airplane"), () => SettingsAsync("ms-settings:network-airplanemode")); Add(4, "\uE706", T("Brilho", "Brightness"), () => SettingsAsync("ms-settings:display"));
            _dark = Add(5, "\uE793", T("Tema escuro", "Dark theme"), () => { Rocka.Ui.Aparencia.Mudar(Rocka.Ui.Aparencia.Escuro ? Rocka.Ui.Aparencia.TemaClaro : Rocka.Ui.Aparencia.TemaEscuro, Rocka.Ui.Aparencia.Fundo, Rocka.Ui.Aparencia.Veu); return Task.FromResult(string.Empty); }); On(_dark, Rocka.Ui.Aparencia.Escuro);
            NewsHead.Text = T("Por ler", "Unread"); ClearButton.Content = T("tirar todos", "clear all"); Empty.Text = T("Está tudo visto.", "All seen.");
            AutomationProperties.SetName(MoreButton, T("mais definições", "more settings")); AutomationProperties.SetName(CloseButton, T("fechar", "close")); AutomationProperties.SetName(NextButton, T("seguinte", "next"));
            PlayButton.Foreground = Send.Foreground = MainPage.OnAccent;
            _lamp.Apagou = () => { On(_torch, false); LuzMudou?.Invoke(); };
        }

        internal async void Abrir()
        {
            if (Aberto) return; Aberto = true; Say1(null); Visibility = Visibility.Visible; Charge(); Useful(); Desenhar(); Lost(); if (_tell != null) { Say1(_tell); _tell = null; }
            Move(-Math.Max(400, ((FrameworkElement)Parent).ActualHeight), 0, null);
            await Task.WhenAll(RadiosAsync(), MusicAsync("estado"));
        }
        internal void Fechar(bool now = false)
        {
            if (!Aberto) return; Done(); Aberto = false;
            if (now) { Visibility = Visibility.Collapsed; return; }
            Move(0, -ActualHeight, () => { if (!Aberto) Visibility = Visibility.Collapsed; });
        }
        /// <summary>The screen went off with a finger on a card: its end may never come, and a list held would stay as it is for days.</summary>
        internal void Largar() { if (!_held) return; _held = false; _rows.Clear(); Rows.Children.Clear(); _drawn = null; Desenhar(); }
        private void Move(double from, double to, Action then)
        {
            DoubleAnimation a = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(180), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Storyboard.SetTarget(a, Slide); Storyboard.SetTargetProperty(a, "Y"); Storyboard s = new Storyboard(); s.Children.Add(a); if (then != null) s.Completed += (x, y) => then(); s.Begin();
        }
        private void Close_Click(object sender, RoutedEventArgs e) { Voltar(); }
        private void Close_Moved(object sender, ManipulationCompletedRoutedEventArgs e) { if (e.Cumulative.Translation.Y < -20) Fechar(); }
        private void Say1(string s) { Say.Text = s ?? string.Empty; Say.Visibility = Say.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

        // ---- the six ----

        private Button Add(int n, string glyph, string name, Func<Task<string>> what)
        {
            // the sign and its name side by side: a target the thumb does not miss
            TextBlock t = new TextBlock { Text = name, FontFamily = new FontFamily("Segoe UI"), FontWeight = Windows.UI.Text.FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(46, 0, 6, 1) }; TextBlock sign = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(15, 0, 0, 0) }; Grid g = new Grid(); g.Children.Add(sign); g.Children.Add(t);
            Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = g, Tag = t, Margin = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch }; Grid.SetColumn(b, n % 2); Grid.SetRow(b, n / 2); Quick.Children.Add(b);
            b.Click += async (s, e) => { if (_busy && b != _torch) return; _busy = true; try { Say1(await what()); } catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "quick"); Say1(Rocka.Falhas.Say(ex)); } finally { _busy = false; } };
            On(b, false); return b;
        }
        private static void On(Button b, bool on)
        {
            TextBlock t = (TextBlock)b.Tag; b.Background = on ? Accent : MainPage.Named("CasaKey"); Brush ink = on ? MainPage.OnAccent : MainPage.Named("RkInk"); foreach (TextBlock x in ((Grid)b.Content).Children.OfType<TextBlock>()) x.Foreground = ink;
            AutomationProperties.SetName(b, t.Text + (on ? T(", ligado", ", on") : string.Empty));
        }
        private static Brush Accent { get { return (Brush)Application.Current.Resources["SystemControlBackgroundAccentBrush"]; } }
        internal void Cores() { PlayButton.Foreground = Send.Foreground = MainPage.OnAccent; foreach (Button b in Quick.Children) On(b, b == _torch ? _lamp.Acesa : b == _dark ? Rocka.Ui.Aparencia.Escuro : b == _wifi ? IsOn(RadioKind.WiFi) : b == _bt && IsOn(RadioKind.Bluetooth)); _drawn = null; _tools = null; if (Aberto) { Useful(); Desenhar(); } }

        // where the phone answers, the squares show how it is; where it does not, they are doors to the settings
        private async Task RadiosAsync()
        {
            if (!_asked) { _asked = true; try { if (await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed) foreach (Radio r in await Radio.GetRadiosAsync()) _radios[r.Kind] = r; } catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "radios"); } }
            Show();
        }
        private void Show() { On(_wifi, IsOn(RadioKind.WiFi)); On(_bt, IsOn(RadioKind.Bluetooth)); }
        private bool IsOn(RadioKind k) { Radio r; try { return _radios.TryGetValue(k, out r) && r.State == RadioState.On; } catch (Exception) { return false; } }
        private async Task<string> RadioAsync(RadioKind kind, string settings)
        {
            Radio r; if (!_radios.TryGetValue(kind, out r)) return await SettingsAsync(settings);
            Task<RadioAccessStatus> set = r.SetStateAsync(r.State == RadioState.On ? RadioState.Off : RadioState.On).AsTask(); if (await Task.WhenAny(set, Task.Delay(6000)) != set || set.Result != RadioAccessStatus.Allowed) return await SettingsAsync(settings);
            await Task.Delay(400); Show(); return string.Empty;
        }
        internal static async Task<string> SettingsAsync(string address) { try { return await Launcher.LaunchUriAsync(new Uri(address)) ? string.Empty : T("O telemóvel não abriu.", "The phone did not open it."); } catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "settings"); return Rocka.Falhas.Say(ex); } }

        internal bool Luz { get { return _lamp.Acesa; } } internal event Action LuzMudou;
        private Task<string> TorchAsync() { return TorchAsync(Root); }
        /// <summary>On something that is seen: the camera behind the light wants it.</summary>
        internal async Task<string> TorchAsync(Panel on)
        {
            Rocka.Lanterna.Fim f = await _lamp.MudarAsync(on); if (_lamp.Acesa && !Window.Current.Visible) _lamp.Apagar(); On(_torch, _lamp.Acesa); LuzMudou?.Invoke();
            switch (f)
            {
                case Rocka.Lanterna.Fim.SemLuz: return T("Este telemóvel não deixa as apps acender a lanterna.", "This phone does not let apps light the torch.");
                case Rocka.Lanterna.Fim.SemLicenca: return T("O telemóvel não deu autorização para a lanterna. Podes mudá-la nas Definições, em Privacidade, Câmara.", "The phone did not allow the torch. You can change it in Settings, Privacy, Camera.");
                case Rocka.Lanterna.Fim.Falhou: return T("A lanterna não acendeu.", "The torch did not light.");
                default: return string.Empty;
            }
        }
        /// <summary>The app leaves the front: the light, and the camera behind it, are given back.</summary>
        internal async Task DormirAsync() { _lamp.Apagar(); On(_torch, false); LuzMudou?.Invoke(); await Task.WhenAny(_lamp.Fechada, Task.Delay(2500)); }

        // ---- the apps worth a touch from anywhere ----

        private string _tools;
        internal static readonly string[] Uteis = { "notas", "@Rocka.Camara_dq4cmwdyh1fdt!0", "codigos", "passar", "calculadora", "alarme", "ferramentas", "cofre" };
        /// <summary>Asked by the page, which knows what is on the phone.</summary>
        internal Func<string, bool> Ca = k => true;
        private void Useful()
        {
            List<Coisa> l = Uteis.Where(k => Ca(k)).Select(Coisas.De).Where(c => c != null).Take(5).ToList(); string now = string.Join(",", l.Select(c => c.Chave)); if (now == _tools) return; _tools = now;
            Tools.Children.Clear(); Tools.ColumnDefinitions.Clear();
            foreach (Coisa c in l)
            {
                StackPanel p = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; p.Children.Add(new Image { Source = c.Icone, Width = 30, Height = 30 }); p.Children.Add(new TextBlock { Text = c.Nome, FontFamily = new FontFamily("Segoe UI"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0), Foreground = MainPage.Named("RkInk") });
                Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = p, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch }; AutomationProperties.SetName(b, c.Nome); b.Click += async (s, e) => Say1(await Coisas.AbrirAsync(c));
                Grid.SetColumn(b, Tools.ColumnDefinitions.Count); Tools.ColumnDefinitions.Add(new ColumnDefinition()); Tools.Children.Add(b);
            }
        }
        private void Charge()
        {
            try { int n = Windows.System.Power.PowerManager.RemainingChargePercent; Power.Text = n + "%"; PowerSign.Text = ((char)((Windows.System.Power.PowerManager.BatteryStatus == Windows.System.Power.BatteryStatus.Charging ? 0xE85A : 0xE850) + Math.Min(9, n / 10))).ToString(); }
            catch (Exception) { Power.Text = PowerSign.Text = string.Empty; }
        }

        // ---- the Stream ----

        /// <summary>Only when it left word that it plays: asking wakes it up.</summary>
        private async Task MusicAsync(string what)
        {
            Rocka.Resumo r = Avisos.Um("som"); if (r == null || r.Lines.Count == 0) { Player.Visibility = Visibility.Collapsed; return; }
            ValueSet a = null; object v; string song = null, who = null; bool runs = false;
#if DEBUG
            if (!Rocka.Ui.Retratos.On)
#endif
            a = await StreamAsync(what);
            if (a != null && a.TryGetValue("titulo", out v)) { song = v as string; who = a.TryGetValue("quem", out v) ? v as string : null; runs = a.TryGetValue("anda", out v) && v is bool && (bool)v; }
#if DEBUG
            if (Rocka.Ui.Retratos.On) { song = r.Lines[0]; who = r.Lines[1]; runs = true; }
#endif
            Player.Visibility = string.IsNullOrEmpty(song) ? Visibility.Collapsed : Visibility.Visible; if (Player.Visibility == Visibility.Collapsed) return;
            Song.Text = song; Singer.Text = who ?? string.Empty; Cover.Source = Coisas.Imagem("stream"); PlayButton.Content = runs ? "\uE769" : "\uE768"; AutomationProperties.SetName(PlayButton, runs ? T("pausa", "pause") : T("tocar", "play"));
        }
        private static async Task<ValueSet> StreamAsync(string what)
        {
            try
            {
                using (AppServiceConnection c = new AppServiceConnection { AppServiceName = "rocka.som", PackageFamilyName = "Rocka.Som_dq4cmwdyh1fdt" })
                {
                    // an app that hangs must not hold the home
                    Task<AppServiceConnectionStatus> o = c.OpenAsync().AsTask(); if (await Task.WhenAny(o, Task.Delay(3000)) != o || o.Result != AppServiceConnectionStatus.Success) return null;
                    Task<AppServiceResponse> a = c.SendMessageAsync(new ValueSet { { "do", what } }).AsTask(); if (await Task.WhenAny(a, Task.Delay(4000)) != a) return null;
                    return a.Result.Status == AppServiceResponseStatus.Success ? a.Result.Message : null;
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "stream"); return null; }
        }
        private async void Play_Click(object sender, RoutedEventArgs e) { await TouchAsync("tocar"); }
        private async void Next_Click(object sender, RoutedEventArgs e) { await TouchAsync("seguinte"); }
        private bool _playing;
        private async Task TouchAsync(string what) { if (_playing) return; _playing = true; try { await MusicAsync(what); await Task.Delay(700); await MusicAsync("estado"); } finally { _playing = false; } }

        // ---- what is new ----

        /// <summary>Drawn again only when something changed, and never under a finger.</summary>
        internal void Desenhar()
        {
            SystemButton.Content = Avisos.Sistema ? T("deixar de mostrar os avisos do telemóvel", "stop showing the phone's notifications") : T("mostrar também os avisos do telemóvel", "show the phone's notifications too");
            List<Aviso> l = Avisos.Lista; if (_held) { _drawn = null; return; } string now = string.Join("\n", l.Select(Sinal)); if (now == _drawn) return; _drawn = now;
            // only what changed is made again: the others keep their place, and slide when one leaves
            Dictionary<string, Tuple<string, Grid>> next = new Dictionary<string, Tuple<string, Grid>>(); int at = 0;
            foreach (Aviso a in l)
            {
                string key = a.App ?? "#" + a.Id, sig = Sinal(a) + Rocka.Ui.Aparencia.Escuro; Tuple<string, Grid> was; if (next.ContainsKey(key)) continue;
                Grid g = _rows.TryGetValue(key, out was) && was.Item1 == sig ? was.Item2 : Row(a); g.Visibility = Visibility.Visible; next[key] = Tuple.Create(sig, g);
                int spot = Rows.Children.IndexOf(g); if (spot != at) { if (spot >= 0) Rows.Children.RemoveAt(spot); Rows.Children.Insert(at, g); } at++;
            }
            while (Rows.Children.Count > at) Rows.Children.RemoveAt(at); _rows = next; Empty.Visibility = l.Count == 0 ? Visibility.Visible : Visibility.Collapsed; ClearButton.Visibility = l.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (Avisos.SistemaDisse.Length > 0) Say1(Avisos.SistemaDisse);
        }
        private Dictionary<string, Tuple<string, Grid>> _rows = new Dictionary<string, Tuple<string, Grid>>();
        // whom it can answer and what putting it away marks are of the card too, even where they are not seen
        private static string Sinal(Aviso a) { return a.Quem + "\t" + a.Que + "\t" + a.Quando + "\t" + a.Marca + "\t" + string.Join(" ", a.Conversas.Select(c => c.Id)); }
        private Grid Row(Aviso a)
        {
            FontFamily font = new FontFamily("Segoe UI"); Brush ink = MainPage.Named("RkInk"), muted = MainPage.Named("CasaMuted"); Grid g = new Grid { MinHeight = 60 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement icon = a.De != null ? MainPage.Desenho(a.De, 28) : new Image { Source = a.Icone, Width = 28, Height = 28 }; icon.VerticalAlignment = VerticalAlignment.Top; icon.Margin = new Thickness(0, 12, 0, 0); g.Children.Add(icon);
            StackPanel p = new StackPanel { Margin = new Thickness(0, 8, 8, 10) }; Grid.SetColumn(p, 1); g.Children.Add(p); p.Children.Add(new TextBlock { Text = a.Quem, FontFamily = font, FontSize = 15, FontWeight = Windows.UI.Text.FontWeights.SemiBold, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis });
            foreach (string s in a.Que.Split('\n').Take(3)) p.Children.Add(new TextBlock { Text = s, FontFamily = font, FontSize = 14, Foreground = muted, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
            TextBlock w = new TextBlock { Text = a.Quando, FontFamily = font, FontSize = 12, Foreground = muted, Margin = new Thickness(0, 10, 12, 0) }; Grid.SetColumn(w, 2); g.Children.Add(w);
            Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = g, Background = MainPage.Named("CasaCard"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.System }; AutomationProperties.SetName(b, a.Quem + ". " + a.Que + ". " + a.Quando);
            TextBlock word = new TextBlock { FontFamily = font, FontSize = 15, FontWeight = Windows.UI.Text.FontWeights.SemiBold, Foreground = MainPage.OnAccent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) }; Border under = new Border { Opacity = 0, CornerRadius = new CornerRadius(14), Child = word };
            TranslateTransform move = new TranslateTransform(); b.RenderTransform = move; Grid host = new Grid { Margin = new Thickness(0, 0, 0, 8) }; host.Children.Add(under); host.Children.Add(b); char way = ' ';
            if (a.Conversas.Count > 0)
            {
                Button r = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = "\uE97A", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18, Width = 52, Margin = new Thickness(6, 0, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Background = MainPage.Named("CasaKey") };
                Rocka.Conversa[] who = a.Conversas.ToArray(); AutomationProperties.SetName(r, T("responder no ", "answer in ") + a.De.Nome); r.Click += (s, e) => Answer(who); host.ColumnDefinitions.Add(new ColumnDefinition()); host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Grid.SetColumn(r, 1); host.Children.Add(r);
            }
            b.AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) => { if (!_held) way = ' '; }), true);
            b.Click += async (s, e) => { if (way == ' ') await OpenAsync(a); };   // a finger that moved is not a touch
            b.ManipulationDelta += (s, e) =>
            {
                double x = e.Cumulative.Translation.X; if (way == ' ') way = Deslize.Eixo(x, e.Cumulative.Translation.Y); if (way != 'x' || host.Parent == null) return;
                e.Handled = true; _held = true; move.X = x; under.Opacity = 1; under.Background = x > 0 ? Accent : new SolidColorBrush(Windows.UI.Color.FromArgb(255, 74, 82, 96)); word.Text = x > 0 ? T("abrir", "open") : T("tirar", "dismiss"); word.Foreground = x > 0 ? MainPage.OnAccent : new SolidColorBrush(Windows.UI.Colors.White); word.HorizontalAlignment = x > 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            };
            b.ManipulationCompleted += async (s, e) =>
            {
                if (way != 'x' || host.Parent == null) return; e.Handled = true; _held = false; int end = Deslize.Fim(e.Cumulative.Translation.X, e.Velocities.Linear.X, b.ActualWidth); move.X = 0; under.Opacity = 0;
                if (end > 0) await OpenAsync(a); else if (end < 0) { host.Visibility = Visibility.Collapsed; await AwayAsync(a); } else if (_drawn == null) Desenhar();
            };
            return host;
        }
        // ---- the answer: sent once, and what became of it told as it is (apps/Common/Resposta.cs) ----

        private Rocka.Conversa _to; private bool _sending; private int _talk; private string _draft, _draftOf, _tell;   // in memory only
        private Button Chip(string text, Action what) { Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = text, Height = 44, Margin = new Thickness(0, 0, 6, 6), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 14, Background = MainPage.Named("CasaKey") }; b.Click += (s, e) => { if (!_sending) what(); }; return b; }
        private void Answer(Rocka.Conversa[] who)
        {
            if (_sending) return; Whom.Children.Clear(); Phrases.Children.Clear(); Whom.ItemWidth = Phrases.ItemWidth = Math.Floor((ActualWidth - 24) / 2);
            if (who.Length > 1) foreach (Rocka.Conversa c in who) { Rocka.Conversa one = c; Button b = Chip(c.Nome, () => Pick(one)); b.Tag = c; Whom.Children.Add(b); }
            foreach (string p in new[] { T("Já te ligo.", "I will call you back."), T("Estou a caminho.", "On my way."), T("Agora não posso.", "I can't right now."), T("Sim.", "Yes.") }) { string one = p; Phrases.Children.Add(Chip(p, () => Fill(one))); }
            Send.Content = T("enviar", "send"); Box.PlaceholderText = T("escrever", "write"); AutomationProperties.SetName(Box, Box.PlaceholderText); Reply.Visibility = Visibility.Visible; Pick(who[0]);
        }
        private void Pick(Rocka.Conversa c)
        {
            _talk++; Hold(); _to = c; ReplyTo.Text = c.Nome; ReplySays.Text = c.Diz ?? string.Empty; ReplyNote.Text = T("vai pelo ", "goes through ") + c.Pela; Fill(_draftOf == c.Id ? _draft : string.Empty);
            foreach (Button b in Whom.Children.OfType<Button>()) { b.Background = b.Tag == c ? Accent : MainPage.Named("CasaKey"); b.Foreground = b.Tag == c ? MainPage.OnAccent : MainPage.Named("RkInk"); }
        }
        private void Hold() { if (_to != null && !_sending && Box.Text.Trim().Length > 0) { _draft = Box.Text; _draftOf = _to.Id; } }
        private void Fill(string s) { Box.Text = s ?? string.Empty; Box_Changed(null, null); }
        private void Box_Changed(object sender, TextChangedEventArgs e) { Send.IsEnabled = !_sending && Box.Text.Trim().Length > 0; }
        private void Done() { if (Reply.Visibility == Visibility.Collapsed) return; _talk++; Hold(); Reply.Visibility = Visibility.Collapsed; _to = null; Box.Text = ReplySays.Text = ReplyTo.Text = string.Empty; Whom.Children.Clear(); }
        /// <summary>Back: out of the answer first, then out of here.</summary>
        internal void Voltar() { if (Reply.Visibility == Visibility.Visible) Done(); else Fechar(); }
        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = Box.Text.Trim(); Rocka.Conversa to = _to; if (_sending || to == null || text.Length == 0) return; int talk = _talk; _sending = true; _draft = _draftOf = null; Send.IsEnabled = Box.IsEnabled = false; ReplyNote.Text = T("a enviar…", "sending…");
            // the screen stays on while it goes; if it is cut all the same, that is told the next time
            Windows.System.Display.DisplayRequest lit = null; try { lit = new Windows.System.Display.DisplayRequest(); lit.RequestActive(); } catch (Exception) { lit = null; }
            Rocka.Resposta.PorSaber = to.Pela; Rocka.Ida how = Rocka.Ida.NaoSei;
            try
            {
#if DEBUG
                if (Rocka.Ui.Retratos.On) { await Task.Delay(600); how = Rocka.Ida.Enviada; } else
#endif
                how = await Rocka.Resposta.EnviarAsync(to, text, s => { });
            }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "answer"); }
            Rocka.Resposta.PorSaber = null; _sending = false; Box.IsEnabled = true; if (lit != null) try { lit.RequestRelease(); } catch (Exception) { }
            string say = Rocka.Resposta.Dizer(how, to); bool again = Rocka.Resposta.Outra(how); if (again) { _draft = text; _draftOf = to.Id; }
            if (talk != _talk) { if (Aberto && Window.Current.Visible) Say1(say); else _tell = say; Box_Changed(null, null); return; }
            Fill(again ? text : string.Empty); ReplyNote.Text = say; if (how != Rocka.Ida.Enviada) return; await Task.Delay(1200); if (talk == _talk && Box.Text.Length == 0) { Done(); Say1(say); } await Outra();
        }
        // seen again after an answer that was cut: nobody knows, and that is what is said
        private void Lost() { string by = _sending ? null : Rocka.Resposta.PorSaber; if (by == null) return; Rocka.Resposta.PorSaber = null; Say1(T("Não sei se a última resposta foi. Vê no ", "I do not know if the last answer went. Look in ") + by + T(" antes de repetir.", " before sending it again.")); }

        private async Task OpenAsync(Aviso a) { Say1(a.De != null ? await Coisas.AbrirAsync(a.De) : T("Este aviso abre-se no centro de ações do Windows.", "This one opens from Windows' own action center.")); }
        private async Task AwayAsync(params Aviso[] all) { Avisos.Lista = Avisos.Lista.Except(all).ToList(); _drawn = null; Desenhar(); try { foreach (Aviso a in all) await Avisos.TirarAsync(a); await Outra(); } catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "away"); } }
        private async void Clear_Click(object sender, RoutedEventArgs e) { ClearButton.IsEnabled = false; try { await AwayAsync(Avisos.Lista.ToArray()); } finally { ClearButton.IsEnabled = true; } }
        private void More_Click(object sender, RoutedEventArgs e) { Mais(); }
        private async void System_Click(object sender, RoutedEventArgs e)
        {
            SystemButton.IsEnabled = false; string said = string.Empty;
            try { if (Avisos.Sistema) Avisos.Sistema = false; else { await Avisos.PedirAsync(); said = Avisos.SistemaDisse; } await Outra(); Desenhar(); Say1(said); } finally { SystemButton.IsEnabled = true; }
        }
    }
}

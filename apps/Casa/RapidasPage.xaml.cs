using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace Casa
{
    /// <summary>Quick settings: what the phone lets an app change is changed here; the rest opens the right page of Windows' settings.</summary>
    public sealed partial class RapidasPage : Page
    {
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        private Button _theme, _look; private readonly Dictionary<Button, bool> _on = new Dictionary<Button, bool>(); private bool _busy;

        public RapidasPage()
        {
            this.InitializeComponent(); Head.Text = T("Mais definições", "More settings"); PhotoHead.Text = T("Foto em vez da paisagem", "Photo instead of the land"); PhotoPick.Content = T("escolher foto", "choose a photo"); PhotoOff.Content = T("tirar", "remove"); Glass.Header = T("transparência da folha", "sheet transparency"); Glass.Value = MainPage.Vidro; double w = Math.Floor((Math.Min(Window.Current.Bounds.Width, 520) - 20) / 3); Tiles.ItemWidth = w; Tiles.ItemHeight = 92;
            Add("\uE722", T("Câmara", "Camera"), () => OpenAsync("microsoft.windows.camera:")); Add("\uE70F", T("Escrever", "Write"), () => OursAsync("notas"));
            _theme = Add("\uE793", T("Tema escuro", "Dark theme"), ThemeAsync); Add("\uE720", "Aura", () => OursAsync("aura")); Add("\uE91B", T("Trocar fundo", "Background"), () => OursAsync("fundos"));
            Add("\uE709", T("Modo de voo", "Airplane"), () => OpenAsync("ms-settings:network-airplanemode"));
            Row("\uE7F4", T("Ecrã e brilho", "Display and brightness"), "ms-settings:display"); Row("\uE83F", T("Bateria", "Battery"), "ms-settings:batterysaver"); Row("\uE8EA", T("Rede móvel e SIM", "Mobile network and SIM"), "ms-settings:network-cellular"); Row("\uE91C", T("Avisos", "Notifications"), "ms-settings:notifications"); Row("\uE895", T("Atualizações do Windows", "Windows updates"), "ms-settings:windowsupdate"); Row("\uE713", T("Todas as definições", "All settings"), "ms-settings:");
            _look = new Button { Style = (Style)Application.Current.Resources["Cartao"], MinHeight = 48, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Background = MainPage.Named("CasaKey"), Content = T("aspeto e agradecimentos", "look and thanks"), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 14, 0, 0) }; _look.Click += (s, e) => Rocka.Ui.Definicoes.MostrarAspeto(); Rows.Children.Add(_look);
        }

        private async void Photo_Click(object sender, RoutedEventArgs e) { if (_busy) return; _busy = true; try { Tell(await Rocka.Ui.Aparencia.EscolherFotoAsync() ?? T("Foto posta. Fica por trás da Home e das nossas outras apps.", "Photo set. It is behind Home and our other apps.")); } finally { _busy = false; } }
        private void Off_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Aparencia.Mudar(Rocka.Ui.Aparencia.Tema, Rocka.Ui.Aparencia.FundoNenhum, Rocka.Ui.Aparencia.Veu); Tell(T("Foto tirada da Home e das nossas outras apps.", "Photo removed from Home and our other apps.")); }
        private void Glass_Changed(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e) { if (_look != null) MainPage.Vidro = (int)Math.Round(e.NewValue); }

        protected override void OnNavigatedTo(NavigationEventArgs e) { Rocka.Ui.Aparencia.Mudou += Paint; Paint(); }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { Rocka.Ui.Aparencia.Mudou -= Paint; }
        private void Paint() { PhotoOff.IsEnabled = Glass.IsEnabled = Rocka.Ui.Aparencia.TemImagem(); foreach (Button p in new[] { PhotoPick, PhotoOff }) { p.Background = MainPage.Named("CasaKey"); p.Foreground = MainPage.Named("RkInk"); } _look.Background = MainPage.Named("CasaKey"); _look.Foreground = MainPage.Named("RkInk"); foreach (Button b in _on.Keys.ToList()) On(b, b == _theme ? Rocka.Ui.Aparencia.Escuro : _on[b]); }
        private Button Add(string glyph, string name, Func<Task<string>> what)
        {
            Button b = new Button { Style = (Style)Resources["Pilula"], Content = glyph, Tag = name, Margin = new Thickness(4) };
            b.Click += async (s, e) => { if (_busy) return; _busy = true; try { Tell(await what()); } catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "quick"); Tell(Rocka.Falhas.Say(ex)); } finally { _busy = false; } };
            Tiles.Children.Add(b); On(b, false); return b;
        }
        private void On(Button b, bool on)
        {
            _on[b] = on; b.Background = on ? (Brush)Application.Current.Resources["SystemControlBackgroundAccentBrush"] : MainPage.Named("CasaKey"); b.Foreground = on ? MainPage.OnAccent : MainPage.Named("RkInk");
            AutomationProperties.SetName(b, (string)b.Tag + (on ? T(", ligado", ", on") : string.Empty));
        }
        private void Row(string glyph, string name, string address)
        {
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal }; p.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20, VerticalAlignment = VerticalAlignment.Center }); p.Children.Add(new TextBlock { Text = name, FontFamily = new FontFamily("Segoe UI"), FontSize = 16, Margin = new Thickness(16, 0, 0, 0) });
            Button b = new Button { Content = p, BorderThickness = new Thickness(0), Background = new SolidColorBrush(Windows.UI.Colors.Transparent), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 48, Padding = new Thickness(6, 0, 6, 0) }; AutomationProperties.SetName(b, name); b.Click += async (s, e) => Tell(await OpenAsync(address)); Rows.Children.Add(b);
        }
        private void Tell(string s) { Say.Text = s ?? string.Empty; Say.Visibility = Say.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

        private static Task<string> OpenAsync(string address) { return Centro.SettingsAsync(address); }
        private static Task<string> OursAsync(string key) { return Coisas.AbrirAsync(Coisas.De(key)); }

        private Task<string> ThemeAsync()
        {
            Rocka.Ui.Aparencia.Mudar(Rocka.Ui.Aparencia.Escuro ? Rocka.Ui.Aparencia.TemaClaro : Rocka.Ui.Aparencia.TemaEscuro, Rocka.Ui.Aparencia.Fundo, Rocka.Ui.Aparencia.Veu);
            return Task.FromResult(T("Mudado em todas as nossas apps. As cores acertam-se por completo quando cada uma volta a abrir.", "Changed in all our apps. The colours settle when each one is opened again."));
        }
    }
}

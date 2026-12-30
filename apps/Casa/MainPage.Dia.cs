using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Casa
{
    /// <summary>The Aura's side: the orders by one touch, and the weather and the news asked again to the apps that have them.</summary>
    public sealed partial class MainPage
    {
        private string _orders; private bool _again; private DateTimeOffset _asked; private Button _light;

        // the app, what is said under its icon, and the address when it is not the app's own
        private void Ordens()
        {
            List<string[]> l = new List<string[]> { new[] { "pessoas", T("Ligar", "Call"), "telefone", "" }, new[] { "mensagens", T("Mensagem", "Message"), "mensagens", "" }, new[] { "relay", "WhatsApp", "relay", "" }, new[] { "gmail", "Email", "gmail", "" },
                new[] { "notas", T("Nota", "Note"), "notas", "rocka-notas:?escrever&texto=" }, new[] { "luz", T("Lanterna", "Torch"), "", "" }, new[] { "stream", T("Música", "Music"), "stream", "" }, new[] { "mapas", T("Caminho", "Route"), "mapas", "" } };
            l.RemoveAll(o => o[0] != "luz" && !Here(o[0])); string now = string.Join("|", l.Select(o => o[1])) + Look; if (now == _orders) return; _orders = now; Orders.Children.Clear(); _light = null;
            for (int i = 0; i < l.Count; i++)
            {
                string[] o = l[i]; FrameworkElement sign = o[2].Length > 0 ? (FrameworkElement)new Image { Source = Coisas.Imagem(o[2]), Width = 28, Height = 28 } : new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = "\uE754", FontSize = 22, Width = 28, Height = 28 };
                StackPanel p = new StackPanel { Margin = new Thickness(2, 10, 2, 9), VerticalAlignment = VerticalAlignment.Center }; p.Children.Add(sign); TextBlock name = Words(o[1], 13, Named("RkInk"), FontWeights.Normal, 1); name.HorizontalAlignment = HorizontalAlignment.Center; name.Margin = new Thickness(0, 5, 0, 0); p.Children.Add(name);
                Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = p, Background = Named("CasaCard"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(i % 4 == 0 ? 0 : 3, 0, i % 4 == 3 ? 0 : 3, 6) };
                AutomationProperties.SetName(b, o[1]); Grid.SetColumn(b, i % 4); Grid.SetRow(b, i / 4); Orders.Children.Add(b);
                if (o[0] == "luz") { _light = b; if (!_lit) { _lit = true; Centre.LuzMudou += Luz; } Luz(); b.Click += async (s, e) => { string said = await Centre.TorchAsync(Root); if (!string.IsNullOrEmpty(said)) Tell(said); Luz(); }; }
                else b.Click += async (s, e) => { if (o[3].Length > 0) { string said = await Centro.SettingsAsync(o[3]); if (said.Length > 0) Tell(said); return; } Coisa c = Coisas.De(o[0]); if (c != null) Tell(await Coisas.AbrirAsync(c)); };
            }
        }
        private bool _lit;
        private void Luz()
        {
            if (_light == null) return; bool on = Centre.Luz; _light.Background = on ? Accent : Named("CasaCard"); Brush ink = on ? OnAccent : Named("RkInk"); StackPanel p = (StackPanel)_light.Content; ((FontIcon)p.Children[0]).Foreground = ink; ((TextBlock)p.Children[1]).Foreground = ink;
        }

        private async void Again_Click(object sender, RoutedEventArgs e) { await RenovarAsync(true); }

        /// <summary>By the button, or by itself when what is there is over an hour old. By itself it says nothing when it fails and does not insist for half an hour.</summary>
        private async Task RenovarAsync(bool asked)
        {
            if (_again || App.Simples) return; DateTimeOffset now = DateTimeOffset.UtcNow;
            if (!asked) { if (now - _asked < TimeSpan.FromMinutes(30)) return; if (!new[] { "noticias", "cortana" }.Any(k => { Rocka.Resumo r = Avisos.Um(k); return r == null || now - r.Updated > TimeSpan.FromHours(1); })) return; }
            _again = true; _asked = now; AgainSign.Visibility = Visibility.Collapsed; AgainRing.IsActive = true;
            try
            {
                List<Task<bool>> l = new[] { "noticias", "aura" }.Where(k => _here.Contains(k)).Select(k => Rocka.Atualiza.PedirAsync(Coisas.De(k).Familia)).ToList(); bool[] got = await Task.WhenAll(l);
                await RefreshAsync(false); if (asked && !got.Any(x => x)) Tell(T("Não veio nada de novo: vê se há rede e se a Aura e as Notícias estão atualizadas.", "Nothing new came: check the network, and that Aura and News are up to date."));
            }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "again"); if (asked) Tell(Rocka.Falhas.Say(ex)); }
            finally { _again = false; AgainRing.IsActive = false; AgainSign.Visibility = Visibility.Visible; }
        }
    }
}

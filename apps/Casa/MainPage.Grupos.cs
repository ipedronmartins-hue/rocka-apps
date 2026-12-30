using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Casa
{
    // the sheet: an app as an icon with its name and how many wait in it; what was left half done; every app by what one wants to do
    public sealed partial class MainPage
    {
        /// <summary>One app drawn: what is touched, and the count over its icon, which changes without the rest being made again.</summary>
        private sealed class Celula { internal Button El; internal Border Conta; internal TextBlock Quantos; internal Coisa De; }

        private static string Conta(int n) { return n > 99 ? "99+" : n > 0 ? n.ToString() : string.Empty; }

        internal static FrameworkElement Desenho(Coisa c, double size)
        {
            Image i = new Image { Source = c.Icone, Width = c.SemDesenho ? size * .66 : size, Height = c.SemDesenho ? size * .66 : size, Stretch = Stretch.Uniform };
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 4), Background = c.Fundo, Child = i };
        }

        private Celula Uma(Coisa c, FrameworkElement face)
        {
            Grid g = new Grid { Background = new SolidColorBrush(Windows.UI.Colors.Transparent) }; face.HorizontalAlignment = HorizontalAlignment.Center; face.VerticalAlignment = VerticalAlignment.Top; face.Margin = new Thickness(0, 10, 0, 0); g.Children.Add(face);
            TextBlock name = Words(c.Nome, 13, Named("RkInk"), FontWeights.Normal, 1); name.HorizontalAlignment = HorizontalAlignment.Center; name.VerticalAlignment = VerticalAlignment.Top; name.Margin = new Thickness(2, 58, 2, 0); g.Children.Add(name);
            Celula x = new Celula { De = c, Quantos = Words(string.Empty, 12, Named("CasaPanel"), FontWeights.SemiBold, 1) }; x.Quantos.HorizontalAlignment = HorizontalAlignment.Center; x.Quantos.VerticalAlignment = VerticalAlignment.Center;
            x.Conta = new Border { Tag = "conta", MinWidth = 20, Height = 20, CornerRadius = new CornerRadius(10), Padding = new Thickness(5, 0, 5, 1), Background = Named("RkInk"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(46, 4, 0, 0), Child = x.Quantos }; g.Children.Add(x.Conta);
            x.El = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = g, DataContext = c, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch }; return x;
        }
        private static void Conte(Celula x, int n) { x.Quantos.Text = Conta(n); x.Conta.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; AutomationProperties.SetName(x.El, x.De.Nome + (n > 0 ? ", " + n + T(" por ler", " unread") : string.Empty)); }

        // ---- what was left half done ----

        private string _goOn;
        /// <summary>At most two: who wrote and can be answered, what plays, what comes next in the day.</summary>
        private void Continuar()
        {
            List<Tuple<string, string>> l = new List<Tuple<string, string>>(); Aviso said = Avisos.Lista.FirstOrDefault(a => a.De != null && a.Conversas.Count > 0) ?? Avisos.Lista.FirstOrDefault(a => a.De != null && a.Que.Length > 0);
            if (said != null) l.Add(Tuple.Create(said.De.Chave, said.Que.Split('\n')[0]));
            string next = Avisos.DaAura(1); if (next.Length > 0 && Here("agenda")) l.Add(Tuple.Create("agenda", next));
            Rocka.Resumo plays = Avisos.Um("som"); if (l.Count < 2 && plays != null && plays.Lines.Count > 0 && (DateTimeOffset.UtcNow - plays.Updated).TotalMinutes < 30 && Here("stream")) l.Add(Tuple.Create("stream", string.Join(", ", plays.Lines.Take(2).Where(x => !string.IsNullOrWhiteSpace(x)))));
            string now = string.Join("\n", l.Select(x => x.Item1 + x.Item2)) + Look; if (now == _goOn) return; _goOn = now;
            GoOn.Visibility = l.Count > 0 ? Visibility.Visible : Visibility.Collapsed; GoOnCards.Children.Clear();
            for (int i = 0; i < l.Count && i < 2; i++)
            {
                Coisa c = Coisas.De(l[i].Item1); if (c == null) continue; Grid g = new Grid { Height = 92, Margin = new Thickness(12, 10, 10, 10) }; g.Children.Add(Words(l[i].Item2, 14, Named("RkInk"), FontWeights.Normal, 3));
                StackPanel foot = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom }; foot.Children.Add(Desenho(c, 20)); TextBlock name = Words(c.Nome, 13, Named("CasaMuted"), FontWeights.SemiBold, 1); name.Margin = new Thickness(8, 0, 0, 0); name.VerticalAlignment = VerticalAlignment.Center; foot.Children.Add(name); g.Children.Add(foot);
                Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = g, Background = Named("CasaCard"), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(i == 0 ? 0 : 5, 0, i == 0 && l.Count > 1 ? 5 : 0, 0) }; AutomationProperties.SetName(b, c.Nome + ". " + l[i].Item2); b.Click += async (s, e) => await OpenAsync(c);
                Grid.SetColumn(b, i); if (l.Count == 1) Grid.SetColumnSpan(b, 2); GoOnCards.Children.Add(b);
            }
        }

        // ---- every app, by what one wants to do, or by its letter ----

        private static bool Letras { get { return S.Values["letras"] is bool && (bool)S.Values["letras"]; } set { S.Values["letras"] = value; } }
        private readonly List<Celula> _all = new List<Celula>(); private string _groups, _wanted; private List<Coisa> _wantedOf; private bool _making;   // made; asked for last
        private void Vista()
        {
            bool asked = Find.Text.Trim().Length > 0; Found.Visibility = asked ? Visibility.Visible : Visibility.Collapsed; Zoom.Visibility = !asked && Letras ? Visibility.Visible : Visibility.Collapsed; ByGroup.Visibility = !asked && !Letras ? Visibility.Visible : Visibility.Collapsed;
            OrderButton.Content = Letras ? T("por grupos", "by group") : T("de A a Z", "A to Z");
        }
        private void Order_Click(object sender, RoutedEventArgs e) { Letras = !Letras; if (Find.Text.Length > 0) Find.Text = string.Empty; else Apps(); }

        /// <summary>Made when the phone has nothing better to do: the start is there first. After that only the counts change.</summary>
        private async void Agrupar(List<Coisa> l)
        {
            _wantedOf = l; _wanted = string.Join("\n", l.Select(c => c.Chave + c.Nome)) + Look + _cell; if (_making) return; _making = true;
            try { while (_wanted != _groups) { string now = _wanted; List<Coisa> of = _wantedOf; await Dispatcher.RunIdleAsync(x => { try { Grupos(of, now); } catch (Exception ex) { _groups = now; Rocka.Falhas.Write("casa", ex, "groups"); } }); if (_groups != now) break; } } finally { _making = false; }
            foreach (Celula x in _all) Conte(x, Avisos.PorLer(x.De));
        }
        private void Grupos(List<Coisa> l, string mark)
        {
            _all.Clear(); Groups.Children.Clear(); string[] heads = { T("Falar", "Talk"), T("Ver e ouvir", "Watch and listen"), T("Sair de casa", "Go out"), T("Tratar de coisas", "Get things done"), T("Outras do telemóvel", "Others on the phone") };
            var by = l.Select(c => new { c, at = Nucleo.Grupo(c.Chave[0] == '@' ? c.Desenho : c.Chave) }).ToList();
            for (int i = 0; i < heads.Length; i++)
            {
                List<Coisa> of = by.Where(x => x.at[0] == i).OrderBy(x => x.at[1]).ThenBy(x => Nucleo.Simples(x.c.Nome), StringComparer.Ordinal).Select(x => x.c).ToList(); if (of.Count == 0) continue;
                TextBlock head = Words(heads[i], 15, Named("RkInk"), FontWeights.SemiBold, 1); head.Margin = new Thickness(6, 14, 0, 2); Groups.Children.Add(head);
                VariableSizedWrapGrid w = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = Nucleo.Colunas, ItemWidth = _cell, ItemHeight = High, HorizontalAlignment = HorizontalAlignment.Center }; Groups.Children.Add(w);
                foreach (Coisa c in of)
                {
                    Celula x = Uma(c, Desenho(c, 44)); Coisa one = c; bool held = false; _all.Add(x); w.Children.Add(x.El);
                    x.El.Click += async (s, e) => { if (held) { held = false; return; } await ChosenAsync(one); };
                    x.El.Holding += (s, e) => { if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return; held = true; Pin(x.El, () => held = false); };
                    x.El.RightTapped += (s, e) => { if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) Pin(x.El, null); };
                }
            }
            _groups = mark;
        }
    }
}

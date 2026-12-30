using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace Casa
{
    // folders, as on Windows Phone 8.1: one tile let go on the middle of another; and the notes in the search
    public sealed partial class MainPage
    {
        private Mosaico _folder; private Peca _over;   // the folder that is open; the tile a finger would join if it let go now

        private bool Seen(Mosaico m) { return m.Chave == "agora" ? false : m.Pasta ? m.Dentro.Any(Here) : Here(m.Chave); }
        private static Coisa DaPasta(Mosaico m) { return new Coisa { Chave = m.Chave, Nome = string.IsNullOrWhiteSpace(m.Nome) ? T("pasta", "folder") : m.Nome, Desenho = "documentos" }; }
        private string[] TextoDaPasta(Mosaico m) { int n = m.Dentro.Where(Here).Select(Coisas.De).Sum(c => Avisos.PorLer(c)); return new[] { "", "", n > 0 ? n > 99 ? "99+" : n.ToString() : "", string.Join("+", m.Dentro.Where(Here)), m.Nome ?? "" }; }

        /// <summary>The face of a folder: its first four apps, small.</summary>
        private FrameworkElement Miniaturas(Mosaico m)
        {
            VariableSizedWrapGrid w = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 2, ItemWidth = 19, ItemHeight = 19, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            foreach (Coisa c in m.Dentro.Where(Here).Select(Coisas.De).Take(4)) w.Children.Add(Desenho(c, 17)); return new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(14), Background = Named("CasaKey"), Child = w };
        }

        private void Fora(Mosaico m) { Nucleo.Desfazer(_tiles, m); }

        private bool EmCima(string over, double x, double y) { Peca o; return _pecas.TryGetValue(over, out o) && Nucleo.EmCima(x, y, o.X, o.Y, o.El.Width, o.El.Height); }
        private void Sobre(Mosaico m, Peca p)
        {
            Peca now = null; double x = p.X + p.Move.X + p.El.Width / 2, y = p.Y + p.Move.Y + p.El.Height / 2; string k = m.Pasta || m.Chave == "agora" ? null : Under(m.Chave, x, y); if (k != null && k != "agora" && EmCima(k, x, y)) now = _pecas[k];
            if (now == _over) return; if (_over != null) _over.El.Opacity = .6; _over = now; if (now != null) now.El.Opacity = .3;   // it fades under the one that would join it
        }

        private void Pasta(Mosaico m)
        {
            bool other = _folder != m; if (other) Nomear(); _folder = m; Tell(null); FolderName.PlaceholderText = T("nome da pasta", "folder name"); AutomationProperties.SetName(FolderName, FolderName.PlaceholderText); if (other) FolderName.Text = m.Nome ?? string.Empty;
            FolderTiles.Children.Clear(); FolderTiles.ItemWidth = Math.Floor((Math.Min(ActualWidth > 0 ? ActualWidth : 360, 520) - 48) / 3); FolderTiles.ItemHeight = High + 4;   // three across, less the margins
            foreach (Coisa c in m.Dentro.Where(Here).Select(Coisas.De))
            {
                Celula x = Uma(c, Desenho(c, 44)); Conte(x, Avisos.PorLer(c)); Button b = x.El;
                bool held = false; Coisa one = c;
                b.Click += async (s, e) => { if (held) { held = false; return; } FecharPasta(); await OpenAsync(one); };
                b.Holding += (s, e) => { if (e.HoldingState == Windows.UI.Input.HoldingState.Started) { held = true; DaPasta(b, one, () => held = false); } };
                b.RightTapped += (s, e) => { if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) DaPasta(b, one, null); };
                FolderTiles.Children.Add(b);
            }
            FolderBox.Visibility = Visibility.Visible;
        }
        private void DaPasta(FrameworkElement at, Coisa c, Action closed)
        {
            MenuFlyout f = new MenuFlyout(); Action<string, Action> add = (t, what) => { MenuFlyoutItem i = new MenuFlyoutItem { Text = t }; i.Click += (s, e) => { Nomear(); what(); Mosaico m = _folder; Keep(); if (m != null && m.Pasta && m.Dentro.Any(Here)) Pasta(m); else FecharPasta(); }; f.Items.Add(i); };
            add(T("tirar da pasta", "take out of the folder"), () => Nucleo.Soltar(_tiles, c.Chave)); add(T("tirar do início", "remove from home"), () => Nucleo.Tirar(_tiles, c.Chave)); if (closed != null) f.Closed += (s, e) => closed(); f.ShowAt(at);
        }
        /// <summary>The name as it is written now, kept.</summary>
        private void Nomear() { if (_folder == null || !_folder.Pasta) return; string s = Nucleo.Nome(FolderName.Text); if (s == (_folder.Nome ?? string.Empty)) return; _folder.Nome = s; Keep(); }
        private void FecharPasta() { if (_folder == null) return; Nomear(); _folder = null; FolderBox.Visibility = Visibility.Collapsed; FolderTiles.Children.Clear(); }
        private void Folder_Named(object sender, RoutedEventArgs e) { Nomear(); }
        private void Folder_Key(object sender, KeyRoutedEventArgs e) { if (e.Key != VirtualKey.Enter) return; e.Handled = true; FecharPasta(); }
        private void Folder_Out(object sender, TappedRoutedEventArgs e) { FecharPasta(); }
        private void Folder_In(object sender, TappedRoutedEventArgs e) { e.Handled = true; }

        // ---- the notes in the search ----

        private List<Coisa> _notes = new List<Coisa>(); private string _notesFor; private int _look;
        private async void NasNotas(string q)
        {
            int mine = ++_look; if (q.Length < 2 || !Here("notas")) return; await Task.Delay(350); if (mine != _look) return;   // still being typed
            List<Coisa> l = await Procurar.NotasAsync(q, 4); if (mine != _look) return; _notes = l; _notesFor = q; System.Collections.ObjectModel.ObservableCollection<Coisa> on = Found.ItemsSource as System.Collections.ObjectModel.ObservableCollection<Coisa>;
            if (on != null && on.Count > 0 && Find.Text.Trim() == q) foreach (Coisa c in l) on.Insert(on.Count - 1, c);   // before the question to the Aura: the list stays where the finger has it
        }
    }
}

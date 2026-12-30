using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;

namespace Casa
{
    // the apps put in order by the finger, as on Windows: held, then dragged, put in a folder or taken off
    public sealed partial class MainPage
    {
        private sealed class Peca { internal string Sig; internal Grid El; internal TranslateTransform Move; internal double X, Y; }
        private readonly Dictionary<string, Peca> _pecas = new Dictionary<string, Peca>();
        private string _edit; private Peca _drag; private double _top; private bool _dragging { get { return _drag != null; } }   // the tile chosen while arranging ("" for none), null when not arranging

        /// <summary>The screen went off, or the page left, with a finger still on it: the end of the drag may never come. All of it is made again.</summary>
        private void Largar() { if (_drag == null) return; _drag = _over = null; _pecas.Clear(); Tiles.Children.Clear(); _drawn = null; if (_tiles.Count > 0) Draw(); }

        private void Edit(string key) { if (key == _edit || _dragging) return; _edit = key; _drawn = null; Draw(); }

        /// <summary>Only what changed is made again; what only moved slides to its new place.</summary>
        private void Lay(List<Tuple<Mosaico, Coisa, string[]>> all)
        {
            HashSet<string> keep = new HashSet<string>(all.Select(a => a.Item1.Chave));
            foreach (string gone in _pecas.Keys.Where(k => !keep.Contains(k)).ToList()) { Tiles.Children.Remove(_pecas[gone].El); _pecas.Remove(gone); }
            for (int i = 0; i < all.Count; i++)
            {
                Mosaico m = all[i].Item1; string sig = string.Join("/", all[i].Item3) + Look + (_edit == null ? "" : _edit == m.Chave ? "!" : "-"); double x = i % Nucleo.Colunas * _cell + 2, y = i / Nucleo.Colunas * High + 2; Peca p, old; bool had = _pecas.TryGetValue(m.Chave, out old);
                if (had && old.Sig == sig) p = old;
                else
                {
                    p = new Peca { Sig = sig, El = new Grid(), Move = new TranslateTransform(), X = had ? old.X : x, Y = had ? old.Y : y }; p.El.RenderTransform = p.Move; p.El.Children.Add(Tile(m, all[i].Item2, all[i].Item3)); if (_edit != null) Handles(p, m);
                    if (had) { int spot = Tiles.Children.IndexOf(old.El); Tiles.Children.RemoveAt(spot); Tiles.Children.Insert(spot, p.El); } else Tiles.Children.Add(p.El); _pecas[m.Chave] = p;
                }
                p.El.Width = _cell - 4; p.El.Height = High - 4; Canvas.SetLeft(p.El, x); Canvas.SetTop(p.El, y); double dx = p.X - x, dy = p.Y - y; p.X = x; p.Y = y; if (Math.Abs(dx) + Math.Abs(dy) > 1) Glide(p.Move, dx, dy);
            }
            Tiles.Width = _cell * Nucleo.Colunas; Tiles.Height = (all.Count + Nucleo.Colunas - 1) / Nucleo.Colunas * High;
        }
        // from where it was to its place; nothing is left behind when it ends, or when it is cut
        private static void Glide(TranslateTransform t, double x, double y)
        {
            Storyboard s = new Storyboard(); foreach (string way in new[] { "X", "Y" }) { DoubleAnimation a = new DoubleAnimation { From = way == "X" ? x : y, To = 0, Duration = TimeSpan.FromMilliseconds(220), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop }; Storyboard.SetTarget(a, t); Storyboard.SetTargetProperty(a, way); s.Children.Add(a); } s.Begin();
        }

        private void Handles(Peca p, Mosaico m)
        {
            bool on = _edit == m.Chave; p.El.Opacity = on || _edit.Length == 0 ? 1 : .6; if (on) Canvas.SetZIndex(p.El, 5);
            if (on)
            {
                Button off = Round("\uE77A", m.Pasta ? T("desfazer a pasta", "undo the folder") : T("tirar do início", "remove from home"), HorizontalAlignment.Right, VerticalAlignment.Top); off.Click += (s, e) => { Fora(m); _edit = string.Empty; Keep(); }; p.El.Children.Add(off);
            }
            p.El.Tapped += (s, e) => { if (_edit == null) return; e.Handled = true; Edit(_edit == m.Chave ? string.Empty : m.Chave); };
            // no System here: while arranging, a finger on a tile takes the tile, not the page
            p.El.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY; p.El.Background = new SolidColorBrush(Windows.UI.Colors.Transparent);
            p.El.ManipulationStarted += (s, e) => { if (e.OriginalSource is Button && ((Button)e.OriginalSource).Tag as string == "punho") { e.Complete(); return; } if (_drag != null) { e.Complete(); return; } _drag = p; _top = Tiles.TransformToVisual(HomeAll).TransformPoint(new Windows.Foundation.Point()).Y; Canvas.SetZIndex(p.El, 10); p.El.Opacity = .85; };
            p.El.ManipulationDelta += (s, e) =>
            {
                if (_drag != p) return; e.Handled = true; p.Move.X = e.Cumulative.Translation.X; p.Move.Y += e.Delta.Translation.Y;
                // near the edge the page goes along
                double seen = p.Y + p.Move.Y + p.El.Height / 2 + _top - HomeScroll.VerticalOffset, step = seen > HomeScroll.ViewportHeight - 110 ? 14 : seen < 40 && HomeScroll.VerticalOffset > Strip + 14 ? -14 : 0; double to = Math.Min(HomeScroll.ScrollableHeight, HomeScroll.VerticalOffset + step);
                if (step != 0 && Math.Abs(to - HomeScroll.VerticalOffset) > 1) { p.Move.Y += to - HomeScroll.VerticalOffset; HomeScroll.ChangeView(null, to, null, true); }
                Sobre(m, p);
            };
            p.El.ManipulationCompleted += (s, e) =>
            {
                if (_drag != p) return; e.Handled = true; _drag = null; if (_over != null) _over.El.Opacity = .6; _over = null; p.El.Opacity = 1; Canvas.SetZIndex(p.El, 5); _drawn = null; double x = p.X + p.Move.X, y = p.Y + p.Move.Y; p.Move.X = p.Move.Y = 0; p.X = x; p.Y = y;   // from where it was let go it slides to its place
                string over = Under(m.Chave, x + p.El.Width / 2, y + p.El.Height / 2); Mosaico f = over != null && EmCima(over, x + p.El.Width / 2, y + p.El.Height / 2) ? Nucleo.Juntar(_tiles, m.Chave, over) : null;
                if (f == null && over != null) Nucleo.Levar(_tiles, m.Chave, over); _edit = f == null ? m.Chave : f.Chave; Keep();
            };
        }
        /// <summary>The tile that is where the finger let go; past the last one, the last.</summary>
        private string Under(string but, double x, double y)
        {
            foreach (KeyValuePair<string, Peca> o in _pecas) if (o.Key != but && x >= o.Value.X - 3 && x < o.Value.X + o.Value.El.Width + 3 && y >= o.Value.Y - 3 && y < o.Value.Y + o.Value.El.Height + 3) return o.Key;
            return y > Tiles.Height ? _tiles.Where(t => t.Chave != but && _pecas.ContainsKey(t.Chave)).Select(t => t.Chave).LastOrDefault() : null;
        }
        private Button Round(string glyph, string name, HorizontalAlignment h, VerticalAlignment v)
        {
            // big enough for a finger, drawn small in the corner
            Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Tag = "punho", Width = 44, Height = 44, HorizontalAlignment = h, VerticalAlignment = v, Margin = new Thickness(0, v == VerticalAlignment.Top ? -12 : 0, -12, v == VerticalAlignment.Top ? 0 : -12) };
            Grid g = new Grid(); g.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Windows.UI.Colors.White) }); g.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = new SolidColorBrush(Windows.UI.Colors.Black), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            b.Content = g; b.Tapped += (s, e) => e.Handled = true; AutomationProperties.SetName(b, name); return b;
        }
        private void Home_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_edit == null) return; DependencyObject d = e.OriginalSource as DependencyObject; while (d != null && d != Tiles && d != HomeAll) d = VisualTreeHelper.GetParent(d) is Canvas ? Tiles : VisualTreeHelper.GetParent(d); if (d == HomeAll) Edit(null);
        }
    }
}

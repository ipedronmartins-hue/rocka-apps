using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Casa
{
    /// <summary>What the Trinco shows under itself while it slides up: the tiles and the bar as pictures, and where the rest goes. The hour is not there (it
    /// would be old) and neither is what "Continue" says (it would be read on a locked phone, like the counts and the last apps opened, that are not there either): only that its cards are.</summary>
    public sealed partial class MainPage
    {
        private DispatcherTimer _pose; private string _posed; private bool _posing; private int _unposed, _waits;

        /// <summary>Asked at each drawing; made once, a moment after the last change, and only while the start is what is seen.</summary>
        private void Retratar()
        {
            if (_unposed >= 3 || _posing) return;
            if (_pose == null) { _pose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; _pose.Tick += async (s, e) => { _pose.Stop(); await PosarAsync(); }; }
            _pose.Stop(); _pose.Start();
        }

        private async Task PosarAsync()
        {
            if (Instaladas.Esperam && _waits++ < 15) { _pose.Start(); return; }   // the logos come after the tiles: without them they would be empty squares
            _waits = 0;
            if (_posing || !Window.Current.Visible || Panels.SelectedIndex != 1 || Centre.Aberto || _folder != null || _edit != null || _dragging || Tiles.Children.Count == 0 || Math.Abs(HomeScroll.VerticalOffset - Strip) > 1) return;
            string now = string.Join("|", _tiles.Where(Seen).Select(m => m.Chave + (m.Pasta ? string.Join("+", m.Dentro.Where(Here)) : string.Empty))) + "\n" + Look + Photo + ActualWidth + "x" + ActualHeight + "/" + Sheet.ActualOffsetY(HomeAll) + "/" + GoOnCards.Children.Count + GoOn.Visibility; if (now == _posed) return;
            _posing = true;
            List<FrameworkElement> own = Contas(Tiles).Concat(new FrameworkElement[] { Last }).ToList();
            try
            {
                StorageFolder to = Rocka.Formatos.Folder(); if (to == null) { _unposed = 3; return; }
                bool go = GoOn.Visibility == Visibility.Visible; CultureInfo c = CultureInfo.InvariantCulture; Func<UIElement, double> at = e => e.TransformToVisual(Sheet).TransformPoint(new Point()).Y;
                string text = string.Join("\n", "v=1", "folha=" + (Sheet.ActualOffsetY(HomeAll) - Strip).ToString("0.#", c), "cartoes=" + (go ? GoOnCards.Children.Count : 0), "cartoesY=" + (go ? at(GoOnCards) : 0).ToString("0.#", c), "cartoesA=" + (go ? GoOnCards.ActualHeight : 0).ToString("0.#", c),
                    "titulo=" + YoursHead.Text, "tituloY=" + at(YoursHead).ToString("0.#", c), "mosaicosY=" + at(Tiles).ToString("0.#", c), "mosaicosL=" + Tiles.ActualWidth.ToString("0.#", c), "cor=" + ((SolidColorBrush)Sheet.Background).Color, "cartao=" + ((SolidColorBrush)Named("CasaCard")).Color, "tinta=" + ((SolidColorBrush)Named("RkInk")).Color, "foto=" + (Photo ? 1 : 0), "alto=" + ActualHeight.ToString("0.#", c), "cima=" + Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().VisibleBounds.Top.ToString("0.#", c));
                // out of sight for the frame or two the pictures take, and only when the tiles changed: a new count does not ask for another
                RenderTargetBitmap tiles = new RenderTargetBitmap(), dock = new RenderTargetBitmap(); foreach (FrameworkElement e in own) e.Opacity = 0;
                try { await tiles.RenderAsync(Tiles); await dock.RenderAsync(Dock); } finally { foreach (FrameworkElement e in own) e.Opacity = 1; }
                await FotoAsync(tiles, to, "casa-mosaicos.png"); await FotoAsync(dock, to, "casa-barra.png");
                StorageFile f = await to.CreateFileAsync("casa-inicio.txt.tmp", CreationCollisionOption.ReplaceExisting); await FileIO.WriteTextAsync(f, text); await f.RenameAsync("casa-inicio.txt", NameCollisionOption.ReplaceExisting); _posed = now; _unposed = 0;
            }
            catch (Exception ex) { _unposed++; Rocka.Falhas.Write("casa", ex, "retrato"); }
            finally { _posing = false; }
        }

        // the round counts over the icons, wherever they are in the tiles
        private static IEnumerable<FrameworkElement> Contas(DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { DependencyObject c = VisualTreeHelper.GetChild(d, i); FrameworkElement f = c as FrameworkElement; if (f != null && f.Tag as string == "conta") yield return f; else foreach (FrameworkElement x in Contas(c)) yield return x; }
        }

        private static async Task FotoAsync(RenderTargetBitmap r, StorageFolder to, string name)
        {
            byte[] px = (await r.GetPixelsAsync()).ToArray(); if (px.Length == 0) throw new InvalidDataException("empty");
            StorageFile f = await to.CreateFileAsync(name + ".tmp", CreationCollisionOption.ReplaceExisting);
            using (var s = await f.OpenAsync(FileAccessMode.ReadWrite)) { BitmapEncoder b = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, s); b.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)r.PixelWidth, (uint)r.PixelHeight, 96, 96, px); await b.FlushAsync(); }
            await f.RenameAsync(name, NameCollisionOption.ReplaceExisting);
        }
    }

    internal static class Onde
    {
        /// <summary>How far down an element is inside another.</summary>
        internal static double ActualOffsetY(this UIElement e, UIElement of) { return e.TransformToVisual(of).TransformPoint(new Point()).Y; }
    }
}

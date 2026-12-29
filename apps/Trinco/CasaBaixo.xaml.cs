using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Casa;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Trinco
{
    /// <summary>Casa as it will be when the lock is gone, put together from what Casa left in the shared folder (its MainPage.Retrato): the land and the hour are of now,
    /// the tiles and the bar are its pictures, and the "Continue" cards are blank, since they would be read on a locked phone.</summary>
    public sealed partial class CasaBaixo : UserControl
    {
        private string _made; private bool _photo; private double _high, _above; private readonly List<Border> _cards = new List<Border>();
        public CasaBaixo() { this.InitializeComponent(); SizeChanged += (s, e) => { Size(e.NewSize.Width); Top(); Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) }; }; }

        /// <summary>True when there is something to show. Reads the pictures again only when Casa made new ones.</summary>
        internal async Task<bool> LerAsync()
        {
            StorageFolder from = Rocka.Formatos.Folder(); if (from == null) return false; StorageFile f = await from.TryGetItemAsync("casa-inicio.txt") as StorageFile; if (f == null) { _made = null; return false; }
            string made = (await f.GetBasicPropertiesAsync()).DateModified.Ticks.ToString(); if (made == _made) return true;
            Dictionary<string, string> v = (await FileIO.ReadTextAsync(f)).Split('\n').Select(l => l.Split(new[] { '=' }, 2)).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1].Trim()); if (!v.ContainsKey("v") || v["v"] != "1") return false;
            BitmapImage tiles = await FotoAsync(from, "casa-mosaicos.png", 0), dock = await FotoAsync(from, "casa-barra.png", 0); if (tiles == null || dock == null) return false; double wide = N(v, "mosaicosL"); if (wide < 1 || tiles.PixelWidth == 0) return false;
            Brush ink = new SolidColorBrush(Cor(v, "tinta")), card = new SolidColorBrush(Cor(v, "cartao")); Sheet.Background = new SolidColorBrush(Cor(v, "cor")); Sheet.Margin = new Thickness(0, N(v, "folha"), 0, -24); On.Margin = new Thickness(0, N(v, "folha"), 0, 0);
            Head.Text = v.ContainsKey("titulo") ? v["titulo"] : string.Empty; Head.Foreground = ink; Canvas.SetTop(Head, N(v, "tituloY")); Tiles.Source = tiles; Tiles.Width = wide; Tiles.Height = wide * tiles.PixelHeight / tiles.PixelWidth; Canvas.SetTop(Tiles, N(v, "mosaicosY")); Dock.Source = dock;
            foreach (Border b in _cards) On.Children.Remove(b); _cards.Clear(); int many = (int)N(v, "cartoes"); for (int i = 0; i < many && i < 2; i++) { Border b = new Border { Background = card, CornerRadius = new CornerRadius(14), Height = Math.Max(0, N(v, "cartoesA")) }; Canvas.SetTop(b, N(v, "cartoesY")); _cards.Add(b); On.Children.Add(b); }
            BitmapImage photo = null; if (N(v, "foto") > 0) try { photo = await FotoAsync(ApplicationData.Current.GetPublisherCacheFolder("Rocka"), "fundo.jpg", 1280); } catch (Exception) { }
            Foto.Source = photo; _photo = photo != null; Foto.Visibility = Shade.Visibility = _photo ? Visibility.Visible : Visibility.Collapsed; Land.Visibility = _photo ? Visibility.Collapsed : Visibility.Visible;
            _high = N(v, "alto"); _above = N(v, "cima"); Size(ActualWidth); Top(); _made = made; return true;
        }

        internal void Largar() { _made = null; Tiles.Source = Dock.Source = Foto.Source = null; }

        internal void Horas(DateTime now, string date, string sky)
        {
            Land.Mostrar(now); Brush ink = new SolidColorBrush(_photo ? Colors.White : Paisagem.Tinta(now)); Hour.Foreground = Sky.Foreground = Date.Foreground = ink;
            Hour.Text = now.ToString("H:mm", CultureInfo.InvariantCulture); Date.Text = date ?? string.Empty; Sky.Text = sky ?? string.Empty; Sky.Visibility = Sky.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // what the lock has more than Casa: the status bar above and, on phones with the keys on the screen, those below. A big difference is another window (the PC) and says nothing
        private void Top() { double more = ActualHeight - _high; if (_high <= 0 || more <= 0 || more > 96) more = 0; double top = _above > 0 && _above <= more ? _above : Math.Min(more, 24); Page1.Margin = new Thickness(0, top, 0, more - top); }

        private void Size(double w)
        {
            if (w <= 0) return; Canvas.SetLeft(Tiles, (w - Tiles.Width) / 2);
            for (int i = 0; i < _cards.Count; i++) { double all = w - 32, one = _cards.Count == 1 ? all : all / 2 - 5; _cards[i].Width = Math.Max(0, one); Canvas.SetLeft(_cards[i], 16 + i * (all / 2 + 5)); }
        }

        private static double N(Dictionary<string, string> v, string k) { string s; double d; return v.TryGetValue(k, out s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0; }
        private static Color Cor(Dictionary<string, string> v, string k) { string s; uint c; return v.TryGetValue(k, out s) && s.Length == 9 && uint.TryParse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c) ? Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c) : Colors.Gray; }
        private static async Task<BitmapImage> FotoAsync(StorageFolder from, string name, int high)
        {
            StorageFile f = await from.TryGetItemAsync(name) as StorageFile; if (f == null) return null; BitmapImage b = new BitmapImage(); if (high > 0) b.DecodePixelHeight = high; using (var s = await f.OpenReadAsync()) await b.SetSourceAsync(s); return b;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Cortana
{
    /// <summary>One line of the news mosaic: a wide story, or two side by side.</summary>
    public sealed class NewsRow
    {
        public Headline A, B;

        /// <summary>A wide one first, then two lines of two, and again; what is left alone at the end is wide.</summary>
        public static List<NewsRow> Of(IEnumerable<Headline> list)
        {
            List<NewsRow> rows = new List<NewsRow>();
            List<Headline> all = (list ?? new List<Headline>()).ToList();
            for (int i = 0; i < all.Count;)
            {
                bool two = rows.Count % 3 != 0 && i + 1 < all.Count;
                rows.Add(new NewsRow { A = all[i], B = two ? all[i + 1] : null });
                i += two ? 2 : 1;
            }
            return rows;
        }
    }

    /// <summary>Draws a NewsRow with the tiles of the hub. The list reuses it: what it showed is let go before the next is drawn.</summary>
    public sealed class NewsTiles : Grid
    {
        /// <summary>Set by the page: a touch reads the story, a long one opens its menu.</summary>
        public static Action<Headline> Open = h => { };
        public static Action<FrameworkElement, Headline> Menu = (f, h) => { };

        private NewsRow _row;

        public NewsTiles()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            HorizontalAlignment = HorizontalAlignment.Left;
            Margin = new Thickness(0, 0, -6, 0);
            DataContextChanged += (s, e) => Draw(e.NewValue as NewsRow);
        }

        private void Draw(NewsRow row)
        {
            if (row == _row) return;
            _row = row;
            Children.Clear();
            if (row == null) return;
            double w = Rocka.Ui.Panorama.ColumnWidth, half = Math.Floor((w - 6) / 2);
            if (row.B == null)
            {
                Button wide = Tile(row.A, w, 184, 26, 3);
                SetColumnSpan(wide, 2);
                Children.Add(wide);
                return;
            }
            Children.Add(Tile(row.A, half, 150, 18, 4));
            Button second = Tile(row.B, half, 150, 18, 4);
            SetColumn(second, 1);
            Children.Add(second);
        }

        private static Button Tile(Headline h, double width, double height, double size, int lines)
        {
            Button tile = Rocka.Ui.HubTiles.Words(Image(h.Thumb, (int)width), width, height, h.Title, h.Meta, size, (Brush)Application.Current.Resources["HubTileBack"], lines);
            bool held = false;   // a long touch opened the menu: letting go is not a touch
            tile.Click += (s, e) => { if (held) held = false; else Open(h); };
            tile.Holding += (s, e) => { if (e.HoldingState == Windows.UI.Input.HoldingState.Started) { held = true; Menu(tile, h); } };
            tile.RightTapped += (s, e) => { if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) Menu(tile, h); };
            tile.PointerEntered += (s, e) => held = false;
            return tile;
        }

        // decoded at the size it is drawn, made anew each time: kept, every picture ever scrolled past would stay in memory
        private static ImageSource Image(string url, int width)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https" && u.Scheme != "ms-appdata")) return null;
            return new BitmapImage(u) { DecodePixelWidth = width, DecodePixelType = DecodePixelType.Logical };
        }
    }
}

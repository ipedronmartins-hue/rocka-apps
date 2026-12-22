using System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace Tempo
{
    // Icones do tempo desenhados com formas (sem imagens): sol, nuvens, chuva, trovoada, neve e nevoeiro.
    // O tipo sai do texto do IPMA ("Aguaceiros", "Céu limpo"...), nao dos numeros, que mudam.
    internal static class WeatherIcon
    {
        public static string Kind(string description)
        {
            string d = (description ?? string.Empty).ToLowerInvariant();
            if (d.Contains("trovoada")) return "storm";
            if (d.Contains("neve") || d.Contains("geada") || d.Contains("granizo")) return "snow";
            if (d.Contains("chuva") || d.Contains("aguaceiro") || d.Contains("chuvisco")) return "rain";
            if (d.Contains("nevoeiro") || d.Contains("neblina")) return "fog";
            if (d.Contains("limpo")) return "sun";
            if (d.Contains("pouco nublado") || d.Contains("parcialmente") || d.Contains("per") && d.Contains("nublado") || d.Contains("nuvens altas")) return "partly";
            if (d.Contains("nublado") || d.Contains("encoberto") || d.Contains("nuvens")) return "cloud";
            return "partly";
        }

        /// <summary>Gradiente de fundo adequado ao tipo de tempo.</summary>
        public static Brush Sky(string kind)
        {
            Color top, bottom;
            switch (kind)
            {
                case "sun": top = Rgb(0x1565C0); bottom = Rgb(0x64B5F6); break;
                case "partly": top = Rgb(0x1976D2); bottom = Rgb(0x90A4AE); break;
                case "cloud": top = Rgb(0x455A64); bottom = Rgb(0x90A4AE); break;
                case "rain": top = Rgb(0x263238); bottom = Rgb(0x607D8B); break;
                case "storm": top = Rgb(0x1B1B1F); bottom = Rgb(0x546E7A); break;
                case "snow": top = Rgb(0x607D8B); bottom = Rgb(0xCFD8DC); break;
                default: top = Rgb(0x546E7A); bottom = Rgb(0xB0BEC5); break;   // nevoeiro
            }
            LinearGradientBrush brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1) };
            brush.GradientStops.Add(new GradientStop { Color = top, Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = bottom, Offset = 1 });
            return brush;
        }

        public static UIElement Create(string kind, double size)
        {
            Canvas c = new Canvas { Width = 100, Height = 100 };
            switch (kind)
            {
                case "sun": Sun(c, 50, 50, 1.0); break;
                case "partly": Sun(c, 36, 38, 0.7); Cloud(c, 4, 18, 1.0, Rgb(0xF5F5F5)); break;
                case "cloud": Cloud(c, 0, 8, 1.0, Rgb(0xECEFF1)); break;
                case "rain": Cloud(c, 0, -6, 1.0, Rgb(0xCFD8DC)); Drops(c, 3); break;
                case "storm": Cloud(c, 0, -8, 1.0, Rgb(0x90A4AE)); Bolt(c); break;
                case "snow": Cloud(c, 0, -6, 1.0, Rgb(0xECEFF1)); Flakes(c); break;
                default: Fog(c); break;
            }
            return new Viewbox { Width = size, Height = size, Child = c };
        }

        private static Color Rgb(int rgb)
        {
            return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        private static void Put(Canvas c, UIElement e, double left, double top)
        {
            Canvas.SetLeft(e, left);
            Canvas.SetTop(e, top);
            c.Children.Add(e);
        }

        private static void Disc(Canvas c, double cx, double cy, double r, Color color)
        {
            Put(c, new Ellipse { Width = 2 * r, Height = 2 * r, Fill = new SolidColorBrush(color) }, cx - r, cy - r);
        }

        private static void Sun(Canvas c, double cx, double cy, double k)
        {
            Color yellow = Rgb(0xFFD54F);
            Disc(c, cx, cy, 17 * k, yellow);
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                c.Children.Add(new Line
                {
                    X1 = cx + Math.Cos(a) * 25 * k, Y1 = cy + Math.Sin(a) * 25 * k,
                    X2 = cx + Math.Cos(a) * 37 * k, Y2 = cy + Math.Sin(a) * 37 * k,
                    Stroke = new SolidColorBrush(yellow), StrokeThickness = 5 * k, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                });
            }
        }

        private static void Cloud(Canvas c, double x, double y, double k, Color color)
        {
            Put(c, new Rectangle { Width = 64 * k, Height = 24 * k, RadiusX = 12 * k, RadiusY = 12 * k, Fill = new SolidColorBrush(color) }, x + 18 * k, y + 52 * k);
            Disc(c, x + 38 * k, y + 52 * k, 15 * k, color);
            Disc(c, x + 57 * k, y + 44 * k, 19 * k, color);
            Disc(c, x + 71 * k, y + 56 * k, 13 * k, color);
        }

        private static void Drops(Canvas c, int n)
        {
            for (int i = 0; i < n; i++)
            {
                double x = 34 + i * 16;
                c.Children.Add(new Line { X1 = x + 4, Y1 = 76, X2 = x - 2, Y2 = 92, Stroke = new SolidColorBrush(Rgb(0x4FC3F7)), StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }
        }

        private static void Bolt(Canvas c)
        {
            Polygon bolt = new Polygon { Fill = new SolidColorBrush(Rgb(0xFFEB3B)) };
            foreach (double[] p in new[] { new[] { 54.0, 66 }, new[] { 40.0, 86 }, new[] { 50.0, 86 }, new[] { 44.0, 100 }, new[] { 64.0, 78 }, new[] { 54.0, 78 } })
                bolt.Points.Add(new Windows.Foundation.Point(p[0], p[1]));
            c.Children.Add(bolt);
        }

        private static void Flakes(Canvas c)
        {
            for (int i = 0; i < 3; i++) Disc(c, 36 + i * 16, 84 + (i % 2) * 6, 4.5, Colors.White);
        }

        private static void Fog(Canvas c)
        {
            for (int i = 0; i < 4; i++)
            {
                Put(c, new Rectangle { Width = 70 - (i % 2) * 14, Height = 8, RadiusX = 4, RadiusY = 4, Fill = new SolidColorBrush(Rgb(0xECEFF1)) }, 15 + (i % 2) * 14, 24 + i * 15);
            }
        }
    }
}

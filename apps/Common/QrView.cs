using System;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Display;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace Rocka
{
    /// <summary>A QR code on screen, for another phone's camera: whole device pixels per module (no blur) and the white margin readers need.</summary>
    internal static class QrView
    {
        private const int Margin = 4;   // modules, as the standard asks

        public static Image Make(string text, double size)
        {
            bool[,] dots = Zap.QrMatrix.Build(text);
            int n = dots.GetLength(0) + 2 * Margin;
            double raw = DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel;
            int each = Math.Max(1, (int)(size * raw / n)), side = n * each;
            byte[] pixels = new byte[side * side * 4];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    int r = y / each - Margin, c = x / each - Margin;
                    bool dark = r >= 0 && c >= 0 && r < n - 2 * Margin && c < n - 2 * Margin && dots[r, c];
                    int at = (y * side + x) * 4;
                    pixels[at] = pixels[at + 1] = pixels[at + 2] = dark ? (byte)0 : (byte)255;
                    pixels[at + 3] = 255;
                }
            WriteableBitmap picture = new WriteableBitmap(side, side);
            using (System.IO.Stream s = picture.PixelBuffer.AsStream()) s.Write(pixels, 0, pixels.Length);
            picture.Invalidate();
            return new Image { Source = picture, Width = side / raw, Height = side / raw, Stretch = Windows.UI.Xaml.Media.Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }
}

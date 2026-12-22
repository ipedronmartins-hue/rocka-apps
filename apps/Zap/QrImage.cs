using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.UI.Xaml.Media.Imaging;

namespace Zap
{
    // Desenha o QR de emparelhamento num bitmap: preto sobre branco, com a margem de 4 modulos que os leitores esperam.
    internal static class QrImage
    {
        private const int Quiet = 4;
        private const int Scale = 7;

        public static WriteableBitmap Create(string text)
        {
            bool[,] modules = QrMatrix.Build(text);
            int n = modules.GetLength(0);
            int size = (n + Quiet * 2) * Scale;

            byte[] pixels = new byte[size * size * 4];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = 255; // branco opaco (B, G, R, A)

            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    if (!modules[x, y]) continue;
                    for (int dy = 0; dy < Scale; dy++)
                    {
                        for (int dx = 0; dx < Scale; dx++)
                        {
                            int index = (((y + Quiet) * Scale + dy) * size + (x + Quiet) * Scale + dx) * 4;
                            pixels[index] = 0;
                            pixels[index + 1] = 0;
                            pixels[index + 2] = 0;
                        }
                    }
                }
            }

            WriteableBitmap bitmap = new WriteableBitmap(size, size);
            using (Stream stream = bitmap.PixelBuffer.AsStream())
            {
                stream.Write(pixels, 0, pixels.Length);
            }
            bitmap.Invalidate();
            return bitmap;
        }
    }
}

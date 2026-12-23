using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Navegador
{
    /// <summary>
    /// A page's text and pictures laid out on A4 sheets and written as a PDF. The engine cannot print, so the sheets are drawn by the phone
    /// itself (every alphabet it can show) and go into the PDF as pictures, 150 dots per inch: made for reading and printing, not for copying from.
    /// </summary>
    internal sealed class Paper
    {
        // a sheet in points, which here are also the drawing's own units
        private const double W = 595, H = 842, Side = 45, Top = 45, Bottom = 50;
        private const int PixelsW = 1240, PixelsH = 1754, MaxSheets = 60, MaxPictures = 40;

        private readonly Canvas _host;
        private readonly Func<string, Task<IBuffer>> _picture;
        private readonly List<byte[]> _sheets = new List<byte[]>();
        private readonly Brush _ink = new SolidColorBrush(Colors.Black), _muted = new SolidColorBrush(Color.FromArgb(255, 90, 90, 90));
        private Grid _sheet;
        private StackPanel _body;
        private string _foot;
        private double _scale;
        private Action<int> _step;

        public Paper(Canvas host, Func<string, Task<IBuffer>> picture) { _host = host; _picture = picture; }

        public async Task<byte[]> MakeAsync(string title, string address, List<Piece> pieces, Action<int> step)
        {
            _foot = address.Length > 90 ? address.Substring(0, 90) + "…" : address;
            _step = step;
            try
            {
                NewSheet();
                await AddAsync(Words(title, 20, true, 0, 10));
                await AddAsync(Words(address + " · " + DateTime.Now.ToString("d", Rocka.Lang.Dates), 8, false, 0, 12, _muted));
                int pictures = 0;
                DateTime until = DateTime.UtcNow.AddSeconds(90);   // for the pictures: the text never waits longer
                foreach (Piece p in pieces)
                {
                    if (_sheets.Count >= MaxSheets) break;
                    if (p.Kind == "img")
                    {
                        if (pictures++ >= MaxPictures || DateTime.UtcNow > until) continue;
                        FrameworkElement img = await PictureAsync(p.Text);
                        if (img != null) await AddAsync(img);
                        continue;
                    }
                    if (p.Kind == "h" && p.Text == title) continue;   // already at the top
                    foreach (string part in Split(p.Text, 900))
                        await AddAsync(p.Kind == "h" ? Words(part, 14, true, 0, 6) : p.Kind == "li" ? Words("•  " + part, 10.5, false, 12, 4) : p.Kind == "q" ? Words(part, 10.5, false, 18, 8, _muted) : Words(part, 10.5, false, 0, 7));
                }
                if (_body.Children.Count > 0) await EndSheetAsync();
            }
            finally { _host.Children.Clear(); }
            return await Task.Run(() => Write(title));
        }

        // a paragraph longer than a sheet could never be placed: cut between words
        private static IEnumerable<string> Split(string s, int max)
        {
            while (s.Length > max)
            {
                int at = s.LastIndexOf(' ', max);
                if (at < max / 2) at = max;
                if (char.IsHighSurrogate(s[at - 1])) at--;
                yield return s.Substring(0, at);
                s = s.Substring(at).TrimStart();
            }
            if (s.Length > 0) yield return s;
        }

        private TextBlock Words(string text, double size, bool strong, double left, double under, Brush ink = null)
        {
            return new TextBlock { Text = text, FontFamily = new FontFamily(strong ? "Segoe UI Semibold" : "Segoe UI"), FontSize = size, Foreground = ink ?? _ink, TextWrapping = TextWrapping.Wrap, IsTextScaleFactorEnabled = false, LineHeight = size * 1.4, Margin = new Thickness(left, strong ? 6 : 0, 0, under) };
        }

        private async Task<FrameworkElement> PictureAsync(string url)
        {
            try
            {
                IBuffer data = await _picture(url);
                if (data == null || data.Length < 200) return null;
                using (InMemoryRandomAccessStream s = new InMemoryRandomAccessStream())
                {
                    await s.WriteAsync(data);
                    s.Seek(0);
                    BitmapImage b = new BitmapImage { DecodePixelWidth = 900 };
                    await b.SetSourceAsync(s);
                    if (b.PixelWidth < 1 || b.PixelHeight < 1) return null;
                    double w = Math.Min(W - 2 * Side, b.PixelWidth * 0.6), h = w * b.PixelHeight / b.PixelWidth, most = 420;
                    if (h > most) { w = w * most / h; h = most; }
                    return new Image { Source = b, Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 10) };
                }
            }
            catch (Exception ex) { Log.Write("pdf: imagem " + ex.Message); return null; }   // the sheet goes on without it
        }

        private void NewSheet()
        {
            _body = new StackPanel { Width = W - 2 * Side, Margin = new Thickness(Side, Top, Side, 0), VerticalAlignment = VerticalAlignment.Top };
            _sheet = new Grid { Width = W, Height = H, Background = new SolidColorBrush(Colors.White), RequestedTheme = ElementTheme.Light };
            _sheet.Children.Add(_body);
            _sheet.Children.Add(new TextBlock { Text = _foot, FontFamily = new FontFamily("Segoe UI"), FontSize = 7, IsTextScaleFactorEnabled = false, Foreground = _muted, Margin = new Thickness(Side, 0, 80, 22), VerticalAlignment = VerticalAlignment.Bottom, TextTrimming = TextTrimming.CharacterEllipsis });
            _sheet.Children.Add(new TextBlock { Text = (_sheets.Count + 1).ToString(), FontFamily = new FontFamily("Segoe UI"), FontSize = 7, IsTextScaleFactorEnabled = false, Foreground = _muted, Margin = new Thickness(0, 0, Side, 22), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right });
            _host.Children.Clear();
            _host.Children.Add(_sheet);
        }

        private async Task AddAsync(FrameworkElement e)
        {
            _body.Children.Add(e);
            _host.UpdateLayout();   // only on the sheet itself does a text know its real height
            if (_body.ActualHeight <= H - Top - Bottom || _body.Children.Count == 1) return;
            _body.Children.Remove(e);
            await EndSheetAsync();
            NewSheet();
            _body.Children.Add(e);
        }

        private async Task EndSheetAsync()
        {
            _host.UpdateLayout();
            await Task.Delay(60);   // a picture just put there needs a frame to be drawn
            RenderTargetBitmap r = new RenderTargetBitmap();
            if (_scale == 0)
            {
                // the size asked for is multiplied by the screen's scale on some phones: learned from a small one, or a sheet could take 140 MB
                await r.RenderAsync(_sheet, 100, 141);
                _scale = Math.Max(1, r.PixelWidth / 100.0);
                Log.Write("pdf: escala " + _scale);
                r = new RenderTargetBitmap();
            }
            await r.RenderAsync(_sheet, (int)(PixelsW / _scale), (int)(PixelsH / _scale));
            IBuffer px = await r.GetPixelsAsync();
            using (InMemoryRandomAccessStream s = new InMemoryRandomAccessStream())
            {
                BitmapPropertySet how = new BitmapPropertySet();
                how.Add("ImageQuality", new BitmapTypedValue(0.82, Windows.Foundation.PropertyType.Single));
                BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, s, how);
                enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)r.PixelWidth, (uint)r.PixelHeight, 150, 150, px.ToArray());
                // every sheet the same size, whatever the phone drew
                enc.BitmapTransform.ScaledWidth = PixelsW;
                enc.BitmapTransform.ScaledHeight = PixelsH;
                enc.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
                await enc.FlushAsync();
                byte[] jpg = new byte[s.Size];
                s.Seek(0);
                await s.ReadAsync(jpg.AsBuffer(), (uint)jpg.Length, InputStreamOptions.None);
                _sheets.Add(jpg);
            }
            _host.Children.Clear();
            _step(_sheets.Count);
        }

        // ---- the file ----

        private byte[] Write(string title)
        {
            using (MemoryStream m = new MemoryStream())
            {
                List<long> at = new List<long>();
                Action<string> put = s => { byte[] b = Encoding.UTF8.GetBytes(s); m.Write(b, 0, b.Length); };
                Action<string> obj = s => { at.Add(m.Position); put(at.Count + " 0 obj\n" + s + "\nendobj\n"); };
                put("%PDF-1.4\n%\u00e2\u00e3\n");
                obj("<< /Type /Catalog /Pages 2 0 R >>");
                obj("<< /Type /Pages /Count " + _sheets.Count + " /Kids [" + string.Join(" ", _sheets.Select((x, i) => (4 + i * 3) + " 0 R")) + "] >>");
                obj("<< /Title <FEFF" + string.Concat(Encoding.BigEndianUnicode.GetBytes(title).Select(b => b.ToString("X2"))) + "> /Producer (Metro) >>");
                foreach (byte[] jpg in _sheets)
                {
                    int n = at.Count + 1;
                    obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /I " + (n + 1) + " 0 R >> >> /Contents " + (n + 2) + " 0 R >>");
                    at.Add(m.Position);
                    put((n + 1) + " 0 obj\n<< /Type /XObject /Subtype /Image /Width " + PixelsW + " /Height " + PixelsH + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + jpg.Length + " >>\nstream\n");
                    m.Write(jpg, 0, jpg.Length);
                    put("\nendstream\nendobj\n");
                    const string Draw = "q 595 0 0 842 0 0 cm /I Do Q";
                    obj("<< /Length " + Draw.Length + " >>\nstream\n" + Draw + "\nendstream");
                }
                long xref = m.Position;
                put("xref\n0 " + (at.Count + 1) + "\n0000000000 65535 f \n");
                foreach (long a in at) put(a.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
                put("trailer\n<< /Size " + (at.Count + 1) + " /Root 1 0 R /Info 3 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
                return m.ToArray();
            }
        }
    }
}

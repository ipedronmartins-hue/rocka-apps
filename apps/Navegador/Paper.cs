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
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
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
        private const double W = 595, H = 842, Side = 28, Top = 26, Bottom = 36;
        private const int PixelsW = 1240, PixelsH = 1754, MaxSheets = 60, MaxPictures = 40;

        private readonly Canvas _host;
        private readonly Func<string, Task<IBuffer>> _picture;
        private readonly List<byte[]> _sheets = new List<byte[]>();
        private readonly Color _paper;   // the colour the page itself is painted with
        private readonly Brush _muted;
        private Grid _sheet;
        private StackPanel _body;
        private string _foot;
        private double _scale;
        private Action<int> _step;

        public Paper(Canvas host, Func<string, Task<IBuffer>> picture, string behind)
        {
            _host = host;
            _picture = picture;
            _paper = Parse(behind, Colors.White);
            byte grey = (byte)(Light(_paper) > 0.3 ? 90 : 170);
            _muted = new SolidColorBrush(Color.FromArgb(255, grey, grey, grey));
        }

        public async Task<byte[]> MakeAsync(string title, string address, List<Piece> pieces, Action<int> step)
        {
            _foot = address.Length > 90 ? address.Substring(0, 90) + "…" : address;
            _step = step;
            try
            {
                NewSheet();
                await AddAsync(Small(address + " · " + DateTime.Now.ToString("d", Rocka.Lang.Dates)));
                if (!pieces.Any(p => p.Kind == "h")) await AddAsync(Block(new Piece { Kind = "h", Text = title, Size = 26, Bold = true }, true));
                int pictures = 0;
                DateTime until = DateTime.UtcNow.AddSeconds(90);   // for the pictures: the text never waits longer
                foreach (Piece p in pieces)
                {
                    if (_sheets.Count >= MaxSheets) break;
                    if (p.Kind == "img")
                    {
                        if (pictures++ >= MaxPictures || DateTime.UtcNow > until) continue;
                        FrameworkElement img = await PictureAsync(p.Text, p.Wide);
                        if (img != null) await AddAsync(img);
                        continue;
                    }
                    if (p.Cells != null && p.Cells.Count <= 6 && p.Text.Length < 400) { await AddAsync(Row(p)); continue; }
                    // a paragraph longer than a sheet could never be placed: the bigger the letters, the fewer in one go
                    double big = Points(p.Size);
                    List<Piece> parts = Split(p, (int)Math.Max(90, 900 * Math.Min(1, 121 / (big * big))));
                    for (int i = 0; i < parts.Count; i++) await AddAsync(Block(parts[i], i == parts.Count - 1));
                }
                if (_body.Children.Count > 0) await EndSheetAsync();
            }
            finally { _host.Children.Clear(); }
            return await Task.Run(() => Write(title));
        }

        /// <summary>The page's own sizes, made for a screen, as printing takes them: the usual 16 is 11.5 points.</summary>
        private static double Points(double size) { return size <= 0 ? 10.5 : Math.Min(30, Math.Max(7, size * 0.72)); }

        // cut between words, the look of each run kept
        private static List<Piece> Split(Piece p, int max)
        {
            List<Piece> all = new List<Piece>();
            if (p.Text.Length <= max) { all.Add(p); return all; }
            List<Piece> runs = p.Runs ?? new List<Piece> { new Piece { Text = p.Text, Size = p.Size, Bold = p.Bold, Italic = p.Italic, Under = p.Under, Ink = p.Ink } };
            Piece now = null;
            int room = 0;
            foreach (Piece r in runs)
            {
                string s = r.Text;
                while (s.Length > 0)
                {
                    if (now == null) { now = new Piece { Kind = p.Kind, Text = string.Empty, Size = p.Size, Behind = p.Behind, Side = p.Side, Mark = all.Count == 0 ? p.Mark : string.Empty, GoesOn = p.GoesOn, Runs = new List<Piece>() }; room = max; }
                    int at = s.Length;
                    if (at > room)
                    {
                        at = s.LastIndexOf(' ', room);
                        if (at < room / 2) at = room;
                        if (at > 0 && char.IsHighSurrogate(s[at - 1])) at--;
                    }
                    if (at > 0) now.Runs.Add(new Piece { Text = s.Substring(0, at), Size = r.Size, Bold = r.Bold, Italic = r.Italic, Under = r.Under, Ink = r.Ink });
                    room -= at;
                    s = s.Substring(at);
                    if (s.Length == 0 && room > 0) continue;
                    s = s.TrimStart();
                    if (now.Runs.Count > 0) all.Add(now);
                    now = null;
                }
            }
            if (now != null && now.Runs.Count > 0) all.Add(now);
            return all;
        }

        private static Color Parse(string six, Color or)
        {
            int n;
            return !string.IsNullOrEmpty(six) && int.TryParse(six, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n) ? Color.FromArgb(255, (byte)(n >> 16), (byte)(n >> 8), (byte)n) : or;
        }

        private static double Light(Color c)
        {
            Func<byte, double> part = b => { double v = b / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); };
            return 0.2126 * part(c.R) + 0.7152 * part(c.G) + 0.0722 * part(c.B);
        }

        // white words over a picture of the page, which is not on the sheet, would be white on white
        private Brush Ink(string six, Color behind)
        {
            Color c = Parse(six, Colors.Black);
            double a = Light(c), b = Light(behind);
            if ((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05) < 1.7) c = b > 0.3 ? Colors.Black : Colors.White;
            return new SolidColorBrush(c);
        }

        private TextBlock Words(double size)
        {
            return new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = size, TextWrapping = TextWrapping.Wrap, IsTextScaleFactorEnabled = false, LineHeight = size * 1.35 };
        }

        private TextBlock Small(string text)
        {
            TextBlock t = Words(7);
            t.Text = text;
            t.Foreground = _muted;
            t.Margin = new Thickness(0, 0, 0, 8);
            return t;
        }

        private static void Style(TextElement to, Piece r, Brush ink)
        {
            to.FontSize = Points(r.Size);
            to.FontWeight = r.Bold ? FontWeights.SemiBold : FontWeights.Normal;
            to.FontStyle = r.Italic ? FontStyle.Italic : FontStyle.Normal;
            to.Foreground = ink;
            if (r.Under) to.TextDecorations = TextDecorations.Underline;
        }

        private FrameworkElement Block(Piece p, bool last)
        {
            Color behind = Parse(p.Behind, _paper);
            double size = Points(p.Size);
            TextBlock t = Words(size);
            t.TextAlignment = p.Side == "c" ? TextAlignment.Center : p.Side == "r" ? TextAlignment.Right : TextAlignment.Left;
            foreach (Piece r in p.Runs ?? new List<Piece> { p })
            {
                Run x = new Run { Text = r.Text };
                Style(x, r, Ink(r.Ink, behind));
                t.Inlines.Add(x);
            }
            double left = p.Kind == "li" ? 14 : p.Kind == "q" ? 18 : 0, over = p.Kind == "h" ? size * 0.35 : 0, under = !last ? 0 : p.GoesOn ? 1 : p.Kind == "li" ? 3 : size * 0.55;
            FrameworkElement what = t;
            if (!string.IsNullOrEmpty(p.Mark))
            {
                Grid g = new Grid();
                TextBlock m = Words(size);
                m.Text = p.Mark;
                m.Foreground = Ink(p.Ink, behind);
                m.HorizontalAlignment = HorizontalAlignment.Left;
                left = Math.Max(14, size * (0.6 + 0.55 * p.Mark.Length));
                t.Margin = new Thickness(left, 0, 0, 0);
                g.Children.Add(m);
                g.Children.Add(t);
                what = g;
                left = 0;
            }
            return Boxed(what, p.Behind, behind, left, over, under);
        }

        // with a colour of its own behind it the space around is part of the box, so that those one after the other make one
        private static FrameworkElement Boxed(FrameworkElement what, string has, Color behind, double left, double over, double under)
        {
            if (string.IsNullOrEmpty(has)) { what.Margin = new Thickness(what.Margin.Left + left, over, 0, under); return what; }
            return new Border { Background = new SolidColorBrush(behind), Padding = new Thickness(8 + left, over + 3, 8, under + 1), Child = what };
        }

        private FrameworkElement Row(Piece p)
        {
            Color behind = Parse(p.Behind, _paper);
            Grid g = new Grid { BorderBrush = _muted, BorderThickness = new Thickness(0, 0, 0, 0.5) };
            for (int i = 0; i < p.Cells.Count; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition());
                TextBlock t = Words(Points(p.Size));
                Run x = new Run { Text = p.Cells[i] };
                Style(x, p, Ink(p.Ink, behind));
                t.Inlines.Add(x);
                t.Margin = new Thickness(0, 2, 6, 3);
                Grid.SetColumn(t, i);
                g.Children.Add(t);
            }
            return Boxed(g, p.Behind, behind, 0, 0, 0);
        }

        private async Task<FrameworkElement> PictureAsync(string url, double wide)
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
                    double w = Math.Min(W - 2 * Side, wide > 0 ? (W - 2 * Side) * wide : b.PixelWidth * 0.6), h = w * b.PixelHeight / b.PixelWidth, most = 460;
                    if (h > most) { w = w * most / h; h = most; }
                    return new Image { Source = b, Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 10) };
                }
            }
            catch (Exception ex) { Log.Write("pdf: imagem " + ex.Message); return null; }   // the sheet goes on without it
        }

        private void NewSheet()
        {
            _body = new StackPanel { Width = W - 2 * Side, Margin = new Thickness(Side, Top, Side, 0), VerticalAlignment = VerticalAlignment.Top };
            _sheet = new Grid { Width = W, Height = H, Background = new SolidColorBrush(_paper), RequestedTheme = ElementTheme.Light };
            _sheet.Children.Add(_body);
            _sheet.Children.Add(new TextBlock { Text = _foot, FontFamily = new FontFamily("Segoe UI"), FontSize = 7, IsTextScaleFactorEnabled = false, Foreground = _muted, Margin = new Thickness(Side, 0, 80, 16), VerticalAlignment = VerticalAlignment.Bottom, TextTrimming = TextTrimming.CharacterEllipsis });
            _sheet.Children.Add(new TextBlock { Text = (_sheets.Count + 1).ToString(), FontFamily = new FontFamily("Segoe UI"), FontSize = 7, IsTextScaleFactorEnabled = false, Foreground = _muted, Margin = new Thickness(0, 0, Side, 16), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right });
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

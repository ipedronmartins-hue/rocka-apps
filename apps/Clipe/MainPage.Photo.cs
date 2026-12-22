using System;
using System.Numerics;
using System.Threading.Tasks;
using Clipe.Efeitos;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;

namespace Clipe
{
    public sealed partial class MainPage
    {
        // shapes: width / height (0: the photo's own)
        internal static readonly string[] ShapeNames = { "original", "quadrado 1:1 (feed)", "vertical 4:5 (feed)", "história 9:16 (stories, reels, estados)", "horizontal 16:9" };
        internal static readonly double[] ShapeRatios = { 0, 1, 4.0 / 5, 9.0 / 16, 16.0 / 9 };
        private static readonly string[] TextStyleNames = { "letra com sombra", "letra numa faixa", "letra com contorno" };
        private static readonly string[] TextColorNames = { "branco", "preto", "amarelo", "laranja" };
        private static readonly Color[] TextColors = { Colors.White, Colors.Black, Color.FromArgb(255, 255, 214, 0), Color.FromArgb(255, 232, 89, 12) };
        private const uint MaxSide = 2048;   // a photo is read at most this big: a 20 MP picture whole would not fit beside the app on 1 GB

        private CanvasBitmap _photo;
        private int _turns;                       // quarter turns clockwise
        private Vector2 _textAt = new Vector2(0.5f, 0.85f);   // the words' centre, as a share of the cut picture
        private bool _photoReady;

        private void SetUpPhoto()
        {
            Fill(PhotoShape, ShapeNames, 0);
            Fill(PhotoFilter, FilterNames, 0);
            Fill(PhotoTextStyle, TextStyleNames, 0);
            Fill(PhotoTextColor, TextColorNames, 0);
            Unloaded += (s, e) => { PhotoCanvas.RemoveFromVisualTree(); PhotoCanvas = null; };
            _photoReady = true;
        }

        private async void ShootPhoto_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CameraCaptureUI cam = new CameraCaptureUI();
                cam.PhotoSettings.Format = CameraCaptureUIPhotoFormat.Jpeg;
                cam.PhotoSettings.MaxResolution = CameraCaptureUIMaxPhotoResolution.Large3M;
                StorageFile f = await cam.CaptureFileAsync(CameraCaptureUIMode.Photo);
                if (f != null) await OpenPhotoAsync(f);
            }
            catch (Exception ex) { PhotoStatus.Text = L("A câmara não abriu: ") + Rocka.Falhas.Say(ex); }
        }

        private async void PickPhoto_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FileOpenPicker p = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                foreach (string t in new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif" }) p.FileTypeFilter.Add(t);
                StorageFile f = await p.PickSingleFileAsync();
                if (f != null) await OpenPhotoAsync(f);
            }
            catch (Exception ex) { PhotoStatus.Text = L("Não consegui abrir a foto: ") + Rocka.Falhas.Say(ex); }
        }

        private async Task OpenPhotoAsync(StorageFile f)
        {
            PhotoStatus.Text = string.Empty;
            SharePhoto.Visibility = Visibility.Collapsed;
            CanvasBitmap fresh = await LoadSmallAsync(CanvasDevice.GetSharedDevice(), f, MaxSide);
            CanvasBitmap old = _photo;
            _photo = fresh;   // the new one in place before the old one goes: a redraw in between never meets a freed picture
            old?.Dispose();
            _turns = 0;
            _textAt = new Vector2(0.5f, 0.85f);
            PhotoEdit.Visibility = Visibility.Visible;
            PhotoHint.Visibility = Visibility.Collapsed;
            PhotoCanvas.Invalidate();
        }

        /// <summary>A picture read at most "max" on its long side, turned the way the camera held it.</summary>
        internal static async Task<CanvasBitmap> LoadSmallAsync(ICanvasResourceCreator rc, StorageFile f, uint max)
        {
            using (IRandomAccessStream s = await f.OpenReadAsync())
            {
                BitmapDecoder d = await BitmapDecoder.CreateAsync(s);
                uint w = d.OrientedPixelWidth, h = d.OrientedPixelHeight;
                double k = Math.Min(1.0, (double)max / Math.Max(w, h));
                BitmapTransform t = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, Math.Round(d.PixelWidth * k)), ScaledHeight = (uint)Math.Max(1, Math.Round(d.PixelHeight * k)), InterpolationMode = BitmapInterpolationMode.Fant };
                using (SoftwareBitmap sb = await d.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, t, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage))
                    return CanvasBitmap.CreateFromSoftwareBitmap(rc, sb);
            }
        }

        private void Photo_Changed(object sender, SelectionChangedEventArgs e) { if (_photoReady) PhotoCanvas?.Invalidate(); }
        private void Photo_Slid(object sender, RangeBaseValueChangedEventArgs e) { if (_photoReady) PhotoCanvas?.Invalidate(); }
        private void PhotoText_Changed(object sender, TextChangedEventArgs e) { if (_photoReady) PhotoCanvas?.Invalidate(); }
        private void Rotate_Click(object sender, RoutedEventArgs e) { _turns = (_turns + 1) % 4; PhotoCanvas?.Invalidate(); }

        // ---- the picture as edited: turned, cut to its shape, its look, its words ----

        /// <summary>The cut, in the turned picture's pixels.</summary>
        internal static Rect Cut(double w, double h, double ratio, double pan)
        {
            if (ratio <= 0) return new Rect(0, 0, w, h);
            double cw = w, ch = h;
            if (w / h > ratio) cw = h * ratio; else ch = w / ratio;
            double x = (w - cw) / 2 * (1 + pan), y = (h - ch) / 2 * (1 + pan);
            return new Rect(Math.Max(0, Math.Min(w - cw, x)), Math.Max(0, Math.Min(h - ch, y)), cw, ch);
        }

        // the turned picture, its cut moved to (0,0)
        private ICanvasImage Turned(out Rect cut)
        {
            float w = (float)_photo.Size.Width, h = (float)_photo.Size.Height;
            Matrix3x2 m;
            switch (_turns)
            {
                case 1: m = Matrix3x2.CreateRotation((float)(Math.PI / 2)) * Matrix3x2.CreateTranslation(h, 0); break;
                case 2: m = Matrix3x2.CreateRotation((float)Math.PI) * Matrix3x2.CreateTranslation(w, h); break;
                case 3: m = Matrix3x2.CreateRotation((float)(-Math.PI / 2)) * Matrix3x2.CreateTranslation(0, w); break;
                default: m = Matrix3x2.Identity; break;
            }
            double tw = _turns % 2 == 1 ? h : w, th = _turns % 2 == 1 ? w : h;
            cut = Cut(tw, th, ShapeRatios[Math.Max(0, PhotoShape.SelectedIndex)], PhotoPan.Value);
            cut = new Rect(Math.Round(cut.X), Math.Round(cut.Y), Math.Max(1, Math.Floor(cut.Width)), Math.Max(1, Math.Floor(cut.Height)));
            m = m * Matrix3x2.CreateTranslation((float)-cut.X, (float)-cut.Y);
            ICanvasImage turned = new Transform2DEffect { Source = _photo, TransformMatrix = m, InterpolationMode = CanvasImageInterpolation.HighQualityCubic };
            return new CropEffect { Source = turned, BorderMode = EffectBorderMode.Hard, SourceRectangle = new Rect(0, 0, cut.Width, cut.Height) };
        }

        private ICanvasImage Looked(ICanvasImage img)
        {
            return Look.Apply(img, Math.Max(0, PhotoFilter.SelectedIndex), PhotoAmount.Value / 100, PhotoLight.Value / 100 * 1.5, PhotoContrast.Value / 100, PhotoSat.Value / 100, PhotoWarm.Value / 100);
        }

        /// <summary>Draws the edited picture into a box of the given size (the cut fills it).</summary>
        private void DrawEdited(CanvasDrawingSession ds, Rect box)
        {
            Rect cut;
            ICanvasImage img = Looked(Turned(out cut));
            float k = (float)(box.Width / cut.Width);
            ds.DrawImage(new Transform2DEffect { Source = img, TransformMatrix = Matrix3x2.CreateScale(k) * Matrix3x2.CreateTranslation((float)box.X, (float)box.Y), InterpolationMode = CanvasImageInterpolation.HighQualityCubic });
            DrawWords(ds, box, PhotoText.Text, Math.Max(0, PhotoTextStyle.SelectedIndex), TextColors[Math.Max(0, PhotoTextColor.SelectedIndex)], PhotoTextSize.Value / 100, _textAt);
        }

        /// <summary>Words over a picture: centred at "at" (shares of the box), "size" a share of the box's short side.</summary>
        internal static void DrawWords(CanvasDrawingSession ds, Rect box, string text, int style, Color color, double size, Vector2 at)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            float px = (float)(Math.Min(box.Width, box.Height) * size);
            using (CanvasTextFormat f = new CanvasTextFormat { FontFamily = "Segoe UI", FontWeight = Windows.UI.Text.FontWeights.Bold, FontSize = Math.Max(6, px), HorizontalAlignment = CanvasHorizontalAlignment.Center, WordWrapping = CanvasWordWrapping.Wrap })
            using (CanvasTextLayout layout = new CanvasTextLayout(ds, text.Trim(), f, (float)(box.Width * 0.9), (float)box.Height))
            {
                Rect b = layout.LayoutBounds;
                float x = (float)(box.X + box.Width * at.X - box.Width * 0.45);
                float y = (float)(box.Y + box.Height * at.Y - b.Height / 2 - b.Y);
                bool light = color.R + color.G + color.B > 380;
                Color back = light ? Color.FromArgb(150, 0, 0, 0) : Color.FromArgb(160, 255, 255, 255);
                if (style == 1)
                {
                    float pad = px * 0.35f;
                    ds.FillRectangle((float)(box.X + box.Width * at.X - b.Width / 2 - pad), (float)(y + b.Y - pad / 2), (float)b.Width + pad * 2, (float)b.Height + pad, back);
                }
                else if (style == 2)
                {
                    float o = Math.Max(1, px / 18);
                    Color edge = light ? Colors.Black : Colors.White;
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4;
                        ds.DrawTextLayout(layout, x + (float)Math.Cos(a) * o, y + (float)Math.Sin(a) * o, edge);
                    }
                }
                else ds.DrawTextLayout(layout, x + px / 16, y + px / 16, Color.FromArgb(140, 0, 0, 0));
                ds.DrawTextLayout(layout, x, y, color);
            }
        }

        // the screen's box for the cut picture: as big as fits, centred
        private Rect ScreenBox(Size canvas, out Rect cut)
        {
            Turned(out cut);
            double k = Math.Min(canvas.Width / cut.Width, canvas.Height / cut.Height);
            double w = cut.Width * k, h = cut.Height * k;
            return new Rect((canvas.Width - w) / 2, (canvas.Height - h) / 2, w, h);
        }

        private void PhotoCanvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
        {
            if (_photo == null) return;
            try
            {
                Rect cut;
                Rect box = ScreenBox(sender.Size, out cut);
                DrawEdited(args.DrawingSession, box);
            }
            catch (Exception) { }
        }

        // a touch on the picture moves the words there
        private void PhotoCanvas_Pointer(object sender, PointerRoutedEventArgs e)
        {
            if (_photo == null || string.IsNullOrWhiteSpace(PhotoText.Text)) return;
            if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse && !e.GetCurrentPoint(PhotoCanvas).Properties.IsLeftButtonPressed) return;
            Rect cut;
            Rect box = ScreenBox(PhotoCanvas.Size, out cut);
            Point p = e.GetCurrentPoint(PhotoCanvas).Position;
            _textAt = new Vector2((float)Math.Max(0.05, Math.Min(0.95, (p.X - box.X) / box.Width)), (float)Math.Max(0.05, Math.Min(0.95, (p.Y - box.Y) / box.Height)));
            PhotoCanvas.Invalidate();
            e.Handled = true;
        }

        /// <summary>The edited photo written as a JPEG (at most 1440 on its long side) into the given file.</summary>
        private async Task WritePhotoAsync(StorageFile file)
        {
            Rect cut;
            Turned(out cut);
            double k = Math.Min(1.0, 1440.0 / Math.Max(cut.Width, cut.Height));
            float w = (float)Math.Round(cut.Width * k), h = (float)Math.Round(cut.Height * k);
            using (CanvasRenderTarget rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), w, h, 96))
            {
                using (CanvasDrawingSession ds = rt.CreateDrawingSession())
                {
                    ds.Clear(Colors.Black);
                    DrawEdited(ds, new Rect(0, 0, w, h));
                }
                using (IRandomAccessStream s = await file.OpenAsync(FileAccessMode.ReadWrite))
                {
                    s.Size = 0;
                    await rt.SaveAsync(s, CanvasBitmapFileFormat.Jpeg, 0.92f);
                }
            }
        }

        private async void SavePhoto_Click(object sender, RoutedEventArgs e)
        {
            if (_photo == null || _busy) return;
            _busy = true;
            try
            {
                StorageFolder dir = await KnownFolders.PicturesLibrary.CreateFolderAsync("Clipe", CreationCollisionOption.OpenIfExists);
                StorageFile f = await dir.CreateFileAsync("clipe " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss") + ".jpg", CreationCollisionOption.GenerateUniqueName);
                await WritePhotoAsync(f);
                _shareFile = f;
                SharePhoto.Visibility = Visibility.Visible;
                PhotoStatus.Text = L("Guardada em Imagens > Clipe: ") + f.Name;
            }
            catch (Exception ex) { PhotoStatus.Text = L("A foto não ficou guardada: ") + Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
        }

        // the edited photo becomes a part of the video (kept in the app's folder)
        private async void PhotoToVideo_Click(object sender, RoutedEventArgs e)
        {
            if (_photo == null || _busy) return;
            _busy = true;
            try
            {
                StorageFolder dir = await ApplicationData.Current.LocalFolder.CreateFolderAsync("partes", CreationCollisionOption.OpenIfExists);
                StorageFile f = await dir.CreateFileAsync("foto.jpg", CreationCollisionOption.GenerateUniqueName);
                await WritePhotoAsync(f);
                await AddPartAsync(f, true);
                Tabs.SelectedItem = VideoTab;
            }
            catch (Exception ex) { PhotoStatus.Text = L("Não consegui pôr no vídeo: ") + Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
        }
    }
}

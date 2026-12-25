using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Pdf;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Documentos
{
    /// <summary>A sheet of the PDF: drawn only when it is on the screen or next to it.</summary>
    public sealed class PaginaPdf : INotifyPropertyChanged
    {
        internal int N; internal double Feitio; internal uint Tem;   // height over width; how wide the drawing it has is
        private double _w, _h; private ImageSource _pic;
        public double Largura { get { return _w; } } public double Altura { get { return _h; } } public ImageSource Desenho { get { return _pic; } } public bool Espera { get { return _pic == null; } }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Feita(double shape) { if (Math.Abs(shape - Feitio) < .002) return; double w = _w; Feitio = shape; _w = 0; Mede(w); }
        internal void Mede(double w) { if (_w == w) return; _w = w; _h = w * Feitio; Said("Largura"); Said("Altura"); }
        internal void Mostra(ImageSource pic, uint wide) { _pic = pic; Tem = wide; Said("Desenho"); Said("Espera"); }
        private void Said(string what) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(what)); }
        public override string ToString() { return Rocka.Lingua.T("página ", "page ") + (N + 1); }
    }

    public sealed partial class PdfPage : Page
    {
        private Aberto _it; private PdfDocument _doc; private List<PaginaPdf> _all; private readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1); private bool _gone, _asking; private ContentDialog _open; private const int MaxPages = 5000; private static readonly SemaphoreSlim _dialog = new SemaphoreSlim(1, 1); private double _zoom = 1;
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        public PdfPage()
        {
            this.InitializeComponent();
            GoButton.Label = T("ir para", "go to"); ShareButton.Label = T("partilhar", "share"); WordsButton.Label = T("copiar o texto desta página", "copy this page's text"); KeepButton.Label = T("guardar uma cópia", "save a copy");
            GoButton.IsEnabled = WordsButton.IsEnabled = false;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.None;   // it turns with the phone
            _it = e.Parameter as Aberto; if (_it == null) { Leave(); return; }
            NameText.Text = _it.Ficheiro.Name; Busy.Visibility = Visibility.Visible;
            try
            {
                _doc = await LoadAsync(_it.Ficheiro); if (_gone) return; if (_doc == null) { Leave(); return; }
                // all are taken to be like the first one until they are drawn: measuring hundreds would keep the person waiting
                List<PaginaPdf> all = new List<PaginaPdf>(); double shape = 1.4142; try { using (Windows.Data.Pdf.PdfPage p = _doc.GetPage(0)) shape = Shape(p) ?? shape; } catch (Exception) { }
                for (int i = 0; i < Math.Min(_doc.PageCount, (uint)MaxPages); i++) all.Add(new PaginaPdf { N = i, Feitio = shape });
                if (all.Count == 0) throw new InvalidOperationException("no pages");
                _all = all; Measure(); int at = Math.Max(0, Math.Min(_all.Count - 1, _it.Lugar.Onde)); _it.Lugar.De = _all.Count; Pages.ItemsSource = _all; Pages.SelectedIndex = at; GoButton.IsEnabled = _all.Count > 1; WordsButton.IsEnabled = true; Draw();
            }
            catch (Exception ex) { if (_gone) return; Recentes.Guardar(); await Telemovel.DizAsync(Known(ex) ? Rocka.Falhas.Say(ex) : T("Não consegui abrir este PDF. Pode estar estragado ou incompleto.", "I could not open this PDF. It may be broken or incomplete.")); Leave(); }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        private static bool Known(Exception ex) { return ex is System.IO.FileNotFoundException || ex is UnauthorizedAccessException || ex is OutOfMemoryException; }
        private static double? Shape(Windows.Data.Pdf.PdfPage p) { return p.Size.Width > 0 && p.Size.Height > 0 ? Math.Max(.02, Math.Min(50, p.Size.Height / p.Size.Width)) : (double?)null; }
        // one at a time in the whole app, and it does not outlive its page
        private async Task<bool> AskAsync(ContentDialog d) { await _dialog.WaitAsync(); try { if (_gone) return false; _open = d; return await d.ShowAsync() == ContentDialogResult.Primary && !_gone; } finally { _open = null; _dialog.Release(); } }
        private void Leave() { if (!_gone) Rocka.Falhas.Leave(this); }

        // a locked one asks for its password until it opens or is given up; the password is not kept
        private async Task<PdfDocument> LoadAsync(StorageFile f)
        {
            try { return await PdfDocument.LoadFromFileAsync(f); } catch (Exception ex) { if (!Locked(ex)) throw; }
            string say = T("Este PDF tem palavra-passe.", "This PDF has a password.");
            while (!_gone)
            {
                PasswordBox box = new PasswordBox(); StackPanel p = new StackPanel(); p.Children.Add(new TextBlock { Text = say, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) }); p.Children.Add(box);
                if (!await AskAsync(new ContentDialog { Title = f.Name, Content = p, PrimaryButtonText = T("abrir", "open"), SecondaryButtonText = T("cancelar", "cancel") })) return null;
                try { return await PdfDocument.LoadFromFileAsync(f, box.Password); } catch (Exception ex) { if (!Locked(ex)) throw; say = T("Não é essa. Tenta outra vez.", "That is not it. Try again."); }
            }
            return null;
        }
        private static bool Locked(Exception ex) { return unchecked((uint)ex.HResult) == 0x8007052B; }   // wrong password

        protected override void OnNavigatedFrom(NavigationEventArgs e) { _gone = true; if (_open != null) _open.Hide(); Marcar(); if (_all != null) foreach (PaginaPdf p in _all) if (p.Tem > 0) p.Mostra(null, 0); }

        internal void Marcar() { if (_all != null && Pages.SelectedIndex >= 0) _it.Lugar.Onde = Pages.SelectedIndex; Recentes.Guardar(); }

        private void Measure() { if (_all != null && Pages.ActualWidth > 0) foreach (PaginaPdf p in _all) p.Mede(Pages.ActualWidth); }
        private void Pages_SizeChanged(object sender, SizeChangedEventArgs e) { Measure(); Draw(); }

        private void Pages_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_all == null || Pages.SelectedIndex < 0) return;
            _zoom = 1; CountText.Text = (Pages.SelectedIndex + 1) + " / " + _all.Count + (_doc.PageCount > _all.Count ? T(" (de ", " (of ") + _doc.PageCount + ")" : string.Empty); _it.Lugar.Onde = Pages.SelectedIndex; Draw();
        }

        // this sheet first, then the ones beside it; the others give their memory back
        private async void Draw()
        {
            if (_all == null || _doc == null || Pages.ActualWidth <= 0) return;
            int at = Math.Max(0, Pages.SelectedIndex); foreach (PaginaPdf p in _all) if (p.Tem > 0 && Math.Abs(p.N - at) > 1) p.Mostra(null, 0);
            await DrawAsync(at, _zoom); await DrawAsync(at + 1, 1); await DrawAsync(at - 1, 1);
        }

        private async Task DrawAsync(int n, double zoom)
        {
            if (n < 0 || n >= _all.Count) return; PaginaPdf it = _all[n];
            await _one.WaitAsync();
            try
            {
                Func<bool> wanted = () => !_gone && Math.Abs(n - Pages.SelectedIndex) <= 1; if (!wanted()) return;
                // no more dots than the phone can hold: about ten million
                using (Windows.Data.Pdf.PdfPage m = _doc.GetPage((uint)n)) it.Feita(Shape(m) ?? it.Feitio);
                double wide = Math.Min(Pages.ActualWidth * DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel * zoom, Math.Sqrt(10e6 / it.Feitio)); uint w = (uint)Math.Max(100, wide), h = (uint)Math.Max(1, w * it.Feitio);
                if (it.Tem >= w * .95) return;
                using (InMemoryRandomAccessStream s = new InMemoryRandomAccessStream())
                {
                    using (Windows.Data.Pdf.PdfPage p = _doc.GetPage((uint)n)) await p.RenderToStreamAsync(s, new PdfPageRenderOptions { DestinationWidth = w, DestinationHeight = h });
                    if (!wanted()) return; BitmapImage b = new BitmapImage(); await b.SetSourceAsync(s); if (wanted()) it.Mostra(b, w);
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("pdf", ex, "page"); }   // a sheet that cannot be drawn stays white; the others go on
            finally { _one.Release(); }
        }

        // ---- closer ----

        private void Page_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args) { ((ScrollViewer)sender).ChangeView(0, 0, 1, true); }
        private void Page_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            ScrollViewer v = (ScrollViewer)sender; if (e.IsIntermediate || v.DataContext != Pages.SelectedItem || Math.Abs(v.ZoomFactor - _zoom) < .15) return;
            _zoom = v.ZoomFactor; if (_zoom > 1.2) Draw();
        }
        private void Page_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            ScrollViewer v = (ScrollViewer)sender; if (v.ZoomFactor > 1.2) { v.ChangeView(0, 0, 1); return; }
            const float To = 2.5f; Windows.Foundation.Point at = e.GetPosition((UIElement)v.Content); v.ChangeView(at.X * To - v.ViewportWidth / 2, at.Y * To - v.ViewportHeight / 2, To);
        }

        // ---- the bar ----

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            if (_all == null || _asking) return; _asking = true;
            try
            {
                TextBox box = new TextBox { InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } }, PlaceholderText = "1 - " + _all.Count, MaxLength = 6 };
                ContentDialog d = new ContentDialog { Title = T("ir para a página", "go to page"), Content = box, PrimaryButtonText = T("ir", "go"), SecondaryButtonText = T("cancelar", "cancel") }; int n;
                if (await AskAsync(d) && int.TryParse(box.Text, out n)) Pages.SelectedIndex = Math.Max(1, Math.Min(_all.Count, n)) - 1;
            }
            catch (Exception) { }
            finally { _asking = false; }
        }

        private void Share_Click(object sender, RoutedEventArgs e) { try { Telemovel.Partilhar(_it.Ficheiro); } catch (Exception) { } }

        private async void Words_Click(object sender, RoutedEventArgs e)
        {
            if (_all == null || _asking) return; _asking = true; Busy.Visibility = Visibility.Visible;
            try
            {
                // read from a drawing: a photographed sheet has no letters of its own, and this way both kinds work
                using (InMemoryRandomAccessStream s = new InMemoryRandomAccessStream()) { using (Windows.Data.Pdf.PdfPage p = _doc.GetPage((uint)Math.Max(0, Pages.SelectedIndex))) await p.RenderToStreamAsync(s, new PdfPageRenderOptions { DestinationWidth = 1700 }); await Telemovel.CopiarLetrasAsync(s); }
            }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
            finally { _asking = false; Busy.Visibility = Visibility.Collapsed; }
        }

        private async void Keep_Click(object sender, RoutedEventArgs e)
        {
            if (_asking) return; _asking = true;
            try
            {
                FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(_it.Ficheiro.Name) }; p.FileTypeChoices.Add("PDF", new[] { ".pdf" });
                StorageFile to = await p.PickSaveFileAsync(); if (to == null || to.IsEqual(_it.Ficheiro)) return; if (!await Telemovel.GravarAsync(_it.Ficheiro, to)) { await Telemovel.DizAsync(T("Não tenho a certeza de que a cópia ficou guardada. Vê se está lá.", "I am not sure the copy was saved. Check that it is there.")); return; }
                if (!_gone) { Recente r = await Recentes.JuntarAsync(to); r.Onde = Math.Max(0, Pages.SelectedIndex); r.De = _all == null ? 0 : _all.Count; Recentes.Guardar(); }
            }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
            finally { _asking = false; }
        }
    }
}

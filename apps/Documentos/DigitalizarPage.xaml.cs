using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.Media.Capture;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;

namespace Documentos
{
    /// <summary>A sheet waiting to go into the PDF: the photograph as it came, its corners, and the clean sheet.</summary>
    public sealed class FolhaFeita : INotifyPropertyChanged
    {
        internal string Id; internal int L, A, Giro, N; internal double[] Q = Folha.Toda(); internal Modo Modo;
        internal static string Pasta { get { return System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "folhas"); } }
        internal string Foto { get { return System.IO.Path.Combine(Pasta, Id + ".o.jpg"); } } internal string Pronta { get { return System.IO.Path.Combine(Pasta, Id + ".f.jpg"); } }
        private ImageSource _pic; public ImageSource Miniatura { get { if (_pic == null) Load(); return _pic; } } public string Numero { get { return N.ToString(); } }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Conta(int n) { if (N == n) return; N = n; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Numero")); }
        internal void Mudou() { _pic = null; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Miniatura")); }
        private async void Load()
        {
            BitmapImage b = new BitmapImage { DecodePixelHeight = 300 }; _pic = b;
            try { byte[] data = await Task.Run(() => File.ReadAllBytes(Pronta)); using (MemoryStream m = new MemoryStream(data)) await b.SetSourceAsync(m.AsRandomAccessStream()); } catch (Exception) { }
        }
        public override string ToString() { return Rocka.Lingua.T("folha ", "sheet ") + N; }
    }

    /// <summary>Photographs of paper made into a PDF. The sheets stay on the phone until they are saved or thrown away, even if the app closes meanwhile.</summary>
    public sealed partial class DigitalizarPage : Page, IVolta
    {
        private const int MaxSheets = 60, PhotoSide = 2800, SheetSide = 2200, SeenSide = 1100;
        private readonly ObservableCollection<FolhaFeita> _all = new ObservableCollection<FolhaFeita>(); private readonly Ellipse[] _dots = new Ellipse[4];
        private FolhaFeita _on; private bool _new, _looks, _busy, _filling; private Imagem _photo, _flat; private double[] _q; private int _turn; private Modo _mode;
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        public DigitalizarPage()
        {
            this.InitializeComponent();
            Head.AppName = T("digitalizar", "scan"); ShootButton.Label = T("fotografar", "photograph"); PickButton.Label = T("da galeria", "from pictures"); SaveButton.Label = T("guardar PDF", "save PDF"); ClearButton.Label = T("deitar fora as folhas", "throw the sheets away");
            foreach (string s in new[] { T("limpa, a cores", "clean, in colour"), T("como na fotografia", "as in the photograph"), T("cinzentos", "greys"), T("preto e branco", "black and white") }) Looks.Items.Add(s);
            string[] names = { T("canto de cima à esquerda", "top left corner"), T("canto de cima à direita", "top right corner"), T("canto de baixo à direita", "bottom right corner"), T("canto de baixo à esquerda", "bottom left corner") };
            for (int i = 0; i < 4; i++)
            {
                Ellipse d = _dots[i] = new Ellipse { Width = 52, Height = 52, Stroke = (Brush)Application.Current.Resources["Brand"], StrokeThickness = 4, Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY, Tag = i };
                AutomationProperties.SetName(d, names[i]); d.ManipulationDelta += Dot_Moved; Corners.Children.Add(d);
            }
            _all.CollectionChanged += (s, e) => Count();
            Sheets.ItemsSource = _all;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait; Count(); await RestoreAsync();
#if DEBUG
            if (Rocka.Ui.Retratos.On && _all.Count == 0 && _on == null) await Provas.FolhasAsync(async m => { await NewAsync(m); });
#endif
        }

        // ---- what waits ----

        private static string Index { get { return System.IO.Path.Combine(FolhaFeita.Pasta, "folhas.json"); } }

        // Reads what was left. The clean sheets that are missing are made again from their photographs, and a photograph that was still being worked on opens where it was
        private async Task RestoreAsync()
        {
            List<FolhaFeita> mend = new List<FolhaFeita>(); FolhaFeita half = null; bool read = false; _filling = true;
            try
            {
                Directory.CreateDirectory(FolhaFeita.Pasta); _all.Clear(); string from = File.Exists(Index) ? Index : Index + ".tmp";   // it stopped between the two
                if (File.Exists(from))
                    try
                    {
                        List<FolhaFeita> all = new List<FolhaFeita>();
                        foreach (IJsonValue v in JsonArray.Parse(File.ReadAllText(from))) { JsonObject o = v.GetObject(); FolhaFeita f = new FolhaFeita { Id = o.GetNamedString("i"), L = (int)o.GetNamedNumber("l"), A = (int)o.GetNamedNumber("a"), Giro = (int)o.GetNamedNumber("g") & 3, Modo = (Modo)((int)o.GetNamedNumber("m") & 3), Q = o.GetNamedArray("q").Select(x => x.GetNumber()).ToArray() }; if (f.Q.Length != 8) f.Q = Folha.Toda(); all.Add(f); }
                        foreach (FolhaFeita f in all) { if (!File.Exists(f.Foto)) { if (f.L > 0 && File.Exists(f.Pronta)) _all.Add(f); } else if (f.L == 0) half = f; else { _all.Add(f); if (!File.Exists(f.Pronta)) mend.Add(f); } }
                        read = true;
                    }
                    catch (Exception ex) { Rocka.Falhas.Write("folhas", ex, "list"); _all.Clear(); half = null; mend.Clear(); }
                if (read)
                {
                    // what no list speaks of was thrown away before. Without a list nothing is deleted
                    HashSet<string> keep = new HashSet<string>(_all.Select(f => f.Id)); if (half != null) keep.Add(half.Id);
                    foreach (string file in Directory.GetFiles(FolhaFeita.Pasta)) if (!System.IO.Path.GetFileName(file).StartsWith("folhas.json", StringComparison.Ordinal) && !keep.Contains(System.IO.Path.GetFileName(file).Split('.')[0])) File.Delete(file);
                }
                else foreach (string file in Directory.GetFiles(FolhaFeita.Pasta, "*.o.jpg").OrderBy(x => File.GetLastWriteTimeUtc(x))) { FolhaFeita f = new FolhaFeita { Id = System.IO.Path.GetFileName(file).Split('.')[0], Q = null }; _all.Add(f); mend.Add(f); }
            }
            catch (Exception ex) { Rocka.Falhas.Write("folhas", ex, "restore"); }
            finally { _filling = false; }
            Count(); if (mend.Count == 0 && half == null) return;
            Busy(true);
            try
            {
                foreach (FolhaFeita f in mend)
                    try { Imagem m = await PhotoAsync(f); if (f.Q == null) f.Q = await Task.Run(() => Folha.Achar(m)); await MakeAsync(f, m, f.Q, f.Modo, f.Giro); f.Mudou(); }
                    catch (Exception ex) { Rocka.Falhas.Write("folhas", ex, "mend"); if (f.Q == null) f.Q = Folha.Toda(); if (!File.Exists(f.Pronta)) _all.Remove(f); }   // its photograph stays on the disk only until the next list is read
                if (mend.Count > 0) Keep();
                if (half != null) { Imagem m = await PhotoAsync(half); _new = true; Open(half, m); }
            }
            catch (Exception ex) { Rocka.Falhas.Write("folhas", ex, "reopen"); }
            finally { Busy(false); }
        }

        private static async Task<Imagem> PhotoAsync(FolhaFeita f) { using (FileStream s = File.OpenRead(f.Foto)) return await Telemovel.LerAsync(s.AsRandomAccessStream(), PhotoSide); }

        // the clean sheet, written whole beside the old one before it takes its place
        private static async Task MakeAsync(FolhaFeita f, Imagem photo, double[] q, Modo mode, int turn)
        {
            Imagem m = await Task.Run(() => Done(Folha.Endireitar(photo, Inside(q), SheetSide), mode, turn, false)); byte[] jpg = await Telemovel.JpegAsync(m, .82);
            await Task.Run(() => { File.WriteAllBytes(f.Pronta + ".tmp", jpg); if (File.Exists(f.Pronta)) File.Delete(f.Pronta); File.Move(f.Pronta + ".tmp", f.Pronta); });
            f.Q = q; f.Modo = mode; f.Giro = turn; f.L = m.L; f.A = m.A;
        }

        // a hair inside the corners, so that no thread of the table is left on the edge; a corner on the edge of the picture stays
        private static double[] Inside(double[] q)
        {
            double x = (q[0] + q[2] + q[4] + q[6]) / 4, y = (q[1] + q[3] + q[5] + q[7]) / 4; double[] o = (double[])q.Clone();
            for (int i = 0; i < 4; i++) if (q[i * 2] > 0 && q[i * 2] < 1 && q[i * 2 + 1] > 0 && q[i * 2 + 1] < 1) { o[i * 2] += (x - q[i * 2]) * .012; o[i * 2 + 1] += (y - q[i * 2 + 1]) * .012; }
            return o;
        }

        // the list goes to the disk; the photograph being worked on goes too, with no size yet
        private void Keep()
        {
            JsonArray a = new JsonArray();
            foreach (FolhaFeita f in _new && _on != null && !_all.Contains(_on) ? _all.Concat(new[] { _on }) : _all) { JsonObject o = new JsonObject(); o["i"] = JsonValue.CreateStringValue(f.Id); o["l"] = JsonValue.CreateNumberValue(f.L); o["a"] = JsonValue.CreateNumberValue(f.A); o["g"] = JsonValue.CreateNumberValue(f.Giro); o["m"] = JsonValue.CreateNumberValue((int)f.Modo); JsonArray q = new JsonArray(); foreach (double d in f.Q) q.Add(JsonValue.CreateNumberValue(d)); o["q"] = q; a.Add(o); }
            string tmp = Index + ".tmp"; File.WriteAllText(tmp, a.Stringify()); if (File.Exists(Index)) File.Delete(Index); File.Move(tmp, Index);
        }

        private void Count()
        {
            if (_filling) return;
            for (int i = 0; i < _all.Count; i++) _all[i].Conta(i + 1);
            SaveButton.IsEnabled = ClearButton.IsEnabled = _all.Count > 0; ShootButton.IsEnabled = PickButton.IsEnabled = _all.Count < MaxSheets;
            Say.Text = _all.Count == 0 ? T("Põe a folha num sítio mais escuro do que ela, com boa luz, e fotografa-a de cima. A app acha os cantos, endireita-a e limpa as sombras.\n\nPodes juntar várias folhas no mesmo PDF.", "Put the sheet on something darker than it is, in good light, and photograph it from above. The app finds the corners, straightens it and cleans the shadows.\n\nYou can put several sheets in the same PDF.")
                : T("Toca numa folha para a mudar. Para trocar a ordem, segura-a e arrasta.", "Touch a sheet to change it. To change the order, hold it and drag.");
        }

        private void Sheets_Moved(ListViewBase sender, DragItemsCompletedEventArgs args) { Count(); try { Keep(); } catch (Exception) { } }

        private void Busy(bool on) { _busy = on; Wait.Visibility = on ? Visibility.Visible : Visibility.Collapsed; Ring.IsActive = on; Bar.IsEnabled = !on; }

        // ---- in ----

        private async void Shoot_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return; Busy(true);
            try
            {
                CameraCaptureUI c = new CameraCaptureUI(); c.PhotoSettings.Format = CameraCaptureUIPhotoFormat.Jpeg; c.PhotoSettings.AllowCropping = false; c.PhotoSettings.MaxResolution = CameraCaptureUIMaxPhotoResolution.HighestAvailable;
                StorageFile f = await c.CaptureFileAsync(CameraCaptureUIMode.Photo); if (f != null) { await FromAsync(f); try { await f.DeleteAsync(); } catch (Exception) { } }
            }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
            finally { Busy(false); }
        }

        private async void Pick_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return; Busy(true);
            try
            {
                FileOpenPicker p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail }; foreach (string k in new[] { ".jpg", ".jpeg", ".png", ".bmp" }) p.FileTypeFilter.Add(k);
                StorageFile f = await p.PickSingleFileAsync(); if (f != null) await FromAsync(f);
            }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
            finally { Busy(false); }
        }

        private async Task FromAsync(StorageFile f) { Imagem m; using (var s = await f.OpenReadAsync()) m = await Telemovel.LerAsync(s, PhotoSide); await NewAsync(m); }

        private async Task NewAsync(Imagem m)
        {
            FolhaFeita f = new FolhaFeita { Id = Guid.NewGuid().ToString("N") }; byte[] jpg = await Telemovel.JpegAsync(m, .9); await Task.Run(() => File.WriteAllBytes(f.Foto, jpg));
            f.Q = await Task.Run(() => Folha.Achar(m)); object v; if (ApplicationData.Current.LocalSettings.Values.TryGetValue("modo", out v) && v is int && (int)v >= 0 && (int)v < 4) f.Modo = (Modo)(int)v;
            _new = true; Open(f, m); Keep();
        }

        private async void Sheet_Click(object sender, ItemClickEventArgs e)
        {
            if (_busy) return; Busy(true);
            try { FolhaFeita f = (FolhaFeita)e.ClickedItem; Imagem m = await PhotoAsync(f); _new = false; Open(f, m); await LooksAsync(); }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
            finally { Busy(false); }
        }

        // ---- one sheet ----

        private void Open(FolhaFeita f, Imagem m) { _on = f; _photo = m; _q = (double[])f.Q.Clone(); _turn = f.Giro; _mode = f.Modo; Bar.Visibility = Visibility.Collapsed; Editor.Visibility = Visibility.Visible; ToCorners(); }

        private void Close() { _on = null; _photo = _flat = null; Photo.Source = null; Editor.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible; }

        private void ToCorners()
        {
            _looks = false; _flat = null; Tell.Text = T("Arrasta os círculos até aos cantos da folha.", "Drag the circles to the corners of the sheet."); Photo.Source = Telemovel.Mostrar(_photo); Corners.Visibility = Visibility.Visible; Looks.Visibility = Visibility.Collapsed;
            LeftButton.Content = T("cancelar", "cancel"); MidButton.Content = T("folha toda", "whole"); RightButton.Content = T("seguinte", "next"); Place();
        }

        private async Task LooksAsync()
        {
            Imagem photo = _photo; double[] q = (double[])_q.Clone(); _flat = await Task.Run(() => Folha.Endireitar(photo, Inside(q), SeenSide));
            _looks = true; Corners.Visibility = Visibility.Collapsed; Looks.Visibility = Visibility.Visible; Tell.Text = T("Vê se se lê bem. Podes mudar o aspeto e rodar.", "Check that it reads well. You can change the look and turn it.");
            LeftButton.Content = T("cantos", "corners"); MidButton.Content = T("rodar", "turn"); RightButton.Content = T("usar", "use"); Looks.SelectedIndex = (int)_mode; await SeeAsync();
        }

        private static Imagem Done(Imagem flat, Modo mode, int turn, bool copy) { Imagem m = copy ? new Imagem(flat.L, flat.A, (byte[])flat.Px.Clone()) : flat; Folha.Limpar(m, mode); for (int i = 0; i < turn; i++) m = Folha.Rodar(m); return m; }

        private async Task SeeAsync() { Imagem flat = _flat; Modo mode = _mode; int turn = _turn; if (flat == null) return; Imagem m = await Task.Run(() => Done(flat, mode, turn, true)); if (_flat == flat && _looks && mode == _mode && turn == _turn) Photo.Source = Telemovel.Mostrar(m); }

        private async void Looks_Changed(object sender, SelectionChangedEventArgs e) { if (!_looks || Looks.SelectedIndex < 0 || (int)_mode == Looks.SelectedIndex) return; _mode = (Modo)Looks.SelectedIndex; ApplicationData.Current.LocalSettings.Values["modo"] = (int)_mode; try { await SeeAsync(); } catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); } }

        private async void Left_Click(object sender, RoutedEventArgs e) { if (_busy) return; if (_looks) ToCorners(); else await CancelAsync(); }

        private async void Mid_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return; if (!_looks) { _q = new double[] { 0, 0, 1, 0, 1, 1, 0, 1 }; Place(); return; }
            _turn = (_turn + 1) % 4; try { await SeeAsync(); } catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
        }

        private async void Right_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _on == null) return; Busy(true);
            try
            {
                if (!_looks) { if (Folha.Serve(_q)) await LooksAsync(); else await Telemovel.DizAsync(T("Assim os cantos cruzam-se. Põe cada círculo no seu canto.", "Like this the corners cross. Put each circle on its own corner.")); return; }
                Imagem photo = _photo; double[] q = _q; Modo mode = _mode; int turn = _turn; _flat = null;
                FolhaFeita f = _on; await MakeAsync(f, photo, q, mode, turn); if (_new) { _all.Add(f); _new = false; } else f.Mudou(); Keep(); Close();
            }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); if (_on != null && _looks) ToCorners(); }
            finally { Busy(false); }
        }

        private async Task CancelAsync()
        {
            FolhaFeita f = _on; if (f == null) return;
            if (_new)
            {
                MessageDialog q = new MessageDialog(T("Deitar fora esta fotografia?", "Throw this photograph away?")); UICommand out1 = new UICommand(T("deitar fora", "throw away")); q.Commands.Add(out1); q.Commands.Add(new UICommand(T("ficar", "stay"))); q.CancelCommandIndex = 1;
                Busy(true); try { if (await q.ShowAsync() == out1) { _new = false; Keep(); try { File.Delete(f.Foto); } catch (Exception) { } Close(); } } catch (Exception ex) { Rocka.Falhas.Write("folhas", ex, "photo out"); } finally { Busy(false); }
                return;
            }
            // a sheet that is already there: either as it was, or out
            MessageDialog d = new MessageDialog(T("Queres deixar a folha como estava ou tirá-la?", "Leave the sheet as it was, or take it out?")); d.Commands.Add(new UICommand(T("deixar", "leave"))); UICommand off = new UICommand(T("tirar", "take out")); d.Commands.Add(off); d.CancelCommandIndex = 0;
            Busy(true); try { if (await d.ShowAsync() == off) { _all.Remove(f); Keep(); foreach (string x in new[] { f.Foto, f.Pronta }) try { File.Delete(x); } catch (Exception) { } } Close(); } catch (Exception ex) { Rocka.Falhas.Write("folhas", ex, "take out"); } finally { Busy(false); }
        }

        public bool Back() { if (_busy) return true; if (_on == null) return false; if (_looks) ToCorners(); else { var go = CancelAsync(); } return true; }

        // ---- the circles ----

        private Rect Seen() { double k = Math.Min(Table.ActualWidth / _photo.L, Table.ActualHeight / _photo.A), w = _photo.L * k, h = _photo.A * k; return new Rect((Table.ActualWidth - w) / 2, (Table.ActualHeight - h) / 2, w, h); }
        private void Table_SizeChanged(object sender, SizeChangedEventArgs e) { if (_on != null && !_looks) Place(); }

        private void Place()
        {
            if (_photo == null || Table.ActualWidth <= 0 || Table.ActualHeight <= 0) return; Rect r = Seen(); PointCollection line = new PointCollection();
            for (int i = 0; i < 4; i++) { double x = r.X + _q[i * 2] * r.Width, y = r.Y + _q[i * 2 + 1] * r.Height; Canvas.SetLeft(_dots[i], x - 26); Canvas.SetTop(_dots[i], y - 26); line.Add(new Point(x, y)); }
            Line.Points = line;
        }

        private void Dot_Moved(object sender, ManipulationDeltaRoutedEventArgs e)
        {
            if (_photo == null || _busy) return; int i = (int)((Ellipse)sender).Tag; Rect r = Seen(); if (r.Width <= 0 || r.Height <= 0) return;
            _q[i * 2] = Math.Max(0, Math.Min(1, _q[i * 2] + e.Delta.Translation.X / r.Width)); _q[i * 2 + 1] = Math.Max(0, Math.Min(1, _q[i * 2 + 1] + e.Delta.Translation.Y / r.Height)); Place(); e.Handled = true;
        }

        // ---- out ----

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _all.Count == 0) return; Busy(true); StorageFile made = null;
            try
            {
                string name = T("Digitalização ", "Scan ") + DateTime.Now.ToString("yyyy-MM-dd HH.mm"); FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = name }; p.FileTypeChoices.Add("PDF", new[] { ".pdf" });
                StorageFile to = await p.PickSaveFileAsync(); if (to == null) return;
                // made whole here first: a phone without space does not leave half a PDF in the person's folder
                List<Pdf.Pagina> pages = _all.Select(f => new Pdf.Pagina { L = f.L, A = f.A, Jpeg = () => File.ReadAllBytes(f.Pronta) }).ToList(); StorageFile tmp = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("novo.pdf", CreationCollisionOption.ReplaceExisting); string title = System.IO.Path.GetFileNameWithoutExtension(to.Name);
                await Task.Run(() => { using (FileStream s = File.Create(tmp.Path)) Pdf.Escrever(s, title, pages); });
                bool sure = await Telemovel.GravarAsync(tmp, to); try { await tmp.DeleteAsync(); } catch (Exception) { }
                if (!sure) { await Telemovel.DizAsync(T("Não tenho a certeza de que o PDF ficou guardado. As folhas continuam aqui: vê se ele está lá, ou guarda-o noutro sítio.", "I am not sure the PDF was saved. The sheets are still here: check that it is there, or save it somewhere else.")); return; }
                made = to; await Recentes.JuntarAsync(to);
            }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
            finally { Busy(false); }
            if (made == null) return;
            MessageDialog d = new MessageDialog(T("PDF guardado. As folhas ainda estão aqui, para o caso de quereres mudar alguma.", "PDF saved. The sheets are still here, in case you want to change one.")); UICommand see = new UICommand(T("limpar e abrir", "clear and open")); d.Commands.Add(see); d.Commands.Add(new UICommand(T("deixar", "leave"))); d.DefaultCommandIndex = 0; d.CancelCommandIndex = 1;
            try { if (await d.ShowAsync() == see) { Clear(); await MainPage.AbrirAsync(Frame, made, null); } } catch (Exception) { }
        }

        private async void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return; MessageDialog d = new MessageDialog(T("Deitar fora as folhas que estão aqui? Os PDF que já guardaste ficam.", "Throw away the sheets that are here? The PDFs you already saved stay.")); UICommand yes = new UICommand(T("deitar fora", "throw away")); d.Commands.Add(yes); d.Commands.Add(new UICommand(T("cancelar", "cancel"))); d.CancelCommandIndex = 1;
            try { if (await d.ShowAsync() == yes) Clear(); } catch (Exception) { }
        }

        private void Clear() { List<FolhaFeita> gone = _all.ToList(); _all.Clear(); try { Keep(); } catch (Exception) { } foreach (FolhaFeita f in gone) foreach (string x in new[] { f.Foto, f.Pronta }) try { File.Delete(x); } catch (Exception) { } }
    }
}

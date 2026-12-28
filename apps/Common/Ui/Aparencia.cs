using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Rocka.Ui
{
    /// <summary>
    /// The look the person chose, one choice for every app of the set (docs/design-w10m-plano.md 3): the theme (the phone's, dark,
    /// light), what is behind the pages (nothing, the app's own picture, a photo of theirs) and how strong the veil over that picture is.
    /// Kept in the publisher's shared folder, so a change made in one app is the same in all; when that folder is not there (an app
    /// without the manifest entry), in the app's own settings. Plain text, read and written by hand: no reflection (.NET Native).
    /// Only an app that has moved to Tema.xaml calls this; the others never read it and keep their old look.
    /// </summary>
    public static class Aparencia
    {
        public const int TemaTelemovel = 0, TemaEscuro = 1, TemaClaro = 2;
        public const int FundoNenhum = 0, FundoApp = 1, FundoMinha = 2;
        public const int VeuLeve = 0, VeuMedio = 1, VeuForte = 2;

        internal const string Folder = "Rocka";
        private const string FileName = "aparencia.txt";
        internal const string PhotoName = "fundo.jpg";

        public static int Tema { get; private set; }
        public static int Fundo { get; private set; }
        public static int Veu { get; private set; } = VeuMedio;

        /// <summary>The app's own picture (ms-appx address), shown when Fundo is FundoApp.</summary>
        public static string ImagemDaApp { get; private set; }

        /// <summary>The app has moved to the 1709 look (Tema.xaml is merged): the shared pieces read this.</summary>
        public static bool Ativa
        {
            // set by Arrancar, which only migrated apps call (ContainsKey does not look into merged dictionaries)
            get { return _ativa; }
        }
        private static bool _ativa;

        /// <summary>Something changed the look while the app was open: pages that draw their own picture (hubs) draw it again.</summary>
        public static event Action Mudou;

        private static Frame _frame;

        /// <summary>
        /// Called in the App's constructor, after InitializeComponent: reads the choice and sets the app's theme, the only moment it can be
        /// set (and the only way colours read in code follow it). <paramref name="picture"/> is the app's own picture, or null.
        /// </summary>
        public static void Arrancar(Application app, string picture)
        {
            _ativa = true;
            ImagemDaApp = picture;
            Ler();
#if DEBUG
            int asked = Retratos.Read();
            if (asked >= 0) { Tema = asked; Fundo = picture != null ? Fundo : 0; if (File.Exists(Path.Combine(ApplicationData.Current.LocalFolder.Path, "demo-fundo.jpg"))) { ImagemDaApp = "ms-appdata:///local/demo-fundo.jpg"; Fundo = FundoApp; } }
#endif
            try { app.RequestedTheme = Escuro ? ApplicationTheme.Dark : ApplicationTheme.Light; } catch (Exception) { }
            PintarFichas();
        }

        /// <summary>Called once the root Frame exists: the picture goes behind it, and the theme follows later changes.</summary>
        public static void Ligar(Frame frame)
        {
            _frame = frame;
            AplicarAoFrame();
#if DEBUG
            Retratos.Run(frame);
#endif
        }

        /// <summary>Back in the app: another app may have changed the choice meanwhile.</summary>
        public static void Retomar()
        {
            // Resuming does not come on the UI thread: read and repaint there, or the change is lost
            Frame frame = _frame;
            if (frame == null) return;
            try
            {
                var _ = frame.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                {
                    int t = Tema, f = Fundo, v = Veu;
                    Ler();
                    // the same photo again would only make it blink
                    if (t != Tema || f != Fundo || v != Veu || Fundo == FundoMinha && Marca() != _marca) AplicarAoFrame();
                });
            }
            catch (Exception) { }
        }

        /// <summary>The effective theme: "the phone's" is turned into dark or light by the phone's background colour.</summary>
        public static bool Escuro
        {
            get
            {
                if (Tema == TemaEscuro) return true;
                if (Tema == TemaClaro) return false;
                try { Color c = new UISettings().GetColorValue(UIColorType.Background); return c.R < 128; }
                catch (Exception) { return true; }
            }
        }

        public static ElementTheme TemaDoElemento { get { return Escuro ? ElementTheme.Dark : ElementTheme.Light; } }

        /// <summary>How see-through the veil is, 0..255, for the picture behind a page.</summary>
        private static byte VeuAlfa { get { return Veu == VeuLeve ? (byte)110 : Veu == VeuForte ? (byte)190 : (byte)150; } }

        /// <summary>The opacity a hub gives its own picture over an opaque page: the same veil, made by letting the page show through.</summary>
        public static double OpacidadeDoCeu
        {
            get
            {
                if (Fundo == FundoNenhum) return 0;
                // the app's own hub picture has its dark veil painted in: whole in dark, faint in light
                if (Fundo == FundoApp) return Escuro ? 1.0 : 0.35;
                return 1.0 - VeuAlfa / 255.0;
            }
        }

        // ---- the choice, kept ----

        private static string PastaPartilhada()
        {
            try { return ApplicationData.Current.GetPublisherCacheFolder(Folder).Path; } catch (Exception) { return null; }
        }

        private static void Ler()
        {
            string text = null;
            try
            {
                string dir = PastaPartilhada();
                if (dir != null && File.Exists(Path.Combine(dir, FileName))) text = File.ReadAllText(Path.Combine(dir, FileName));
            }
            catch (Exception) { }
            if (text == null)
            {
                try { text = ApplicationData.Current.LocalSettings.Values[FileName] as string; } catch (Exception) { }
            }
            if (text == null) { Migrar(); return; }
            foreach (string line in text.Split('\n'))
            {
                string[] kv = line.Trim().Split('=');
                int n;
                if (kv.Length != 2 || !int.TryParse(kv[1], out n)) continue;
                if (kv[0] == "tema") Tema = Clamp(n);
                else if (kv[0] == "fundo") Fundo = Clamp(n);
                else if (kv[0] == "veu") Veu = Clamp(n);
            }
        }

        /// <summary>The Zap's old key (0 the phone's, 1 light, 2 dark) becomes the shared choice once, so it keeps what it had.</summary>
        private static void Migrar()
        {
            try
            {
                object v = ApplicationData.Current.LocalSettings.Values[Definicoes.ThemeKey];
                if (v is int) { int old = (int)v; Tema = old == 1 ? TemaClaro : old == 2 ? TemaEscuro : TemaTelemovel; }
            }
            catch (Exception) { }
        }

        private static int Clamp(int n) { return Math.Max(0, Math.Min(2, n)); }

        private static async void Gravar()
        {
            string text = "tema=" + Tema + "\nfundo=" + Fundo + "\nveu=" + Veu + "\n";
            try { ApplicationData.Current.LocalSettings.Values[FileName] = text; } catch (Exception) { }
            StorageFile temp = null;
            try
            {
                StorageFolder dir = ApplicationData.Current.GetPublisherCacheFolder(Folder);
                // several apps write the same file: write beside it, then put it in place with one replacing move, so no app reads half of it
                temp = await dir.CreateFileAsync(FileName + "." + Guid.NewGuid().ToString("N") + ".tmp", CreationCollisionOption.GenerateUniqueName);
                await FileIO.WriteTextAsync(temp, text);
                await temp.MoveAsync(dir, FileName, NameCollisionOption.ReplaceExisting);
                temp = null;
            }
            catch (Exception) { }
            finally
            {
                if (temp != null) { try { await temp.DeleteAsync(); } catch (Exception) { } }
            }
        }

        /// <summary>Changes the choice, keeps it, and shows it at once in this app.</summary>
        public static void Mudar(int tema, int fundo, int veu)
        {
            Tema = Clamp(tema); Fundo = Clamp(fundo); Veu = Clamp(veu);
            Gravar();
            AplicarAoFrame();
        }

        /// <summary>Something was chosen: the look is not the one every app starts with.</summary>
        public static bool Escolhida { get { return Tema != TemaTelemovel || Fundo != FundoNenhum || Veu != VeuMedio; } }

        /// <summary>Back to the one every app starts with.</summary>
        public static void Repor() { Mudar(TemaTelemovel, FundoNenhum, VeuMedio); }

        /// <summary>Lets the person pick a photo; it is copied into the shared folder. Returns null, or what to say.</summary>
        public static async Task<string> EscolherFotoAsync()
        {
            try
            {
                FileOpenPicker picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
                picker.FileTypeFilter.Add(".jpg"); picker.FileTypeFilter.Add(".jpeg"); picker.FileTypeFilter.Add(".png");
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null) return Rocka.Lingua.T("Nenhuma foto escolhida.", "No photo chosen.");
                StorageFolder dir;
                try { dir = ApplicationData.Current.GetPublisherCacheFolder(Folder); } catch (Exception) { dir = ApplicationData.Current.LocalFolder; }
                await file.CopyAsync(dir, PhotoName, NameCollisionOption.ReplaceExisting);
                Mudar(Tema, FundoMinha, Veu);
                return null;
            }
            catch (Exception ex) { return Rocka.Lingua.T("Não deu para usar a foto: ", "Could not use the photo: ") + Rocka.Falhas.Say(ex); }
        }

        // ---- showing it ----

        /// <summary>A photo of the person's own is already kept.</summary>
        public static bool TemImagemMinha
        {
            get { try { return File.Exists(Path.Combine(PastaPartilhada() ?? ApplicationData.Current.LocalFolder.Path, PhotoName)); } catch (Exception) { return false; } }
        }

        /// <summary>There is a picture to show, without decoding it (safe in the App's constructor, before any window).</summary>
        public static bool TemImagem()
        {
            try
            {
                if (Fundo == FundoApp) return !string.IsNullOrEmpty(ImagemDaApp);
                if (Fundo == FundoMinha) return File.Exists(Path.Combine(PastaPartilhada() ?? ApplicationData.Current.LocalFolder.Path, PhotoName));
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>The picture behind the pages now, decoded at the screen's size, or null.</summary>
        public static ImageSource Imagem()
        {
            try
            {
                int width = (int)Math.Round(Window.Current.Bounds.Width * Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel);
                if (width <= 0) width = 1080;
                if (Fundo == FundoApp && !string.IsNullOrEmpty(ImagemDaApp))
                    return new BitmapImage(new Uri(ImagemDaApp)) { DecodePixelWidth = width };
                if (Fundo == FundoMinha)
                {
                    string dir = PastaPartilhada() ?? ApplicationData.Current.LocalFolder.Path;
                    string path = Path.Combine(dir, PhotoName);
                    if (!File.Exists(path)) return null;
                    // the file is read fresh each time (another app may have put a new one), into memory, at the screen's width
                    BitmapImage b = new BitmapImage { DecodePixelWidth = width };
                    Task t = SetFromFileAsync(b, path);
                    return b;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static async Task SetFromFileAsync(BitmapImage b, string path)
        {
            try
            {
                StorageFile f = await StorageFile.GetFileFromPathAsync(path);
                using (var s = await f.OpenReadAsync()) await b.SetSourceAsync(s);
            }
            catch (Exception) { }
        }

        private static string _marca;
        /// <summary>Which photo is on the disk now: another app may have put a new one with the same name.</summary>
        private static string Marca()
        {
            try { FileInfo i = new FileInfo(Path.Combine(PastaPartilhada() ?? ApplicationData.Current.LocalFolder.Path, PhotoName)); return i.Exists ? i.LastWriteTimeUtc.Ticks + "|" + i.Length : null; }
            catch (Exception) { return null; }
        }

        private static void AplicarAoFrame()
        {
            _marca = Fundo == FundoMinha ? Marca() : null;
            PintarFichas();
            if (_frame != null)
            {
                try
                {
                    _frame.RequestedTheme = TemaDoElemento;
                    ImageSource img = TemImagem() ? Imagem() : null;
                    _frame.Background = img == null ? null : new ImageBrush { ImageSource = img, Stretch = Stretch.UniformToFill };
                }
                catch (Exception) { }
            }
            Action m = Mudou;
            if (m != null) { try { m(); } catch (Exception) { } }
        }

        /// <summary>
        /// With a picture behind, the page becomes the veil (the theme's colour, part see-through) and the cards let a little of it
        /// through; without one they are opaque again. The brushes are the ones in Tema.xaml, changed in place for both themes.
        /// </summary>
        private static void PintarFichas()
        {
            try
            {
                ResourceDictionary tema = null;
                foreach (ResourceDictionary d in Application.Current.Resources.MergedDictionaries)
                    if (d.ContainsKey("RkW10")) { tema = d; break; }
                if (tema == null) return;
                bool picture = TemImagem();
                Paint(tema, "Dark", picture, Color.FromArgb(255, 0, 0, 0), Color.FromArgb(255, 0x17, 0x17, 0x17), Color.FromArgb(255, 0x1F, 0x1F, 0x1F));
                Paint(tema, "Light", picture, Color.FromArgb(255, 255, 255, 255), Color.FromArgb(255, 0xF2, 0xF2, 0xF2), Color.FromArgb(255, 0xE6, 0xE6, 0xE6));
            }
            catch (Exception) { }
        }

        private static void Paint(ResourceDictionary tema, string key, bool picture, Color page, Color card, Color card2)
        {
            object o;
            if (!tema.ThemeDictionaries.TryGetValue(key, out o)) return;
            ResourceDictionary d = o as ResourceDictionary;
            if (d == null) return;
            Set(d, "RkPage", picture ? Color.FromArgb(VeuAlfa, page.R, page.G, page.B) : page);
            Set(d, "RkCard", picture ? Color.FromArgb(200, card.R, card.G, card.B) : card);
            Set(d, "RkCard2", picture ? Color.FromArgb(215, card2.R, card2.G, card2.B) : card2);
            Set(d, "W11Base", picture ? Color.FromArgb(VeuAlfa, page.R, page.G, page.B) : page);
            Set(d, "W11Card", picture ? Color.FromArgb(200, card.R, card.G, card.B) : card);
            Set(d, "CortanaCardBrush", picture ? Color.FromArgb(200, card.R, card.G, card.B) : card);
        }

        private static void Set(ResourceDictionary d, string key, Color c)
        {
            object o;
            if (d.TryGetValue(key, out o) && o is SolidColorBrush) ((SolidColorBrush)o).Color = c;
        }

        // ---- what the screen is (Diagnostics) ----

        /// <summary>"ecrã 360×640 · escala 300 % · letra 100 % · 441 ppi", and the sizes the system itself uses.</summary>
        public static string Medidas()
        {
            try
            {
                var di = Windows.Graphics.Display.DisplayInformation.GetForCurrentView();
                Windows.Foundation.Rect b = Window.Current.Bounds;
                double scale = di.RawPixelsPerViewPixel;
                double text = 1;
                try { text = new UISettings().TextScaleFactor; } catch (Exception) { }
                string s = Rocka.Lingua.T("ecrã ", "screen ") + Math.Round(b.Width) + "×" + Math.Round(b.Height)
                    + " · " + Rocka.Lingua.T("escala ", "scale ") + Math.Round(scale * 100) + " %"
                    + " · " + Rocka.Lingua.T("letra ", "text ") + Math.Round(text * 100) + " %"
                    + " · " + Math.Round(di.RawDpiX) + " ppi";
                s += "\n" + Rocka.Lingua.T("sistema: ", "system: ") + Num("ContentControlFontSize") + " texto · " + Num("PivotHeaderItemFontSize") + " separadores · "
                    + Num("AppBarThemeCompactHeight") + " barra";
                return s;
            }
            catch (Exception ex) { return Rocka.Falhas.Say(ex); }
        }

        private static string Num(string key)
        {
            object v;
            try { if (Application.Current.Resources.TryGetValue(key, out v) && v is double) return ((double)v).ToString("0"); } catch (Exception) { }
            return "?";
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Documentos
{
    /// <summary>What a reading page is given.</summary>
    internal sealed class Aberto { public StorageFile Ficheiro; public Recente Lugar; }

    public sealed partial class MainPage : Page
    {
        private static readonly string[] Kinds = { ".pdf", ".docx", ".xlsx", ".pptx", ".csv", ".txt", ".docm", ".xlsm", ".pptm", ".tsv" };
        private static bool _opening;
        private bool _busy;
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        public MainPage()
        {
            this.InitializeComponent();
            OpenButton.Label = T("abrir", "open"); ScanButton.Label = T("digitalizar", "scan"); LookButton.Label = T("aspeto e agradecimentos", "look and thanks"); Head.AppName = T("Documentos", "Documents");
            ListTitle.Text = T("recentes", "recent");
        }

        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Portrait;
#if DEBUG
            if (Rocka.Ui.Retratos.On) { Provas.Changed = Fill; if (Recentes.Todos.Count == 0) Provas.Encher(); }
#endif
            Fill();
        }

        private void Fill()
        {
            List.ItemsSource = Recentes.Todos.ToList(); ListTitle.Visibility = Recentes.Todos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Foot.Text = Recentes.Todos.Count > 0 ? string.Empty : T("Abre um PDF, um Word, um Excel, um PowerPoint ou um texto: toca em abrir. Também podes tocar num anexo do correio e escolher os Documentos.\n\nPara fazer um PDF de uma folha de papel, toca em digitalizar.", "Open a PDF, Word, Excel, PowerPoint or text file: touch open. You can also touch an attachment in the mail and choose Documents.\n\nTo make a PDF out of a sheet of paper, touch scan.");
        }

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return; _busy = true;
            try
            {
                FileOpenPicker p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary }; foreach (string k in Kinds) p.FileTypeFilter.Add(k);
                StorageFile f = await p.PickSingleFileAsync(); if (f != null) await AbrirAsync(Frame, f, null);
            }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
            finally { _busy = false; }
        }

        private void Scan_Click(object sender, RoutedEventArgs e) { if (!_busy) Frame.Navigate(typeof(DigitalizarPage)); }

        private async void Item_Click(object sender, ItemClickEventArgs e)
        {
            Recente r = (Recente)e.ClickedItem; if (_busy) return; _busy = true; Busy.Visibility = Visibility.Visible;
            try
            {
                StorageFile f = null; try { f = await Recentes.AbrirAsync(r); } catch (FileNotFoundException) { } catch (ArgumentException) { }
                if (f != null) await AbrirAsync(Frame, f, r);
                else { Recentes.Tirar(r); Fill(); await Telemovel.DizAsync(T("Este documento já não está onde estava: foi apagado, mudado de sítio, ou a app que o emprestou limpou-o.", "This document is no longer where it was: it was deleted or moved, or the app that lent it cleaned it.")); }
            }
            catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
            finally { _busy = false; Busy.Visibility = Visibility.Collapsed; }
        }

        /// <summary>Shows a document, from wherever it came.</summary>
        internal static async Task AbrirAsync(Frame frame, StorageFile f, Recente r)
        {
            if (_opening) return; _opening = true;
            try
            {
                string kind = f.FileType.ToLowerInvariant();
                if (kind == ".doc" || kind == ".xls" || kind == ".ppt") { await Telemovel.DizAsync(T("Este é um ficheiro do Office antigo, que a app não sabe ler. Pede-o em PDF ou no formato novo (.docx, .xlsx, .pptx).", "This is an old Office file, which the app cannot read. Ask for it as a PDF or in the new format (.docx, .xlsx, .pptx).")); return; }
                r = await Recentes.JuntarAsync(f);
                // a document over another: back goes to the list, not through all of them. The scanner keeps its sheets on the disk
                while (frame.CanGoBack && !(frame.Content is MainPage)) { int depth = frame.BackStackDepth; frame.GoBack(); if (frame.BackStackDepth == depth) break; }
                frame.Navigate(kind == ".pdf" ? typeof(PdfPage) : typeof(TextoPage), new Aberto { Ficheiro = f, Lugar = r });
            }
            finally { _opening = false; }
        }

        private void More_Loaded(object sender, RoutedEventArgs e) { AutomationProperties.SetName((Button)sender, T("mais", "more")); }

        private void More_Click(object sender, RoutedEventArgs e)
        {
            Button b = (Button)sender; Recente r = b.DataContext as Recente; if (r == null) return; MenuFlyout m = new MenuFlyout();
            MenuFlyoutItem share = new MenuFlyoutItem { Text = T("partilhar", "share") }, off = new MenuFlyoutItem { Text = T("tirar da lista", "take off the list") };
            share.Click += async (s, a) => { try { Telemovel.Partilhar(await Recentes.AbrirAsync(r)); } catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); } };
            off.Click += (s, a) => { Recentes.Tirar(r); Fill(); };   // the document itself stays where it is
            m.Items.Add(share); m.Items.Add(off); m.ShowAt(b);
        }
    }
}

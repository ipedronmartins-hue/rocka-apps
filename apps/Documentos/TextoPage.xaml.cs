using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Documentos
{
    /// <summary>What a line of the lists carries: a piece of text or a row of cells.</summary>
    public sealed class Peca { internal Bloco B; internal string[] C; public override string ToString() { return B != null ? B.Texto : string.Join(", ", C); } }

    /// <summary>Word, PowerPoint and plain text one piece under the other; Excel and CSV in lines and columns. Only to be read.</summary>
    public sealed partial class TextoPage : Page
    {
        private static readonly double[] Sizes = { 13, 15, 18, 22 };
        private Aberto _it; private Lido _read; private List<Peca> _pieces; private bool _gone; private double[] _wide = new double[0];
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        private static int Size { get { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue("letra", out v) && v is int ? Math.Max(0, Math.Min(Sizes.Length - 1, (int)v)) : 1; } set { ApplicationData.Current.LocalSettings.Values["letra"] = value; } }

        public TextoPage() { this.InitializeComponent(); SizeButton.Label = T("letra", "letters"); ShareButton.Label = T("partilhar", "share"); CopyButton.Label = T("copiar o texto", "copy the text"); CopyButton.IsEnabled = SizeButton.IsEnabled = false; }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.None;
            _it = e.Parameter as Aberto; if (_it == null) { Rocka.Falhas.Leave(this); return; }
            NameText.Text = _it.Ficheiro.Name; Busy.Visibility = Visibility.Visible; string say = null;
            try
            {
                string name = _it.Ficheiro.Name; Lido l;
                using (Stream s = await _it.Ficheiro.OpenStreamForReadAsync()) l = await Task.Run(() => Leitura.Abrir(s, name));
                if (_gone) return; _read = l; CopyButton.IsEnabled = SizeButton.IsEnabled = true;
                if (l.Cortado) { Notice.Text = T("O ficheiro é muito grande: só está aqui o princípio.", "The file is very big: only its beginning is here."); Notice.Visibility = Visibility.Visible; }
                if (l.Blocos != null)
                {
                    if (l.Blocos.All(b => b.Tipo != Tipo.Imagem && b.Texto.Length == 0)) { Notice.Text = T("Não há texto neste ficheiro.", "There is no text in this file."); Notice.Visibility = Visibility.Visible; }
                    Words.Visibility = Visibility.Visible; Words.ItemsSource = _pieces = l.Blocos.Select(b => new Peca { B = b }).ToList(); Words.UpdateLayout(); int at = _it.Lugar.Onde; if (at > 0 && at < l.Blocos.Count) Words.ScrollIntoView(_pieces[at], ScrollIntoViewAlignment.Leading);
                }
                else
                {
                    foreach (Tabela t in l.Tabelas) Sheets.Items.Add(t.Nome); Sheets.Visibility = l.Tabelas.Count > 1 ? Visibility.Visible : Visibility.Collapsed; Wide.Visibility = Visibility.Visible;
                    if (l.Tabelas.Count > 0) { Sheets.SelectedIndex = 0; Sheet(l.Tabelas[0]); }
                }
            }
            catch (NaoDaException ex) { say = ex.Porque == "senha" ? T("Este ficheiro tem palavra-passe. Só o Office o abre.", "This file has a password. Only Office opens it.") : ex.Porque == "grande" ? T("Este ficheiro é grande de mais para o telemóvel.", "This file is too big for the phone.") : T("Não consegui ler este ficheiro. Pode estar estragado ou incompleto.", "I could not read this file. It may be broken or incomplete."); }
            catch (Exception ex) { say = Rocka.Falhas.Say(ex); }
            finally { Busy.Visibility = Visibility.Collapsed; }
            if (say == null || _gone) return; await Telemovel.DizAsync(say); if (!_gone) Rocka.Falhas.Leave(this);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { Marcar(); _gone = true; }
        internal void Marcar() { ItemsStackPanel p = Words.ItemsPanelRoot as ItemsStackPanel; if (!_gone && _read != null && _read.Blocos != null && p != null && p.FirstVisibleIndex >= 0) { _it.Lugar.Onde = p.FirstVisibleIndex; _it.Lugar.De = _read.Blocos.Count; } Recentes.Guardar(); }

        // ---- pieces of a text ----

        private void Words_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Border b = (Border)args.ItemContainer.ContentTemplateRoot; if (args.InRecycleQueue) { b.Child = null; b.Tag = null; return; }
            Bloco x = ((Peca)args.Item).B; b.Tag = x; b.Child = Piece(x, b); args.Handled = true;
        }

        private UIElement Piece(Bloco b, Border place)
        {
            double size = Sizes[Size];
            if (b.Tipo == Tipo.Imagem) { Image i = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 8, 12, 8), MinHeight = 40 }; Picture(b, i, place); return i; }
            if (b.Tipo == Tipo.Linha)
            {
                Grid g = new Grid { Margin = new Thickness(12, 0, 12, 0), Style = (Style)Resources["RowGrid"] };
                for (int c = 0; c < b.Celulas.Length; c++) { g.ColumnDefinitions.Add(new ColumnDefinition()); TextBlock t = Line(size - 1); t.Text = Short(b.Celulas[c]); t.Margin = new Thickness(0, 6, 8, 6); Grid.SetColumn(t, c); g.Children.Add(t); }
                return g;
            }
            TextBlock text = Line(size); text.IsTextSelectionEnabled = true; bool head = b.Tipo == Tipo.Titulo;
            if (head && b.Nivel == 9) { text.Text = T("diapositivo ", "slide ") + b.Texto; text.FontSize = 13; text.Opacity = .6; text.Margin = new Thickness(12, 28, 12, 0); return text; }
            if (b.Tipo == Tipo.Ponto) text.Inlines.Add(new Run { Text = "•  " });
            foreach (Pedaco p in b.Pedacos) { Run r = new Run { Text = p.Texto }; if (p.Forte && !head) r.FontWeight = FontWeights.SemiBold; if (p.Deitado) r.FontStyle = Windows.UI.Text.FontStyle.Italic; text.Inlines.Add(r); }
            if (head) { text.FontSize = size + new[] { 0, 13, 7, 4, 2 }[Math.Min(4, b.Nivel)]; text.FontWeight = b.Nivel <= 1 ? FontWeights.Light : FontWeights.SemiBold; }
            text.Margin = new Thickness(b.Tipo == Tipo.Ponto ? 20 + b.Nivel * 16 : 12, head ? 16 : 4, 12, 4); return text;
        }

        private static string Short(string s) { return s.Length <= 2000 ? s : s.Substring(0, 2000) + "…"; }   // no screen holds more
        private static TextBlock Line(double size) { return new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = size, TextWrapping = TextWrapping.Wrap }; }

        private async void Picture(Bloco b, Image i, Border place)
        {
            try
            {
                byte[] data; using (Stream s = await _it.Ficheiro.OpenStreamForReadAsync()) data = await Task.Run(() => Leitura.Imagem(s, b.Imagem)); if (_gone || place.Tag != b || data == null) return;
                using (MemoryStream m = new MemoryStream(data)) { BitmapImage p = new BitmapImage { DecodePixelType = DecodePixelType.Logical }; p.DecodePixelWidth = (int)Math.Max(200, ActualWidth - 24); await p.SetSourceAsync(m.AsRandomAccessStream()); if (place.Tag != b) return; i.MaxWidth = p.PixelWidth; i.Source = p; }
            }
            catch (Exception) { if (!_gone && place.Tag == b) { TextBlock t = Line(13); t.Text = T("[imagem que o telemóvel não sabe mostrar]", "[picture the phone cannot show]"); t.Opacity = .6; t.Margin = new Thickness(12, 4, 12, 4); place.Child = t; } }
        }

        // ---- sheets of cells ----

        private void Sheets_Changed(object sender, SelectionChangedEventArgs e) { if (_read != null && Sheets.SelectedIndex >= 0) Sheet(_read.Tabelas[Sheets.SelectedIndex]); }

        private void Sheet(Tabela t)
        {
            // each column as wide as its longest cell, within reason
            double letter = Sizes[Size] * .56; _wide = new double[t.Colunas];
            foreach (string[] r in t.Linhas.Take(300)) for (int c = 0; c < r.Length; c++) _wide[c] = Math.Max(_wide[c], Math.Min(28, r[c].Split('\n').Max(x => x.Length)) * letter + 22);
            for (int c = 0; c < _wide.Length; c++) _wide[c] = Math.Max(36, _wide[c]);
            Cells.Width = Math.Max(1, _wide.Sum()) + 12; Cells.ItemsSource = null; Cells.ItemsSource = t.Linhas.Select(r => new Peca { C = r }).ToList(); Wide.ChangeView(0, null, null, true);
            if (t.Linhas.Count == 0 && _read.Tabelas.Count == 1) { Notice.Text = T("Esta folha está vazia.", "This sheet is empty."); Notice.Visibility = Visibility.Visible; }
        }

        private void Cells_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Border b = (Border)args.ItemContainer.ContentTemplateRoot; if (args.InRecycleQueue) { b.Child = null; return; }
            string[] r = ((Peca)args.Item).C; StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, MinHeight = 32, Style = (Style)Resources["RowStack"], Padding = new Thickness(12, 0, 0, 0) };
            for (int c = 0; c < r.Length && c < _wide.Length; c++) { double n; TextBlock t = Line(Sizes[Size] - 1); t.Text = Short(r[c]); t.Width = _wide[c] - 14; t.Margin = new Thickness(0, 6, 14, 6); t.MaxLines = 6; t.TextTrimming = TextTrimming.CharacterEllipsis; if (args.ItemIndex == 0) t.FontWeight = FontWeights.SemiBold; if (double.TryParse(r[c].TrimEnd('%'), out n)) t.TextAlignment = TextAlignment.Right; p.Children.Add(t); }
            b.Child = p; args.Handled = true;
        }

        // ---- the bar ----

        private void Size_Click(object sender, RoutedEventArgs e)
        {
            if (_read == null) return; Size = (Size + 1) % Sizes.Length;
            if (_read.Blocos != null) { ItemsStackPanel p = Words.ItemsPanelRoot as ItemsStackPanel; int at = p == null ? 0 : p.FirstVisibleIndex; Words.ItemsSource = null; Words.ItemsSource = _pieces; Words.UpdateLayout(); if (at > 0 && at < _pieces.Count) Words.ScrollIntoView(_pieces[at], ScrollIntoViewAlignment.Leading); }
            else if (_read.Tabelas.Count > 0) Sheet(_read.Tabelas[Math.Max(0, Sheets.SelectedIndex)]);
        }

        private void Share_Click(object sender, RoutedEventArgs e) { try { Telemovel.Partilhar(_it.Ficheiro); } catch (Exception) { } }

        private async void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (_read == null) return; StringBuilder s = new StringBuilder();
            if (_read.Blocos != null) foreach (Bloco b in _read.Blocos.Where(b => b.Tipo != Tipo.Imagem)) s.Append(b.Texto).Append("\r\n"); else if (_read.Tabelas.Count > 0) foreach (string[] r in _read.Tabelas[Math.Max(0, Sheets.SelectedIndex)].Linhas) s.Append(string.Join("\t", r)).Append("\r\n");
            try { Telemovel.Copiar(s.ToString()); await Telemovel.DizAsync(T("Texto copiado.", "Text copied.")); } catch (Exception ex) { await Telemovel.DizAsync(Rocka.Falhas.Say(ex)); }
        }
    }
}

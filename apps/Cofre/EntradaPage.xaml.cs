using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Cofre
{
    /// <summary>One field as it is on the screen.</summary>
    public sealed class Campo : INotifyPropertyChanged
    {
        internal string Valor = ""; internal bool Segredo, Vista; internal Codigo Codigo; internal byte[] Ficheiro; public string Nome { get; internal set; } public event PropertyChangedEventHandler PropertyChanged;
        private long Now { get { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds; } }
        internal string Agora { get { return Codigo != null ? Codigo.Agora(Now) : Valor; } }
        public string Mostra { get { if (Codigo != null) { string c = Agora; return c.Substring(0, c.Length / 2) + " " + c.Substring(c.Length / 2) + "   " + (Codigo.Cada - Now % Codigo.Cada) + " s"; } return Segredo && !Vista ? "••••••••" : Valor; } }
        public Visibility Olho { get { return Segredo && Codigo == null ? Visibility.Visible : Visibility.Collapsed; } } public string Ver { get { return Rocka.Lingua.T("mostrar ou esconder", "show or hide"); } }
        internal void Mudou() { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Mostra")); }
        public override string ToString() { return Nome + (Segredo ? "" : ", " + Mostra); }
    }

    public sealed partial class EntradaPage : Page
    {
        private string _id, _url; private List<Campo> _all; private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        public EntradaPage() { this.InitializeComponent(); this.Loaded += (s, e) => this.Focus(FocusState.Programmatic); EditButton.Label = T("editar", "edit"); SiteButton.Label = T("abrir o site", "open the site"); MoveButton.Label = T("mudar de grupo", "move to a group"); DeleteButton.Label = T("apagar", "delete"); _tick.Tick += (s, e) => { if (_all != null) foreach (Campo c in _all) if (c.Codigo != null) c.Mudou(); }; }

        protected override void OnNavigatedTo(NavigationEventArgs e) { _id = (string)e.Parameter; Show(); }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { _tick.Stop(); }

        private void Show()
        {
            Kdbx k = Sessao.K; XElement x = k == null ? null : k.PorId(_id); if (x == null) { if (k != null) { var stay = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { if (Frame.Content == this && Frame.CanGoBack) Frame.GoBack(); }); } return; }
            Head.AppName = Kdbx.Texto(x.Parent, "Name"); string title = Kdbx.Campo(x, "Title"); NameText.Text = title.Length > 0 ? title : T("(sem nome)", "(no name)"); List<Campo> l = new List<Campo>(); Codigo code = Codigo.De(f => Kdbx.Campo(x, f));
            Action<string, string, bool> put = (n, f, s) => { string v = k.Valor(x, f); if (v.Length > 0) l.Add(new Campo { Nome = n, Valor = v, Segredo = s }); };
            put(T("utilizador", "user"), "UserName", false); put(T("palavra-passe", "password"), "Password", true); if (code != null) l.Add(new Campo { Nome = T("código", "code"), Codigo = code, Segredo = true }); put(T("site", "site"), "URL", false); put(T("notas", "notes"), "Notes", false);
            string[] codes = { "otp", "TimeOtp-Secret-Base32", "TimeOtp-Length", "TimeOtp-Period", "TimeOtp-Algorithm", "TOTP Seed", "TOTP Settings" }; foreach (XElement c in Kdbx.Campos(x)) { string n = Kdbx.Texto(c, "Key"); if (Array.IndexOf(Kdbx.Certos, n) < 0 && (code == null || Array.IndexOf(codes, n) < 0)) put(n, n, Kdbx.Escondido(c)); }
            foreach (var a in k.Anexos(x)) l.Add(new Campo { Nome = T("anexo, toca para guardar", "attachment, touch to save"), Valor = a.Key, Ficheiro = a.Value });
            int h = x.Elements("History").Elements("Entry").Count(); if (h > 0) l.Add(new Campo { Nome = T("versões anteriores", "earlier versions"), Valor = h + T(" · toca para as veres", " · touch to see them") });
            _all = l; Rows.ItemsSource = l; _url = Site(k.Valor(x, "URL")); SiteButton.IsEnabled = _url != null; EditButton.IsEnabled = MoveButton.IsEnabled = DeleteButton.IsEnabled = !k.SoLer; if (code != null) _tick.Start(); else _tick.Stop(); SayText.Text = T("Toca num campo para o copiares.", "Touch a field to copy it.");
        }
        private static string Site(string s) { Uri u; s = s.Trim(); if (s.Length == 0) return null; if (s.IndexOf("://", StringComparison.Ordinal) < 0) s = "https://" + s; return Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") ? u.AbsoluteUri : null; }

        private async void Row_Click(object sender, ItemClickEventArgs e)
        {
            Campo c = (Campo)e.ClickedItem; try
            {
                if (c.Ficheiro != null) { await SaveAsync(c); return; } if (c == _all.Last() && c.Nome == T("versões anteriores", "earlier versions")) { await HistoryAsync(); return; }
                SayText.Text = !Sessao.Copiar(c.Agora, c.Segredo) ? T("Não consegui copiar.", "I could not copy it.") : c.Segredo ? T("Copiado. Limpa-se ao fim de 30 segundos, ou quando voltares a esta app.", "Copied. It is cleared after 30 seconds, or when you come back to this app.") : T("Copiado: ", "Copied: ") + c.Nome;
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "row"); SayText.Text = Rocka.Falhas.Say(ex); }
        }
        private void Eye_Click(object sender, RoutedEventArgs e) { Campo c = ((FrameworkElement)sender).DataContext as Campo; if (c != null) { c.Vista = !c.Vista; c.Mudou(); } }

        private async Task SaveAsync(Campo c)
        {
            if (Sessao.Demo) return; string ext = Path.GetExtension(c.Valor); if (ext.Length < 2 || ext.Length > 10) ext = ".bin"; FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = Path.GetFileNameWithoutExtension(c.Valor) }; p.FileTypeChoices.Add(ext.Substring(1), new List<string> { ext }); StorageFile f = await p.PickSaveFileAsync(); if (f == null) return; await FileIO.WriteBytesAsync(f, c.Ficheiro); SayText.Text = T("Guardado em ", "Saved in ") + f.Name + T(". Aí já não está protegido.", ". There it is no longer protected.");
        }

        private async Task HistoryAsync()
        {
            Kdbx k = Sessao.K; XElement x = k == null ? null : k.PorId(_id); if (x == null) return; StackPanel s = new StackPanel();
            foreach (XElement h in x.Elements("History").Elements("Entry").Reverse()) { string pass = Kdbx.Campo(h, "Password"); Button b = new Button { Content = (Kdbx.Quando(h) ?? "…") + "  " + T("copiar a palavra-passe", "copy the password"), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 48, Margin = new Thickness(0, 4, 0, 4), IsEnabled = pass.Length > 0 }; b.Click += (a, c) => { if (Sessao.K == k && Sessao.Copiar(pass, true)) b.Content = T("copiada", "copied"); }; s.Children.Add(b); }
            await Sessao.MostrarAsync(new ContentDialog { Title = T("Versões anteriores", "Earlier versions"), Content = new ScrollViewer { Content = s, MaxHeight = 380 }, PrimaryButtonText = T("fechar", "close") });
        }

        private void Edit_Click(object sender, RoutedEventArgs e) { Kdbx k = Sessao.K; XElement x = k == null ? null : k.PorId(_id); if (x != null) Frame.Navigate(typeof(EditarPage), new[] { "", _id, Kdbx.Campo(x, "Title"), Kdbx.Campo(x, "UserName"), Kdbx.Campo(x, "Password"), Kdbx.Campo(x, "URL"), Kdbx.Campo(x, "Notes") }); }
        private async void Site_Click(object sender, RoutedEventArgs e) { try { if (_url != null && !await Rocka.Links.OpenAsync(new Uri(_url))) SayText.Text = T("Não consegui abrir o site. Falta o Metro?", "I could not open the site. Is Metro missing?"); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "site"); } }

        private async void Move_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Kdbx k = Sessao.K; XElement x = k == null ? null : k.PorId(_id); if (x == null) return; List<XElement> all = k.Raiz.DescendantsAndSelf("Group").Where(g => !k.NoLixo(g)).ToList(); ComboBox b = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch }; foreach (XElement g in all) b.Items.Add(string.Join(" / ", g.AncestorsAndSelf("Group").Reverse().Select(p => Kdbx.Texto(p, "Name")))); b.SelectedIndex = Math.Max(0, all.IndexOf(x.Parent));
                ContentDialog d = new ContentDialog { Title = T("Mudar de grupo", "Move to a group"), Content = b, PrimaryButtonText = T("mudar", "move"), SecondaryButtonText = T("cancelar", "cancel") }; if (await Sessao.MostrarAsync(d) != ContentDialogResult.Primary || b.SelectedIndex < 0) return; string to = Kdbx.Texto(all[b.SelectedIndex], "UUID"); await Sessao.MudarAsync(v => { v.Mover(v.PorId(_id), v.PorId(to)); return true; }); Show();
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "move"); }
        }
        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            try { Kdbx k = Sessao.K; XElement x = k == null ? null : k.PorId(_id); if (x == null || !await SureAsync(T("Apagar ", "Delete ") + NameText.Text + "?", k.Recupera(x))) return; if (await Sessao.MudarAsync(v => { v.Apagar(v.PorId(_id), T("Lixo", "Recycle Bin")); return true; }) && Frame != null && Frame.Content == this && Frame.CanGoBack) Frame.GoBack(); }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "delete"); }
        }
        internal static async Task<bool> SureAsync(string what, bool bin) { MessageDialog d = new MessageDialog(what + " " + (bin ? T("Vai para o lixo do cofre.", "It goes to the vault's bin.") : T("Desta vez é de vez.", "This time it is for good."))); d.Commands.Add(new UICommand(T("apagar", "delete"), null, 1)); d.Commands.Add(new UICommand(T("cancelar", "cancel"), null, 0)); d.CancelCommandIndex = 1; IUICommand c = await d.ShowAsync(); return c != null && c.Id != null && (int)c.Id == 1; }
    }
}

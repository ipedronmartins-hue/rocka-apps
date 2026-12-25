using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Cofre
{
    public sealed class Linha { internal string Id; internal bool Grupo; public string Sinal { get; internal set; } public string Nome { get; internal set; } public string Resto { get; internal set; } public override string ToString() { return Nome + ", " + Resto; } }

    /// <summary>One group: the ones inside it, and its entries.</summary>
    public sealed partial class CofrePage : Page
    {
        private string _id; private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        public CofrePage() { this.InitializeComponent(); this.Loaded += (s, e) => this.Focus(FocusState.Programmatic); AddButton.Label = T("nova", "new"); LockButton.Label = T("fechar", "lock"); GroupButton.Label = T("novo grupo", "new group"); RenameButton.Label = T("mudar o nome do grupo", "rename the group"); DeleteButton.Label = T("apagar o grupo", "delete the group"); CopyButton.Label = T("guardar uma cópia do cofre", "save a copy of the vault"); FindBox.PlaceholderText = T("procurar em todo o cofre", "look in the whole vault"); }

        protected override void OnNavigatedTo(NavigationEventArgs e) { _id = (string)e.Parameter; Show(); }
        private XElement G { get { return Sessao.K == null ? null : Sessao.K.PorId(_id); } }

        private void Show()
        {
            XElement g = G; if (g == null) { if (Sessao.K != null && Frame.CanGoBack) { var stay = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { if (Frame.Content == this && Frame.CanGoBack) Frame.GoBack(); }); } return; }
            Kdbx k = Sessao.K; bool root = g == k.Raiz, bin = k.NoLixo(g), can = !k.SoLer; Head.AppName = root && k.Nome.Length > 0 ? k.Nome : Kdbx.Texto(g, "Name"); AddButton.IsEnabled = GroupButton.IsEnabled = can && !bin; RenameButton.IsEnabled = can; DeleteButton.IsEnabled = can && !root && !k.EOLixo(g); string find = FindBox.Text.Trim(); List<Linha> l = new List<Linha>();
            if (find.Length > 0) l.AddRange(k.Procurar(find).Select(x => Um(x, true)));
            else { foreach (XElement s in g.Elements("Group").OrderBy(x => k.EOLixo(x)).ThenBy(x => Kdbx.Texto(x, "Name"), StringComparer.CurrentCultureIgnoreCase)) { int n = s.DescendantsAndSelf("Group").Elements("Entry").Count(); l.Add(new Linha { Id = Kdbx.Texto(s, "UUID"), Grupo = true, Sinal = k.EOLixo(s) ? "\uE74D" : "\uE8B7", Nome = Kdbx.Texto(s, "Name"), Resto = n + (n == 1 ? T(" entrada", " entry") : T(" entradas", " entries")) }); } l.AddRange(g.Elements("Entry").Select(x => Um(x, false))); }
            Rows.ItemsSource = find.Length > 0 ? l.OrderBy(x => x.Nome, StringComparer.CurrentCultureIgnoreCase).ToList() : l.Where(x => x.Grupo).Concat(l.Where(x => !x.Grupo).OrderBy(x => x.Nome, StringComparer.CurrentCultureIgnoreCase)).ToList();
            EmptyText.Visibility = l.Count == 0 ? Visibility.Visible : Visibility.Collapsed; EmptyText.Text = find.Length > 0 ? T("Nada com essas palavras.", "Nothing with those words.") : T("Ainda não há nada aqui. Toca em nova.", "Nothing here yet. Touch new.");
        }
        private static Linha Um(XElement x, bool where) { string t = Kdbx.Campo(x, "Title"), u = Kdbx.Campo(x, "UserName"), g = where ? Kdbx.Texto(x.Parent, "Name") : ""; return new Linha { Id = Kdbx.Texto(x, "UUID"), Sinal = "\uE192", Nome = t.Length > 0 ? t : T("(sem nome)", "(no name)"), Resto = u + (u.Length > 0 && g.Length > 0 ? " · " : "") + g }; }

        private void Find_Changed(object sender, TextChangedEventArgs e) { Show(); }
        private void Row_Click(object sender, ItemClickEventArgs e) { Linha l = (Linha)e.ClickedItem; Frame.Navigate(l.Grupo ? typeof(CofrePage) : typeof(EntradaPage), l.Id); }
        private void Lock_Click(object sender, RoutedEventArgs e) { Sessao.Limpar(true); Sessao.Trancar(); }
        private void Add_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(EditarPage), new[] { _id, "", "", "", "", "", "" }); }
        private async void Copy_Click(object sender, RoutedEventArgs e) { if (Sessao.K != null && !Sessao.Demo) await Sessao.CopiaAsync(Sessao.K, Sessao.F); }

        private static async Task<string> NomeAsync(string title, string now)
        {
            TextBox b = new TextBox { Text = now, MaxLength = 200 }; b.SelectAll(); ContentDialog d = new ContentDialog { Title = title, Content = b, PrimaryButtonText = T("guardar", "save"), SecondaryButtonText = T("cancelar", "cancel") }; ContentDialogResult r = await Sessao.MostrarAsync(d); return r == ContentDialogResult.Primary && b.Text.Trim().Length > 0 ? b.Text.Trim() : null;
        }
        private async void Group_Click(object sender, RoutedEventArgs e) { try { string n = await NomeAsync(T("Novo grupo", "New group"), ""); if (n == null) return; await Sessao.MudarAsync(k => { k.NovoGrupo(k.PorId(_id), n); return true; }); Show(); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "group"); } }
        private async void Rename_Click(object sender, RoutedEventArgs e) { try { XElement g = G; if (g == null) return; string n = await NomeAsync(T("Nome do grupo", "Name of the group"), Kdbx.Texto(g, "Name")); if (n == null) return; await Sessao.MudarAsync(k => { k.Chamar(k.PorId(_id), n); return true; }); Show(); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "rename"); } }
        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                XElement g = G; if (g == null) return; int n = g.DescendantsAndSelf("Group").Elements("Entry").Count(); if (!await EntradaPage.SureAsync(T("Apagar o grupo ", "Delete the group ") + Kdbx.Texto(g, "Name") + T(" e o que tem dentro (", " and what is in it (") + n + ")?", Sessao.K.Recupera(g))) return;
                if (await Sessao.MudarAsync(k => { k.Apagar(k.PorId(_id), T("Lixo", "Recycle Bin")); return true; }) && Frame != null && Frame.Content == this && Frame.CanGoBack) Frame.GoBack();
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "delete group"); }
        }
    }
}

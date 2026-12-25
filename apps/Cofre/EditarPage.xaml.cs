using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Navigation;

namespace Cofre
{
    /// <summary>One entry being written: group (when it is new), id (when it is not), title, user, password, address, notes. What is left half done stays sealed until the vault opens again.</summary>
    public sealed partial class EditarPage : Page
    {
        private string _draft; private string[] _p, _was, _shown; private bool _busy, _done; private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        public EditarPage()
        {
            this.InitializeComponent(); this.Loaded += (s, e) => { _shown = Boxes(); this.Focus(FocusState.Programmatic); }; SaveButton.Label = T("guardar", "save"); CancelButton.Label = T("cancelar", "cancel"); TitleBox.Header = T("Nome", "Name"); UserBox.Header = T("Utilizador ou email", "User or email"); PassBox.Header = T("Palavra-passe", "Password"); MakeButton.Content = T("fazer uma palavra-passe", "make a password"); SizeBar.Header = T("Tamanho: ", "Size: ") + "18"; SignsBox.Content = T("com sinais", "with signs"); UrlBox.Header = T("Site", "Site"); NotesBox.Header = T("Notas", "Notes");
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _p = (string[])e.Parameter; _draft = Sessao.Draft; Kdbx k = Sessao.K; XElement x = k == null || _p[1].Length == 0 ? null : k.PorId(_p[1]); if (k != null && _p[1].Length > 0 && x == null) _p = new[] { Kdbx.Texto(k.Raiz, "UUID"), "", _p[2], _p[3], _p[4], _p[5], _p[6] };
            _was = x == null ? new[] { "", "", "", "", "" } : new[] { "Title", "UserName", "Password", "URL", "Notes" }.Select(f => Kdbx.Campo(x, f)).ToArray(); TitleBox.Text = _p[2]; UserBox.Text = _p[3]; PassBox.Text = _p[4]; UrlBox.Text = _p[5]; NotesBox.Text = _p[6]; _shown = Boxes(); Head.AppName = x == null ? T("Nova entrada", "New entry") : T("Editar", "Edit");
            Sessao.Volta = () => { if (_done || !Changed()) return false; Leave(); return true; }; Window.Current.VisibilityChanged += Seen;
        }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { Sessao.Volta = null; Window.Current.VisibilityChanged -= Seen; }

        // a box may cut or turn the ends of line of what it is given: what the person did not touch goes back as it came
        private string[] Boxes() { return new[] { TitleBox.Text, UserBox.Text, PassBox.Text, UrlBox.Text, NotesBox.Text }; }
        private string[] Now() { return Boxes().Select((t, i) => t == _shown[i] ? _p[i + 2] : i == 4 ? t.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n") : t).ToArray(); }
        private bool Changed() { return !Now().SequenceEqual(_was); }
        private void Seen(object sender, Windows.UI.Core.VisibilityChangedEventArgs e) { if (!e.Visible && !_done && Changed()) Sessao.Rascunho(_draft, new[] { _p[0], _p[1] }.Concat(Now()).ToArray()); }

        private void Size_Changed(object sender, RangeBaseValueChangedEventArgs e) { if (SizeBar != null) SizeBar.Header = T("Tamanho: ", "Size: ") + (int)e.NewValue; }
        private void Make_Click(object sender, RoutedEventArgs e) { List<string> k = new List<string> { Gerador.Pequenas, Gerador.Grandes, Gerador.Numeros }; if (SignsBox.IsChecked == true) k.Add(Gerador.Sinais); PassBox.Text = Gerador.Fazer((int)SizeBar.Value, k.ToArray()); }

        private async void Save_Click(object sender, RoutedEventArgs e) { await SaveAsync(); }
        private async Task SaveAsync()
        {
            if (_busy || Sessao.K == null) return; if (TitleBox.Text.Trim().Length == 0) { TitleBox.Focus(FocusState.Programmatic); await MainPage.SayAsync(T("Dá-lhe um nome.", "Give it a name.")); return; } _busy = true; SaveButton.IsEnabled = false;
            try
            {
                string[] n = Now(); Dictionary<string, string> f = new Dictionary<string, string> { { "Title", n[0] }, { "UserName", n[1] }, { "Password", n[2] }, { "URL", n[3] }, { "Notes", n[4] } };
                Sessao.Rascunho(_draft, new[] { _p[0], _p[1] }.Concat(n).ToArray());
                bool ok = await Sessao.MudarAsync(k => { if (_p[1].Length > 0) return k.Mudar(k.PorId(_p[1]), f); k.Nova(k.PorId(_p[0]) ?? k.Raiz, f); return true; }); if (!ok) return; _done = true; Sessao.Rascunho(_draft, null); if (Frame != null && Frame.Content == this && Frame.CanGoBack) Frame.GoBack();
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "save entry"); await MainPage.SayAsync(Rocka.Falhas.Say(ex)); }
            finally { _busy = false; SaveButton.IsEnabled = true; }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) { if (_busy) return; if (Changed()) Leave(); else Out(); }
        private void Out() { _done = true; Sessao.Rascunho(_draft, null); if (Frame != null && Frame.Content == this && Frame.CanGoBack) Frame.GoBack(); }
        private async void Leave()
        {
            if (_busy) return; try { MessageDialog d = new MessageDialog(T("Há alterações por guardar.", "There are unsaved changes.")); d.Commands.Add(new UICommand(T("guardar", "save"), null, 1)); d.Commands.Add(new UICommand(T("deitar fora", "throw away"), null, 2)); d.CancelCommandIndex = uint.MaxValue; IUICommand c = await d.ShowAsync(); if (c == null || c.Id == null) return; if ((int)c.Id == 1) await SaveAsync(); else Out(); }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "leave"); }
        }
    }
}

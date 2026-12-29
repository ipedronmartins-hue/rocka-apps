using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Cofre
{
    public sealed partial class MainPage : Page
    {
        private StorageFile _file; private string _token; private bool _new, _filling; private CancellationTokenSource _work; private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        public MainPage()
        {
            this.InitializeComponent(); Head.AppName = T("Cofre", "Vault"); NewButton.Label = T("criar", "create"); PickButton.Label = T("outro cofre", "another vault"); KeyButton.Label = T("ficheiro-chave", "key file"); BackButton2.Label = T("repor uma cópia", "restore a copy"); ForgetButton.Label = T("tirar da lista", "take off the list"); LookButton.Label = T("aspeto e agradecimentos", "look and thanks");
            NameBox.Header = T("Nome do cofre", "Name of the vault"); PassBox.Header = T("Palavra-passe do cofre", "Password of the vault"); AgainBox.Header = T("Outra vez, para confirmar", "Again, to be sure"); StopButton.Content = T("parar", "stop"); WorkText.Text = T("a abrir…", "opening…"); WarnText.Text = T("Se a esqueceres, ninguém consegue abrir o cofre: nem tu, nem esta app. Escreve-a num papel e guarda-o.", "If you forget it nobody can open the vault: not you, not this app. Write it on paper and keep it safe.");
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = Windows.Graphics.Display.DisplayOrientations.Portrait; Sessao.Fechar();
            try
            {
#if DEBUG
                if (Sessao.Demo) { _file = await Provas.FazerAsync(); _token = "provas"; Files.Items.Add(new ComboBoxItem { Content = _file.Name }); Files.SelectedIndex = 0; PassBox.Password = "prova"; Ask(); return; }
                if (await Provas.RealAsync()) return;
#endif
                Sessao.Limpar(false); StorageFile f = Sessao.Trazido(); if (f != null) await TakeAsync(f); else await FillAsync(Sessao.Ultimo);
                MinhaCopia.Mudou = () => { var run = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, async () => await CameAsync()); };
                await MinhaCopia.LimparAsync(); await CameAsync();
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "start"); SayText.Text = Rocka.Falhas.Say(ex); }
        }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { if (_work != null) _work.Cancel(); PassBox.Password = AgainBox.Password = ""; }
        internal async void Trazido() { if (_work != null) return; try { StorageFile f = Sessao.Trazido(); if (f != null) await TakeAsync(f); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "came"); SayText.Text = Rocka.Falhas.Say(ex); } }

        // ---- what a backup of Aura brought, still without a place ----

        private MinhaCopia.Veio _came;
        private async Task CameAsync()
        {
            try { _came = (await MinhaCopia.VieramAsync()).FirstOrDefault(); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "came list"); _came = null; }
            CamePanel.Visibility = _came == null ? Visibility.Collapsed : Visibility.Visible; if (_came == null) return;
            CameText.Text = string.Format(T("Veio da cópia de segurança o cofre {0}. Escolhe onde fica. Abre com a palavra-passe dele, e com o ficheiro-chave, se tinha um: esse não vem na cópia.", "The backup brought the vault {0}. Choose where it goes. It opens with its own password, and with the key file if it had one: that is not in the backup."), _came.Nome);
            CameButton.Content = T("escolher onde fica", "choose where it goes"); CameNoButton.Content = T("não preciso dele", "I do not need it");
        }
        private async void Came_Click(object sender, RoutedEventArgs e)
        {
            MinhaCopia.Veio v = _came; if (_work != null || v == null) return;
            try
            {
                byte[] all = await MinhaCopia.BytesAsync(v); FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = Path.GetFileNameWithoutExtension(v.Nome) }; p.FileTypeChoices.Add("KeePass", new List<string> { ".kdbx" }); StorageFile f = await p.PickSaveFileAsync(); if (f == null) return;
                if ((await f.GetBasicPropertiesAsync()).Size > 0) { await SayAsync(T("Esse ficheiro já tem um cofre. Escolhe outro nome.", "That file already has a vault. Choose another name.")); return; }
                await FileIO.WriteBytesAsync(f, all); if (!(await Sessao.LerAsync(f)).SequenceEqual(all)) throw new IOException("read back different");
                await TakeAsync(f); await MinhaCopia.TirarAsync(v); await CameAsync();
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "place"); SayText.Text = T("Não consegui pôr o cofre aí. Escolhe outro sítio.", "I could not put the vault there. Choose another place."); }
        }
        private async void CameNo_Click(object sender, RoutedEventArgs e)
        {
            MinhaCopia.Veio v = _came; if (_work != null || v == null) return;
            try { MessageDialog d = new MessageDialog(T("O cofre que veio da cópia sai da app. Continua dentro da cópia de segurança.", "The vault the backup brought leaves the app. It is still inside the backup.")); d.Commands.Add(new UICommand(T("tirar", "take off"), null, 1)); d.Commands.Add(new UICommand(T("cancelar", "cancel"), null, 0)); d.CancelCommandIndex = 1; IUICommand c = await d.ShowAsync(); if (c == null || c.Id == null || (int)c.Id != 1) return; await MinhaCopia.TirarAsync(v); await CameAsync(); }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "leave"); SayText.Text = Rocka.Falhas.Say(ex); }
        }

        // ---- which vault ----

        private async Task TakeAsync(StorageFile f, bool made = false) { string t = await Sessao.LembrarAsync(f, made); await FillAsync(t, made); }
        private async Task FillAsync(string token, bool made = false)
        {
            _new = false; _file = null; _token = null; SayText.Text = ""; List<KeyValuePair<string, string>> all = Sessao.Conhecidos(); _filling = true; Files.Items.Clear(); foreach (var x in all) Files.Items.Add(new ComboBoxItem { Content = x.Value, Tag = x.Key }); int i = all.FindIndex(x => x.Key == token); if (i < 0 && all.Count > 0) i = 0; Files.SelectedIndex = i; _filling = false; if (i >= 0) await SelectAsync(all[i].Key, made); else Ask();
        }
        private async void Files_Changed(object sender, SelectionChangedEventArgs e) { if (_filling || Files.SelectedItem == null || Sessao.Demo) return; try { await SelectAsync((string)((ComboBoxItem)Files.SelectedItem).Tag); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "select"); } }

        private async Task SelectAsync(string token, bool made = false)
        {
            _token = token; _file = null; _new = false; string say = ""; SayText.Text = ""; PassBox.Password = AgainBox.Password = ""; try { StorageFile f = await Sessao.BuscarAsync(token); if (token != _token) return; bool empty = (await f.GetBasicPropertiesAsync()).Size == 0, copies = !made && Sessao.Copias(token).Count > 0; if (token != _token) return; _file = f; Sessao.Ultimo = token; _new = empty && !copies; if (empty && copies) say = T("Este ficheiro ficou vazio. Usa \"repor uma cópia\", no menu.", "This file is empty now. Use \"restore a copy\" in the menu."); } catch (Exception) { if (token != _token) return; say = T("Este ficheiro já não está onde estava. Escolhe-o outra vez em \"outro cofre\". Se o perdeste, usa \"repor uma cópia\", no menu.", "This file is no longer where it was. Choose it again in \"another vault\". If it is lost, use \"restore a copy\" in the menu."); }
            Ask(); SayText.Text = say; if (_file != null && say.Length == 0 && Sessao.AMeio(token)) SayText.Text = T("Da última vez a gravação ficou a meio. Se não abrir, usa \"repor uma cópia\", no menu.", "The last save did not finish. If it does not open, use \"restore a copy\" in the menu.");
        }

        private void Ask()
        {
            bool have = _file != null; Files.Visibility = Files.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed; AskPanel.Visibility = have ? Visibility.Visible : Visibility.Collapsed; NameBox.Visibility = AgainBox.Visibility = WarnText.Visibility = _new ? Visibility.Visible : Visibility.Collapsed; if (_new && have && NameBox.Text.Length == 0) NameBox.Text = Path.GetFileNameWithoutExtension(_file.Name);
            IntroText.Text = Files.Items.Count == 0 ? T("Guarda aqui as tuas palavras-passe, num ficheiro que é teu. É o formato do KeePass: abre também no KeePassXC do PC e no KeePassDX do Android.\n\nToca em criar, ou em outro cofre para abrires um que já tenhas.", "Keep your passwords here, in a file that is yours. It is KeePass' own format: it also opens in KeePassXC on a PC and KeePassDX on Android.\n\nTouch create, or another vault to open one you already have.") : _new ? T("Este ficheiro está vazio: escolhe a palavra-passe do cofre novo.", "This file is empty: choose the password of the new vault.") : T("Cofre", "Vault");
            OpenButton.Content = _new ? T("criar o cofre", "create the vault") : T("abrir", "open"); KeyButton.IsEnabled = have && !_new && !Sessao.Demo; BackButton2.IsEnabled = _token != null && !Sessao.Demo; ForgetButton.IsEnabled = _token != null && !Sessao.Demo; KeyText.Text = _token != null && Sessao.Chave(_token) != null ? T("Com ficheiro-chave.", "With a key file.") : ""; KeyText.Visibility = KeyText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void Pick_Click(object sender, RoutedEventArgs e)
        {
            if (_work != null || Sessao.Demo) return; try { FileOpenPicker p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary }; p.FileTypeFilter.Add(".kdbx"); StorageFile f = await p.PickSingleFileAsync(); if (f != null) await TakeAsync(f); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "pick"); SayText.Text = Rocka.Falhas.Say(ex); }
        }
        // the place first and the password after: choosing a file may take the app off the screen, or off the memory
        private async void New_Click(object sender, RoutedEventArgs e)
        {
            if (_work != null || Sessao.Demo) return;
            try { FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = T("Cofre", "Vault") }; p.FileTypeChoices.Add("KeePass", new List<string> { ".kdbx" }); StorageFile f = await p.PickSaveFileAsync(); if (f == null) return; if ((await f.GetBasicPropertiesAsync()).Size > 0) { await SayAsync(T("Esse ficheiro já tem um cofre. Escolhe outro nome.", "That file already has a vault. Choose another name.")); return; } NameBox.Text = ""; await TakeAsync(f, true); }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "new"); SayText.Text = Rocka.Falhas.Say(ex); }
        }
        private async void Key_Click(object sender, RoutedEventArgs e)
        {
            if (_work != null || _token == null) return;
            try
            {
                if (Sessao.Chave(_token) != null) { Sessao.Chave(_token, null); Ask(); await SayAsync(T("Este cofre passa a abrir sem ficheiro-chave.", "This vault now opens without a key file.")); return; }
                string t = _token; FileOpenPicker p = new FileOpenPicker(); p.FileTypeFilter.Add("*"); StorageFile f = await p.PickSingleFileAsync(); if (f != null) { Sessao.Chave(t, f); Ask(); }
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "key"); SayText.Text = Rocka.Falhas.Say(ex); }
        }
        private async void Forget_Click(object sender, RoutedEventArgs e) { if (_work != null || _token == null) return; string t = _token; try { bool gone = _file == null || (await _file.GetBasicPropertiesAsync()).Size == 0; MessageDialog d = new MessageDialog(gone && Sessao.Copias(t).Count > 0 ? T("O ficheiro deste cofre já não está lá. As cópias da app são tudo o que resta dele e apagam-se de vez. Se o queres recuperar, usa antes \"repor uma cópia\".", "This vault's file is no longer there. The app's copies are all that is left of it, and they are deleted for good. To get it back, use \"restore a copy\" instead.") : T("O ficheiro fica onde está, mas as cópias que a app guardou deste cofre apagam-se de vez.", "The file stays where it is, but the copies the app kept of this vault are deleted for good.")); d.Commands.Add(new UICommand(T("tirar", "take off"), null, 1)); d.Commands.Add(new UICommand(T("cancelar", "cancel"), null, 0)); d.CancelCommandIndex = 1; IUICommand c = await d.ShowAsync(); if (c == null || c.Id == null || (int)c.Id != 1 || _work != null) return; Sessao.Esquecer(t, true); await FillAsync(null); SayText.Text = T("Saiu da lista.", "Off the list."); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "forget"); } }
        private void Look_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        private async void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (_work != null || _token == null) return; StorageFile f = _file; string t = _token;
            try
            {
                List<string> all = Sessao.Copias(t); if (all.Count == 0) { await SayAsync(T("Ainda não há cópias deste cofre.", "There are no copies of this vault yet.")); return; }
                ListView l = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 300 }; foreach (string c in all) l.Items.Add(new TextBlock { Text = Sessao.Quando(c).ToString("g"), Margin = new Thickness(0, 8, 0, 8) }); l.SelectedIndex = 0;
                StackPanel s = new StackPanel(); s.Children.Add(new TextBlock { Text = T("O ficheiro volta a ser como era nesta altura. O de agora também fica guardado como cópia.", "The file goes back to how it was at this time. The present one is kept as a copy too."), TextWrapping = TextWrapping.Wrap }); s.Children.Add(l);
                ContentDialog d = new ContentDialog { Title = T("Repor uma cópia", "Restore a copy"), Content = s, PrimaryButtonText = T("repor", "restore"), SecondaryButtonText = T("cancelar", "cancel") }; if (await d.ShowAsync() != ContentDialogResult.Primary || l.SelectedIndex < 0 || _work != null) return;
                if (f == null)   // the file is gone: a new place for it
                {
                    byte[] back = File.ReadAllBytes(all[l.SelectedIndex]); FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = Path.GetFileNameWithoutExtension((string)((ComboBoxItem)Files.SelectedItem).Content) }; p.FileTypeChoices.Add("KeePass", new List<string> { ".kdbx" }); f = await p.PickSaveFileAsync(); if (f == null) return; if ((await f.GetBasicPropertiesAsync()).Size > 0) { await SayAsync(T("Esse ficheiro já tem um cofre. Escolhe outro nome.", "That file already has a vault. Choose another name.")); return; }
                    await FileIO.WriteBytesAsync(f, back); if (!(await Sessao.LerAsync(f)).SequenceEqual(back)) throw new IOException("read back different"); await TakeAsync(f);
                }
                else { await Sessao.ReporAsync(f, t, all[l.SelectedIndex]); await SelectAsync(t); }
                 SayText.Text = T("Reposto.", "Restored.");
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "restore"); SayText.Text = T("Não consegui repor a cópia.", "I could not restore the copy."); }
        }

        // ---- opening ----

        private void Pass_Key(object sender, KeyRoutedEventArgs e) { if (e.Key == Windows.System.VirtualKey.Enter && !e.KeyStatus.WasKeyDown) { e.Handled = true; if (_new && sender == PassBox) AgainBox.Focus(FocusState.Programmatic); else Open_Click(null, null); } }
        private void Stop_Click(object sender, RoutedEventArgs e) { if (_work != null) _work.Cancel(); }

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            if (_work != null || _file == null) return; string pass = PassBox.Password, t = _token; StorageFile f = _file; SayText.Text = "";
            if (_new && pass.Length < 8) { SayText.Text = T("Usa pelo menos 8 letras ou sinais. Uma frase é o melhor.", "Use at least 8 letters or signs. A sentence is best."); return; } if (_new && pass != AgainBox.Password) { SayText.Text = T("As duas não são iguais.", "The two are not the same."); return; }
            CancellationTokenSource stop = _work = new CancellationTokenSource(); AskPanel.Visibility = Visibility.Collapsed; WorkPanel.Visibility = Visibility.Visible; WorkBar.Value = 0; Files.IsEnabled = false; string say = ""; bool entered = false;
            try
            {
                IProgress<double> p = new Progress<double>(x => WorkBar.Value = x); byte[] key = null; string kt = Sessao.Demo ? null : Sessao.Chave(t);
                if (_new) await Sessao.CriarAsync(f, t, NameBox.Text.Trim(), pass, p, stop.Token);
                else { if (kt != null) try { key = await Sessao.LerAsync(await Sessao.BuscarAsync(kt)); } catch (Exception) { say = T("O ficheiro-chave já não está onde estava.", "The key file is no longer where it was."); return; } await Sessao.AbrirAsync(f, t, pass, key, p, stop.Token); }
                entered = true; _work = null; await InAsync();
            }
            catch (OperationCanceledException) { }
            catch (Recusa ex) { say = Porque(ex.Que); }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "open"); say = Rocka.Falhas.Say(ex); }
            finally { _work = null; stop.Dispose(); WorkPanel.Visibility = Visibility.Collapsed; Files.IsEnabled = true; if (!entered) { AskPanel.Visibility = Visibility.Visible; SayText.Text = say; Trazido(); } }
        }

        private async Task InAsync()
        {
            if (Sessao.K.SoLer) await SayAsync(T("Este cofre está num formato que a app só sabe ler. Para o mudares aqui, grava-o no KeePass ou no KeePassXC como KDBX 4.", "This vault is in a form this app only reads. To change it here, save it as KDBX 4 in KeePass or KeePassXC."));
            if (Sessao.SemCopia) { Sessao.SemCopia = false; await SayAsync(T("O cofre abriu, mas não consegui guardar uma cópia de segurança dele. O telemóvel pode estar sem espaço.", "The vault opened, but I could not keep a safety copy of it. The phone may be out of room.")); }
            if (Sessao.K == null || Frame == null || Frame.Content != this) return; string[] d = Sessao.K.SoLer ? null : Sessao.Rascunho(); Frame.Navigate(typeof(CofrePage), Kdbx.Texto(Sessao.K.Raiz, "UUID")); Sessao.Chegou(Sessao.Trazido()); if (d == null || d.Length != 7) return;
            MessageDialog m = new MessageDialog(T("Ficou uma entrada por guardar: ", "An entry was left unsaved: ") + (d[2].Length > 0 ? d[2] : "…")); m.Commands.Add(new UICommand(T("continuar", "go on"), null, 1)); m.Commands.Add(new UICommand(T("deitar fora", "throw away"), null, 0)); m.CancelCommandIndex = uint.MaxValue; IUICommand c = await m.ShowAsync(); if (c == null || c.Id == null) return; if ((int)c.Id == 0) Sessao.Rascunho(Sessao.Draft, null); else if (Sessao.K != null) ((Frame)Window.Current.Content).Navigate(typeof(EditarPage), d);
        }

        internal static string Porque(Porque p)
        {
            switch (p)
            {
                case Cofre.Porque.Senha: return T("Não abriu. A palavra-passe está errada, ou falta o ficheiro-chave.", "It did not open. The password is wrong, or the key file is missing.");
                case Cofre.Porque.NaoE: return T("Este ficheiro não é um cofre KeePass.", "This file is not a KeePass vault.");
                case Cofre.Porque.Versao: return T("Este cofre é de uma versão do KeePass que a app não conhece.", "This vault is from a version of KeePass this app does not know.");
                case Cofre.Porque.Cifra: return T("Este cofre usa uma cifra que a app não tem. No KeePassXC, muda-a para AES-256 ou ChaCha20.", "This vault uses a cipher this app does not have. In KeePassXC, change it to AES-256 or ChaCha20.");
                case Cofre.Porque.Memoria: return T("Este cofre pede mais memória do que o telemóvel dá. No KeePassXC, baixa a memória para 32 MB nas definições de segurança do cofre.", "This vault asks for more memory than the phone gives. In KeePassXC, lower the memory to 32 MB in the vault's security settings.");
                default: return T("O ficheiro está estragado ou incompleto. No menu, \"repor uma cópia\" traz o último que a app viu bem.", "The file is damaged or incomplete. In the menu, \"restore a copy\" brings the last one the app saw whole.");
            }
        }
        internal static async Task SayAsync(string s) { try { await new MessageDialog(s).ShowAsync(); } catch (Exception) { } }
    }
}

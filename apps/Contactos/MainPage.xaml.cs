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
using Windows.UI.Xaml.Navigation;

namespace Contactos
{
    public sealed class Pessoa { public string Nome { get; set; } public string Nota { get; set; } }

    /// <summary>
    /// The contacts of another phone, from the file it exports (.vcf), into this phone's People; and this phone's, into a file of the same
    /// kind. Nothing leaves the phone. First it says what it would do, and only copies when touched.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private Leitura _file;
        private List<Cartao> _others;
        private List<Linha> _plan;
        private CancellationTokenSource _stop;
        private TaskCompletionSource<bool> _copying;
        private bool _busy;

        public MainPage()
        {
            this.InitializeComponent();
            OpenButton.Label = T("abrir", "open");
            KeepButton.Label = T("guardar", "save");
            RemoveButton.Label = T("tirar os que esta app trouxe", "remove what this app brought");
            LookButton.Label = T("aspeto e agradecimentos", "look and thanks");
            GoogleTexts();
            StartTitle.Text = T("Trazer os contactos do Android", "Bring the contacts from Android");
            Step1.Text = T("1. No Android, abre Contactos > Corrigir e gerir > Exportar para ficheiro. Num Samsung: Contactos > Gerir contactos > Importar ou exportar.", "1. On the Android phone open Contacts > Fix & manage > Export to file. On a Samsung: Contacts > Manage contacts > Import or export.");
            Step2.Text = T("2. Passa o ficheiro .vcf para este telemóvel, pelo cabo ou por correio.", "2. Move the .vcf file to this phone, by cable or by mail.");
            Step3.Text = T("3. Escolhe-o aqui. Vês primeiro o que vai mudar.", "3. Choose it here. You first see what will change.");
            ChooseButton.Content = T("escolher ficheiro", "choose file");
            WarnText.Text = T("Se desinstalares esta app, o Windows tira das Pessoas os contactos que ela trouxe. Usa \"guardar\" para teres uma cópia. Nenhum contacto sai do telemóvel.", "If you uninstall this app, Windows takes the contacts it brought out of People. Use \"save\" to have a copy. No contact leaves the phone.");
            PhotosBox.Content = T("trazer as fotografias", "bring the photos");
            StopButton.Content = T("parar", "stop");
            PeopleButton.Content = T("abrir as Pessoas", "open People");
            EndButton.Content = T("voltar ao início", "back to the start");
        }

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            StorageFile file = e.Parameter as StorageFile;
            Show(StartPanel);
            if (file != null) Open(file); else { await CountAsync(); await DailyAsync(); }
        }

        private void Show(FrameworkElement what)
        {
            foreach (FrameworkElement p in new FrameworkElement[] { StartPanel, PlanPanel, WorkPanel, DonePanel }) p.Visibility = p == what ? Visibility.Visible : Visibility.Collapsed;
            Bar.Visibility = what == WorkPanel || what == PlanPanel ? Visibility.Collapsed : Visibility.Visible;
        }

        private async Task CountAsync()
        {
            int n = 0;
            try { n = await Pessoas.QuantosAsync(); } catch (Exception) { }   // said when it is really needed
            HaveText.Text = n == 0 ? string.Empty : n == 1 ? T("Esta app já trouxe 1 contacto.", "This app already brought 1 contact.") : string.Format(T("Esta app já trouxe {0} contactos.", "This app already brought {0} contacts."), n);
            HaveText.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
            RemoveButton.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
            await GoogleShowAsync();
        }

        /// <summary>The back key: from the plan or the result to the start. While it works the key does nothing, so that it is not left halfway unseen.</summary>
        public bool Back()
        {
            if (_busy) return true;
            if (StartPanel.Visibility == Visibility.Visible) return false;
            Home();
            return true;
        }

        private async void Home() { _file = null; _plan = null; _others = null; People.ItemsSource = null; Show(StartPanel); await CountAsync(); }
        private void End_Click(object sender, RoutedEventArgs e) { Home(); }

        private void Work(string text, bool stop)
        {
            WorkText.Text = text; WorkCount.Text = string.Empty;
            WorkBar.IsIndeterminate = true; WorkBar.Value = 0;
            StopButton.IsEnabled = true;
            StopButton.Visibility = stop ? Visibility.Visible : Visibility.Collapsed;
            Show(WorkPanel);
        }

        private static async Task<bool> AskAsync(string text, string yes)
        {
#if DEBUG
            if (Rocka.Ui.Retratos.On) return true;
#endif
            MessageDialog d = new MessageDialog(text, "Contactos");
            d.Commands.Add(new UICommand(yes, null, 1)); d.Commands.Add(new UICommand(T("cancelar", "cancel"), null, 0));
            d.DefaultCommandIndex = 1; d.CancelCommandIndex = 1;
            IUICommand c = await d.ShowAsync();
            return c != null && c.Id is int && (int)c.Id == 1;
        }

        private static async Task TellAsync(string text) { try { await new MessageDialog(text, "Contactos").ShowAsync(); } catch (Exception) { } }

        // ---- the file ----

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            try
            {
#if DEBUG
                if (Rocka.Ui.Retratos.On) { Open(await ApplicationData.Current.LocalFolder.GetFileAsync("demo.vcf")); return; }
#endif
                FileOpenPicker pick = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads, ViewMode = PickerViewMode.List };
                pick.FileTypeFilter.Add(".vcf"); pick.FileTypeFilter.Add(".vcard");
                StorageFile f = await pick.PickSingleFileAsync();
                if (f != null) Open(f);
            }
            catch (Exception ex) { await TellAsync(Rocka.Falhas.Say(ex)); }
        }

        public async void Open(StorageFile file)
        {
            if (_busy) return;
            _busy = true;
            string wrong = null;
            try
            {
                Work(T("A ler o ficheiro", "Reading the file"), false);
                // the photographs stay in memory until they are copied: a fifth of what the phone gives the app
                long most = Math.Min(60L * 1024 * 1024, (long)(Windows.System.MemoryManager.AppMemoryUsageLimit / 5));
                Leitura read;
                using (System.IO.Stream raw = await file.OpenStreamForReadAsync()) read = await Task.Run(() => Vcard.Ler(raw, most));
                if (read.Cartoes.Count == 0) throw new InvalidOperationException(T("Não há contactos neste ficheiro. Tem de ser o .vcf que o outro telemóvel exportou.", "There are no contacts in this file. It must be the .vcf the other phone exported."));
                _file = read;
                WorkText.Text = T("A comparar com os que já tens", "Comparing with those you have");
                _others = new List<Cartao>();
#if DEBUG
                if (!Rocka.Ui.Retratos.On)   // the pictures made on the PC never look at anybody's real contacts
#endif
                _others = await Pessoas.OutrosAsync();
                await PlanAsync();
                PhotosBox.IsChecked = true;
                EmptyBox.IsChecked = NameBox.IsChecked = NumberBox.IsChecked = OtherBox.IsChecked = GoneBox.IsChecked = false;
                Tell();
                Show(PlanPanel);
            }
            catch (Exception ex) { wrong = Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
            if (wrong != null) { Home(); await TellAsync(wrong); }
        }

        private async Task PlanAsync()
        {
            List<Guardado> own = await Pessoas.MeusAsync();
            List<Cartao> cards = _file.Cartoes, others = _others;
            _plan = await Task.Run(() => Plano.Fazer(cards, own, others));
        }

        // the plan with what the person chose in the boxes
        private List<Linha> Chosen()
        {
            return Plano.Escolher(_plan, new Escolhas { Fotos = PhotosBox.IsChecked == true, Nomes = NameBox.IsChecked == true, Numeros = NumberBox.IsChecked == true, Outros = OtherBox.IsChecked == true, Apagados = GoneBox.IsChecked == true, SemContacto = EmptyBox.IsChecked != true });
        }

        private static string Of(int n, string one, string many) { return n + " " + (n == 1 ? one : many); }

        private void Tell()
        {
            List<Linha> now = Chosen();
            Func<Passo, int> count = p => now.Count(l => l.Passo == p);
            int fresh = count(Passo.Novo), changed = count(Passo.Mudar), same = count(Passo.Igual), twice = count(Passo.Repetido), there = _plan.Count(l => l.Fora && (l.Alvo == null || l.SoNome || l.SoNumero)), numbers = _plan.Count(l => l.SoNumero), gone = _plan.Count(l => l.Passo == Passo.Apagado);
            int names = _plan.Count(l => l.SoNome), empty = _plan.Count(l => l.Passo == Passo.Novo && Plano.Mudo(l.Cartao));
            FoundText.Text = _file.Cartoes.Count == 1 ? T("1 contacto no ficheiro", "1 contact in the file") : T(_file.Cartoes.Count + " contactos no ficheiro", _file.Cartoes.Count + " contacts in the file");
            List<string> lines = new List<string>();
            if (fresh > 0) lines.Add(Of(fresh, T("novo", "new"), T("novos", "new")));
            if (changed > 0) lines.Add(Of(changed, T("com alterações", "with changes"), T("com alterações", "with changes")));
            if (same > 0) lines.Add(Of(same, T("que já tens", "you already have"), T("que já tens", "you already have")));
            if (count(Passo.Apagado) > 0) lines.Add(Of(count(Passo.Apagado), T("que apagaste nas Pessoas", "you deleted in People"), T("que apagaste nas Pessoas", "you deleted in People")));
            if (count(Passo.NoutraConta) > 0) lines.Add(Of(count(Passo.NoutraConta), T("que já tens noutra conta", "you already have in another account"), T("que já tens noutra conta", "you already have in another account")));
            if (twice > 0) lines.Add(Of(twice, T("repetido no ficheiro", "repeated in the file"), T("repetidos no ficheiro", "repeated in the file")));
            if (_file.Estragados > 0) lines.Add(Of(_file.Estragados, T("estragado, fica de fora", "damaged, left out"), T("estragados, ficam de fora", "damaged, left out")));
            if (_file.FotosFora > 0) lines.Add(Of(_file.FotosFora, T("fotografia fica de fora, é grande demais", "photo left out, too big"), T("fotografias ficam de fora, são grandes demais", "photos left out, too big")));
            CountText.Text = string.Join("\n", lines);
            PhotosBox.Visibility = _file.Cartoes.Any(c => c.Foto != null) ? Visibility.Visible : Visibility.Collapsed;
            EmptyBox.Visibility = empty > 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyBox.Content = Wrap(T("deixar de fora os que não têm número nem correio", "leave out those with no number or mail") + " (" + empty + ")");
            NameBox.Visibility = names > 0 ? Visibility.Visible : Visibility.Collapsed;
            NameBox.Content = Wrap(T("mesmo nome e outro número: é a mesma pessoa, juntar o número", "same name, another number: it is the same person, add the number") + " (" + names + ")");
            NumberBox.Visibility = numbers > 0 ? Visibility.Visible : Visibility.Collapsed;
            NumberBox.Content = Wrap(T("mesmo número e outro nome: é a mesma pessoa, mudar o nome", "same number, another name: it is the same person, change the name") + " (" + numbers + ")");
            GoneBox.Visibility = gone > 0 ? Visibility.Visible : Visibility.Collapsed;
            GoneBox.Content = Wrap(T("copiar também os que apagaste nas Pessoas", "also copy those you deleted in People") + " (" + gone + ")");
            OtherBox.Visibility = there > 0 ? Visibility.Visible : Visibility.Collapsed;
            OtherBox.Content = Wrap(T("copiar também os que já tens noutra conta", "also copy those you have in another account") + " (" + there + ")");
            int doing = fresh + changed;
            CopyButton.IsEnabled = doing > 0;
            CopyButton.Content = doing == 0 ? T("não há nada para copiar", "nothing to copy") : doing == 1 ? T("copiar 1 para as Pessoas", "copy 1 to People") : string.Format(T("copiar {0} para as Pessoas", "copy {0} to People"), doing);
            Dictionary<Cartao, Linha> like = _plan.Where(l => l.SoNome || l.SoNumero).ToDictionary(l => l.Cartao);
            Linha near;
            People.ItemsSource = now.Where(l => l.Passo == Passo.Mudar).Concat(now.Where(l => l.Passo == Passo.Novo)).Concat(now.Where(l => l.Passo != Passo.Mudar && l.Passo != Passo.Novo)).Select(l => new Pessoa
            {
                Nome = l.Cartao.Completo,
                Nota = (l.Passo == Passo.Novo ? T("novo", "new") + (like.TryGetValue(l.Cartao, out near) ? (near.SoNome ? T(", tens outro com este nome: ", ", you have another by this name: ") + First(near.Alvo.Agora) : T(", este número já é de ", ", this number is already of ") + near.Alvo.Agora.Completo) : string.Empty)
                    : l.Passo == Passo.Mudar ? (l.SoNumero && l.Alvo.Agora.Completo != l.Cartao.Completo ? T("era ", "was ") + l.Alvo.Agora.Completo : T("junta o que falta", "adds what is missing")) : l.Passo == Passo.Igual ? T("já tens", "you have") : l.Passo == Passo.Apagado ? T("apagaste nas Pessoas", "deleted in People") : l.Passo == Passo.NoutraConta ? T("já está noutra conta", "in another account") : T("repetido", "repeated"))
                    + (Plano.Mudo(l.Cartao) ? string.Empty : " · " + First(l.Cartao))
            }).ToList();
        }

        private static string First(Cartao c) { return c.Telefones.Count > 0 ? c.Telefones[0].Texto : c.Correios.Count > 0 ? c.Correios[0].Texto : T("sem número", "no number"); }

        private static TextBlock Wrap(string s) { return new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, FontSize = 15 }; }

        private void Box_Click(object sender, RoutedEventArgs e) { if (_plan != null) Tell(); }

        // ---- the copy ----

        private async void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _plan == null) return;
            _busy = true;
            string title = null, text = null;
            var awake = new Windows.System.Display.DisplayRequest();   // the app stops with the screen off
            bool held = false;
            try { awake.RequestActive(); held = true; } catch (Exception) { }
            _stop = new CancellationTokenSource();
            _copying = new TaskCompletionSource<bool>();
            var longer = new Windows.ApplicationModel.ExtendedExecution.ExtendedExecutionSession { Reason = Windows.ApplicationModel.ExtendedExecution.ExtendedExecutionReason.Unspecified };
            longer.Revoked += (s, a) => { try { _stop?.Cancel(); } catch (Exception) { } };
            try
            {
                try { await longer.RequestExtensionAsync(); } catch (Exception) { }   // so that a call does not stop it; without it, it stops well
                Work(T("A copiar para as Pessoas", "Copying to People"), true);
                await PlanAsync();   // somebody may have been changed in People while this page was open
                List<Linha> now = Chosen();
                WorkBar.IsIndeterminate = false; WorkBar.Maximum = Math.Max(1, now.Count);
                bool photos = PhotosBox.IsChecked == true;
                Pessoas.Feito done = await Pessoas.CopiarAsync(now, photos, new Progress<int>(n => { WorkBar.Value = n; WorkCount.Text = n + " / " + now.Count; }), _stop.Token);
                title = done.Parado ? T("Parado a meio", "Stopped halfway") : T("Está feito", "Done");
                List<string> lines = new List<string>();
                lines.Add(Of(done.Novos, T("contacto novo", "new contact"), T("contactos novos", "new contacts")) + (done.Mudados > 0 ? T(" e ", " and ") + Of(done.Mudados, T("atualizado", "updated"), T("atualizados", "updated")) : string.Empty) + ".");
                if (done.Parado) lines.Add(T("Os que já foram copiados ficam. Abre o mesmo ficheiro para continuar: ninguém fica repetido.", "Those already copied stay. Open the same file to go on: nobody is doubled."));
                if (done.Simples > 0) lines.Add(Of(done.Simples, T("ficou só com nome, números e correio, porque o telemóvel recusou o resto.", "stayed with name, numbers and mail only, because the phone refused the rest."), T("ficaram só com nome, números e correio, porque o telemóvel recusou o resto.", "stayed with name, numbers and mail only, because the phone refused the rest.")));
                if (done.SemFoto > 0) lines.Add(Of(done.SemFoto, T("ficou sem a fotografia, que o telemóvel recusou.", "stayed without the photo, which the phone refused."), T("ficaram sem a fotografia, que o telemóvel recusou.", "stayed without the photo, which the phone refused.")));
                if (done.PorMudar.Count > 0) lines.Add(T("Já tens, mas não foram atualizados: ", "You have them, but they were not updated: ") + string.Join(", ", done.PorMudar.Take(20)) + (done.PorMudar.Count > 20 ? "…" : "."));
                if (done.Falhados.Count > 0) lines.Add(T("Não entraram: ", "Not copied: ") + string.Join(", ", done.Falhados.Take(20)) + (done.Falhados.Count > 20 ? "…" : "."));
                text = string.Join("\n\n", lines);
            }
            catch (Exception ex)
            {
                title = T("Não foi tudo copiado", "Not everything was copied");
                text = Rocka.Falhas.Say(ex) + "\n\n" + T("Abre o mesmo ficheiro para continuar: ninguém fica repetido.", "Open the same file to go on: nobody is doubled.");
            }
            finally
            {
                if (held) try { awake.RequestRelease(); } catch (Exception) { }
                longer.Dispose();
                _stop.Dispose(); _stop = null; _busy = false; _copying.TrySetResult(true);
            }
            Done(title, text, true);
        }

        /// <summary>The system is about to stop the app: a copy ends after the person it is on, and its notes are written.</summary>
        public Task HoldAsync()
        {
            if (_stop == null) return Task.CompletedTask;
            _stop.Cancel();
            return Task.WhenAny(_copying.Task, Task.Delay(4000));
        }

        private void Done(string title, string text, bool people)
        {
            DoneTitle.Text = title; DoneText.Text = text;
            PeopleButton.Visibility = people ? Visibility.Visible : Visibility.Collapsed;
            EndButton.Margin = new Thickness(0, people ? 8 : 20, 0, 0);
            _file = null; _plan = null; _others = null; People.ItemsSource = null;
            Show(DonePanel);
        }

        private void Stop_Click(object sender, RoutedEventArgs e) { StopButton.IsEnabled = false; _stop?.Cancel(); }

        private async void People_Click(object sender, RoutedEventArgs e)
        {
            bool ok = false;
            try { ok = await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-people:")); } catch (Exception) { }
            if (!ok) await TellAsync(T("Abre a app Pessoas no menu do telemóvel.", "Open the People app from the phone's menu."));
        }

        // ---- the other way, and undoing ----

        private async void Keep_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            _busy = true;
            string wrong = null;
            try
            {
#if DEBUG
                if (Rocka.Ui.Retratos.On)
                {
                    StorageFile made = await ApplicationData.Current.LocalFolder.CreateFileAsync("demo-saved.vcf", CreationCollisionOption.OpenIfExists);
                    Work(T("A guardar os teus contactos", "Saving your contacts"), false);
                    Done(T("Está guardado", "Saved"), await Pessoas.GuardarAsync(made, new Progress<int>(k => WorkCount.Text = k.ToString()), true) + ".", false);
                    return;
                }
#endif
                FileSavePicker pick = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = "contactos-" + DateTime.Now.ToString("yyyy-MM-dd") };
                pick.FileTypeChoices.Add(T("contactos", "contacts"), new List<string> { ".vcf" });
                StorageFile f = await pick.PickSaveFileAsync();
                if (f == null) return;
                Work(T("A guardar os teus contactos", "Saving your contacts"), false);
                int n = await Pessoas.GuardarAsync(f, new Progress<int>(k => WorkCount.Text = k.ToString()));
                Done(T("Está guardado", "Saved"), T(Of(n, "contacto", "contactos") + " em " + f.Name + ". O Android, o iPhone, o Outlook e a Google leem este ficheiro.", Of(n, "contact", "contacts") + " in " + f.Name + ". Android, the iPhone, Outlook and Google read this file."), false);
            }
            catch (Exception ex) { wrong = Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
            if (wrong != null) { Home(); await TellAsync(wrong); }
        }

        private async void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            _busy = true;
            string wrong = null;
            try
            {
                int n = await Pessoas.QuantosAsync();
                if (n == 0 || !await AskAsync(string.Format(T("Tirar das Pessoas os {0} contactos que esta app trouxe? Os das outras contas ficam. Não dá para desfazer, a não ser copiando outra vez.", "Remove from People the {0} contacts this app brought? Those of other accounts stay. It cannot be undone, except by copying again."), n), T("tirar", "remove"))) return;
                Work(T("A tirar das Pessoas", "Removing from People"), false);
                await Pessoas.TirarAsync();
            }
            catch (Exception ex) { wrong = Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
            Home();
            if (wrong != null) await TellAsync(wrong);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System.Display;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Cortana
{
    /// <summary>
    /// "Eu > cópia de segurança": keep now, put back, and take back a restore. Built in code from the shared pieces and shown over the
    /// hub. One page at a time: while it works, or holds a file made or open, coming back finds the same page.
    /// </summary>
    internal sealed class CopiaPage
    {
        private const int Least = 8;
        private static CopiaPage _working, _kept;
        private readonly StackPanel _b = new StackPanel { Padding = new Thickness(14, 4, 14, 24) };
        private readonly ScrollViewer _root;
        private readonly DisplayRequest _awake = new DisplayRequest();
        private CopiaCentro.Aberta _open;
        private static bool _changed;
        /// <summary>This app's own things were put back or taken back, so what is on the hub is old. True once.</summary>
        public static bool TakeChanged() { bool was = _changed && _working == null; if (was) _changed = false; return was; }

        public UIElement Root { get { return _root; } }

        private CopiaPage() { _root = new ScrollViewer { Content = _b, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }; Start(); }

        public static CopiaPage Get() { return _working ?? _kept ?? new CopiaPage(); }

        /// <summary>It works, or holds a file made or open: a backup by itself would take what it needs away.</summary>
        public static bool Held { get { return _working != null || _kept != null; } }

        /// <summary>"Última cópia há X dias", for the line in "eu". Late: more than thirty days.</summary>
        public static string LastLine(out bool late)
        {
            int days = CopiaCentro.DaysSince, up = CopiaDrive.DaysSince;
            if (up >= 0 && (days < 0 || up < days)) days = up;
            late = days > 30 || CopiaDrive.Late;
            return days < 0 ? L.T("ainda sem nenhuma cópia", "no backup yet") : days == 0 ? L.T("última cópia hoje", "last backup today") : days == 1 ? L.T("última cópia ontem", "last backup yesterday") : L.F("última cópia há {0} dias", "last backup {0} days ago", days);
        }

        // ---- pieces ----

        private static Style Look(string name) { return (Style)Application.Current.Resources[name]; }

        private TextBlock Say(string text, string look = "RkBody")
        {
            TextBlock t = new TextBlock { Text = text, Style = Look(look), TextWrapping = TextWrapping.Wrap, MaxLines = 0, Margin = new Thickness(0, 0, 0, 12) };
            _b.Children.Add(t);
            return t;
        }

        private Button Do(string text, Func<Task> work)
        {
            Button b = new Button { Content = text, Style = Look("RkButton"), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
            b.Click += async (s, e) => await RunAsync(work);
            _b.Children.Add(b);
            return b;
        }

        private async Task RunAsync(Func<Task> work)
        {
            if (_working != null) return;
            _working = this;
            try { _awake.RequestActive(); } catch (Exception) { }
            try { await CopiaDrive.StopAsync(); await work(); }
            catch (Exception ex) { Falhas.Write("copia de seguranca", ex, null); Clear(); Say(Falhas.Say(ex)); Back(); }
            finally
            {
                try { _awake.RequestRelease(); } catch (Exception) { }
                _working = null;
            }
        }

        private void Clear() { _b.Children.Clear(); }
        private void Back() { Do(L.T("voltar", "back"), () => { Start(); return Task.FromResult(0); }); }

        // one line per app: its name, and what was kept or why it stayed out
        private TextBlock Row(CopiaDe app, UIElement before = null)
        {
            StackPanel w = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            if (before != null) w.Children.Add(before);
            else w.Children.Add(new TextBlock { Text = app.Title, Style = Look("RkName") });
            TextBlock line = new TextBlock { Style = Look("RkMeta"), TextWrapping = TextWrapping.Wrap, MaxLines = 0 };
            w.Children.Add(line);
            _b.Children.Add(w);
            Fill(line, app);
            return line;
        }

        private static void Fill(TextBlock line, CopiaDe app)
        {
            line.Text = app.Out != null ? L.T("Ficou de fora: ", "Left out: ") + app.Out : app.Said ?? string.Empty;
            if (app.Out != null) line.Foreground = (Brush)Application.Current.Resources["RkError"];
        }

        // ---- the start ----

        private void Start()
        {
            if (_open != null) _open.Dispose();
            _open = null;
            _told = null;
            _kept = null;
            var gone = Nuvem.Drive.TidyAsync();   // one brought from the Drive, not needed any more
            Clear();
            bool late;
            string last = LastLine(out late);
            Say(L.T("Junta num só ficheiro as tuas notas, eventos deste telemóvel, favoritos, listas e definições de todas as apps. Fechado com uma palavra-passe tua.",
                "Puts your notes, this phone's events, favourites, lists and settings from every app in one file. Closed with a password of yours."));
            Say(L.T("Leva também os códigos de dois passos e os cofres. Não leva as entradas nas contas, as conversas nem as fotografias da galeria.", "It also takes the two-step codes and the vaults. It does not take your sign-ins, chats or the gallery's pictures."), "RkMeta");
            TextBlock when = Say(last, "RkName");
            if (late) when.Foreground = (Brush)Application.Current.Resources["RkError"];
            if (CopiaCentro.Pending.Count > 0)
            {
                Say(L.T("Repuseste uma cópia há pouco. Confirma nas apps se está tudo como queres. Desfazer tira só o que a cópia trouxe.", "You put a backup back. Check in the apps that all is as you want. Undo takes out only what the backup brought."));
                Do(L.T("está bem assim", "it is fine"), () => SettleAsync(false));
                Do(L.T("desfazer a reposição", "undo the restore"), () => SettleAsync(true));
            }
            Do(L.T("guardar agora", "keep now"), () => { AskNew(); return Task.FromResult(0); });
            Do(L.T("repor de um ficheiro", "put back from a file"), PickAsync);
            StartDrive();
        }

        // ---- by itself, in the person's Drive ----

        private TextBlock _told;

        private void StartDrive()
        {
            TextBlock title = Say(L.T("No teu Google Drive", "In your Google Drive"), "RkName");
            title.Margin = new Thickness(0, 24, 0, 6);
            if (!CopiaDrive.On)
            {
                Say(L.T("Uma cópia por dia, sozinha, quando abres a Aura em Wi-Fi. Vai já cifrada do telemóvel: a Google não a consegue ler.", "One backup a day, by itself, when you open Aura on Wi-Fi. It leaves the phone already encrypted: Google cannot read it."));
                Do(L.T("ligar a cópia automática", "turn on the automatic backup"), async () => { if (await CopiaDrive.SignInAsync()) AskAuto(); });
            }
            else
            {
                _told = Say(string.Empty);
                Told();
                Do(L.T("guardar agora no Drive", "keep now in the Drive"), DriveNowAsync);
                Do(L.T("desligar a cópia automática", "turn off the automatic backup"), async () =>
                {
                    await CopiaDrive.OffAsync();
                    Start();
                    Say(L.T("Desligada. As cópias que estão no Drive ficam lá.", "Turned off. The backups in the Drive stay there."), "RkMeta");
                });
            }
            Do(L.T("repor do Drive", "put back from the Drive"), ListAsync);
        }

        /// <summary>The line of the automatic one, written again when it goes on or ends.</summary>
        public static void Refresh() { CopiaPage p = _last; if (p != null && p._told != null) p.Told(); }
        private static CopiaPage _last;

        private void Told()
        {
            _last = this;
            bool wrong;
            _told.Text = CopiaDrive.Line(out wrong);
            if (wrong) _told.Foreground = (Brush)Application.Current.Resources["RkError"]; else _told.ClearValue(TextBlock.ForegroundProperty);
        }

        private void AskAuto()
        {
            Clear();
            Say(L.F("Escolhe a palavra-passe das cópias do Drive, com {0} letras ou mais. Quatro ou cinco palavras à tua escolha servem bem.", "Choose the password of the Drive's backups, {0} characters or more. Four or five words of your choice do well.", CopiaDrive.Least));
            Say(L.T("Escreve-a num papel: noutro telemóvel, só abres a cópia com ela, e ninguém a pode recuperar. Neste telemóvel fica uma chave feita a partir dela, para a cópia se fazer sozinha.", "Write it on paper: on another phone the backup only opens with it, and nobody can recover it. A key made from it stays on this phone, so that the backup can be made by itself."));
            PasswordBox one = Secret(L.T("palavra-passe", "password")), two = Secret(L.T("outra vez", "again"));
            TextBlock wrong = Say(string.Empty, "RkMeta");
            wrong.Foreground = (Brush)Application.Current.Resources["RkError"];
            Do(L.T("ligar e fazer a primeira", "turn on and make the first"), async () =>
            {
                if (one.Password.Length < CopiaDrive.Least) { wrong.Text = L.T("É curta demais.", "It is too short."); return; }
                if (one.Password != two.Password) { wrong.Text = L.T("As duas não são iguais.", "The two are not the same."); return; }
                string password = one.Password;
                Clear();
                await CopiaDrive.TurnOnAsync(password);
                await DriveNowAsync();
            });
            Back();
        }

        private async Task DriveNowAsync()
        {
            if (!await CopiaDrive.SignInAsync()) { Start(); return; }
            Clear();
            Say(L.T("A juntar e a enviar para o Drive. Não saias daqui até acabar.", "Putting it together and sending it to the Drive. Stay here until it is done."));
            TextBlock now = Say(string.Empty, "RkName");
            List<CopiaDe> apps = await CopiaDrive.MakeAsync(t => now.Text = t);
            now.Text = L.T("Está no Drive, e verificada.", "It is in the Drive, and checked.");
            foreach (CopiaDe a in apps) Row(a);
            Back();
        }

        private async Task ListAsync()
        {
            if (!await CopiaDrive.SignInAsync()) return;
            Clear();
            TextBlock now = Say(L.T("a ver o que há no Drive…", "looking at what is in the Drive…"));
            List<CopiaNoDrive> all = await CopiaDrive.ListAsync();
            now.Text = all.Count == 0 ? L.T("Não há cópias da Aura nesta conta. Se vês uma no site do Drive, descarrega-a e usa \"repor de um ficheiro\".", "There are no backups of Aura in this account. If you see one on Drive's site, download it and use \"put back from a file\".")
                : L.T("Escolhe a cópia. Nada muda antes de veres o que ela traz.", "Choose the backup. Nothing changes before you see what it brings.");
            foreach (CopiaNoDrive c in all.Take(30))
            {
                CopiaNoDrive one = c;
                Do(one.When.ToLocalTime().ToString("g") + "\n" + one.Phone + " · " + one.Size, async () =>
                {
                    Clear();
                    TextBlock t = Say(string.Empty);
                    AskOld(await CopiaDrive.BringAsync(one, x => t.Text = x), null);
                });
            }
            Back();
        }

        private async Task SettleAsync(bool undo)
        {
            Clear();
            TextBlock now = Say(string.Empty);
            if (undo && CopiaCentro.Pending.Contains("cortana")) _changed = true;
            List<CopiaDe> failed = await CopiaCentro.SettleAsync(undo, a => now.Text = a.Title);
            if (failed.Count == 0) now.Text = undo ? L.T("Desfeito. O que escreveste entretanto ficou.", "Undone. What you wrote since is still there.") : L.T("Fica assim.", "It stays this way.");
            else { now.Text = L.T("Estas apps não responderam. Podes tentar outra vez.", "These apps did not answer. You can try again."); foreach (CopiaDe a in failed) Row(a); }
            Back();
        }

        // ---- keeping ----

        private PasswordBox Secret(string header)
        {
            PasswordBox p = new PasswordBox { Header = header, Margin = new Thickness(0, 0, 0, 12), PasswordRevealMode = PasswordRevealMode.Peek };
            _b.Children.Add(p);
            return p;
        }

        private void AskNew()
        {
            Clear();
            Say(L.F("Escolhe uma palavra-passe, com {0} letras ou mais.", "Choose a password, {0} characters or more.", Least));
            Say(L.T("Sem ela a cópia não se abre. Não fica guardada em lado nenhum: escreve-a num papel.", "Without it the backup does not open. It is not kept anywhere: write it on paper."));
            PasswordBox one = Secret(L.T("palavra-passe", "password")), two = Secret(L.T("outra vez", "again"));
            TextBlock wrong = Say(string.Empty, "RkMeta");
            wrong.Foreground = (Brush)Application.Current.Resources["RkError"];
            Do(L.T("fazer a cópia", "make the backup"), async () =>
            {
                if (one.Password.Length < Least) { wrong.Text = L.T("É curta demais.", "It is too short."); return; }
                if (one.Password != two.Password) { wrong.Text = L.T("As duas não são iguais.", "The two are not the same."); return; }
                await SaveAsync(one.Password);
            });
            Back();
        }

        private async Task SaveAsync(string password)
        {
            Clear();
            Say(L.T("A juntar. Não saias daqui até acabar.", "Putting it together. Stay here until it is done."));
            List<CopiaDe> apps = CopiaCentro.Apps();
            Dictionary<string, TextBlock> lines = new Dictionary<string, TextBlock>();
            StorageFile made = await CopiaCentro.SaveAsync(password, apps, a =>
            {
                TextBlock line;
                if (!lines.TryGetValue(a.Name, out line)) { lines[a.Name] = line = Row(a); line.Text = "…"; }
                else Fill(line, a);
            });
            _kept = this;   // until "back": leaving the page does not lose the file just made
            int left = apps.Count(a => a.Out != null), unread = apps.Sum(a => a.Missing);
            TextBlock end = Say(left == 0 && unread > 0 ? L.F("O ficheiro está feito e verificado, mas não está completo: {0} coisas não se leram. Vê em cima quais as apps. Falta escolheres onde fica.", "The file is made and checked, but it is not complete: {0} things could not be read. See above in which apps. Choose where it goes.", unread)
                : left == 0 ? L.T("Está tudo no ficheiro, e verificado. Falta escolheres onde fica.", "It is all in the file, and checked. Choose where it goes.")
                : L.F("O ficheiro está feito e verificado, mas ficaram {0} apps de fora. Falta escolheres onde fica.", "The file is made and checked, but {0} apps were left out. Choose where it goes.", left));
            Do(L.T("escolher onde fica", "choose where it goes"), async () =>
            {
                FileSavePicker pick = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = "copia-" + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) };
                pick.FileTypeChoices.Add(L.T("cópia de segurança", "backup"), new List<string> { ".rocka" });
                StorageFile place = await pick.PickSaveFileAsync();
                if (place == null) return;
                try { await CopiaCentro.PutAsync(made, place); end.Text = L.F("Guardada em {0}.", "Kept in {0}.", place.Name); }
                catch (Exception ex) { end.Text = Falhas.Say(ex); }   // the file made is still here: another place can be chosen
            });
            Do(L.T("partilhar", "share"), () => { Share(made); return Task.FromResult(0); });
            Back();
        }

        private static void Share(StorageFile made)
        {
            DataTransferManager m = DataTransferManager.GetForCurrentView();
            Windows.Foundation.TypedEventHandler<DataTransferManager, DataRequestedEventArgs> give = null;
            give = (s, e) =>
            {
                m.DataRequested -= give;
                e.Request.Data.Properties.Title = L.T("cópia de segurança", "backup");
                e.Request.Data.SetStorageItems(new[] { made });
            };
            m.DataRequested += give;
            DataTransferManager.ShowShareUI();
        }

        // ---- putting back ----

        private async Task PickAsync()
        {
            FileOpenPicker pick = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            pick.FileTypeFilter.Add("*");   // a mail app may have changed the ending: what is inside says whether it is a backup
            StorageFile file = await pick.PickSingleFileAsync();
            if (file == null) return;
            AskOld(file, null);
        }

        private void AskOld(StorageFile file, string wrong)
        {
            Clear();
            Say(file.Name, "RkName");
            PasswordBox p = Secret(L.T("palavra-passe desta cópia", "this backup's password"));
            if (wrong != null) Say(wrong, "RkMeta").Foreground = (Brush)Application.Current.Resources["RkError"];
            Do(L.T("abrir", "open"), async () =>
            {
                string password = p.Password;
                Clear();
                TextBlock now = Say(string.Empty);
                try { _open = await CopiaCentro.OpenAsync(file, password, t => now.Text = t); _kept = this; }
                catch (CopiaErro ex) when (ex.Password) { AskOld(file, ex.Message); return; }
                Choose();
            });
            Back();
        }

        private void Choose()
        {
            Clear();
            Say(L.F("Cópia de {0}. Nada foi mudado ainda.", "Backup from {0}. Nothing was changed yet.", _open.Made.ToLocalTime().ToString("g")));
            Say(L.T("O que já tens fica. Uma nota alterada nos dois lados fica com a versão mais recente.", "What you have stays. A note changed in both places keeps the newest version."), "RkMeta");
            foreach (CopiaDe app in _open.Apps)
            {
                CopiaDe a = app;
                CheckBox box = new CheckBox { Content = a.Title, IsChecked = a.Chosen, IsEnabled = a.Useful };
                box.Click += (s, e) => a.Chosen = box.IsChecked == true;
                Row(a, box);
            }
            CheckBox swap = null;
            if (_open.Apps.Any(a => a.Different > 0))
            {
                swap = new CheckBox { Content = new TextBlock { Text = L.T("trocar também o nome, a cidade, o clube e o aspeto pelos da cópia", "also swap the name, city, club and look for the backup's"), TextWrapping = TextWrapping.Wrap, MaxLines = 0 }, Margin = new Thickness(0, 0, 0, 12) };
                _b.Children.Add(swap);
            }
            TextBlock none = Say(string.Empty, "RkMeta");
            Do(L.T("repor", "put back"), async () =>
            {
                if (!_open.Apps.Any(a => a.Chosen && a.Out == null)) { none.Text = L.T("Não há nada marcado.", "Nothing is ticked."); return; }
                await RestoreAsync(swap != null && swap.IsChecked == true);
            });
            Do(L.T("voltar", "back"), () => { Start(); return CopiaCentro.CleanAsync(); });
        }

        private async Task RestoreAsync(bool swap)
        {
            Clear();
            Say(L.T("A repor. Não saias daqui até acabar.", "Putting it back. Stay here until it is done."));
            CopiaCentro.Aberta open = _open;
            _open = null;
            _kept = null;
            if (open.Apps.Any(a => a.Name == "cortana" && a.Chosen)) _changed = true;
            Dictionary<string, TextBlock> lines = new Dictionary<string, TextBlock>();
            await CopiaCentro.RestoreAsync(open, swap, a =>
            {
                TextBlock line;
                if (!lines.TryGetValue(a.Name, out line)) { lines[a.Name] = line = Row(a); line.Text = "…"; }
                else Fill(line, a);
            });
            Say(L.T("Já está. Fecha e abre as apps que estavam abertas e vê se está tudo como queres.", "Done. Close and open again the apps that were open, and check that all is as you want."));
            _kept = this;   // until "back": whoever left halfway finds how it ended
            Back();
        }
    }
}

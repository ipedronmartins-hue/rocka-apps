using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.ShareTarget;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Nuvem
{
    /// <summary>The files our apps keep in the person's Google Drive: send, open, save on the phone, throw away. Other apps send here by sharing.</summary>
    public sealed partial class MainPage : Page
    {
        private bool _signedIn, _loading;
        private CancellationTokenSource _moving;   // one file moves at a time

        public MainPage()
        {
            this.InitializeComponent();
            PhotoButton.Label = T("fotografia", "photo");
            FileButton.Label = T("ficheiro", "file");
            AgainButton.Label = T("atualizar", "refresh");
            LookButton.Label = T("aspeto e agradecimentos", "look and thanks");
            AccountButton.Label = T("conta Google", "Google account");
            Loaded += (s, e) => Window.Current.VisibilityChanged += Back;
            Unloaded += (s, e) => Window.Current.VisibilityChanged -= Back;
        }

        // back in the app: the account may have come or gone in another of ours
        private async void Back(object sender, Windows.UI.Core.VisibilityChangedEventArgs e)
        {
            if (!e.Visible || _sharing) return;
            string was = _which;
            await AccountAsync();
            if (_which != was) await RefreshAsync();
        }

        private string _which = string.Empty;
        private bool _sharing, _again;

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        /// <summary>The theme, the picture and the thanks, the same sheet in every app.</summary>
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            ShareOperation shared = e.Parameter as ShareOperation;
            if (shared != null) { await TakeAsync(shared); return; }
#if DEBUG
            if (Rocka.Ui.Retratos.On) { Bar.Visibility = Visibility.Visible; List.ItemsSource = Demo(); return; }
#endif
            await Drive.TidyAsync();
            await RefreshAsync();
        }

        private async Task AccountAsync()
        {
            try { await Rocka.ContaGoogle.ReadAsync(); } catch (Exception) { }
            _signedIn = Rocka.ContaGoogle.Can(Rocka.ContaGoogle.Drive);
            string now = _signedIn ? Rocka.ContaGoogle.Which : string.Empty;
            if (_which.Length > 0 && now != _which) await Drive.TidyAsync();   // what was opened with that account goes with it
            _which = now;
            Bar.Visibility = _sharing ? Visibility.Collapsed : Visibility.Visible;
            PhotoButton.Visibility = FileButton.Visibility = AgainButton.Visibility = _signedIn ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Say(string text, string action)
        {
            List.ItemsSource = null;
            Empty.Text = text;
            Empty.ActionText = action;
            Empty.Visibility = Visibility.Visible;
        }

        internal async Task RefreshAsync()
        {
            if (_loading) { _again = true; return; }
            _loading = true;
            // asked again meanwhile (another account, a file sent): once more, whatever way the first round ended
            try { do { _again = false; await LoadAsync(); } while (_again); }
            finally { _loading = false; Busy.Visibility = Visibility.Collapsed; }
        }

        private async Task LoadAsync()
        {
            try
            {
                await AccountAsync();
                if (!_signedIn)
                {
                    Say(T("As fotografias e os ficheiros que mandares do telemóvel ficam no teu Google Drive. Esta app só vê o que as nossas apps lá puseram.", "The photos and files you send from the phone stay in your Google Drive. This app only sees what our apps put there."), T("entrar com a Google", "sign in with Google"));
                    return;
                }
                Busy.Visibility = Visibility.Visible;
                List<Ficheiro> list = await Drive.ListAsync();
                if (_again) return;   // the account changed while it was coming
                Empty.Visibility = Visibility.Collapsed;
                List.ItemsSource = list;
                if (list.Count == 0) Say(T("Ainda não há nada. Manda uma fotografia ou um ficheiro, ou partilha de outra app para a Nuvem.", "Nothing yet. Send a photo or a file, or share to Nuvem from another app."), null);
            }
            catch (Exception ex)
            {
                await AccountAsync();   // the sign-in may have ended just now
                if (List.ItemsSource == null || !_signedIn) Say(Rocka.Falhas.Say(ex), _signedIn ? T("tentar outra vez", "try again") : T("entrar com a Google", "sign in with Google"));
                else await TellAsync(Rocka.Falhas.Say(ex));   // the list that was there stays
            }
        }

        private static async Task TellAsync(string text)
        {
            try { await new MessageDialog(text, "Nuvem").ShowAsync(); } catch (Exception) { }
        }

        private async void Empty_ActionClick(object sender, RoutedEventArgs e)
        {
            if (!_signedIn && !await Rocka.EntrarGoogle.AbrirAsync(Rocka.ContaGoogle.Drive)) return;
            await RefreshAsync();
        }

        private async void Account_Click(object sender, RoutedEventArgs e)
        {
            await Rocka.EntrarGoogle.AbrirAsync(Rocka.ContaGoogle.Drive);
            await RefreshAsync();
        }

        private async void Again_Click(object sender, RoutedEventArgs e) { await RefreshAsync(); }

        // ---- sending ----

        private async void Photo_Click(object sender, RoutedEventArgs e) { await PickAsync(PickerLocationId.PicturesLibrary, PickerViewMode.Thumbnail, ".jpg", ".jpeg", ".png", ".gif", ".heic", ".mp4", ".mov"); }
        private async void File_Click(object sender, RoutedEventArgs e) { await PickAsync(PickerLocationId.DocumentsLibrary, PickerViewMode.List, "*"); }

        private async Task PickAsync(PickerLocationId place, PickerViewMode view, params string[] types)
        {
            try
            {
                FileOpenPicker pick = new FileOpenPicker { SuggestedStartLocation = place, ViewMode = view };
                foreach (string t in types) pick.FileTypeFilter.Add(t);
                IReadOnlyList<StorageFile> files = await pick.PickMultipleFilesAsync();
                if (files != null && files.Count > 0) { await SendAsync(files); await RefreshAsync(); }
            }
            catch (Exception ex) { await TellAsync(Rocka.Falhas.Say(ex)); }
        }

        // true when all went; what did not go is named
        private async Task<bool> SendAsync(IReadOnlyList<StorageFile> files)
        {
            int sent = 0;
            bool ok = await MoveAsync(async (progress, stop) =>
            {
                foreach (StorageFile f in files)
                {
                    MoveText.Text = (files.Count > 1 ? (sent + 1) + "/" + files.Count + "  " : string.Empty) + f.Name;
                    MoveBar.Value = 0;
                    try { await Drive.SendAsync(f, progress, stop); }
                    catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
                    catch (Exception ex) { throw new InvalidOperationException(f.Name + ": " + Rocka.Falhas.Say(ex) + (sent > 0 ? " " + T("Antes deste foram enviados ", "Sent before it: ") + sent + "." : string.Empty)); }
                    sent++;
                }
            });
            return ok && sent == files.Count;
        }

        private async Task<bool> MoveAsync(Func<IProgress<double>, CancellationToken, Task> work)
        {
            if (_moving != null) { await TellAsync(T("Ainda há um ficheiro a caminho. Espera que acabe.", "A file is still on its way. Wait for it.")); return false; }
            CancellationTokenSource stop = _moving = new CancellationTokenSource();
            MoveBar.Value = 0;
            MovePanel.Visibility = Visibility.Visible;
            var awake = new Windows.System.Display.DisplayRequest();   // the app stops with the screen off
            bool held = false;
            try { awake.RequestActive(); held = true; } catch (Exception) { }
            try { await work(new Progress<double>(v => MoveBar.Value = v), stop.Token); return true; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return false; }
            catch (Exception ex) { await TellAsync(Rocka.Falhas.Say(ex)); return false; }
            finally
            {
                if (held) try { awake.RequestRelease(); } catch (Exception) { }
                MovePanel.Visibility = Visibility.Collapsed;
                _moving = null;
                stop.Dispose();
            }
        }

        private void Stop_Click(object sender, RoutedEventArgs e) { try { _moving?.Cancel(); } catch (ObjectDisposedException) { } }

        // files shared by another app (Fotos, Clipe, the backup of the Aura...): sent, and this window closes by itself
        private async Task TakeAsync(ShareOperation op)
        {
            _sharing = true;
            List<StorageFile> files = new List<StorageFile>();
            try
            {
                if (op.Data.Contains(StandardDataFormats.StorageItems)) files = (await op.Data.GetStorageItemsAsync()).OfType<StorageFile>().ToList();
                op.ReportDataRetrieved();
            }
            catch (Exception ex) { Say(Rocka.Falhas.Say(ex), null); return; }
            if (files.Count == 0) { Say(T("Não veio nenhum ficheiro.", "No file came."), null); return; }
            await AccountAsync();
            if (!_signedIn) { Say(T("Abre primeiro a Nuvem e entra com a Google. Depois volta a partilhar.", "Open Nuvem first and sign in with Google. Then share again."), null); return; }
            Say(T("A enviar para o teu Drive.", "Sending to your Drive."), null);
            try { op.ReportStarted(); } catch (Exception) { }   // it may take long: the system lets it finish
            if (await SendAsync(files))
            {
                Empty.Text = T("Enviado.", "Sent.");
                await Task.Delay(700);
                try { op.ReportCompleted(); } catch (Exception) { }
            }
            else
            {
                Empty.Text = T("Não foi tudo enviado.", "Not everything was sent.");
                try { op.ReportError(Empty.Text); } catch (Exception) { }
            }
        }

        // ---- one file ----

        private void List_ItemClick(object sender, ItemClickEventArgs e)
        {
            Ficheiro f = e.ClickedItem as Ficheiro;
            if (f == null) return;
            MenuFlyout menu = new MenuFlyout();
            Add(menu, T("abrir", "open"), () => OpenAsync(f));
            Add(menu, T("guardar no telemóvel", "save on the phone"), () => SaveAsync(f));
            Add(menu, T("deitar no lixo do Drive", "move to the Drive's bin"), () => BinAsync(f));
            FrameworkElement row = List.ContainerFromItem(f) as FrameworkElement;
            menu.ShowAt(row ?? List);
        }

        private static void Add(MenuFlyout menu, string text, Func<Task> work)
        {
            MenuFlyoutItem item = new MenuFlyoutItem { Text = text };
            item.Click += async (s, a) => { try { await work(); } catch (Exception ex) { await TellAsync(Rocka.Falhas.Say(ex)); } };
            menu.Items.Add(item);
        }

        private async Task<StorageFile> BringAsync(Ficheiro f)
        {
            StorageFile here = null;
            await MoveAsync(async (progress, stop) => { MoveText.Text = f.Name; here = await Drive.BringAsync(f, progress, stop); });
            return here;
        }

        private async Task OpenAsync(Ficheiro f)
        {
            StorageFile here = await BringAsync(f);
            if (here != null && !await Windows.System.Launcher.LaunchFileAsync(here)) await TellAsync(T("Nenhuma app do telemóvel abre este tipo de ficheiro.", "No app on the phone opens this kind of file."));
        }

        private async Task SaveAsync(Ficheiro f)
        {
            string kind = System.IO.Path.GetExtension(f.Name);
            if (string.IsNullOrEmpty(kind) || kind.Length < 2 || kind.Contains(" ")) kind = ".bin";
            FileSavePicker pick = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(f.Name) };
            pick.FileTypeChoices.Add(kind.Substring(1).ToUpperInvariant(), new List<string> { kind });
            StorageFile place = await pick.PickSaveFileAsync();
            if (place == null) return;
            StorageFile here = await BringAsync(f);
            if (here == null) return;
            await here.CopyAndReplaceAsync(place);
            try { await here.DeleteAsync(); } catch (Exception) { }
            await TellAsync(T("Guardado: ", "Saved: ") + place.Name);
        }

        private async Task BinAsync(Ficheiro f)
        {
            MessageDialog sure = new MessageDialog(T("Vai para o lixo do teu Google Drive, onde fica 30 dias.", "It goes to your Google Drive's bin, where it stays for 30 days."), f.Name);
            sure.Commands.Add(new UICommand(T("deitar no lixo", "move to the bin"), null, true));
            sure.Commands.Add(new UICommand(T("cancelar", "cancel"), null, false));
            sure.DefaultCommandIndex = sure.CancelCommandIndex = 1;
            IUICommand said = await sure.ShowAsync();
            if (said == null || !(said.Id is bool) || !(bool)said.Id) return;
            await Drive.BinAsync(f);
            await RefreshAsync();
        }

#if DEBUG
        private static List<Ficheiro> Demo()
        {
            DateTimeOffset now = DateTimeOffset.Now;
            return new List<Ficheiro>
            {
                new Ficheiro { Name = "copia-2026-12-22.rocka", Type = "application/octet-stream", Size = 1840000, When = now.AddMinutes(-20) },
                new Ficheiro { Name = "WP_20261221_16_42_10.jpg", Type = "image/jpeg", Size = 5230000, When = now.AddHours(-19) },
                new Ficheiro { Name = "praia.mp4", Type = "video/mp4", Size = 48700000, When = now.AddDays(-2) },
                new Ficheiro { Name = "bilhetes.pdf", Type = "application/pdf", Size = 312000, When = now.AddDays(-6) }
            };
        }
#endif
    }
}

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
    /// <summary>The person's Google Drive: its folders, the recent and the shared, search; send, open, save on the phone, throw away. Other apps send here by sharing.</summary>
    public sealed partial class MainPage : Page
    {
        private bool _signedIn, _all, _loading;   // _all: the whole Drive, and not only what our apps put there
        private readonly List<Lugar> _way = new List<Lugar>();   // the last is the one in sight
        private int _round;   // grows when another place comes in sight: what was coming for the last one only stays with it
        private CancellationTokenSource _moving;   // one file moves at a time

        public MainPage()
        {
            this.InitializeComponent();
            PhotoButton.Label = T("fotografia", "photo");
            FileButton.Label = T("ficheiro", "file");
            AgainButton.Label = T("atualizar", "refresh");
            LookButton.Label = T("aspeto e agradecimentos", "look and thanks");
            AccountButton.Label = T("conta Google", "Google account");
            FindButton.Label = T("procurar", "search");
            FindBox.PlaceholderText = T("procurar no Drive", "search the Drive");
            MineButton.Content = T("o meu Drive", "my Drive");
            RecentButton.Content = T("recentes", "recent");
            SharedButton.Content = T("partilhados", "shared");
            AllButton.Content = T("ver o Drive todo", "see the whole Drive");
            Loaded += (s, e) => { Window.Current.VisibilityChanged += Back; if (!_sharing) Windows.UI.Core.SystemNavigationManager.GetForCurrentView().BackRequested += Up; };
            Unloaded += (s, e) => { Window.Current.VisibilityChanged -= Back; if (!_sharing) Windows.UI.Core.SystemNavigationManager.GetForCurrentView().BackRequested -= Up; };
        }

        // back in the app: the account may have come or gone in another of ours
        private async void Back(object sender, Windows.UI.Core.VisibilityChangedEventArgs e)
        {
            if (!e.Visible || _sharing) return;
            string was = _which;
            await AccountAsync();
            if (_which != was) await RefreshAsync();
        }

        // ---- the places ----

        private Lugar Here { get { return _way.Count > 0 ? _way[_way.Count - 1] : null; } }

        private void Up(object sender, Windows.UI.Core.BackRequestedEventArgs e)
        {
            if (e.Handled || _sharing) return;
            if (FindBox.Visibility == Visibility.Visible && (Here == null || Here.Kind != Onde.Procura)) { FindBox.Visibility = Visibility.Collapsed; e.Handled = true; return; }
            if (_way.Count < 2) return;
            _way.RemoveAt(_way.Count - 1);
            e.Handled = true;
            _round++;
            FindBox.Visibility = Visibility.Collapsed;   // Heads shows it again on a search
            ShowPlace();
        }

        private void Start(Onde kind)
        {
            _way.Clear();
            _way.Add(kind == Onde.Pasta ? new Lugar { Kind = kind, Id = "root", Name = T("o meu Drive", "my Drive") } : new Lugar { Kind = kind });
        }

        private void Go(Lugar to, bool first, bool keep = true)
        {
            if (first) _way.Clear(); else if (keep) Keep();
            _way.Add(to);
            _round++;
            FindBox.Visibility = to.Kind == Onde.Procura ? Visibility.Visible : Visibility.Collapsed;
            ShowPlace();
        }

        private void Keep()
        {
            ScrollViewer s = Scroller(List);
            if (Here != null && s != null) Here.At = s.VerticalOffset;
        }

        private static ScrollViewer Scroller(DependencyObject d)
        {
            for (int i = 0; i < Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            {
                DependencyObject c = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(d, i);
                ScrollViewer s = c as ScrollViewer ?? Scroller(c);
                if (s != null) return s;
            }
            return null;
        }

        // what came before is there at once; what never came is asked for
        private void ShowPlace()
        {
            Heads();
            Lugar p = Here;
            Empty.Visibility = Visibility.Collapsed;
            List.ItemsSource = p.List;
            if (p.List == null) { var go = RefreshAsync(); return; }
            Busy.Visibility = Visibility.Collapsed;
            if (p.List.Count == 0) SayNone(p);
            double at = p.At;
            if (at > 0) { List.UpdateLayout(); Scroller(List)?.ChangeView(null, at, null, true); }
        }

        private void Heads()
        {
            Lugar p = Here;
            bool top = _way.Count == 1, there = _signedIn && !_sharing && p != null;
            Places.Visibility = there && _all && top ? Visibility.Visible : Visibility.Collapsed;
            AllButton.Visibility = there && !_all ? Visibility.Visible : Visibility.Collapsed;
            PlaceText.Visibility = there && !top && p.Kind == Onde.Pasta ? Visibility.Visible : Visibility.Collapsed;
            FindButton.Visibility = _signedIn ? Visibility.Visible : Visibility.Collapsed;
            if (!there) { FindBox.Visibility = Visibility.Collapsed; return; }
            if (p.Kind == Onde.Procura) { FindBox.Visibility = Visibility.Visible; FindBox.Text = p.Words; }
            PlaceText.Text = p.Name ?? string.Empty;
            foreach (Button b in new[] { MineButton, RecentButton, SharedButton })
            {
                bool on = b == (p.Kind == Onde.Pasta ? MineButton : p.Kind == Onde.Partilhados ? SharedButton : RecentButton);
                b.Foreground = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources[on ? "Brand" : "RkMuted"];
            }
        }

        private void SayNone(Lugar p)
        {
            Say(p.Kind == Onde.Procura ? T("Não encontrei nada com essas palavras.", "Nothing found with those words.")
                : !_all ? T("Ainda não há nada. Manda uma fotografia ou um ficheiro, ou partilha de outra app para a Nuvem.", "Nothing yet. Send a photo or a file, or share to Cloud from another app.")
                : p.Kind == Onde.Partilhados ? T("Ninguém partilhou nada contigo.", "Nobody has shared anything with you.") : T("Esta pasta está vazia.", "This folder is empty."), null);
        }

        private void Mine_Click(object sender, RoutedEventArgs e) { Go(new Lugar { Kind = Onde.Pasta, Id = "root", Name = T("o meu Drive", "my Drive") }, true); }
        private void Recent_Click(object sender, RoutedEventArgs e) { Go(new Lugar { Kind = Onde.Recentes }, true); }
        private void Shared_Click(object sender, RoutedEventArgs e) { Go(new Lugar { Kind = Onde.Partilhados }, true); }

        private void Find_Click(object sender, RoutedEventArgs e) { FindBox.Visibility = Visibility.Visible; FindBox.Focus(FocusState.Programmatic); FindBox.SelectAll(); }

        private void FindBox_KeyDown(object sender, Windows.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            string words = FindBox.Text.Trim();
            if (words.Length == 0 || Here == null) return;
            List.Focus(FocusState.Programmatic);   // the keyboard goes
            bool again = Here.Kind == Onde.Procura;
            if (again) _way.RemoveAt(_way.Count - 1);   // one search takes the place of the last
            Go(new Lugar { Kind = Onde.Procura, Words = words }, false, !again);
        }

        // the sign-in from before only sees what our apps put there: Google's page once more, for the rest
        private async void All_Click(object sender, RoutedEventArgs e) { await Rocka.EntrarGoogle.AbrirAsync(Rocka.ContaGoogle.DriveAll); await RefreshAsync(); }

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
            if (Rocka.Ui.Retratos.On) { Bar.Visibility = Visibility.Visible; _signedIn = _all = true; Start(Onde.Pasta); Here.List = Demo(); ShowPlace(); return; }
#endif
            await Drive.TidyAsync();
            await RefreshAsync();
        }

        private async Task AccountAsync()
        {
            try { await Rocka.ContaGoogle.ReadAsync(); } catch (Exception) { }
            _signedIn = Rocka.ContaGoogle.Can(Rocka.ContaGoogle.Drive);
            _all = Rocka.ContaGoogle.Can(Rocka.ContaGoogle.DriveAll);
            string now = _signedIn ? Rocka.ContaGoogle.Which + (_all ? "+" : string.Empty) : string.Empty;
            if (_which.Length > 0 && now != _which) await Drive.TidyAsync();   // what was opened with that account goes with it
            if (now != _which || (_signedIn && _way.Count == 0)) { _round++; if (_signedIn) Start(_all ? Onde.Pasta : Onde.Recentes); else _way.Clear(); List.ItemsSource = null; }   // the lists of one account never show in another
            _which = now;
            Heads();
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
                    Say(T("As fotografias e os ficheiros que mandares do telemóvel ficam no teu Google Drive, e aqui vês as pastas que lá tens.", "The photos and files you send from the phone stay in your Google Drive, and here you see the folders you have there."), T("entrar com a Google", "sign in with Google"));
                    return;
                }
                Busy.Visibility = Visibility.Visible;
                Lugar p = Here;
                int round = _round;
                List<Ficheiro> list = await Drive.ListAsync(p, _all, null);
                if (_again || round != _round) { if (_way.Contains(p)) p.List = list; if (Here != null && Here.List == null) _again = true; return; }   // somewhere else by now
                p.List = list;
                p.At = 0;
                Empty.Visibility = Visibility.Collapsed;
                List.ItemsSource = list;
                if (list.Count == 0) SayNone(p);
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
                Lugar p = Here;   // it goes where the person is; from the recent, the shared or a search, to the folder "Lumia"
                string account = Rocka.ContaGoogle.Which;
                bool into = _all && p != null && p.Kind == Onde.Pasta;
                FileOpenPicker pick = new FileOpenPicker { SuggestedStartLocation = place, ViewMode = view };
                foreach (string t in types) pick.FileTypeFilter.Add(t);
                IReadOnlyList<StorageFile> files = await pick.PickMultipleFilesAsync();
                if (files == null || files.Count == 0) return;
                if (into && !p.CanAdd) { await TellAsync(T("Quem partilhou esta pasta não te deixa pôr nada aqui.", "Whoever shared this folder does not let you put anything here.")); return; }
                await SendAsync(files, into ? p.Id : null, into ? p.Name : "Lumia", account);
                Stale();
                await RefreshAsync();
            }
            catch (Exception ex) { await TellAsync(Rocka.Falhas.Say(ex)); }
        }

        // something changed in the Drive: what the other places had is asked again when they come back in sight
        private void Stale() { foreach (Lugar p in _way) if (p != Here) p.List = null; }

        // true when all went; what did not go is named
        private async Task<bool> SendAsync(IReadOnlyList<StorageFile> files, string folder, string named, string account)
        {
            int sent = 0;
            bool ok = await MoveAsync(async (progress, stop) =>
            {
                foreach (StorageFile f in files)
                {
                    MoveText.Text = (files.Count > 1 ? (sent + 1) + "/" + files.Count + "  " : string.Empty) + f.Name + " \u2192 " + named;
                    MoveBar.Value = 0;
                    await Rocka.ContaGoogle.ReadAsync();
                    if (Rocka.ContaGoogle.Which != account) throw new InvalidOperationException(T("A conta Google mudou entretanto. Escolhe outra vez o que queres enviar.", "The Google account changed meanwhile. Choose again what to send."));
                    try { await Drive.SendAsync(f, folder, progress, stop); }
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
            if (!_signedIn) { Say(T("Abre primeiro a Nuvem e entra com a Google. Depois volta a partilhar.", "Open Cloud first and sign in with Google. Then share again."), null); return; }
            Say(T("A enviar para o teu Drive.", "Sending to your Drive."), null);
            try { op.ReportStarted(); } catch (Exception) { }   // it may take long: the system lets it finish
            if (await SendAsync(files, null, "Lumia", Rocka.ContaGoogle.Which))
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
            if (f.More) { var go = MoreAsync(f); return; }
            if (f.Folder) { Go(new Lugar { Kind = Onde.Pasta, Id = f.Target, Name = f.Name, CanAdd = f.CanAdd }, false); return; }
            Menu(f);
        }

        // the next hundred, below the ones that are there
        private async Task MoreAsync(Ficheiro row)
        {
            Lugar p = Here;
            if (_loading || p == null || p.List == null || !p.List.Contains(row)) return;
            _loading = true;
            Busy.Visibility = Visibility.Visible;
            try
            {
                List<Ficheiro> next = await Drive.ListAsync(p, _all, row.Next);
                if (p.List == null || !p.List.Contains(row)) return;
                List<Ficheiro> all = p.List.Where(f => f != row).ToList();
                foreach (Ficheiro f in next) if (f.More || !all.Any(o => o.Id == f.Id)) all.Add(f);
                p.List = all;
                if (p != Here) return;
                Keep();
                ShowPlace();
            }
            catch (Exception ex) { await TellAsync(Rocka.Falhas.Say(ex)); }
            finally { _loading = false; Busy.Visibility = Visibility.Collapsed; if (_again || (Here != null && Here.List == null)) { var go = RefreshAsync(); } }
        }

        private void Row_Holding(object sender, Windows.UI.Xaml.Input.HoldingRoutedEventArgs e)
        {
            Ficheiro f = (sender as FrameworkElement)?.DataContext as Ficheiro;
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started && f != null && !f.More) { e.Handled = true; Menu(f); }
        }

        // the same with a mouse; a finger held down has its own
        private void Row_RightTapped(object sender, Windows.UI.Xaml.Input.RightTappedRoutedEventArgs e)
        {
            Ficheiro f = (sender as FrameworkElement)?.DataContext as Ficheiro;
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse && f != null && !f.More) { e.Handled = true; Menu(f); }
        }

        private void Menu(Ficheiro f)
        {
            MenuFlyout menu = new MenuFlyout();
            if (!f.Folder && (!f.Online || f.AsPdf))
            {
                Add(menu, f.AsPdf ? T("abrir em PDF", "open as PDF") : T("abrir", "open"), () => OpenAsync(f));
                Add(menu, f.AsPdf ? T("guardar em PDF no telemóvel", "save on the phone as PDF") : T("guardar no telemóvel", "save on the phone"), () => SaveAsync(f));
            }
            if (f.Link.StartsWith("https://", StringComparison.Ordinal)) Add(menu, T("abrir no site", "open on the site"), async () => { await Rocka.Links.OpenAsync(new Uri(f.Link), false); });
            if (f.CanBin) Add(menu, T("deitar no lixo do Drive", "move to the Drive's bin"), () => BinAsync(f));
            if (menu.Items.Count == 0) return;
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
            string kind = System.IO.Path.GetExtension(f.FileName);
            if (string.IsNullOrEmpty(kind) || kind.Length < 2 || kind.Contains(" ")) kind = ".bin";
            FileSavePicker pick = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(f.FileName) };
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
            MessageDialog sure = new MessageDialog(f.Folder && f.Target == f.Id ? T("A pasta e tudo o que tem dentro vão para o lixo do teu Google Drive, onde ficam 30 dias.", "The folder and everything in it go to your Google Drive's bin, where they stay for 30 days.") : T("Vai para o lixo do teu Google Drive, onde fica 30 dias.", "It goes to your Google Drive's bin, where it stays for 30 days."), f.Name);
            sure.Commands.Add(new UICommand(T("deitar no lixo", "move to the bin"), null, true));
            sure.Commands.Add(new UICommand(T("cancelar", "cancel"), null, false));
            sure.DefaultCommandIndex = sure.CancelCommandIndex = 1;
            IUICommand said = await sure.ShowAsync();
            if (said == null || !(said.Id is bool) || !(bool)said.Id) return;
            await Drive.BinAsync(f);
            Stale();
            await RefreshAsync();
        }

#if DEBUG
        private static List<Ficheiro> Demo()
        {
            DateTimeOffset now = DateTimeOffset.Now;
            return new List<Ficheiro>
            {
                new Ficheiro { Name = "Lumia", Type = "application/vnd.google-apps.folder", When = now.AddMinutes(-20) },
                new Ficheiro { Name = "Viagens", Type = "application/vnd.google-apps.folder", When = now.AddDays(-9) },
                new Ficheiro { Name = "Contas da casa", Type = "application/vnd.google-apps.spreadsheet", When = now.AddDays(-1) },
                new Ficheiro { Name = "Roteiro dos Açores", Type = "application/vnd.google-apps.document", Mine = false, When = now.AddDays(-3) },
                new Ficheiro { Name = "copia-2026-12-22.rocka", Type = "application/octet-stream", Size = 1840000, When = now.AddMinutes(-20) },
                new Ficheiro { Name = "WP_20261221_16_42_10.jpg", Type = "image/jpeg", Size = 5230000, When = now.AddHours(-19) },
                new Ficheiro { Name = "praia.mp4", Type = "video/mp4", Size = 48700000, When = now.AddDays(-2) },
                new Ficheiro { Name = "bilhetes.pdf", Type = "application/pdf", Size = 312000, When = now.AddDays(-6) }
            };
        }
#endif
    }
}

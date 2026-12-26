using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace Notas
{
    /// <summary>One row of the lists, already worded and coloured (x:Bind, no converters).</summary>
    public sealed class Linha
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string Meta { get; set; }
        public Brush TextBrush { get; set; }
        public Brush MetaBrush { get; set; }
        public Brush TickBrush { get; set; }
        public Brush TickFill { get; set; }
        public Visibility TickVisibility { get; set; }
        public Visibility DoneVisibility { get; set; }
        public Visibility MetaVisibility { get { return string.IsNullOrEmpty(Meta) ? Visibility.Collapsed : Visibility.Visible; } }
        public Thickness TextMargin { get; set; }
        public ImageSource Photo { get; set; }
        public Stretch PhotoStretch { get; set; }   // a drawing of the lock is shown whole, a photo fills its place
        public Visibility PhotoVisibility { get { return Photo == null ? Visibility.Collapsed : Visibility.Visible; } }
    }

    /// <summary>
    /// Notes and reminders, as Windows Phone would have made them: two lists side by side (lembretes, notas), and the box to write at
    /// the bottom, as in Messages. A sentence with a time in it becomes a reminder by itself; the clock sets or changes one by hand.
    /// A touch on a row opens it in the box to change it; holding it gives done, later and delete.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private List<Nota> _all = new List<Nota>();
        private string _editing;            // the id of the note in the box, when changing one
        private DateTime? _manualWhen;      // set with the clock
        private int _manualRepeat;
        private bool _whenCleared;          // the time was taken off by hand: the sentence is not read for one again
        private Quando _read;               // what the sentence in the box says about time
        private Nota _undoNote;             // the last note deleted (or done), for "desfazer"
        private string _undoKind;
        private Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation _share;
        private DispatcherTimer _barTimer;

        private readonly Brush _brand, _ink, _muted, _clear;

        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        // the card of the action center: put there, or taken away
        private async void Card_Click(object sender, RoutedEventArgs e)
        {
            CardButton.IsEnabled = false; Cartao.On = !Cartao.Up; bool ok = false;
            string why = null; try { ok = await Cartao.SetAsync(); } catch (Exception x) { why = x.GetType().Name + " 0x" + x.HResult.ToString("X8"); }
            Say(why != null ? Lingua.T("Não deu: ", "It did not work: ") + why : !ok ? Lingua.T("Liga as Notas nas apps em segundo plano.", "Turn on Notas in the background apps.")
                : Cartao.On && Cartao.Muted ? Lingua.T("As notificações das Notas estão desligadas nas Definições.", "Notifications for Notas are off in Settings.")
                : Cartao.On ? Lingua.T("As notas ficam no centro de ações: escreve a partir de lá.", "Notes stay in the action center: write from there.") : Lingua.T("As notas saíram do centro de ações.", "Notes are gone from the action center."), null, null);
            ShowCard(); CardButton.IsEnabled = true;
        }
        private async void CardAsync()
        {
            await Task.Delay(800);
            try { await Cartao.SetAsync(); } catch (Exception x) { Rocka.Falhas.Write("cartao", null, "start: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }   // an update of the app takes its tasks away
            ShowCard();
        }
        private void ShowCard()
        {
            CardButton.Content = Cartao.Up ? "\uE77A" : "\uE718"; if (Cartao.Up) CardButton.Foreground = _brand; else CardButton.ClearValue(Control.ForegroundProperty);
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(CardButton, Lingua.T("notas no centro de ações", "notes in the action center"));
        }

        public MainPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            _brand = (Brush)Application.Current.Resources["Brand"];
            _ink = (Brush)Application.Current.Resources["RkInk"];
            _muted = (Brush)Application.Current.Resources["RkMuted"];
            _clear = new SolidColorBrush(Colors.Transparent);

            RemindersTab.Header = Lingua.T("lembretes", "reminders");
            NotesTab.Header = Lingua.T("notas", "notes");
            RemindersEmpty.Text = Lingua.T("Sem lembretes. Escreve em baixo, por exemplo: “ligar ao Pedro amanhã às 9”.", "No reminders. Write below, for example: “call Peter tomorrow at 9”.");
            NotesEmpty.Text = Lingua.T("Sem notas. O que escreveres em baixo fica aqui.", "No notes. What you write below stays here.");
            Box.PlaceholderText = Lingua.T("nota ou lembrete", "note or reminder");
            Find.PlaceholderText = Lingua.T("procurar nas notas", "search notes");
            MicButton.Foreground = _muted; ShowCard();
            BarUndo.Content = Lingua.T("desfazer", "undo");
            WhenOff.Content = Lingua.T("sem hora", "no time");
            WhenSet.Content = Lingua.T("pôr", "set");
            RepeatPick.Items.Add(Lingua.T("só uma vez", "once"));
            RepeatPick.Items.Add(Lingua.T("todos os dias", "every day"));
            RepeatPick.Items.Add(Lingua.T("todas as semanas", "every week"));
            RepeatPick.SelectedIndex = 0;

            _barTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _barTimer.Tick += async (s, e) =>
            {
                _barTimer.Stop(); Bar.Visibility = Visibility.Collapsed;
                Nota gone = _undoKind == "apagar" ? _undoNote : null;
                _undoNote = null;
                if (gone == null) return;
                await DropPhotoAsync(gone.Photo);
                try
                {
                    string tid = "n" + gone.Id.Replace("-", string.Empty);
                    if (tid.Length > 60) tid = tid.Substring(0, 60);
                    if (Windows.UI.StartScreen.SecondaryTile.Exists(tid)) await new Windows.UI.StartScreen.SecondaryTile(tid).RequestDeleteAsync();
                }
                catch (Exception) { }
            };

            Store.Changed += async (s, e) =>
            {
                // also from the app service (the Cortana saved one) or from the other window (a share): this page's own thread draws it
                try { await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () => { try { await ReloadAsync(); } catch (Exception) { } }); }
                catch (Exception) { }
            };
            // the minute turns: "atrasado" and "hoje" must be true when the app comes back
            Window.Current.VisibilityChanged += async (s, e) =>
            {
                if (!e.Visible) return;
                try { await Escritas.RecolherAsync(); await ReloadAsync(); } catch (Exception x) { Rocka.Falhas.Write("voltar", x, null); }
                try { await Cartao.AgainAsync(); await Cartao.EnsureAsync(); } catch (Exception) { }
            };
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            // notes that could not be read must not lose what the app was opened for (a share, the "feito" of a toast)
            Exception unread = null;
            try { await ReloadAsync(); } catch (Exception ex) { unread = ex; }
            CardAsync();   // whatever the notes do
            Do(e.Parameter as Pedido);
            if (unread != null) { Rocka.Falhas.Tell(Lingua.T("Não consegui ler as notas. ", "The notes could not be read. ") + Rocka.Falhas.Say(unread), unread); return; }
            // the reminders scheduled again and the summary renewed, after the first screen is drawn
            await Task.Delay(800);
            await Escritas.RecolherAsync();   // what was written on the lock screen
            await Store.RefreshAsync();
            try { await Cartao.AgainAsync(); } catch (Exception) { }   // written on the card and not kept then
        }

        /// <summary>What the app was opened for: write something, show a note, or mark one done (the toast's button).</summary>
        public async void Do(Pedido p)
        {
            if (p == null) return;
            Unsee();
            if (p.Share != null) _share = p.Share;
            if (string.IsNullOrEmpty(p.DoneId) && !await KeepWordsAsync()) return;
            if (!string.IsNullOrEmpty(p.DoneId))
            {
                Nota n = _all.FirstOrDefault(x => x.Id == p.DoneId);
                await Store.DoneAsync(p.DoneId, true);
                if (n != null) Say(Lingua.T("Feito: ", "Done: ") + Short(n.Text), null, null);
                return;
            }
            if (!string.IsNullOrEmpty(p.ShowId))
            {
                Nota n = _all.FirstOrDefault(x => x.Id == p.ShowId);
                if (n != null) { Tabs.SelectedIndex = n.IsReminder && !n.Done ? 0 : 1; Edit(n, false); }
                return;
            }
            if (p.Text != null || p.When > 0)
            {
                Clear();
                Box.Text = p.Text ?? string.Empty; _put = Box.Text;
                if (p.When > 0)
                {
                    _manualWhen = DateTimeOffset.FromUnixTimeSeconds(p.When).LocalDateTime;
                    _manualRepeat = p.Repeat;
                    Tabs.SelectedIndex = 0;
                }
                ShowChip();
                Box.Focus(FocusState.Programmatic);
                Box.SelectionStart = Box.Text.Length;
            }
        }

        private string _put;   // the words the box was opened with (a note, or what another app sent): not written by the person here

        // another app asks for the box while something is written in it: the words are kept first, as a note of their own. False: they could not be, and stay in the box
        private async Task<bool> KeepWordsAsync()
        {
            string words = Store.Lines(Box.Text).Trim(); if (words.Length == 0 || words == Store.Lines(_put).Trim()) return true;
            DateTime? at = _manualWhen ?? (_read != null ? _read.When : null);
            try { await Store.PutAsync(null, words, at.HasValue && at.Value > DateTime.Now ? Nota.Unix(at.Value) : 0, at.HasValue && at.Value > DateTime.Now && _manualWhen != null ? _manualRepeat : at.HasValue && at.Value > DateTime.Now ? _read.Repeat : Quando.Never); }
            catch (Exception ex) { Say(Lingua.T("Não guardei: ", "Not saved: ") + Rocka.Falhas.Say(ex), null, null); return false; }
            Say(Lingua.T("Guardei numa nota o que estavas a escrever.", "What you were writing is kept as a note."), null, null); return true;
        }

        /// <summary>The back key: out of a change first, then out of the app.</summary>
        public bool Back()
        {
            if (Viewer.Visibility == Visibility.Visible) { Unsee(); return true; }
            if (_editing != null || Box.Text.Length > 0) { Clear(); return true; }
            return false;
        }

        // ---- the lists ----

        private async Task ReloadAsync()
        {
            _all = await Store.AllAsync();
            DateTime now = DateTime.Now;
            List<Linha> reminders = Store.Upcoming(_all).Select(n => Row(n, now, true)).ToList();
            string find = (Find.Text ?? string.Empty).Trim();
            List<Linha> notes = _all.Where(n => find.Length == 0 || (n.Text ?? string.Empty).IndexOf(find, StringComparison.CurrentCultureIgnoreCase) >= 0).OrderBy(n => n.Done).ThenByDescending(n => n.Updated).Select(n => Row(n, now, false)).ToList();
            RemindersList.ItemsSource = reminders;
            NotesList.ItemsSource = notes;
            RemindersEmpty.Visibility = reminders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            NotesEmpty.Text = find.Length > 0 ? Lingua.T("Nenhuma nota tem “", "No note has “") + find + "”." : Lingua.T("Sem notas. O que escreveres em baixo fica aqui.", "No notes. What you write below stays here.");
            NotesEmpty.Visibility = notes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void Find_TextChanged(object sender, TextChangedEventArgs e) { await ReloadAsync(); }

        // ---- lists to tick: lines that begin with "[ ]" or "[x]" ----

        private static bool IsList(string text)
        {
            return Store.Lines(text).Split('\n').Any(l => l.TrimStart().StartsWith("[ ]", StringComparison.Ordinal) || l.TrimStart().StartsWith("[x]", StringComparison.OrdinalIgnoreCase));
        }

        private static string Shown(string text)
        {
            if (!IsList(text)) return text;
            return string.Join("\n", Store.Lines(text).Split('\n').Select(l =>
            {
                string t = l.TrimStart();
                if (t.StartsWith("[ ]", StringComparison.Ordinal)) return "\u2610 " + t.Substring(3).TrimStart();
                if (t.StartsWith("[x]", StringComparison.OrdinalIgnoreCase)) return "\u2611 " + t.Substring(3).TrimStart();
                return l;
            }));
        }

        private static string MakeList(string text)
        {
            return string.Join("\n", Store.Lines(text).Split('\n').Where(l => l.Trim().Length > 0).Select(l => "[ ] " + l.Trim()));
        }

        // a list opens as boxes to tick; each tick is kept at once
        private async Task ShowListAsync(Nota n)
        {
            string[] lines = Store.Lines(n.Text).Split('\n');
            Task last = Task.FromResult(0);
            Func<Task> keep = async () => { try { await Store.SetTextAsync(n.Id, string.Join("\n", lines)); } catch (Exception) { } };
            StackPanel p = new StackPanel();
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].TrimStart();
                bool item = t.StartsWith("[ ]", StringComparison.Ordinal) || t.StartsWith("[x]", StringComparison.OrdinalIgnoreCase);
                if (!item) { if (t.Trim().Length > 0) p.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, FontSize = 16, Margin = new Thickness(0, 4, 0, 4) }); continue; }
                int at = i;
                CheckBox c = new CheckBox { Content = t.Substring(3).TrimStart(), IsChecked = !t.StartsWith("[ ]", StringComparison.Ordinal), FontSize = 16 };
                c.Checked += async (s, e) => { lines[at] = "[x] " + lines[at].TrimStart().Substring(3).TrimStart(); Task prev = last; last = Chain(prev, keep); await last; };
                c.Unchecked += async (s, e) => { lines[at] = "[ ] " + lines[at].TrimStart().Substring(3).TrimStart(); Task prev = last; last = Chain(prev, keep); await last; };
                p.Children.Add(c);
            }
            ContentDialog d = new ContentDialog
            {
                Content = new ScrollViewer { Content = p, MaxHeight = 420 },
                PrimaryButtonText = Lingua.T("fechar", "close"),
                SecondaryButtonText = Lingua.T("editar", "edit")
            };
            if (await d.ShowAsync() == ContentDialogResult.Secondary)
            {
                await last;
                Nota now = _all.FirstOrDefault(x => x.Id == n.Id);
                if (now != null) { now.Text = string.Join("\n", lines); Edit(now, true); }
            }
        }

        private static async Task Chain(Task prev, Func<Task> next) { await prev; await next(); }

        // ---- photos ----

        private static ImageSource Thumb(string photo)
        {
            if (string.IsNullOrEmpty(photo)) return null;
            return new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appdata:///local/fotos/" + photo)) { DecodePixelHeight = 192 };
        }

        private async Task AddPhotoAsync(Nota n, bool camera)
        {
            Windows.Storage.StorageFile file;
            try
            {
                if (camera)
                {
                    Windows.Media.Capture.CameraCaptureUI ui = new Windows.Media.Capture.CameraCaptureUI();
                    ui.PhotoSettings.Format = Windows.Media.Capture.CameraCaptureUIPhotoFormat.Jpeg;
                    ui.PhotoSettings.MaxResolution = Windows.Media.Capture.CameraCaptureUIMaxPhotoResolution.Large3M;
                    file = await ui.CaptureFileAsync(Windows.Media.Capture.CameraCaptureUIMode.Photo);
                }
                else
                {
                    Windows.Storage.Pickers.FileOpenPicker pick = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary, ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail };
                    pick.FileTypeFilter.Add(".jpg"); pick.FileTypeFilter.Add(".jpeg"); pick.FileTypeFilter.Add(".png");
                    file = await pick.PickSingleFileAsync();
                }
                if (file == null) return;
                Windows.Storage.StorageFolder dir = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFolderAsync("fotos", Windows.Storage.CreationCollisionOption.OpenIfExists);
                string name = Guid.NewGuid().ToString("N").Substring(0, 12) + file.FileType.ToLowerInvariant();
                await file.CopyAsync(dir, name, Windows.Storage.NameCollisionOption.ReplaceExisting);
                string old = n.Photo;
                await Store.SetPhotoAsync(n.Id, name);
                await DropPhotoAsync(old);
                Say(Lingua.T("Foto junta à nota.", "Photo added to the note."), null, null);
            }
            catch (Exception ex) { Say(Lingua.T("A foto não ficou: ", "The photo was not added: ") + Rocka.Falhas.Say(ex), null, null); }
        }

        private static async Task DropPhotoAsync(string photo)
        {
            if (string.IsNullOrEmpty(photo)) return;
            try { Windows.Storage.StorageFile f = await Windows.Storage.ApplicationData.Current.LocalFolder.GetFileAsync("fotos\\" + photo); await f.DeleteAsync(); }
            catch (Exception) { }
        }

        // the picture of a note, inside the app: another one may refuse to open it
        private Nota _seen;
        private void See(Nota n)
        {
            _seen = n; ViewerText.Text = n.Text; Viewer.Visibility = Visibility.Visible; Viewer.UpdateLayout(); ViewerScroll.ChangeView(0, 0, 1, true);
            ViewerImage.Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appdata:///local/fotos/" + n.Photo));
            ViewerClose.Content = Lingua.T("fechar", "close"); ViewerEdit.Content = Lingua.T("mudar o texto", "change the text"); ViewerClose.Focus(FocusState.Programmatic);
        }
        private void Unsee() { Viewer.Visibility = Visibility.Collapsed; ViewerImage.Source = null; _seen = null; }
        private void Viewer_SizeChanged(object sender, SizeChangedEventArgs e) { ViewerImage.Width = e.NewSize.Width; ViewerImage.Height = e.NewSize.Height; }
        private void Viewer_Failed(object sender, ExceptionRoutedEventArgs e) { ViewerText.Text = Lingua.T("Não consegui abrir a foto.", "The photo could not be opened."); }
        private void ViewerClose_Click(object sender, RoutedEventArgs e) { Unsee(); }
        private void ViewerEdit_Click(object sender, RoutedEventArgs e) { Nota n = _seen; Unsee(); if (n != null) Edit(n, true); }

        // ---- a tile on Start for one note ----

        private async Task PinAsync(Nota n)
        {
            try
            {
                string id = "n" + n.Id.Replace("-", string.Empty);
                if (id.Length > 60) id = id.Substring(0, 60);
                string name = Short(Shown(n.Text));
                Windows.UI.StartScreen.SecondaryTile t = new Windows.UI.StartScreen.SecondaryTile(id, name.Length > 0 ? name : "Nota", "nota=" + n.Id,
                    new Uri("ms-appx:///Assets/Square150x150Logo.png"), Windows.UI.StartScreen.TileSize.Default);
                t.VisualElements.ShowNameOnSquare150x150Logo = true;
                t.VisualElements.Square71x71Logo = new Uri("ms-appx:///Assets/Square71x71Logo.png");
                t.VisualElements.Wide310x150Logo = new Uri("ms-appx:///Assets/Wide310x150Logo.png");
                t.VisualElements.ShowNameOnWide310x150Logo = true;
                await t.RequestCreateAsync();
            }
            catch (Exception ex) { Say(Lingua.T("Não fixei: ", "Not pinned: ") + Rocka.Falhas.Say(ex), null, null); }
        }

        // ---- a reminder also in the calendar: the system's screen, the owner picks the account and confirms ----

        private async Task ToCalendarAsync(Nota n, FrameworkElement near)
        {
            try
            {
                Windows.ApplicationModel.Appointments.Appointment a = new Windows.ApplicationModel.Appointments.Appointment
                {
                    Subject = Short(Shown(n.Text)),
                    Details = n.Text,
                    StartTime = new DateTimeOffset(n.WhenLocal),
                    Duration = TimeSpan.FromMinutes(30),
                    Reminder = TimeSpan.Zero
                };
                Windows.Foundation.Rect r = near == null ? new Windows.Foundation.Rect(0, 0, 0, 0) : near.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, near.ActualWidth, near.ActualHeight));
                string id = await Windows.ApplicationModel.Appointments.AppointmentManager.ShowAddAppointmentAsync(a, r);
                if (!string.IsNullOrEmpty(id)) Say(Lingua.T("Está na agenda.", "It is in the calendar."), null, null);
            }
            catch (Exception ex) { Say(Lingua.T("Não foi para a agenda: ", "Not added to the calendar: ") + Rocka.Falhas.Say(ex), null, null); }
        }

        // ---- dictation: the phone's own speech recognition, if it still works; what is heard goes into the box ----

        private bool _listening;
        private async void Mic_Click(object sender, RoutedEventArgs e)
        {
            if (_listening) return;
            _listening = true;
            MicButton.Foreground = _brand;
            try
            {
                Windows.Media.SpeechRecognition.SpeechRecognizer sr;
                try { sr = new Windows.Media.SpeechRecognition.SpeechRecognizer(new Windows.Globalization.Language(Lingua.Pt ? "pt-PT" : Windows.System.UserProfile.GlobalizationPreferences.Languages[0])); }
                catch (Exception) { sr = new Windows.Media.SpeechRecognition.SpeechRecognizer(); }
                using (sr)
                {
                    sr.Constraints.Add(new Windows.Media.SpeechRecognition.SpeechRecognitionTopicConstraint(Windows.Media.SpeechRecognition.SpeechRecognitionScenario.Dictation, "nota"));
                    Windows.Media.SpeechRecognition.SpeechRecognitionCompilationResult c = await sr.CompileConstraintsAsync();
                    if (c.Status != Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success) { Say(Lingua.T("O ditado não está disponível neste telemóvel.", "Dictation is not available on this phone."), null, null); return; }
                    sr.UIOptions.AudiblePrompt = Lingua.T("Diz a nota", "Say the note");
                    Windows.Media.SpeechRecognition.SpeechRecognitionResult r = await sr.RecognizeWithUIAsync();
                    if (r.Status == Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success && !string.IsNullOrWhiteSpace(r.Text))
                    {
                        Box.Text = (Box.Text.Length > 0 ? Box.Text.TrimEnd() + " " : string.Empty) + r.Text;
                        Box.SelectionStart = Box.Text.Length;
                    }
                    else if (r.Status != Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.UserCanceled)
                        Say(Lingua.T("Não percebi. O ditado precisa de rede e da voz portuguesa instalada.", "I did not get that. Dictation needs a connection and the speech language installed."), null, null);
                }
            }
            catch (Exception)
            {
                Say(Lingua.T("O ditado não funciona: vê Definições > Privacidade > Voz e o microfone.", "Dictation does not work: check Settings > Privacy > Speech and the microphone."), null, null);
            }
            finally { _listening = false; MicButton.Foreground = _muted; }
        }

        private Linha Row(Nota n, DateTime now, bool reminderList)
        {
            bool late = n.IsReminder && !n.Done && n.WhenLocal <= now;
            string meta;
            if (n.IsReminder && !n.Done)
            {
                meta = Quando.Say(n.WhenLocal, now, Lingua.Pt) + Repeats(n.Repeat);
                if (late) meta = Lingua.T("atrasado · ", "overdue · ") + meta;
            }
            else if (n.Done) meta = Lingua.T("feito · ", "done · ") + Ago(n.Updated, now);
            else meta = reminderList ? string.Empty : Ago(n.Updated, now);
            bool tick = n.IsReminder || n.Done;
            return new Linha
            {
                Id = n.Id,
                Text = Shown(n.Text),
                Meta = meta,
                Photo = Thumb(n.Photo),
                PhotoStretch = n.Photo != null && n.Photo.StartsWith("escrita-", StringComparison.Ordinal) ? Stretch.Uniform : Stretch.UniformToFill,
                TextBrush = n.Done ? _muted : _ink,
                MetaBrush = late ? _brand : _muted,
                TickBrush = n.Done ? _muted : late ? _brand : _muted,
                TickFill = n.Done ? _muted : _clear,
                TickVisibility = tick ? Visibility.Visible : Visibility.Collapsed,
                DoneVisibility = n.Done ? Visibility.Visible : Visibility.Collapsed,
                TextMargin = tick ? new Thickness(0) : new Thickness(-38, 0, 0, 0),
            };
        }

        private static string Repeats(int r)
        {
            return r == Quando.Daily ? Lingua.T(" · todos os dias", " · every day") : r == Quando.Weekly ? Lingua.T(" · todas as semanas", " · every week") : string.Empty;
        }

        // "agora", "12 min", "3 h", "ontem", "27 nov" (docs/design.md 10)
        private static string Ago(long unix, DateTime now)
        {
            DateTime t = DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
            TimeSpan d = now - t;
            if (d.TotalMinutes < 1) return Lingua.T("agora", "now");
            if (d.TotalHours < 1) return (int)d.TotalMinutes + " min";
            if (t.Date == now.Date) return (int)d.TotalHours + " h";
            if (t.Date == now.Date.AddDays(-1)) return Lingua.T("ontem", "yesterday");
            return t.ToString(t.Year == now.Year ? "d MMM" : "d MMM yyyy", Lingua.Culture).Replace(".", string.Empty).ToLowerInvariant();
        }

        private void Row_Click(object sender, ItemClickEventArgs e)
        {
            Linha l = e.ClickedItem as Linha;
            Nota n = l == null ? null : _all.FirstOrDefault(x => x.Id == l.Id);
            if (n == null) return;
            if (IsList(n.Text)) { var show = ShowListAsync(n); return; }
            if (!string.IsNullOrEmpty(n.Photo)) { See(n); return; }
            Edit(n, true);
        }

        private async void Tick_Click(object sender, RoutedEventArgs e)
        {
            string id = (sender as FrameworkElement)?.Tag as string;
            Nota n = _all.FirstOrDefault(x => x.Id == id);
            if (n == null) return;
            bool done = !n.Done;
            _undoNote = Copy(n);
            _undoKind = "feito";
            await Store.DoneAsync(id, done);
            if (done) Say(n.Repeat != Quando.Never && n.IsReminder ? Lingua.T("Feito. Volta ", "Done. Again ") + Quando.Say(Quando.Next(n.WhenLocal, n.Repeat, DateTime.Now.AddMinutes(1)), DateTime.Now, Lingua.Pt) : Lingua.T("Feito: ", "Done: ") + Short(n.Text), Lingua.T("desfazer", "undo"), "feito");
        }

        // holding a row (or the right button): done, later, tomorrow morning, delete
        private void Row_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) Menu(sender as FrameworkElement, e.GetPosition(sender as UIElement));
            e.Handled = true;
        }

        private void Row_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            Menu(sender as FrameworkElement, e.GetPosition(sender as UIElement));
            e.Handled = true;
        }

        private void Menu(FrameworkElement row, Windows.Foundation.Point at)
        {
            Linha l = row?.DataContext as Linha;
            Nota n = l == null ? null : _all.FirstOrDefault(x => x.Id == l.Id);
            if (n == null) return;
            MenuFlyout m = new MenuFlyout();
            Add(m, n.Done ? Lingua.T("voltar a pôr por fazer", "mark not done") : Lingua.T("feito", "done"), async () => { _undoNote = Copy(n); _undoKind = "feito"; await Store.DoneAsync(n.Id, !n.Done); });
            Add(m, Lingua.T("lembrar daqui a 1 hora", "remind me in 1 hour"), async () => await LaterAsync(n, Round(DateTime.Now.AddHours(1))));
            Add(m, Lingua.T("lembrar amanhã às 9", "remind me tomorrow at 9"), async () => await LaterAsync(n, DateTime.Today.AddDays(1).AddHours(9)));
            if (!IsList(n.Text)) Add(m, Lingua.T("fazer lista para riscar", "make a checklist"), async () => await Store.SetTextAsync(n.Id, MakeList(n.Text)));
            Add(m, Lingua.T("juntar foto da galeria", "add a photo from the gallery"), async () => await AddPhotoAsync(n, false));
            Add(m, Lingua.T("tirar foto", "take a photo"), async () => await AddPhotoAsync(n, true));
            if (!string.IsNullOrEmpty(n.Photo))
            {
                Add(m, Lingua.T("ver a foto", "open the photo"), () => { See(n); return Task.CompletedTask; });
                Add(m, Lingua.T("tirar a foto da nota", "remove the photo"), async () => { string old = n.Photo; await Store.SetPhotoAsync(n.Id, string.Empty); await DropPhotoAsync(old); });
            }
            Add(m, Lingua.T("fixar no ecrã Iniciar", "pin to Start"), async () => await PinAsync(n));
            if (n.IsReminder && !n.Done) Add(m, Lingua.T("pôr também na agenda", "add to the calendar too"), async () => await ToCalendarAsync(n, row));
            Add(m, Lingua.T("copiar", "copy"), () =>
            {
                Windows.ApplicationModel.DataTransfer.DataPackage d = new Windows.ApplicationModel.DataTransfer.DataPackage();
                d.SetText(n.Text);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(d);
                return Task.FromResult(0);
            });
            Add(m, Lingua.T("apagar", "delete"), async () =>
            {
                _undoNote = await Store.RemoveAsync(n.Id);
                _undoKind = "apagar";
                Say(Lingua.T("Apagada: ", "Deleted: ") + Short(n.Text), Lingua.T("desfazer", "undo"), "apagar");
            });
            m.ShowAt(row, at);
        }

        private static void Add(MenuFlyout m, string text, Func<Task> act)
        {
            MenuFlyoutItem i = new MenuFlyoutItem { Text = text };
            i.Click += async (s, e) => await act();
            m.Items.Add(i);
        }

        private async Task LaterAsync(Nota n, DateTime at)
        {
            _undoNote = Copy(n);
            _undoKind = "mudar";
            await Store.MoveAsync(n.Id, at);
            Say(Lingua.T("Lembro-te ", "I'll remind you ") + Quando.Say(at, DateTime.Now, Lingua.Pt), Lingua.T("desfazer", "undo"), "mudar");
        }

        // ---- the box ----

        private void Box_TextChanged(object sender, TextChangedEventArgs e)
        {
            string t = Box.Text ?? string.Empty;
            SaveButton.IsEnabled = t.Trim().Length > 0;
            if (t.Length == 0) _whenCleared = false;
            _read = _manualWhen == null && !_whenCleared && t.Trim().Length > 0 ? Quando.Parse(t, DateTime.Now) : null;
            if (_read != null && _read.When == null) _read = null;
            ShowChip();
        }

        // Enter alone saves (Shift+Enter is a new line), as in Messages with a keyboard
        private void Box_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            bool shift = Windows.UI.Core.CoreWindow.GetForCurrentThread().GetKeyState(Windows.System.VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
            if (shift || Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily == "Windows.Mobile") return;   // on the phone, Enter is a new line
            e.Handled = true;
            Save_Click(sender, null);
        }

        private void ShowChip()
        {
            DateTime now = DateTime.Now;
            string text = null;
            if (_manualWhen != null) text = Quando.Say(_manualWhen.Value, now, Lingua.Pt) + Repeats(_manualRepeat);
            else if (_read != null) text = Quando.Say(_read.When.Value, now, Lingua.Pt) + Repeats(_read.Repeat) + (_read.Text.Length > 0 ? " · " + _read.Text : string.Empty);
            if (_editing != null && text == null) text = Lingua.T("a mudar a nota", "editing the note");
            else if (_editing != null) text = Lingua.T("a mudar · ", "editing · ") + text;
            ChipText.Text = text ?? string.Empty;
            ChipGlyph.Text = _manualWhen != null || _read != null ? "" : "";
            Chip.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            ClockButton.Foreground = _manualWhen != null || _read != null ? _brand : _muted;
        }

        private void ChipClear_Click(object sender, RoutedEventArgs e)
        {
            if (_manualWhen != null || _read != null) { _manualWhen = null; _read = null; _whenCleared = true; ShowChip(); return; }
            Clear();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            string raw = (Box.Text ?? string.Empty).Trim();
            if (raw.Length == 0) return;
            string text = raw;
            long when = 0;
            int repeat = Quando.Never;
            if (_manualWhen != null) { when = Nota.Unix(_manualWhen.Value); repeat = _manualRepeat; }
            else if (_read != null && _read.When != null)
            {
                when = Nota.Unix(_read.When.Value);
                repeat = _read.Repeat;
                if (_read.Text.Length > 0) text = _read.Text;   // the words of time were for the reminder, not for the note
            }
            SaveButton.IsEnabled = false;
            Nota kept;
            try { kept = await Store.PutAsync(_editing, text, when, repeat); }
            catch (Exception ex)
            {
                // the words stay in the box, to try again
                SaveButton.IsEnabled = true;
                Say(Lingua.T("Não guardei: ", "Not saved: ") + Rocka.Falhas.Say(ex), null, null);
                return;
            }
            bool wasNew = _editing == null;
            Clear();
            Tabs.SelectedIndex = kept.IsReminder ? 0 : 1;
            if (kept.IsReminder) Say(Lingua.T("Lembro-te ", "I'll remind you ") + Quando.Say(kept.WhenLocal, DateTime.Now, Lingua.Pt) + Repeats(kept.Repeat), null, null);
            else if (!wasNew) Say(Lingua.T("Nota mudada.", "Note changed."), null, null);
            if (_share != null)
            {
                // saved from another app's "partilhar": back to it
                try { _share.ReportCompleted(); } catch (Exception) { }
                _share = null;
            }
        }

        private void Edit(Nota n, bool focus)
        {
            Clear();
            _editing = n.Id;
            Box.Text = n.Text; _put = n.Text;
            if (n.IsReminder && !n.Done) { _manualWhen = n.WhenLocal; _manualRepeat = n.Repeat; }
            else _whenCleared = true;   // a plain note stays plain unless a time is set by hand
            _read = null;
            ShowChip();
            if (!focus) return;   // opened from a toast: shown, without the keyboard over it
            Box.Focus(FocusState.Programmatic);
            Box.SelectionStart = Box.Text.Length;
        }

        private void Clear()
        {
            _editing = null; _put = null;
            _manualWhen = null;
            _manualRepeat = Quando.Never;
            _read = null;
            _whenCleared = false;
            Box.Text = string.Empty;
            ShowChip();
        }

        // ---- the clock: three quick times, or a day, an hour and how often ----

        private void Clock_Click(object sender, RoutedEventArgs e)
        {
            DateTime now = DateTime.Now;
            DateTime start = _manualWhen ?? (_read != null ? _read.When.Value : Round(now.AddHours(1)));
            WhenHead.Text = Lingua.T("lembrar-me", "remind me");
            QuickHour.Content = Lingua.T("daqui a 1 hora", "in 1 hour") + "  ·  " + Round(now.AddHours(1)).ToString("HH:mm");
            DateTime evening = now.Hour < 17 ? now.Date.AddHours(18) : now.Date.AddDays(1).AddHours(18);
            QuickEvening.Content = (evening.Date == now.Date ? Lingua.T("hoje às 18:00", "today at 18:00") : Lingua.T("amanhã às 18:00", "tomorrow at 18:00"));
            QuickMorning.Content = Lingua.T("amanhã às 9:00", "tomorrow at 9:00");
            DayPick.Date = new DateTimeOffset(start.Date);
            TimePick.Time = start.TimeOfDay;
            RepeatPick.SelectedIndex = _manualWhen != null ? _manualRepeat : _read != null ? _read.Repeat : 0;
            WhenOff.Visibility = _manualWhen != null || _read != null ? Visibility.Visible : Visibility.Collapsed;
            FlyoutBase.ShowAttachedFlyout(ClockButton);
        }

        private void Quick_Click(object sender, RoutedEventArgs e)
        {
            DateTime now = DateTime.Now;
            string tag = (sender as FrameworkElement)?.Tag as string;
            if (tag == "h1") _manualWhen = Round(now.AddHours(1));
            else if (tag == "evening") _manualWhen = now.Hour < 17 ? now.Date.AddHours(18) : now.Date.AddDays(1).AddHours(18);
            else _manualWhen = now.Date.AddDays(1).AddHours(9);
            _manualRepeat = RepeatPick.SelectedIndex < 0 ? 0 : RepeatPick.SelectedIndex;
            AfterClock();
        }

        private void WhenSet_Click(object sender, RoutedEventArgs e)
        {
            DateTime at = DayPick.Date.Date + TimePick.Time;
            if (at <= DateTime.Now && RepeatPick.SelectedIndex <= 0) at = at.AddDays(1);   // a time that has passed today: tomorrow
            _manualWhen = at;
            _manualRepeat = RepeatPick.SelectedIndex < 0 ? 0 : RepeatPick.SelectedIndex;
            AfterClock();
        }

        private void WhenOff_Click(object sender, RoutedEventArgs e)
        {
            _manualWhen = null;
            _read = null;
            _whenCleared = true;
            AfterClock();
        }

        private void AfterClock()
        {
            WhenFlyout.Hide();
            ShowChip();
            if (Box.Text.Trim().Length == 0) Box.Focus(FocusState.Programmatic);
        }

        private static DateTime Round(DateTime t)
        {
            // to the next 5 minutes, no seconds
            DateTime r = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
            return r.AddMinutes((5 - r.Minute % 5) % 5);
        }

        // ---- the line at the bottom ----

        private void Say(string text, string undo, string kind)
        {
            BarText.Text = text;
            BarUndo.Visibility = undo == null ? Visibility.Collapsed : Visibility.Visible;
            if (undo == null) _undoNote = null;
            Bar.Visibility = Visibility.Visible;
            _barTimer.Stop();
            _barTimer.Start();
        }

        private async void Undo_Click(object sender, RoutedEventArgs e)
        {
            Nota n = _undoNote;
            _undoNote = null;
            Bar.Visibility = Visibility.Collapsed;
            if (n == null) return;
            string kind = _undoKind;
            try
            {
                if (kind == "apagar") await Store.RestoreAsync(n);
                else
                {
                    // done or moved: the note as it was
                    await Store.PutAsync(n.Id, n.Text, n.When, n.Repeat);
                    if (n.Done) await Store.DoneAsync(n.Id, true);
                }
            }
            catch (Exception ex)
            {
                // still here to be put back: a deleted note exists nowhere else
                _undoNote = n;
                _undoKind = kind;
                Say(Lingua.T("Não consegui desfazer: ", "Could not undo: ") + Rocka.Falhas.Say(ex), Lingua.T("desfazer", "undo"), kind);
                _barTimer.Stop();   // and it waits for the person, however long
            }
        }

        private static Nota Copy(Nota n)
        {
            return new Nota { Id = n.Id, Text = n.Text, Created = n.Created, Updated = n.Updated, When = n.When, Repeat = n.Repeat, Done = n.Done };
        }

        private static string Short(string s)
        {
            s = (s ?? string.Empty).Replace('\n', ' ');
            return s.Length > 40 ? s.Substring(0, 40) + "…" : s;
        }
    }
}

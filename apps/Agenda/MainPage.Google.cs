using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Appointments;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Agenda
{
    /// <summary>The Google side of the page: which calendars come, bringing them, and the tasks (GoogleCal.cs, Tarefas.cs).</summary>
    public sealed partial class MainPage
    {
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        // ---- the calendars ----

        private bool _syncing, _syncAgain, _filling;
        private string _syncSaid = string.Empty;

        /// <summary>Brings Google's calendars and shows the days again. By itself at most once in ten minutes; the button always.</summary>
        private async Task SyncAsync(bool asked)
        {
            if (_syncing) { _syncAgain |= asked; return; }
            if (!GoogleCal.On || (!asked && DateTimeOffset.UtcNow - GoogleCal.Last < TimeSpan.FromMinutes(10))) return;
            _syncing = true;
            _syncSaid = T("a atualizar da Google…", "updating from Google…");
            SaySync();
            Busy.Visibility = Visibility.Visible;
            try
            {
                string wrong = await GoogleCal.SyncAsync();
                _syncSaid = wrong == null ? T("atualizado às ", "updated at ") + DateTime.Now.ToString("HH:mm") : T("Um calendário não veio: ", "One calendar did not come: ") + wrong;
            }
            catch (Exception ex) { _syncSaid = T("A Google não respondeu: ", "Google did not answer: ") + Rocka.Falhas.Say(ex); }
            finally { _syncing = false; }
            if (_syncAgain) { _syncAgain = false; await SyncAsync(true); return; }   // something was sent meanwhile
            SaySync();
            if (Google.Visibility == Visibility.Visible) await FillCalendarsAsync();
            Reload();
        }

        private void SaySync() { GStatus.Text = _syncSaid; }

        private async void Google_Click(object sender, RoutedEventArgs e) { await OpenGoogleAsync(); }

        public async void ShowGoogle() { if (Editor.Visibility == Visibility.Visible || TaskBox.Visibility == Visibility.Visible) return; await OpenGoogleAsync(); }

        private async Task OpenGoogleAsync()
        {
            Google.Visibility = Visibility.Visible;
            Bar.Visibility = Visibility.Collapsed;
            await FillCalendarsAsync();
        }

        private async Task FillCalendarsAsync()
        {
            try
            {
                List<GCal> all = await GoogleCal.KnownAsync();
#if DEBUG
                bool on = GoogleCal.On || Rocka.Ui.Retratos.On;
#else
                bool on = GoogleCal.On;
#endif
                await Rocka.ContaGoogle.ReadAsync();
                GWho.Text = Rocka.ContaGoogle.Email;
                GWho.Visibility = GWho.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                GText.Text = on ? T("Vêm de um mês atrás até daqui a seis meses, e veem-se também no Calendário do telemóvel. Atualizam quando abres a Agenda.", "They come from a month ago to six months ahead, and show in the phone's Calendar too. They update when you open this app.")
                    : T("Traz os teus calendários Google para o telemóvel. Podes vê-los, criar e mudar eventos aqui.", "Bring your Google calendars to the phone. You can see them, and make and change events here.");
                GStart.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                GNow.Visibility = GStop.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                _filling = true;
                GRows.Children.Clear();
                foreach (GCal c in all)
                {
                    StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
                    p.Children.Add(new Windows.UI.Xaml.Shapes.Rectangle { Width = 14, Height = 14, Fill = new SolidColorBrush(c.Colour), Margin = new Thickness(0, 0, 10, 0) });
                    p.Children.Add(new TextBlock { Text = c.Name + (c.Write ? string.Empty : " · " + T("só ver", "view only")), FontSize = 17, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis });
                    CheckBox b = new CheckBox { Content = p, IsChecked = c.Shown, Tag = c.Id, MinHeight = 44 };
                    b.Click += Calendar_Click;
                    GRows.Children.Add(b);
                }
                _filling = false;
            }
            catch (Exception ex) { _filling = false; GStatus.Text = Rocka.Falhas.Say(ex); }
        }

        private async void Calendar_Click(object sender, RoutedEventArgs e)
        {
            CheckBox b = (CheckBox)sender;
            if (_filling) return;
            try { await GoogleCal.ShowAsync((string)b.Tag, b.IsChecked == true); }
            catch (Exception ex) { GStatus.Text = Rocka.Falhas.Say(ex); return; }
            _syncSaid = T("Toca em atualizar para aplicar.", "Touch refresh to apply.");
            SaySync();
        }

        private async void GStart_Click(object sender, RoutedEventArgs e)
        {
            // Metro in front can close this app: what was asked is kept, and goes on when the answer comes
            ApplicationData.Current.LocalSettings.Values["google-pedido"] = "cal";
            await GoOnAsync();
        }

        /// <summary>Goes on with what the person asked before going to Google's page. Called too when the app was closed meanwhile.</summary>
        public async Task GoOnAsync()
        {
            var kept = ApplicationData.Current.LocalSettings.Values;
            string asked = kept["google-pedido"] as string;
            if (asked == null) return;
            try
            {
                string scope = asked == "cal" ? Rocka.ContaGoogle.Calendar : Rocka.ContaGoogle.Tasks;
                await Rocka.ContaGoogle.ReadAsync();
                if (!Rocka.ContaGoogle.Can(scope) && !await Rocka.EntrarGoogle.AbrirAsync(scope)) { kept.Remove("google-pedido"); return; }   // given up: it does not come back by itself another day
                if (kept["google-pedido"] == null) return;   // the answer already went on with it
                kept.Remove("google-pedido");
                if (asked != "cal") { Tabs.SelectedIndex = 2; await LoadTasksAsync(true); return; }
                if (await GoogleCal.TwiceAsync())
                {
                    ContentDialog d = new ContentDialog
                    {
                        Title = T("Já tens a Google no telemóvel", "Google is on the phone already"),
                        Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = T("Uma das contas do Windows já traz um calendário Google. Se ligares também aqui, os eventos aparecem a dobrar. Para usares este, tira o calendário dessa conta em contas e calendários.", "One of the accounts in Windows already brings a Google calendar. If you connect here too, the events show twice. To use this one, turn off the calendar of that account in accounts and calendars.") },
                        PrimaryButtonText = T("ligar aqui também", "connect here too"),
                        SecondaryButtonText = Rocka.Lang.L("cancelar")
                    };
                    if (await d.ShowAsync() != ContentDialogResult.Primary) return;
                }
                GoogleCal.Connect();
                if (Google.Visibility != Visibility.Visible) await OpenGoogleAsync();
                await SyncAsync(true);
            }
            catch (Exception ex) { GStatus.Text = Rocka.Falhas.Say(ex); }
        }

        private async void GNow_Click(object sender, RoutedEventArgs e) { await SyncAsync(true); }

        private async void GAccount_Click(object sender, RoutedEventArgs e)
        {
            await Rocka.EntrarGoogle.AbrirAsync(null);
            await FillCalendarsAsync();
        }

        private async void GStop_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            ContentDialog d = new ContentDialog { Title = T("Tirar os calendários Google?", "Remove the Google calendars?"), Content = T("Saem só deste telemóvel. Na Google fica tudo.", "They leave only this phone. Everything stays at Google."), PrimaryButtonText = T("tirar", "remove"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            try { await GoogleCal.ForgetAsync(); _syncSaid = string.Empty; SaySync(); }
            catch (Exception ex) { GStatus.Text = Rocka.Falhas.Say(ex); return; }
            await FillCalendarsAsync();
            Reload();
        }

        private void GClose_Click(object sender, RoutedEventArgs e) { Back(); }

        // ---- where a new event goes: this phone, one of Google's that can be written, or the system's own screen ----

        private List<GCal> _places = new List<GCal>();
        private string _newId;   // the name the new event will have at Google, the same however many times "guardar" is touched

        private async Task PlacesAsync()
        {
            _places = new List<GCal>();
            _newId = GoogleCal.NewId();
            while (EdWhere.Items.Count > 2) EdWhere.Items.RemoveAt(1);
            EdWhere.SelectedIndex = 0;
            try { _places = (await GoogleCal.KnownAsync()).Where(c => c.Write && c.Shown).ToList(); } catch (Exception) { return; }
            if (_editing != null || Editor.Visibility != Visibility.Visible) { _places.Clear(); return; }
            for (int i = 0; i < _places.Count; i++) EdWhere.Items.Insert(1 + i, "Google: " + _places[i].Name);
            string last = ApplicationData.Current.LocalSettings.Values["onde"] as string;
            int at = last == "aqui" ? -1 : Math.Max(_places.FindIndex(c => c.Id == last), _places.Count > 0 ? 0 : -1);
            EdWhere.SelectedIndex = at + 1;
        }

        private GCal Place { get { int i = EdWhere.SelectedIndex - 1; return i >= 0 && i < _places.Count ? _places[i] : null; } }

        // ---- the tasks ----

        private List<ListaT> _lists = new List<ListaT>();
        private string _list;
        private bool _tasksBusy, _tasksSeen, _done, _choosing;
        private Tarefa _task;

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            bool tasks = Tabs.SelectedIndex == 2;
            TodayButton.Visibility = tasks ? Visibility.Collapsed : Visibility.Visible;
            DoneButton.Visibility = tasks ? Visibility.Visible : Visibility.Collapsed;
            if (tasks && !_tasksSeen) { var go = LoadTasksAsync(false); }
        }

        private async Task LoadTasksAsync(bool asked)
        {
            if (_tasksBusy) return;
            _tasksBusy = true;
            Busy.Visibility = Visibility.Visible;
            try
            {
#if DEBUG
                if (Rocka.Ui.Retratos.On)
                {
                    DateTime d = DateTime.Today;
                    ShowTasks(new List<ListaT> { new ListaT { Id = "a", Name = "Home" } }, "a", new List<Tarefa> { new Tarefa { Id = "1", Title = "Buy train tickets", Day = d.AddDays(1) }, new Tarefa { Id = "2", Title = "Groceries", Notes = "Market, before noon", Day = d }, new Tarefa { Id = "3", Parent = "2", Title = "Coffee" }, new Tarefa { Id = "4", Title = "Fix the bicycle", Done = true } });
                    _tasksSeen = true; return;
                }
#endif
                await Rocka.ContaGoogle.ReadAsync();
                bool can = Rocka.ContaGoogle.Can(Rocka.ContaGoogle.Tasks);
                TSign.Visibility = can ? Visibility.Collapsed : Visibility.Visible;
                TLists.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
                if (!can) { ShowTasks(new List<ListaT>(), null, new List<Tarefa>()); TStatus.Text = T("As tuas listas do Google Tasks, para ver, marcar e criar.", "Your Google Tasks lists, to see, tick and add to."); TStatus.Visibility = Visibility.Visible; return; }
                string person = Rocka.ContaGoogle.Person;
                if (!_tasksSeen)
                {
                    var kept = await Tarefas.KeptAsync(person);
                    if (kept != null) ShowTasks(kept.Item1, kept.Item2, kept.Item3);
                }
                List<ListaT> lists = await Tarefas.ListsAsync();
                string open = lists.Any(l => l.Id == _list) ? _list : lists.Count > 0 ? lists[0].Id : null;
                List<Tarefa> tasks = open == null ? new List<Tarefa>() : await Tarefas.OfAsync(open, _done);
                ShowTasks(lists, open, tasks);
                _tasksSeen = true;
                if (!_done && open != null) await Tarefas.KeepAsync(person, lists, open, tasks);
            }
            catch (Exception ex)
            {
                TStatus.Text = T("As tarefas não vieram: ", "The tasks did not come: ") + Rocka.Falhas.Say(ex);
                TStatus.Visibility = Visibility.Visible;
            }
            finally { _tasksBusy = false; Busy.Visibility = Visibility.Collapsed; }
        }

        private void ShowTasks(List<ListaT> lists, string open, List<Tarefa> tasks)
        {
            _choosing = true;
            _lists = lists; _list = open;
            TLists.ItemsSource = lists;
            TLists.SelectedItem = lists.FirstOrDefault(l => l.Id == open);
            _choosing = false;
            Tasks.ItemsSource = tasks;
            TStatus.Text = open == null ? string.Empty : T("Nada por fazer. Toca em + para juntar uma tarefa.", "Nothing to do. Touch + to add a task.");
            TStatus.Visibility = tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void TLists_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ListaT l = TLists.SelectedItem as ListaT;
            if (_choosing || l == null || l.Id == _list) return;
            if (_tasksBusy) { _choosing = true; TLists.SelectedItem = _lists.FirstOrDefault(x => x.Id == _list); _choosing = false; return; }
            _list = l.Id;
            Tasks.ItemsSource = null;
            await LoadTasksAsync(true);
        }

        private async void Done_Click(object sender, RoutedEventArgs e)
        {
            if (_tasksBusy) return;
            _done = !_done;
            DoneButton.Label = _done ? T("esconder feitas", "hide done") : T("ver feitas", "show done");
            await LoadTasksAsync(true);
        }

        private async void TSign_Click(object sender, RoutedEventArgs e)
        {
            ApplicationData.Current.LocalSettings.Values["google-pedido"] = "tarefas";
            await GoOnAsync();
        }

        private async void Tick_Click(object sender, RoutedEventArgs e)
        {
            Tarefa t = ((FrameworkElement)sender).DataContext as Tarefa;
            List<Tarefa> rows = Tasks.ItemsSource as List<Tarefa>;
            if (t == null || rows == null || _tasksBusy) return;
            _tasksBusy = true;
            Busy.Visibility = Visibility.Visible;
            string wrong = null;
            try
            {
                await Tarefas.TickAsync(t, !t.Done);
                t.Done = !t.Done;
                Tasks.ItemsSource = rows.ToList();   // it stays there, crossed out, to be taken back by the same touch
            }
            catch (Exception ex) { wrong = Rocka.Falhas.Say(ex); }
            finally { _tasksBusy = false; Busy.Visibility = Visibility.Collapsed; }
            if (wrong != null) await new Windows.UI.Popups.MessageDialog(wrong, T("Não marquei", "Not ticked")).ShowAsync();
        }

        private void Task_Click(object sender, ItemClickEventArgs e) { OpenTask(e.ClickedItem as Tarefa); }

        // null: a new one
        private async void OpenTask(Tarefa t)
        {
            if (t == null && _list == null) { if (TSign.Visibility == Visibility.Visible) TSign_Click(null, null); else await LoadTasksAsync(true); return; }
            _task = t;
            TkHead.Text = t == null ? T("nova tarefa", "new task") : T("tarefa", "task");
            TkTitle.Text = t == null ? string.Empty : t.Title;
            TkNotes.Text = t == null ? string.Empty : t.Notes;
            TkHasDay.IsChecked = t != null && t.Day.HasValue;
            TkDay.Date = new DateTimeOffset(t != null && t.Day.HasValue ? t.Day.Value : DateTime.Today);
            TkDay.Visibility = TkHasDay.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            TkDelete.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
            TkStatus.Text = string.Empty;
            TkSave.IsEnabled = true;
            TaskBox.Visibility = Visibility.Visible;
            Bar.Visibility = Visibility.Collapsed;
            if (t == null) TkTitle.Focus(FocusState.Programmatic);
        }

        private void TkHasDay_Changed(object sender, RoutedEventArgs e) { TkDay.Visibility = TkHasDay.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; }

        private async void TkSave_Click(object sender, RoutedEventArgs e)
        {
            string title = TkTitle.Text.Trim(), notes = TkNotes.Text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (title.Length == 0) { TkStatus.Text = Rocka.Lang.L("Escreve o que é."); return; }
            DateTime? day = TkHasDay.IsChecked == true ? TkDay.Date.Date : (DateTime?)null;
            await TaskAsync(() => _task == null ? Tarefas.AddAsync(_list, title, notes, day) : Tarefas.ChangeAsync(_task, title, notes, day));
        }

        private async void TkDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_task == null) return;
            Tarefa t = _task;
            ContentDialog d = new ContentDialog { Title = T("Apagar esta tarefa?", "Delete this task?"), Content = t.Shown, PrimaryButtonText = Rocka.Lang.L("apagar"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            await TaskAsync(() => Tarefas.RemoveAsync(t));
        }

        private async Task TaskAsync(Func<Task> work)
        {
            if (!TkSave.IsEnabled) return;
            TkSave.IsEnabled = TkDelete.IsEnabled = false;
            Busy.Visibility = Visibility.Visible;
            bool ok = false, again = false;
            string said = null;
            try { await work(); ok = true; }
            catch (Exception ex)
            {
                // changed or gone at Google: what is written here would go over something nobody saw
                if (_task != null && (ex is MudouLa || ex is JaNaoHa)) said = ex.Message;
                else if (ex is NaoSeSabe) { TkStatus.Text = T("A Google não respondeu a tempo. Pode ter ficado: vê a lista antes de repetir.", "Google did not answer in time. It may have been saved: look at the list before trying again."); again = true; }
                else TkStatus.Text = Rocka.Lang.L("Não guardei: ") + Rocka.Falhas.Say(ex);
            }
            finally { TkSave.IsEnabled = TkDelete.IsEnabled = true; Busy.Visibility = Visibility.Collapsed; }
            if (said != null) await new Windows.UI.Popups.MessageDialog(said).ShowAsync();
            if (ok || said != null) Back();
            if (ok || said != null || again) await LoadTasksAsync(true);
        }

        private void TkCancel_Click(object sender, RoutedEventArgs e) { Back(); }
    }
}

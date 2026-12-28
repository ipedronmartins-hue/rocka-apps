using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Appointments;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace Agenda
{
    /// <summary>
    /// The phone's calendar, Metro style: the next two weeks by day, and a month with a dot on the busy days. New events go to the
    /// app's own calendar, or to another account through the system's screen. Opened by a reminder or a tile, it shows today.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private const int Ahead = 14;
        private DateTime _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        private DateTime _picked = DateTime.Today;
        private List<Ev> _monthEvents = new List<Ev>();
        private Ev _shown;
        private string _editing;   // the id of one of the app's events being changed
        private bool _loaded;

        private static readonly TimeSpan?[] Reminders = { null, TimeSpan.Zero, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1), TimeSpan.FromDays(1) };
        private static readonly string[] ReminderNames = { "sem lembrete", "na hora", "10 min antes", "30 min antes", "1 hora antes", "1 dia antes" };
        private static readonly string[] RepeatNames = { "nunca", "todos os dias", "todas as semanas", "todos os meses", "todos os anos" };

        public MainPage()
        {
            this.InitializeComponent();
            DayList.ItemTemplate = List.ItemTemplate;
            foreach (string r in ReminderNames) EdReminder.Items.Add(Rocka.Lang.L(r));
            foreach (string r in RepeatNames) EdRepeat.Items.Add(Rocka.Lang.L(r));
            EdWhere.Items.Add(Rocka.Lang.L("Agenda (só neste telemóvel)"));
            EdWhere.Items.Add(Rocka.Lang.L("outra conta (Google, Outlook...)"));
            // the week starts on Monday
            for (int i = 0; i < 7; i++)
            {
                WeekNames.ColumnDefinitions.Add(new ColumnDefinition());
                Month.ColumnDefinitions.Add(new ColumnDefinition());
                TextBlock t = new TextBlock { Text = Rocka.Lang.Dates.DateTimeFormat.AbbreviatedDayNames[(i + 1) % 7], HorizontalAlignment = HorizontalAlignment.Center, Style = (Style)Application.Current.Resources["Caption"] };
                Grid.SetColumn(t, i);
                WeekNames.Children.Add(t);
            }
            for (int r = 0; r < 6; r++) Month.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) => { if (Back()) a.Handled = true; };
            Window.Current.VisibilityChanged += (s, a) => { if (a.Visible) { Reload(); var go = SyncAsync(false); } };
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Reload();
            var go = SyncAsync(false);
        }

        private bool Back()
        {
            if (Import.Visibility == Visibility.Visible)
            {
                if (_saving) return true;
                _asked++;
                Import.Visibility = Visibility.Collapsed; _brought = null; ImRows.Children.Clear();
                Bar.Visibility = Editor.Visibility == Visibility.Visible || Details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; return true;
            }
            if (_sending) return true;   // on its way to Google: closed half way, nobody would know how it ended
            if (TaskBox.Visibility == Visibility.Visible) { if (!TkSave.IsEnabled) return true; TaskBox.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible; return true; }
            if (Editor.Visibility == Visibility.Visible) { Editor.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible; return true; }
            if (Details.Visibility == Visibility.Visible) { Details.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible; return true; }
            if (Google.Visibility == Visibility.Visible) { Google.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible; return true; }
            return false;
        }

        // ---- reading ----

        private bool _reloading, _again;
        private async void Reload()
        {
            if (_reloading) { _again = true; return; }
            _reloading = true;
            Busy.Visibility = Visibility.Visible;
            try
            {
                if (!await Cal.OpenAsync())
                {
                    ListEmpty.Text = Rocka.Lang.L("A app não tem acesso ao calendário. Liga-o em Definições > Privacidade > Calendário.");
                    ListEmpty.Visibility = Visibility.Visible;
                    return;
                }
                List<Ev> next = await Cal.RangeAsync(DateTime.Today, Ahead);
                ShowList(next);
                await LoadMonthAsync();
#if DEBUG
                // to photograph the page of an .ics file: an invented one, left there by the test
                if (!_loaded) { var demo = await Windows.Storage.ApplicationData.Current.LocalFolder.TryGetItemAsync("prova.ics") as Windows.Storage.StorageFile; if (demo != null) await OpenIcsAsync(demo); }
#endif
                _loaded = true;
                var share = Cal.ShareAsync(next);
            }
            catch (Exception ex)
            {
                ListEmpty.Text = Rocka.Lang.L("O calendário não abriu: ") + Rocka.Falhas.Say(ex);
                ListEmpty.Visibility = Visibility.Visible;
            }
            finally
            {
                Busy.Visibility = Visibility.Collapsed;
                _reloading = false;
                if (_again) { _again = false; Reload(); }
            }
        }

        private void ShowList(List<Ev> events)
        {
            List<Ev> rows = new List<Ev>();
            DateTime last = DateTime.MinValue;
            foreach (Ev e in events)
            {
                DateTime d = e.Day < DateTime.Today ? DateTime.Today : e.Day;   // an event that began earlier and is still on: today
                if (d != last) { rows.Add(new Ev { DayTitle = DayName(d) }); last = d; }
                rows.Add(e);
            }
            List.ItemsSource = rows;
            ListEmpty.Text = Rocka.Lang.L("Nada nos próximos 14 dias. Toca em + para marcar alguma coisa.");
            ListEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string DayName(DateTime d)
        {
            string s = d.ToString("dddd, d MMMM", Rocka.Lang.Dates);
            if (d == DateTime.Today) s = Rocka.Lang.L("hoje") + " · " + s;
            else if (d == DateTime.Today.AddDays(1)) s = Rocka.Lang.L("amanhã") + " · " + s;
            return s;
        }

        // ---- the month ----

        private async Task LoadMonthAsync()
        {
            DateTime first = FirstCell();
            _monthEvents = await Cal.RangeAsync(first, 42);
            DrawMonth();
        }

        private DateTime FirstCell()
        {
            int back = ((int)_month.DayOfWeek + 6) % 7;   // days since Monday
            return _month.AddDays(-back);
        }

        private void DrawMonth()
        {
            MonthTitle.Text = _month.ToString("MMMM yyyy", Rocka.Lang.Dates);
            Month.Children.Clear();
            DateTime first = FirstCell();
            Brush brand = (Brush)Application.Current.Resources["Brand"];
            for (int i = 0; i < 42; i++)
            {
                DateTime d = first.AddDays(i);
                int count = _monthEvents.Count(e => e.Day == d || (e.AllDay && e.Day <= d && e.End.Date > d));
                StackPanel cell = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                cell.Children.Add(new TextBlock
                {
                    Text = d.Day.ToString(),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 17,
                    FontWeight = d == DateTime.Today ? Windows.UI.Text.FontWeights.Bold : Windows.UI.Text.FontWeights.Normal,
                    Opacity = d.Month == _month.Month ? 1 : 0.4
                });
                if (d == DateTime.Today) ((TextBlock)cell.Children[0]).Foreground = new SolidColorBrush(Colors.White);   // on the filled square
                if (count > 0)
                    cell.Children.Add(new TextBlock { Text = count > 3 ? "•••" : new string('•', count), HorizontalAlignment = HorizontalAlignment.Center, Foreground = d == DateTime.Today ? new SolidColorBrush(Colors.White) : brand, FontSize = 12, LineHeight = 10 });
                Button b = new Button
                {
                    Content = cell,
                    Tag = d,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    Padding = new Thickness(0),
                    MinHeight = 0,   // the shared 44 is more than the row leaves it
                    Margin = new Thickness(1),
                    Background = d == DateTime.Today ? brand : d == _picked ? (Brush)Application.Current.Resources["BrandSoft"] : new SolidColorBrush(Colors.Transparent),
                    BorderBrush = d == _picked ? brand : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(d == _picked && d != DateTime.Today ? 2 : 0)
                };
                b.Click += Day_Click;
                Grid.SetRow(b, i / 7);
                Grid.SetColumn(b, i % 7);
                Month.Children.Add(b);
            }
            ShowDay();
        }

        private void ShowDay()
        {
            DayList.ItemsSource = _monthEvents.Where(e => e.Day == _picked || (e.AllDay && e.Day <= _picked && e.End.Date > _picked)).ToList();
        }

        private void Day_Click(object sender, RoutedEventArgs e)
        {
            _picked = (DateTime)((Button)sender).Tag;
            if (_picked.Month != _month.Month) { _month = new DateTime(_picked.Year, _picked.Month, 1); var load = LoadMonthAsync(); return; }
            DrawMonth();
        }

        private async void PrevMonth_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(-1); await LoadMonthAsync(); }
        private async void NextMonth_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(1); await LoadMonthAsync(); }

        private async void Today_Click(object sender, RoutedEventArgs e)
        {
            _picked = DateTime.Today;
            _month = new DateTime(_picked.Year, _picked.Month, 1);
            await LoadMonthAsync();
            if (Tabs.SelectedIndex == 0 && List.Items.Count > 0) List.ScrollIntoView(List.Items[0]);
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (Tabs.SelectedIndex == 2) { await LoadTasksAsync(true); return; }
            if (GoogleCal.On) await SyncAsync(true); else Reload();
        }

        private async void OpenSystem_Click(object sender, RoutedEventArgs e)
        {
            try { await AppointmentManager.ShowTimeFrameAsync(new DateTimeOffset(_picked), TimeSpan.FromDays(1)); } catch (Exception) { }
        }

        private async void Accounts_Click(object sender, RoutedEventArgs e)
        {
            try { await Launcher.LaunchUriAsync(new Uri("ms-settings:emailandaccounts")); } catch (Exception) { }
        }

        // ---- one event ----

        private void Ev_Click(object sender, ItemClickEventArgs e)
        {
            Ev ev = e.ClickedItem as Ev;
            if (ev == null || ev.IsDay) return;
            _shown = ev;
            DetStripe.Fill = ev.Stripe;
            DetTitle.Text = ev.Title;
            DateTime s = ev.Start.LocalDateTime;
            DetWhen.Text = ev.AllDay ? s.ToString("dddd, d MMMM", Rocka.Lang.Dates) + " · " + Rocka.Lang.L("todo o dia")
                : s.ToString("dddd, d MMMM", Rocka.Lang.Dates) + " · " + ev.When + (ev.Repeats ? " · " + Rocka.Lang.L("repete") : string.Empty);
            DetPlace.Text = ev.Place ?? string.Empty;
            DetPlace.Visibility = string.IsNullOrWhiteSpace(ev.Place) ? Visibility.Collapsed : Visibility.Visible;
            DetGo.Visibility = DetPlace.Visibility;
            DetCal.Text = ev.CalName ?? string.Empty;
            DetNotes.Text = ev.Notes ?? string.Empty;
            bool google = ev.Google != null;
            DetEdit.Visibility = ev.Mine || (google && ev.Google.Edit) ? Visibility.Visible : Visibility.Collapsed;
            DetDelete.Visibility = ev.Mine || (google && ev.GoogleWrite) ? Visibility.Visible : Visibility.Collapsed;
            DetSystem.Visibility = ev.Mine || google ? Visibility.Collapsed : Visibility.Visible;
            Details.Visibility = Visibility.Visible;
            Bar.Visibility = Visibility.Collapsed;
        }

        // the place in Mapas (a geo: link with the address as the search)
        private async void DetGo_Click(object sender, RoutedEventArgs e)
        {
            if (_shown == null || string.IsNullOrWhiteSpace(_shown.Place)) return;
            try { await Launcher.LaunchUriAsync(new Uri("geo:0,0?q=" + Uri.EscapeDataString(_shown.Place))); } catch (Exception) { }
        }

        private void DetPlace_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e) { DetGo_Click(sender, null); }

        private async void DetSystem_Click(object sender, RoutedEventArgs e)
        {
            if (_shown == null) return;
            try { await AppointmentManager.ShowAppointmentDetailsAsync(_shown.Id, _shown.Instance); }
            catch (Exception) { try { await AppointmentManager.ShowTimeFrameAsync(_shown.Start, TimeSpan.FromDays(1)); } catch (Exception) { } }
        }

        private async void DetDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_shown == null || _sending) return;
            if (_shown.Google != null) { await DeleteGoogleAsync(_shown); return; }
            if (!_shown.Mine) return;
            ContentDialog d = new ContentDialog
            {
                Title = Rocka.Lang.L("Apagar este evento?"),
                Content = _shown.Repeats ? Rocka.Lang.L("Apaga todas as repetições.") : _shown.Title,
                PrimaryButtonText = Rocka.Lang.L("apagar"),
                SecondaryButtonText = Rocka.Lang.L("cancelar")
            };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            try { await Cal.DeleteAsync(_shown.Id); }
            catch (Exception ex) { await new Windows.UI.Popups.MessageDialog(Rocka.Falhas.Say(ex), Rocka.Lang.L("Não apaguei")).ShowAsync(); return; }
            Back();
            Reload();
        }

        // ---- new or changed ----

        private void New_Click(object sender, RoutedEventArgs e)
        {
            if (Tabs.SelectedIndex == 2 && sender != null) { OpenTask(null); return; }
            _editing = null; _google = null; Plain();
            EdHead.Text = Rocka.Lang.L("novo evento");
            EdTitle.Text = string.Empty;
            EdPlace.Text = string.Empty;
            EdNotes.Text = string.Empty;
            EdNotes.IsReadOnly = false;
            DateTime day = Tabs.SelectedIndex == 1 ? _picked : DateTime.Today;
            EdDay.Date = new DateTimeOffset(day);
            DateTime n0 = DateTime.Now;
            DateTime start = new DateTime(n0.Year, n0.Month, n0.Day, n0.Hour, 0, 0).AddHours(1);   // the next full hour
            if (day == DateTime.Today) { day = start.Date; EdDay.Date = new DateTimeOffset(day); }
            EdStart.Time = start.TimeOfDay;
            EdEnd.Time = start.AddHours(1).TimeOfDay;
            EdAllDay.IsChecked = false;
            EdReminder.SelectedIndex = 2;
            EdRepeat.SelectedIndex = 0;
            EdWhere.SelectedIndex = 0;
            EdWhere.IsEnabled = true; EdWhere.Visibility = Visibility.Visible;
            EdStatus.Text = string.Empty;
            Editor.Visibility = Visibility.Visible;
            EdRepeat.IsEnabled = true;
            Bar.Visibility = Visibility.Collapsed;
            var places = PlacesAsync();
            EdTitle.Focus(FocusState.Programmatic);
        }

        /// <summary>A new event already filled in (from the Cortana): the owner checks it and saves.</summary>
        public void NewFrom(string title, DateTime? at)
        {
            if (Editor.Visibility == Visibility.Visible && (EdTitle.Text + EdPlace.Text + EdNotes.Text).Trim().Length > 0) { EdStatus.Text = Rocka.Lang.L("Guarda ou fecha este evento primeiro. O outro não foi aberto."); return; }
            New_Click(null, null);
            EdTitle.Text = title ?? string.Empty;
            if (at.HasValue)
            {
                EdDay.Date = new DateTimeOffset(at.Value.Date);
                if (at.Value.TimeOfDay != TimeSpan.Zero) { EdStart.Time = at.Value.TimeOfDay; EdEnd.Time = at.Value.AddHours(1).TimeOfDay; }
            }
        }

        private async void DetEdit_Click(object sender, RoutedEventArgs e)
        {
            Ev ev = _shown;
            if (ev == null || !(ev.Mine || (ev.Google != null && ev.Google.Edit))) return;
            Appointment a;
            try { a = await Cal.GetAsync(ev); } catch (Exception ex) { await new Windows.UI.Popups.MessageDialog(Rocka.Falhas.Say(ex)).ShowAsync(); return; }
            if (a == null) return;
            _editing = ev.Id; _google = ev.Google == null ? null : ev; Plain(); _before = a;
            EdHead.Text = Rocka.Lang.L("editar evento");
            EdTitle.Text = a.Subject ?? string.Empty;
            EdPlace.Text = a.Location ?? string.Empty;
            EdNotes.Text = a.Details ?? string.Empty;
            EdNotes.IsReadOnly = _google != null && _google.Google.Rich;
            EdDay.Date = new DateTimeOffset(a.StartTime.LocalDateTime.Date);
            EdStart.Time = a.StartTime.LocalDateTime.TimeOfDay;
            EdEnd.Time = (a.StartTime + a.Duration).LocalDateTime.TimeOfDay;
            EdAllDay.IsChecked = a.AllDay;
            _openDay = EdDay.Date.Date; _openStart = EdStart.Time; _openEnd = EdEnd.Time;
            AppointmentRecurrence rule = _before.Recurrence;
            if (rule != null) { _openWeek = rule.DaysOfWeek; _openDate = rule.Day; _openMonth = rule.Month; }
            int r = Array.FindIndex(Reminders, x => x == a.Reminder);
            // what these lists cannot say (a rule or a reminder that came in an .ics) stays as it is, unless another line is chosen
            if (r < 0) { EdReminder.Items.Add(Rocka.Lang.L("como está")); r = Reminders.Length; }
            EdReminder.SelectedIndex = r;
int kind = Kind(a.Recurrence, a.StartTime.LocalDateTime);
            if (kind < 0) { EdRepeat.Items.Add(Rocka.Lang.L("como está")); kind = RepeatNames.Length; }
            EdRepeat.SelectedIndex = kind;
            EdWhere.SelectedIndex = 0;
            EdWhere.IsEnabled = false;
            EdStatus.Text = string.Empty;
            // Google gives each day by itself: how a series repeats is changed on its site
            EdRepeat.IsEnabled = _google == null;
            EdWhere.Visibility = _google == null ? Visibility.Visible : Visibility.Collapsed;
            if (_google != null && _google.Repeats) EdStatus.Text = T("Muda só este dia da série.", "This changes only this day of the series.");
            if (_google != null && _google.Google.Guests) EdStatus.Text += (EdStatus.Text.Length > 0 ? " " : string.Empty) + T("Os convidados não são avisados.", "The guests are not told.");
            if (EdNotes.IsReadOnly) EdStatus.Text += (EdStatus.Text.Length > 0 ? " " : string.Empty) + T("As notas têm formatação: mudam-se no site da Google.", "The notes have formatting: change them on Google's site.");
            Details.Visibility = Visibility.Collapsed;
            Editor.Visibility = Visibility.Visible;
        }

        private DateTime _openDay;
        private TimeSpan _openStart, _openEnd;
        private AppointmentDaysOfWeek _openWeek;
        private uint _openDate, _openMonth;

        /// <summary>A rule kept "as it is" follows the event to its new day; false when only the owner can say what it becomes.</summary>
        private bool Follow(AppointmentRecurrence r, DateTime day)
        {
            if (r == null || r.Unit == AppointmentRecurrenceUnit.Daily) return true;
            // from the rule as it was opened: a try that was not saved may have moved it already
            if (r.Unit == AppointmentRecurrenceUnit.Weekly) r.DaysOfWeek = _openWeek;
            else if (r.Unit == AppointmentRecurrenceUnit.Monthly) r.Day = _openDate;
            else if (r.Unit == AppointmentRecurrenceUnit.Yearly) { r.Day = _openDate; r.Month = _openMonth; }   // the "on day" kinds have no such fields
            if (day == _openDay) return true;
            if (r.Unit == AppointmentRecurrenceUnit.Weekly && (r.DaysOfWeek == Week(_openDay.DayOfWeek) || r.DaysOfWeek == Week(day.DayOfWeek))) { r.DaysOfWeek = Week(day.DayOfWeek); return true; }
            if (r.Unit == AppointmentRecurrenceUnit.Monthly) { r.Day = (uint)day.Day; return true; }
            if (r.Unit == AppointmentRecurrenceUnit.Yearly) { r.Day = (uint)day.Day; r.Month = (uint)day.Month; return true; }
            return false;
        }

        private Appointment _before;   // the event being changed, as it is saved
        private void Plain()
        {
            _before = null;
            while (EdReminder.Items.Count > Reminders.Length) EdReminder.Items.RemoveAt(Reminders.Length);
            while (EdRepeat.Items.Count > RepeatNames.Length) EdRepeat.Items.RemoveAt(RepeatNames.Length);
        }

        /// <summary>The line of the list that says this whole rule, or -1.</summary>
        private static int Kind(AppointmentRecurrence r, DateTime start)
        {
            if (r == null) return 0;
            if (r.Interval != 1 || r.Occurrences.HasValue || r.Until.HasValue) return -1;
            switch (r.Unit)
            {
                case AppointmentRecurrenceUnit.Daily: return 1;
                case AppointmentRecurrenceUnit.Weekly: return r.DaysOfWeek == Week(start.DayOfWeek) ? 2 : -1;
                case AppointmentRecurrenceUnit.Monthly: return r.Day == start.Day ? 3 : -1;
                case AppointmentRecurrenceUnit.Yearly: return r.Day == start.Day && r.Month == start.Month ? 4 : -1;
                default: return -1;
            }
        }

        private void EdAllDay_Changed(object sender, RoutedEventArgs e) { EdTimes.Visibility = EdAllDay.IsChecked == true ? Visibility.Collapsed : Visibility.Visible; }

        // the end follows the start, keeping the length
        private TimeSpan _lastStart;
        private void EdStart_TimeChanged(object sender, TimeSpan oldTime)
        {
            if (_before != null && !_before.AllDay)
            {
                // the same length on the clock, past midnight too; whole days are added when it is saved
                EdEnd.Time = new TimeSpan(((EdStart.Time + EdEnd.Time - oldTime).Ticks % TimeSpan.TicksPerDay + TimeSpan.TicksPerDay) % TimeSpan.TicksPerDay);
                _lastStart = EdStart.Time; return;
            }
            TimeSpan len = EdEnd.Time - oldTime;
            if (len <= TimeSpan.Zero) len = TimeSpan.FromHours(1);
            TimeSpan end = EdStart.Time + len;
            EdEnd.Time = end.TotalHours >= 24 ? new TimeSpan(23, 55, 0) : end;
            _lastStart = EdStart.Time;
        }

        private void EdCancel_Click(object sender, RoutedEventArgs e) { Back(); }

        private Appointment Build()
        {
            DateTime day = EdDay.Date.Date;
            bool allDay = EdAllDay.IsChecked == true;
            Appointment a = new Appointment
            {
                Subject = EdTitle.Text.Trim(),
                Location = EdPlace.Text.Trim(),
                Details = EdNotes.Text,
                AllDay = allDay
            };
            if (allDay) { a.StartTime = new DateTimeOffset(day); a.Duration = _before != null && _before.AllDay && _before.Duration > TimeSpan.FromDays(1) ? _before.Duration : TimeSpan.FromDays(1); }
            else
            {
                a.StartTime = new DateTimeOffset(day + EdStart.Time);
                TimeSpan len = EdEnd.Time - EdStart.Time;
                bool timed = _before != null && !_before.AllDay;
                // how long it was on the clock: the real length has one hour more or less when the hour changes in between
                TimeSpan was = timed ? _before.StartTime.Add(_before.Duration).LocalDateTime - _before.StartTime.LocalDateTime : TimeSpan.Zero;
                if (timed && was <= TimeSpan.Zero) was = _before.Duration;   // short, across the hour that comes twice
                if (timed && (len - (_openEnd - _openStart)).Ticks % TimeSpan.TicksPerDay == 0) len = was;   // only moved: as long as it was
                else
                {
                    if (len < TimeSpan.Zero || (len == TimeSpan.Zero && !(timed && was.Ticks % TimeSpan.TicksPerDay == 0))) len += TimeSpan.FromDays(1);   // ends after midnight
                    if (timed) len += TimeSpan.FromDays(was.Days);   // one of several days keeps them: the page only shows the hours
                }
                TimeSpan real = new DateTimeOffset(day + EdStart.Time + len) - a.StartTime;   // from the clock back to real time
                if (real > TimeSpan.Zero) len = real;   // not when it starts in the hour that is skipped
                // nothing touched: the real length, that the clock does not tell when the hour changes in between
                if (timed && day == _openDay && EdStart.Time == _openStart && EdEnd.Time == _openEnd) { a.StartTime = _before.StartTime; len = _before.Duration; }
                a.Duration = len;
            }
            if (EdReminder.SelectedIndex >= Reminders.Length) a.Reminder = _before.Reminder;
            else if (EdReminder.SelectedIndex > 0) a.Reminder = Reminders[EdReminder.SelectedIndex];
            if (EdRepeat.SelectedIndex >= RepeatNames.Length) a.Recurrence = _before.Recurrence;
            else if (EdRepeat.SelectedIndex > 0)
            {
                AppointmentRecurrence r = new AppointmentRecurrence { Interval = 1 };
                switch (EdRepeat.SelectedIndex)
                {
                    case 1: r.Unit = AppointmentRecurrenceUnit.Daily; break;
                    case 2: r.Unit = AppointmentRecurrenceUnit.Weekly; r.DaysOfWeek = Week(day.DayOfWeek); break;
                    case 3: r.Unit = AppointmentRecurrenceUnit.Monthly; r.Day = (uint)day.Day; break;
                    default: r.Unit = AppointmentRecurrenceUnit.Yearly; r.Day = (uint)day.Day; r.Month = (uint)day.Month; break;
                }
                a.Recurrence = r;
            }
            return a;
        }

        private static AppointmentDaysOfWeek Week(DayOfWeek d)
        {
            switch (d)
            {
                case DayOfWeek.Monday: return AppointmentDaysOfWeek.Monday;
                case DayOfWeek.Tuesday: return AppointmentDaysOfWeek.Tuesday;
                case DayOfWeek.Wednesday: return AppointmentDaysOfWeek.Wednesday;
                case DayOfWeek.Thursday: return AppointmentDaysOfWeek.Thursday;
                case DayOfWeek.Friday: return AppointmentDaysOfWeek.Friday;
                case DayOfWeek.Saturday: return AppointmentDaysOfWeek.Saturday;
                default: return AppointmentDaysOfWeek.Sunday;
            }
        }

        private async void EdSave_Click(object sender, RoutedEventArgs e)
        {
            if (_sending) return;
            if (EdTitle.Text.Trim().Length == 0) { EdStatus.Text = Rocka.Lang.L("Escreve o que é."); return; }
            try
            {
                if (EdRepeat.SelectedIndex >= RepeatNames.Length && !Follow(_before.Recurrence, EdDay.Date.Date)) { EdStatus.Text = Rocka.Lang.L("Mudaste o dia: escolhe como repete."); return; }
                Appointment a = Build();
                if (_google != null || (_editing == null && Place != null)) { if (!await SendGoogleAsync(a)) return; }
                else if (_editing == null && EdWhere.SelectedIndex > 0)
                {
                    // the system's screen: the owner picks the account and confirms there
                    FrameworkElement at = (FrameworkElement)sender;
                    GeneralTransform t = at.TransformToVisual(null);
                    Rect r = t.TransformBounds(new Rect(0, 0, at.ActualWidth, at.ActualHeight));
                    string id = await AppointmentManager.ShowAddAppointmentAsync(a, r);
                    if (string.IsNullOrEmpty(id)) { EdStatus.Text = Rocka.Lang.L("Não foi guardado."); return; }
                }
                else { await Cal.SaveAsync(_editing, a); if (_editing == null && _places.Count > 0) Windows.Storage.ApplicationData.Current.LocalSettings.Values["onde"] = "aqui"; }
            }
            catch (Exception ex) { EdStatus.Text = Rocka.Lang.L("Não guardei: ") + Rocka.Falhas.Say(ex); return; }
            Editor.Visibility = Visibility.Collapsed;
            Bar.Visibility = Visibility.Visible;
            _picked = EdDay.Date.Date;
            _month = new DateTime(_picked.Year, _picked.Month, 1);
            Reload();
        }

        // ---- to Google: at once, and only then here ----

        private Ev _google;      // the one of Google's being changed
        private bool _sending;

        private async Task<bool> SendGoogleAsync(Appointment a)
        {
            _sending = true;
            Busy.Visibility = Visibility.Visible;
            EdStatus.Text = T("a enviar para a Google…", "sending to Google…");
            bool stale = false;
            try
            {
                if (_google != null) await GoogleCal.ChangeAsync(_google, _before, a);
                else
                {
                    GCal place = Place;
                    await GoogleCal.CreateAsync(place.Id, _newId, a);
                    Windows.Storage.ApplicationData.Current.LocalSettings.Values["onde"] = place.Id;
                }
            }
            catch (Exception ex)
            {
                stale = _google != null && (ex is MudouLa || ex is JaNaoHa);
                // it may be there: saved again in the same calendar it is the same event, in another it would be a second one
                if (ex is NaoSeSabe && _google == null) EdWhere.IsEnabled = false;
                EdStatus.Text = Rocka.Lang.L("Não guardei: ") + Rocka.Falhas.Say(ex);
                if (!stale) return false;
            }
            finally { _sending = false; Busy.Visibility = Visibility.Collapsed; }
            if (stale)
            {
                // what was written here would go over a version nobody saw: the page closes and shows Google's
                await new Windows.UI.Popups.MessageDialog(EdStatus.Text).ShowAsync();
                Back();
                await SyncAsync(true);
                return false;
            }
            if (!GoogleCal.Within(a.StartTime)) await new Windows.UI.Popups.MessageDialog(T("Ficou guardado na Google. Aqui só se veem os eventos de um mês atrás até daqui a seis meses: este aparece quando lá chegar.", "It is saved at Google. Here you only see events from a month ago to six months ahead: this one shows when its time comes.")).ShowAsync();
            var go = SyncAsync(true);
            return true;
        }

        private async Task DeleteGoogleAsync(Ev ev)
        {
            string guests = ev.Google.Guests ? " " + T("Os convidados não são avisados.", "The guests are not told.") : string.Empty;
            ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("Apagar este evento?"), Content = new TextBlock { Text = ev.Title + "\n" + T("Sai também da Google.", "It leaves Google too.") + guests, TextWrapping = TextWrapping.Wrap }, PrimaryButtonText = ev.Repeats ? T("só este dia", "only this day") : Rocka.Lang.L("apagar"), CloseButtonText = Rocka.Lang.L("cancelar") };
            if (ev.Repeats) d.SecondaryButtonText = T("a série toda", "the whole series");
            ContentDialogResult r = await d.ShowAsync();
            if (r == ContentDialogResult.None) return;
            _sending = true;
            Busy.Visibility = Visibility.Visible;
            string wrong = null;
            try { await GoogleCal.DeleteAsync(ev, r == ContentDialogResult.Secondary); }
            catch (Exception ex) { wrong = Rocka.Falhas.Say(ex); }
            finally { _sending = false; Busy.Visibility = Visibility.Collapsed; }
            if (wrong != null) await new Windows.UI.Popups.MessageDialog(wrong, Rocka.Lang.L("Não apaguei")).ShowAsync();
            Back();
            await SyncAsync(true);
        }

        // ---- an .ics file: an invitation, or a whole calendar ----

        private const int ShownRows = 60;
        private List<Convite> _brought;
        private bool _saving;
        private int _asked;

        public async Task OpenIcsAsync(Windows.Storage.StorageFile file)
        {
            if (_saving) { ImStatus.Text = Rocka.Lang.L("Ainda estou a guardar o anterior. Abre este outra vez depois."); return; }
            int me = ++_asked; _brought = null; ImRows.Children.Clear(); ImStatus.Text = string.Empty; ImSave.Visibility = Visibility.Collapsed; ImSave.IsEnabled = true; ImClose.IsEnabled = true;
            ImClose.Content = Rocka.Lang.L("fechar"); ImHead.Text = Rocka.Lang.L("a abrir…"); Import.Visibility = Visibility.Visible; Bar.Visibility = Visibility.Collapsed;
            List<Convite> all;
            try
            {
                ulong size = (await file.GetBasicPropertiesAsync()).Size; if (me != _asked) return;   // another file was opened meanwhile
                if (size > 8 * 1024 * 1024) { ImHead.Text = Rocka.Lang.L("Este ficheiro é grande demais para um calendário."); return; }
                byte[] bytes = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await Windows.Storage.FileIO.ReadBufferAsync(file));
                all = await Task.Run(() => Ics.Ler(bytes, TimeZoneInfo.Local)); if (me != _asked) return;
            }
            catch (Exception) when (me != _asked) { return; }
            catch (FormatException) { ImHead.Text = Rocka.Lang.L("Este ficheiro não é um calendário."); return; }
            catch (Exception ex) { ImHead.Text = Rocka.Lang.L("O ficheiro não abriu: ") + Rocka.Falhas.Say(ex); return; }
            if (all.Count == 0) { ImHead.Text = Rocka.Lang.L("Este calendário não tem eventos."); return; }
            _brought = all; bool gone = all.All(c => c.Cancelado); Convite one = all.Count == 1 ? all[0] : null;
            ImHead.Text = one != null ? (one.Titulo.Length > 0 ? one.Titulo : Rocka.Lang.L("(sem título)")) : string.Format(Rocka.Lang.L("{0} eventos"), all.Count);
            foreach (Convite c in all.Take(ShownRows)) Row(c, one != null);
            if (all.Count > ShownRows) Line(string.Format(Rocka.Lang.L("e mais {0}"), all.Count - ShownRows), 15, false);
            string note = gone ? Rocka.Lang.L("Foi cancelado por quem convidou.") : Rocka.Lang.L("Fica só neste telemóvel. Quem convidou não recebe resposta.");
            if (all.Any(c => c.Incompleto && !c.Cancelado)) note += " " + Rocka.Lang.L("Há repetições que o Windows não sabe guardar por inteiro: confirma as datas.");
            if (all.Any(c => c.UmDia)) note += " " + Rocka.Lang.L("É só um dia de uma série: se a série já estiver na agenda, o dia de antes continua lá e tens de o ver à mão.");
            if (all.Any(c => c.HoraIncerta && !c.Cancelado)) note += " " + Rocka.Lang.L("Não conheço o fuso horário deste convite: confirma a hora.");
            ImStatus.Text = note;
            ImSave.Content = gone ? Rocka.Lang.L("tirar da agenda") : one != null ? Rocka.Lang.L("guardar") : string.Format(Rocka.Lang.L("guardar os {0}"), all.Count);
            ImClose.Content = Rocka.Lang.L("cancelar"); ImSave.Visibility = Visibility.Visible;
        }

        private void Line(string text, double size, bool strong)
        {
            ImRows.Children.Add(new TextBlock { Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = strong ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal, Margin = new Thickness(0, 0, 0, 4) });
        }

        private void Row(Convite c, bool whole)
        {
            CultureInfo say = Rocka.Lang.Dates; DateTime s = c.Inicio.DateTime, e = s + c.Duracao;
            string when = s.ToString("dddd, d MMMM yyyy", say);
            if (c.TodoDia) { if (c.Duracao.TotalDays > 1) when += " – " + e.AddDays(-1).ToString("d MMMM", say); }
            else when += ", " + s.ToString("HH:mm") + (c.Duracao > TimeSpan.Zero ? " – " + (e.Date == s.Date ? string.Empty : e.ToString("d MMM ", say)) + e.ToString("HH:mm") : string.Empty);
            if (c.Regra != null) when += " · " + Rocka.Lang.L("repete");
            if (c.Cancelado) when += " · " + Rocka.Lang.L("cancelado");
            if (!whole) Line(c.Titulo.Length > 0 ? c.Titulo : Rocka.Lang.L("(sem título)"), 17, false);
            Line(when, whole ? 17 : 13, false);
            if (whole && c.Local.Length > 0) Line(c.Local, 17, false);
            if (whole && c.Notas.Length > 0) Line(c.Notas.Length > 4000 ? c.Notas.Substring(0, 4000) + "…" : c.Notas, 15, false);
            ((FrameworkElement)ImRows.Children[ImRows.Children.Count - 1]).Margin = new Thickness(0, 0, 0, 14);
        }

        private async void ImSave_Click(object sender, RoutedEventArgs e)
        {
            if (_brought == null || _saving) return;
            _saving = true; ImSave.IsEnabled = false; ImClose.IsEnabled = false; Busy.Visibility = Visibility.Visible; List<Convite> all = _brought; string problem = null; int done = 0; List<string> refused = new List<string>();
            try { done = await Cal.ImportAsync(all, n => ImStatus.Text = string.Format(Rocka.Lang.L("{0} de {1}"), n, all.Count), refused); }
            catch (Exception ex) { problem = Rocka.Lang.L("Não guardei tudo: ") + Rocka.Falhas.Say(ex) + " " + Rocka.Lang.L("Podes tentar outra vez."); }
            _saving = false; ImSave.IsEnabled = true; ImClose.IsEnabled = true; Busy.Visibility = Visibility.Collapsed;
            if (problem == null && refused.Count > 0) problem = string.Format(Rocka.Lang.L("Guardei {0}. O telemóvel recusou {1}: {2}"), done, refused.Count, refused[0]);
            if (problem != null) { ImStatus.Text = problem; Reload(); return; }
            Convite next = all.Where(c => !c.Cancelado).OrderBy(c => c.Inicio).FirstOrDefault(c => c.Inicio.DateTime.Date >= DateTime.Today) ?? all[0];
            if (done == 0) { ImStatus.Text = all.Any(c => c.UmDia) ? Rocka.Lang.L("Nada mudou. O dia cancelado faz parte de uma série: se ela estiver na agenda, tira-o à mão.") : Rocka.Lang.L("Nada mudou: o que foi cancelado não estava na agenda."); ImSave.Visibility = Visibility.Collapsed; ImClose.Content = Rocka.Lang.L("fechar"); return; }
            Back(); _picked = next.Inicio.DateTime.Date; _month = new DateTime(_picked.Year, _picked.Month, 1); Reload();
        }

        private void ImClose_Click(object sender, RoutedEventArgs e) { Back(); }

        /// <summary>The look every app shares: theme and background picture (docs/design-w10m-plano.md 3).</summary>
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
    }
}

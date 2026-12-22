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
            Window.Current.VisibilityChanged += (s, a) => { if (a.Visible) Reload(); };
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Reload();
        }

        private bool Back()
        {
            if (Editor.Visibility == Visibility.Visible) { Editor.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible; return true; }
            if (Details.Visibility == Visibility.Visible) { Details.Visibility = Visibility.Collapsed; Bar.Visibility = Visibility.Visible; return true; }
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
                if (count > 0)
                    cell.Children.Add(new TextBlock { Text = count > 3 ? "•••" : new string('•', count), HorizontalAlignment = HorizontalAlignment.Center, Foreground = brand, FontSize = 12, LineHeight = 10 });
                Button b = new Button
                {
                    Content = cell,
                    Tag = d,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    Padding = new Thickness(0),
                    Margin = new Thickness(1),
                    Background = d == _picked ? (Brush)Application.Current.Resources["BrandSoft"] : new SolidColorBrush(Colors.Transparent),
                    BorderBrush = d == DateTime.Today ? brand : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(d == DateTime.Today ? 1 : 0)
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

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

        private async void Today_Click(object sender, RoutedEventArgs e)
        {
            _picked = DateTime.Today;
            _month = new DateTime(_picked.Year, _picked.Month, 1);
            await LoadMonthAsync();
            if (Tabs.SelectedIndex == 0 && List.Items.Count > 0) List.ScrollIntoView(List.Items[0]);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) { Reload(); }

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
            DetEdit.Visibility = ev.Mine ? Visibility.Visible : Visibility.Collapsed;
            DetDelete.Visibility = ev.Mine ? Visibility.Visible : Visibility.Collapsed;
            DetSystem.Visibility = ev.Mine ? Visibility.Collapsed : Visibility.Visible;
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
            if (_shown == null || !_shown.Mine) return;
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
            _editing = null;
            EdHead.Text = Rocka.Lang.L("novo evento");
            EdTitle.Text = string.Empty;
            EdPlace.Text = string.Empty;
            EdNotes.Text = string.Empty;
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
            EdWhere.IsEnabled = true;
            EdStatus.Text = string.Empty;
            Editor.Visibility = Visibility.Visible;
            Bar.Visibility = Visibility.Collapsed;
            EdTitle.Focus(FocusState.Programmatic);
        }

        /// <summary>A new event already filled in (from the Cortana): the owner checks it and saves.</summary>
        public void NewFrom(string title, DateTime? at)
        {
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
            if (_shown == null || !_shown.Mine) return;
            Appointment a = await Cal.GetMineAsync(_shown.Id);
            if (a == null) return;
            _editing = _shown.Id;
            EdHead.Text = Rocka.Lang.L("editar evento");
            EdTitle.Text = a.Subject ?? string.Empty;
            EdPlace.Text = a.Location ?? string.Empty;
            EdNotes.Text = a.Details ?? string.Empty;
            EdDay.Date = new DateTimeOffset(a.StartTime.LocalDateTime.Date);
            EdStart.Time = a.StartTime.LocalDateTime.TimeOfDay;
            EdEnd.Time = (a.StartTime + a.Duration).LocalDateTime.TimeOfDay;
            EdAllDay.IsChecked = a.AllDay;
            int r = Array.FindIndex(Reminders, x => x == a.Reminder);
            EdReminder.SelectedIndex = r < 0 ? 0 : r;
            EdRepeat.SelectedIndex = a.Recurrence == null ? 0 : a.Recurrence.Unit == AppointmentRecurrenceUnit.Daily ? 1 : a.Recurrence.Unit == AppointmentRecurrenceUnit.Weekly ? 2 : a.Recurrence.Unit == AppointmentRecurrenceUnit.Monthly ? 3 : 4;
            EdWhere.SelectedIndex = 0;
            EdWhere.IsEnabled = false;
            EdStatus.Text = string.Empty;
            Details.Visibility = Visibility.Collapsed;
            Editor.Visibility = Visibility.Visible;
        }

        private void EdAllDay_Changed(object sender, RoutedEventArgs e) { EdTimes.Visibility = EdAllDay.IsChecked == true ? Visibility.Collapsed : Visibility.Visible; }

        // the end follows the start, keeping the length
        private TimeSpan _lastStart;
        private void EdStart_TimeChanged(object sender, TimeSpan oldTime)
        {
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
            if (allDay) { a.StartTime = new DateTimeOffset(day); a.Duration = TimeSpan.FromDays(1); }
            else
            {
                a.StartTime = new DateTimeOffset(day + EdStart.Time);
                TimeSpan len = EdEnd.Time - EdStart.Time;
                if (len <= TimeSpan.Zero) len += TimeSpan.FromDays(1);   // ends after midnight
                a.Duration = len;
            }
            if (EdReminder.SelectedIndex > 0) a.Reminder = Reminders[EdReminder.SelectedIndex];
            if (EdRepeat.SelectedIndex > 0)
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
            if (EdTitle.Text.Trim().Length == 0) { EdStatus.Text = Rocka.Lang.L("Escreve o que é."); return; }
            Appointment a = Build();
            try
            {
                if (EdWhere.SelectedIndex == 1 && _editing == null)
                {
                    // the system's screen: the owner picks the account and confirms there
                    FrameworkElement at = (FrameworkElement)sender;
                    GeneralTransform t = at.TransformToVisual(null);
                    Rect r = t.TransformBounds(new Rect(0, 0, at.ActualWidth, at.ActualHeight));
                    string id = await AppointmentManager.ShowAddAppointmentAsync(a, r);
                    if (string.IsNullOrEmpty(id)) { EdStatus.Text = Rocka.Lang.L("Não foi guardado."); return; }
                }
                else await Cal.SaveAsync(_editing, a);
            }
            catch (Exception ex) { EdStatus.Text = Rocka.Lang.L("Não guardei: ") + Rocka.Falhas.Say(ex); return; }
            Editor.Visibility = Visibility.Collapsed;
            Bar.Visibility = Visibility.Visible;
            _picked = EdDay.Date.Date;
            _month = new DateTime(_picked.Year, _picked.Month, 1);
            Reload();
        }
    
        /// <summary>The look every app shares: theme and background picture (docs/design-w10m-plano.md 3).</summary>
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
    }
}

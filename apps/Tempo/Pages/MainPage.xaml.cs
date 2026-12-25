using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;

namespace Tempo
{
    /// <summary>A row of the days or of the hours (there "Weekday" is the hour, "Max" the temperature and "Min" the chance of rain).</summary>
    public sealed class DayRow
    {
        public UIElement Icon { get; set; }
        public string Weekday { get; set; }
        public string Description { get; set; }
        public string Max { get; set; }
        public string Min { get; set; }
        internal Day Day;
    }

    public sealed partial class MainPage : Page
    {
        private static int _run;   // of all the pages: going back may make a new one while the old still loads
        private Place _place;
        private Weather _weather;
        private static string L(string s) { return Rocka.Lang.L(s); }

        private void Thanks_Click(object sender, RoutedEventArgs e) { Rocka.Obrigado.Mostrar(); }
        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            // the app stays in memory for hours: what it shows when it comes back must be today's
            Loaded += (s, e) => { Application.Current.Resuming -= Back; Application.Current.Resuming += Back; };
            Unloaded += (s, e) => Application.Current.Resuming -= Back;
        }

        private async void Back(object sender, object e)
        {
            if (_weather == null || (DateTime.UtcNow - _weather.Fetched).TotalMinutes > 20) await LoadAsync();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            UnitsButton.Label = L(Clima.Imperial ? "usar °C e km/h" : "usar °F e mph");
            await LoadAsync();
        }

        /// <summary>From the Cortana or another app: the weather of a place by its name.</summary>
        public async void Ask(string words)
        {
            int run = ++_run;
            try
            {
                Place p = words.Trim().Length < 2 ? null : (await Lugares.SearchAsync(words)).FirstOrDefault();
                if (run != _run) return;
                if (p == null) { Rocka.Falhas.Tell(L("Nenhuma terra com esse nome."), null); await LoadAsync(); return; }
                Lugares.Choose(p);
                await LoadAsync();
            }
            catch (Exception ex) { Rocka.Falhas.Tell(Rocka.Falhas.Say(ex), ex); if (run == _run) await LoadAsync(); }
        }

        private async Task LoadAsync()
        {
            int run = ++_run;
            try
            {
                await Lugares.FromBeforeAsync();
                Place p = Lugares.Current;
                if (run != _run) return;
                if (p == null)
                {
                    CityText.Text = L("Escolhe um lugar");
                    DateText.Text = string.Empty;
                    PlaceButton.Content = null;
                    NowPanel.Visibility = Visibility.Collapsed;
                    StatusText.Text = L("Toca em \"lugares\", em baixo: procura uma terra pelo nome ou usa o sítio onde estás.");
                    HoursList.ItemsSource = DaysList.ItemsSource = null;
                    return;
                }
                if (_place == null || _place.Key != p.Key)
                {
                    _weather = null;
                    NowPanel.Visibility = Visibility.Collapsed;
                    HoursList.ItemsSource = DaysList.ItemsSource = null;
                    WarningsHost.Children.Clear();
                }
                _place = p;
                CityText.Text = p.Name + (string.IsNullOrEmpty(p.Region) ? string.Empty : ", " + p.Region);
                PlaceButton.Content = p.Name;
                StatusText.Text = L("a atualizar...");
                // left open for hours: read again as of now, so that last night is not shown as today while the network answers
                if (_weather == null || (DateTime.UtcNow - _weather.Fetched).TotalMinutes > 20)
                {
                    Weather kept = await Clima.KeptAsync(p);
                    if (run != _run) return;
                    if (kept != null) Show(kept);
                    else { _weather = null; NowPanel.Visibility = Visibility.Collapsed; HoursList.ItemsSource = DaysList.ItemsSource = null; }
                }
                Task warnings = WarningsAsync(p, run);
                Weather w = await Clima.GetAsync(p);
                if (run != _run) return;
                Show(w);
                StatusText.Text = "Open-Meteo" + (p.Country == "PT" ? L(" · avisos do IPMA") : string.Empty) + " · " + L("atualizado às") + " " + DateTime.Now.ToString("HH:mm");
                Task tile = Task.Run(() => TileService.Update(p.Name, w, () => run == _run));
                await warnings;
            }
            catch (Exception ex)
            {
                if (run != _run) return;
                if (_weather != null) StatusText.Text = L("Sem ligação. Previsão guardada em") + " " + _weather.Fetched.ToLocalTime().ToString("dd/MM HH:mm") + ".";
                else StatusText.Text = ex is TempoException ? L(ex.Message) : Rocka.Falhas.Say(ex);
                Rocka.Falhas.Write("previsao", ex, null);
            }
        }

        private void Show(Weather w)
        {
            _weather = w;
            Day today = w.Days[0];
            string kind = Clima.Kind(w.Code);
            Root.Background = WeatherIcon.Sky(kind, w.Night);
            DateText.Text = w.Now.ToString("dddd, d MMMM, HH:mm", Rocka.Lang.Dates);
            IconHost.Content = WeatherIcon.Create(kind, 72, w.Night);
            TempText.Text = Clima.Short(w.Temp);
            DescText.Text = Clima.Words(w.Code);
            RangeText.Text = (double.IsNaN(w.Feels) ? string.Empty : L("sente-se") + " " + Clima.Short(w.Feels) + "  ·  ") + L("máx.") + " " + Clima.Short(today.Max) + "  ·  " + L("mín.") + " " + Clima.Short(today.Min);
            string soon = Clima.Soon(w);
            SoonText.Text = soon ?? string.Empty;
            SoonPanel.Visibility = soon == null ? Visibility.Collapsed : Visibility.Visible;

            FactsLeft.Children.Clear();
            FactsRight.Children.Clear();
            bool now = !double.IsNaN(w.Wind);
            Fact(L("vento"), now ? Math.Round(w.Wind) + " " + Clima.WindUnit + " " + L("de") + " " + Clima.From(w.WindFrom) : Math.Round(today.Wind) + " " + Clima.WindUnit);
            Fact(L("rajadas"), Math.Round(now ? w.Gusts : today.Gusts) + " " + Clima.WindUnit);
            Fact(L("chuva hoje"), Math.Round(today.Rain) + "%, " + today.Millimetres.ToString("0.#") + " mm");
            if (now) Fact(L("humidade"), Math.Round(w.Humidity) + "%");
            Fact(L("índice UV de hoje"), Math.Round(today.Uv) + ", " + Clima.UvWords(today.Uv));
            if (now) Fact(L("pressão"), Math.Round(w.Pressure) + " hPa");
            Fact(L("nascer do sol"), today.Sunrise.ToString("HH:mm"));
            Fact(L("pôr do sol"), today.Sunset.ToString("HH:mm"));
            if (w.Air != null && now) Fact(L("qualidade do ar"), Clima.AirWords(w.Air.Value) + " (" + Math.Round(w.Air.Value) + ")");

            NowPanel.Visibility = Visibility.Visible;
            Draw();
            ShowHours(null);
            DaysList.ItemsSource = w.Days.Select(d => new DayRow
            {
                Day = d, Icon = WeatherIcon.Create(Clima.Kind(d.Code), 40),
                Weekday = Name(d.Date),
                Description = Clima.Words(d.Code) + (d.Rain >= 5 ? "  ·  " + L("chuva") + " " + Math.Round(d.Rain) + "%" : string.Empty),
                Max = Clima.Short(d.Max), Min = Clima.Short(d.Min)
            }).ToList();
        }

        private void Fact(string label, string value)
        {
            StackPanel to = FactsLeft.Children.Count <= FactsRight.Children.Count ? FactsLeft : FactsRight;
            to.Children.Add(new TextBlock { Text = label, Style = (Style)Resources["Label"] });
            to.Children.Add(new TextBlock { Text = value, Style = (Style)Resources["Fact"] });
        }

        private string Name(DateTime d)
        {
            if (d == _weather.Now.Date) return L("hoje");
            return d == _weather.Now.Date.AddDays(1) ? L("amanhã") : d.ToString("dddd, d", Rocka.Lang.Dates);
        }

        // the hours of one day, or the next 24 from now
        private void ShowHours(Day day)
        {
            List<Hour> hours = (day == null ? _weather.Hours.Take(24) : _weather.Hours.Where(h => h.At.Date == day.Date)).ToList();
            HoursTitle.Text = day == null ? L("as próximas 24 horas") : Name(day.Date);
            HoursList.ItemsSource = hours.Select((h, i) => new DayRow
            {
                Icon = WeatherIcon.Create(Clima.Kind(h.Code), 30, h.Night),
                Weekday = day == null && i == 0 ? L("agora") : h.At.ToString("HH:mm"),
                Description = Clima.Words(h.Code),
                Max = Clima.Short(h.Temp),
                Min = h.Rain >= 5 ? Math.Round(h.Rain) + "%" + (h.Millimetres >= 0.1 ? "  " + h.Millimetres.ToString("0.#") + " mm" : string.Empty) : string.Empty
            }).ToList();
        }

        private void Day_ItemClick(object sender, ItemClickEventArgs e)
        {
            DayRow row = e.ClickedItem as DayRow;
            if (row == null || _weather == null) return;
            ShowHours(row.Day.Date == _weather.Now.Date ? null : row.Day);
            Tabs.SelectedItem = HoursTab;
        }

        private void Chart_SizeChanged(object sender, SizeChangedEventArgs e) { if (e.NewSize.Width != e.PreviousSize.Width) Draw(); }

        // the temperature as a line, with its number every four hours, and the chance of rain as bars under it
        private void Draw()
        {
            Chart.Children.Clear();
            if (_weather == null || Chart.ActualWidth < 50) return;
            List<Hour> hours = _weather.Hours.Take(25).ToList();
            if (hours.Count < 3) return;
            double width = Chart.ActualWidth, step = (width - 24) / (hours.Count - 1), low = hours.Min(h => h.Temp), high = Math.Max(low + 4, hours.Max(h => h.Temp));
            Polyline line = new Polyline { Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            for (int i = 0; i < hours.Count; i++)
            {
                double x = 12 + i * step, y = 62 - (hours[i].Temp - low) / (high - low) * 40;
                line.Points.Add(new Windows.Foundation.Point(x, y));
                double rain = hours[i].Rain / 100 * 32;
                if (rain >= 1) Put(new Rectangle { Width = Math.Max(2, step - 3), Height = rain, Fill = new SolidColorBrush(Color.FromArgb(200, 0x4F, 0xC3, 0xF7)) }, x - (step - 3) / 2, 110 - rain);
                if (i % 4 != 0) continue;
                Put(Words(Clima.Short(hours[i].Temp), 14, Colors.White), x - 20, y - 23);
                Put(Words(hours[i].At.ToString("HH") + "h", 12, Color.FromArgb(217, 255, 255, 255)), x - 20, 113);
            }
            Chart.Children.Add(line);
        }

        private static TextBlock Words(string s, double size, Color c) { return new TextBlock { Text = s, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Width = 40, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(c) }; }
        private void Put(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); Chart.Children.Add(e); }

        // the official warnings: a failure here is said, because no warning on the screen must mean no warning
        private async Task WarningsAsync(Place p, int run)
        {
            List<Aviso> list = null;
            try { list = await Avisos.OfAsync(p); }
            catch (Exception ex) { Rocka.Falhas.Write("avisos", ex, null); }
            if (run != _run) return;
            WarningsHost.Children.Clear();
            if (list == null) { WarningsHost.Children.Add(new TextBlock { Text = L("Não consegui ver se há avisos do IPMA."), Style = (Style)Resources["Label"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) }); return; }
            foreach (Aviso a in list)
            {
                Color c = a.Level == "red" ? Color.FromArgb(255, 0xC6, 0x28, 0x28) : a.Level == "orange" ? Color.FromArgb(255, 0xEF, 0x8A, 0x00) : Color.FromArgb(255, 0xF2, 0xC8, 0x11);
                SolidColorBrush ink = new SolidColorBrush(a.Level == "red" ? Colors.White : Colors.Black);
                StackPanel s = new StackPanel();
                s.Children.Add(new TextBlock { Text = L(a.Level == "red" ? "Aviso vermelho" : a.Level == "orange" ? "Aviso laranja" : "Aviso amarelo") + ": " + L(a.What) + " (" + a.Where + ")", FontFamily = new FontFamily("Segoe UI"), FontWeight = Windows.UI.Text.FontWeights.SemiBold, FontSize = 16, Foreground = ink, TextWrapping = TextWrapping.Wrap });
                s.Children.Add(new TextBlock { Text = a.From.ToString("dd/MM HH:mm") + " – " + a.Until.ToString("dd/MM HH:mm"), FontFamily = new FontFamily("Segoe UI"), FontSize = 13, Foreground = ink });
                if (!string.IsNullOrWhiteSpace(a.Text)) s.Children.Add(new TextBlock { Text = a.Text, FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Foreground = ink, TextWrapping = TextWrapping.Wrap });
                WarningsHost.Children.Add(new Border { Background = new SolidColorBrush(c), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 10, 0, 0), Child = s });
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) { await LoadAsync(); }

        private async void Units_Click(object sender, RoutedEventArgs e)
        {
            Clima.Imperial = !Clima.Imperial;
            UnitsButton.Label = L(Clima.Imperial ? "usar °C e km/h" : "usar °F e mph");
            NowPanel.Visibility = Visibility.Collapsed;
            HoursList.ItemsSource = DaysList.ItemsSource = null;
            _weather = null;   // the one on the screen is in the other units
            await LoadAsync();
        }

        private void City_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(CityPage)); }
    }
}

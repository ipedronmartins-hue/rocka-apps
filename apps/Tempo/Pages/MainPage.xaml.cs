using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace Tempo
{
    public sealed class DayRow
    {
        public UIElement Icon { get; set; }
        public UIElement Meter { get; set; }
        public string Weekday { get; set; }
        public string Description { get; set; }
        public string Max { get; set; }
        public string Min { get; set; }
    }

    public sealed partial class MainPage : Page
    {
        private bool _loading;

        private void Thanks_Click(object sender, RoutedEventArgs e) { Rocka.Obrigado.Mostrar(); }

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            await LoadAsync();
        }

        // barra de chuva lisa: um traco claro com a parte cheia proporcional (no lugar dos pontos)
        private static UIElement RainBar(double percent, double width, double height)
        {
            double p = Math.Max(0, Math.Min(100, percent)) / 100.0;
            Grid g = new Grid { Width = width, Height = height, Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)) };
            Border fill = new Border { Width = Math.Max(2, width * p), Background = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Left };
            g.Children.Add(fill);
            return g;
        }

        private async Task LoadAsync()
        {
            if (_loading) return;
            _loading = true;
            System.Globalization.CultureInfo pt = new System.Globalization.CultureInfo("pt-PT");
            CityText.Text = Ipma.SelectedCityName.ToLowerInvariant();
            DateText.Text = DateTime.Now.ToString("dddd, d 'de' MMMM", pt);
            StatusText.Text = "a atualizar...";

            try
            {
                int city = Ipma.SelectedCity;
                Dictionary<int, string> types = await Ipma.TypesAsync();
                List<Day> days = await Ipma.ForecastAsync(city);
                if (days.Count == 0) throw new TempoException("O IPMA não devolveu previsão para esta cidade.");

                Day today = days[0];
                string todayDesc = TileService.Describe(types, today.Type);
                string kind = WeatherIcon.Kind(todayDesc);

                Root.Background = WeatherIcon.Sky(kind);
                IconHost.Content = WeatherIcon.Create(kind, 72);
                TempText.Text = TileService.Short(today.Max);
                DescText.Text = todayDesc;
                RangeText.Text = "máxima " + TileService.Short(today.Max) + "   ·   mínima " + TileService.Short(today.Min);
                RainLabel.Text = "PROBABILIDADE DE CHUVA  " + today.RainProb.ToString("0") + "%";
                RainHost.Content = RainBar(today.RainProb, 240, 5);
                DetailText.Text = string.IsNullOrEmpty(today.Wind) ? string.Empty : "vento " + today.Wind;

                DaysList.ItemsSource = days.Skip(1).Select(d =>
                {
                    string desc = TileService.Describe(types, d.Type);
                    return new DayRow
                    {
                        Icon = WeatherIcon.Create(WeatherIcon.Kind(desc), 40),
                        Meter = RainBar(d.RainProb, 120, 4),
                        Weekday = d.Date.ToString("dddd", pt),
                        Description = desc + "  ·  " + d.RainProb.ToString("0") + "%",
                        Max = TileService.Short(d.Max),
                        Min = TileService.Short(d.Min)
                    };
                }).ToList();

                StatusText.Text = Ipma.LastFromCache
                    ? "Sem rede: última previsão guardada."
                    : "IPMA · atualizado às " + DateTime.Now.ToString("HH:mm");
                Task tile = TileService.UpdateAsync(Ipma.SelectedCityName, days, types);
            }
            catch (TempoException ex)
            {
                StatusText.Text = Rocka.Falhas.Say(ex);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Falhou: " + Rocka.Falhas.Say(ex);
            }
            finally
            {
                _loading = false;
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await LoadAsync();
        }

        private void City_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(CityPage));
        }
    }
}

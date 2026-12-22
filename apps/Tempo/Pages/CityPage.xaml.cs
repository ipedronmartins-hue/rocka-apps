using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Tempo
{
    public sealed partial class CityPage : Page
    {
        private List<City> _all = new List<City>();

        public CityPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            StatusText.Text = "a carregar cidades...";
            try
            {
                _all = await Ipma.CitiesAsync();
                StatusText.Text = string.Empty;
                Show();
            }
            catch (TempoException ex)
            {
                StatusText.Text = Rocka.Falhas.Say(ex);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Falhou: " + Rocka.Falhas.Say(ex);
            }
        }

        private void Show()
        {
            string q = (SearchBox.Text ?? string.Empty).Trim().ToLowerInvariant();
            CityList.ItemsSource = _all.Where(c => q.Length == 0 || c.Name.ToLowerInvariant().Contains(q)).ToList();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            Show();
        }

        private void CityList_ItemClick(object sender, ItemClickEventArgs e)
        {
            City city = e.ClickedItem as City;
            if (city == null) return;
            Ipma.SelectedCity = city.Id;
            Ipma.SelectedCityName = city.Name;
            Rocka.Falhas.Leave(this);   // a pagina principal recarrega ao voltar
        }
    }
}

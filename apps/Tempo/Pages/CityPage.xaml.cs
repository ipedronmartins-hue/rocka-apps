using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Tempo
{
    public sealed partial class CityPage : Page
    {
        private bool _busy, _found;   // _found: the list is a search's, not the kept ones

        public CityPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e) { ShowKept(); }

        private void ShowKept()
        {
            _found = false;
            List<Place> all = Lugares.All();
            CityList.ItemsSource = all;
            StatusText.Text = Rocka.Lang.L(all.Count == 0 ? "Ainda não tens lugares guardados." : "Os teus lugares. Mantém o dedo num para o tirar.");
        }

        private async Task TryAsync(Func<Task> work)
        {
            if (_busy) return;
            _busy = true;
            HereButton.IsEnabled = false;
            StatusText.Text = Rocka.Lang.L("a procurar...");
            try { await work(); }
            catch (TempoException ex) { StatusText.Text = Rocka.Lang.L(ex.Message); }
            catch (Exception ex) { StatusText.Text = Rocka.Falhas.Say(ex); }
            _busy = false;
            HereButton.IsEnabled = true;
        }

        private async void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            string words = (SearchBox.Text ?? string.Empty).Trim();
            if (words.Length < 2) { ShowKept(); return; }
            CityList.Focus(FocusState.Programmatic);   // puts the keyboard away
            await TryAsync(async () =>
            {
                List<Place> list = await Lugares.SearchAsync(words);
                _found = true;
                CityList.ItemsSource = list;
                StatusText.Text = list.Count == 0 ? Rocka.Lang.L("Nenhuma terra com esse nome.") : string.Empty;
            });
        }

        private async void Here_Click(object sender, RoutedEventArgs e)
        {
            await TryAsync(async () =>
            {
                Place here = await Lugares.HereAsync();
                foreach (Place p in Lugares.All()) if (p.Here) Lugares.Remove(p);   // one "near me", the last
                Go(here);
            });
        }

        private void CityList_ItemClick(object sender, ItemClickEventArgs e) { Place p = e.ClickedItem as Place; if (p != null) Go(p); }

        private void Go(Place p)
        {
            Lugares.Choose(p);
            Rocka.Falhas.Leave(this);   // the main page loads again when it comes back
        }

        private void Row_Holding(object sender, HoldingRoutedEventArgs e) { if (e.HoldingState == Windows.UI.Input.HoldingState.Started) Menu(sender as FrameworkElement); e.Handled = true; }
        private void Row_RightTapped(object sender, RightTappedRoutedEventArgs e) { Menu(sender as FrameworkElement); e.Handled = true; }

        private void Menu(FrameworkElement row)
        {
            Place p = row?.DataContext as Place;
            if (p == null || _found) return;
            MenuFlyout m = new MenuFlyout();
            MenuFlyoutItem gone = new MenuFlyoutItem { Text = Rocka.Lang.L("tirar") };
            gone.Click += (s, e) => { Lugares.Remove(p); ShowKept(); };
            m.Items.Add(gone);
            m.ShowAt(row);
        }
    }
}

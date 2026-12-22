using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    // The communities joined, by name; a touch opens one.
    public sealed partial class CommunitiesPage : Page
    {
        public CommunitiesPage() { this.InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Enabled; }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            if (List.ItemsSource != null) return;
            Busy.Visibility = Visibility.Visible;
            try
            {
                var subs = await RApi.MySubsAsync();
                List.ItemsSource = subs;
                if (subs.Count == 0) Status.Text = "Ainda não aderiste a nenhuma comunidade. Procura uma na lupa da página inicial.";
            }
            catch (Exception ex) { PostView.Say = s => Status.Text = s; PostView.Failed(ex); }
            Busy.Visibility = Visibility.Collapsed;
        }

        private void List_ItemClick(object sender, ItemClickEventArgs e)
        {
            RSub s = e.ClickedItem as RSub;
            if (s != null) Frame.Navigate(typeof(SubPage), new SubArgs { Sub = s.Name });
        }
    }
}

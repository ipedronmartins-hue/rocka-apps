using System;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Zap.Host;

namespace Zap
{
    // the first page: the keys are read and the right page comes next; it never stays in the back stack
    public sealed partial class StartPage : Page
    {
        public StartPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Begin();
        }

        private async void Begin()
        {
            // already linked on an earlier run, with a kept list: straight to it (it loads the rest underneath)
            object paired = Windows.Storage.ApplicationData.Current.LocalSettings.Values["paired"];
            if (AppCore.Client == null && AppCore.StartError == null && paired is bool && (bool)paired
                && await Windows.Storage.ApplicationData.Current.LocalFolder.TryGetItemAsync("home-snapshot.json") != null)
            {
                Frame.Navigate(typeof(HomePage));
                Frame.BackStack.Clear();
                return;
            }
            Busy.Visibility = Visibility.Visible;
            Retry.Visibility = Visibility.Collapsed;
            Status.Text = string.Empty;
            await Task.Run(() => AppCore.StartAsync());
            ZapClient client = AppCore.Client;
            if (client == null)
            {
                Busy.Visibility = Visibility.Collapsed;
                Status.Text = "Não arrancou: " + (AppCore.StartError ?? "erro desconhecido");
                Retry.Visibility = Visibility.Visible;
                return;
            }
            Task register = Notify.RegisterAsync();
            Notify.SayLink(client);
            Windows.Storage.ApplicationData.Current.LocalSettings.Values["paired"] = client.IsPaired;
            if (client.IsPaired)
            {
                Task connect = Task.Run(() => client.ConnectIfNeededAsync());
                Frame.Navigate(typeof(HomePage));
            }
            else
            {
                Frame.Navigate(typeof(PairPage));
            }
            Frame.BackStack.Clear();
        }

        private void Retry_Click(object sender, RoutedEventArgs e)
        {
            AppCore.ResetStart();
            Begin();
        }
    }
}

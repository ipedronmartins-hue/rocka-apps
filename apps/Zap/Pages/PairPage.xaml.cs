using System;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.System.Display;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Zap.Host;

namespace Zap
{
    public sealed partial class PairPage : Page
    {
        private DisplayRequest _display;
        private string _shownQr;

        public PairPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            ZapClient client = AppCore.Client;
            client.PairedChanged += OnPaired;
            client.StatusChanged += OnStatus;
            client.QrChanged += OnQr;
            StatusText.Text = client.StatusText;
            if (client.LastQr != null) ShowQr(client.LastQr);
            else if (!client.IsPaired) QrButton_Click(null, null);   // o QR aparece sem ser preciso tocar
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client != null)
            {
                client.PairedChanged -= OnPaired;
                client.StatusChanged -= OnStatus;
                client.QrChanged -= OnQr;
            }
            ReleaseDisplay();
        }

        // ---- QR ----

        private async void QrButton_Click(object sender, RoutedEventArgs e)
        {
            QrButton.IsEnabled = false;
            StatusText.Text = "a ligar ao servidor...";
            try
            {
                await Task.Run(() => AppCore.Client.StartQrPairingAsync());
            }
            catch (Exception ex)
            {
                StatusText.Text = "Erro: " + ex.Message;
            }
            QrButton.IsEnabled = true;
        }

        private void OnQr(string qr)
        {
            IAsyncAction ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, delegate
            {
                ShowQr(qr);
            });
        }

        private void ShowQr(string qr)
        {
            if (string.Equals(qr, _shownQr, StringComparison.Ordinal)) return;
            try
            {
                Windows.UI.Xaml.Media.ImageSource image = QrImage.Create(qr);
                QrView.Source = image;
                QrFullView.Source = image;
                _shownQr = qr;
                QrFrame.Visibility = Visibility.Visible;
                QrHint.Visibility = Visibility.Visible;
                QrZoomHint.Visibility = Visibility.Visible;
                KeepScreenOn();
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("nao consegui desenhar o QR", ex);
                StatusText.Text = "Erro a desenhar o QR: " + ex.Message;
            }
        }

        private void QrFrame_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            QrFull.Visibility = Visibility.Visible;
        }

        private void QrFull_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            QrFull.Visibility = Visibility.Collapsed;
        }

        // enquanto o QR esta a vista o ecra nao se apaga
        private void KeepScreenOn()
        {
            if (_display != null) return;
            try
            {
                _display = new DisplayRequest();
                _display.RequestActive();
            }
            catch (Exception)
            {
                _display = null;
            }
        }

        private void ReleaseDisplay()
        {
            if (_display == null) return;
            try { _display.RequestRelease(); } catch (Exception) { }
            _display = null;
        }

        // ---- codigo ----

        private async void RequestButton_Click(object sender, RoutedEventArgs e)
        {
            RequestButton.IsEnabled = false;
            StatusText.Text = "a ligar ao servidor...";
            try
            {
                string phone = PhoneBox.Text;
                string code = await Task.Run(() => AppCore.Client.RequestPairingCodeAsync(phone));
                CodeText.Text = code.Length == 8 ? code.Substring(0, 4) + "-" + code.Substring(4) : code;
                CodePanel.Visibility = Visibility.Visible;
                StatusText.Text = AppCore.Client.StatusText;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Erro: " + ex.Message;
            }
            RequestButton.IsEnabled = true;
        }

        // ---- estado ----

        private void OnStatus()
        {
            IAsyncAction ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, delegate
            {
                StatusText.Text = AppCore.Client.StatusText;
            });
        }

        private void OnPaired()
        {
            IAsyncAction ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, delegate
            {
                if (AppCore.Client.IsPaired)
                {
                    Frame.Navigate(typeof(ChatsPage));
                    Frame.BackStack.Clear();
                }
            });
        }

        private void DiagButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(DiagPage));
        }
    }
}

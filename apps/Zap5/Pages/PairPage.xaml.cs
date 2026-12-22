using System;
using System.Threading.Tasks;
using Windows.System.Display;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;
using Zap.Host;

namespace Zap
{
    public sealed partial class PairPage : Page
    {
        private DisplayRequest _awake;
        private string _shown;

        public PairPage()
        {
            this.InitializeComponent();
        }

        private void Ui(Action a)
        {
            var ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => a());
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            ZapClient client = AppCore.Client;
            client.PairedChanged += OnPaired;
            client.StatusChanged += OnStatus;
            client.QrChanged += OnQr;
            App.BackHandler = CloseFull;
            try { _awake = new DisplayRequest(); _awake.RequestActive(); } catch (Exception) { _awake = null; }   // the screen stays on while the code is up
            Status.Text = client.StatusText ?? string.Empty;
            if (client.LastQr != null) ShowQr(client.LastQr);
            try { await Task.Run(() => client.StartQrPairingAsync()); }
            catch (Exception ex) { Status.Text = "Não liguei ao servidor: " + Rocka.Falhas.Say(ex); }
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
            App.BackHandler = null;
            try { if (_awake != null) _awake.RequestRelease(); } catch (Exception) { }
            _awake = null;
        }

        private bool CloseFull()
        {
            if (QrFull.Visibility != Visibility.Visible) return false;
            QrFull.Visibility = Visibility.Collapsed;
            return true;
        }

        private void OnQr(string qr) { Ui(() => ShowQr(qr)); }

        private void OnStatus() { Ui(() => { ZapClient c = AppCore.Client; if (c != null) Status.Text = c.StatusText ?? string.Empty; }); }

        private void OnPaired()
        {
            Ui(() =>
            {
                ZapClient c = AppCore.Client;
                if (c == null || !c.IsPaired) return;
                Frame.Navigate(typeof(HomePage));
                Frame.BackStack.Clear();
            });
        }

        private void ShowQr(string qr)
        {
            if (qr == _shown) return;
            try
            {
                Windows.UI.Xaml.Media.ImageSource image = QrImage.Create(qr);
                QrView.Source = image;
                QrFullView.Source = image;
                QrBusy.IsActive = false;
                _shown = qr;
            }
            catch (Exception ex) { Status.Text = "Não desenhei o código: " + Rocka.Falhas.Say(ex); }
        }

        private void Qr_Tapped(object sender, TappedRoutedEventArgs e) { if (_shown != null) QrFull.Visibility = Visibility.Visible; }

        private void QrFull_Tapped(object sender, TappedRoutedEventArgs e) { QrFull.Visibility = Visibility.Collapsed; }

        private async void Code_Click(object sender, RoutedEventArgs e)
        {
            string jid = Zap.Ui.JidFromNumber(Number.Text);
            if (jid == null) { Status.Text = "Escreve o número completo, com o indicativo."; return; }
            string number = jid.Substring(0, jid.IndexOf('@'));
            CodeButton.IsEnabled = false;
            Code.Text = string.Empty;
            Status.Text = "a pedir o código...";
            try
            {
                string code = await Task.Run(() => AppCore.Client.RequestPairingCodeAsync(number));
                Code.Text = code != null && code.Length == 8 ? code.Substring(0, 4) + "-" + code.Substring(4) : (code ?? string.Empty);
                Status.Text = "Escreve este código no telemóvel principal.";
            }
            catch (Exception ex) { Status.Text = "Não consegui o código: " + Rocka.Falhas.Say(ex); }
            CodeButton.IsEnabled = true;
        }
    }
}

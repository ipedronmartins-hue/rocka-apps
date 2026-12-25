using System;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Camara
{
    // One button: it turns the camera on, then takes the same picture in several ways and writes down what the camera allows.
    public sealed partial class ProvaPage : Page, ISai
    {
        private Prova _prova;
        private bool _busy;

        private const string Start = "Tira a mesma fotografia de várias maneiras, para vermos o que estraga a imagem neste telemóvel.\n\n" +
            "1. Escolhe um sítio dentro de casa, com luz normal e coisas com pormenor: livros, tecido, letras.\n" +
            "2. Encosta o telemóvel a algo firme, a um ou dois metros.\n" +
            "3. Toca no botão e não lhe mexas até acabar. Demora cerca de um minuto.\n\n" +
            "As fotografias ficam só no telemóvel, em Imagens > Prova da camara.";

        public ProvaPage()
        {
            this.InitializeComponent();
            Text.Text = Start;
        }

        protected override async void OnNavigatedFrom(Windows.UI.Xaml.Navigation.NavigationEventArgs e) { try { await LeaveAsync(); } catch (Exception) { } }

        /// <summary>The app leaves the screen.</summary>
        public async Task LeaveAsync()
        {
            Prova p = _prova;
            _prova = null;
            View.Visibility = Visibility.Collapsed;
            Go.Content = "ligar a câmara";
            if (p != null) await p.CloseAsync(View);
        }

        private void Tell(string t)
        {
            var go = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { Text.Text = t; Scroll.UpdateLayout(); Scroll.ChangeView(null, Scroll.ScrollableHeight, null, true); });
        }

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            _busy = true;
            Go.IsEnabled = false;
            Busy.Visibility = Visibility.Visible;
            Windows.System.Display.DisplayRequest awake = new Windows.System.Display.DisplayRequest();
            bool held = false;
            Prova p = _prova;
            try
            {
                try { awake.RequestActive(); held = true; } catch (Exception) { }
                if (p == null)
                {
                    p = _prova = new Prova(Tell);
                    await p.OpenAsync(View);
                    if (_prova != p) return;   // left meanwhile
                    View.Visibility = Visibility.Visible;
                    Go.Content = "tirar as fotografias";
                }
                else
                {
                    Text.Text = string.Empty;
                    await p.RunAsync();
                    Go.Content = "repetir";
                }
            }
            catch (UnauthorizedAccessException) { await LeaveAsync(); Text.Text = "A câmara está fechada a esta app. Abre Definições > Privacidade > Câmara, liga \"Mi Câmara\" e volta aqui."; }
            catch (Exception ex) { bool gone = _prova != p; string said = Text.Text; await LeaveAsync(); Text.Text = said + "\n\n" + (gone ? "A prova parou porque a app saiu do ecrã. Liga a câmara outra vez." : "A câmara não respondeu: " + ex.Message.Trim() + " (0x" + ex.HResult.ToString("X8") + ")"); }
            finally
            {
                if (held) try { awake.RequestRelease(); } catch (Exception) { }
                Busy.Visibility = Visibility.Collapsed;
                Go.IsEnabled = true;
                _busy = false;
            }
        }
    }
}

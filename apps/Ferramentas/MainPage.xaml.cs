using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Lights;
using Windows.UI.Core;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Ferramentas
{
    /// <summary>The phone's state, a converter, a compass with a level, and the numbers that may not call. Each in its own file.</summary>
    public sealed partial class MainPage : Page
    {
        private readonly Rocka.Lanterna _lamp = new Rocka.Lanterna();
        internal static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        internal static CultureInfo Cult { get { return Rocka.Lingua.Culture; } }
#if DEBUG
        internal static bool Demo { get { return Rocka.Ui.Retratos.On; } }
#else
        internal const bool Demo = false;
#endif

        public MainPage()
        {
            this.InitializeComponent();
            Head.AppName = T("Ferramentas", "Tools"); LampButton.Label = T("lanterna", "torch"); AgainButton.Label = T("ver outra vez", "check again"); LookButton.Label = T("aspeto e agradecimentos", "look and thanks");
            PhoneTab.Header = T("telemóvel", "phone"); ConvertTab.Header = T("converter", "convert"); MeasureTab.Header = T("medir", "measure"); CallsTab.Header = T("chamadas", "calls");
            StartConvert(); StartCalls();
            Window.Current.VisibilityChanged += (s, e) => { if (e.Visible) Tab(); else { StopSensors(); LampOff(); } };
            _lamp.Apagou = () => LampButton.IsChecked = false;
            Application.Current.Suspending += async (s, e) => { var d = e.SuspendingOperation.GetDeferral(); try { LampOff(); await System.Threading.Tasks.Task.WhenAny(_lamp.Fechada, System.Threading.Tasks.Task.Delay(3000)); } catch (Exception) { } finally { d.Complete(); } };   // the light belongs to whoever is on the screen, and so does the camera
        }

        protected override void OnNavigatedTo(NavigationEventArgs e) { Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = Windows.Graphics.Display.DisplayOrientations.Portrait; }

        private void Tabs_Changed(object sender, SelectionChangedEventArgs e) { Tab(); }

        private void Tab()
        {
            object at = Tabs.SelectedItem; if (at != MeasureTab) StopSensors();
            AgainButton.IsEnabled = at == PhoneTab || at == ConvertTab;
            if (at == PhoneTab) LoadFacts(); else if (at == ConvertTab) LoadMoney(false); else if (at == MeasureTab) StartSensors(); else if (at == CallsTab) ShowCalls();
        }

        private void Again_Click(object sender, RoutedEventArgs e) { if (Tabs.SelectedItem == ConvertTab) LoadMoney(true); else LoadFacts(); }
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
        private static async Task SayAsync(string what) { try { await new MessageDialog(what).ShowAsync(); } catch (Exception) { } }

        // ---- the light ----

        // the same as the Trinco's (Common/Lanterna.cs): the phone's lamp, or the light of the camera when apps are not given the lamp
        private async void Lamp_Click(object sender, RoutedEventArgs e)
        {
            Rocka.Lanterna.Fim f = await _lamp.MudarAsync((Panel)Content); if (_lamp.Acesa && !Window.Current.Visible) _lamp.Apagar(); LampButton.IsChecked = _lamp.Acesa; if (!Window.Current.Visible) return;
            if (f == Rocka.Lanterna.Fim.SemLuz) await SayAsync(T("O sistema deste telemóvel não mostra a luz às apps. A lanterna do próprio Windows está no centro de ações.", "This phone's system does not show its light to apps. Windows' own torch is in the action centre."));
            else if (f == Rocka.Lanterna.Fim.SemLicenca) await SayAsync(T("A luz é a da câmara: dá licença à câmara nas Definições, Privacidade.", "The light is the camera's: allow the camera in Settings, Privacy."));
            else if (f == Rocka.Lanterna.Fim.Falhou) await SayAsync(T("A lanterna não acendeu.", "The torch did not light."));
        }

        private void LampOff() { _lamp.Apagar(); LampButton.IsChecked = false; }
    }
}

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
        private Lamp _lamp; private bool _lampBusy;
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
            Application.Current.Suspending += (s, e) => LampOff();   // the light belongs to whoever is on the screen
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

        private async void Lamp_Click(object sender, RoutedEventArgs e)
        {
            if (_lampBusy) { LampButton.IsChecked = _lamp != null; return; }
            if (LampButton.IsChecked != true) { LampOff(); return; }
            _lampBusy = true; string say = null;
            try
            {
                Lamp l = await Lamp.GetDefaultAsync();
                if (l == null) say = T("O sistema deste telemóvel não mostra a luz às apps. A lanterna do próprio Windows está no centro de ações.", "This phone's system does not show its light to apps. Windows' own torch is in the action centre.");
                else if (!Window.Current.Visible) l.Dispose();
                else { _lamp = l; l.IsEnabled = true; }
            }
            catch (Exception ex) { LampOff(); say = Rocka.Falhas.Say(ex); }
            finally { _lampBusy = false; LampButton.IsChecked = _lamp != null; }
            if (say != null) await SayAsync(say);
        }

        private void LampOff() { Lamp l = _lamp; _lamp = null; if (l != null) try { l.IsEnabled = false; l.Dispose(); } catch (Exception) { } if (Dispatcher.HasThreadAccess) LampButton.IsChecked = false; }
    }
}

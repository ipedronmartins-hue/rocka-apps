using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Casa
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the look every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            this.Suspending += async (s, e) => { var d = e.SuspendingOperation.GetDeferral(); try { Contar(0); MainPage m = Pagina(); if (m != null) await m.DormirAsync(); } catch (Exception) { } finally { d.Complete(); } };
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        /// <summary>The home fell three times in a row while it opened: this time it opens without what may be the cause (docs/shell-plano.md, rule 5).</summary>
        internal static bool Simples { get; private set; }
        private static void Contar(int n) { try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["arranques"] = n; } catch (Exception) { } }
        private static async void Arrancar()
        {
            object n = null; try { n = Windows.Storage.ApplicationData.Current.LocalSettings.Values["arranques"]; } catch (Exception) { }
            int before = n is int ? (int)n : 0; Simples = before >= 3; Contar(before + 1); await Task.Delay(10000); Contar(0);
        }
        private static MainPage Pagina() { Frame f = Window.Current == null ? null : Window.Current.Content as Frame; return f == null ? null : f.Content as MainPage; }

        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            Show(string.IsNullOrEmpty(e.Arguments));
            // a tile the Casa left on Windows' start screen: the app it stands for opens at once
            if (string.IsNullOrEmpty(e.Arguments)) return;
            string said; await AtivaAsync();   // Windows refuses to open another app from one that is not in front yet
            Coisa c = Coisas.De(e.Arguments); if (c == null && e.Arguments[0] == '@') c = await Instaladas.AcharAsync(e.Arguments);
            said = c == null ? Rocka.Lingua.T("Essa app já não está no telemóvel.", "That app is no longer on the phone.") : await Coisas.AbrirAsync(c);
            if (said.Length == 0) return;
            Frame root = (Frame)Window.Current.Content; while (!(root.Content is MainPage) && root.CanGoBack) root.GoBack();
            MainPage m = root.Content as MainPage; if (m != null) m.Tell(said);
        }
        protected override void OnActivated(IActivatedEventArgs args) { Show(true); }

        private static bool _active;
        private static async Task AtivaAsync() { for (int i = 0; i < 20 && !_active; i++) await Task.Delay(100); }

        private void Show(bool home)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                Arrancar(); root = new Frame(); Window.Current.Content = root; Window.Current.Activated += (s, a) => _active = a.WindowActivationState != Windows.UI.Core.CoreWindowActivationState.Deactivated;
                Rocka.Ui.Aparencia.Ligar(root); root.ContentTransitions = new Windows.UI.Xaml.Media.Animation.TransitionCollection { new Windows.UI.Xaml.Media.Animation.NavigationThemeTransition { DefaultNavigationTransitionInfo = new Windows.UI.Xaml.Media.Animation.DrillInNavigationTransitionInfo() } };
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) => { if (root.CanGoBack) { a.Handled = true; root.GoBack(); } else if (root.Content is MainPage) { a.Handled = true; ((MainPage)root.Content).Inicio(); } };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage)); else if (home) { while (!(root.Content is MainPage) && root.CanGoBack) root.GoBack(); MainPage m = root.Content as MainPage; if (m != null) try { m.AoInicio(); } catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "home"); } }
            Window.Current.Activate();
        }
    }
}

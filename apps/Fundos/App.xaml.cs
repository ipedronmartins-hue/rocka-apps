using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Fundos
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the look every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Show(); }
        protected override void OnActivated(IActivatedEventArgs args) { Show(); }

        private void Show()
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame(); Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) => { if (AjustarPage.Ocupada) { a.Handled = true; return; } if (root.CanGoBack) { a.Handled = true; root.GoBack(); } };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate();
        }
    }
}

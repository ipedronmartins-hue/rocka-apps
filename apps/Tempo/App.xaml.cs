using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Tempo
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the 1709 look: the theme and the picture every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnBackgroundActivated(Windows.ApplicationModel.Activation.BackgroundActivatedEventArgs args)
        {
            base.OnBackgroundActivated(args);
            Rocka.Copia.Serve(args, MinhaCopia.Make);   // the backup, asked by the Cortana
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Show(e.Arguments); }

        // rocka-tempo: opens the app; rocka-tempo:?lugar=<words> shows that place (and keeps it)
        protected override void OnActivated(IActivatedEventArgs args)
        {
            Show(string.Empty);
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            if (p == null || !p.Uri.Query.StartsWith("?lugar=", StringComparison.OrdinalIgnoreCase)) return;
            Frame root = Window.Current.Content as Frame;
            while (root.CanGoBack) root.GoBack();
            (root.Content as MainPage)?.Ask(Uri.UnescapeDataString(p.Uri.Query.Substring(7).Replace('+', ' ')));
        }

        private void Show(string arguments)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                root.ContentTransitions = new TransitionCollection { new NavigationThemeTransition() };
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            if (root.Content == null) root.Navigate(typeof(MainPage), arguments);
            Window.Current.Activate();
        }

        // o botao de recuar do telemovel volta uma pagina; so na pagina inicial deixa sair da app
        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root != null && root.CanGoBack)
            {
                root.GoBack();
                e.Handled = true;
            }
        }

    }
}

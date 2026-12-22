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

        protected override void OnActivated(IActivatedEventArgs args) { Show(string.Empty); }   // rocka-tempo:, from the Cortana

        private void Show(string arguments)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                root.ContentTransitions = new TransitionCollection { new NavigationThemeTransition() };
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            bool demo = Shots.Wrap(root);
            if (root.Content == null) root.Navigate(typeof(MainPage), arguments);
            Window.Current.Activate();
            if (demo) Tour(root);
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


        private async void Tour(Frame root)
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(9000);
                await Shots.ShotAsync("01-principal");
            }
            catch (Exception) { }
            await Shots.DoneAsync();
        }
    }
}

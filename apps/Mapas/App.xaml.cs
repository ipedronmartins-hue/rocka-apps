using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Mapas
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

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    if (root.CanGoBack) { root.GoBack(); a.Handled = true; }
                };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate();
        }

        // a geo: link from another app (a contact's address, a shared place)
        protected override void OnActivated(IActivatedEventArgs args)
        {
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
            }
            string link = p != null && p.Uri.Scheme != "rocka-mapas" ? Rocka.Enderecos.Mapa(p.Uri.OriginalString) : string.Empty;
            if (root.Content == null) root.Navigate(typeof(MainPage), link);
            else if (!string.IsNullOrEmpty(link)) (root.Content as MainPage)?.OpenLink(link);
            Window.Current.Activate();
        }
    }
}

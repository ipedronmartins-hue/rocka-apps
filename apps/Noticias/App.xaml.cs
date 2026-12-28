using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Noticias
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
            if (Rocka.Atualiza.Serve(args, Renovar.TudoAsync)) return;
            Rocka.Copia.Serve(args, MinhaCopia.Make);   // the backup, asked by the Cortana
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Start(e.Arguments); }

        // rocka-noticias: opens the app; ?jogos, ?desporto or ?noticias opens that list (the Cortana and the lock screen use it)
        protected override void OnActivated(IActivatedEventArgs args)
        {
            string tab = null;
            if (args.Kind == ActivationKind.Protocol)
            {
                string q = (((ProtocolActivatedEventArgs)args).Uri.Query ?? string.Empty).TrimStart('?').ToLowerInvariant();
                int amp = q.IndexOf('&');
                tab = amp >= 0 ? q.Substring(0, amp) : q;
            }
            Start(tab);
        }

        private void Start(string tab)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Frame frame = root;
                Windows.UI.Core.SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    if (a.Handled || !frame.CanGoBack) return;
                    a.Handled = true;
                    frame.GoBack();
                };
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                Rocka.Lang.Attach(root);
            }
            MainPage page = root.Content as MainPage;
            // opened again over a story: the story stays, unless a list was asked for
            if (page == null && root.Content != null && !string.IsNullOrEmpty(tab))
            {
                while (root.CanGoBack) root.GoBack();
                page = root.Content as MainPage;
            }
            if (root.Content == null) root.Navigate(typeof(MainPage), tab);
            else if (page != null && !string.IsNullOrEmpty(tab)) page.Open(tab);
            Window.Current.Activate();
        }
    }
}

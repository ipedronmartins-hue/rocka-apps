using System;
using System.Linq;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Contactos
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the look every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            this.Suspending += async (s, e) =>
            {
                // a copy going on stops here, with what it did noted
                var wait = e.SuspendingOperation.GetDeferral();
                try { MainPage page = (Window.Current.Content as Frame)?.Content as MainPage; if (page != null) await page.HoldAsync(); } catch (Exception) { }
                wait.Complete();
            };
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Show(null); }

        // rocka-contactos:, or back from Google's page, in Metro
        protected override void OnActivated(IActivatedEventArgs args)
        {
            Show(null);
            Rocka.EntrarGoogle.Voltou(args, () => { MainPage page = (Window.Current.Content as Frame)?.Content as MainPage; if (page != null) { var go = page.GoOnAsync(); } });
        }

        // a .vcf touched in the file manager or in a message
        protected override void OnFileActivated(FileActivatedEventArgs args) { Show(args.Files.OfType<StorageFile>().FirstOrDefault()); }

        private void Show(StorageFile file)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    MainPage page = root.Content as MainPage;
                    if (page != null && page.Back()) a.Handled = true;
                };
            }
            MainPage now = root.Content as MainPage;
            if (now == null) root.Navigate(typeof(MainPage), file);
            else if (file != null) now.Open(file);
            Window.Current.Activate();
        }
    }
}

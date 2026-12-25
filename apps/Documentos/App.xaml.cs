using System;
using System.Linq;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Documentos
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the look every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += (s, e) => Rocka.Ui.Aparencia.Retomar();
            // the place where a document was left is kept as it is read; here it goes to the disk
            this.Suspending += (s, e) => { object page = (Window.Current.Content as Frame)?.Content; (page as PdfPage)?.Marcar(); (page as TextoPage)?.Marcar(); };
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Show(); }
        protected override void OnActivated(IActivatedEventArgs args) { Show(); }

        // a document touched in the mail, in the browser or in the phone's files
        protected override async void OnFileActivated(FileActivatedEventArgs args)
        {
            Frame root = Show(); StorageFile f = args.Files.OfType<StorageFile>().FirstOrDefault();
            if (f != null) await MainPage.AbrirAsync(root, f, null);
        }

        private Frame Show()
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame(); Window.Current.Content = root;
                Rocka.Ui.Aparencia.Ligar(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    IVolta page = root.Content as IVolta;
                    if (page != null && page.Back()) a.Handled = true;
                    else if (root.CanGoBack) { a.Handled = true; root.GoBack(); }
                };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate(); return root;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Passar
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // the look every app shares (docs/design-w10m-plano.md); set here, before the first window
            Rocka.Ui.Aparencia.Arrancar(this, null);
            this.Resuming += async (s, e) => { Rocka.Ui.Aparencia.Retomar(); MainPage page = MainPage.Dona; if (page != null) await page.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () => await page.StartAsync()); };   // this event does not come on the screen's thread
            this.Suspending += async (s, e) =>
            {
                // the door closes when the app leaves the screen: what was on its way stops, and says so
                var wait = e.SuspendingOperation.GetDeferral();
                try { MainPage page = MainPage.Dona; if (page != null) await page.HoldAsync(); } catch (Exception) { }
                wait.Complete();
            };
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { Show(); }
        protected override void OnActivated(IActivatedEventArgs args) { Show(); }   // rocka-passar:

        private void Show()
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
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate();
        }

        // files another app shares: a window of their own, that ends when they are sent
        protected override async void OnShareTargetActivated(ShareTargetActivatedEventArgs args)
        {
            Frame root = new Frame { RequestedTheme = Rocka.Ui.Aparencia.TemaDoElemento };
            Window.Current.Content = root;
            Window.Current.Activate();
            List<StorageFile> files = new List<StorageFile>();
            string wrong = null;
            try { files = (await args.ShareOperation.Data.GetStorageItemsAsync()).OfType<StorageFile>().ToList(); } catch (Exception ex) { wrong = Rocka.Falhas.Say(ex); }
            if (files.Count == 0 && wrong == null) wrong = Rocka.Lingua.T("Não veio nenhum ficheiro.", "No file came.");
            root.Navigate(typeof(MainPage), new Partilha { Operacao = args.ShareOperation, Ficheiros = files, Erro = wrong });
        }
    }

    /// <summary>What another app shares with this one.</summary>
    internal sealed class Partilha { public Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation Operacao; public List<StorageFile> Ficheiros; public string Erro; }
}

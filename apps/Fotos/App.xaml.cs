using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Fotos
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

        protected override void OnActivated(IActivatedEventArgs args) { Show(string.Empty); }   // rocka-fotos:, from the Cortana

        // a picture opened from another app (the files, a message): the viewer, over the main page
        protected override void OnFileActivated(FileActivatedEventArgs args)
        {
            Show(string.Empty);
            System.Collections.ObjectModel.ObservableCollection<PhotoItem> list = new System.Collections.ObjectModel.ObservableCollection<PhotoItem>();
            foreach (Windows.Storage.IStorageItem i in args.Files) { Windows.Storage.StorageFile f = i as Windows.Storage.StorageFile; if (f != null) list.Add(new PhotoItem(f)); }
            if (list.Count > 0) Abrir(list);
        }

        private static async void Abrir(System.Collections.ObjectModel.ObservableCollection<PhotoItem> list)
        {
            await System.Threading.Tasks.Task.Delay(100);   // the first page is still opening: a second navigation now would be ignored
            Frame root = Window.Current.Content as Frame; if (root == null) return;
            while ((root.Content is ViewerPage || root.Content is VideoPage) && root.CanGoBack) root.GoBack();   // its pictures are let go before the new ones come in
            for (int i = root.BackStack.Count - 1; i >= 0; i--) if (root.BackStack[i].SourcePageType == typeof(ViewerPage)) root.BackStack.RemoveAt(i);   // it would show the new pictures
            ViewerPage.Items = list; ViewerPage.Start = 0;
            if (list.Count == 1 && list[0].IsVideo) { VideoPage.Next = list[0].File; root.Navigate(typeof(VideoPage)); }
            else root.Navigate(typeof(ViewerPage));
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
            bool demo = Shots.Wrap(root);
            if (root.Content == null) root.Navigate(typeof(MainPage), arguments);
            Window.Current.Activate();
            if (demo) Tour(root);
        }

        // the phone's back button goes back one page; only on the first page it leaves the app
        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root != null && root.CanGoBack)
            {
                root.GoBack();
                e.Handled = true;
            }
        }


        // development tour: the main page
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

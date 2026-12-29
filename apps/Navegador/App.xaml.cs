using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Navegador
{
    public sealed partial class App : Application
    {
        public App()
        {
            Browser.UsePhoneLanguage();
            this.InitializeComponent();
            this.RequestedTheme = Browser.ReadDark() ? ApplicationTheme.Dark : ApplicationTheme.Light;   // only here can it be set
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnBackgroundActivated(Windows.ApplicationModel.Activation.BackgroundActivatedEventArgs args)
        {
            base.OnBackgroundActivated(args);
            Rocka.Copia.Serve(args, MinhaCopia.Make);   // the backup, asked by the Cortana
        }

        // a tile pinned from the browser launches with its address as the argument
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            string arg = e.Arguments ?? string.Empty;
            Browser.ClosedByPhone = e.PreviousExecutionState == ApplicationExecutionState.Terminated;
            Open(arg.StartsWith("app:", StringComparison.Ordinal) ? string.Empty : arg);   // tiles of 5.0's other interface: just the browser
        }

        // a page kept as a file: copied to the app's own folder, the only place the engine can read
        protected override async void OnFileActivated(FileActivatedEventArgs args)
        {
            string url = string.Empty;
            try
            {
                Windows.Storage.StorageFile f = args.Files.Count > 0 ? args.Files[0] as Windows.Storage.StorageFile : null;
                if (f != null) url = new Uri((await f.CopyAsync(Windows.Storage.ApplicationData.Current.TemporaryFolder, "pagina" + f.FileType, Windows.Storage.NameCollisionOption.GenerateUniqueName)).Path).AbsoluteUri;
            }
            catch (Exception ex) { Log.Write("ficheiro: " + ex.Message); }
            Open(url);
        }

        // the phone's default browser gets http and https links here
        protected override void OnActivated(IActivatedEventArgs args)
        {
            ProtocolActivatedEventArgs p = args as ProtocolActivatedEventArgs;
            Open(p != null ? p.Uri.AbsoluteUri : string.Empty);
        }

        /// <summary>A site's own package turns what it was asked for into a page of its site (SiteReddit/Entrada.cs); in the others this is nothing.</summary>
        static partial void SiteAddress(ref string url);

        private static void Open(string url)
        {
            SiteAddress(ref url);
            MainPage.SignInAsked(url);
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                Rocka.Lang.Attach(root);
            }
            if (root.Content == null) root.Navigate(typeof(MainPage), url);
            else if (url.Length > 0) (root.Content as MainPage)?.OpenFromTile(url);
            Window.Current.Activate();
        }
    }
}

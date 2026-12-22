using System;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Clipe
{
    /// <summary>
    /// Clipe: photos and short videos for the social apps, made on the phone and kept on it (Pictures\Clipe, Videos\Clipe).
    /// Two tabs: "foto" (shape, filter, light, words; MainPage.Photo.cs) and "vídeo" (parts in a row, shape, filter, title,
    /// music and the owner's voice; MainPage.Video.cs). Nothing goes to the network.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        // the names, in the order Clipe.Efeitos.Look numbers them
        internal static readonly string[] FilterNames = { "nenhum", "vivo", "quente", "frio", "preto e branco", "sépia", "desbotado", "contraste", "vinheta", "nítido", "retro" };

        private StorageFile _shareFile;   // the last photo or video saved, for "partilhar"
        private bool _busy;

        private void Thanks_Click(object sender, RoutedEventArgs e) { Rocka.Obrigado.Mostrar(); }

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            SetUpPhoto();
            SetUpVideo();
        }

        private bool _askedPhoto;

        public void Open(bool video) { _askedPhoto = !video; Tabs.SelectedItem = video ? VideoTab : PhotoTab; }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            DataTransferManager.GetForCurrentView().DataRequested += OnShare;
            await RestoreDraftAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            DataTransferManager.GetForCurrentView().DataRequested -= OnShare;
        }

        internal static string L(string pt) { return Rocka.Lang.L(pt); }

        private void Fill(ComboBox box, string[] items, int selected)
        {
            foreach (string s in items) box.Items.Add(L(s));
            box.SelectedIndex = selected;
        }

        // ---- share ----

        private void OnShare(DataTransferManager sender, DataRequestedEventArgs args)
        {
            if (_shareFile == null) { args.Request.FailWithDisplayText(L("Guarda primeiro.")); return; }
            args.Request.Data.Properties.Title = "Clipe";
            args.Request.Data.SetStorageItems(new IStorageItem[] { _shareFile });
        }

        private void SharePhoto_Click(object sender, RoutedEventArgs e) { if (_shareFile != null) DataTransferManager.ShowShareUI(); }
        private void Share_Click(object sender, RoutedEventArgs e) { if (_shareFile != null) DataTransferManager.ShowShareUI(); }
    }
}

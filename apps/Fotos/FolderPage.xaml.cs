using System;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Fotos
{
    // The pictures of one folder (the folder is passed through Current).
    public sealed partial class FolderPage : Page
    {
        public static FolderItem Current;

        private readonly double _cell = Library.Cell();
        private PhotoCollection _photos;

        public FolderPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            if (Current == null) return;
            Rocka.Lang.SetSkip(TitleText, true);   // the name a person gave
            TitleText.Text = Current.Name;
            try
            {
                _photos = new PhotoCollection(await Library.OpenAsync(Current.Folder, true));
                Grid.ItemsSource = _photos;
                await _photos.LoadMoreItemsAsync(60);
                StatusText.Text = _photos.Count == 0 ? "Esta pasta não tem fotografias." : string.Empty;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não consegui ler a pasta: " + Rocka.Falhas.Say(ex);
            }
        }

        private void Grid_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Library.OnContainerChanging(sender, args, _cell);
        }

        private void Grid_Click(object sender, ItemClickEventArgs e)
        {
            PhotoItem item = e.ClickedItem as PhotoItem;
            if (item == null || _photos == null) return;
            ViewerPage.Items = _photos;
            ViewerPage.Start = _photos.IndexOf(item);
            Frame.Navigate(typeof(ViewerPage));
        }
    }
}

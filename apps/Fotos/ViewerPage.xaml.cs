using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Fotos
{
    // Full-screen viewer: swipe between pictures, pinch to zoom. Only the current picture and its neighbours stay in memory.
    public sealed partial class ViewerPage : Page
    {
        public static IList<PhotoItem> Items;
        public static int Start;

        public ViewerPage()
        {
            this.InitializeComponent();
            SizeChanged += (s, e) => { if (Items != null) foreach (PhotoItem p in Items) p.Resized(); };   // turned, or back from a video lying down
        }

        private PhotoItem Current { get { return Flip.SelectedItem as PhotoItem; } }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Flip.ItemsSource = Items;
            if (Items != null && Start >= 0 && Start < Items.Count) Flip.SelectedIndex = Start;
            DataTransferManager.GetForCurrentView().DataRequested += OnShareRequested;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            DataTransferManager.GetForCurrentView().DataRequested -= OnShareRequested;
            if (Items != null) foreach (PhotoItem p in Items) p.ReleaseFull();
        }

        private async void Flip_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int i = Flip.SelectedIndex;
            if (Items == null || i < 0) return;

            // current and neighbours loaded, the rest released
            for (int k = 0; k < Items.Count; k++)
            {
                if (Math.Abs(k - i) <= 1) { var t = Items[k].EnsureFullAsync(); }
                else if (Math.Abs(k - i) > 2) Items[k].ReleaseFull();
            }

            // near the end of a long list, load the next page
            PhotoCollection more = Items as PhotoCollection;
            if (more != null && more.HasMoreItems && i >= Items.Count - 4)
            {
                try { await more.LoadMoreItemsAsync(60); } catch (Exception) { }
            }

            PhotoItem p = Current;
            if (p != null) FavButton.Icon = new SymbolIcon(Favs.Has(p.File.Path) ? Symbol.SolidStar : Symbol.OutlineStar);
            StatusText.Text = Items.Count > 1 ? (i + 1) + " / " + Items.Count : string.Empty;
        }

        private async void Fav_Click(object sender, RoutedEventArgs e)
        {
            PhotoItem p = Current;
            if (p == null) return;
            try
            {
                bool now = await Favs.ToggleAsync(p.File.Path);
                FavButton.Icon = new SymbolIcon(now ? Symbol.SolidStar : Symbol.OutlineStar);
            }
            catch (Exception ex) { StatusText.Text = Rocka.Falhas.Say(ex); }
        }

        private void Share_Click(object sender, RoutedEventArgs e)
        {
            DataTransferManager.ShowShareUI();
        }

        private void OnShareRequested(DataTransferManager sender, DataRequestedEventArgs args)
        {
            PhotoItem p = Current;
            if (p == null) { args.Request.FailWithDisplayText("Nada para partilhar."); return; }
            args.Request.Data.Properties.Title = p.Name;
            args.Request.Data.SetStorageItems(new IStorageItem[] { p.File });
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            PhotoItem p = Current;
            if (p == null) return;
            MessageDialog dialog = new MessageDialog(Rocka.Lang.L(p.IsVideo ? "Este vídeo é apagado do telemóvel:" : "Esta fotografia é apagada do telemóvel:") + "\n" + p.Name, Rocka.Lang.L("Apagar?"));
            dialog.Commands.Add(new UICommand(Rocka.Lang.L("apagar"), null, true));
            dialog.Commands.Add(new UICommand(Rocka.Lang.L("cancelar"), null, false));
            dialog.DefaultCommandIndex = 1;
            dialog.CancelCommandIndex = 1;
            IUICommand choice = await dialog.ShowAsync();
            if (choice == null || !(bool)choice.Id) return;

            try
            {
                await p.File.DeleteAsync();
                await Favs.RemoveAsync(p.File.Path);
                await Albums.RemoveEverywhereAsync(p.File.Path);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não consegui apagar: " + Rocka.Falhas.Say(ex);
                return;
            }

            int i = Flip.SelectedIndex;
            ObservableCollection<PhotoItem> list = Items as ObservableCollection<PhotoItem>;
            if (list != null) list.Remove(p); else Items.Remove(p);
            if (Items.Count == 0) { if (Frame.CanGoBack) Frame.GoBack(); return; }
            Flip.SelectedIndex = Math.Min(i, Items.Count - 1);
        }

        private async void Info_Click(object sender, RoutedEventArgs e)
        {
            PhotoItem p = Current;
            if (p == null) return;
            string text = p.Name;
            try
            {
                BasicProperties basic = await p.File.GetBasicPropertiesAsync();
                System.Globalization.CultureInfo pt = new System.Globalization.CultureInfo("pt-PT");
                DateTimeOffset when = p.File.DateCreated;
                string shape;
                if (p.IsVideo)
                {
                    VideoProperties vid = await p.File.Properties.GetVideoPropertiesAsync();
                    shape = vid.Width + " × " + vid.Height + " pixels · " + vid.Duration.TotalSeconds.ToString("0.0", pt) + " s";
                }
                else
                {
                    ImageProperties img = await p.File.Properties.GetImagePropertiesAsync();
                    if (img.DateTaken.Year > 1980) when = img.DateTaken;
                    shape = img.Width + " × " + img.Height + " pixels";
                }
                text += "\n" + shape
                    + "\n" + (basic.Size / 1024.0 / 1024.0).ToString("0.0", pt) + " MB"
                    + "\n" + (Rocka.Lingua.Pt ? when.ToString("d 'de' MMMM 'de' yyyy, HH:mm", pt) : when.ToString("D", Rocka.Lingua.Culture) + ", " + when.ToString("HH:mm"))
                    + "\n" + p.File.Path;
            }
            catch (Exception) { }
            await new MessageDialog(text, Rocka.Lang.L("Informações")).ShowAsync();
        }

        private async void OpenWith_Click(object sender, RoutedEventArgs e)
        {
            PhotoItem p = Current;
            if (p == null) return;
            try
            {
                Windows.System.LauncherOptions options = new Windows.System.LauncherOptions();
                options.DisplayApplicationPicker = true;
                await Windows.System.Launcher.LaunchFileAsync(p.File, options);
            }
            catch (Exception) { }
        }

        private async void AddToAlbum_Click(object sender, RoutedEventArgs e)
        {
            PhotoItem p = Current;
            if (p == null) return;
            try
            {
                string album = await AlbumDialogs.PickAsync();
                if (album == null) return;
                await Albums.AddAsync(album, p.File.Path);
                StatusText.Text = "Adicionada ao álbum \"" + album + "\".";
            }
            catch (Exception ex) { StatusText.Text = Rocka.Falhas.Say(ex); }
        }

        // a touch on a video plays it
        private void Media_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            PhotoItem p = element != null ? element.DataContext as PhotoItem : null;
            if (p == null || !p.IsVideo) return;
            try { Start = Flip.SelectedIndex; VideoPage.Next = p.File; Frame.Navigate(typeof(VideoPage)); }
            catch (Exception ex) { StatusText.Text = "Não consegui abrir o vídeo: " + Rocka.Falhas.Say(ex); }
        }

        // the photo on screen becomes a clip: still, for some seconds, with music
        private void Clip_Click(object sender, RoutedEventArgs e)
        {
            PhotoItem p = Current;
            if (p == null || p.File == null) return;
            Start = Flip.SelectedIndex; Frame.Navigate(typeof(ClipPage), p.File);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Search;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Fotos
{
    // Looks through the whole library, newest first, for what the person writes: in the name of the file and in its date. The library
    // is read in pages of 200 and the matches appear as they are found, so that a large one does not keep the screen empty.
    public sealed partial class SearchPage : Page
    {
        private const int Most = 150;   // enough to look at; the search can be made narrower

        private static readonly System.Globalization.CultureInfo Pt = new System.Globalization.CultureInfo("pt-PT");
        private readonly double _cell = Library.Cell();
        private readonly ObservableCollection<PhotoItem> _found = new ObservableCollection<PhotoItem>();
        private int _turn;   // an answer for what was written before is dropped

        public SearchPage()
        {
            this.InitializeComponent();
            Grid.ItemsSource = _found;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            QueryBox.Focus(FocusState.Programmatic);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { _turn++; }

        private void Grid_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Library.OnContainerChanging(sender, args, _cell);
        }

        private void Grid_Click(object sender, ItemClickEventArgs e)
        {
            PhotoItem item = e.ClickedItem as PhotoItem;
            if (item == null) return;
            ViewerPage.Items = _found;
            ViewerPage.Start = _found.IndexOf(item);
            Frame.Navigate(typeof(ViewerPage));
        }

        private async void Query_Changed(object sender, TextChangedEventArgs e)
        {
            string text = QueryBox.Text.Trim().ToLowerInvariant();
            int turn = ++_turn;
            _found.Clear();
            Busy.Visibility = Visibility.Collapsed;
            if (text.Length < 2) { Hint.Text = "Procura no nome do ficheiro e na data: \"outubro 2026\", \"2026-10-13\" ou \"202610\"."; return; }
            await Task.Delay(400);   // waits for a pause in the typing
            if (turn != _turn) return;
            Busy.Visibility = Visibility.Visible;
            Hint.Text = "a procurar...";
            try
            {
                StorageFileQueryResult query = await Library.OpenAsync(KnownFolders.PicturesLibrary, true);
                uint at = 0;
                while (turn == _turn && _found.Count < Most)
                {
                    IReadOnlyList<StorageFile> files = await query.GetFilesAsync(at, 200);
                    if (files.Count == 0) break;
                    at += (uint)files.Count;
                    if (turn != _turn) return;
                    foreach (StorageFile f in files) if (Matches(f, text)) _found.Add(new PhotoItem(f));
                }
                if (turn != _turn) return;
                Hint.Text = _found.Count == 0 ? Rocka.Lang.L("Nada com \"") + QueryBox.Text.Trim() + "\"."
                    : _found.Count >= Most ? Most + Rocka.Lang.L(" ou mais. Escreve mais para afinar.")
                    : _found.Count == 1 ? "1 resultado." : _found.Count + Rocka.Lang.L(" resultados.");
            }
            catch (Exception ex) { if (turn == _turn) Hint.Text = "Não consegui procurar: " + Rocka.Falhas.Say(ex); }
            if (turn == _turn) Busy.Visibility = Visibility.Collapsed;
        }

        // the name, and the date written in the ways a person writes it: 2026-10-13, 20261013, 202610 and "outubro 2026"
        private static bool Matches(StorageFile f, string text)
        {
            if (f.Name.ToLowerInvariant().Contains(text)) return true;
            DateTimeOffset d = f.DateCreated;
            string dates = d.ToString("yyyy-MM-dd yyyyMMdd yyyy-MM MMMM yyyy d 'de' MMMM 'de' yyyy", Pt).ToLowerInvariant() + " " + d.ToString("MMMM yyyy d MMMM yyyy").ToLowerInvariant();
            return dates.Contains(text);
        }
    }
}

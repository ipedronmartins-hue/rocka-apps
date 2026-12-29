using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Loja
{
    /// <summary>One shelf of the first page.</summary>
    public sealed class Shelf : List<Entry> { public string Key { get; set; } }

    // The apps of the set, from the releases on GitHub: the first page by subject, all of them with a search, and what has a new version.
    public sealed partial class MainPage : Page
    {
        private bool _loading, _looking;
        private Entry _star;

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            StoreName.Text = Rocka.Nomes.De("Loja", Rocka.Lingua.Pt ? "pt" : Rocka.Lingua.Code);
            // the page lives as long as the app: back from the system's installer, what is installed may have changed, whatever page is on
            Window.Current.Activated += Back;
            bool first = true;
            Loaded += async (s, e) =>
            {
                Sort();
                if (!first) return;
                first = false;
                try { await Store.CleanAsync(); } catch (Exception) { }
                Load();
            };
        }

        private async void Back(object sender, WindowActivatedEventArgs e)
        {
            if (_looking || Store.Now.Count == 0 || e.WindowActivationState == CoreWindowActivationState.Deactivated) return;
            _looking = true;
            try { await Store.ReadInstalledAsync(Store.Now); Sort(); } catch (Exception) { }
            _looking = false;
        }

        private async void Load()
        {
            if (_loading) return;
            _loading = true;
            Busy.Visibility = Visibility.Visible; Again.Visibility = Visibility.Collapsed;
            Say(string.Empty);
            try
            {
                if (Store.Now.Count == 0) { List<Entry> kept = await Store.KeptAsync(); if (kept != null && kept.Count > 0) Show(kept); }
                List<Entry> list = await Store.LoadAsync();
                // a download that started meanwhile keeps its place: the new list waits for the next time
                if (!Store.Running) Show(list);
                if (Store.OldCopy != null) { Say(Rocka.Lang.L("Esta é a última lista guardada. ") + Store.OldCopy); Again.Visibility = Visibility.Visible; }
                else if (list.Count == 0) Say(Rocka.Lang.L("Ainda não há apps publicadas."));
            }
            catch (Exception ex) { Say(ex is InvalidOperationException ? ex.Message : Rocka.Falhas.Say(ex)); Again.Visibility = Visibility.Visible; }
            Busy.Visibility = Visibility.Collapsed;
            _loading = false;
        }

        private void Show(List<Entry> list)
        {
            Store.Now = list;
            var shelves = new List<Shelf>();
            foreach (string[] s in Catalogo.Shelves)
            {
                Shelf shelf = new Shelf { Key = Rocka.Lang.L(s[1]) };
                // in the order of the catalogue, where the ones used most come first
                foreach (Ficha f in Catalogo.All) if (f.Shelf == s[0]) { Entry e = list.Find(x => x.Page == f); if (e != null && f.File != "Loja") shelf.Add(e); }
                if (s[0].Length == 0) shelf.AddRange(list.Where(x => x.Page == null));
                if (shelf.Count > 0) shelves.Add(shelf);
            }
            Shelves.Source = shelves;
            var stars = Catalogo.Stars.Select(n => list.Find(x => x.Page != null && x.Page.File == n)).Where(x => x != null).ToList();
            _star = stars.Count == 0 ? null : stars[DateTime.Now.DayOfYear % stars.Count];
            Star.Visibility = _star == null ? Visibility.Collapsed : Visibility.Visible;
            if (_star != null)
            {
                StarBack.Background = AppPage.Paint(_star);
                StarIcon.Source = new BitmapImage(_star.Icon);
                StarName.Text = _star.Name; StarText.Text = _star.Description;
            }
            Filter(); Sort();
        }

        // what is new and what is here, on the third page and on the button of the first
        private void Sort()
        {
            List<Entry> old = Store.Now.Where(x => x.Outdated).ToList(), here = Store.Now.Where(x => x.Here && !x.Outdated).ToList();
            Set(Updates, old); Set(Here, here);
            string say = old.Count == 1 ? Rocka.Lang.L("1 atualização") : old.Count + Rocka.Lang.L(" atualizações");
            NewsText.Text = say;
            NewsButton.Visibility = old.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            UpdatesText.Text = old.Count > 0 ? say : here.Count > 0 ? Rocka.Lang.L("As tuas apps estão atualizadas.") : Rocka.Lang.L("Ainda não tens apps nossas instaladas.");
            AllPanel.Visibility = old.Count > 1 || Store.Running ? Visibility.Visible : Visibility.Collapsed;
            AllButton.Content = Rocka.Lang.L(Store.Running ? "parar" : "atualizar todas");
            HereTitle.Visibility = here.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        // the same apps in the same order: the list on the screen stays as it is
        private static void Set(ItemsControl list, List<Entry> now)
        {
            List<Entry> was = list.ItemsSource as List<Entry>;
            if (was == null || !was.SequenceEqual(now)) list.ItemsSource = now;
        }

        private void Filter()
        {
            string word = Plain(Search.Text);
            List<Entry> found = word.Length == 0 ? Store.Now : Store.Now.Where(x => Plain(x.Name + " " + (x.Page == null ? string.Empty : x.Page.Name) + " " + x.Description).Contains(word)).ToList();
            Set(Every, found);
            NoneFound.Visibility = found.Count == 0 && word.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // small letters and no accents: "noticias" finds "Notícias"
        private static string Plain(string text)
        {
            var b = new System.Text.StringBuilder();
            foreach (char c in (text ?? string.Empty).Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD))
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) b.Append(c);
            return b.ToString();
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e) { Filter(); }

        // one across on a phone standing, two or more when it is wider; 94 fits the name, two lines of what it is and the size
        private void Home_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ItemsWrapGrid panel = Home.ItemsPanelRoot as ItemsWrapGrid;
            if (panel == null) return;
            double wide = Home.ActualWidth - 16; int across = Math.Max(1, (int)(wide / 320));
            panel.ItemWidth = Math.Floor(wide / across); panel.ItemHeight = 94;
        }

        private void Say(string text)
        {
            Status.Text = text;
            Status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) { Load(); }
        private void News_Click(object sender, RoutedEventArgs e) { Tabs.SelectedIndex = 2; }
        private void Star_Click(object sender, RoutedEventArgs e) { if (_star != null) Frame.Navigate(typeof(AppPage), _star.Id); }
        private void App_Click(object sender, ItemClickEventArgs e) { Entry x = e.ClickedItem as Entry; if (x != null) Frame.Navigate(typeof(AppPage), x.Id); }

        private async void Act_Click(object sender, RoutedEventArgs e)
        {
            try { await Store.ActAsync((sender as FrameworkElement).DataContext as Entry); Sort(); } catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "botao"); }
        }

        private async void All_Click(object sender, RoutedEventArgs e)
        {
            if (Store.Running) { Store.Stop(); AllPanel.Visibility = Visibility.Collapsed; return; }
            try
            {
                var run = Store.RunAsync(Store.Now.Where(x => x.Outdated).ToList());
                Sort();
                await run;
                await Store.ReadInstalledAsync(Store.Now);
            }
            catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "todas"); }
            Sort();
        }
    }
}

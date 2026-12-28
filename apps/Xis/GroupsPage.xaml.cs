using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Xis
{
    // The owner's lists, or the communities they are in (and the search for others). A touch opens the posts (SearchPage).
    public sealed partial class GroupsPage : Page
    {
        public const string Lists = "lists", Communities = "communities";

        private bool _communities, _found;   // _found: what is shown came from a search
        private int _turn;                   // a slower, older answer never takes the place of a newer one

        public GroupsPage() { this.InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Enabled; Status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (d, p) => Status.Visibility = Status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            TweetView.Say = s => Status.Text = s ?? string.Empty;
            if (e.NavigationMode == NavigationMode.Back && List.ItemsSource != null && _communities == ((e.Parameter as string) == Communities)) return;   // as it was left
            _communities = (e.Parameter as string) == Communities;
            HeadText.Text = Rocka.Lang.L(_communities ? "comunidades" : "listas");
            Box.Visibility = _communities ? Visibility.Visible : Visibility.Collapsed;
            NewButton.Visibility = _communities ? Visibility.Collapsed : Visibility.Visible;
            Box.Text = string.Empty;
            Box.IsEnabled = false;   // the page would open on it, with the keyboard over the list
            Load(null);
        }

        private async void Load(string words)
        {
            int turn = ++_turn;
            _found = words != null;
            List.ItemsSource = null;
            Status.Text = string.Empty;
            SiteLink.Visibility = Visibility.Collapsed;
            Busy.Visibility = Visibility.Visible;
            try
            {
                List<Group> all = words != null ? await XApi.FindCommunitiesAsync(words) : _communities ? await XApi.CommunitiesAsync() : await XApi.ListsAsync();
                if (turn != _turn) return;
                List.ItemsSource = all;
                if (all.Count == 0) Status.Text = Rocka.Lang.L(words != null ? "Nada encontrado." : _communities ? "Ainda não estás em nenhuma comunidade. Procura uma acima." : "Ainda não tens listas. Cria uma com o + em baixo.");
            }
            catch (Exception ex)
            {
                if (turn != _turn) return;
                XException x = ex as XException;
                if (x != null && x.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = Rocka.Falhas.Say(ex);
                if (x != null && x.OnlySite) SiteLink.Visibility = Visibility.Visible;
            }
            finally { Box.IsEnabled = true; if (turn == _turn) Busy.Visibility = Visibility.Collapsed; }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) { Load(_found && Box.Text.Trim().Length > 1 ? Box.Text.Trim() : null); }

        private void Box_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || Box.Text.Trim().Length < 2) return;
            e.Handled = true;
            string words = Box.Text.Trim();
            Box.IsEnabled = false; Box.IsEnabled = true;   // puts the keyboard away
            Load(words);
        }

        // the search emptied: one's own again
        private void Box_TextChanged(object sender, TextChangedEventArgs e) { if (_found && Box.Text.Length == 0) Load(null); }

        private void List_ItemClick(object sender, ItemClickEventArgs e) { Group g = e.ClickedItem as Group; if (g != null) Frame.Navigate(typeof(SearchPage), g); }

        private async void SiteLink_Click(object sender, RoutedEventArgs e)
        {
            string me = XApi.MyHandle;
            await Rocka.Links.OpenAsync(new Uri(me.Length == 0 ? "https://x.com/home" : "https://x.com/" + me + (_communities ? "/communities" : "/lists")), false);
        }

        private async void New_Click(object sender, RoutedEventArgs e)
        {
            string name = string.Empty, note = null;
            bool hidden = true;
            while (true)
            {
                TextBox box = new TextBox { Text = name, MaxLength = 25, PlaceholderText = Rocka.Lang.L("nome da lista") };
                CheckBox only = new CheckBox { Content = Rocka.Lang.L("só eu a vejo"), IsChecked = hidden, Margin = new Thickness(0, 8, 0, 0) };
                StackPanel panel = new StackPanel();
                if (note != null) panel.Children.Add(new TextBlock { Text = note, FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["RkError"], Margin = new Thickness(0, 0, 0, 8) });
                panel.Children.Add(box);
                panel.Children.Add(only);
                ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("nova lista"), Content = panel, PrimaryButtonText = Rocka.Lang.L("criar"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
                try { if (await d.ShowAsync() != ContentDialogResult.Primary) return; } catch (Exception) { return; }   // another window is open
                name = box.Text.Trim();
                hidden = only.IsChecked == true;
                if (name.Length == 0) return;
                try { await XApi.CreateListAsync(name, hidden); Load(null); return; }
                catch (Exception ex) { XException x = ex as XException; if (x != null && x.NeedsLogin) { App.ToLogin(); return; } note = Rocka.Falhas.Say(ex); if (x != null && x.Unsure) { Load(null); Status.Text = note; return; } }
            }
        }

        private static bool _asking;

        /// <summary>One person in or out of the owner's lists: each tick is asked of X at once, and undone if it says no.</summary>
        internal static async Task ShowPersonAsync(string id, string handle)
        {
            if (_asking) return;
            _asking = true;
            try
            {
                StackPanel panel = new StackPanel();
                TextBlock note = new TextBlock { Text = Rocka.Lang.L("a carregar..."), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
                StackPanel rows = new StackPanel();
                panel.Children.Add(note);
                panel.Children.Add(rows);
                ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("listas com @") + handle, Content = new ScrollViewer { Content = panel, MaxHeight = 360 }, PrimaryButtonText = Rocka.Lang.L("fechar") };
                Task fill = FillAsync(d, note, rows, id, handle);
                try { await d.ShowAsync(); } catch (Exception) { }
            }
            finally { _asking = false; }
        }

        private static async Task FillAsync(ContentDialog d, TextBlock note, StackPanel rows, string id, string handle)
        {
            Action<Exception> failed = ex =>
            {
                XException x = ex as XException;
                if (x != null && x.NeedsLogin) { d.Hide(); App.ToLogin(); return; }
                note.Text = Rocka.Falhas.Say(ex);
                note.Visibility = Visibility.Visible;
            };
            try
            {
                if (string.IsNullOrEmpty(id)) id = (await XApi.ProfileAsync(handle)).Id;
                List<Group> all = await XApi.ListsWithAsync(id);
                note.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (all.Count == 0) note.Text = Rocka.Lang.L("Ainda não tens listas. Cria uma em \"eu\", listas.");
                foreach (Group g in all)
                {
                    Group one = g;
                    CheckBox c = new CheckBox { Content = one.Name, IsChecked = one.Member == true, MinHeight = 44 };
                    Rocka.Lang.SetSkip(c, true);   // the name is the person's, not ours
                    c.Click += async (s, a) =>
                    {
                        bool on = c.IsChecked == true;
                        c.IsEnabled = false;
                        note.Visibility = Visibility.Collapsed;
                        try { await XApi.PutInListAsync(one, id, on); }
                        catch (Exception ex) { c.IsChecked = !on; failed(ex); }
                        c.IsEnabled = true;
                    };
                    rows.Children.Add(c);
                }
            }
            catch (Exception ex) { failed(ex); }
        }
    }
}

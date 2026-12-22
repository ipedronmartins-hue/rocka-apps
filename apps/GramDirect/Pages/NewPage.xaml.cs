using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    /// <summary>People are looked for on Instagram and chosen by touch; nothing is made or sent before the button.</summary>
    public sealed partial class NewPage : Page
    {
        private const int MostPeople = 31;   // Instagram's own limit is 32, the owner included
        private readonly ObservableCollection<User> _chosen = new ObservableCollection<User>();
        private readonly DispatcherTimer _pause = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        private List<Thread> _inbox = new List<Thread>();
        private int _turn;
        private bool _making;

        public NewPage()
        {
            this.InitializeComponent();
            Chosen.ItemsSource = _chosen;
            _pause.Tick += (s, a) => { _pause.Stop(); Look(); };   // asked once the typing stops, not at every letter
        }

        protected override void OnNavigatedTo(NavigationEventArgs e) { base.OnNavigatedTo(e); App.BackHandler = null; _inbox = e.Parameter as List<Thread> ?? new List<Thread>(); Draw(); }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { _pause.Stop(); _turn++; }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { _pause.Stop(); _pause.Start(); }

        private async void Look()
        {
            string words = SearchBox.Text.Trim();
            int turn = ++_turn;
            if (words.Length < 2) { Found.ItemsSource = null; Busy.Visibility = Visibility.Collapsed; Say(null); return; }
            Busy.Visibility = Visibility.Visible;
            try
            {
                List<User> people = await Ig.SearchAsync(words);
                if (turn != _turn) return;
                Found.ItemsSource = people;
                Say(people.Count == 0 ? Rocka.Lang.L("Ninguém com esse nome.") : null);
            }
            catch (IgException ex) { if (ex.NeedsLogin) App.ToLogin(); else if (turn == _turn) Say(Rocka.Falhas.Say(ex)); }
            catch (Exception ex) { if (turn == _turn) Say(Friendly.Pt(Rocka.Falhas.Say(ex))); }
            finally { if (turn == _turn) Busy.Visibility = Visibility.Collapsed; }
        }

        private void Found_ItemClick(object sender, ItemClickEventArgs e)
        {
            User u = e.ClickedItem as User;
            if (u == null || _making || _chosen.Any(x => x.Pk == u.Pk)) return;
            if (_chosen.Count >= MostPeople) { Say(Rocka.Lang.L("Um grupo do Instagram leva no máximo 32 pessoas.")); return; }
            _chosen.Add(u);
            SearchBox.Text = string.Empty;
            Found.ItemsSource = null;
            Draw();
        }

        private void Out_Click(object sender, RoutedEventArgs e)
        {
            User u = (sender as FrameworkElement)?.DataContext as User;
            if (u == null || _making) return;
            _chosen.Remove(u);
            Draw();
        }

        private void Draw()
        {
            Go.Visibility = _chosen.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            Go.Content = Rocka.Lang.L(_chosen.Count > 1 ? "criar o grupo" : "abrir a conversa");
            GroupName.Visibility = _chosen.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            Say(_chosen.Count == 1 ? Rocka.Lang.L("Junta mais alguém para fazer um grupo.") : null);
        }

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            if (_making || _chosen.Count == 0) return;
            if (_chosen.Count == 1)
            {
                User one = _chosen[0];
                Thread had = _inbox.FirstOrDefault(t => !t.Group && t.UserId == one.Pk);   // the one there already is opens, with what was said in it
                Leave(new ThreadArgs { ThreadId = had != null ? had.Id : null, UserId = one.Pk, Title = had != null ? had.Title : one.Username });
                return;
            }
            _making = true;
            Go.IsEnabled = false;
            Busy.Visibility = Visibility.Visible;
            try
            {
                string name = GroupName.Text.Trim();
                string thread = await Ig.CreateGroupAsync(_chosen.ToList(), name);
                Leave(new ThreadArgs { ThreadId = thread, Title = name.Length > 0 ? name : string.Join(", ", _chosen.Select(u => u.Username)) });
            }
            catch (IgException ex) { if (ex.NeedsLogin) App.ToLogin(); else Say(Rocka.Falhas.Say(ex)); }
            catch (Exception ex) { Say(Friendly.Pt(Rocka.Falhas.Say(ex))); }
            finally { _making = false; Go.IsEnabled = true; Busy.Visibility = Visibility.Collapsed; }
        }

        // the conversation takes this page's place: back goes to the inbox
        private void Leave(ThreadArgs to)
        {
            Frame frame = Frame;
            if (frame == null) return;
            frame.Navigate(typeof(ThreadPage), to);
            PageStackEntry here = frame.BackStack.LastOrDefault();
            if (here != null && here.SourcePageType == typeof(NewPage)) frame.BackStack.Remove(here);
        }

        private void Say(string text)
        {
            Status.Text = text ?? string.Empty;
            Status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}

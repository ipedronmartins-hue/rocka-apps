using System;
using System.Collections.ObjectModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    // One page for every list the engine can give: lines (activity, followers, following, suggestions, message requests) or a grid of
    // posts (saved, liked, archived, tagged, reels). What it shows is said by the ListArgs it is opened with.
    public sealed partial class ListPage : Page
    {
        private readonly ObservableCollection<Row> _rows = new ObservableCollection<Row>();
        private readonly ObservableCollection<Post> _cells = new ObservableCollection<Post>();
        private ListArgs _args;
        private string _next;
        private bool _busy;
        private int _turn;   // an answer for a list that is no longer the one on screen is dropped

        public ListPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;   // coming back from a post or a profile keeps the place
            Rows.ItemsSource = _rows;
            Cells.ItemsSource = _cells;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            ListArgs args = e.Parameter as ListArgs;
            if (args == null) return;
            if (e.NavigationMode == NavigationMode.Back && _args != null && _args.Kind == args.Kind && _args.UserId == args.UserId) return;
            _args = args;
            _turn++;
            _busy = false;
            _next = null;
            _retryAt = DateTime.MinValue;
            _rows.Clear();
            _cells.Clear();
            Heading.Text = args.Title ?? string.Empty;
            bool grid = Ig.IsGrid(args.Kind);
            Cells.Visibility = grid ? Visibility.Visible : Visibility.Collapsed;
            Rows.Visibility = grid ? Visibility.Collapsed : Visibility.Visible;
            Load(true);
        }

        private DateTime _retryAt;

        private async void Load(bool fresh)
        {
            if (_busy || _args == null || (!fresh && (_next == null || DateTime.UtcNow < _retryAt))) return;
            _busy = true;
            int turn = _turn;
            Busy.Visibility = Visibility.Visible;
            if (fresh) Status.Text = string.Empty;
            try
            {
                if (Ig.IsGrid(_args.Kind))
                {
                    Ig.Page<Post> page = await Ig.GridAsync(_args.Kind, _args.UserId, fresh ? null : _next);
                    if (turn != _turn) return;
                    foreach (Post p in page.Items) _cells.Add(p);
                    _next = page.Next;
                }
                else
                {
                    Ig.Page<Row> page = await Ig.RowsAsync(_args.Kind, _args.UserId, fresh ? null : _next);
                    if (turn != _turn) return;
                    foreach (Row r in page.Items) _rows.Add(r);
                    _next = page.Next;
                }
                if (_rows.Count == 0 && _cells.Count == 0) Status.Text = "Nada para mostrar.";
            }
            catch (IgException ex)
            {
                if (turn != _turn) return;
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                _retryAt = DateTime.UtcNow.AddSeconds(15);   // the rest of the list is asked for again later, not given up
                Say(Rocka.Falhas.Say(ex));
            }
            catch (Exception ex)
            {
                if (turn != _turn) return;
                _retryAt = DateTime.UtcNow.AddSeconds(15);   // the rest of the list is asked for again later, not given up
                Say("A lista não carregou: " + Friendly.Pt(Rocka.Falhas.Say(ex)));
            }
            finally
            {
                if (turn == _turn) { _busy = false; Busy.Visibility = Visibility.Collapsed; }
            }
        }

        // with lines already on screen the sentence would sit on top of them, so it only shows on an empty page
        private void Say(string text)
        {
            if (_rows.Count == 0 && _cells.Count == 0) Status.Text = text;
            else Ui.Trace("lista: " + text);
        }

        private void Rows_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (!args.InRecycleQueue && args.ItemIndex >= _rows.Count - 5) Load(false);
        }

        private void Cells_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (!args.InRecycleQueue && args.ItemIndex >= _cells.Count - 6) Load(false);
        }

        private void Cell_Click(object sender, ItemClickEventArgs e)
        {
            Post p = e.ClickedItem as Post;
            if (p != null) Frame.Navigate(typeof(PostPage), p);
        }

        private void Row_Click(object sender, ItemClickEventArgs e)
        {
            Row row = e.ClickedItem as Row;
            if (row == null) return;
            User user = row.Tag as User;
            Thread thread = row.Tag as Thread;
            if (user != null) Frame.Navigate(typeof(ProfilePage), user);
            else if (thread != null) Frame.Navigate(typeof(ThreadPage), new ThreadArgs { ThreadId = thread.Id, UserId = thread.UserId, Title = thread.Title });
        }

        private void Accept_Click(object sender, RoutedEventArgs e) { Decide(sender, true); }

        private void Decline_Click(object sender, RoutedEventArgs e) { Decide(sender, false); }

        private async void Decide(object sender, bool approve)
        {
            Button button = sender as Button;
            Row row = button != null ? button.DataContext as Row : null;
            if (row == null) return;
            button.IsEnabled = false;
            Busy.Visibility = Visibility.Visible;
            try
            {
                Thread thread = row.Tag as Thread;
                User user = row.Tag as User;
                if (thread != null) await Ig.DecidePendingAsync(thread.Id, approve);
                else if (user != null) await Ig.RespondFollowRequestAsync(user.Pk, approve);
                _rows.Remove(row);
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                row.Sub = Rocka.Falhas.Say(ex);
                int at = _rows.IndexOf(row);
                if (at >= 0) _rows[at] = row;   // drawn again, with the sentence in place of the text
                button.IsEnabled = true;
            }
            catch (Exception ex) { Ui.Trace("pedido falhou: " + ex.Message); button.IsEnabled = true; }
            Busy.Visibility = Visibility.Collapsed;
        }
    }
}

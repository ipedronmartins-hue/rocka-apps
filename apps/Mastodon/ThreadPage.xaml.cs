using System;
using System.Collections.ObjectModel;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Mastodon
{
    public sealed partial class ThreadPage : Page
    {
        private static Toot Current;   // what the page that comes next is to open

        /// <summary>Opens a post. Its number goes with the page, so that going back finds the same one.</summary>
        public static void Open(Frame frame, Toot t) { Current = t; frame.Navigate(typeof(ThreadPage), t.Id); }

        private Toot _toot;           // the one this page shows, whole; null while it is not here
        private int _turn;
        private readonly ObservableCollection<Toot> _items = new ObservableCollection<Toot>();

        public ThreadPage()
        {
            this.InitializeComponent();
            List.ItemsSource = _items;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _items.Clear();
            int turn = ++_turn;
            string id = e.Parameter as string;
            Toot t = Current != null && Current.Id == id ? Current : id != null ? new Toot { Id = id } : null;
            _toot = t != null && t.Name != null ? t : null;
            ReplyButton.IsEnabled = SiteButton.IsEnabled = _toot != null;
            if (t == null) return;
            if (_toot != null) _items.Add(t);
            StatusText.Text = "A carregar a conversa...";
            try
            {
                if (t.Name == null)
                {
                    t = await Api.OneAsync(t.Id);   // opened from the Cortana: only its number is known
                    if (turn != _turn) return;
                    _toot = t;
                    ReplyButton.IsEnabled = SiteButton.IsEnabled = true;
                }
                System.Collections.Generic.List<Toot> all = await Api.ThreadAsync(t);
                if (turn != _turn) return;
                _items.Clear();
                foreach (Toot x in all) _items.Add(x);
                StatusText.Text = string.Empty;
                // the post that was opened is where the reading starts
                Toot opened = null;
                foreach (Toot x in _items) if (x.Id == t.Id) opened = x;
                if (opened != null) List.ScrollIntoView(opened);
            }
            catch (Exception ex) { if (turn == _turn) StatusText.Text = "Não foi possível carregar: " + Rocka.Falhas.Say(ex); }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { _turn++; }

        private void Reply_Click(object sender, RoutedEventArgs e)
        {
            if (_toot == null) return;
            ComposePage.ReplyTo = _toot;
            Frame.Navigate(typeof(ComposePage));
        }

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            Uri uri;
            if (_toot != null && Uri.TryCreate(_toot.Url, UriKind.Absolute, out uri)) await Rocka.Links.OpenAsync(uri);
        }
    }
}

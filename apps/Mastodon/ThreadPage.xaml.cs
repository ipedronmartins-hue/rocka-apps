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
        public static Toot Current;
        private readonly ObservableCollection<Toot> _items = new ObservableCollection<Toot>();

        public ThreadPage()
        {
            this.InitializeComponent();
            List.ItemsSource = _items;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _items.Clear();
            Toot t = Current;
            if (t == null) return;
            _items.Add(t);
            StatusText.Text = "A carregar a conversa...";
            try
            {
                System.Collections.Generic.List<Toot> all = await Api.ThreadAsync(t);
                _items.Clear();
                foreach (Toot x in all) _items.Add(x);
                StatusText.Text = string.Empty;
                // the post that was opened is where the reading starts
                Toot opened = null;
                foreach (Toot x in _items) if (x.Id == t.Id) opened = x;
                if (opened != null) List.ScrollIntoView(opened);
            }
            catch (Exception ex) { StatusText.Text = "Não foi possível carregar: " + Rocka.Falhas.Say(ex); }
        }

        private void Reply_Click(object sender, RoutedEventArgs e)
        {
            ComposePage.ReplyTo = Current;
            Frame.Navigate(typeof(ComposePage));
        }

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            Uri uri;
            if (Current != null && Uri.TryCreate(Current.Url, UriKind.Absolute, out uri)) await Rocka.Links.OpenAsync(uri);
        }
    }
}

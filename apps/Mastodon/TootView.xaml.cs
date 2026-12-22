using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Mastodon
{
    // one post as a row; the three buttons act on the post this row shows
    public sealed partial class TootView : UserControl
    {
        public TootView()
        {
            this.InitializeComponent();
            this.DataContextChanged += (s, e) => Bindings();
        }

        private void Bindings() { }

        private Toot Current { get { return DataContext as Toot; } }

        private void Reply_Click(object sender, RoutedEventArgs e)
        {
            Toot t = Current;
            Frame frame = Window.Current.Content as Frame;
            if (t == null || frame == null) return;
            ComposePage.ReplyTo = t;
            frame.Navigate(typeof(ComposePage));
        }

        // the change shows at once and is undone if the server says no
        private async void Boost_Click(object sender, RoutedEventArgs e)
        {
            Toot t = Current;
            if (t == null) return;
            bool on = !t.Reblogged;
            t.Reblogged = on;
            t.Boosts += on ? 1 : -1;
            try { await Api.SetBoostAsync(t, on); }
            catch (Exception) { t.Reblogged = !on; t.Boosts += on ? -1 : 1; }
        }

        private async void Fav_Click(object sender, RoutedEventArgs e)
        {
            Toot t = Current;
            if (t == null) return;
            bool on = !t.Favourited;
            t.Favourited = on;
            t.Favs += on ? 1 : -1;
            try { await Api.SetFavouriteAsync(t, on); }
            catch (Exception) { t.Favourited = !on; t.Favs += on ? -1 : 1; }
        }
    }
}

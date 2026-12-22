using System;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    // A search: the communities that match (touch one to open it), and a button for the posts that mention it.
    public sealed partial class SearchPage : Page
    {
        public SearchPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e) { if (List.ItemsSource == null) Box.Focus(FocusState.Programmatic); }

        private async void Box_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            string q = Box.Text.Trim();
            if (e.Key != VirtualKey.Enter || q.Length < 2) return;
            e.Handled = true;
            Box.IsEnabled = false; Box.IsEnabled = true;   // puts the keyboard away
            PostsButton.Content = "ver publicações sobre “" + q + "”";
            PostsButton.Visibility = Visibility.Visible;
            Busy.Visibility = Visibility.Visible;
            Status.Text = string.Empty;
            try
            {
                var subs = await RApi.FindSubsAsync(q);
                List.ItemsSource = subs;
                if (subs.Count == 0) Status.Text = "Nenhuma comunidade com esse nome.";
            }
            catch (Exception ex) { PostView.Say = s => Status.Text = s; PostView.Failed(ex); }
            Busy.Visibility = Visibility.Collapsed;
        }

        private void Posts_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SubPage), new SubArgs { Query = Box.Text.Trim() }); }

        private void List_ItemClick(object sender, ItemClickEventArgs e)
        {
            RSub s = e.ClickedItem as RSub;
            if (s != null) Frame.Navigate(typeof(SubPage), new SubArgs { Sub = s.Name });
        }
    }
}

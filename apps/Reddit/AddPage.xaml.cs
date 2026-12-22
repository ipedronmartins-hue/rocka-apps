using System;
using System.Collections.Generic;
using System.Linq;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    public sealed partial class AddPage : Page
    {
        public AddPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            NameBox.Focus(FocusState.Programmatic);
        }

        private void NameBox_KeyUp(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) Add_Click(null, null);
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            string sub = RedditData.CleanSub(NameBox.Text);
            if (sub == null) { StatusText.Text = "Esse nome não parece um subreddit (letras, números e _; 2 a 21 caracteres)."; return; }

            List<string> subs = RedditData.Subs();
            if (subs.Any(s => string.Equals(s, sub, StringComparison.OrdinalIgnoreCase)))
            {
                StatusText.Text = "r/" + sub + " já está na lista.";
                return;
            }
            subs.Add(sub);
            RedditData.SaveSubs(subs);
            Rocka.Falhas.Leave(this);
        }
    }
}

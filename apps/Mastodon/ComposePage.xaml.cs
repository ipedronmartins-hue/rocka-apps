using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Mastodon
{
    public sealed partial class ComposePage : Page
    {
        // set before navigating here to answer a post
        public static Toot ReplyTo;
        private const int Limit = 500;
        private Toot _replyTo;   // this page's own: another answer may be opened while this one goes
        // what failed after the person had left: the next new post opens with it
        private static string _unsent, _unsentSpoiler;
        private static Toot _unsentTo;

        public ComposePage()
        {
            this.InitializeComponent();
            Counter.Text = Limit.ToString();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Toot t = _replyTo = ReplyTo;
            ReplyTo = null;
            string again = null;
            if (t == null && _unsent != null)
            {
                again = _unsent;
                SpoilerBox.Text = _unsentSpoiler ?? string.Empty;
                t = _replyTo = _unsentTo;
                _unsent = null;
                _unsentTo = null;
            }
            if (t != null)
            {
                TitleText.Text = "responder";
                ReplyBox.Visibility = Visibility.Visible;
                ReplyText.Text = t.Name + ": " + t.Text;
                TextBox.Text = "@" + t.Acct + " ";
                TextBox.SelectionStart = TextBox.Text.Length;
                // the same audience as the post being answered would be kind; public is the default and the person can narrow it
            }
            if (again != null) { TextBox.Text = again; TextBox.SelectionStart = again.Length; }
            TextBox.Focus(FocusState.Programmatic);
        }

        private void Text_Changed(object sender, TextChangedEventArgs e)
        {
            int left = Limit - (TextBox.Text ?? string.Empty).Length;
            Counter.Text = left.ToString();
            Counter.Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(left < 0 ? Windows.UI.Colors.OrangeRed : Windows.UI.Color.FromArgb(255, 154, 154, 160));
        }

        private async void Post_Click(object sender, RoutedEventArgs e)
        {
            string text = (TextBox.Text ?? string.Empty).Trim();
            if (text.Length == 0) { StatusText.Text = "Escreve alguma coisa."; return; }
            if (text.Length > Limit) { StatusText.Text = "O texto tem mais de " + Limit + " caracteres."; return; }
            PostButton.IsEnabled = false;
            string spoiler = SpoilerBox.Text.Trim();
            StatusText.Text = "a publicar...";
            try
            {
                string vis = (string)((ComboBoxItem)AudienceBox.SelectedItem).Tag;
                await Api.PostAsync(text, _replyTo != null ? _replyTo.Id : null, vis, spoiler);
                Rocka.Falhas.Leave(this);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não foi possível publicar: " + Rocka.Falhas.Say(ex);
                if (Frame == null || Frame.Content != this)   // the person is already on another page
                {
                    _unsent = text;
                    _unsentSpoiler = spoiler;
                    _unsentTo = _replyTo;
                    Rocka.Falhas.Tell("A publicação não seguiu e está em \"escrever\". " + Rocka.Falhas.Say(ex), ex);
                }
                PostButton.IsEnabled = true;
            }
        }
    }
}

using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Bluesky
{
    // Escrever uma publicacao nova ou uma resposta (o limite do Bluesky e 300 caracteres).
    public sealed partial class ComposePage : Page
    {
        private const int Max = 300;
        private Post _replyTo;

        public ComposePage()
        {
            this.InitializeComponent();
        }

        // a pagina anterior entrega a publicacao a que se responde
        public static Post ReplyTarget;

        // what failed after the person had left: the next new post opens with it
        private static string _unsent;
        private static Post _unsentTo;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _replyTo = ReplyTarget;
            ReplyTarget = null;
            if (_replyTo == null && _unsent != null)
            {
                Editor.Text = _unsent;
                _replyTo = _unsentTo;
                _unsent = null;
                _unsentTo = null;
            }
            if (_replyTo != null)
            {
                TitleText.Text = "responder";
                ReplyText.Text = Rocka.Lang.L("a responder a ") + _replyTo.Name + ": " + _replyTo.Text;
                ReplyText.Visibility = Visibility.Visible;
                SendButton.Label = "responder";
            }
            UpdateCount();
            Editor.Focus(FocusState.Programmatic);
        }

        private bool _sending;   // writing while it goes must not bring the button back: a second touch published twice

        private void UpdateCount()
        {
            int n = Editor.Text.Length;
            CountText.Text = n + " / " + Max;
            SendButton.IsEnabled = !_sending && n > 0 && n <= Max;
        }

        private void TextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateCount();
        }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = Editor.Text.Trim();
            if (_sending || text.Length == 0 || text.Length > Max) return;
            _sending = true;

            SendButton.IsEnabled = false;
            StatusText.Text = "a publicar...";
            string error = null;
            try { await Bsky.PostAsync(text, _replyTo); }
            catch (Exception ex)
            {
                error = Rocka.Falhas.Say(ex);
                if (Frame == null || Frame.Content != this)   // the person is already on another page
                {
                    _unsent = text;
                    _unsentTo = _replyTo;
                    Rocka.Falhas.Tell(Rocka.Lang.L("A publicação não seguiu e está em \"escrever\". ") + error, ex);
                }
            }
            _sending = false;

            if (error != null)
            {
                StatusText.Text = "Não consegui publicar: " + error;
                UpdateCount();
                return;
            }
            Bsky.HomeDirty = true;
            Rocka.Falhas.Leave(this);
        }
    }
}

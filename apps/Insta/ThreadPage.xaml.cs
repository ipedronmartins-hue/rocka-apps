using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Insta10.ProtocolProbe.Direct;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Insta
{
    // one conversation; while it is open new messages are fetched every few seconds
    public sealed partial class ThreadPage : Page
    {
        public static InstagramDirectThread Current;

        private readonly ObservableCollection<InstagramDirectMessage> _items = new ObservableCollection<InstagramDirectMessage>();
        private readonly HashSet<string> _ids = new HashSet<string>();
        private DispatcherTimer _timer;
        private bool _polling;

        public ThreadPage()
        {
            this.InitializeComponent();
            Messages.ItemsSource = _items;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _items.Clear();
            _ids.Clear();
            InstagramDirectThread t = Current;
            if (t == null) return;
            TitleText.Text = t.Title ?? t.Username ?? string.Empty;
            AvatarBrush.ImageSource = t.AvatarSource;
            await PollAsync(true);
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _timer.Tick += async (s, a) => await PollAsync(false);
            _timer.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            if (_timer != null) { _timer.Stop(); _timer = null; }
        }

        private async Task PollAsync(bool first)
        {
            if (_polling || Current == null) return;
            _polling = true;
            try
            {
                InstagramDirectThreadPage page = await Core.Client.GetDirectThreadAsync(Current.ThreadId);
                if (!page.IsSuccess)
                {
                    if (first) StatusText.Text = "Não foi possível abrir a conversa (HTTP " + page.StatusCode + ")" + (string.IsNullOrWhiteSpace(page.Message) ? string.Empty : ": " + page.Message);
                    _polling = false;
                    return;
                }
                bool added = false;
                foreach (InstagramDirectMessage m in page.Messages)
                {
                    if (!string.IsNullOrEmpty(m.Id) && !_ids.Add(m.Id)) continue;
                    _items.Add(m);
                    added = true;
                }
                if (first) StatusText.Text = _items.Count == 0 ? "Sem mensagens nesta conversa." : string.Empty;
                if (added) ScrollToEnd();
            }
            catch (Exception ex)
            {
                if (first) StatusText.Text = "Erro: " + ex.GetBaseException().Message;
            }
            _polling = false;
        }

        private void ScrollToEnd()
        {
            if (_items.Count > 0) Messages.ScrollIntoView(_items[_items.Count - 1]);
        }

        private void Input_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) Send_Click(sender, e);
        }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = (Input.Text ?? string.Empty).Trim();
            if (text.Length == 0 || Current == null) return;
            SendButton.IsEnabled = false;
            try
            {
                InstagramDirectSendResult r = await Core.Client.SendDirectTextAsync(Current.ThreadId, text);
                if (r.IsSuccess)
                {
                    Input.Text = string.Empty;
                    InstagramDirectMessage m = new InstagramDirectMessage { Id = r.ItemId, Text = text, IsMine = true, ItemType = "text", Timestamp = r.Timestamp == DateTimeOffset.MinValue ? DateTimeOffset.Now : r.Timestamp };
                    if (string.IsNullOrEmpty(m.Id) || _ids.Add(m.Id)) _items.Add(m);
                    StatusText.Text = string.Empty;
                    ScrollToEnd();
                }
                else
                {
                    StatusText.Text = "Não foi possível enviar (HTTP " + r.StatusCode + ")" + (string.IsNullOrWhiteSpace(r.Message) ? string.Empty : ": " + r.Message);
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Erro ao enviar: " + ex.GetBaseException().Message;
            }
            SendButton.IsEnabled = true;
        }
    }
}

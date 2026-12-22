using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    public sealed class StatusRow
    {
        public string Jid { get; set; }
        public string Name { get; set; }
        public string Line { get; set; }
        public string Time { get; set; }
        public string PhotoUrl { get; set; }
        public int Unread { get; set; }
        internal List<ZapMessage> Items;
    }

    // Read only: nothing is posted from here and no receipt is sent. A picture or a film is fetched when it is looked at, as in a conversation.
    public sealed partial class StatusPage : Page
    {
        private List<StatusRow> _people = new List<StatusRow>();
        private StatusRow _open;
        private int _at, _turn;   // _turn: a fetch that comes back after the person moved on is let go

        public StatusPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            App.BackHandler = Back;
            if (AppCore.Client != null) AppCore.Client.Statuses.Changed += OnChanged;
            Rebuild();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            App.BackHandler = null;
            if (AppCore.Client != null) AppCore.Client.Statuses.Changed -= OnChanged;
            CloseViewer();
        }

        private void OnChanged()
        {
            var run = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { if (_open == null) Rebuild(); });   // not under the person's finger
        }

        private void Rebuild()
        {
            ZapClient client = AppCore.Client;
#if DEBUG
            _people = Invented();
#else
            _people = client == null ? new List<StatusRow>() : client.Statuses.ByPerson(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Select(items =>
            {
                ZapMessage last = items[items.Count - 1];
                string name = last.FromMe ? Rocka.Lang.L("os teus") : client.Chats.DisplayName(last.SenderJid);
                return new StatusRow
                {
                    Jid = last.SenderJid, Name = name, Items = items, Time = Zap.Ui.When(last.Timestamp), PhotoUrl = AvatarCache.PathFor(last.SenderJid),
                    Line = items.Count == 1 ? last.Text : items.Count + " " + Rocka.Lang.L("estados"),
                    Unread = last.FromMe ? 0 : items.Count(m => !client.Statuses.IsSeen(m.Id))
                };
            }).ToList();
#endif
            People.ItemsSource = _people;
            Empty.Visibility = _people.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void People_ItemClick(object sender, ItemClickEventArgs e)
        {
            StatusRow row = e.ClickedItem as StatusRow;
            if (row == null || row.Items == null) return;
            // from the first one not seen yet
            int first = AppCore.Client == null ? 0 : row.Items.FindIndex(m => !AppCore.Client.Statuses.IsSeen(m.Id));
            _open = row;
            _at = Math.Max(0, first);
            Viewer.Visibility = Visibility.Visible;
            ShowOne();
        }

        private async void ShowOne()
        {
            int turn = ++_turn;
            ZapMessage m = _open.Items[_at];
            Film.Stop();
            Film.Source = null;
            Picture.Source = null;
            Words.Visibility = Visibility.Collapsed;
            Who.Text = _open.Name;
            WhenText.Text = Zap.Ui.When(m.Timestamp) + (_open.Items.Count > 1 ? "   " + (_at + 1) + " / " + _open.Items.Count : string.Empty);
            ChatButton.Visibility = m.FromMe ? Visibility.Collapsed : Visibility.Visible;
            string caption = m.Media != null ? m.Media.Caption : null;
            CaptionText.Text = caption ?? string.Empty;
            CaptionBox.Visibility = string.IsNullOrWhiteSpace(caption) ? Visibility.Collapsed : Visibility.Visible;
            string kind = m.Media != null ? m.Media.Kind : null;
            bool film = kind == "video" || kind == "audio" || kind == "gif";
            if (kind != "image" && kind != "sticker" && !film) { Say(m.Text); Seen(m); return; }

            Busy.IsActive = true;
            try
            {
                if (!string.IsNullOrEmpty(m.Media.Thumb))
                {
                    BitmapImage small = await Media.ThumbAsync(m.Media.Thumb);   // something at once
                    if (turn != _turn) return;
                    Picture.Source = small;
                }
                StorageFile file = await Media.FileAsync(AppCore.Client, m);
                if (film) file = await Media.PlayableAsync(file);
                if (turn != _turn) return;
                var stream = await file.OpenReadAsync();
                if (turn != _turn) { stream.Dispose(); return; }
                if (film) { Film.SetSource(stream, file.ContentType); if (kind == "audio") Say("\u266A"); }
                else
                {
                    using (stream)
                    {
                        BitmapImage whole = new BitmapImage { DecodePixelWidth = 1080 };
                        await whole.SetSourceAsync(stream);
                        if (turn != _turn) return;
                        Picture.Source = whole;
                    }
                }
                Seen(m);
            }
            catch (Exception ex) { if (turn == _turn) Say(Rocka.Lang.L("Não consegui abrir: ") + Rocka.Falhas.Say(ex)); }
            finally { if (turn == _turn) Busy.IsActive = false; }
        }

        private void Say(string text)
        {
            Busy.IsActive = false;
            WordsText.Text = text ?? string.Empty;
            Words.Visibility = Visibility.Visible;
        }

        private static void Seen(ZapMessage m) { if (AppCore.Client != null) AppCore.Client.Statuses.MarkSeen(m.Id); }

        private void Viewer_Tapped(object sender, TappedRoutedEventArgs e) { Move(e.GetPosition(Viewer).X < Viewer.ActualWidth / 3 ? -1 : 1); }

        private void Film_MediaEnded(object sender, RoutedEventArgs e) { Move(1); }
        private void Film_MediaFailed(object sender, ExceptionRoutedEventArgs e) { if (_open != null) Say(Rocka.Lang.L("Este telemóvel não consegue mostrar este vídeo.")); }

        // past the last one: the next person who has something unseen, or the list
        private void Move(int step)
        {
            if (_open == null) return;
            if (_at + step >= 0 && _at + step < _open.Items.Count) { _at += step; ShowOne(); return; }
            if (step < 0) { ShowOne(); return; }
            int here = _people.IndexOf(_open);
            StatusRow next = _people.Skip(here + 1).FirstOrDefault(p => p.Unread > 0 && p.Items != null);
            if (next == null) { CloseViewer(); Rebuild(); return; }
            _open = next;
            _at = 0;
            ShowOne();
        }

        private void CloseViewer()
        {
            _turn++;
            _open = null;
            Film.Stop();
            Film.Source = null;
            Picture.Source = null;
            Busy.IsActive = false;
            Viewer.Visibility = Visibility.Collapsed;
        }

        private bool Back()
        {
            if (_open == null) return false;
            CloseViewer();
            Rebuild();
            return true;
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Back(); }

        private void Chat_Click(object sender, RoutedEventArgs e)
        {
            if (_open == null) return;
            string jid = _open.Jid;
            CloseViewer();
            Frame.Navigate(typeof(ChatPage), jid);
        }

#if DEBUG
        // on the PC, with no account: invented people, as in the hub
        private static List<StatusRow> Invented()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return new[] { "Marta", "Rui", "Inês", "Joana" }.Select((n, i) => new StatusRow
            {
                Jid = "c" + i, Name = n, Time = Zap.Ui.When(now - 1800 * (i + 1)), Unread = i < 2 ? i + 1 : 0, Line = i == 1 ? "2 estados" : i == 0 ? "Fim de semana na serra" : "fotografia",
                PhotoUrl = i % 2 == 0 ? "ms-appdata:///local/demo/" + (i + 3) + ".jpg" : null,
                Items = new List<ZapMessage> { new ZapMessage { Id = "i" + i, SenderJid = "c" + i, Text = "Fim de semana na serra, sem rede e sem pressa.", Timestamp = now - 1800 * (i + 1) } }
            }).ToList();
        }
#endif
    }
}

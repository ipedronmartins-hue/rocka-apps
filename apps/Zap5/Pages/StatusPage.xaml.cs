using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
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

    // No receipt is sent for what is seen here. One's own go to the people that the main phone's setting allows. A picture or a film is fetched when it is looked at, as in a conversation.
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
            MineBar.Visibility = m.FromMe ? Visibility.Visible : Visibility.Collapsed;
            if (m.FromMe) ViewsButton.Content = AppCore.Client == null ? string.Empty : string.Format(Rocka.Lang.L("visto por {0}"), AppCore.Client.Statuses.Viewers(m.Id).Count);
            Words.Background = m.Back != 0 && m.Media == null ? new SolidColorBrush(Dialogos.ColorOf(m.Back)) : (Brush)Application.Current.Resources["BrandDeep"];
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
                StorageFile file = kind == "sticker" ? await Media.StickerAsync(AppCore.Client, m) : await Media.FileAsync(AppCore.Client, m);
                if (file == null) { Say(Rocka.Lang.L("autocolante")); Seen(m); return; }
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
            catch (Exception ex) { if (turn == _turn) Say(Rocka.Lang.L("Não consegui abrir: ") + Dialogos.Why(ex)); }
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

        // ---- one's own ----

        private bool _publishing;
        private static Dialogos.Written _half;   // written and not published: not lost

        private void SayAbove(string text) { Sub.Text = text ?? Rocka.Lang.L("Das últimas 24 horas. Quem os publicou não fica a saber que os viste."); }

        // who will see it is asked first and shown before "publicar": nothing goes out on a guess
        private async Task<ZapAudience> AudienceAsync(ZapClient client)
        {
            SayAbove(Rocka.Lang.L("a ver quem pode ver os teus estados..."));
            ZapAudience to = await Task.Run(() => client.StatusAudienceAsync());
            SayAbove(null);
            if (to.People.Count == 0) throw new InvalidOperationException(Rocka.Lang.L("Não há ninguém a quem mostrar o estado: este telemóvel ainda não conhece os teus contactos do WhatsApp."));
            return to;
        }

        private static string Note(ZapAudience to)
        {
            string who = to.Kind == "whitelist" ? "Só para quem escolheste no WhatsApp: {0}." : to.Kind == "blacklist" ? "Para os teus contactos, menos quem excluíste: {0}." : "Para os teus contactos: {0}.";
            return string.Format(Rocka.Lang.L(who), to.People.Count) + " " + Rocka.Lang.L("Desaparece ao fim de 24 horas.");
        }

        // the asking, the sending and what is said of both are the same for the three kinds
        private async void Publish(Func<ZapClient, ZapAudience, Task<bool>> make)
        {
            ZapClient client = AppCore.Client;
            if (client == null || _publishing) return;
            _publishing = true;
            Bar.IsEnabled = false;
            Windows.System.Display.DisplayRequest awake = null;   // with the screen off the system stops the app half way
            try { awake = new Windows.System.Display.DisplayRequest(); awake.RequestActive(); } catch (Exception) { awake = null; }
            string failed = null, title = "O estado não foi publicado";
            try
            {
                ZapAudience to = await AudienceAsync(client);
                if (await make(client, to)) Rebuild();
            }
            catch (VideoPrep.Refused no) { failed = no.Message; }
            catch (ZapClient.MaybeSentException maybe)
            {
                AppCore.Log.Warn("estado: sem confirmacao", maybe);
                title = "Não sei se foi publicado";
                failed = Dialogos.Why(maybe);
                _half = null;
                Rebuild();
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("estado: nao publicado", ex);
                failed = Dialogos.Why(ex);
            }
            finally
            {
                if (awake != null) try { awake.RequestRelease(); } catch (Exception) { }
                _publishing = false;
                Bar.IsEnabled = true;
                SayAbove(null);
            }
            if (failed != null) await Dialogos.TellAsync(title, failed);
        }

        private const string Sending = "a publicar... (a primeira vez demora mais)";

        private void Write_Click(object sender, RoutedEventArgs e)
        {
            Publish(async (client, to) =>
            {
                Dialogos.Written w = await Dialogos.WriteStatusAsync(_half, Note(to));
                if (w == null) return false;
                _half = w;
                SayAbove(Rocka.Lang.L(Sending));
                await Task.Run(() => client.PublishTextAsync(w.Text, w.Back, to));
                _half = null;
                return true;
            });
        }

        private async void Photo_Click(object sender, RoutedEventArgs e)
        {
            StorageFile file = await PickAsync(false);
            if (file == null) return;
            Publish(async (client, to) =>
            {
                string words = await Dialogos.PreviewAsync(file, null, "Publicar esta foto?", "publicar", Note(to));
                if (words == null) return false;
                SayAbove(Rocka.Lang.L(Sending));
                PhotoPrep.Ready photo = await PhotoPrep.PrepareAsync(file);
                await Task.Run(() => client.PublishPhotoAsync(photo.Main, photo.Thumb, photo.Width, photo.Height, words, to));
                return true;
            });
        }

        private async void Video_Click(object sender, RoutedEventArgs e)
        {
            StorageFile file = await PickAsync(true);
            if (file == null) return;
            Publish(async (client, to) =>
            {
                if ((await file.Properties.GetVideoPropertiesAsync()).Duration.TotalSeconds > 91) throw new VideoPrep.Refused(Rocka.Lang.L("Um estado tem no máximo 90 segundos: corta o vídeo primeiro nas Fotos."));
                string words = await Dialogos.PreviewAsync(file, null, "Publicar este vídeo?", "publicar", Note(to));
                if (words == null) return false;
                VideoPrep.Ready video = null;
                try
                {
                    video = await VideoPrep.PrepareAsync(file, p => SayAbove(Rocka.Lang.L("a preparar o vídeo...") + " " + p + "%"));
                    SayAbove(Rocka.Lang.L(Sending));
                    if ((await video.File.GetBasicPropertiesAsync()).Size > 24 * 1024 * 1024) throw new VideoPrep.Refused(Rocka.Lang.L("O vídeo é grande demais, mesmo reduzido."));
                    byte[] data = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await FileIO.ReadBufferAsync(video.File));
                    VideoPrep.Ready v = video;
                    await Task.Run(() => client.PublishVideoAsync(data, v.Thumb, v.Width, v.Height, v.Seconds, words, to));
                }
                finally { if (video != null && video.Temporary) await VideoPrep.DropAsync(video.File); }
                return true;
            });
        }

        private async Task<StorageFile> PickAsync(bool video)
        {
            try { return await Dialogos.PickAsync(video); }
            catch (Exception ex) { AppCore.Log.Warn("estado: escolher ficheiro", ex); await Dialogos.TellAsync("Não consegui abrir os ficheiros", Dialogos.Why(ex)); return null; }
        }

        private async void Views_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null || _open == null) return;
            List<string> who = client.Statuses.Viewers(_open.Items[_at].Id).Select(j => client.Chats.DisplayName(j)).ToList();
            await Dialogos.TellAsync("Quem viu", who.Count > 0 ? string.Join("\n", who) : Rocka.Lang.L("Ainda ninguém, que se saiba. Quem tem os recibos de leitura desligados não aparece."));
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null || _open == null) return;
            ZapMessage m = _open.Items[_at];
            if (!m.FromMe || !await Zap.Ui.ConfirmAsync("Apagar o estado?", "Quem ainda não o viu deixa de o poder ver.", "apagar")) return;
            string failed = null;
            bool sure = true;
            Busy.IsActive = true;
            try { sure = await Task.Run(() => client.DeleteStatusAsync(m)); }
            catch (Exception ex) { AppCore.Log.Warn("estado: nao apagado", ex); failed = Dialogos.Why(ex); }
            Busy.IsActive = false;
            if (failed != null) await Dialogos.TellAsync("O estado não foi apagado", failed);
            else
            {
                if (_open != null) Back();
                if (!sure) await Dialogos.TellAsync("Apagado, mas talvez não para todos", "Foi publicado noutro aparelho, e este não sabe a quem. Confirma no telemóvel principal.");
            }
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

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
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
    public sealed partial class ChatPage : Page
    {
        private const int PageSize = 60;                       // messages shown at first, and how many more each time older ones are asked for
        private const int MaxFileBytes = 24 * 1024 * 1024;   // a file is whole in memory while it is encrypted and sent (about three times its size)

        private static readonly string[] Emojis = { "👍", "❤️", "😂", "😮", "😢", "🙏" };

        private readonly ObservableCollection<Bubble> _rows = new ObservableCollection<Bubble>();
        private readonly Dictionary<string, ImageSource> _thumbs = new Dictionary<string, ImageSource>();
        private readonly HashSet<string> _unsent = new HashSet<string>();   // rows still waiting in the outbox (shown at the end)
        private DispatcherTimer _draftTimer;

        private string _jid, _firstId, _keepId, _query = string.Empty;
        private bool _isGroup, _visible, _building, _again, _changed;
        private int _extra;
        private ZapMessage _replyTo, _editing;
        private Bubble _playing;

        /// <summary>A reply written in another app for this conversation (rocka-zap:?escrever&chat=..&texto=..): filled in, never sent by itself.</summary>
        public static string PendingDraft, PendingDraftChat;
        /// <summary>Words to look for in this conversation as it opens (rocka-zap:?chat=..&procurar=..).</summary>
        public static string PendingSearch, PendingSearchChat;
        private Windows.Media.Playback.MediaPlayer _player;
        private StorageFile _viewed;
        private VoiceRecorder _recorder;
        private DispatcherTimer _recTimer;

        public ChatPage()
        {
            this.InitializeComponent();
            List.ItemsSource = _rows;
        }

        private void OnUi(Action a)
        {
            var ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => a());
        }

        // ---- coming and going ----

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _jid = e.Parameter as string;
            _visible = true;
            ZapClient client = AppCore.Client;
            if (client == null || _jid == null) return;
            ZapChat chat = client.Chats.GetChat(_jid);
            _isGroup = chat != null ? chat.IsGroup : _jid.EndsWith("@g.us", StringComparison.Ordinal);
            Title.Text = client.Chats.DisplayName(_jid);
            string photo = AvatarCache.LargePathFor(_jid);
            Face.Fill = Zap.Ui.Face(photo == null ? null : new BitmapImage(new Uri(photo)) { DecodePixelWidth = 160 }, client.Chats.ColorSlot(_jid));
            FaceInitials.Text = photo == null ? Zap.Ui.Initials(Title.Text) : string.Empty;
            AvatarCache.Request(new[] { _jid }, client);
            AvatarCache.RequestLarge(new[] { _jid }, client);
            ShowSub(null);
            // a reply written elsewhere (the Cortana's social tab): already in the box, sent only by the touch on "enviar"
            if (PendingDraft != null && PendingDraftChat == _jid) { Input.Text = PendingDraft; Input.SelectionStart = Input.Text.Length; }
            PendingDraft = null; PendingDraftChat = null;

            Input.AcceptsReturn = !Prefs.EnterSends;
            string draft = client.Draft(_jid);
            if (!string.IsNullOrEmpty(draft) && Input.Text.Length == 0) Input.Text = draft;
            ShowAction();

            client.Chats.Changed += OnChanged;
            client.StatusChanged += OnStatus;
            App.BackHandler = Back;
            Notify.OpenChat = _jid;
            Notify.Clear(_jid);
            string look = PendingSearchChat == _jid ? PendingSearch : null;
            PendingSearch = null; PendingSearchChat = null;
            if (string.IsNullOrEmpty(look)) { Rebuild(true); return; }
            SearchBar.Visibility = Visibility.Visible;
            SearchCount.Text = string.Empty;
            if (SearchBox.Text == look) { _query = look; Rebuild(false); } else SearchBox.Text = look;   // the box asks for the messages itself
        }

        protected override async void OnNavigatedFrom(NavigationEventArgs e)
        {
            _visible = false;
            if (_draftTimer != null) _draftTimer.Stop();
            KeepDraft();
            ZapClient client = AppCore.Client;
            if (client != null)
            {
                client.Chats.Changed -= OnChanged;
                client.StatusChanged -= OnStatus;
            }
            App.BackHandler = null;
            Notify.OpenChat = null;
            StopPlaying();
            if (_recTimer != null) _recTimer.Stop();
            VoiceRecorder recorder = _recorder;
            _recorder = null;
            if (recorder != null) { try { await recorder.StopAsync(false); } catch (Exception) { } }
        }

        // what the back button closes before leaving the page
        private bool Back()
        {
            if (Viewer.Visibility == Visibility.Visible) { CloseViewer(); return true; }
            if (SearchBar.Visibility == Visibility.Visible) { CloseSearch(null); return true; }
            return false;
        }

        private bool _linked;

        private void OnStatus() { OnUi(() => ShowSub(null)); }

        // under the name: what is being done, else the state of the connection, else who this is
        private void ShowSub(string doing)
        {
            ZapClient c = AppCore.Client;
            if (c == null || _jid == null) return;
            if (c.State == ZapState.Connected && !_linked) AvatarCache.RequestLarge(new[] { _jid }, c);
            _linked = c.State == ZapState.Connected;
            if (!string.IsNullOrEmpty(doing)) { Sub.Text = doing; return; }
            string words = c.StatusText ?? string.Empty;
            if (c.State == ZapState.Connected && words == "ligado") words = string.Empty;
            Sub.Text = words.Length > 0 ? words : (_isGroup ? "grupo" : ChatStore.FormatJid(_jid));
        }

        // ---- the list ----

        private void OnChanged()
        {
            if (_changed) return;
            _changed = true;
            Task.Delay(250).ContinueWith(t => OnUi(() => { _changed = false; if (_visible) Rebuild(false); }));
        }

        private async void Rebuild(bool toEnd)
        {
            if (_building) { _again = true; return; }
            _building = true;
            try
            {
                string jid = _jid;
                ZapClient client = AppCore.Client;
                if (client == null || jid == null) return;
                ChatStore store = client.Chats;
                IList<ZapMessage> all = await Task.Run(() => store.GetMessages(jid));
                if (jid != _jid || !_visible) return;

                List<ZapMessage> shown;
                bool older = false;
                if (_query.Length > 0)
                {
                    shown = all.Where(m => !m.Deleted && Matches(m, _query)).ToList();
                    SearchCount.Text = shown.Count == 0 ? "nada" : shown.Count.ToString();
                }
                else
                {
                    // the window starts at the same message as before, so new ones only add rows at the end
                    int start = -1;
                    if (_firstId != null) for (int i = 0; i < all.Count; i++) if (all[i].Id == _firstId) { start = i; break; }
                    if (start < 0) start = Math.Max(0, all.Count - PageSize);
                    start = Math.Max(0, start - _extra);
                    _extra = 0;
                    _firstId = all.Count > start ? all[start].Id : null;
                    older = start > 0;
                    shown = all.Skip(start).ToList();
                    _unsent.Clear();
                    foreach (OutboxEntry entry in client.Unsent(jid))
                    {
                        if (all.Any(m => m.FromMe && m.Id == entry.Id)) { Task gone = client.DiscardAsync(entry.Id); continue; }
                        _unsent.Add(entry.Id);
                        shown.Add(new ZapMessage
                        {
                            Id = entry.Id, ChatJid = jid, FromMe = true, Text = entry.Text, Status = entry.Failed && !client.IsSending(entry.Id) ? "falhou" : "enviando",
                            Timestamp = entry.Created, QuotedId = entry.QuotedId, QuotedSender = entry.QuotedSender, QuotedText = entry.QuotedText
                        });
                    }
                }

                int size = Prefs.TextSize;
                string me = client.MyJid;
                List<Bubble> built = new List<Bubble>(shown.Count + 8);
                DateTime lastDay = DateTime.MinValue;
                foreach (ZapMessage m in shown)
                {
                    DateTime day = Zap.Ui.FromUnix(m.Timestamp).Date;
                    if (day != lastDay) { built.Add(Bubble.Day(day)); lastDay = day; }
                    string sender = null;
                    Brush senderBrush = null;
                    if (_isGroup && !m.FromMe && !string.IsNullOrEmpty(m.SenderJid) && m.SenderJid != jid)
                    {
                        sender = store.DisplayName(m.SenderJid);
                        senderBrush = Zap.Ui.Slot(store.ColorSlot(m.SenderJid));
                    }
                    string quoteWho = null;
                    if (!string.IsNullOrEmpty(m.QuotedId))
                        quoteWho = m.QuotedSender == me ? "tu" : (string.IsNullOrEmpty(m.QuotedSender) ? "mensagem" : store.DisplayName(m.QuotedSender));
                    Bubble b = Bubble.From(m, sender, senderBrush, quoteWho, size);
                    ImageSource thumb;
                    if (_thumbs.TryGetValue(m.Id, out thumb)) b.Image = thumb;
                    built.Add(b);
                }

                MarkRuns(built, jid);
                int added = Zap.Ui.Sync(_rows, built);
                Older.Visibility = older ? Visibility.Visible : Visibility.Collapsed;
                LoadThumbs();
                client.MarkChatRead(jid);

                if (_rows.Count > 0)
                {
                    Bubble target = null;
                    ScrollIntoViewAlignment align = ScrollIntoViewAlignment.Default;
                    if (_keepId != null) { target = _rows.FirstOrDefault(r => r.Source != null && r.Source.Id == _keepId); align = ScrollIntoViewAlignment.Leading; _keepId = null; }
                    else if (toEnd || added > 0) target = _rows[_rows.Count - 1];
                    if (target != null)
                    {
                        List.UpdateLayout();
                        List.ScrollIntoView(target, align);
                        if (align == ScrollIntoViewAlignment.Default) SettleAtEnd();
                    }
                }
            }
            catch (Exception ex) { AppCore.Log.Warn("conversa: falhou a montar", ex); }
            finally
            {
                _building = false;
                if (_again) { _again = false; Rebuild(false); }
            }
        }

        private static bool Matches(ZapMessage m, string query)
        {
            return Rocka.Achar.Tem(Busca.Words(m), Rocka.Achar.Palavras(query));   // as the one search does: every word, whatever the accents
        }

        // the thumbnails that come inside the messages, decoded once each
        private async void LoadThumbs()
        {
            foreach (Bubble b in _rows.ToList())
            {
                if (b.Image != null || !b.HasThumb || b.FileLine != null) continue;
                try
                {
                    ImageSource image = await Media.ThumbAsync(b.Source.Media.Thumb);
                    _thumbs[b.Source.Id] = image;
                    b.Image = image;
                }
                catch (Exception) { }
            }
            PrefetchPhotos();
        }

        private bool _prefetching;

        // The last photos of the conversation, fetched behind (one at a time, newest first) and shown sharp in their bubble, small:
        // a touch then opens at once, as in WhatsApp. Only six, so a long chat does not fill the phone.
        private async void PrefetchPhotos()
        {
            ZapClient client = AppCore.Client;
            if (_prefetching || client == null) return;
            _prefetching = true;
            try
            {
                List<Bubble> photos = _rows.Where(b => b.Source != null && b.Source.Media != null && b.Source.Media.Kind == "image" && !b.Source.Deleted && !_unsent.Contains(b.Source.Id)).Reverse().Take(6).ToList();
                foreach (Bubble b in photos)
                {
                    if (!client.IsSocketConnected) break;
                    try
                    {
                        StorageFile file = await Media.FileAsync(client, b.Source);
                        BitmapImage sharp = new BitmapImage { DecodePixelWidth = 460, DecodePixelType = DecodePixelType.Physical };
                        using (IRandomAccessStream s = await file.OpenReadAsync()) await sharp.SetSourceAsync(s);
                        _thumbs[b.Source.Id] = sharp;
                        b.Image = sharp;
                    }
                    catch (Exception) { }
                }
            }
            finally { _prefetching = false; }
        }

        // pictures and long texts grow after the first layout and push the last message off the screen: the end is sought again a few
        // times in the first moment and a half, unless the person has scrolled up meanwhile
        private async void SettleAtEnd()
        {
            ScrollViewer v = FindViewer(List);
            foreach (int wait in new[] { 150, 400, 800, 1500 })
            {
                await System.Threading.Tasks.Task.Delay(wait);
                if (_rows.Count == 0 || v == null) return;
                if (v.ScrollableHeight - v.VerticalOffset > 400 && wait > 150) return;   // scrolled up to read: left alone
                v.ChangeView(null, v.ScrollableHeight, null, true);
            }
        }

        private static ScrollViewer FindViewer(DependencyObject root)
        {
            for (int i = 0; i < Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            {
                DependencyObject c = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                ScrollViewer found = c as ScrollViewer ?? FindViewer(c);
                if (found != null) return found;
            }
            return null;
        }

        private void Older_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Bubble first = _rows.FirstOrDefault(r => r.Source != null);
            _keepId = first != null ? first.Source.Id : null;
            _extra = PageSize;
            Rebuild(false);
        }

        // ---- search ----

        private void Search_Click(object sender, RoutedEventArgs e)
        {
            if (SearchBar.Visibility == Visibility.Visible) { CloseSearch(null); return; }
            SearchBar.Visibility = Visibility.Visible;
            SearchCount.Text = string.Empty;
            SearchBox.Focus(FocusState.Programmatic);
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string q = SearchBox.Text.Trim();
            _query = q.Length >= 2 ? q : string.Empty;
            if (_query.Length == 0) SearchCount.Text = string.Empty;
            Rebuild(_query.Length == 0);
        }

        // leaves the search; with a message, the conversation opens around it
        private void CloseSearch(ZapMessage around)
        {
            SearchBar.Visibility = Visibility.Collapsed;
            _query = string.Empty;
            SearchBox.Text = string.Empty;
            if (around != null) { _firstId = around.Id; _extra = 6; _keepId = around.Id; }
            Rebuild(around == null);
        }

        // ---- writing ----

        private void ShowAction()
        {
            ActionButton.Content = Input.Text.Trim().Length > 0 || _editing != null ? "" : "";   // send, or the microphone
        }

        private void Input_TextChanged(object sender, TextChangedEventArgs e)
        {
            ShowAction();
            // the draft is written a second after the last key, so closing the app in a conversation keeps it too
            if (_draftTimer == null)
            {
                _draftTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _draftTimer.Tick += (s, a) => { _draftTimer.Stop(); KeepDraft(); };
            }
            _draftTimer.Stop();
            if (_visible) _draftTimer.Start();
        }

        private void KeepDraft()
        {
            ZapClient client = AppCore.Client;
            if (client == null || _jid == null || _editing != null) return;
            Task kept = client.SetDraftAsync(_jid, Input.Text);
        }

        private void Input_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter && Prefs.EnterSends) { e.Handled = true; SendTyped(); }
        }

        private void Action_Click(object sender, RoutedEventArgs e)
        {
            if (Input.Text.Trim().Length > 0) SendTyped();
            else if (_editing == null) StartRecording();
        }

        private void SendTyped()
        {
            string text = Input.Text.Trim();
            if (text.Length == 0) return;
            if (_editing != null)
            {
                ZapMessage edited = _editing;
                ClearReply();
                if (text != edited.Text) Do("a editar...", c => c.EditTextAsync(edited, text));
                return;
            }
            ZapMessage replyTo = _replyTo;
            Input.Text = string.Empty;
            ClearReply();
            SendText(text, replyTo);
        }

        private void SendText(string text, ZapMessage replyTo)
        {
            ZapClient client = AppCore.Client;
            if (client == null)
            {
                // never lose what was typed: it stays in the box, with the reason
                Input.Text = text;
                ShowSub("Sem ligação ao WhatsApp: a mensagem ficou na caixa.");
                return;
            }
            OutboxEntry entry = client.Queue(_jid, text, replyTo, false, true);
            Task cleared = client.SetDraftAsync(_jid, null);
            Watch(Task.Run(() => client.SendEntryAsync(entry)));
        }

        private void Retry(string id)
        {
            ZapClient client = AppCore.Client;
            if (client != null) Watch(Task.Run(() => client.RetryAsync(id)));
        }

        private async void Discard(string id)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            if (client.IsSending(id)) { ShowSub("Já está a ser enviada."); Rebuild(false); return; }   // too late to take back
            await client.DiscardAsync(id);
            Rebuild(false);
        }

        // kept on the phone, to go by itself: said as that, not as a failure
        private bool Later(Exception ex)
        {
            if (!(ex is ZapClient.SendLaterException)) return false;
            ShowSub("Sem ligação: ficou guardada e sai sozinha.");
            return true;
        }

        // shows the row as waiting at once, and again when it is sent or has failed
        private async void Watch(Task sending)
        {
            await Task.Delay(50);
            Rebuild(true);
            try { await sending; }
            catch (Exception ex) { if (!Later(ex)) ShowSub("Não enviada: " + Rocka.Falhas.Say(ex)); }
            Rebuild(true);
        }

        // something sent to WhatsApp about a message or a file; the line under the name says how it went
        private async void Do(string doing, Func<ZapClient, Task> act)
        {
            ZapClient client = AppCore.Client;
            if (client == null || !client.IsSocketConnected) { ShowSub("Sem ligação ao WhatsApp."); return; }
            ShowSub(doing);
            try
            {
                await Task.Run(() => act(client));
                ShowSub(null);
                Rebuild(false);
            }
            catch (Exception ex)
            {
                if (!Later(ex)) ShowSub("Não deu: " + Rocka.Falhas.Say(ex));
                AppCore.Log.Warn("conversa: " + doing, ex);
            }
        }

        // ---- reply and edit ----

        private void StartReply(ZapMessage source, string who)
        {
            if (_editing != null) ClearReply();
            _replyTo = source;
            ReplyWho.Text = who;
            ReplyText.Text = string.IsNullOrEmpty(source.Text) ? "mensagem" : source.Text;
            ReplyBar.Visibility = Visibility.Visible;
            Input.Focus(FocusState.Programmatic);
        }

        private void StartEdit(ZapMessage source)
        {
            ClearReply();
            _editing = source;
            ReplyWho.Text = "a editar";
            ReplyText.Text = source.Text ?? string.Empty;
            ReplyBar.Visibility = Visibility.Visible;
            Input.Text = source.Text ?? string.Empty;
            Input.SelectionStart = Input.Text.Length;
            Input.Focus(FocusState.Programmatic);
            ShowAction();
        }

        private void ClearReply()
        {
            _replyTo = null;
            if (_editing != null) { _editing = null; Input.Text = string.Empty; }
            ReplyBar.Visibility = Visibility.Collapsed;
            ShowAction();
        }

        private void CancelReply_Click(object sender, RoutedEventArgs e) { ClearReply(); }

        // ---- a message's menu ----

        private void Bubble_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) BubbleMenu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Bubble_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) BubbleMenu(sender as FrameworkElement);
        }

        private void BubbleMenu(FrameworkElement element)
        {
            Bubble b = element != null ? element.DataContext as Bubble : null;
            ZapClient client = AppCore.Client;
            if (b == null || b.Source == null || client == null) return;
            ZapMessage m = b.Source;
            MenuFlyout menu = new MenuFlyout();
            string plain = m.Media != null ? m.Media.Caption : m.Text;

            if (_unsent.Contains(m.Id))
            {
                if (m.Status != "falhou") return;
                Add(menu, "tentar de novo", () => Retry(m.Id));
                Add(menu, "remover", () => Discard(m.Id));
                menu.ShowAt(element);
                return;
            }
            if (m.Deleted) return;

            string who = m.FromMe ? "tu" : (!string.IsNullOrEmpty(b.Sender) ? b.Sender : client.Chats.DisplayName(_jid));
            Add(menu, "responder", () => StartReply(m, who));

            MenuFlyoutSubItem react = new MenuFlyoutSubItem { Text = "reagir" };
            foreach (string emoji in Emojis)
            {
                string chosen = emoji;
                MenuFlyoutItem one = new MenuFlyoutItem { Text = emoji, FontFamily = new FontFamily("Segoe UI Emoji") };
                one.Click += (s, a) => Do("a reagir...", c => c.ReactAsync(m, chosen));
                react.Items.Add(one);
            }
            if (!string.IsNullOrEmpty(m.Reactions) && client.MyJid != null && m.Reactions.Contains(client.MyJid + "="))
            {
                MenuFlyoutItem none = new MenuFlyoutItem { Text = "tirar a reação" };
                none.Click += (s, a) => Do("a tirar a reação...", c => c.ReactAsync(m, string.Empty));
                react.Items.Add(none);
            }
            menu.Items.Add(react);

            // the addresses written in the message open in our browser
            foreach (Uri link in Rocka.Links.Find(plain))
            {
                Uri go = link;
                Add(menu, "abrir " + go.Host, () => { Task opening = Rocka.Links.OpenAsync(go); });
            }

            if (!string.IsNullOrEmpty(plain))
            {
                Add(menu, "copiar", () =>
                {
                    DataPackage package = new DataPackage();
                    package.SetText(plain);
                    Clipboard.SetContent(package);
                });
            }
            Add(menu, "reencaminhar", () => Forward(m));
            if (m.Media != null && m.Media.Kind != "audio") Add(menu, "guardar no telemóvel", () => SaveMedia(b));
            if (_query.Length > 0) Add(menu, "ver na conversa", () => CloseSearch(m));

            if (m.FromMe)
            {
                // WhatsApp takes an edit for 15 minutes after the message was sent
                if (m.Media == null && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - m.Timestamp < 15 * 60) Add(menu, "editar", () => StartEdit(m));
                Add(menu, "apagar para todos", async () =>
                {
                    if (await Zap.Ui.ConfirmAsync("Apagar para todos?", "A mensagem desaparece para ti e para quem a recebeu.", "apagar"))
                        Do("a apagar...", c => c.DeleteForEveryoneAsync(m));
                });
            }
            menu.ShowAt(element);
        }

        private static void Add(MenuFlyout menu, string text, Action act)
        {
            MenuFlyoutItem item = new MenuFlyoutItem { Text = text };
            item.Click += (s, a) => act();
            menu.Items.Add(item);
        }

        // ---- forward ----

        private async void Forward(ZapMessage m)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            List<ZapChat> chats = client.Chats.GetChats(true).Where(c => c.Jid != _jid).Take(60).ToList();
            ListView list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 340 };
            foreach (ZapChat c in chats) list.Items.Add(client.Chats.DisplayName(c.Jid));
            ContentDialog d = new ContentDialog { Title = "Reencaminhar para", Content = list, PrimaryButtonText = "enviar", SecondaryButtonText = "cancelar" };
            ContentDialogResult result;
            try { result = await d.ShowAsync(); } catch (Exception) { return; }
            if (result != ContentDialogResult.Primary || list.SelectedIndex < 0) return;
            string target = chats[list.SelectedIndex].Jid;
            string name = client.Chats.DisplayName(target);

            if (m.Media == null) { Do("a reencaminhar para " + name + "...", c => c.SendTextAsync(target, m.Text)); return; }
            ShowSub("a reencaminhar para " + name + "...");
            try
            {
                StorageFile file = await Media.FileAsync(client, m);
                if ((await file.GetBasicPropertiesAsync()).Size > MaxFileBytes) { ShowSub("Ficheiro grande demais para reencaminhar (máximo 24 MB)."); return; }
                byte[] data = (await FileIO.ReadBufferAsync(file)).ToArray();
                ZapMedia media = m.Media;
                if (media.Kind == "image" && !string.IsNullOrEmpty(media.Thumb))
                {
                    byte[] thumb = Convert.FromBase64String(media.Thumb);
                    await Task.Run(() => client.SendPhotoAsync(target, data, thumb, 0, 0, media.Caption));
                }
                else
                {
                    string fileName = string.IsNullOrEmpty(media.FileName) ? file.Name : media.FileName;
                    await Task.Run(() => client.SendFileAsync(target, data, fileName, media.MimeType, media.Caption));
                }
                ShowSub(null);
            }
            catch (Exception ex) { if (!Later(ex)) ShowSub("Não reencaminhei: " + Rocka.Falhas.Say(ex)); }
        }

        // ---- attachments of a message ----

        // Runs of messages, as Windows Phone's Messaging draws them: the same person, the same day, less than 3 minutes between
        // messages. Only the edges of a run get the tail, the name (in groups) and the wider gap (Rocka.Ui.MessageBubble).
        private static void MarkRuns(List<Bubble> rows, string chatJid)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                Bubble b = rows[i];
                if (b.IsDay || b.Source == null) continue;
                Bubble prev = i > 0 && !rows[i - 1].IsDay ? rows[i - 1] : null;
                Bubble next = i + 1 < rows.Count && !rows[i + 1].IsDay ? rows[i + 1] : null;
                b.SetRun(prev == null || !SameRun(prev, b, chatJid), next == null || !SameRun(b, next, chatJid));
            }
        }

        private static bool SameRun(Bubble a, Bubble b, string chatJid)
        {
            if (a.Source == null || b.Source == null || a.Mine != b.Mine || a.Jumbo || b.Jumbo) return false;
            if (!a.Mine && (a.Source.SenderJid ?? chatJid) != (b.Source.SenderJid ?? chatJid)) return false;
            return Math.Abs(b.Source.Timestamp - a.Source.Timestamp) <= 180;
        }

        private void Bubble_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            Bubble b = element != null ? element.DataContext as Bubble : null;
            if (b == null || b.Source == null) return;
            if (_query.Length > 0) { CloseSearch(b.Source); return; }
            if (b.Source.Poll != null && !b.Source.Deleted) { VotePoll(b.Source); return; }
            if (b.Source.Media != null && !b.Source.Deleted && !_unsent.Contains(b.Source.Id)) OpenMedia(b);
            else if (_unsent.Contains(b.Source.Id) && b.Source.Status == "falhou") Retry(b.Source.Id);
        }

        // a poll: its options to tick (one or several), with the counts so far; "votar" sends it
        private async void VotePoll(ZapMessage m)
        {
            ZapClient client = AppCore.Client;
            ZapPoll poll = m.Poll;
            if (client == null || poll == null || poll.Options == null) return;
            if (poll.Secret == null) { ShowSub("Esta sondagem chegou sem a chave: vota no telemóvel principal."); return; }
            List<int> mine = poll.PicksOf(PollMe(client));
            StackPanel panel = new StackPanel();
            List<Windows.UI.Xaml.Controls.Primitives.ToggleButton> boxes = new List<Windows.UI.Xaml.Controls.Primitives.ToggleButton>();
            for (int i = 0; i < poll.Options.Count; i++)
            {
                int n = poll.Count(i);
                string label = poll.Options[i] + (n > 0 ? "  · " + n : string.Empty);
                Windows.UI.Xaml.Controls.Primitives.ToggleButton box = poll.Multi
                    ? (Windows.UI.Xaml.Controls.Primitives.ToggleButton)new CheckBox { Content = label, IsChecked = mine.Contains(i) }
                    : new RadioButton { Content = label, IsChecked = mine.Contains(i), GroupName = "poll" };
                boxes.Add(box);
                panel.Children.Add(box);
            }
            ContentDialog d = new ContentDialog
            {
                Title = poll.Name,
                Content = new ScrollViewer { Content = panel, MaxHeight = 360 },
                PrimaryButtonText = "votar",
                SecondaryButtonText = mine.Count > 0 ? "tirar o voto" : "cancelar"
            };
            ContentDialogResult result;
            try { result = await d.ShowAsync(); } catch (Exception) { return; }
            List<int> picks = new List<int>();
            if (result == ContentDialogResult.Primary)
            {
                for (int i = 0; i < boxes.Count; i++) if (boxes[i].IsChecked == true) picks.Add(i);
                if (picks.Count == 0) return;
            }
            else if (!(result == ContentDialogResult.Secondary && mine.Count > 0)) return;
            Do(picks.Count > 0 ? "a votar..." : "a tirar o voto...", c => c.VotePollAsync(m, picks));
        }

        private static string[] PollMe(ZapClient client)
        {
            string me = client.MyJid;
            if (me != null) { int at = me.IndexOf('@'), colon = me.IndexOf(':'); if (colon > 0 && at > colon) me = me.Substring(0, colon) + me.Substring(at); }
            return new[] { me, client.MyLid };
        }

        private async void OpenMedia(Bubble b)
        {
            ZapClient client = AppCore.Client;
            ZapMessage m = b.Source;
            if (client == null) return;
            if (_playing == b) { StopPlaying(); return; }
            try
            {
                b.Note = "a descarregar...";
                StorageFile file = await Media.FileAsync(client, m);
                b.Note = null;
                if (m.Media.Kind == "image")
                {
                    _viewed = file;
                    BitmapImage image = new BitmapImage { DecodePixelWidth = 1200, DecodePixelType = DecodePixelType.Logical };   // sharp enough to zoom, without keeping a 12 MP bitmap in memory
                    using (IRandomAccessStream s = await file.OpenReadAsync()) await image.SetSourceAsync(s);
                    ViewerImage.Source = image;
                    ViewerImage.MaxWidth = ActualWidth;
                    ViewerImage.MaxHeight = ActualHeight;
                    ViewerScroll.ChangeView(0, 0, 1, true);
                    Viewer.Visibility = Visibility.Visible;
                }
                else if (m.Media.Kind == "audio")
                {
                    StopPlaying();
                    b.Note = "a preparar...";
                    StorageFile playable = await Media.PlayableAsync(file);
                    ulong size = (await playable.GetBasicPropertiesAsync()).Size;
                    AppCore.Log.Info("áudio: " + playable.Name + ", " + (size / 1024) + " KB, " + playable.ContentType);
                    int peak = await Task.Run(async () => WavPeak((await FileIO.ReadBufferAsync(playable)).ToArray()));
                    AppCore.Log.Info("áudio: nível máximo " + peak);
                    if (peak == 0) { b.Note = "Este áudio ficou em silêncio ao converter (" + (size / 1024) + " KB)."; return; }
                    _playing = b;   // set before the source: a failure right away still finds the bubble to tell
                    b.Note = "a tocar · toca para parar";
                    // the system player, not a hidden MediaElement: it does not depend on the element being laid out on screen
                    Windows.Media.Playback.MediaPlayer player = new Windows.Media.Playback.MediaPlayer { AudioCategory = Windows.Media.Playback.MediaPlayerAudioCategory.Media, Volume = 1.0 };
                    Bubble playing = b;
                    int level = peak * 100 / 32767;
                    player.MediaOpened += (s, a) =>
                    {
                        int secs = (int)s.PlaybackSession.NaturalDuration.TotalSeconds;
                        AppCore.Log.Info("áudio: aberto, " + secs + " s");
                        var t = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (_playing == playing) playing.Note = "a tocar · " + secs + " s · volume do áudio " + level + "% · toca para parar"; });
                    };
                    player.MediaEnded += (s, a) => { var t = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (_playing == playing) StopPlaying(); }); };
                    player.MediaFailed += (s, a) =>
                    {
                        AppCore.Log.Warn("áudio: o leitor recusou - " + a.Error + " " + a.ErrorMessage, null);
                        var t = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (_playing == playing) { StopPlaying(); playing.Note = "O telemóvel não toca este áudio (" + a.Error + ")"; } });
                    };
                    _player = player;
                    player.Source = Windows.Media.Core.MediaSource.CreateFromStorageFile(playable);
                    player.Play();
                }
                else
                {
                    // videos and documents go to whatever app the phone has for them
                    if (!await Windows.System.Launcher.LaunchFileAsync(file)) b.Note = "O telemóvel não tem app para abrir este ficheiro. Usa \"guardar no telemóvel\".";
                }
            }
            catch (Exception ex)
            {
                b.Note = "Não abriu: " + Rocka.Falhas.Say(ex);
                AppCore.Log.Warn("anexo: falhou", ex);
            }
        }

        // the loudest sample of a 16-bit WAV: zero means the conversion gave silence
        private static int WavPeak(byte[] wav)
        {
            int peak = 0;
            for (int i = 44; i + 1 < wav.Length; i += 2) { int v = Math.Abs((int)(short)(wav[i] | (wav[i + 1] << 8))); if (v > peak) peak = v; }
            return Math.Min(peak, 32767);
        }

        private void StopPlaying()
        {
            Windows.Media.Playback.MediaPlayer player = _player;
            _player = null;
            if (player != null) { try { player.Pause(); player.Dispose(); } catch (Exception) { } }
            Player.Stop();
            if (_playing != null) _playing.Note = null;
            _playing = null;
        }

        private void Player_Ended(object sender, RoutedEventArgs e) { StopPlaying(); }

        private void Player_Failed(object sender, ExceptionRoutedEventArgs e)
        {
            AppCore.Log.Warn("áudio: o leitor recusou - " + e.ErrorMessage, null);
            if (_playing != null) _playing.Note = "O telemóvel não toca este áudio (" + e.ErrorMessage + ")";
            _playing = null;
        }

        private async void SaveMedia(Bubble b)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            try
            {
                b.Note = "a descarregar...";
                StorageFile file = await Media.FileAsync(client, b.Source);
                b.Note = null;
                await SaveCopyAsync(file, b.Source.Media.FileName);
            }
            catch (Exception ex) { b.Note = "Não guardei: " + Rocka.Falhas.Say(ex); }
        }

        private async Task SaveCopyAsync(StorageFile file, string suggested)
        {
            FileSavePicker picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            string name = string.IsNullOrEmpty(suggested) ? file.Name : suggested;
            string extension = name.LastIndexOf('.') > 0 ? name.Substring(name.LastIndexOf('.')) : file.FileType;
            picker.SuggestedFileName = name.LastIndexOf('.') > 0 ? name.Substring(0, name.LastIndexOf('.')) : name;
            picker.FileTypeChoices.Add("ficheiro", new List<string> { string.IsNullOrEmpty(extension) ? ".bin" : extension });
            StorageFile target = await picker.PickSaveFileAsync();
            if (target == null) return;
            await file.CopyAndReplaceAsync(target);
            ShowSub("Guardado: " + target.Name);
        }

        private void CloseViewer()
        {
            Viewer.Visibility = Visibility.Collapsed;
            ViewerImage.Source = null;
            _viewed = null;
        }

        private void ViewerClose_Click(object sender, RoutedEventArgs e) { CloseViewer(); }

        private async void ViewerSave_Click(object sender, RoutedEventArgs e)
        {
            if (_viewed == null) return;
            try { await SaveCopyAsync(_viewed, null); }
            catch (Exception ex) { ShowSub("Não guardei: " + Rocka.Falhas.Say(ex)); }
        }

        // ---- sending files ----

        private void Attach_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout menu = new MenuFlyout();
            Add(menu, "câmara", TakePhoto);   // straight from the conversation, as on the WhatsApp
            Add(menu, "foto", PickPhoto);
            Add(menu, "filmar", TakeVideo);
            Add(menu, "vídeo", PickVideo);
            Add(menu, "ficheiro", PickFile);
            menu.ShowAt(sender as FrameworkElement);
        }

        private async void PickPhoto()
        {
            FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".gif");
            StorageFile file;
            try { file = await picker.PickSingleFileAsync(); }
            catch (Exception ex) { ShowSub("Não consegui abrir as fotografias: " + Rocka.Falhas.Say(ex)); return; }
            if (file == null) return;
            await SendPhotoAsync(file);
        }

        // the phone's own camera screen; the photo taken goes the same way as one picked from the gallery
        private async void TakePhoto()
        {
            StorageFile file;
            try
            {
                Windows.Media.Capture.CameraCaptureUI camera = new Windows.Media.Capture.CameraCaptureUI();
                camera.PhotoSettings.Format = Windows.Media.Capture.CameraCaptureUIPhotoFormat.Jpeg;
                camera.PhotoSettings.AllowCropping = false;
                file = await camera.CaptureFileAsync(Windows.Media.Capture.CameraCaptureUIMode.Photo);
            }
            catch (Exception ex) { ShowSub("Não consegui abrir a câmara: " + Rocka.Falhas.Say(ex)); return; }
            if (file == null) return;
            await SendPhotoAsync(file);
        }

        // the photo as it will be seen, with a box for its words (the ones already typed come in it); null when it is not sent
        private async Task<string> PreviewPhotoAsync(StorageFile file, string words, string question = "Enviar esta foto?")
        {
            Image picture = new Image { MaxHeight = 280, Stretch = Windows.UI.Xaml.Media.Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            try
            {
                using (Windows.Storage.FileProperties.StorageItemThumbnail thumb = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.PicturesView, 520))
                {
                    BitmapImage bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(thumb);
                    picture.Source = bitmap;
                }
            }
            catch (Exception) { }   // no picture to show: the words and the buttons are still there
            TextBox box = new TextBox { Text = words ?? string.Empty, PlaceholderText = "legenda (opcional)", TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 110, Margin = new Thickness(0, 10, 0, 0), InputScope = new Windows.UI.Xaml.Input.InputScope { Names = { new Windows.UI.Xaml.Input.InputScopeName(Windows.UI.Xaml.Input.InputScopeNameValue.Chat) } } };
            StackPanel content = new StackPanel();
            content.Children.Add(picture);
            content.Children.Add(box);
            ContentDialog dialog = new ContentDialog { Title = question, Content = new ScrollViewer { Content = content, MaxHeight = 440 }, PrimaryButtonText = "enviar", SecondaryButtonText = "cancelar" };
            try { return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text.Trim() : null; }
            catch (Exception) { ShowSub("Não consegui mostrar a pré-visualização; tenta outra vez."); return null; }   // another dialog was open: nothing is sent
        }

        private async System.Threading.Tasks.Task SendPhotoAsync(StorageFile file)
        {
            string jid = _jid;
            string typed = Input.Text.Trim();
            string caption = await PreviewPhotoAsync(file, typed);
            if (caption == null) return;
            ZapClient client = AppCore.Client;   // read after the question: it can stay open for a while
            if (client == null) { ShowSub("Sem ligação ao WhatsApp."); return; }   // a connection still opening is waited for when sending
            ShowSub("a enviar a foto... (espera pela ligação, se for preciso)");
            try
            {
                await PhotoPrep.PrepareAsync(file, jid);   // reduced and with its thumbnail, as WhatsApp wants them
                Outbox.Ready = false;
                int width = Outbox.Width, height = Outbox.Height;
                byte[] main = await PhotoPrep.ReadAsync(Outbox.MainFile);
                byte[] thumb = await PhotoPrep.ReadAsync(Outbox.ThumbFile);
                await Task.Run(() => client.SendPhotoAsync(jid, main, thumb, width, height, caption.Length > 0 ? caption : null));
                if (typed.Length > 0 && caption == typed && Input.Text.Trim() == typed) Input.Text = string.Empty;   // words that did not go stay in the box
                ShowSub(null);
                Rebuild(true);
            }
            catch (Exception ex)
            {
                string why = Rocka.Falhas.Say(ex);
                if (Later(ex)) { if (typed.Length > 0 && caption == typed && Input.Text.Trim() == typed) Input.Text = string.Empty; Rebuild(true); }
                else ShowSub("A foto não foi enviada: " + why);
                AppCore.Log.Warn("foto: envio falhou (" + file.FileType + ", " + why + ")", ex);
            }
        }

        private async void PickVideo()
        {
            FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.VideosLibrary };
            foreach (string kind in new[] { ".mp4", ".m4v", ".mov", ".3gp", ".wmv" }) picker.FileTypeFilter.Add(kind);
            StorageFile file;
            try { file = await picker.PickSingleFileAsync(); }
            catch (Exception ex) { ShowSub("Não consegui abrir os vídeos: " + Rocka.Falhas.Say(ex)); return; }
            if (file != null) await SendVideoAsync(file);
        }

        private async void TakeVideo()
        {
            StorageFile file;
            try
            {
                Windows.Media.Capture.CameraCaptureUI camera = new Windows.Media.Capture.CameraCaptureUI();
                camera.VideoSettings.Format = Windows.Media.Capture.CameraCaptureUIVideoFormat.Mp4;
                camera.VideoSettings.MaxDurationInSeconds = 180;
                file = await camera.CaptureFileAsync(Windows.Media.Capture.CameraCaptureUIMode.Video);
            }
            catch (Exception ex) { ShowSub("Não consegui abrir a câmara: " + Rocka.Falhas.Say(ex)); return; }
            if (file != null) await SendVideoAsync(file);
        }

        // asked first, as a photo is; a large one is made smaller on the phone, which takes a while and says how far it is
        private async Task SendVideoAsync(StorageFile file)
        {
            string jid = _jid;
            string typed = Input.Text.Trim();
            string caption = await PreviewPhotoAsync(file, typed, "Enviar este vídeo?");
            if (caption == null) return;
            VideoPrep.Ready video = null;
            // the screen stays on while it is made smaller and sent: with it off the system stops the app
            Windows.System.Display.DisplayRequest awake = null;
            try { awake = new Windows.System.Display.DisplayRequest(); awake.RequestActive(); } catch (Exception) { awake = null; }
            try
            {
                ShowSub("a preparar o vídeo...");
                video = await VideoPrep.PrepareAsync(file, p => { if (_jid == jid) ShowSub(Rocka.Lang.L("a preparar o vídeo...") + " " + p + "%"); });
                if ((await video.File.GetBasicPropertiesAsync()).Size > MaxFileBytes) throw new VideoPrep.Refused(Rocka.Lang.L("O vídeo é grande demais, mesmo reduzido."));
                ZapClient client = AppCore.Client;
                if (client == null) throw new VideoPrep.Refused(Rocka.Lang.L("Sem ligação ao WhatsApp."));
                if (_jid == jid) ShowSub("a enviar o vídeo... (espera pela ligação, se for preciso)");
                byte[] data = (await FileIO.ReadBufferAsync(video.File)).ToArray();
                VideoPrep.Ready v = video;
                await Task.Run(() => client.SendFileAsync(jid, data, "video.mp4", "video/mp4", caption.Length > 0 ? caption : null, v.Thumb, v.Width, v.Height, v.Seconds));
                if (_jid != jid) return;   // on to another conversation meanwhile: its page is not touched
                if (typed.Length > 0 && caption == typed && Input.Text.Trim() == typed) Input.Text = string.Empty;
                ShowSub(null);
                Rebuild(true);
            }
            catch (ZapClient.SendLaterException later)
            {
                AppCore.Log.Warn("video: fica para depois", later);
                if (_jid == jid) { Later(later); if (typed.Length > 0 && caption == typed && Input.Text.Trim() == typed) Input.Text = string.Empty; Rebuild(true); }
            }
            catch (VideoPrep.Refused no) { if (_visible && _jid == jid) ShowSub(no.Message); else Notify.NotSent(jid, no.Message); }
            catch (Exception ex)
            {
                string why = Rocka.Lang.L("O vídeo não foi enviado: ") + Rocka.Falhas.Say(ex);
                if (_visible && _jid == jid) ShowSub(why); else Notify.NotSent(jid, why);
                AppCore.Log.Warn("video: envio falhou", ex);
            }
            finally
            {
                if (awake != null) try { awake.RequestRelease(); } catch (Exception) { }
                if (video != null && video.Temporary) await VideoPrep.DropAsync(video.File);
            }
        }

        private async void PickFile()
        {
            FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.List, SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            StorageFile file = await picker.PickSingleFileAsync();
            if (file == null) return;
            string jid = _jid;
            ZapClient client = AppCore.Client;
            try
            {
                if ((await file.GetBasicPropertiesAsync()).Size > MaxFileBytes) { ShowSub("Ficheiro grande demais (máximo 24 MB)."); return; }
                if (client == null) { ShowSub("Sem ligação ao WhatsApp."); return; }   // a connection still opening is waited for when sending
                ShowSub("a enviar " + file.Name + "...");
                byte[] data = (await FileIO.ReadBufferAsync(file)).ToArray();
                string name = file.Name, mime = file.ContentType;
                await Task.Run(() => client.SendFileAsync(jid, data, name, mime, null));
                ShowSub(null);
                Rebuild(true);
            }
            catch (Exception ex)
            {
                if (Later(ex)) Rebuild(true); else ShowSub("O ficheiro não foi enviado: " + Rocka.Falhas.Say(ex));
                AppCore.Log.Warn("ficheiro: envio falhou", ex);
            }
        }

        // ---- voice notes ----

        private async void StartRecording()
        {
            if (_recorder != null) return;
            StopPlaying();
            VoiceRecorder recorder = new VoiceRecorder();
            try
            {
                await recorder.StartAsync();
            }
            catch (Exception ex)
            {
                ShowSub(ex is UnauthorizedAccessException ? "Dá acesso ao microfone em Definições > Privacidade > Microfone." : "O microfone não arrancou: " + Rocka.Falhas.Say(ex));
                return;
            }
            _recorder = recorder;
            WriteBar.Visibility = Visibility.Collapsed;
            RecBar.Visibility = Visibility.Visible;
            RecTime.Text = "0:00";
            if (_recTimer == null)
            {
                _recTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _recTimer.Tick += (s, a) =>
                {
                    VoiceRecorder r = _recorder;
                    if (r == null) return;
                    TimeSpan t = DateTime.UtcNow - r.Started;
                    RecTime.Text = (int)t.TotalMinutes + ":" + t.Seconds.ToString("00");
                    if (t.TotalMinutes >= 5) FinishRecording(true);   // the note is held in memory: five minutes is plenty
                };
            }
            _recTimer.Start();
        }

        private void RecCancel_Click(object sender, RoutedEventArgs e) { FinishRecording(false); }

        private void RecSend_Click(object sender, RoutedEventArgs e) { FinishRecording(true); }

        private async void FinishRecording(bool send)
        {
            VoiceRecorder recorder = _recorder;
            if (recorder == null) return;
            _recorder = null;
            _recTimer.Stop();
            RecBar.Visibility = Visibility.Collapsed;
            WriteBar.Visibility = Visibility.Visible;
            string jid = _jid;
            ZapClient client = AppCore.Client;
            try
            {
                if (send) ShowSub("a preparar a nota de voz...");
                Tuple<byte[], int> note = await recorder.StopAsync(send);
                if (!send || note == null) return;
                if (client == null) { ShowSub("Sem ligação ao WhatsApp: a nota de voz não foi enviada."); return; }   // still opening: waited for when sending
                ShowSub("a enviar a nota de voz...");
                await Task.Run(() => client.SendVoiceAsync(jid, note.Item1, note.Item2));
                ShowSub(null);
                Rebuild(true);
            }
            catch (Exception ex)
            {
                if (Later(ex)) Rebuild(true); else ShowSub("A nota de voz não foi enviada: " + Rocka.Falhas.Say(ex));
                AppCore.Log.Warn("voz: falhou", ex);
            }
        }

        // ---- the conversation's own menu ----

        private void More_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            ZapChat chat = client.Chats.GetChat(_jid);
            string jid = _jid;
            MenuFlyout menu = new MenuFlyout();
            if (chat != null)
            {
                Add(menu, chat.Pinned ? "desafixar" : "fixar no topo", () => client.Chats.SetPinned(jid, !chat.Pinned));
                Add(menu, chat.Archived ? "desarquivar" : "arquivar", () => client.Chats.SetArchived(jid, !chat.Archived));
            }
            if (!_isGroup)
            {
                Add(menu, "copiar número", () =>
                {
                    DataPackage package = new DataPackage();
                    package.SetText(ChatStore.FormatJid(jid));
                    Clipboard.SetContent(package);
                });
            }
            Add(menu, "apagar conversa", async () =>
            {
                if (!await Zap.Ui.ConfirmAsync("Apagar conversa?", "A conversa é apagada deste telemóvel. O WhatsApp principal não é afetado.", "apagar")) return;
                client.Chats.RemoveChat(jid);
                if (Frame.CanGoBack) Frame.GoBack();
            });
            menu.ShowAt(sender as FrameworkElement);
        }
    }
}

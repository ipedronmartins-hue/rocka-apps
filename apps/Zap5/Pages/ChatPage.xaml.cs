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
        private bool _againEnd, _atOpen;      // the first drawing goes to what is new, or to the end
        private string _newsId;               // the first message not read yet when the conversation was opened
        private int _news, _missed;           // how many those were; how many came while reading further up
        private long _firstAt;
        private int _settle;                  // each seeking of the end stops the one before
        private ScrollViewer _viewer;
        private DispatcherTimer _playTimer, _typeTimer, _goneTimer;
        // kept past the page: a text half written with a name in it is finished later
        private static readonly Dictionary<string, List<ZapMember>> _allMembers = new Dictionary<string, List<ZapMember>>();
        private static readonly Dictionary<string, Dictionary<string, string>> _allNamed = new Dictionary<string, Dictionary<string, string>>();
        private List<ZapMember> _members;
        private Dictionary<string, string> _named = new Dictionary<string, string>();   // the names picked with @, and who they are
        private DateTime _said = DateTime.MinValue;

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

#if DEBUG
        // on the PC, with no account: an invented conversation, so the page can be seen. Never in a Release build.
        private void ShowFakes()
        {
            Title.Text = "Marta";
            Sub.Text = "a escrever…";
            Face.Fill = Zap.Ui.Face(null, 3);
            FaceInitials.Text = "M";
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3000;
            Random dice = new Random(4);
            byte[] wave = new byte[64];
            for (int i = 0; i < wave.Length; i++) wave[i] = (byte)(8 + dice.Next(90) * (0.4 + 0.6 * Math.Abs(Math.Sin(i / 5.0))));
            string sound = Convert.ToBase64String(wave);
            ZapMessage[] all =
            {
                new ZapMessage { Text = "Bom dia! Sábado sempre vais?" },
                new ZapMessage { Text = "O comboio das *nove* tem lugares, vê em www.cp.pt", Reactions = "x=👍" },
                new ZapMessage { FromMe = true, Status = "lida", Text = "Vou sim" },
                new ZapMessage { FromMe = true, Status = "entregue", Text = "Encontramo-nos na estação? Levo o lanche e o termo do café", QuotedId = "q", QuotedText = "O comboio das nove tem lugares" },
                new ZapMessage { Text = "[mensagem de voz]", Media = new ZapMedia { Kind = "audio", MediaType = "ptt", Seconds = 12, Wave = sound } },
                new ZapMessage { FromMe = true, Status = "lida", Text = "[audio]", Media = new ZapMedia { Kind = "audio", MediaType = "ptt", Seconds = 47, Wave = sound } },
                new ZapMessage { Text = "[foto]", Media = new ZapMedia { Kind = "image", Width = 1200, Height = 700 } },
                new ZapMessage { Text = "[sticker]", Media = new ZapMedia { Kind = "sticker" } },
                new ZapMessage { Text = "[documento]", Media = new ZapMedia { Kind = "document", FileName = "Bilhetes de sábado.pdf", Length = 245000 } },
                new ZapMessage { Text = "[localizacao]", Place = new ZapPlace { Latitude = 38.71, Longitude = -9.12, Name = "Santa Apolónia", Address = "Av. Infante Dom Henrique, Lisboa" } },
                new ZapMessage { FromMe = true, Status = "enviada", Text = "[contacto]", People = new List<ZapPerson> { new ZapPerson { Name = "Inês Duarte", Phones = new List<string> { "+351 900 000 000" } } } },
                new ZapMessage { FromMe = true, Status = "falhou", Text = "Até já!" },
                new ZapMessage { Text = "🎉" }
            };
            List<Bubble> built = new List<Bubble> { Bubble.Day(DateTime.Now) };
            for (int i = 0; i < all.Length; i++)
            {
                all[i].Id = "demo" + i;
                all[i].Timestamp = now + i * 40;
                if (i == 8) built.Add(Bubble.News());
                Bubble b = Bubble.From(all[i], null, null, "Marta", 15);
                if (i == 1) b.Text = b.Text + " " + Rico.Open + "@Rui" + Rico.Close;
                built.Add(b);
            }
            MarkRuns(built, "demo");
            Zap.Ui.Sync(_rows, built);
            DemoPictures();
        }

        // a sticker that went through the real decoder, when the tour left one in the app's folder
        private async void DemoPictures()
        {
            try
            {
                foreach (Bubble b in _rows.Where(r => r.Kind == "sticker"))
                {
                    byte[] webp = Convert.FromBase64String(DemoSticker);
                    WebP w = await Task.Run(() => WebP.Decode(webp));
                    WriteableBitmap bitmap = new WriteableBitmap(w.Width, w.Height);
                    byte[] px = w.Pixels;
                    for (int i = 0; i < px.Length; i += 4) for (int k = 0; k < 3; k++) px[i + k] = (byte)(px[i + k] * px[i + 3] / 255);
                    using (System.IO.Stream s = bitmap.PixelBuffer.AsStream()) s.Write(px, 0, px.Length);
                    b.Image = bitmap;
                }
            }
            catch (Exception) { }
            List.UpdateLayout();
            List.ScrollIntoView(_rows[_demoEnd ? _rows.Count - 1 : 0]);
            _demoEnd = !_demoEnd;
        }

        private static bool _demoEnd;
        private const string DemoSticker = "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";
#endif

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
#if DEBUG
            if (client == null && _jid != null && _jid.StartsWith("demo", StringComparison.Ordinal)) { ShowFakes(); return; }
#endif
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
            if (_isGroup)
            {
                _allMembers.TryGetValue(_jid, out _members);
                if (!_allNamed.TryGetValue(_jid, out _named)) _allNamed[_jid] = _named = new Dictionary<string, string>();
            }
            if (PendingDraft != null && PendingDraftChat == _jid) { Input.Text = PendingDraft; Input.SelectionStart = Input.Text.Length; }
            PendingDraft = null; PendingDraftChat = null;

            Input.AcceptsReturn = !Prefs.EnterSends;
            string draft = client.Draft(_jid);
            if (!string.IsNullOrEmpty(draft) && Input.Text.Length == 0) Input.Text = draft;
            ShowAction();

            client.Chats.Changed += OnChanged;
            client.StatusChanged += OnStatus;
            client.PresenceChanged += OnPresence;
            client.BlockedChanged += OnBlocked;
            Window.Current.VisibilityChanged += OnSeen;
            Windows.UI.ViewManagement.InputPane pane = Windows.UI.ViewManagement.InputPane.GetForCurrentView();
            pane.Showing += OnKeyboard;
            pane.Hiding += OnKeyboardGone;
            Task there = client.WatchAsync(_jid);
            _atOpen = true;
            _news = chat != null ? chat.Unread : 0;
            if (_goneTimer == null)
            {
                // messages that run out of time leave the page too, not only the phone
                _goneTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                _goneTimer.Tick += (s, a) => { ZapClient c = AppCore.Client; if (_visible && c != null && c.Chats.TimerOf(_jid) > 0) Rebuild(false); };
            }
            _goneTimer.Start();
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
                client.PresenceChanged -= OnPresence;
                client.BlockedChanged -= OnBlocked;
                Task quiet = client.TypingAsync(_jid, false);
                Task away = client.WatchAsync(null);
            }
            Window.Current.VisibilityChanged -= OnSeen;
            Windows.UI.ViewManagement.InputPane pane = Windows.UI.ViewManagement.InputPane.GetForCurrentView();
            pane.Showing -= OnKeyboard;
            pane.Hiding -= OnKeyboardGone;
            _settle++;
            GiveRoomBack();
            if (_goneTimer != null) _goneTimer.Stop();
            if (_typeTimer != null) _typeTimer.Stop();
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
            if (!string.IsNullOrEmpty(doing)) { Sub.Text = doing; _said = DateTime.UtcNow; return; }
            string words = c.StatusText ?? string.Empty;
            if (c.State == ZapState.Connected && words == "ligado") words = string.Empty;
            if (words.Length == 0 && !_isGroup && c.IsBlocked(_jid)) words = Rocka.Lang.L("bloqueado por ti");
            if (words.Length == 0) words = c.State == ZapState.Connected ? Presence(c) : null;
            if (string.IsNullOrEmpty(words)) words = _isGroup ? Rocka.Lang.L("grupo · toca para ver quem está") : ChatStore.FormatJid(_jid);
            int life = c.Chats.TimerOf(_jid);
            Sub.Text = words + (life > 0 ? "  ·  \u23F1 " + Zap.Ui.Span(life) : string.Empty);
        }

        // "online", "a escrever…", "Marta está a escrever…", or when they were last here; null when nothing is known
        private string Presence(ZapClient c)
        {
            ZapPresence p = c.PresenceOf(_jid);
            if (p == null) return null;
            string doing = p.Doing == "typing" ? Rocka.Lang.L("a escrever…") : p.Doing == "recording" ? Rocka.Lang.L("a gravar…") : p.Doing == "online" && !_isGroup ? "online" : null;
            if (doing != null) return _isGroup && p.Who != null ? c.Chats.DisplayName(p.Who).Split(' ')[0] + ": " + doing : doing;
            return p.LastSeen > 0 && !_isGroup ? Rocka.Lang.L("visto por último: ") + Zap.Ui.When(p.LastSeen) : null;
        }

        private void OnPresence(string jid)
        {
            OnUi(async () =>
            {
                ZapClient c = AppCore.Client;
                if (!_visible || c == null || !c.Chats.Same(jid, _jid)) return;
                // something just said to the person (a failure, a sending) is not wiped off by it
                if ((DateTime.UtcNow - _said).TotalSeconds > 6) ShowSub(null);
                await Task.Delay(21000);   // a writing that nothing follows is over by then
                if (_visible && (DateTime.UtcNow - _said).TotalSeconds > 6) ShowSub(null);
            });
        }

        // "online" is said only with the conversation in front: with the screen off or in another app the main phone must alert again
        private void OnSeen(object sender, VisibilityChangedEventArgs e)
        {
            ZapClient c = AppCore.Client;
            if (c == null) return;
            if (!e.Visible) { Task quiet = c.TypingAsync(_jid, false); }
            Task told = c.WatchAsync(e.Visible && _visible ? _jid : null);
            // back on the screen with no keyboard: its room is not left empty
            if (e.Visible && Room.Margin.Bottom > 0 && Windows.UI.ViewManagement.InputPane.GetForCurrentView().OccludedRect.Height < 1) GiveRoomBack();
            if (e.Visible && _visible) Rebuild(false);   // what came meanwhile is read now
        }

        // ---- the keyboard ----

        // the page gives the keyboard its room, instead of the system pushing the whole page (and the name on top) off the screen
        private void OnKeyboard(Windows.UI.ViewManagement.InputPane pane, Windows.UI.ViewManagement.InputPaneVisibilityEventArgs e)
        {
            object focused = FocusManager.GetFocusedElement();
            // a box in a dialog: the system's own way. Anything else is this page's, even when the focus is still on its way to the box:
            // left to the system, it pushed the page up and never brought it back
            if (focused is TextBox && focused != Input && focused != SearchBox) return;
            try
            {
                double bottom = TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0)).Y + ActualHeight;
                bool end = AtEnd();
                Room.Margin = new Thickness(0, 0, 0, Math.Max(0, bottom - e.OccludedRect.Top));
                e.EnsuredFocusedElementInView = true;
                if (end) { List.UpdateLayout(); ToEnd(); }
                WatchKeyboard();
            }
            catch (Exception ex) { AppCore.Log.Warn("conversa: teclado", ex); }
        }

        private void OnKeyboardGone(Windows.UI.ViewManagement.InputPane pane, Windows.UI.ViewManagement.InputPaneVisibilityEventArgs e)
        {
            if (Room.Margin.Bottom == 0) return;
            GiveRoomBack();   // not said as handled: if the system had moved the page too, it must put it back
        }

        private DispatcherTimer _keyboardTimer;
        private int _keyboardAway;
        private bool _keyboardSeen;   // the phone did say, by asking, that this keyboard takes room: only then is "none" believed

        // the phone does not always say that the keyboard left (screen off, another app, a picker): while its room
        // is taken, the page looks for itself, so no black hole is left where the keyboard was
        private void WatchKeyboard()
        {
            if (_keyboardTimer == null)
            {
                _keyboardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _keyboardTimer.Tick += (s, a) =>
                {
                    if (Room.Margin.Bottom == 0) { _keyboardTimer.Stop(); return; }
                    bool gone = Windows.UI.ViewManagement.InputPane.GetForCurrentView().OccludedRect.Height < 1;
                    // twice in a row: while it is still coming up it may say it takes no room
                    if (!gone) { _keyboardSeen = true; _keyboardAway = 0; }
                    else
                    {
                        _keyboardAway++;
                        object focused = FocusManager.GetFocusedElement();
                        if (_keyboardSeen ? _keyboardAway >= 2 : _keyboardAway >= 5 && focused != Input && focused != SearchBox) GiveRoomBack();
                    }
                };
            }
            _keyboardAway = 0;
            _keyboardSeen = false;
            _keyboardTimer.Start();
        }

        private void GiveRoomBack()
        {
            if (_keyboardTimer != null) _keyboardTimer.Stop();
            Room.Margin = new Thickness(0);
        }

        private void Head_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (!_isGroup || _jid == null) return;
            for (DependencyObject o = e.OriginalSource as DependencyObject; o != null; o = VisualTreeHelper.GetParent(o)) if (o is Button) return;
            Frame.Navigate(typeof(GroupPage), _jid);
        }

        // ---- the list ----

        private void OnChanged()
        {
            if (_changed) return;
            _changed = true;
            Task.Delay(250).ContinueWith(t => OnUi(() => RebuildBetweenKeys(0)));
        }

        private DateTime _lastKey;

        // drawing the list while a word is being typed makes the letters lag behind: it waits for a short pause, 3 s at most
        private async void RebuildBetweenKeys(int waited)
        {
            if (waited < 3000 && (DateTime.UtcNow - _lastKey).TotalMilliseconds < 700)
            {
                await Task.Delay(300);
                RebuildBetweenKeys(waited + 300);
                return;
            }
            _changed = false;
            if (_visible) Rebuild(false);
        }

        private async void Rebuild(bool toEnd)
        {
            if (_building) { _again = true; _againEnd |= toEnd; return; }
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
                    // that one disappeared: from the next that is left, not from the last page
                    if (start < 0 && _firstId != null) for (int i = 0; i < all.Count; i++) if (all[i].Timestamp >= _firstAt) { start = i; break; }
                    if (start < 0) start = Math.Max(0, all.Count - PageSize);
                    start = Math.Max(0, start - _extra);
                    _extra = 0;
                    _firstId = all.Count > start ? all[start].Id : null;
                    _firstAt = all.Count > start ? all[start].Timestamp : 0;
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
                if (_atOpen && _news > 0 && _query.Length == 0)
                {
                    int left = _news;
                    for (int i = shown.Count - 1; i >= 0 && left > 0; i--) if (!shown[i].FromMe) { _newsId = shown[i].Id; left--; }
                }
                foreach (ZapMessage m in shown)
                {
                    DateTime day = Zap.Ui.FromUnix(m.Timestamp).Date;
                    if (day != lastDay) { built.Add(Bubble.Day(day)); lastDay = day; }
                    if (m.Id == _newsId && _query.Length == 0) built.Add(Bubble.News());
                    string sender = null;
                    Brush senderBrush = null;
                    if (_isGroup && !m.FromMe && !string.IsNullOrEmpty(m.SenderJid) && m.SenderJid != jid)
                    {
                        sender = store.DisplayName(m.SenderJid);
                        senderBrush = Zap.Ui.Slot(store.ColorSlot(m.SenderJid));
                    }
                    string quoteWho = null;
                    if (!string.IsNullOrEmpty(m.QuotedId))
                        quoteWho = m.QuotedSender == me || (client.MyLid != null && m.QuotedSender == client.MyLid) ? Rocka.Lang.L("tu") : (string.IsNullOrEmpty(m.QuotedSender) ? "mensagem" : store.DisplayName(m.QuotedSender));
                    Bubble b = Bubble.From(m, sender, senderBrush, quoteWho, size);
                    ImageSource thumb;
                    if (_thumbs.TryGetValue(m.Id, out thumb)) b.Image = thumb;
                    built.Add(b);
                }

                MarkRuns(built, jid);
                bool wasEnd = _rows.Count == 0 || AtEnd();
                string lastWas = LastId();
                HashSet<string> had = new HashSet<string>(_rows.Where(r => r.Source != null).Select(r => r.Source.Id));
                Zap.Ui.Sync(_rows, built);
                if (_playing != null)
                {
                    // the row of what is being heard may have been drawn again (it was marked as read): the playing goes on in the new one
                    Bubble now = _rows.FirstOrDefault(r => r.Source != null && r.Source.Id == _playing.Source.Id);
                    if (now != null && now != _playing) { now.Playing = true; now.Played = _playing.Played; _playing = now; }
                }
                Older.Visibility = older ? Visibility.Visible : Visibility.Collapsed;
                LoadThumbs();
                if (Window.Current.Visible) { Task read = Task.Run(() => client.MarkChatRead(jid)); }   // with the screen off nobody read it; it goes through the whole conversation, so not on the screen's thread

                if (_rows.Count > 0)
                {
                    bool more = LastId() != lastWas;
                    if (_keepId != null)
                    {
                        Bubble keep = _rows.FirstOrDefault(r => r.Source != null && r.Source.Id == _keepId);
                        _keepId = null;
                        if (keep != null) { _settle++; List.UpdateLayout(); List.ScrollIntoView(keep, ScrollIntoViewAlignment.Leading); }
                    }
                    else if (_atOpen && _query.Length == 0 && _news > 5 && _newsId != null && _rows.Any(r => r.IsNews))
                    {
                        List.UpdateLayout();
                        List.ScrollIntoView(_rows.First(r => r.IsNews), ScrollIntoViewAlignment.Leading);
                    }
                    else if (toEnd || (more && wasEnd)) ToEnd();
                    else if (more) { _missed += _rows.Count(r => r.Source != null && !r.Mine && !had.Contains(r.Source.Id)); ShowDown(); }   // reading further up: told, not taken away
                }
                if (_query.Length == 0) _atOpen = false;
            }
            catch (Exception ex) { AppCore.Log.Warn("conversa: falhou a montar", ex); }
            finally
            {
                _building = false;
                if (_again) { bool end = _againEnd; _again = _againEnd = false; Rebuild(end); }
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
                if (b.Image != null || !b.HasThumb || !b.HasPicture) continue;
                try
                {
                    ImageSource image = await Media.ThumbAsync(b.Thumb);
                    _thumbs[b.Source.Id] = image;
                    b.Image = image;
                }
                catch (Exception) { }
            }
            PrefetchPhotos();
        }

        private bool _prefetching;
        private readonly HashSet<string> _sharp = new HashSet<string>();

        // The last photos of the conversation, fetched behind (one at a time, newest first) and shown sharp in their bubble, small:
        // a touch then opens at once, as in WhatsApp. Only six, so a long chat does not fill the phone.
        private async void PrefetchPhotos()
        {
            ZapClient client = AppCore.Client;
            if (_prefetching || client == null) return;
            _prefetching = true;
            try
            {
                // the ones already sharp are not decoded again at every new message
                List<Bubble> photos = _rows.Where(b => b.Source != null && b.Source.Media != null && b.Source.Media.Kind == "image" && !b.Source.Deleted && !_unsent.Contains(b.Source.Id)).Reverse().Take(6).Where(b => !_sharp.Contains(b.Source.Id)).ToList();
                foreach (Bubble b in photos)
                {
                    if (!client.IsSocketConnected) break;
                    try
                    {
                        StorageFile file = await Media.FileAsync(client, b.Source);
                        BitmapImage sharp = new BitmapImage { DecodePixelWidth = 460, DecodePixelType = DecodePixelType.Physical };
                        using (IRandomAccessStream s = await file.OpenReadAsync()) await sharp.SetSourceAsync(s);
                        _thumbs[b.Source.Id] = sharp;
                        _sharp.Add(b.Source.Id);
                        b.Image = sharp;
                        foreach (Bubble now in _rows.Where(r => r.Source != null && r.Source.Id == b.Source.Id).ToList()) now.Image = sharp;   // the row may have been drawn again meanwhile
                    }
                    catch (Exception) { }
                }
            }
            finally { _prefetching = false; }
        }

        // stickers are fetched and opened as they come into view, one at a time
        private void List_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Bubble b = args.Item as Bubble;
            if (!args.InRecycleQueue && b != null && b.Kind == "sticker" && b.Image == null) LoadSticker(b, false);
        }

        private readonly HashSet<string> _stickers = new HashSet<string>();   // asked for already, so a failure is not tried at each scroll

        private async void LoadSticker(Bubble b, bool again)
        {
            ZapClient client = AppCore.Client;
            if (client == null || b.Source == null || b.Source.Media == null || _unsent.Contains(b.Source.Id)) return;
            string id = b.Source.Id;
            if (!_stickers.Add(id) && !again) return;
            try
            {
                StorageFile file = await Media.StickerAsync(client, b.Source);
                if (file == null || !_visible) return;
                BitmapImage picture = new BitmapImage { DecodePixelWidth = 150, DecodePixelType = DecodePixelType.Logical };
                using (IRandomAccessStream s = await file.OpenReadAsync()) await picture.SetSourceAsync(s);
                _thumbs[id] = picture;
                foreach (Bubble row in _rows.Where(r => r.Source != null && r.Source.Id == id)) row.Image = picture;   // the row may be another by now
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("autocolante: nao abriu", ex);
                if (!client.IsSocketConnected) _stickers.Remove(id);   // tried again when it comes back into view
            }
        }

        // ---- where the list is ----

        private string LastId()
        {
            for (int i = _rows.Count - 1; i >= 0; i--) if (_rows[i].Source != null) return _rows[i].Source.Id;
            return null;
        }

        private ScrollViewer Scroller()
        {
            if (_viewer != null) return _viewer;
            _viewer = FindViewer(List);
            if (_viewer != null)
            {
                _viewer.DirectManipulationStarted += (s, e) => _settle++;   // a finger on the list: it goes where the person takes it
                _viewer.ViewChanged += (s, e) => { if (!e.IsIntermediate) ShowDown(); };
            }
            return _viewer;
        }

        private bool AtEnd()
        {
            ScrollViewer v = Scroller();
            return v == null || v.ScrollableHeight - v.VerticalOffset < 160;
        }

        private void ToEnd()
        {
            if (_rows.Count == 0) return;
            List.UpdateLayout();
            List.ScrollIntoView(_rows[_rows.Count - 1]);
            SettleAtEnd();
        }

        private void ShowDown()
        {
            bool end = AtEnd();
            if (end) _missed = 0;
            Down.Visibility = end || _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            DownBox.Visibility = _missed > 0 ? Visibility.Visible : Visibility.Collapsed;
            DownCount.Text = _missed > 99 ? "99+" : _missed.ToString();
        }

        private void Down_Click(object sender, RoutedEventArgs e) { ToEnd(); }

        // long texts are measured after the first layout and push the last message off the screen: the end is sought again a few times in
        // the first second, by one seeker only, and never once the person has touched the list
        private async void SettleAtEnd()
        {
            int turn = ++_settle;
            foreach (int wait in new[] { 80, 250, 700 })
            {
                await Task.Delay(wait);
                ScrollViewer v = Scroller();
                if (turn != _settle || !_visible || _rows.Count == 0 || v == null) return;
                if (v.ScrollableHeight - v.VerticalOffset > 1) v.ChangeView(null, v.ScrollableHeight, null, true);
            }
            ShowDown();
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
            if (SearchBar.Visibility == Visibility.Collapsed) return;   // emptied on closing: the conversation is already being shown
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
            if (around != null) { _firstId = around.Id; _firstAt = around.Timestamp; _extra = 6; _keepId = around.Id; }
            Rebuild(around == null);
        }

        // ---- writing ----

        private void ShowAction()
        {
            ActionButton.Content = Input.Text.Trim().Length > 0 || _editing != null ? "" : "";   // send, or the microphone
        }

        private void Input_TextChanged(object sender, TextChangedEventArgs e)
        {
            _lastKey = DateTime.UtcNow;
            ShowAction();
            ShowNames();
            ZapClient writing = AppCore.Client;
            if (writing != null && _jid != null && Input.FocusState != FocusState.Unfocused)
            {
                if (_typeTimer == null)
                {
                    _typeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                    _typeTimer.Tick += (s, a) => { _typeTimer.Stop(); ZapClient c = AppCore.Client; if (c != null) { Task over = c.TypingAsync(_jid, false); } };
                }
                _typeTimer.Stop();
                bool on = Input.Text.Trim().Length > 0;
                string to = _jid;
                Task told = Task.Run(() => writing.TypingAsync(to, on));   // the sending is prepared off the screen's thread
                if (on) _typeTimer.Start();
            }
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
                List<string> named;
                text = Travel(text, out named);
                if (text != edited.Text) Do("a editar...", c => c.EditTextAsync(edited, text, named));
                return;
            }
            ZapMessage replyTo = _replyTo;
            Input.Text = string.Empty;
            ClearReply();
            SendText(text, replyTo);
        }

        private async void SendText(string text, ZapMessage replyTo)
        {
            ZapClient client = AppCore.Client;
            if (client == null)
            {
                // never lose what was typed: it stays in the box, with the reason
                Input.Text = text;
                ShowSub("Sem ligação ao WhatsApp: a mensagem ficou na caixa.");
                return;
            }
            string jid = _jid;
            if (!_isGroup && client.IsBlocked(jid) && await AskUnblockAsync(client, jid))
            {
                if (_jid == jid && Input.Text.Length == 0) Input.Text = text;   // what was written is not lost
                return;
            }
            if (_isGroup && text.IndexOf('@') >= 0 && _members == null) await LoadMembers(client, 5000);   // who the names are
            List<string> named;
            OutboxEntry entry = client.Queue(jid, Travel(text, out named), replyTo, false, true, named);
            if (_typeTimer != null) _typeTimer.Stop();
            Task quiet = client.TypingAsync(jid, false);
            Task cleared = Input.Text.Trim().Length > 0 && jid == _jid ? null : client.SetDraftAsync(jid, null);
            Watch(Task.Run(() => client.SendEntryAsync(entry)));
        }

        // ---- mentions ----

        private bool _askingMembers;

        // the word being written, when it begins with @: where it is, and what follows the @
        private bool Naming(out int at, out string typed)
        {
            string text = Input.Text;
            int caret = Math.Min(Input.SelectionStart, text.Length);
            at = caret > 0 ? text.LastIndexOf('@', caret - 1) : -1;
            typed = null;
            if (!_isGroup || at < 0 || caret - at > 25 || (at > 0 && !char.IsWhiteSpace(text[at - 1]))) return false;
            typed = text.Substring(at + 1, caret - at - 1);
            return typed.IndexOf('\n') < 0 && typed.IndexOf('\r') < 0;
        }

        private List<ZapMember> _offered;

        private async void ShowNames()
        {
            int at;
            string typed;
            if (!Naming(out at, out typed)) { Names.Visibility = Visibility.Collapsed; return; }
            ZapClient client = AppCore.Client;
            if (_members == null)
            {
                if (_askingMembers || client == null || !client.IsSocketConnected) return;
                await LoadMembers(client, 20000);
                if (_members == null || !_visible || !Naming(out at, out typed)) return;
            }
            string start = typed;
            _offered = _members.Where(m => !m.IsMe && !string.IsNullOrEmpty(m.Name) && (start.Length == 0 || m.Name.Split(' ').Any(w => w.StartsWith(start, StringComparison.CurrentCultureIgnoreCase)) || m.Name.StartsWith(start, StringComparison.CurrentCultureIgnoreCase))).Take(20).ToList();
            Names.ItemsSource = _offered.Select(m => m.Name).ToList();
            Names.Visibility = _offered.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async Task LoadMembers(ZapClient client, int wait)
        {
            string jid = _jid;
            _askingMembers = true;
            try
            {
                Task<ZapGroup> asked = Task.Run(() => client.GroupAsync(jid));
                if (await Task.WhenAny(asked, Task.Delay(wait)) != asked) { Task seen = asked.ContinueWith(t => t.Exception); return; }
                List<ZapMember> all = (await asked).Members;
                // each has a name of their own: two called Ana, or people of unknown name, get the end of their number too
                foreach (IGrouping<string, ZapMember> same in all.Where(m => !string.IsNullOrEmpty(m.Name)).GroupBy(m => m.Name).ToList())
                {
                    if (same.Count() == 1 && same.Key != "Contacto") continue;
                    foreach (ZapMember m in same.ToList())
                    {
                        string user = m.Jid.Split('@')[0].Split(':')[0], end = user.Substring(Math.Max(0, user.Length - 4));
                        m.Name = same.Key + " " + (same.Count(x => x.Jid.Split('@')[0].Split(':')[0].EndsWith(end, StringComparison.Ordinal)) > 1 ? user : end);
                    }
                }
                _allMembers[jid] = all;
                if (jid == _jid) _members = all;
            }
            catch (Exception ex) { AppCore.Log.Warn("grupo: nao li os membros", ex); }
            finally { _askingMembers = false; }
        }

        private void Names_ItemClick(object sender, ItemClickEventArgs e)
        {
            int at;
            string typed;
            ZapMember who = _offered == null ? null : _offered.FirstOrDefault(m => m.Name == e.ClickedItem as string);
            Names.Visibility = Visibility.Collapsed;
            if (who == null || !Naming(out at, out typed)) return;
            _named[who.Name] = who.Jid;
            string text = Input.Text;
            Input.Text = text.Substring(0, at) + "@" + who.Name + " " + text.Substring(at + 1 + typed.Length);
            Input.SelectionStart = at + who.Name.Length + 2;
            Input.Focus(FocusState.Programmatic);
        }

        /// <summary>The text as WhatsApp carries it: each "@Name" of this group as "@number", with the list of who they are.</summary>
        private string Travel(string text, out List<string> named)
        {
            named = new List<string>();
            if (!_isGroup || text.IndexOf('@') < 0) return text;
            Dictionary<string, string> all = new Dictionary<string, string>(_named);
            foreach (ZapMember m in _members ?? new List<ZapMember>()) if (!m.IsMe && !string.IsNullOrEmpty(m.Name) && !all.ContainsKey(m.Name)) all[m.Name] = m.Jid;
            foreach (KeyValuePair<string, string> p in all.OrderByDescending(x => x.Key.Length))   // "Ana Maria" before "Ana"
            {
                string mark = "@" + p.Key, number = "@" + p.Value.Split('@')[0].Split(':')[0];
                for (int i = text.IndexOf(mark, StringComparison.Ordinal); i >= 0; i = text.IndexOf(mark, i + 1, StringComparison.Ordinal))
                {
                    int end = i + mark.Length;
                    if ((end < text.Length && char.IsLetterOrDigit(text[end])) || (i > 0 && char.IsLetterOrDigit(text[i - 1]))) continue;
                    text = text.Substring(0, i) + number + text.Substring(end);
                    if (!named.Contains(p.Value)) named.Add(p.Value);
                }
                // already as a number (an edit where two people share the name)
                if (!named.Contains(p.Value) && System.Text.RegularExpressions.Regex.IsMatch(text, @"(?<![\w@])" + number + @"(?!\d)")) named.Add(p.Value);
            }
            return text;
        }

        private async void Retry(string id)
        {
            ZapClient client = AppCore.Client;
            if (client != null && !await AskUnblockAsync(client, _jid)) Watch(Task.Run(() => client.RetryAsync(id)));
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
            Rebuild(false);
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
            ReplyText.Text = string.IsNullOrEmpty(source.Text) ? Rocka.Lang.L("mensagem") : Zap.Ui.Brief(source.Text);
            ReplyBar.Visibility = Visibility.Visible;
            Input.Focus(FocusState.Programmatic);
        }

        private void StartEdit(ZapMessage source)
        {
            ClearReply();
            _editing = source;
            string words = Named(source.Text);
            ReplyWho.Text = "a editar";
            ReplyText.Text = words;
            ReplyBar.Visibility = Visibility.Visible;
            Input.Text = words;
            Input.SelectionStart = Input.Text.Length;
            Input.Focus(FocusState.Programmatic);
            ShowAction();
        }

        // the text with names, remembering who each one is, so the edit still mentions them
        private string Named(string text)
        {
            ZapClient client = AppCore.Client;
            if (client == null || string.IsNullOrEmpty(text) || text.IndexOf('@') < 0) return text ?? string.Empty;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"@(\d{6,20})(?!\d)"))
                foreach (string server in new[] { "@lid", "@s.whatsapp.net" })
                {
                    string jid = m.Groups[1].Value + server, name = client.Chats.WithNames(m.Value, null);
                    if (name == m.Value) continue;
                    string known;
                    // two people of the same name: the numbers stay, so neither is taken for the other
                    if (_named.TryGetValue(name.Substring(1), out known) && !client.Chats.Same(known, jid)) return text;
                    // the address the group knows them by: the one whose number is in the text
                    if (server == "@lid" ? client.Chats.MainJid(jid) != jid || client.Chats.DisplayName(jid) == name.Substring(1) : !_named.ContainsKey(name.Substring(1))) _named[name.Substring(1)] = jid;
                }
            return client.Chats.WithNames(text, null);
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
            string plain = m.Media != null ? m.Media.Caption : m.Place != null || m.People != null ? null : client.Readable(m.Text, Rocka.Lang.L("tu"));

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
            if (m.Place == null && m.People == null) Add(menu, "reencaminhar", () => Forward(m));   // those would arrive as words only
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
            List<ZapChat> chats = client.Chats.GetChats(true).Where(c => c.Jid != _jid && !client.IsBlocked(c.Jid)).Take(60).ToList();
            ListView list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 340 };
            foreach (ZapChat c in chats) list.Items.Add(client.Chats.DisplayName(c.Jid));
            ContentDialog d = new ContentDialog { Title = "Reencaminhar para", Content = list, PrimaryButtonText = "enviar", SecondaryButtonText = "cancelar" };
            ContentDialogResult result;
            try { result = await d.ShowAsync(); } catch (Exception) { return; }
            if (result != ContentDialogResult.Primary || list.SelectedIndex < 0) return;
            string target = chats[list.SelectedIndex].Jid;
            string name = client.Chats.DisplayName(target);

            if (m.Media == null) { string words = client.Readable(m.Text, client.Chats.DisplayName(client.MyJid)); Do("a reencaminhar para " + name + "...", c => c.SendTextAsync(target, words)); return; }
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
                    string fileName = media.Kind == "sticker" ? null : string.IsNullOrEmpty(media.FileName) ? file.Name : media.FileName;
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
            if (a.Source == null || b.Source == null || a.Mine != b.Mine || a.Bare || b.Bare) return false;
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
            if (b.Source.Deleted) return;
            if (b.Source.Place != null) { OpenPlace(b.Source.Place); return; }
            if (b.Source.People != null && b.Source.People.Count > 0) { PeopleMenu(element, b.Source.People); return; }
            if (b.Kind == "sticker" && !_unsent.Contains(b.Source.Id)) { if (b.Image == null) LoadSticker(b, true); return; }
            if (b.Source.Media != null && !b.Source.Deleted && !_unsent.Contains(b.Source.Id)) OpenMedia(b);
            else if (_unsent.Contains(b.Source.Id) && b.Source.Status == "falhou") Retry(b.Source.Id);
        }

        // in the phone's maps, with the pin and its name
        private async void OpenPlace(ZapPlace place)
        {
            System.Globalization.CultureInfo plain = System.Globalization.CultureInfo.InvariantCulture;
            string lat = place.Latitude.ToString("0.######", plain), lon = place.Longitude.ToString("0.######", plain);
            string name = Uri.EscapeDataString((string.IsNullOrWhiteSpace(place.Name) ? Rocka.Lang.L("localização") : place.Name).Replace('_', ' ').Replace('~', ' '));
            try
            {
                if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("bingmaps:?collection=point." + lat + "_" + lon + "_" + name + "&cp=" + lat + "~" + lon + "&lvl=16"))) ShowSub("Não há nenhuma app de mapas para abrir a localização.");
            }
            catch (Exception ex) { ShowSub("Não abri o mapa: " + Rocka.Falhas.Say(ex)); }
        }

        // what can be done with a contact someone sent: talk, call, keep, copy
        private void PeopleMenu(FrameworkElement element, List<ZapPerson> people)
        {
            MenuFlyout menu = new MenuFlyout();
            foreach (ZapPerson one in people.Take(10))
            {
                ZapPerson p = one;
                IList<MenuFlyoutItemBase> into = menu.Items;
                if (people.Count > 1) { MenuFlyoutSubItem sub = new MenuFlyoutSubItem { Text = p.Name ?? string.Empty }; menu.Items.Add(sub); into = sub.Items; }
                string number = p.Phones != null && p.Phones.Count > 0 ? p.Phones[0] : p.WhatsApp != null ? "+" + p.WhatsApp : null;
                if (p.WhatsApp != null) Put(into, "enviar mensagem", () => { AppCore.Client.Chats.SetNotify(p.WhatsApp + "@s.whatsapp.net", p.Name); Frame.Navigate(typeof(ChatPage), p.WhatsApp + "@s.whatsapp.net"); });
                if (number == null) { if (p.WhatsApp == null) Put(into, "sem número", () => { }); continue; }
                string dial = new string(number.Where(ch => (ch >= '0' && ch <= '9') || ch == '+').ToArray());
                Put(into, "ligar", async () => { try { await Windows.System.Launcher.LaunchUriAsync(new Uri("tel:" + dial)); } catch (Exception ex) { ShowSub("Não deu: " + Rocka.Falhas.Say(ex)); } });
                Put(into, "guardar nas Pessoas", () =>
                {
                    try
                    {
                        Windows.ApplicationModel.Contacts.Contact card = new Windows.ApplicationModel.Contacts.Contact { FirstName = p.Name ?? number };
                        foreach (string phone in p.Phones.DefaultIfEmpty(number)) card.Phones.Add(new Windows.ApplicationModel.Contacts.ContactPhone { Number = phone, Kind = Windows.ApplicationModel.Contacts.ContactPhoneKind.Mobile });
                        Windows.ApplicationModel.Contacts.ContactManager.ShowFullContactCard(card, new Windows.ApplicationModel.Contacts.FullContactCardOptions());
                    }
                    catch (Exception ex) { ShowSub("Não deu: " + Rocka.Falhas.Say(ex)); }
                });
                Put(into, "copiar número", () => { DataPackage package = new DataPackage(); package.SetText(number); Clipboard.SetContent(package); });
            }
            menu.ShowAt(element);
        }

        private static void Put(IList<MenuFlyoutItemBase> into, string text, Action act)
        {
            MenuFlyoutItem item = new MenuFlyoutItem { Text = text };
            item.Click += (s, a) => act();
            into.Add(item);
        }

        /// <summary>The people of that group changed: who can be named is asked for again.</summary>
        internal static void ForgetMembers(string jid) { if (jid != null) _allMembers.Remove(jid); }

        private static Dialogos.Poll _halfPoll;   // one that did not go: what was written is not lost

        private async void NewPoll()
        {
            string jid = _jid;
            ZapClient client = AppCore.Client;
            if (client == null || await AskUnblockAsync(client, jid)) return;
            Dialogos.Poll p = await Dialogos.PollAsync(_halfPoll);
            if (p == null) return;
            _halfPoll = p;
            if (_jid == jid) ShowSub("a enviar a sondagem...");
            try
            {
                await Task.Run(() => client.CreatePollAsync(jid, p.Question, p.Options, p.Several));
                _halfPoll = null;
                if (_jid != jid) return;
                ShowSub(null);
                Rebuild(true);
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("sondagem: envio falhou", ex);
                bool maybe = ex is ZapClient.MaybeSentException;
                if (maybe) _halfPoll = null;
                string why = (maybe ? string.Empty : Rocka.Lang.L("A sondagem não foi enviada: ")) + Dialogos.Why(ex);
                if (_visible && _jid == jid) { ShowSub(why); Rebuild(false); } else Notify.NotSent(jid, why);
            }
        }

        // ---- blocked ----

        // nothing goes to someone who is blocked: it is said, and unblocking is offered. True: do not send.
        private async Task<bool> AskUnblockAsync(ZapClient client, string jid)
        {
            if (_isGroup || !client.IsBlocked(jid)) return false;
            string name = client.Chats.DisplayName(jid);
            if (!await Zap.Ui.ConfirmAsync("Está bloqueado", string.Format(Rocka.Lang.L("Bloqueaste {0}. Para lhe escreveres tens de desbloquear."), name), "desbloquear")) return true;
            return !await BlockAsync(client, jid, false);
        }

        private async Task<bool> BlockAsync(ZapClient client, string jid, bool block)
        {
            if (_jid == jid) ShowSub(block ? "a bloquear..." : "a desbloquear...");
            try
            {
                await Task.Run(() => client.BlockAsync(jid, block));
                if (_jid == jid) ShowSub(null);
                return true;
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("bloquear: falhou", ex);
                if (_jid == jid) ShowSub("Não deu: " + Dialogos.Why(ex));
                return false;
            }
        }

        private void OnBlocked() { OnUi(() => { if (_visible && (DateTime.UtcNow - _said).TotalSeconds > 6) ShowSub(null); }); }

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
            if (_playing != null && _playing.Source.Id == m.Id) { StopPlaying(); return; }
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
                    b.Note = null;
                    if (!_visible) return;   // left while it was being prepared
                    StopPlaying();
                    b = _rows.FirstOrDefault(r => r.Source != null && r.Source.Id == m.Id) ?? b;   // its row may have been drawn again meanwhile
                    _playing = b;   // set before the source: a failure right away still finds the bubble to tell
                    b.Playing = true;
                    // the system player, not a hidden MediaElement: it does not depend on the element being laid out on screen
                    Windows.Media.Playback.MediaPlayer player = new Windows.Media.Playback.MediaPlayer { AudioCategory = Windows.Media.Playback.MediaPlayerAudioCategory.Media, Volume = 1.0 };
                    player.MediaEnded += (s, a) => { var t = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (_player == s) StopPlaying(); }); };
                    player.MediaFailed += (s, a) =>
                    {
                        AppCore.Log.Warn("áudio: o leitor recusou - " + a.Error + " " + a.ErrorMessage, null);
                        var t = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (_player != s) return; Bubble failed = _playing; StopPlaying(); if (failed != null) failed.Note = "O telemóvel não toca este áudio (" + a.Error + ")"; });
                    };
                    _player = player;
                    player.Source = Windows.Media.Core.MediaSource.CreateFromStorageFile(playable);
                    player.Play();
                    if (_playTimer == null)
                    {
                        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                        _playTimer.Tick += (s, a) =>
                        {
                            Windows.Media.Playback.MediaPlayer now = _player;
                            if (now == null || _playing == null) { _playTimer.Stop(); return; }
                            try { double all = now.PlaybackSession.NaturalDuration.TotalSeconds; if (all > 0) _playing.Played = Math.Min(1, now.PlaybackSession.Position.TotalSeconds / all); }
                            catch (Exception) { }
                        };
                    }
                    _playTimer.Start();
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
            if (_playTimer != null) _playTimer.Stop();
            if (_playing != null) _playing.Playing = false;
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

        private async void Attach_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client != null && _jid != null && await AskUnblockAsync(client, _jid)) return;
            MenuFlyout menu = new MenuFlyout();
            Add(menu, "câmara", TakePhoto);   // straight from the conversation, as on the WhatsApp
            Add(menu, "foto", PickPhoto);
            Add(menu, "filmar", TakeVideo);
            Add(menu, "vídeo", PickVideo);
            Add(menu, "ficheiro", PickFile);
            Add(menu, "sondagem", NewPoll);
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
            try { return await Dialogos.PreviewAsync(file, words, question); }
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
                PhotoPrep.Ready photo = await PhotoPrep.PrepareAsync(file);   // reduced and with its thumbnail, as WhatsApp wants them
                int width = photo.Width, height = photo.Height;
                byte[] main = photo.Main, thumb = photo.Thumb;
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
            StorageFile file;
            try { file = await picker.PickSingleFileAsync(); }
            catch (Exception ex) { ShowSub("Não consegui abrir os ficheiros: " + Rocka.Falhas.Say(ex)); return; }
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
            ZapClient client = AppCore.Client;
            if (client != null && !_isGroup && _jid != null && client.IsBlocked(_jid)) { await AskUnblockAsync(client, _jid); return; }   // the microphone is touched again once unblocked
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
            if (!_visible) { try { await recorder.StopAsync(false); } catch (Exception) { } return; }   // left before the microphone was ready
            _recorder = recorder;
            ZapClient heard = AppCore.Client;
            if (heard != null) { Task told = heard.TypingAsync(_jid, true, true); }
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
                    ZapClient hears = AppCore.Client;
                    if (hears != null) { Task again = hears.TypingAsync(_jid, true, true); }   // said again every eight seconds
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
            if (AppCore.Client != null) { Task over = AppCore.Client.TypingAsync(_jid, false); }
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
                if (client.IsBlocked(jid)) Add(menu, "desbloquear", async () => { await BlockAsync(client, jid, false); });
                else Add(menu, "bloquear", async () =>
                {
                    if (await Zap.Ui.ConfirmAsync("Bloquear?", string.Format(Rocka.Lang.L("{0} deixa de te poder ligar e escrever pelo WhatsApp, em todos os teus aparelhos. Não é avisado."), client.Chats.DisplayName(jid)), "bloquear")) await BlockAsync(client, jid, true);
                });
            }
            else Add(menu, "ver e gerir o grupo", () => Frame.Navigate(typeof(GroupPage), jid));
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

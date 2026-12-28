using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    // a direct conversation: read on opening, when the live connection says there is something new, and every ten seconds without that connection
    public sealed partial class ThreadPage : Page
    {
        private readonly ObservableCollection<DirectItem> _items = new ObservableCollection<DirectItem>();
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        private ThreadArgs _args;
        private bool _busy, _again;
        private DateTime _readAt;
        private string _lastId, _seenId;

        public ThreadPage()
        {
            this.InitializeComponent();
            Items.ItemsSource = _items;
            _timer.Tick += (s, e) => { if (!AoVivo.On || (DateTime.UtcNow - _readAt).TotalSeconds > 60) Load(false); };   // live: only a look now and then
            Loaded += (s, e) => Input_TextChanged(null, null);
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _args = e.Parameter as ThreadArgs;
            if (_args == null) return;
            _active = true;
            Who.Text = _args.Title ?? string.Empty;
            PaintQuiet();
            if (_args.ThreadId != null) { Load(true); _timer.Start(); }
            else Status.Text = "Escreve a primeira mensagem.";
            AoVivo.Arrived -= Live_Arrived; AoVivo.Arrived += Live_Arrived;
            AoVivo.Writes -= Live_Writes; AoVivo.Writes += Live_Writes;
            AoVivo.Start();
        }

        private void Live_Arrived(string thread, bool seen)
        {
            if (!_active || _args == null || _args.ThreadId == null || (thread != null && thread != _args.ThreadId)) return;
            if (!seen) StopWriting();
            Soon(seen ? 8 : 4);
        }

        // the first is read at once; in a burst, once every four seconds (eight when it is only a "seen")
        private async void Soon(int apart)
        {
            if (_again || !AoVivo.MayRead) return;
            _again = true;
            double wait = apart - (DateTime.UtcNow - _readAt).TotalSeconds;
            await Task.Delay(wait > 0.15 ? (int)(wait * 1000) : 150);
            for (int i = 0; i < 40 && (_busy || _texting); i++) await Task.Delay(300);   // what is being read now may not have it yet
            _again = false;
            if (_active && AoVivo.MayRead) Load(false);
        }

        private int _writing;
        private bool _texting;   // a text on its way: read after it, or it would show twice

        private async void Live_Writes(Mqttot.Writing w)
        {
            if (!_active || _args == null || w.Thread != _args.ThreadId || _sending || _args.Pending) return;
            if (!w.On) { StopWriting(); return; }
            string says = Rocka.Lang.L("a escrever...");
            if (Status.Text.Length > 0 && Status.Text != says) return;   // an error or a send in progress is worth more
            Status.Text = says;
            int turn = ++_writing;
            await Task.Delay(w.Milliseconds);
            if (turn == _writing) StopWriting();
        }

        private void StopWriting()
        {
            _writing++;
            if (Status.Text == Rocka.Lang.L("a escrever...")) Status.Text = string.Empty;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _timer.Stop();
            _active = false;
            AoVivo.Arrived -= Live_Arrived;
            AoVivo.Writes -= Live_Writes;
            StopPlaying();
            if (_player != null) { _player.Dispose(); _player = null; }
            if (_rec != null) FinishRecording(false);
        }

        // pictures and shared reels grow after the first layout and push the last message off the screen: the end is sought again a
        // few times in the first moment and a half, unless the person has scrolled up meanwhile
        private async void SettleAtEnd()
        {
            ScrollViewer v = FindViewer(Items);
            foreach (int wait in new[] { 150, 400, 800, 1500 })
            {
                await System.Threading.Tasks.Task.Delay(wait);
                if (_items.Count == 0 || v == null) return;
                if (v.ScrollableHeight - v.VerticalOffset > 400 && wait > 150) return;   // scrolled up to read: left alone
                v.ChangeView(null, v.ScrollableHeight, null, true);
            }
        }

        private static ScrollViewer FindViewer(Windows.UI.Xaml.DependencyObject root)
        {
            for (int i = 0; i < Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            {
                Windows.UI.Xaml.DependencyObject c = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                ScrollViewer found = c as ScrollViewer ?? FindViewer(c);
                if (found != null) return found;
            }
            return null;
        }

        private string _wallUrl;

        // the last photo sent in the conversation (not a shared reel or a link's cover), small: it is only a dim background
        private void PaintWall(List<DirectItem> items)
        {
            string url = null;
            for (int i = items.Count - 1; i >= 0 && url == null; i--)
                if (!string.IsNullOrEmpty(items[i].PicUrl) && string.IsNullOrEmpty(items[i].Link) && items[i].Shared == null && !items[i].IsVideo) url = items[i].PicUrl;
            if (url == null || _wallUrl != null) return;   // chosen once: the same photo comes with a new address each time it is asked for
            _wallUrl = url;
            Wall.Source = Ui.Image(url, (int)Ui.Width, 480);
        }

        private async void Load(bool first)
        {
            if (_busy || _args == null || _args.ThreadId == null) return;
            _busy = true;
            _readAt = DateTime.UtcNow;
            if (first) Status.Text = "a carregar...";
            try
            {
                List<DirectItem> raw = await Ig.ThreadAsync(_args.ThreadId);
                PaintQuiet();   // opened from a link, the inbox may only be here now
                string last = raw.Count > 0 ? raw[raw.Count - 1].Id : null;
                List<DirectItem> list = Shape(raw);   // with the day lines between days
                if (first || last != _lastId || list.Count != _items.Count)
                {
                    // the same messages as before with new ones after them: only those are added, and the list moves down only if the
                    // person was already at the end (reading older ones is never pulled away)
                    int anchor = -1;   // where, in the new list, the last real message shown is
                    if (!first)
                    {
                        string shown = null;
                        for (int i = _items.Count - 1; i >= 0 && shown == null; i--) if (_items[i].Id != "local" && !_items[i].IsDay) shown = _items[i].Id;
                        if (shown != null) for (int i = list.Count - 1; i >= 0; i--) if (list[i].Id == shown) { anchor = i; break; }
                    }
                    if (anchor >= 0)
                    {
                        ScrollViewer viewer = FindViewer(Items);
                        bool atEnd = viewer == null || viewer.VerticalOffset >= viewer.ScrollableHeight - 60;
                        if (anchor + 1 < list.Count)
                        {
                            // what the person just sent, shown at once as "local", is now the real one
                            for (int i = _items.Count - 1; i >= 0; i--) if (_items[i].Id == "local") _items.RemoveAt(i);
                            // and the day line put in for it, when nothing is left under it (the real one comes with the new messages)
                            while (_items.Count > 0 && _items[_items.Count - 1].IsDay) _items.RemoveAt(_items.Count - 1);
                            for (int i = anchor + 1; i < list.Count; i++) _items.Add(list[i]);
                        }
                        else if (list[anchor].Mine)
                            // it was already here when the sent one was added as "local"
                            for (int i = _items.Count - 1; i >= 0; i--) if (_items[i].Id == "local" && _items[i].Text == list[anchor].Text) _items.RemoveAt(i);
                        if (atEnd && _items.Count > 0)
                        {
                            Items.UpdateLayout();
                            Items.ScrollIntoView(_items[_items.Count - 1]);
                            SettleAtEnd();
                        }
                    }
                    else
                    {
                        _items.Clear();
                        foreach (DirectItem d in list) _items.Add(d);
                        if (_items.Count > 0)
                        {
                            Items.UpdateLayout();
                            Items.ScrollIntoView(_items[_items.Count - 1]);
                            SettleAtEnd();
                        }
                    }
                    _lastId = last;
                    Runs();
                    PaintWall(raw);
                }
                // what is on screen was read: told to Instagram once for each newest message that is not the person's own
                DirectItem newest = raw.Count > 0 ? raw[raw.Count - 1] : null;
                // reactions and "Visto" of the messages already on screen follow Instagram's (except one being changed now)
                Dictionary<string, DirectItem> fresh = new Dictionary<string, DirectItem>();
                foreach (DirectItem d in raw) if (!string.IsNullOrEmpty(d.Id)) fresh[d.Id] = d;
                foreach (DirectItem shown in _items)
                {
                    DirectItem f;
                    if (shown.IsDay || shown.Id == null || !fresh.TryGetValue(shown.Id, out f) || f == shown) continue;
                    if (!_reacting.Contains(shown.Id) && (shown.Reactions != f.Reactions || shown.MyReaction != f.MyReaction)) shown.SetReactions(f.Reactions, f.MyReaction);
                    shown.SetNote(f.Note);
                }
                if (newest != null && !newest.Mine && newest.Id != _seenId && !_args.Pending)
                {
                    _seenId = newest.Id;
                    Ig.Read(_args.ThreadId);
                    Task mark = Ig.MarkReadAsync(_args.ThreadId, newest.Id);
                }
                if (_timer.Interval.TotalSeconds > 10) _timer.Interval = TimeSpan.FromSeconds(10);
                if (!_sending && Status.Text != Rocka.Lang.L("a escrever...")) Status.Text = _args.Pending ? Rocka.Lang.L("Pedido de mensagem: aceita-o na lista para responder.") : string.Empty;
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = Rocka.Falhas.Say(ex);
                // busy for now (429, 5xx): asked again in two minutes; refused for good: no point in asking every ten seconds
                if (ex.Status == 429 || ex.Status >= 500) _timer.Interval = TimeSpan.FromMinutes(2);
                else _timer.Stop();
            }
            catch (Exception ex) { Status.Text = "Não carregou: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            _busy = false;
        }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            string text = Input.Text.Trim();
            if (_args == null) return;
            if (text.Length == 0) { if (!_sending) StartRecording(); return; }   // an empty box: the button is the microphone
            if (_args.Pending) { Status.Text = Rocka.Lang.L("Pedido de mensagem: aceita-o na lista para responder."); return; }
            _texting = true;
            Send.IsEnabled = false;
            Status.Text = "a enviar...";
            try
            {
                DirectItem answering = _replyTo;
                string thread;
                if (answering != null && _args.ThreadId != null) { await Ig.ReplyAsync(_args.ThreadId, answering, text); thread = _args.ThreadId; }
                else thread = await Ig.SendDirectAsync(_args.ThreadId, _args.UserId, text);
                SetReply(null);
                Input.Text = string.Empty;
                Status.Text = string.Empty;
                if (_args.ThreadId == null && thread != null) { _args.ThreadId = thread; _timer.Start(); }
                // shown at once; the next reading brings Instagram's own copy
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                DirectItem before = _items.LastOrDefault(x => !x.IsDay);
                if (before == null || Day(before.Seconds) != Day(now)) _items.Add(DirectItem.DayLine(now));
                _items.Add(new DirectItem { Id = "local", Mine = true, Text = text, Seconds = now, ReplyText = answering != null ? answering.Text : null, ReplyMine = answering != null && answering.Mine });
                Runs();
                Items.UpdateLayout();
                Items.ScrollIntoView(_items[_items.Count - 1]);
                _lastId = null;
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = ex.Unsure ? ex.Message : "Não enviada. " + Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { Status.Text = "Não enviada: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            _texting = false;
            Send.IsEnabled = true;
        }

        // ---- the day lines and the runs (docs/design.md, regra 17), as in the Zap ----

        private static DateTime Day(long seconds) { return DateTimeOffset.FromUnixTimeSeconds(DirectItem.Unix(seconds)).LocalDateTime.Date; }

        // the messages with a day line before the first of each day
        private static List<DirectItem> Shape(List<DirectItem> messages)
        {
            List<DirectItem> shaped = new List<DirectItem>(messages.Count + 4);
            DateTime? day = null;
            foreach (DirectItem m in messages)
            {
                if (m.Seconds > 0)
                {
                    DateTime d = Day(m.Seconds);
                    if (day != d) { shaped.Add(DirectItem.DayLine(m.Seconds)); day = d; }
                }
                shaped.Add(m);
            }
            return shaped;
        }

        // one tail and one wider gap per run of messages of the same person within three minutes; a day line or a big emoji breaks it
        private void Runs()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                DirectItem b = _items[i];
                if (b.IsDay) continue;
                DirectItem prev = i > 0 ? _items[i - 1] : null, next = i + 1 < _items.Count ? _items[i + 1] : null;
                b.SetRun(!Joined(prev, b), !Joined(b, next));
            }
        }

        private static bool Joined(DirectItem a, DirectItem b)
        {
            if (a == null || b == null || a.IsDay || b.IsDay || a.Jumbo || b.Jumbo) return false;
            return Rocka.Ui.Conversa.SameRun(a.Mine, a.From, DirectItem.Unix(a.Seconds), b.Mine, b.From, DirectItem.Unix(b.Seconds));
        }

        // a photo or a video taken now: the system's camera screen takes it and hands it back
        private async void Camera_Click(object sender, RoutedEventArgs e)
        {
            if (_args == null || _sending || _args.Pending) return;
            if (_args.ThreadId == null) { Status.Text = "Envia primeiro uma mensagem de texto; depois podes mandar fotos."; return; }
            try
            {
                Windows.Media.Capture.CameraCaptureUI camera = new Windows.Media.Capture.CameraCaptureUI();
                camera.PhotoSettings.Format = Windows.Media.Capture.CameraCaptureUIPhotoFormat.Jpeg;
                camera.PhotoSettings.AllowCropping = false;
                camera.VideoSettings.Format = Windows.Media.Capture.CameraCaptureUIVideoFormat.Mp4;
                camera.VideoSettings.MaxDurationInSeconds = 60;
                camera.VideoSettings.AllowTrimming = true;
                Windows.Storage.StorageFile file = await camera.CaptureFileAsync(Windows.Media.Capture.CameraCaptureUIMode.PhotoOrVideo);
                if (file == null) return;   // back without a photo
                Camera.IsEnabled = false;
                Photo.IsEnabled = false;
                _sending = true;
                await SendFileAsync(file);
                _lastId = null;
                Load(false);
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = ex.Unsure ? ex.Message : "Foto não enviada. " + Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { Status.Text = "A câmara não abriu ou a foto não seguiu: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            _sending = false;
            Camera.IsEnabled = true;
            Photo.IsEnabled = true;
        }

        // a photo from the gallery, sent into the conversation
        private async void Photo_Click(object sender, RoutedEventArgs e)
        {
            if (_args == null || _sending || _args.Pending) return;
            if (_args.ThreadId == null) { Status.Text = "Envia primeiro uma mensagem de texto; depois podes mandar fotos."; return; }
            try
            {
                Windows.Storage.Pickers.FileOpenPicker picker = new Windows.Storage.Pickers.FileOpenPicker
                { ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail, SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary };
                foreach (string type in new[] { ".jpg", ".jpeg", ".png", ".mp4", ".mov" }) picker.FileTypeFilter.Add(type);
                IReadOnlyList<Windows.Storage.StorageFile> files = await picker.PickMultipleFilesAsync();
                if (files == null || files.Count == 0) return;
                Photo.IsEnabled = false;
                Camera.IsEnabled = false;
                _sending = true;
                int n = 0;
                foreach (Windows.Storage.StorageFile file in files.Take(10))
                {
                    n++;
                    if (files.Count > 1) Status.Text = n + "/" + Math.Min(files.Count, 10) + " ";
                    await SendFileAsync(file);
                }
                _lastId = null;
                Load(false);
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = ex.Unsure ? ex.Message : "Foto não enviada. " + Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { Status.Text = "Foto não enviada: " + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            _sending = false;
            Photo.IsEnabled = true;
            Camera.IsEnabled = true;
        }

        // one photo or video, with what is being done said in the status line
        private async Task SendFileAsync(Windows.Storage.StorageFile file)
        {
            string prefix = Status.Text.EndsWith(" ") ? Status.Text : string.Empty;
            bool video = file.FileType.Equals(".mp4", StringComparison.OrdinalIgnoreCase) || file.FileType.Equals(".mov", StringComparison.OrdinalIgnoreCase);
            if (!video)
            {
                Status.Text = prefix + Rocka.Lang.L("a enviar a foto...");
                await Ig.SendPhotoAsync(_args.ThreadId, file);
            }
            else
            {
                Status.Text = prefix + Rocka.Lang.L("a preparar o vídeo...");
                Progress<string> step = new Progress<string>(s => Status.Text = prefix + (s == "configure" ? Rocka.Lang.L("o Instagram está a processar o vídeo...") : Rocka.Lang.L("a enviar o vídeo...")));
                await Ig.SendVideoAsync(_args.ThreadId, file, step);
            }
            Status.Text = string.Empty;
        }

        // ---- holding a message: react, reply, copy, unsend ----

        private static readonly string[] QuickReactions = { "❤️", "😂", "😮", "😢", "😡", "👍" };
        private DirectItem _replyTo;
        private bool _sending;   // a photo or video on its way: the ten-second reading leaves the status line alone
        private readonly HashSet<string> _reacting = new HashSet<string>();
        private int _tapSerial;

        private void SetReply(DirectItem to)
        {
            _replyTo = to;
            ReplyBar.Visibility = to == null ? Visibility.Collapsed : Visibility.Visible;
            if (to == null) return;
            ReplyWho.Text = to.Mine ? Rocka.Lang.L("a responder a ti") : Rocka.Lang.L("a responder a ") + (_args != null ? _args.Title : string.Empty);
            ReplyLine.Text = to.Text ?? (to.IsVideo ? Rocka.Lang.L("vídeo") : Rocka.Lang.L("foto"));
            Input.Focus(FocusState.Programmatic);
        }

        private void ReplyCancel_Click(object sender, RoutedEventArgs e) { SetReply(null); }

        private static DirectItem ItemOf(object sender)
        {
            FrameworkElement element = sender as FrameworkElement;
            DirectItem item = element != null ? element.DataContext as DirectItem : null;
            return item == null || item.IsDay || item.Id == "local" || string.IsNullOrEmpty(item.Id) ? null : item;
        }

        private void Bubble_Holding(object sender, Windows.UI.Xaml.Input.HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) MessageMenu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Bubble_RightTapped(object sender, Windows.UI.Xaml.Input.RightTappedRoutedEventArgs e)
        {
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) MessageMenu(sender as FrameworkElement);
        }

        // two touches: a heart, as in Instagram (two more take it back)
        private async void Bubble_DoubleTapped(object sender, Windows.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
        {
            _tapSerial++;   // the single touch waiting to open the picture does not
            DirectItem item = ItemOf(sender);
            if (item == null || _args == null || _args.ThreadId == null || _args.Pending) return;
            e.Handled = true;
            await React(item, "❤️");
        }

        private async Task React(DirectItem item, string emoji)
        {
            string beforeAll = item.Reactions, beforeMine = item.MyReaction;
            bool remove = beforeMine == emoji;
            // shown at once; put back if Instagram says no
            string others = beforeAll ?? string.Empty;
            if (beforeMine != null) { int at = others.IndexOf(beforeMine, StringComparison.Ordinal); if (at >= 0) others = others.Remove(at, beforeMine.Length); }
            others = others.Trim();
            item.SetReactions(remove ? (others.Length == 0 ? null : others) : (others + " " + emoji).Trim(), remove ? null : emoji);
            _reacting.Add(item.Id);
            try { await Ig.ReactAsync(_args.ThreadId, new DirectItem { Id = item.Id }.WithMine(beforeMine), emoji); }
            catch (IgException ex) { item.SetReactions(beforeAll, beforeMine); if (ex.NeedsLogin) { App.ToLogin(); return; } Status.Text = Rocka.Lang.L("A reação não ficou. ") + ex.Message; }
            catch (Exception ex) { item.SetReactions(beforeAll, beforeMine); Status.Text = Rocka.Lang.L("A reação não ficou: ") + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            finally { _reacting.Remove(item.Id); }
        }

        private void MessageMenu(FrameworkElement at)
        {
            DirectItem item = ItemOf(at);
            if (item == null || _args == null || _args.ThreadId == null || _args.Pending) return;
            MenuFlyout menu = new MenuFlyout();
            foreach (string emoji in QuickReactions)
            {
                string chosen = emoji;
                MenuFlyoutItem r = new MenuFlyoutItem { Text = emoji + (item.MyReaction == emoji ? "  " + Rocka.Lang.L("(tirar)") : string.Empty), FontSize = 18 };
                r.Click += async (s, a) => await React(item, chosen);
                menu.Items.Add(r);
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem reply = new MenuFlyoutItem { Text = Rocka.Lang.L("responder") };
            reply.Click += (s, a) => SetReply(item);
            menu.Items.Add(reply);
            if (!string.IsNullOrEmpty(item.Text))
            {
                MenuFlyoutItem copy = new MenuFlyoutItem { Text = Rocka.Lang.L("copiar") };
                copy.Click += (s, a) =>
                {
                    Windows.ApplicationModel.DataTransfer.DataPackage p = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    p.SetText(item.Text);
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(p);
                    Status.Text = Rocka.Lang.L("Copiado.");
                };
                menu.Items.Add(copy);
            }
            if (item.Mine)
            {
                MenuFlyoutItem unsend = new MenuFlyoutItem { Text = Rocka.Lang.L("anular envio") };
                unsend.Click += async (s, a) =>
                {
                    Windows.UI.Popups.MessageDialog ask = new Windows.UI.Popups.MessageDialog(Rocka.Lang.L("A mensagem desaparece para todos na conversa."), Rocka.Lang.L("Anular o envio?"));
                    ask.Commands.Add(new Windows.UI.Popups.UICommand(Rocka.Lang.L("anular envio")) { Id = 0 });
                    ask.Commands.Add(new Windows.UI.Popups.UICommand(Rocka.Lang.L("cancelar")) { Id = 1 });
                    ask.DefaultCommandIndex = 1; ask.CancelCommandIndex = 1;
                    Windows.UI.Popups.IUICommand chosen = await ask.ShowAsync();
                    if (chosen == null || !(chosen.Id is int) || (int)chosen.Id != 0) return;
                    try { await Ig.UnsendAsync(_args.ThreadId, item); _items.Remove(item); Runs(); Status.Text = Rocka.Lang.L("Mensagem anulada para todos."); }
                    catch (IgException ex) { if (ex.NeedsLogin) { App.ToLogin(); return; } Status.Text = ex.Message; }
                    catch (Exception ex) { Status.Text = Friendly.Pt(Rocka.Falhas.Say(ex)); }
                };
                menu.Items.Add(unsend);
            }
            try { menu.ShowAt(at); } catch (Exception) { }
        }

        // the speaker at the top: silences this conversation, on the account; crossed while it is silent. Not shown for one the inbox does not have.
        private void PaintQuiet()
        {
            Thread t = _args == null || _args.Pending ? null : Ig.LastInbox.Find(x => x.Id == _args.ThreadId);
            Quiet.Visibility = t != null ? Windows.UI.Xaml.Visibility.Visible : Windows.UI.Xaml.Visibility.Collapsed;
            if (t == null) return;
            Quiet.Content = t.Muted ? "\uE74F" : "\uE767";
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(Quiet, Rocka.Lang.L(t.Muted ? "voltar a avisar" : "silenciar (sem avisos)"));
        }

        private async void Quiet_Click(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            Thread t = Ig.LastInbox.Find(x => x.Id == _args.ThreadId);
            if (t == null) return;
            bool mute = !t.Muted;
            Quiet.IsEnabled = false;
            try
            {
                await Ig.MuteThreadAsync(t.Id, mute);
                t.Muted = mute;
                PaintQuiet();
                Status.Text = Rocka.Lang.L(mute ? "Conversa silenciada: chega na mesma, sem aviso." : "Os avisos desta conversa voltaram.");
            }
            catch (Exception ex) { Status.Text = Friendly.Pt(Rocka.Falhas.Say(ex)); }
            finally { Quiet.IsEnabled = true; }
        }

        private void Who_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            if (_args != null && !string.IsNullOrEmpty(_args.UserId)) Frame.Navigate(typeof(ProfilePage), new User { Pk = _args.UserId, Username = _args.Title });
        }

        // a shared reel or post opens inside the app; a photo or video of the chat opens full screen; anything else in the browser
        private async void Bubble_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            DirectItem item = element != null ? element.DataContext as DirectItem : null;
            if (item == null || item.IsDay) return;
            if (item.IsAudio) { TogglePlay(item); return; }
            // a second touch may follow (the heart): the opening waits a moment for it
            int serial = ++_tapSerial;
            await Task.Delay(280);
            if (serial != _tapSerial) return;
            if (item.Shared == null && string.IsNullOrWhiteSpace(item.Link) && (item.IsVideo || !string.IsNullOrEmpty(item.PicUrl)))
            {
                Frame.Navigate(typeof(MediaViewPage), item);
                return;
            }
            Post post = null;
            try
            {
                post = Ig.PostFromShared(item.Shared);
                if (post == null && !string.IsNullOrWhiteSpace(item.Link))
                {
                    Status.Text = "a abrir...";
                    post = await Ig.PostFromLinkAsync(item.Link);
                    Status.Text = string.Empty;
                }
            }
            catch (Exception) { post = null; Status.Text = string.Empty; }
            if (post != null) { Frame.Navigate(typeof(PostPage), post); return; }
            if (string.IsNullOrWhiteSpace(item.Link)) return;
            if (!await Rocka.Links.OpenAsync(item.Link)) Status.Text = "Não consegui abrir a ligação.";
        }

        // ---- voice messages: an empty box turns the send button into the microphone; a touch on a note plays it ----

        private Windows.Media.Capture.MediaCapture _rec;
        private Windows.Storage.StorageFile _recFile;
        private DateTime _recStarted;
        private DispatcherTimer _recTimer;
        private Windows.Media.Playback.MediaPlayer _player;
        private DirectItem _playingItem;
        private const int MaxVoiceSeconds = 60;   // Instagram's own limit for a voice message

        private void Input_TextChanged(object sender, TextChangedEventArgs e)
        {
            bool empty = Input.Text.Trim().Length == 0;
            Send.Content = empty ? "\uE720" : "\uE724";
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(Send, empty ? Rocka.Lang.L("gravar nota de voz") : Rocka.Lang.L("enviar"));
        }

        private bool _active, _recStarting;

        private async void StartRecording()
        {
            if (_rec != null || _recStarting || _args == null) return;
            if (_args.Pending) { Status.Text = Rocka.Lang.L("Pedido de mensagem: aceita-o na lista para responder."); return; }
            if (_args.ThreadId == null) { Status.Text = Rocka.Lang.L("Escreve primeiro uma mensagem para abrir a conversa."); return; }
            StopPlaying();
            // the first time, the phone asks for the microphone in between: one start at a time, and nothing left running if
            // the page was left meanwhile
            _recStarting = true;
            Send.IsEnabled = false;
            Windows.Media.Capture.MediaCapture capture = new Windows.Media.Capture.MediaCapture();
            Windows.Storage.StorageFile file = null;
            try
            {
                await capture.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings { StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Audio });
                file = await Windows.Storage.ApplicationData.Current.TemporaryFolder.CreateFileAsync("voz.m4a", Windows.Storage.CreationCollisionOption.GenerateUniqueName);
                await capture.StartRecordToStorageFileAsync(Windows.Media.MediaProperties.MediaEncodingProfile.CreateM4a(Windows.Media.MediaProperties.AudioEncodingQuality.Medium), file);
            }
            catch (Exception ex)
            {
                _recStarting = false;
                Send.IsEnabled = true;
                capture.Dispose();
                if (file != null) try { await file.DeleteAsync(); } catch (Exception) { }
                Status.Text = ex is UnauthorizedAccessException ? Rocka.Lang.L("Dá acesso ao microfone em Definições > Privacidade > Microfone.") : Rocka.Lang.L("O microfone não arrancou: ") + Friendly.Pt(Rocka.Falhas.Say(ex));
                return;
            }
            _recStarting = false;
            Send.IsEnabled = true;
            if (!_active)
            {
                try { await capture.StopRecordAsync(); } catch (Exception) { }
                capture.Dispose();
                try { await file.DeleteAsync(); } catch (Exception) { }
                return;
            }
            // a call, the camera taken by another app, the app put away: the recording stops without being sent
            capture.Failed += (s, a) => { Task t = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => Interrupted(capture)).AsTask(); };
            capture.RecordLimitationExceeded += s => { Task t = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => Interrupted(capture)).AsTask(); };
            Window.Current.VisibilityChanged += RecVisibility;
            _recFile = file;
            _rec = capture;
            _recStarted = DateTime.UtcNow;
            WriteBar.Visibility = Visibility.Collapsed;
            RecBar.Visibility = Visibility.Visible;
            RecTime.Text = "0:00";
            if (_recTimer == null)
            {
                _recTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _recTimer.Tick += (s, a) =>
                {
                    if (_rec == null) { _recTimer.Stop(); return; }
                    TimeSpan t = DateTime.UtcNow - _recStarted;
                    RecTime.Text = (int)t.TotalMinutes + ":" + t.Seconds.ToString("00");
                    if (t.TotalSeconds >= MaxVoiceSeconds) FinishRecording(true);
                };
            }
            _recTimer.Start();
        }

        private void Interrupted(Windows.Media.Capture.MediaCapture capture)
        {
            if (_rec != capture) return;
            FinishRecording(false);
            Status.Text = Rocka.Lang.L("Gravação interrompida.");
        }

        private void RecVisibility(object sender, Windows.UI.Core.VisibilityChangedEventArgs e) { if (!e.Visible && _rec != null) Interrupted(_rec); }

        private void RecCancel_Click(object sender, RoutedEventArgs e) { FinishRecording(false); }
        private void RecSend_Click(object sender, RoutedEventArgs e) { FinishRecording(true); }

        private async void FinishRecording(bool send)
        {
            Windows.Media.Capture.MediaCapture capture = _rec;
            Windows.Storage.StorageFile file = _recFile;
            if (capture == null) return;
            _rec = null;
            _recFile = null;
            Window.Current.VisibilityChanged -= RecVisibility;
            if (_recTimer != null) _recTimer.Stop();
            RecBar.Visibility = Visibility.Collapsed;
            WriteBar.Visibility = Visibility.Visible;
            int ms = (int)Math.Min(MaxVoiceSeconds * 1000, (DateTime.UtcNow - _recStarted).TotalMilliseconds);
            try { await capture.StopRecordAsync(); } catch (Exception) { send = false; }
            capture.Dispose();
            if (!send || ms < 800 || file == null || _args == null || _args.ThreadId == null)
            {
                if (send && ms < 800) Status.Text = Rocka.Lang.L("Nota de voz curta demais.");
                if (file != null) try { await file.DeleteAsync(); } catch (Exception) { }
                return;
            }
            _sending = true;
            Send.IsEnabled = false;
            Status.Text = Rocka.Lang.L("a enviar a nota de voz...");
            try
            {
                await Ig.SendVoiceAsync(_args.ThreadId, file, ms);
                Status.Text = string.Empty;
                _lastId = null;
                Load(false);
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                Status.Text = ex.Unsure ? ex.Message : Rocka.Lang.L("Nota de voz não enviada. ") + Rocka.Falhas.Say(ex);
            }
            catch (Exception ex) { Status.Text = Rocka.Lang.L("Nota de voz não enviada: ") + Friendly.Pt(Rocka.Falhas.Say(ex)); }
            finally
            {
                _sending = false;
                Send.IsEnabled = true;
                try { await file.DeleteAsync(); } catch (Exception) { }
            }
        }

        private void TogglePlay(DirectItem item)
        {
            bool same = _playingItem == item;
            StopPlaying();
            if (same) return;
            try
            {
                if (_player == null)
                {
                    _player = new Windows.Media.Playback.MediaPlayer();
                    _player.MediaEnded += (s, a) => { Task t = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, StopPlaying).AsTask(); };
                    _player.MediaFailed += (s, a) => { Task t = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { StopPlaying(); Status.Text = Rocka.Lang.L("Não consegui tocar a nota de voz."); }).AsTask(); };
                }
                _player.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(item.AudioUrl));
                _playingItem = item;
                item.SetPlaying(true);
                _player.Play();
            }
            catch (Exception) { StopPlaying(); Status.Text = Rocka.Lang.L("Não consegui tocar a nota de voz."); }
        }

        private void StopPlaying()
        {
            if (_playingItem != null) _playingItem.SetPlaying(false);
            _playingItem = null;
            if (_player != null) { try { _player.Pause(); _player.Source = null; } catch (Exception) { } }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI;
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
    public sealed partial class HomePage : Page
    {
        private const int All = 0, Unread = 1, Archived = 2;   // what the list of conversations shows

        private readonly ObservableCollection<ChatRow> _rows = new ObservableCollection<ChatRow>();
        private int _filter;
        private bool _pending;
        private volatile bool _visible;   // read by the searches that run beside the page

        public HomePage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;   // coming back from a conversation keeps the place in the list
            List.ItemsSource = _rows;
            MakeHub();
        }

        private void OnUi(Action a)
        {
            var ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => a());
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _visible = true;
            Notify.OpenChat = null;
            App.BackHandler = GoBack;
            if (e.NavigationMode != NavigationMode.Back) Forget();   // maybe another account than the last one this page showed
#if DEBUG
            ShowFakes();
            await Task.Delay(0);
            return;
#else
            ZapClient client = AppCore.Client;
            if (client == null)
            {
                // opened straight from the start: the kept list now, the real one as soon as the app has loaded
                StatusWords.Text = "a abrir...";
                await ShowSnapshotAsync();
                if (!_timedList) { _timedList = true; Notify.Note("arranque: lista guardada em " + App.Clock.ElapsedMilliseconds + " ms"); }
                await Task.Run(() => AppCore.StartAsync());
                client = AppCore.Client;
                if (client == null) { if (_visible) { Frame.Navigate(typeof(StartPage)); Frame.BackStack.Clear(); } return; }
                // the connection is asked for even when the person has already gone on to another page: nothing else would
                if (client.IsPaired)
                {
                    Task register = Notify.RegisterAsync();
                    Task connect = Task.Run(() => client.ConnectIfNeededAsync());
                }
                if (!_visible) return;
            }
            // on every way in: the main phone may have unlinked this one while another page was open, and only this page hears of it
            Notify.SayLink(client);
            if (!client.IsPaired) { Windows.Storage.ApplicationData.Current.LocalSettings.Values["paired"] = false; OnPaired(); return; }
            Listen(client, false);   // left and come back while it loaded: never twice
            Listen(client, true);
            ShowStatus();
            Rebuild();
            if (App.PendingChat != null)
            {
                string jid = App.PendingChat;
                App.PendingChat = null;
                Frame.Navigate(typeof(ChatPage), jid);
            }
            else Arrive(_hub.Panel);
#endif
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _visible = false;
            if (AppCore.Client != null) Listen(AppCore.Client, false);
            App.BackHandler = null;
        }

        private void Listen(ZapClient client, bool on)
        {
            if (on)
            {
                client.Chats.Changed += OnChanged;
                client.StatusChanged += OnStatus;
                client.PairedChanged += OnPaired;
                AvatarCache.Updated += OnAvatars;
                return;
            }
            client.Chats.Changed -= OnChanged;
            client.StatusChanged -= OnStatus;
            client.PairedChanged -= OnPaired;
            AvatarCache.Updated -= OnAvatars;
        }

        private void OnStatus() { OnUi(ShowStatus); }

        private void OnAvatars() { OnUi(Rebuild); }

        // unlinked from the main phone: back to pairing
        private void OnPaired()
        {
            OnUi(() =>
            {
                ZapClient c = AppCore.Client;
                if (c == null) return;
                Notify.SayLink(c);
                if (c.IsPaired || !_visible) return;
                System.Threading.Tasks.Task forget = Rocka.Formatos.ForgetAsync("zap");   // unlinked from the main phone too
                Frame.Navigate(typeof(PairPage));
                Frame.BackStack.Clear();
            });
        }

        private void ShowStatus()
        {
            ZapClient c = AppCore.Client;
            if (c == null) return;
            if (c.State == ZapState.Connected && !_timedLink) { _timedLink = true; Notify.Note("arranque: ligado em " + App.Clock.ElapsedMilliseconds + " ms"); }
            // connected again: the pictures that could not be asked for before are asked for now
            if (c.State == ZapState.Connected && !_linked) OnChanged();
            _linked = c.State == ZapState.Connected;
            Color color = c.State == ZapState.Connected ? Color.FromArgb(255, 37, 211, 102)
                : (c.State == ZapState.Connecting || c.State == ZapState.WaitingForCode ? Color.FromArgb(255, 255, 179, 0) : Color.FromArgb(255, 232, 17, 35));
            StatusDot.Fill = new SolidColorBrush(color);
            string words = c.StatusText ?? string.Empty;
            StatusWords.Text = c.State == ZapState.Connected && words == "ligado" ? string.Empty : words;
            StatusText.Text = StatusLine(c);
        }

        // the store changes in bursts while it syncs: one rebuild a little after the first of them
        private void OnChanged()
        {
            if (_pending) return;
            _pending = true;
            Task.Delay(500).ContinueWith(t => OnUi(() => { _pending = false; if (_visible) Rebuild(); }));
        }

        private bool Searching { get { return SearchBox.Visibility == Visibility.Visible && SearchBox.Text.Trim().Length > 0; } }

        private void Rebuild()
        {
#if DEBUG
            if (AppCore.Client == null) { ShowFakes(); return; }
#endif
            ZapClient client = AppCore.Client;
            if (client == null) return;
            ChatStore store = client.Chats;
            string query = Searching ? SearchBox.Text.Trim() : string.Empty;
            IEnumerable<ZapChat> chats = store.GetChats(_filter == Archived || query.Length > 0);
            if (_filter == Unread) chats = chats.Where(c => c.Unread > 0);
            else if (_filter == Archived && query.Length == 0) chats = chats.Where(c => c.Archived);

            List<ChatRow> built = new List<ChatRow>();
            List<string> wanted = new List<string>();
            foreach (ZapChat c in chats)
            {
                string name = store.DisplayName(c.Jid);
                string preview = Zap.Ui.Brief(c.LastText);
                if (query.Length > 0 && name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0 && preview.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                string photo = AvatarCache.PathFor(c.Jid);
                if (built.Count < 40) wanted.Add(c.Jid);
                built.Add(new ChatRow
                {
                    Jid = c.Jid,
                    Name = name,
                    Preview = preview.Replace('\n', ' '),
                    Time = Zap.Ui.When(c.LastTimestamp),
                    Unread = c.Unread,
                    At = c.LastTimestamp,
                    Pinned = c.Pinned,
                    Archived = c.Archived,
                    IsGroup = c.IsGroup,
                    PhotoUrl = photo,
                    LargeUrl = AvatarCache.LargePathFor(c.Jid),
                    Key = c.Jid + "|" + name + "|" + c.LastTimestamp + "|" + preview + "|" + c.Unread + "|" + c.Pinned + "|" + photo
                });
            }
            Draw(built);
            if (_filter == All && query.Length == 0) KeepSnapshot(built);
            AvatarCache.Request(wanted, client);
            Empty.Text = _rows.Count > 0 || BigTiles.Children.Count > 0 ? string.Empty
                : query.Length > 0 ? "Nada encontrado."
                : _filter != All ? "Nada aqui."
                : client.IsSyncing ? "A receber as conversas..." : "Ainda sem conversas. As novas mensagens aparecem aqui.";
        }

        // ---- the list as last seen, kept small and plain: the app opens on it while the keys and the store load underneath ----

        private const string SnapshotFile = "home-snapshot.json";
        private static bool _timedList, _timedLink;
        private bool _linked;
        private DateTime _lastSnapshot = DateTime.MinValue;

        // for the Social app: each conversation's last message, by its time (muted and archived ones left out)
        private async Task ShareSocialAsync(List<ChatRow> rows)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;   // the times come from the client: only once it is there
            try
                {
                    List<Rocka.SocialPost> social = new List<Rocka.SocialPost>();
                    int read = 0;
                    foreach (ChatRow r in rows)
                    {
                        ZapChat c = client.Chats.GetChat(r.Jid);
                        long t = c != null ? c.LastTimestamp : 0;
                        if (t > 100000000000L) t /= 1000;
                        if (t <= 0 || string.IsNullOrWhiteSpace(r.Preview)) continue;
                        // in a group: who wrote it, and the group's name beside it (not the group as if it had written)
                        string who = r.Name, where = r.IsGroup ? "grupo" : "conversa", text = r.Preview;
                        if (r.IsGroup)
                        {
                            IList<ZapMessage> msgs = client.Chats.GetMessages(r.Jid);
                            await RestAsync(client, ++read);
                            ZapMessage last = msgs != null && msgs.Count > 0 ? msgs[msgs.Count - 1] : null;
                            if (last != null)
                            {
                                who = last.FromMe ? "Tu" : client.Chats.DisplayName(last.SenderJid ?? string.Empty);
                                where = r.Name;
                                string prefix = who + ": ";
                                if (text.StartsWith(prefix, StringComparison.Ordinal)) text = text.Substring(prefix.Length);
                            }
                        }
                        social.Add(new Rocka.SocialPost { Who = who, Handle = where, Text = text, Time = t, Link = "rocka-zap:?chat=" + Uri.EscapeDataString(r.Jid ?? string.Empty) });
                    }
                    if (read > 0) await RestAsync(client, 0);
                    await Rocka.SocialPost.WriteAsync("zap", social);
                }
            catch (Exception) { }
        }

        private DateTime _lastSocial = DateTime.MinValue;
        private static ZapClient client0() { return AppCore.Client; }

        private async void KeepSnapshot(List<ChatRow> rows)
        {
            if (client0() != null && (DateTime.UtcNow - _lastSocial).TotalSeconds >= 20)
            {
                _lastSocial = DateTime.UtcNow;
                // a copy, filtered here (the page keeps changing its own list and the muted set belongs to this thread)
                List<ChatRow> copy = rows.Where(x => !x.Archived && !Notify.IsMuted(x.Jid)).Take(30).ToList();
                Task social = Task.Run(() => ShareSocialAsync(copy));
            }
            if ((DateTime.UtcNow - _lastSnapshot).TotalSeconds < 10) return;
            _lastSnapshot = DateTime.UtcNow;
            try
            {
                ZapClient client = AppCore.Client;
                Windows.Data.Json.JsonArray a = new Windows.Data.Json.JsonArray();
                foreach (ChatRow r in rows.Take(30))
                {
                    Windows.Data.Json.JsonObject o = new Windows.Data.Json.JsonObject();
                    o["j"] = Windows.Data.Json.JsonValue.CreateStringValue(r.Jid ?? string.Empty);
                    o["n"] = Windows.Data.Json.JsonValue.CreateStringValue(r.Name ?? string.Empty);
                    o["p"] = Windows.Data.Json.JsonValue.CreateStringValue(r.Preview ?? string.Empty);
                    o["t"] = Windows.Data.Json.JsonValue.CreateStringValue(r.Time ?? string.Empty);
                    o["u"] = Windows.Data.Json.JsonValue.CreateNumberValue(r.Unread);
                    o["pi"] = Windows.Data.Json.JsonValue.CreateBooleanValue(r.Pinned);
                    o["g"] = Windows.Data.Json.JsonValue.CreateBooleanValue(r.IsGroup);
                    o["c"] = Windows.Data.Json.JsonValue.CreateNumberValue(client != null ? client.Chats.ColorSlot(r.Jid) : 0);
                    o["a"] = Windows.Data.Json.JsonValue.CreateStringValue(AvatarCache.PathFor(r.Jid) ?? string.Empty);
                    o["l"] = Windows.Data.Json.JsonValue.CreateStringValue(AvatarCache.LargePathFor(r.Jid) ?? string.Empty);
                    a.Add(o);
                }
                Windows.Storage.StorageFile f = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync(SnapshotFile, Windows.Storage.CreationCollisionOption.ReplaceExisting);
                await Windows.Storage.FileIO.WriteTextAsync(f, a.Stringify());
            }
            catch (Exception) { }
        }

        private async Task ShowSnapshotAsync()
        {
            try
            {
                Windows.Storage.StorageFile f = await Windows.Storage.ApplicationData.Current.LocalFolder.TryGetItemAsync(SnapshotFile) as Windows.Storage.StorageFile;
                Windows.Data.Json.JsonArray a;
                if (f == null || !Windows.Data.Json.JsonArray.TryParse(await Windows.Storage.FileIO.ReadTextAsync(f), out a)) return;
                List<ChatRow> rows = new List<ChatRow>();
                foreach (Windows.Data.Json.IJsonValue v in a)
                {
                    Windows.Data.Json.JsonObject o = v.GetObject();
                    string path = o.GetNamedString("a", string.Empty), large = o.GetNamedString("l", path);
                    int unread = (int)o.GetNamedNumber("u", 0);
                    string name = o.GetNamedString("n", string.Empty), jid = o.GetNamedString("j", string.Empty), preview = o.GetNamedString("p", string.Empty);
                    rows.Add(new ChatRow
                    {
                        Jid = jid, Name = name, Preview = preview, Time = o.GetNamedString("t", string.Empty), Unread = unread,
                        Pinned = o.GetNamedBoolean("pi", false), IsGroup = o.GetNamedBoolean("g", false),
                        PhotoUrl = path.Length == 0 ? null : path, LargeUrl = large.Length == 0 ? null : large,
                        Key = jid + "|snap"
                    });
                }
                if (_rows.Count == 0) Draw(rows);
            }
            catch (Exception) { }
        }

        private void List_ItemClick(object sender, ItemClickEventArgs e)
        {
            ChatRow row = e.ClickedItem as ChatRow;
            if (row != null) Open(row.Jid);
        }

        // ---- search ----

        private bool CloseSearch()
        {
            if (SearchBox.Visibility != Visibility.Visible) return false;
            SearchBox.Visibility = Visibility.Collapsed;
            SearchBox.Text = string.Empty;
            Rebuild();
            return true;
        }

        private void Search_Click(object sender, RoutedEventArgs e)
        {
            if (CloseSearch()) return;
            _hub.Show(Chats);
            SearchBox.Visibility = Visibility.Visible;
            SearchBox.Focus(FocusState.Programmatic);
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { Rebuild(); }

        // Enter: the list is already filtered; the keyboard goes down to show it
        private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            SearchBox.IsEnabled = false;
            SearchBox.IsEnabled = true;
        }

        // ---- a conversation's menu ----

        private void Row_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) RowMenu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Row_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) RowMenu(sender as FrameworkElement);
        }

        private void RowMenu(FrameworkElement element)
        {
            ChatRow row = element != null ? element.DataContext as ChatRow : null;
            ZapClient client = AppCore.Client;
            if (row == null || client == null) return;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem pin = new MenuFlyoutItem { Text = row.Pinned ? "desafixar" : "fixar no topo" };
            pin.Click += (s, a) => client.Chats.SetPinned(row.Jid, !row.Pinned);
            menu.Items.Add(pin);
            MenuFlyoutItem archive = new MenuFlyoutItem { Text = row.Archived ? "desarquivar" : "arquivar" };
            archive.Click += (s, a) => client.Chats.SetArchived(row.Jid, !row.Archived);
            menu.Items.Add(archive);
            bool muted = Notify.IsMuted(row.Jid);
            MenuFlyoutItem mute = new MenuFlyoutItem { Text = muted ? "voltar a avisar" : "silenciar (sem avisos)" };
            mute.Click += (s, a) => { Notify.SetMuted(row.Jid, !muted); Rebuild(); };
            menu.Items.Add(mute);
            if (row.Unread > 0)
            {
                MenuFlyoutItem read = new MenuFlyoutItem { Text = "marcar como lida" };
                read.Click += (s, a) => { client.MarkChatRead(row.Jid); Notify.Clear(row.Jid); };
                menu.Items.Add(read);
            }
            MenuFlyoutItem delete = new MenuFlyoutItem { Text = "apagar conversa" };
            delete.Click += async (s, a) =>
            {
                if (await Zap.Ui.ConfirmAsync("Apagar conversa?", "A conversa com " + row.Name + " é apagada deste telemóvel. O WhatsApp principal não é afetado.", "apagar"))
                    client.Chats.RemoveChat(row.Jid);
            };
            menu.Items.Add(delete);
            menu.ShowAt(element);
        }

        // ---- bar ----

        // a new conversation starts in the phone's contacts; a number can still be typed for someone who is not there
        private void New_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem contacts = new MenuFlyoutItem { Text = "dos contactos" };
            contacts.Click += (s, a) => NewFromContacts();
            menu.Items.Add(contacts);
            MenuFlyoutItem number = new MenuFlyoutItem { Text = "escrever um número" };
            number.Click += (s, a) => NewFromNumber();
            menu.Items.Add(number);
            MenuFlyoutItem group = new MenuFlyoutItem { Text = "novo grupo" };
            group.Click += (s, a) => Frame.Navigate(typeof(PeoplePage));
            menu.Items.Add(group);
            menu.ShowAt(sender as FrameworkElement);
        }

        private async void NewFromContacts()
        {
            try
            {
                Windows.ApplicationModel.Contacts.ContactPicker picker = new Windows.ApplicationModel.Contacts.ContactPicker();
                // the person picks the number itself, so someone with several numbers is no guess
                picker.SelectionMode = Windows.ApplicationModel.Contacts.ContactSelectionMode.Fields;
                picker.DesiredFieldsWithContactFieldType.Add(Windows.ApplicationModel.Contacts.ContactFieldType.PhoneNumber);
                Windows.ApplicationModel.Contacts.Contact contact = await picker.PickContactAsync();
                if (contact == null) return;
                string typed = contact.Phones.Count > 0 ? contact.Phones[0].Number : null;
                string jid = Zap.Ui.JidFromNumber(typed);
                if (jid == null)
                {
                    await Zap.Ui.ConfirmAsync("Sem número utilizável", "Este contacto não tem um número de telemóvel completo. Os números guardados sem indicativo são tomados como portugueses.", "ok");
                    return;
                }
                ZapClient client = AppCore.Client;
                if (client != null && !string.IsNullOrWhiteSpace(contact.DisplayName)) client.Chats.SetName(jid, contact.DisplayName);
                Frame.Navigate(typeof(ChatPage), jid);
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("contactos: falhou", ex);
                NewFromNumber();
            }
        }

        private async void NewFromNumber()
        {
            TextBox box = new TextBox { PlaceholderText = "número, com indicativo", InputScope = Scope(InputScopeNameValue.TelephoneNumber) };
            ContentDialog d = new ContentDialog { Title = "Nova conversa", Content = box, PrimaryButtonText = "abrir", SecondaryButtonText = "cancelar" };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            string jid = Zap.Ui.JidFromNumber(box.Text);
            if (jid == null) { await Zap.Ui.ConfirmAsync("Número incompleto", "Escreve o número com o indicativo do país, por exemplo 351 912 345 678.", "ok"); return; }
            Frame.Navigate(typeof(ChatPage), jid);
        }

        private static InputScope Scope(InputScopeNameValue value)
        {
            InputScope scope = new InputScope();
            scope.Names.Add(new InputScopeName { NameValue = value });
            return scope;
        }

        private void Settings_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SettingsPage)); }

        private void ReadAll_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            foreach (ZapChat c in client.Chats.GetChats(true).Where(c => c.Unread > 0).ToList()) { client.MarkChatRead(c.Jid); Notify.Clear(c.Jid); }
        }

        private void Reconnect_Click(object sender, RoutedEventArgs e) { Reconnect(); }

        private void Status_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;   // not the title's touch
            ZapClient c = AppCore.Client;
            if (c != null && c.State != ZapState.Connected) Reconnect();
        }

        private async void Reconnect()
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            try
            {
                await Task.Run(async () => { await client.DisconnectAsync(); await client.ConnectAsync(); });
            }
            catch (Exception ex) { AppCore.Log.Warn("religar falhou", ex); }
        }
    }
}

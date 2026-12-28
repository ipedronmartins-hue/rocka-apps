using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    /// <summary>Gram Direct's first page: the conversations, with Gram's own engine and session (same phone to Instagram).</summary>
    public sealed partial class InboxPage : Page
    {
        private readonly ObservableCollection<Thread> _threads = new ObservableCollection<Thread>();
        private readonly List<Thread> _all = new List<Thread>();
        private string _query = string.Empty;
        private int _tab;   // 0 main, 1 general, 2 requests
        private readonly List<Thread> _requests = new List<Thread>();

        public InboxPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            Threads.ItemsSource = _threads;
            // silenced here or inside the conversation: its row, the tile and the number follow at once
            Ig.MuteChanged = (id, mute) =>
            {
                if (_all.Count == 0) return;   // not read here yet: nothing of ours to correct
                foreach (Thread t in _all.Where(t => t.Id == id)) t.Muted = mute;
                Apply();
                Task tile = TileAsync(_all);
            };
            // back after a minute or more: the conversations are read again without a touch (an open conversation renews itself)
            Window.Current.VisibilityChanged += (s, a) =>
            {
                if (!a.Visible) { _hiddenAt = DateTime.UtcNow; return; }
                if (_hiddenAt == DateTime.MinValue || (DateTime.UtcNow - _hiddenAt).TotalMinutes < 1 || !(Frame != null && Frame.Content == this)) return;
                _hiddenAt = DateTime.MinValue;
                Load();
            };
        }

        private DateTime _hiddenAt = DateTime.MinValue;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            App.BackHandler = null;
            Load();   // also back from a conversation: what was read is no longer bold
            AoVivo.Arrived -= Live_Arrived; AoVivo.Arrived += Live_Arrived;
            AoVivo.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { base.OnNavigatedFrom(e); AoVivo.Arrived -= Live_Arrived; }

        private bool _soon, _loading;
        private DateTime _readAt;

        // something new in any conversation: the list is read again, once for all that come together
        private async void Live_Arrived(string thread, bool seen)
        {
            if (seen || _soon || !AoVivo.MayRead) return;
            _soon = true;
            await Task.Delay(Math.Max(1200, 5000 - (int)Math.Min(5000, (DateTime.UtcNow - _readAt).TotalMilliseconds)));   // many at once: a reading every five seconds
            for (int i = 0; i < 20 && _loading; i++) await Task.Delay(300);
            _soon = false;
            if (Frame != null && Frame.Content == this && AoVivo.MayRead) Load(true, thread == null || !_all.Any(t => t.Id == thread));   // the requests only for someone not in the list
        }

        private async void Load(bool quiet = false, bool requests = true)
        {
            if (_loading) return;
            _loading = true;
            _readAt = DateTime.UtcNow;
            if (!quiet) Busy.Visibility = Visibility.Visible;
            try
            {
                Task<List<Thread>> asking = requests ? Ig.RequestsAsync() : null;
                List<Thread> threads = await Ig.InboxAsync();
                _all.Clear(); _all.AddRange(threads);
                try { if (asking != null) { List<Thread> req = await asking; _requests.Clear(); _requests.AddRange(req); } }
                catch (Exception ex) { Ui.Trace("pedidos: " + ex.Message); }
                Say(null);
                Apply(quiet);
                Ig.Tell(threads);
                Task tile = TileAsync(threads);
                // the Instagram people for the Cortana (pessoas-gram.json, written only by Direct): one per one-to-one conversation
                Task people = Rocka.PessoaRede.WriteAsync("gram", threads.Where(t => !t.Group && !string.IsNullOrEmpty(t.UserId)).Select(t => new Rocka.PessoaRede
                {
                    Id = t.UserId,
                    Name = t.Title,
                    Photo = t.Pic,
                    Open = "rocka-gramdirect:?abrir&thread=" + Uri.EscapeDataString(t.Id ?? string.Empty) + "&user=" + Uri.EscapeDataString(t.UserId) + "&title=" + Uri.EscapeDataString(t.Title ?? string.Empty)
                }));
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) App.ToLogin(); else Say(Rocka.Falhas.Say(ex));
            }
            catch (Exception ex) { Say("Algo falhou: " + Friendly.Pt(Rocka.Falhas.Say(ex))); }
            finally { _loading = false; Busy.Visibility = Visibility.Collapsed; }
        }

        // the live tile: who wrote and the start of what, with their face, for each unread conversation; the number on its corner.
        // Nothing unread: the plain tile, as Messaging on Windows Phone.
        private static Task TileAsync(List<Thread> threads)
        {
            var unread = threads.Where(t => t.Unread && !t.Muted).ToList();
            try
            {
                var badge = Windows.UI.Notifications.BadgeUpdateManager.CreateBadgeUpdaterForApplication();
                if (unread.Count == 0) badge.Clear();
                else
                {
                    var x = new Windows.Data.Xml.Dom.XmlDocument();
                    x.LoadXml("<badge value=\"" + Math.Min(unread.Count, 99) + "\"/>");
                    badge.Update(new Windows.UI.Notifications.BadgeNotification(x));
                }
            }
            catch (Exception) { }
            if (unread.Count == 0) { Rocka.LiveTile.Clear(); return Task.CompletedTask; }
            return Rocka.LiveTile.ShowAsync(unread.Take(5).Select(t => new Rocka.TileItem { Head = t.Title, Body = t.Preview, ImageUrl = t.Pic }).ToList());
        }

        // gentle: only the rows that changed are drawn (news from the live connection); otherwise all, as a row may have been changed in place
        private void Apply(bool gentle = false)
        {
            List<Thread> wanted = new List<Thread>();
            // a search looks in every box; otherwise the chosen box only
            IEnumerable<Thread> source = _query.Length > 0 ? _all.Concat(_requests) : _tab == 2 ? (IEnumerable<Thread>)_requests : _all.Where(t => t.Folder == _tab);
            foreach (Thread t in source)
            {
                if (_query.Length > 0 && (t.Title ?? string.Empty).IndexOf(_query, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                wanted.Add(t);
            }
            if (gentle) Thread.Sync(_threads, wanted);
            else { _threads.Clear(); foreach (Thread t in wanted) _threads.Add(t); }
            int main = _all.Count(t => t.Folder == 0 && t.Unread), general = _all.Count(t => t.Folder == 1 && t.Unread);
            TabMain.Content = Rocka.Lang.L("principal") + (main > 0 ? " (" + main + ")" : string.Empty);
            TabGeneral.Content = Rocka.Lang.L("geral") + (general > 0 ? " (" + general + ")" : string.Empty);
            TabRequests.Content = Rocka.Lang.L("pedidos") + (_requests.Count > 0 ? " (" + _requests.Count + ")" : string.Empty);
            Windows.UI.Xaml.Media.Brush accent = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlHighlightAccentBrush"];
            Windows.UI.Xaml.Media.Brush faint = Ui.Faint;
            TabMain.Foreground = _tab == 0 ? accent : faint;
            TabGeneral.Foreground = _tab == 1 ? accent : faint;
            TabRequests.Foreground = _tab == 2 ? accent : faint;
            Grid.SetColumn(TabLine, _tab);
            if (_threads.Count == 0 && _query.Length == 0)
                Say(_tab == 2 ? Rocka.Lang.L("Sem pedidos de mensagem.") : _tab == 1 ? Rocka.Lang.L("Nada em geral.") : Rocka.Lang.L("Sem conversas."));
        }

        private void Say(string text)
        {
            Status.Text = text ?? string.Empty;
            StatusBox.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Status_Tapped(object sender, TappedRoutedEventArgs e) { Say(null); }
        private void ThreadSearch_TextChanged(object sender, TextChangedEventArgs e) { _query = ThreadSearch.Text.Trim(); Apply(); }
        private void Tab_Click(object sender, RoutedEventArgs e)
        {
            int tab;
            if (int.TryParse((sender as Button)?.Tag as string, out tab) && tab != _tab) { _tab = tab; Say(null); Apply(); }
        }
        private void Refresh_Click(object sender, RoutedEventArgs e) { Load(); }
        private void New_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(NewPage), _all.ToList()); }

        private async void OpenGram_Click(object sender, RoutedEventArgs e)
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri("rocka-gram:"));
        }

        private void Thread_Click(object sender, ItemClickEventArgs e)
        {
            Thread t = e.ClickedItem as Thread;
            if (t != null) Frame.Navigate(typeof(ThreadPage), new ThreadArgs { ThreadId = t.Id, UserId = t.UserId, Title = t.Title, Pending = t.Folder == 2 });
        }

        private void Thread_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) Menu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Thread_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) Menu(sender as FrameworkElement);
        }

        private void Menu(FrameworkElement element)
        {
            Thread t = element != null ? element.DataContext as Thread : null;
            if (t == null) return;
            MenuFlyout menu = new MenuFlyout();
            if (t.Folder == 2)
            {
                MenuFlyoutItem accept = new MenuFlyoutItem { Text = Rocka.Lang.L("aceitar") };
                accept.Click += (s, a) => Decide(t, true);
                menu.Items.Add(accept);
                MenuFlyoutItem refuse = new MenuFlyoutItem { Text = Rocka.Lang.L("apagar pedido") };
                refuse.Click += (s, a) => Decide(t, false);
                menu.Items.Add(refuse);
                menu.ShowAt(element);
                return;
            }
            MenuFlyoutItem mute = new MenuFlyoutItem { Text = Rocka.Lang.L(t.Muted ? "voltar a avisar" : "silenciar (sem avisos)") };
            mute.Click += (s, a) => Mute(t);
            menu.Items.Add(mute);
            MenuFlyoutItem delete = new MenuFlyoutItem { Text = "apagar conversa" };
            delete.Click += (s, a) => Delete(t);
            menu.Items.Add(delete);
            menu.ShowAt(element);
        }

        // a request accepted goes to the main box; refused, it goes away (the person is not told)
        private async void Decide(Thread t, bool accept)
        {
            try
            {
                await Ig.DecidePendingAsync(t.Id, accept);
                _requests.RemoveAll(x => x.Id == t.Id);
                if (accept) { t.Folder = 0; t.Unread = true; _all.Insert(0, t); }
                Apply();
                Say(accept ? Rocka.Lang.L("Pedido aceite: está na caixa principal.") : Rocka.Lang.L("Pedido apagado."));
            }
            catch (IgException ex) { if (ex.NeedsLogin) App.ToLogin(); else Say(ex.Message); }
            catch (Exception ex) { Say(Friendly.Pt(Rocka.Falhas.Say(ex))); }
        }

        // the account's own setting: Instagram's app on another phone goes quiet for it too
        private async void Mute(Thread t)
        {
            bool mute = !t.Muted;
            try
            {
                await Ig.MuteThreadAsync(t.Id, mute);
                Say(Rocka.Lang.L(mute ? "Conversa silenciada: chega na mesma, sem aviso." : "Os avisos desta conversa voltaram."));
            }
            catch (IgException ex) { if (ex.NeedsLogin) App.ToLogin(); else Say(Rocka.Falhas.Say(ex)); }
            catch (Exception ex) { Say(Friendly.Pt(Rocka.Falhas.Say(ex))); }
        }

        private async void Delete(Thread t)
        {
            Windows.UI.Popups.MessageDialog ask = new Windows.UI.Popups.MessageDialog(
                "A conversa sai da tua caixa de mensagens, em todos os teus aparelhos, e não volta. A outra pessoa continua a tê-la.", "Apagar a conversa com " + t.Title + "?");
            ask.Commands.Add(new Windows.UI.Popups.UICommand("apagar"));
            ask.Commands.Add(new Windows.UI.Popups.UICommand("cancelar"));
            ask.DefaultCommandIndex = 1;
            ask.CancelCommandIndex = 1;
            Windows.UI.Popups.IUICommand chosen = await ask.ShowAsync();
            if (chosen == null || chosen.Label != "apagar") return;
            try
            {
                await Ig.DeleteThreadAsync(t.Id);
                _threads.Remove(t); _all.RemoveAll(x => x.Id == t.Id);
                Say("Conversa apagada.");
            }
            catch (Exception ex) { Say("Não apaguei: " + Friendly.Pt(Rocka.Falhas.Say(ex))); }
        }
    
        /// <summary>The look every app shares: theme and background picture (docs/design-w10m-plano.md 3).</summary>
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
    }
}

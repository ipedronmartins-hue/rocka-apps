using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Mastodon
{
    public sealed partial class MainPage : Page
    {
        // one timeline: its rows, where the next page starts, and whether a page is on its way
        private sealed class Stream
        {
            public readonly ObservableCollection<Toot> Items = new ObservableCollection<Toot>();
            public string Kind;
            public bool Loading, More = true, Loaded;
        }

        private readonly Stream _home = new Stream { Kind = "home" }, _local = new Stream { Kind = "local" }, _fed = new Stream { Kind = "federated" };
        private readonly ObservableCollection<Notif> _notifs = new ObservableCollection<Notif>();
        private bool _notifsLoaded;

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = NavigationCacheMode.Required;
            HomeList.ItemsSource = _home.Items;
            LocalList.ItemsSource = _local.Items;
            FedList.ItemsSource = _fed.Items;
            NotifList.ItemsSource = _notifs;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            AlertsButton.Label = Live.On ? "avisos: ligados" : "avisos: desligados";
            GoToPending();
            if (Shots.On) { LoadDemo(); return; }
            if (!Api.SignedIn) { Frame.Navigate(typeof(LoginPage)); return; }
            if (Tabs.SelectedIndex == 1 && !_notifsLoaded) { Task alerts = LoadNotifsAsync(); }   // signed in with this tab open
            if (!_home.Loaded) await LoadAsync(_home, true);
        }

        public void GoToPending()
        {
            string tab = App.PendingTab;
            App.PendingTab = null;
            if (tab != "notifs") return;
            if (Tabs.SelectedIndex != 1) Tabs.SelectedIndex = 1;
            else if (Api.SignedIn) { Task again = LoadNotifsAsync(); }
        }

        private TextBlock StatusFor(Stream s) { return s == _home ? HomeStatus : s == _local ? LocalStatus : FedStatus; }

        private async Task LoadAsync(Stream s, bool fresh)
        {
            if (s.Loading) return;
            s.Loading = true;
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;
            TextBlock status = StatusFor(s);
            try
            {
                int session = _session;
                List<Toot> page = await Api.TimelineAsync(s.Kind, fresh || s.Items.Count == 0 ? null : s.Items[s.Items.Count - 1].Id);
                if (session != _session)
                {
                    s.Loading = false;   // asked for by the account that left
                    if (Api.SignedIn) await LoadAsync(s, true); else { Progress.IsIndeterminate = false; Progress.Visibility = Visibility.Collapsed; }
                    return;
                }
                if (fresh)
                {
                    // the new page replaces the rows one by one only where they differ, so the list does not jump
                    for (int i = 0; i < page.Count; i++)
                    {
                        if (i < s.Items.Count) { if (s.Items[i].Id != page[i].Id) s.Items[i] = page[i]; }
                        else s.Items.Add(page[i]);
                    }
                    while (s.Items.Count > page.Count) s.Items.RemoveAt(s.Items.Count - 1);
                }
                else foreach (Toot t in page) s.Items.Add(t);
                s.More = page.Count >= 20;
                s.Loaded = true;
                status.Text = s.Items.Count == 0 ? "Ainda não há publicações aqui." : string.Empty;
                if (s == _home && fresh) { Live.Tile(s.Items.ToList(), 0); Task share = Live.ShareAsync(null, s.Items.ToList()); }
            }
            catch (Exception ex)
            {
                if (ex is MastodonException && ex.Message.Contains("401")) { s.Loading = false; Leave(); return; }
                status.Text = s.Items.Count == 0 ? "Não foi possível carregar: " + Rocka.Falhas.Say(ex) : string.Empty;
            }
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            s.Loading = false;
        }

        private async Task LoadNotifsAsync()
        {
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;
            int session = _session;
            try
            {
                List<Notif> list = await Api.NotificationsAsync(null, null);
                if (session != _session) { Progress.IsIndeterminate = false; Progress.Visibility = Visibility.Collapsed; return; }
                _notifs.Clear();
                foreach (Notif n in list) _notifs.Add(n);
                _notifsLoaded = true;
                Task seen = Live.SeenAsync(list);
                NotifStatus.Text = _notifs.Count == 0 ? "Sem notificações." : string.Empty;
                if (list.Count > 0) Windows.Storage.ApplicationData.Current.LocalSettings.Values["lastNotif"] = list.Max(n => long.Parse(n.Id)).ToString();
                Windows.UI.Notifications.BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear();
            }
            catch (Exception ex) { NotifStatus.Text = "Não foi possível carregar: " + Rocka.Falhas.Say(ex); }
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
        }

        // the next page is asked for when the reader is a few posts from the end
        private async void Home_Changing(ListViewBase sender, ContainerContentChangingEventArgs a) { await More(_home, a.ItemIndex); }
        private async void Local_Changing(ListViewBase sender, ContainerContentChangingEventArgs a) { await More(_local, a.ItemIndex); }
        private async void Fed_Changing(ListViewBase sender, ContainerContentChangingEventArgs a) { await More(_fed, a.ItemIndex); }

        private async Task More(Stream s, int index)
        {
            if (s.More && !s.Loading && s.Items.Count > 0 && index >= s.Items.Count - 4 && !Shots.On) await LoadAsync(s, false);
        }

        private async void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Shots.On || !Api.SignedIn) return;
            if (Tabs.SelectedIndex == 1) await LoadNotifsAsync();
            else if (Tabs.SelectedIndex == 2 && !_local.Loaded) await LoadAsync(_local, true);
            else if (Tabs.SelectedIndex == 3 && !_fed.Loaded) await LoadAsync(_fed, true);
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            switch (Tabs.SelectedIndex)
            {
                case 1: await LoadNotifsAsync(); break;
                case 2: await LoadAsync(_local, true); break;
                case 3: await LoadAsync(_fed, true); break;
                default: await LoadAsync(_home, true); break;
            }
        }

        private void Compose_Click(object sender, RoutedEventArgs e)
        {
            ComposePage.ReplyTo = null;
            Frame.Navigate(typeof(ComposePage));
        }

        private void Toot_Click(object sender, ItemClickEventArgs e)
        {
            Toot t = e.ClickedItem as Toot;
            if (t == null) return;
            ThreadPage.Open(Frame, t);
        }

        private void Notif_Click(object sender, ItemClickEventArgs e)
        {
            Notif n = e.ClickedItem as Notif;
            if (n == null || n.Status == null) return;
            ThreadPage.Open(Frame, n.Status);
        }

        private void Alerts_Click(object sender, RoutedEventArgs e)
        {
            Live.On = !Live.On;
            AlertsButton.Label = Live.On ? "avisos: ligados" : "avisos: desligados";
        }

        private int _session;   // counts the sign-outs: an answer asked for before one is not shown after it

        private void SignOut_Click(object sender, RoutedEventArgs e) { Leave(); }

        private void Leave()
        {
            _session++;
            Api.SignOut();
            Live.Forget();
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            _home.Items.Clear(); _local.Items.Clear(); _fed.Items.Clear(); _notifs.Clear();
            _home.Loaded = _local.Loaded = _fed.Loaded = _notifsLoaded = false;
            Frame.Navigate(typeof(LoginPage));
        }

        // ---- development tour ----

        private void LoadDemo()
        {
            DateTimeOffset now = DateTimeOffset.Now;
            string[][] rows =
            {
                new[] { "Ana Martins", "ana@mastodon.pt", "Primeira vez a experimentar isto na minha Lumia. A fluidez das listas está surpreendente!", "12", "3", "1", "" },
                new[] { "Rui Pedro", "rui@mastodon.social", "Aviso de conteúdo à parte: o texto longo ocupa várias linhas para ver como a lista se comporta com publicações maiores e mais pensadas, como acontece no dia a dia.", "4", "0", "0", "Tecnologia" },
                new[] { "Marta", "marta@masto.pt", "Bom dia, fediverso. ☕", "27", "8", "5", "" },
                new[] { "João", "joao@mstdn.social", "Alguém conhece um bom cliente para Windows 10 Mobile? 😄", "2", "1", "0", "" }
            };
            int i = 0;
            foreach (string[] r in rows)
            {
                Toot t = new Toot { Id = (100 - i).ToString(), Name = r[0], Acct = r[1], Text = r[2], Favs = int.Parse(r[3]), Boosts = int.Parse(r[4]), Replies = int.Parse(r[5]), Spoiler = r[6], Created = now.AddMinutes(-7 - i * 23), Favourited = i == 2 };
                if (i == 3) t.BoostedBy = "Ana Martins";
                _home.Items.Add(t);
                _local.Items.Add(t);
                _fed.Items.Add(t);
                i++;
            }
            _notifs.Add(new Notif { Id = "1", Kind = "favourite", Name = "Marta", Acct = "marta@masto.pt", Preview = "Bom dia, fediverso.", Created = now.AddMinutes(-4) });
            _notifs.Add(new Notif { Id = "2", Kind = "follow", Name = "Rui Pedro", Acct = "rui@mastodon.social", Created = now.AddMinutes(-31) });
            _notifs.Add(new Notif { Id = "3", Kind = "mention", Name = "Ana Martins", Acct = "ana@mastodon.pt", Preview = "@tu concordo, a fluidez compensa.", Created = now.AddHours(-2) });
            _notifs.Add(new Notif { Id = "4", Kind = "reblog", Name = "João", Acct = "joao@mstdn.social", Preview = "Primeira vez a experimentar isto.", Created = now.AddHours(-5) });
        }

        public async void Tour()
        {
            await Task.Delay(3500);
            string[] names = { "inicio", "notificacoes", "local", "federado" };
            for (int i = 0; i < names.Length; i++)
            {
                Tabs.SelectedIndex = i;
                await Task.Delay(2600);
                await Shots.ShotAsync("0" + (i + 1) + "-" + names[i]);
            }
            await Shots.DoneAsync();
        }
    }
}

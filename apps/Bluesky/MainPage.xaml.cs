using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Bluesky
{
    public sealed partial class MainPage : Page
    {
        // separadores: 0 inicio, 1 descobrir, 2 a seguir, 3 canais, 4 procurar, 5 avisos
        private readonly ObservableCollection<Post> _home = new ObservableCollection<Post>();
        private readonly ObservableCollection<Post> _discover = new ObservableCollection<Post>();
        private readonly ObservableCollection<Post> _follow = new ObservableCollection<Post>();
        private string _homeCursor, _discoverCursor;
        private bool _lastLoggedIn;
        private bool _homeLoaded, _discoverLoaded, _followLoaded, _feedsLoaded, _peopleLoaded, _notifLoaded;
        private bool _sessionTried;
        private int _busy;
        private string _followSig = string.Empty;

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = NavigationCacheMode.Required;
            HomeList.ItemsSource = _home;
            DiscoverList.ItemsSource = _discover;
            FollowList.ItemsSource = _follow;
            this.Loaded += delegate { Tabs_SelectionChanged(null, null); };
        }

        // used by the development tour
        public void SelectTab(int index) { Tabs.SelectedIndex = index; }

        public void GoToPending()
        {
            string tab = App.PendingTab;
            App.PendingTab = null;
            if (tab != "notifs") return;
            _notifLoaded = false;   // asked for what is new: read again, not the list of before
            if (Tabs.SelectedIndex != 5) Tabs.SelectedIndex = 5; else LoadSelected();
        }
        public string FirstDiscoverUri() { return _discover.Count > 0 ? _discover[0].Uri : null; }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            Bsky.Changed = SessionChanged;
            if (!_sessionTried) { _sessionTried = true; Bsky.RestoreSession(); }
            GoToPending();
            bool was = _homeLoaded || _notifLoaded;
            RefreshAccountUi();
            // so ao voltar de entrar ou de escrever o inicio e os avisos se refazem
            // (voltar de uma conversa nao pode limpar a lista nem perder a posicao)
            bool loggedIn = Bsky.LoggedIn;
            if (Bsky.HomeDirty || loggedIn != _lastLoggedIn)
            {
                _homeLoaded = false;
                _notifLoaded = false;
            }
            Bsky.HomeDirty = false;
            _lastLoggedIn = loggedIn;
            if (_followLoaded && SignatureOfFollows() != _followSig) _followLoaded = false;
            if (_peopleLoaded && string.IsNullOrWhiteSpace(SearchBox.Text)) ShowFollows();
            if (was || Bsky.LoggedIn) LoadSelected();
            LangButton.Label = Bsky.LangFilterOn ? "idiomas: pt e en" : "idiomas: todos";
            ShowAlerts();
        }

        // the pop-ups on the phone; the tile goes on either way
        private void ShowAlerts() { AlertsButton.Label = Live.On ? "avisos: ligados" : "avisos: desligados"; }

        private void Alerts_Click(object sender, RoutedEventArgs e) { Live.On = !Live.On; ShowAlerts(); }

        private static string SignatureOfFollows()
        {
            return string.Join(",", Follows.Load().ToArray());
        }

        private bool _shown;   // what the account button says

        // the session came or went by itself
        private async void SessionChanged()
        {
            await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                _session++;
                _homeLoaded = false;
                _notifLoaded = false;
                _lastLoggedIn = Bsky.LoggedIn;
                RefreshAccountUi();
                if (Frame != null && Frame.Content == this) LoadSelected();
            });
        }

        private void RefreshAccountUi()
        {
            bool on = _shown = Bsky.LoggedIn;
            AccountButton.Label = on ? Rocka.Lang.L("sair (@") + Bsky.MyHandle + ")" : "entrar";
            WriteButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            HomeGate.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            HomeStatus.Text = on ? string.Empty : "Entra com a tua conta do Bluesky para ver o teu início, os avisos, gostar, repostar, responder e publicar.";
            HomeLogin.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            if (!on)
            {
                _home.Clear();
                NotifList.ItemsSource = null;
                NotifStatus.Text = "Os avisos precisam de conta. Entra pelo botão do início ou pelas reticências.";
            }
        }

        private void Busy(bool on)
        {
            _busy += on ? 1 : -1;
            Progress.Visibility = _busy > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string Describe(Exception ex)
        {
            return Rocka.Falhas.Say(ex);
        }

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            LoadSelected();
        }

        private async void LoadSelected()
        {
            try
            {
                switch (Tabs.SelectedIndex)
                {
                    case 0: if (Bsky.LoggedIn && !_homeLoaded) await LoadHomeAsync(false); break;
                    case 1: if (!_discoverLoaded) await LoadDiscoverAsync(false); break;
                    case 2: if (!_followLoaded) await LoadFollowAsync(); break;
                    case 3: if (!_feedsLoaded) await LoadFeedsAsync(); break;
                    case 4: if (!_peopleLoaded) { _peopleLoaded = true; ShowFollows(); } break;
                    case 5: if (Bsky.LoggedIn && !_notifLoaded) await LoadNotifsAsync(); break;
                }
            }
            catch (Exception)
            {
                Busy(false);   // uma falha num separador nao deixa o indicador preso nem mata a app
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            switch (Tabs.SelectedIndex)
            {
                case 0: if (Bsky.LoggedIn) await LoadHomeAsync(false); break;
                case 1: await LoadDiscoverAsync(false); break;
                case 2: await LoadFollowAsync(); break;
                case 3: await LoadFeedsAsync(); break;
                case 4: ShowFollows(); break;
                case 5: if (Bsky.LoggedIn) await LoadNotifsAsync(); break;
            }
        }

        // ---------- conta ----------

        private void Account_Click(object sender, RoutedEventArgs e)
        {
            if (_shown != Bsky.LoggedIn) { SessionChanged(); return; }   // it says one thing and is another: shown first
            if (Bsky.LoggedIn)
            {
                Bsky.Logout();
                _session++;
                Live.Forget();
                _homeLoaded = false;
                _notifLoaded = false;
                RefreshAccountUi();
            }
            else
            {
                Frame.Navigate(typeof(LoginPage));
            }
        }

        private void Write_Click(object sender, RoutedEventArgs e)
        {
            ComposePage.ReplyTarget = null;
            Frame.Navigate(typeof(ComposePage));
        }

        private void Lang_Click(object sender, RoutedEventArgs e)
        {
            Bsky.LangFilterOn = !Bsky.LangFilterOn;
            LangButton.Label = Bsky.LangFilterOn ? "idiomas: pt e en" : "idiomas: todos";
            _discoverLoaded = false;
            LoadSelected();
        }

        // ---------- inicio: a tua linha cronologica ----------

        private int _session;   // counts the sign-outs: an answer asked for before one is not shown after it
        private bool _notifBusy;

        private async Task LoadHomeAsync(bool more)
        {
            int session = _session;
            Busy(true);
            string error = null;
            PostPage page = null;
            try { page = await Bsky.TimelineAsync(more ? _homeCursor : null); }
            catch (Exception ex) { error = Describe(ex); }
            Busy(false);

            if (session != _session) return;
            if (error != null) { HomeGate.Visibility = Visibility.Visible; HomeLogin.Visibility = Visibility.Collapsed; HomeStatus.Text = "Não consegui ler o início: " + error; return; }
            if (!more) _home.Clear();
            foreach (Post p in page.Posts) _home.Add(p);
            if (!more) { Task share = Live.ShareAsync(null, page.Posts); }
            _homeCursor = page.Cursor;
            _homeLoaded = true;
            HomeGate.Visibility = _home.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            HomeLogin.Visibility = Visibility.Collapsed;
            HomeStatus.Text = _home.Count == 0 ? "O teu início está vazio: segue algumas contas." : string.Empty;
            HomeMore.Visibility = page.Cursor != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void HomeMore_Click(object sender, RoutedEventArgs e)
        {
            HomeMore.IsEnabled = false;
            await LoadHomeAsync(true);
            HomeMore.IsEnabled = true;
        }

        // ---------- avisos ----------

        private async Task LoadNotifsAsync()
        {
            if (_notifBusy) return;
            _notifBusy = true;
            int session = _session;
            Busy(true);
            NotifStatus.Text = "a ler os avisos...";
            string error = null;
            List<Notif> list = null;
            try { list = await Bsky.NotificationsAsync(); }
            catch (Exception ex) { error = Describe(ex); }
            Busy(false);
            _notifBusy = false;
            if (session != _session) { LoadSelected(); return; }

            if (error != null) { NotifStatus.Text = "Não consegui ler os avisos: " + error; return; }
            NotifList.ItemsSource = list;
            Live.MarkSeen(list);
            _notifLoaded = true;
            NotifStatus.Text = list.Count == 0 ? "Sem avisos por agora." : string.Empty;
        }

        private void Notif_Click(object sender, ItemClickEventArgs e)
        {
            Notif n = e.ClickedItem as Notif;
            if (n != null && !string.IsNullOrEmpty(n.SubjectUri)) Frame.Navigate(typeof(ThreadPage), n.SubjectUri);
        }

        // ---------- descobrir: o que esta em alta ----------

        private async Task LoadDiscoverAsync(bool more)
        {
            Busy(true);
            DiscoverStatus.Text = _discover.Count == 0 ? "a ler o que está em alta..." : string.Empty;
            string error = null;
            PostPage page = null;
            try { page = await Bsky.FeedAsync(Bsky.WhatsHot, more ? _discoverCursor : null); }
            catch (Exception ex) { error = Describe(ex); }
            Busy(false);

            if (error != null) { DiscoverStatus.Text = "Não consegui ler: " + error; return; }
            if (!more) _discover.Clear();
            foreach (Post p in page.Posts) if (Bsky.Keep(p)) _discover.Add(p);
            _discoverCursor = page.Cursor;
            _discoverLoaded = true;
            DiscoverStatus.Text = _discover.Count == 0 ? "Nada para mostrar agora." : string.Empty;
            DiscoverMore.Visibility = page.Cursor != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void DiscoverMore_Click(object sender, RoutedEventArgs e)
        {
            DiscoverMore.IsEnabled = false;
            await LoadDiscoverAsync(true);
            DiscoverMore.IsEnabled = true;
        }

        // ---------- a seguir: as contas guardadas aqui, misturadas por hora ----------

        private async Task LoadFollowAsync()
        {
            List<string> handles = Follows.Load();
            _followSig = string.Join(",", handles.ToArray());
            if (handles.Count == 0)
            {
                _follow.Clear();
                FollowStatus.Text = "Ainda não guardaste nenhuma conta. Procura contas em \"procurar\" e abre o perfil para as seguir.";
                _followLoaded = true;
                return;
            }

            Busy(true);
            FollowStatus.Text = Rocka.Lang.L("a ler as contas...");
            List<Post> all = new List<Post>();
            int failed = 0;

            // no maximo tres pedidos de cada vez: o telemovel e as redes antigas nao gostam de rajadas
            for (int i = 0; i < handles.Count; i += 3)
            {
                List<Task<PostPage>> batch = new List<Task<PostPage>>();
                foreach (string h in handles.Skip(i).Take(3)) batch.Add(SafeAuthor(h));
                PostPage[] results = await Task.WhenAll(batch);
                foreach (PostPage r in results)
                {
                    if (r == null) failed++;
                    else all.AddRange(r.Posts);
                }
            }
            Busy(false);

            _follow.Clear();
            foreach (Post p in all.OrderByDescending(x => x.When).Take(80)) _follow.Add(p);
            _followLoaded = true;
            FollowStatus.Text = _follow.Count == 0
                ? "Nada para mostrar das contas guardadas."
                : (failed > 0 ? Rocka.Lang.L("Contas que não responderam: ") + failed + "/" + handles.Count : string.Empty);
        }

        private static async Task<PostPage> SafeAuthor(string handle)
        {
            try { return await Bsky.AuthorAsync(handle, null, 8); }
            catch (Exception) { return null; }
        }

        // ---------- canais ----------

        private async Task LoadFeedsAsync()
        {
            Busy(true);
            FeedsStatus.Text = "a ler os canais populares...";
            string error = null;
            List<FeedInfo> feeds = null;
            try { feeds = await Bsky.PopularFeedsAsync(); }
            catch (Exception ex) { error = Describe(ex); }
            Busy(false);

            if (error != null) { FeedsStatus.Text = "Não consegui ler: " + error; return; }
            feeds.Insert(0, new FeedInfo { Uri = Bsky.WhatsHot, Name = "What's Hot", By = "Bluesky", Description = Rocka.Lang.L("O que está em alta em todo o Bluesky.") });
            FeedsList.ItemsSource = feeds;
            _feedsLoaded = true;
            FeedsStatus.Text = string.Empty;
        }

        private void Feed_Click(object sender, ItemClickEventArgs e)
        {
            FeedInfo f = e.ClickedItem as FeedInfo;
            if (f != null) Frame.Navigate(typeof(PostListPage), "feed|" + f.Uri + "|" + f.Name);
        }

        // ---------- procurar ----------

        private void ShowFollows()
        {
            SearchPostsList.Visibility = Visibility.Collapsed;
            PeopleList.Visibility = Visibility.Visible;
            List<Person> mine = Follows.Load().Select(h => new Person { Handle = "@" + h, Name = h }).ToList();
            PeopleList.ItemsSource = mine;
            PeopleHeader.Text = mine.Count == 0 ? "ainda não guardaste nenhuma conta" : Rocka.Lang.L("contas guardadas aqui (") + mine.Count + ")";
        }

        private async void SearchBox_KeyUp(object sender, Windows.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            string q = SearchBox.Text.Trim();
            if (q.Length == 0) { ShowFollows(); return; }
            SearchBox.IsEnabled = false; SearchBox.IsEnabled = true;   // puts the keyboard away

            Busy(true);
            PeopleHeader.Text = "a procurar...";
            string error = null;
            List<Person> found = null;
            try { found = await Bsky.SearchPeopleAsync(q); }
            catch (Exception ex) { error = Describe(ex); }
            Busy(false);

            if (error != null) { PeopleHeader.Text = "Não consegui procurar: " + error; return; }
            _lastQuery = q;
            SearchPostsList.Visibility = Visibility.Collapsed;
            PeopleList.Visibility = Visibility.Visible;
            PeopleList.ItemsSource = found;
            PeopleHeader.Text = found.Count == 0 ? "nenhuma conta encontrada" : found.Count + Rocka.Lang.L(" contas");
            PostsToggle.Content = "ver publicações com este texto";
            PostsToggle.Visibility = Bsky.LoggedIn ? Visibility.Visible : Visibility.Collapsed;
        }

        private string _lastQuery = string.Empty;

        // com conta, alterna entre as contas e as publicacoes que contem o texto
        private async void PostsToggle_Click(object sender, RoutedEventArgs e)
        {
            if (SearchPostsList.Visibility == Visibility.Visible)
            {
                SearchPostsList.Visibility = Visibility.Collapsed;
                PeopleList.Visibility = Visibility.Visible;
                PostsToggle.Content = "ver publicações com este texto";
                return;
            }
            Busy(true);
            string error = null;
            PostPage posts = null;
            try { posts = await Bsky.SearchPostsAsync(_lastQuery); }
            catch (Exception ex) { error = Describe(ex); }
            Busy(false);
            if (error != null) { PeopleHeader.Text = "Não consegui procurar publicações: " + error; return; }
            SearchPostsList.ItemsSource = posts.Posts;
            SearchPostsList.Visibility = Visibility.Visible;
            PeopleList.Visibility = Visibility.Collapsed;
            PostsToggle.Content = "ver contas";
            PeopleHeader.Text = posts.Posts.Count + Rocka.Lang.L(" publicações");
        }


        private void Person_Click(object sender, ItemClickEventArgs e)
        {
            Person p = e.ClickedItem as Person;
            if (p == null) return;
            string handle = p.Handle.StartsWith("@") ? p.Handle.Substring(1) : p.Handle;
            Frame.Navigate(typeof(PostListPage), "author|" + handle + "|" + p.Name);
        }

        // ---------- publicacoes ----------

        private void Post_Click(object sender, ItemClickEventArgs e)
        {
            Post p = e.ClickedItem as Post;
            if (p != null) Frame.Navigate(typeof(ThreadPage), p.Uri);
        }
    }
}

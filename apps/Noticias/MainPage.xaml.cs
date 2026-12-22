using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Navigation;

namespace Noticias
{
    /// <summary>
    /// News and sport, as the Windows Phone hubs did them: four lists side by side. "clube" first (the clubs followed: what is on now,
    /// the next match, the last result and what the papers say), then today's matches, sport and the news of Portugal. What was shown
    /// last time opens at once; the new comes after. A touch on a row opens the story or the match.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private const int FreshMinutes = 10;
        private readonly bool[] _loading = new bool[4];
        private List<Clube> _clubs = Clubes.All();
        private bool _clubsChanged;

        public MainPage()
        {
            this.InitializeComponent();
            Clubes.PutBack += async () => await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.High, () => { _clubs = Clubes.All(); _clubsChanged = true; });
            NavigationCacheMode = NavigationCacheMode.Required;
            ClubTab.Header = Lang.L("clube");
            GamesTab.Header = Lang.L("jogos");
            SportTab.Header = Lang.L("desporto");
            NewsTab.Header = Lang.L("notícias");
            // back to the app a while later: the tab on screen is read again if it is old
            Window.Current.VisibilityChanged += (s, e) => { if (e.Visible) Load(Tabs.SelectedIndex, false); };
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.NavigationMode == NavigationMode.Back) return;   // back from a story: the lists stay where they were
            Pais.CheckKept();
            for (int i = 0; i < 4; i++) ShowKept(i);
            string open = e.Parameter as string;
            if (open == "jogos") Tabs.SelectedIndex = 1;
            else if (open == "desporto") Tabs.SelectedIndex = 2;
            else if (open == "noticias" || _clubs.Count == 0 && string.IsNullOrEmpty(open)) Tabs.SelectedIndex = 3;   // no club followed: the news first
            Load(0, false);   // the clubs always: the tile and the lock screen live on them
            if (Tabs.SelectedIndex != 0) Load(Tabs.SelectedIndex, false);
        }

        /// <summary>Opened again from a link (rocka-noticias:?jogos): the tab asked.</summary>
        public void Open(string tab)
        {
            Tabs.SelectedIndex = tab == "jogos" ? 1 : tab == "desporto" ? 2 : tab == "noticias" ? 3 : 0;
        }

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Tabs.SelectedIndex >= 0) Load(Tabs.SelectedIndex, false);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) { Load(Tabs.SelectedIndex < 0 ? 0 : Tabs.SelectedIndex, true); }

        private static string KeyOf(int tab) { return tab == 0 ? "clube" : tab == 1 ? "jogos" : tab == 2 ? "desporto" : "noticias"; }

        private ListView ListOf(int tab) { return tab == 0 ? ClubList : tab == 1 ? GamesList : tab == 2 ? SportList : NewsList; }

        // ---- what was kept, at once ----

        private void ShowKept(int tab)
        {
            DateTime now = DateTime.Now;
            if (tab == 0)
            {
                Dictionary<string, List<Jogo>> games = new Dictionary<string, List<Jogo>>();
                Dictionary<string, List<Noticia>> news = new Dictionary<string, List<Noticia>>();
                foreach (Clube c in _clubs)
                {
                    games[c.Name] = Arquivo.UnpackGames(Arquivo.Kept("clube.j." + Safe(c.Name)));
                    news[c.Name] = Feeds.Unpack(Arquivo.Kept("clube.n." + Safe(c.Name)));
                }
                ClubList.ItemsSource = ClubRows(games, news, now);
            }
            else if (tab == 1) GamesList.ItemsSource = GameRows(Arquivo.UnpackGames(Arquivo.Kept("jogos")), now);
            else ListOf(tab).ItemsSource = NewsRows(Feeds.Unpack(Arquivo.Kept(KeyOf(tab))), now);
        }

        // ---- and then the new ----

        private async void Load(int tab, bool force)
        {
            if (tab < 0 || tab > 3 || _loading[tab]) return;
            Pais.CheckKept();
            if (!force && Arquivo.Age(KeyOf(tab)) < FreshMinutes && !(tab == 0 && _clubsChanged)) return;
            _loading[tab] = true;
            Pais country = Pais.Now;
            Say("a atualizar…");
            try
            {
                DateTime now = DateTime.Now;
                if (tab == 0)
                {
                    if (!await LoadClubsAsync()) { Say("Sem rede ou os sites não responderam. Mostro o que tinha."); Done(tab, country); return; }
                }
                else if (tab == 1)
                {
                    List<Jogo> today = await Jogos.TodayAsync(Arquivo.UnpackGames(Arquivo.Kept("jogos")));
                    if (Again(tab, country)) return;
                    if (today == null) { Say("Sem rede ou o serviço dos jogos não respondeu. Mostro o que tinha."); Done(tab, country); return; }
                    Arquivo.Keep("jogos", Arquivo.PackGames(today));
                    GamesList.ItemsSource = GameRows(today, now);
                }
                else
                {
                    List<Noticia> list = await Feeds.ReadAsync(tab == 2 ? country.Sport : country.News, 40);
                    if (Again(tab, country)) return;
                    if (list.Count > 0) Arquivo.Keep(KeyOf(tab), Feeds.Pack(list));
                    ListOf(tab).ItemsSource = NewsRows(list.Count > 0 ? list : Feeds.Unpack(Arquivo.Kept(KeyOf(tab))), now);
                    if (tab == 3 && _clubs.Count == 0 && list.Count > 0)
                    {
                        // no club: the tile, the lock screen and the Cortana get the news itself
                        await Arquivo.ShareAsync(new List<string>(), list);
                        await Arquivo.TileAsync(new List<string>(), list);
                    }
                    if (list.Count == 0) { Say("Sem rede ou os jornais não responderam. Mostro o que tinha."); Done(tab, country); return; }
                }
                Say(null);
            }
            catch (Exception) { Say("Não consegui atualizar. Mostro o que tinha."); }
            Done(tab, country);
        }

        // and once more when the country was changed while the tile or the summary was being written
        private void Done(int tab, Pais asked)
        {
            _loading[tab] = false;
            if (asked != Pais.Now) Load(tab, true);
        }

        // the country was changed while this was coming: it is not shown nor kept, and the new one is asked for
        private bool Again(int tab, Pais asked)
        {
            if (asked == Pais.Now) return false;
            _loading[tab] = false;
            Load(tab, true);
            return true;
        }

        // false when neither matches nor news came
        private async Task<bool> LoadClubsAsync()
        {
            _clubsChanged = false;
            List<Clube> clubs = _clubs.ToList();
            Pais country = Pais.Now;
            if (clubs.Count == 0) { ClubList.ItemsSource = ClubRows(new Dictionary<string, List<Jogo>>(), new Dictionary<string, List<Noticia>>(), DateTime.Now); Arquivo.Keep("clube", "1"); return true; }
            Task<List<Jogo>>[] games = clubs.Select(c => Jogos.ClubAsync(c, Arquivo.UnpackGames(Arquivo.Kept("clube.j." + Safe(c.Name))))).ToArray();
            Task<List<Noticia>[]> news = Clubes.NewsAsync(clubs, 6);
            await Task.WhenAll(games.Cast<Task>().Concat(new Task[] { news }));
            if (country != Pais.Now) return await LoadClubsAsync();
            Dictionary<string, List<Jogo>> g = new Dictionary<string, List<Jogo>>();
            Dictionary<string, List<Noticia>> n = new Dictionary<string, List<Noticia>>();
            bool came = false;
            for (int i = 0; i < clubs.Count; i++)
            {
                string key = Safe(clubs[i].Name);
                List<Jogo> gi = games[i].Result;
                List<Noticia> ni = news.Result[i];
                // what did not come keeps what was there: a missing answer is not "no matches"
                if (gi == null) gi = Arquivo.UnpackGames(Arquivo.Kept("clube.j." + key)); else { came |= gi.Count > 0 || clubs[i].Espn.Length > 0 || clubs[i].Calendars.Count > 0; Arquivo.Keep("clube.j." + key, Arquivo.PackGames(gi)); }
                if (ni.Count == 0) ni = Feeds.Unpack(Arquivo.Kept("clube.n." + key)); else { came = true; Arquivo.Keep("clube.n." + key, Feeds.Pack(ni)); }
                g[clubs[i].Name] = gi;
                n[clubs[i].Name] = ni;
            }
            if (came) Arquivo.Keep("clube", "1");
            DateTime now = DateTime.Now;
            ClubList.ItemsSource = ClubRows(g, n, now);
            // the summary for the lock screen and the Cortana, and the tile
            List<string> lines = Arquivo.ClubLines(clubs, g, now);
            List<Noticia> top = clubs.SelectMany(c => n[c.Name].Take(2)).OrderByDescending(x => x.Date).ToList();
            await Arquivo.ShareAsync(lines, top);
            await Arquivo.TileAsync(lines, top);
            return came;
        }

        private static string Safe(string name)
        {
            return new string((name ?? string.Empty).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        }

        // ---- the rows ----

        // per club: on now, the next two, the last two results, then what the papers say
        private List<Linha> ClubRows(Dictionary<string, List<Jogo>> games, Dictionary<string, List<Noticia>> news, DateTime now)
        {
            List<Linha> rows = new List<Linha>();
            if (_clubs.Count == 0) rows.Add(Linha.Nothing("Ainda não segues nenhum clube. Escolhe um nas definições ⚙."));
            foreach (Clube c in _clubs)
            {
                rows.Add(Linha.Heading(c.Name.ToUpperInvariant()));
                List<Jogo> list;
                games.TryGetValue(c.Name, out list);
                list = list ?? new List<Jogo>();
                DateTimeOffset cut = DateTimeOffset.Now.AddHours(-3);
                List<Jogo> live = list.Where(j => j.State == "in").ToList();
                List<Jogo> next = list.Where(j => j.State == "pre" && j.Start > cut).OrderBy(j => j.Start).Take(2).ToList();
                List<Jogo> last = list.Where(j => j.State == "post").OrderByDescending(j => j.Start).Take(2).ToList();
                foreach (Jogo j in live.Concat(next).Concat(last)) rows.Add(Linha.FromGame(j, now, c));
                if (list.Count == 0)
                    rows.Add(Linha.Nothing(c.Espn.Length == 0 && c.Calendars.Count == 0
                        ? "Para ver os jogos, junta o calendário do clube (.ics) nas definições ⚙."
                        : "Sem jogos nas últimas e nas próximas semanas."));
                List<Noticia> said;
                if (news.TryGetValue(c.Name, out said)) foreach (Noticia x in said.Take(4)) rows.Add(Linha.FromNews(x, now));
            }
            return rows;
        }

        private static List<Linha> GameRows(List<Jogo> games, DateTime now)
        {
            List<Linha> rows = new List<Linha>();
            foreach (IGrouping<string, Jogo> g in games.GroupBy(j => j.Competition))
            {
                rows.Add(Linha.Heading(g.Key.ToUpperInvariant()));
                foreach (Jogo j in g) rows.Add(Linha.FromGame(j, now, null));
            }
            if (rows.Count == 0) rows.Add(Linha.Nothing("Hoje não há jogos nas competições deste país."));
            return rows;
        }

        private static List<Linha> NewsRows(List<Noticia> list, DateTime now)
        {
            List<Linha> rows = list.Select(n => Linha.FromNews(n, now)).ToList();
            if (rows.Count == 0) rows.Add(Linha.Nothing("A carregar as notícias…"));
            return rows;
        }

        private async void Row_Click(object sender, ItemClickEventArgs e)
        {
            Linha l = e.ClickedItem as Linha;
            if (l == null || string.IsNullOrEmpty(l.Link)) return;
            if (l.Story != null && !l.Story.Outside)
            {
                // read here; the other stories of the same list come after it
                List<Noticia> all = ((sender as ListView)?.ItemsSource as List<Linha> ?? new List<Linha> { l }).Where(x => x.Story != null && !x.Story.Outside).Select(x => x.Story).ToList();
                LerPage.Open(Frame, all, all.IndexOf(l.Story));
                return;
            }
            if (!await Links.OpenAsync(l.Link)) Say("Não consegui abrir a ligação.");
        }

        private void Say(string text)
        {
            Status.Text = text ?? string.Empty;
            Status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---- the clubs followed: a calendar link for each, add one, take one off ----

        private void Clubs_Click(object sender, RoutedEventArgs e)
        {
            ClubsPanel.Children.Clear();
            ClubsPanel.Children.Add(new TextBlock { Text = Lang.L("PAÍS DAS NOTÍCIAS"), Style = (Style)Application.Current.Resources["RkMeta"], Margin = new Thickness(0, 0, 0, 8) });
            ComboBox country = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 20) };
            foreach (Pais p in Pais.All) country.Items.Add(p.Name);
            country.SelectedIndex = Array.IndexOf(Pais.All, Pais.Now);
            country.SelectionChanged += (s, a) => { if (country.SelectedIndex >= 0 && Pais.All[country.SelectedIndex] != Pais.Now) { Pais.Now = Pais.All[country.SelectedIndex]; _countryChanged = true; } };
            ClubsPanel.Children.Add(country);
            ClubsPanel.Children.Add(new TextBlock { Text = "CLUBES SEGUIDOS", Style = (Style)Application.Current.Resources["RkMeta"], Margin = new Thickness(0, 0, 0, 8) });
            foreach (Clube c in _clubs.ToList())
            {
                Clube club = c;
                Grid head = new Grid();
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                head.Children.Add(new TextBlock { Text = club.Name, Style = (Style)Application.Current.Resources["RkBody"], FontWeight = Windows.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                Button off = new Button { Content = "", Style = (Style)Application.Current.Resources["RkAction"] };
                Grid.SetColumn(off, 1);
                off.Click += (s, a) => { _clubs.Remove(club); _clubsChanged = true; Clubs_Click(null, null); };
                head.Children.Add(off);
                ClubsPanel.Children.Add(head);
                TextBox ics = new TextBox { PlaceholderText = "calendário (.ics), opcional", Text = club.Calendars.FirstOrDefault() ?? string.Empty, InputScope = Url(), Margin = new Thickness(0, 0, 0, 12), FontSize = 14 };
                ics.TextChanged += (s, a) =>
                {
                    string v = ics.Text.Trim().Replace("webcal://", "https://");
                    club.Calendars = v.Length > 0 ? new List<string> { v } : new List<string>();
                    _clubsChanged = true;
                };
                ClubsPanel.Children.Add(ics);
            }
            TextBox name = new TextBox { PlaceholderText = "seguir outro clube (nome)", Margin = new Thickness(0, 8, 0, 6), FontSize = 14 };
            Button add = new Button { Content = "seguir", HorizontalAlignment = HorizontalAlignment.Right, Background = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["Brand"], Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.White), BorderThickness = new Thickness(0), MinHeight = 40 };
            add.Click += (s, a) =>
            {
                string n = name.Text.Trim();
                if (n.Length == 0 || _clubs.Any(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase))) return;
                // ESPN is searched by the name's longest word ("sporting", "braga"); the news by the whole name
                string word = n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).OrderByDescending(w => w.Length).First().ToLowerInvariant();
                _clubs.Add(new Clube { Name = n, Espn = word.Length >= 4 ? word : string.Empty, News = "\"" + n + "\"" });
                _clubsChanged = true;
                Clubs_Click(null, null);
            };
            ClubsPanel.Children.Add(name);
            ClubsPanel.Children.Add(add);
            Button look = new Button { Content = "aspeto: tema e fundo", Style = (Style)Application.Current.Resources["RkAction"], FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI"), FontSize = 15, Padding = new Thickness(0, 10, 0, 10), Margin = new Thickness(0, 16, 0, 0) };
            look.Click += (s, a) => { ClubsFlyout.Hide(); Rocka.Ui.Definicoes.MostrarAspeto(); };
            ClubsPanel.Children.Add(look);
            ClubsPanel.Children.Add(new TextBlock { Text = Obrigado.Titulo.ToUpperInvariant(), Style = (Style)Application.Current.Resources["RkMeta"], Margin = new Thickness(0, 24, 0, 8) });
            ClubsPanel.Children.Add(Obrigado.Painel());
            Lang.Apply(ClubsPanel);   // made again while it is open, and Lang only looks at a flyout once
            if (sender != null) FlyoutBase.ShowAttachedFlyout(ClubsButton);
        }

        private static Windows.UI.Xaml.Input.InputScope Url()
        {
            Windows.UI.Xaml.Input.InputScope s = new Windows.UI.Xaml.Input.InputScope();
            s.Names.Add(new Windows.UI.Xaml.Input.InputScopeName(Windows.UI.Xaml.Input.InputScopeNameValue.Url));
            return s;
        }

        private bool _countryChanged;

        private void ClubsFlyout_Closed(object sender, object e)
        {
            if (_countryChanged)
            {
                _countryChanged = false;
                if (_clubsChanged) Clubes.Save(_clubs); else _clubs = Clubes.All();   // a list never touched follows the country
                Arquivo.Clear();
                for (int i = 0; i < 4; i++) ShowKept(i);
                Load(0, true);
                if (Tabs.SelectedIndex > 0) Load(Tabs.SelectedIndex, true);
                if (_clubs.Count == 0 && Tabs.SelectedIndex != 3) Load(3, true);   // the tile is made of the news
                return;
            }
            if (!_clubsChanged) return;
            Clubes.Save(_clubs);
            ShowKept(0);
            Load(0, true);
        }
    }
}

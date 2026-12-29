using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;

namespace Cortana
{
    /// <summary>
    /// The Cortana as a hub (docs/design.md 19): four panels, hoje · social · ler · tempo, moved by Rocka.Ui.Panorama.
    /// The news sections are filters on top of "ler". Eu (with ligações), agenda, jogos and definições open as a page over the hub,
    /// from the tiles and the links of "hoje". Those pages are parked once (one place per piece) and only shown in a host.
    /// </summary>
    public sealed partial class MainPage
    {
        private const int Today = 0, Social = 1, Read = 2, Weather = 3;
        private static readonly string[] HubOrder = { "hoje", "social", "ler", "tempo" };
        private static readonly Dictionary<string, string> DetailTitles = new Dictionary<string, string>
        {
            { "eu", "eu" }, { "agenda", "agenda" }, { "jogos", "jogos de hoje" }, { "ligações", "as tuas apps" }, { "avisos", "definições" }
        };

        private Rocka.Ui.Panorama _hub;

        // every page that is not a panel, by its Portuguese name: shown in one host at a time, never in two places
        private readonly Dictionary<string, UIElement> _parked = new Dictionary<string, UIElement>();
        private string _section;
        private readonly Dictionary<string, Button> _chips = new Dictionary<string, Button>();
        private Grid _detail;
        private TextBlock _detailTitle;
        private ContentPresenter _detailHost;
        private string _detailKey;
        private bool _opening;
        private Grid _mePage;
        private ContentPresenter _meLinks;
        private Rocka.Ui.PassosView _meSteps;
        private ScrollViewer _meScroll;
        private TextBlock _copyLine;

        /// <summary>Called once from the constructor.</summary>
        private void ArrangeHub()
        {
            foreach (FrameworkElement page in Store.Children.OfType<FrameworkElement>().ToList())
            {
                Store.Children.Remove(page);
                _parked[(string)page.Tag] = page;
            }
            NewsTiles.Open = ReadStory;
            NewsTiles.Menu = StoryMenu;
            BuildChips();
            ShowSectionContent("notícias");
            _hub = new Rocka.Ui.Panorama(Pano, Sky, BigTitle, TitleBar, "ms-appx:///Assets/Hub.jpg", HomePanel, SocialPanel, ReadPanel, WeatherPanel) { Arrived = Arrive, Resized = () => { DrawDay(); DrawSuite(); ShowNews(_news, _sport); }, Trace = s => Data.Note(s) };
            foreach (FrameworkElement list in new FrameworkElement[] { HomePanel, SocialList, NewsList, SportList, LaterList, WeatherPanel }) _hub.Watch(list);
            BuildDetail();
            BuildMePage();
            var tidy = CopiaCentro.CleanOnceAsync();   // loose parts of a backup that was cut short
            CopiaDrive.Watch();
#if DEBUG
            var proof = Prova.RunAsync();
#endif
            SocialEmpty.ActionClick += (s, e) => OpenDetail("eu");   // an empty social: the steps that fill it
        }

        // a panel asks for what it shows the first time it is reached
        private async void Arrive(int panel)
        {
            string key = HubOrder[panel];
            if (!_loadedCats.Add(key)) return;
            try { await LoadSectionAsync(key); }
            catch (Exception ex) { _loadedCats.Remove(key); Data.Note("painel " + key + " falhou: " + ex.GetType().Name); }
        }

        // ---- hoje: the day in tiles ----

        private List<Rocka.Resumo> _waiting = new List<Rocka.Resumo>();
        private List<Rocka.Passo> _ended = new List<Rocka.Passo>();   // accounts whose session ended: they bring nothing until the person signs in
        private Rocka.Resumo _playing;
        private string _noPlace;   // said in the weather tile when there is neither a location nor a city

        private static TextBlock Words(string text, double size, bool thin, int lines)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty, FontFamily = new FontFamily("Segoe UI"), FontSize = size, FontWeight = thin ? Windows.UI.Text.FontWeights.Light : Windows.UI.Text.FontWeights.Normal,
                Foreground = new SolidColorBrush(Windows.UI.Colors.White), TextWrapping = TextWrapping.Wrap, MaxLines = lines, TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        // small words at the top, large thin ones at the foot (the weather the other way round)
        private void DayTile(string small, TextBlock large, bool wide, string brush, string open, bool largeFirst = false)
        {
            double cell = Math.Floor((Rocka.Ui.Panorama.ColumnWidth + 6) / 2), width = wide ? cell * 2 - 6 : cell - 6;
            Grid box = new Grid { Width = width, Height = wide ? 112 : 140, Background = (Brush)Application.Current.Resources[brush] };
            TextBlock about = Words(small, 14, false, 2);
            about.VerticalAlignment = largeFirst ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            about.Margin = new Thickness(12, 9, 10, 9);
            large.VerticalAlignment = largeFirst ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            large.Margin = largeFirst ? new Thickness(10, 0, 4, 0) : new Thickness(12, 30, 10, 8);
            box.Children.Add(about);
            box.Children.Add(large);
            Button tile = Rocka.Ui.HubTiles.Touchable(box, small + ", " + large.Text);
            Rocka.Ui.HubTiles.Span(tile, wide ? 2 : 1, 1);
            tile.Click += async (s, e) =>
            {
                if (!open.StartsWith("rocka-", StringComparison.Ordinal)) { Select(open); return; }
                try { await Windows.System.Launcher.LaunchUriAsync(new Uri(open)); } catch (Exception) { }
            };
            if (open == "por ler") tile.Name = "DayWaiting";
            (wide ? (Panel)WideTiles : DayTiles).Children.Add(tile);
        }

        private void DrawDay()
        {
            double cell = Math.Floor((Rocka.Ui.Panorama.ColumnWidth + 6) / 2);
            DayTiles.ItemWidth = cell;
            DayTiles.ItemHeight = 146;
            DayTiles.Children.Clear();
            WideTiles.Children.Clear();

            if (_weather != null) DayTile(_weather.Place + ", " + _weather.Text, Words(_weather.Temp + "°", 66, true, 1), false, "BrandDeep", "tempo", true);
            else DayTile(Shown("tempo"), Words(_noPlace ?? L.T("a ver o tempo...", "checking the weather..."), 18, true, 4), false, "BrandDeep", _noPlace != null ? "avisos" : "tempo");

            Appt a = Appt.Next(_agenda);
            if (a != null)
            {
                DayTile(string.Join(", ", new[] { a.Day, a.When }.Where(x => !string.IsNullOrEmpty(x))), Words(a.Subject, 22, true, 3), false, "HubTileBack", "agenda");
            }
            else DayTile(Shown("agenda"), Words(L.T("nada marcado", "nothing planned"), 22, true, 3), false, "HubTileBack", "agenda");

            foreach (Rocka.Passo p in _ended)
                DayTile(L.T("a sessão terminou", "the session ended"), Words(L.F("{0}: entra outra vez", "{0}: sign in again", p.Title), 22, true, 2), true, "BrandDeep", p.Link);

            if (_waiting.Count > 0)
            {
                int total = _waiting.Sum(r => r.Count);
                string where = string.Join(", ", _waiting.Select(r => L.F("{0} no {1}", "{0} on {1}", r.Count, Brain.NetName(r.App))));
                Rocka.Resumo first = _waiting.FirstOrDefault(r => r.Lines.Count > 0 && r.Lines[0].Length > 0);
                string head = L.F("{0} por ler", "{0} unread", total);
                DayTile(first != null ? head + ": " + where : head, Words(first != null ? first.Lines[0] : where, 22, true, 2), true, "HubTileBack", "por ler");
            }
            if (_playing != null)
                DayTile(L.T("a tocar no Stream", "playing in Stream"), Words(_playing.Lines[0] + (_playing.Lines.Count > 1 && _playing.Lines[1].Length > 0 ? ", " + _playing.Lines[1] : string.Empty), 22, true, 2), true, "HubTileBack", "rocka-som:");
        }

        // ---- the suite, under the day ----

        private int _suiteTurn;

        private async void DrawSuite()
        {
            int turn = ++_suiteTurn;
            List<SuiteApp> apps;
            try { apps = await SuiteApp.LoadAsync(); } catch (Exception ex) { Data.Note("apps: " + ex.GetType().Name); return; }
            if (turn != _suiteTurn) return;   // asked again meanwhile (turned, back in the app): only the last one draws
            double cell = Math.Floor((Rocka.Ui.Panorama.ColumnWidth + 6) / 4), side = cell - 6;
            SuiteTiles.ItemWidth = cell;
            SuiteTiles.ItemHeight = cell + 20;
            SuiteTiles.Children.Clear();
            foreach (SuiteApp app in apps)
            {
                Rocka.Resumo news = app.Summary == null ? null : _waiting.FirstOrDefault(r => r.App == app.Summary);
                Grid sign = new Grid { Width = side, Height = side, Background = SuiteApp.Plate, VerticalAlignment = VerticalAlignment.Top, Opacity = app.Installed ? 1 : 0.45 };
                sign.Children.Add(new Image { Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(app.Picture), Width = side * 0.62, Height = side * 0.62 });
                if (app.Installed && news != null) Rocka.Ui.HubTiles.Mark(sign, news.Count > 99 ? "99" : news.Count.ToString(), (Brush)Application.Current.Resources["BrandDeep"]);
                Grid box = new Grid { Width = side, Height = side + 20 };
                box.Children.Add(sign);
                box.Children.Add(new TextBlock { Text = app.Name, FontFamily = new FontFamily("Segoe UI"), FontSize = 13, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom });
                Button tile = Rocka.Ui.HubTiles.Touchable(box, app.Name + ", " + app.What + (app.Installed ? string.Empty : ", " + L.T("por instalar", "not installed")));
                SuiteApp one = app;
                tile.Click += async (s, e) => await one.GoAsync();
                SuiteTiles.Children.Add(tile);
            }
        }

        private void Links_Click(object sender, RoutedEventArgs e) { OpenDetail("ligações"); }
        private void Me_Click(object sender, RoutedEventArgs e) { OpenDetail("eu"); }
        private void Settings_Click(object sender, RoutedEventArgs e) { OpenDetail("avisos"); }
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
        private void Title_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e) { OpenDetail("eu"); }   // who you are, the first steps, how each app is

        // ---- topics: the chips over the news are "all", sport, then the person's topics, then "+" to follow one more ----

        private sealed class TopicPage { public ListView List; public TextBlock Status; public UIElement Root; }
        private readonly Dictionary<string, TopicPage> _topicPages = new Dictionary<string, TopicPage>();

        private TopicPage PageFor(Topic t)
        {
            TopicPage page;
            if (_topicPages.TryGetValue(t.Key, out page)) return page;
            Grid g = new Grid();
            ListView list = new ListView { ItemTemplate = (DataTemplate)Resources["NewsTemplate"], ItemContainerStyle = (Style)Application.Current.Resources["RkRow"], SelectionMode = ListViewSelectionMode.None };
            TextBlock status = new TextBlock { IsHitTestVisible = false, Margin = new Thickness(0, 24, 24, 0), FontFamily = new FontFamily("Segoe UI"), FontSize = 17, Foreground = (Brush)Application.Current.Resources["HubSoft"], TextWrapping = TextWrapping.Wrap };
            g.Children.Add(list);
            g.Children.Add(status);
            _hub?.Watch(list);
            page = new TopicPage { List = list, Status = status, Root = g };
            _topicPages[t.Key] = page;
            _parked[t.Key] = g;
            return page;
        }

        private Button Chip(string text, string section)
        {
            Button chip = new Button { Content = text, Style = (Style)Application.Current.Resources["RkAction"], FontFamily = new FontFamily("Segoe UI"), FontSize = 20, FontWeight = Windows.UI.Text.FontWeights.Light, Padding = new Thickness(10, 0, 10, 0) };
            if (section != null)
            {
                chip.Click += async (o, a) => await ShowSectionAsync(section);
                _chips[section] = chip;
            }
            return chip;
        }

        private void BuildChips()
        {
            _chipsFor = ChipsKey();
            ChipBar.Children.Clear();
            _chips.Clear();
            ChipBar.Children.Add(Chip(L.T("tudo", "all"), "notícias"));
            ChipBar.Children.Add(Chip(Shown("guardados"), "guardados"));
            if (_parked.ContainsKey("desporto")) ChipBar.Children.Add(Chip(Shown("desporto"), "desporto"));
            foreach (Topic t in Topics.All)
            {
                PageFor(t);
                Button chip = Chip(t.Shown, t.Key);
                string key = t.Key;
                // hold (or right-click) a topic to stop following it
                MenuFlyout menu = new MenuFlyout();
                MenuFlyoutItem drop = new MenuFlyoutItem { Text = L.T("deixar de seguir", "unfollow") };
                drop.Click += (o, a) => Unfollow(key);
                menu.Items.Add(drop);
                FlyoutBase.SetAttachedFlyout(chip, menu);
                chip.Holding += (o, a) => { if (a.HoldingState == Windows.UI.Input.HoldingState.Started) FlyoutBase.ShowAttachedFlyout(chip); };
                chip.RightTapped += (o, a) => FlyoutBase.ShowAttachedFlyout(chip);
                ChipBar.Children.Add(chip);
            }
            Button plus = Chip("+ " + L.T("tema", "topic"), null);
            plus.Click += async (o, a) => await FollowAsync();
            ChipBar.Children.Add(plus);
            if (_section != null && _chips.ContainsKey(_section)) ShowSectionContent(_section);
        }

        private string _chipsFor;   // what the chips were built for
        private static string ChipsKey() { return Profile.Lang + "|" + Profile.CountryCode + "|" + string.Join("|", Topics.All.Select(t => t.Key)); }

        private void RebuildTopics()
        {
            // only when the language, the country or the topics changed: coming back from a story finds the section where it was left
            if (ChipsKey() == _chipsFor) return;
            foreach (string k in _topicPages.Keys.ToList()) { _parked.Remove(k); _loadedCats.Remove(k); }
            _topicPages.Clear();
            if (_section != null && _section != "notícias" && _section != "desporto" && _section != "guardados") ShowSectionContent("notícias");
            BuildChips();
        }

        private async Task FollowAsync()
        {
            TextBox box = new TextBox { PlaceholderText = L.T("por exemplo: Fórmula 1, clima, Lisboa", "for example: Formula 1, climate, London"), IsSpellCheckEnabled = false };
            ContentDialog d = new ContentDialog
            {
                Title = L.T("Seguir um tema", "Follow a topic"),
                Content = new StackPanel { Children = { new TextBlock { Text = L.T("Uma palavra ou frase. Mostro as notícias sobre isso, na tua língua.", "A word or phrase. I'll show news about it, in your language."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }, box } },
                PrimaryButtonText = L.T("seguir", "follow"),
                SecondaryButtonText = L.T("cancelar", "cancel")
            };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            Topic t = Topics.Follow(box.Text);
            if (t == null) return;
            BuildChips();
            await ShowSectionAsync(t.Key);
        }

        private void Unfollow(string key)
        {
            Topics.Unfollow(key);
            _topicPages.Remove(key);
            _parked.Remove(key);
            _loadedCats.Remove(key);
            if (_section == key) ShowSectionContent("notícias");
            BuildChips();
        }

        // ---- notícias: one list, the section chosen on top ----

        private void ShowSectionContent(string section)
        {
            UIElement page;
            if (!_parked.TryGetValue(section, out page)) return;
            SectionHost.Content = null;   // the section shown before goes back to being only parked
            SectionHost.Content = page;
            _section = section;
            foreach (var chip in _chips) chip.Value.Foreground = chip.Key == section ? (Brush)Application.Current.Resources["RkInk"] : (Brush)Application.Current.Resources["HubSoft"];
        }

        private async Task ShowSectionAsync(string section)
        {
            if (section == _section) return;
            ShowSectionContent(section);
            _hub.ShowTitle(true);
            if (section == "guardados") await LoadLaterAsync();   // read anew each time: a story may have been kept meanwhile
            else if (section != "notícias" && _loadedCats.Add(section)) await LoadSectionAsync(section);
        }

        // ---- pages over the hub ----

        private void BuildDetail()
        {
            Grid root = Content as Grid;
            if (root == null) return;
            // read from XAML, so that the colour follows the theme when it is changed here; solid, or the hub would show through the text
            _detail = (Grid)Windows.UI.Xaml.Markup.XamlReader.Load("<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Background='{ThemeResource RkSolid}'/>");
            _detail.Visibility = Visibility.Collapsed;
            Grid.SetRowSpan(_detail, Math.Max(1, root.RowDefinitions.Count));
            _detail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });
            _detail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Button back = new Button { Content = "", Style = (Style)Application.Current.Resources["RkAction"], Width = 48 };
            back.Click += (o, e) => CloseDetail();
            _detailTitle = new TextBlock { Style = (Style)Application.Current.Resources["RkTitle"], FontWeight = Windows.UI.Text.FontWeights.Light, FontSize = 32, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            Grid.SetColumn(_detailTitle, 1);
            head.Children.Add(back);
            head.Children.Add(_detailTitle);
            _detail.Children.Add(head);
            _detailHost = new ContentPresenter();
            Grid.SetRow(_detailHost, 1);
            _detail.Children.Add(_detailHost);
            root.Children.Add(_detail);
            SystemNavigationManager.GetForCurrentView().BackRequested += (s, e) =>
            {
                if (e.Handled || Frame == null || Frame.Content != this) return;
                if (_detailKey != null) { CloseDetail(); e.Handled = true; }
                else if (_hub.Back()) e.Handled = true;   // to "hoje" first, and only then out of the app
            };
        }

        // Eu: who you are, how each app is (ligações), and the settings
        private void BuildMePage()
        {
            _mePage = new Grid();
            _mePage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _mePage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            StackPanel top = new StackPanel { Padding = new Thickness(14, 4, 8, 8) };
            top.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(Profile.Name) ? L.T("o teu telemóvel", "your phone") : Profile.Name, Style = (Style)Application.Current.Resources["RkName"] });
            top.Children.Add(new TextBlock { Text = L.T("como está cada app, e as definições", "how each app is doing, and settings"), Style = (Style)Application.Current.Resources["RkMeta"], Margin = new Thickness(0, 2, 0, 6) });
            StackPanel inside = new StackPanel { Orientation = Orientation.Horizontal };
            inside.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center });
            inside.Children.Add(new TextBlock { Text = L.T("definições", "settings"), FontFamily = new FontFamily("Segoe UI"), FontSize = 15, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            Button settings = new Button { Content = inside, Style = (Style)Application.Current.Resources["RkAction"], Margin = new Thickness(-10, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            settings.Click += (o, e) => OpenDetail("avisos");
            top.Children.Add(settings);
            Button copy = MeAction("\uE74E", L.T("cópia de segurança", "backup"));
            copy.Click += (o, e) => OpenCopy();
            top.Children.Add(copy);
            _copyLine = new TextBlock { Style = (Style)Application.Current.Resources["RkMeta"], Margin = new Thickness(26, -8, 0, 6) };
            top.Children.Add(_copyLine);
            Button test = MeAction("\uE774", L.T("testar ligações", "test connections"));
            test.Click += (o, e) => OpenCustom(L.T("testar ligações", "test connections"), Testar.Build());
            top.Children.Add(test);
            _mePage.Children.Add(top);
            // the ecosystem's first steps, the same list as the sheet of every app (docs/design.md 15), above how each app is
            _meSteps = new Rocka.Ui.PassosView { Background = (Brush)Application.Current.Resources["RkCard"], Margin = new Thickness(0, 0, 0, 10) };
            top.Children.Add(_meSteps);
            _meLinks = new ContentPresenter();
            Grid.SetRow(_meLinks, 1);
            _mePage.Children.Add(_meLinks);
            // the steps and the connections together can be taller than the screen: the whole page scrolls, nothing is squeezed
            _meScroll = new ScrollViewer { Content = _mePage, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        }

        private static Button MeAction(string glyph, string text)
        {
            StackPanel inside = new StackPanel { Orientation = Orientation.Horizontal };
            inside.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center });
            inside.Children.Add(new TextBlock { Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = 15, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            Button b = new Button { Content = inside, Style = (Style)Application.Current.Resources["RkAction"], Margin = new Thickness(-10, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(b, text);
            return b;
        }

        internal void OpenCopy() { OpenCustom(L.T("cópia de segurança", "backup"), CopiaPage.Get().Root); }

        private UIElement PageFor(string key)
        {
            if (key == "eu")
            {
                bool late;
                _copyLine.Text = CopiaPage.LastLine(out late);
                _copyLine.Foreground = (Brush)Application.Current.Resources[late ? "RkError" : "RkMuted"];
                UIElement links;
                _parked.TryGetValue("ligações", out links);
                _meLinks.Content = links;
                return _meScroll;
            }
            UIElement page;
            return _parked.TryGetValue(key, out page) ? page : null;
        }

        private async void OpenDetail(string key)
        {
            if (_detail == null || _opening) return;   // a second touch while one opens is ignored
            _opening = true;
            try
            {
                if (_detailKey != null) CloseDetail(true);
                UIElement page = PageFor(key);
                if (page == null) return;
                _detailHost.Content = page;
                _detailTitle.Text = Shown(DetailTitles.ContainsKey(key) ? DetailTitles[key] : key);
                _detailKey = key;
                _detail.Visibility = Visibility.Visible;
                if (key == "eu" && _meSteps != null) await _meSteps.LoadAsync(true);
                if (key == "eu" || key == "ligações") LinksList.ItemsSource = await LinkItem.LoadAsync();
                else if (_loadedCats.Add(key)) await LoadSectionAsync(key);
            }
            catch (Exception ex) { Data.Note("pagina " + key + " falhou: " + ex.GetType().Name); }
            finally { _opening = false; }
        }

        // "swap": another page opens in its place, so the hub is not drawn again now
        private void CloseDetail() { CloseDetail(false); }
        private void CloseDetail(bool swap)
        {
            if (_detailKey == null) return;
            try
            {
                _detailHost.Content = null;
                if (_meLinks != null) _meLinks.Content = null;   // ligações back to being only parked
            }
            finally
            {
                _detailKey = null;
                _detail.Visibility = Visibility.Collapsed;
                // this app's own things came from a backup, maybe finished after its page was closed: the hub is drawn again from them
                if (!swap && CopiaPage.TakeChanged()) { Frame.Navigate(typeof(MainPage)); Frame.BackStack.Clear(); }
            }
        }

        // a page built for the moment (a person's page), over the hub

        private void OpenCustom(string title, UIElement content)
        {
            if (_detail == null) return;
            if (_detailKey != null) CloseDetail(true);
            _detailHost.Content = content;
            _detailTitle.Text = title;
            _detailKey = "custom";
            _detail.Visibility = Visibility.Visible;
        }

        // ---- everything that waits, from every app, on one page: a touch opens the app where it is ----

        private void OpenWaiting()
        {
            StackPanel all = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
            foreach (Rocka.Resumo r in _waiting)
            {
                SuiteApp app = SuiteApp.Of(r.App);
                Grid row = new Grid { Padding = new Thickness(14, 10, 14, 10), Background = new SolidColorBrush(Windows.UI.Colors.Transparent) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                Grid sign = new Grid { Width = 48, Height = 48, VerticalAlignment = VerticalAlignment.Top, Background = app != null ? SuiteApp.Plate : (Brush)Application.Current.Resources["Brand"] };
                if (app != null) sign.Children.Add(new Image { Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(app.Picture), Width = 30, Height = 30 });
                row.Children.Add(sign);
                StackPanel words = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(words, 1);
                string name = Brain.NetName(r.App);
                words.Children.Add(new TextBlock { Text = L.F("{0}: {1} por ler", "{0}: {1} unread", name, r.Count), Style = (Style)Application.Current.Resources["RkName"] });
                foreach (string line in r.Lines.Where(l => !string.IsNullOrWhiteSpace(l)).Take(5))
                    words.Children.Add(new TextBlock { Text = line.Replace('\n', ' '), Style = (Style)Application.Current.Resources["RkBody"], TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) });
                row.Children.Add(words);
                Button touch = Rocka.Ui.HubTiles.Touchable(row, name + ", " + r.Count);
                touch.HorizontalAlignment = HorizontalAlignment.Stretch;
                touch.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                touch.Click += async (s, e) => { if (app != null) await app.GoNewsAsync(); };
                all.Children.Add(touch);
            }
            if (_waiting.Count == 0) all.Children.Add(new TextBlock { Text = L.T("Não tens nada por ler. Está tudo em dia.", "Nothing unread. You're all caught up."), Style = (Style)Application.Current.Resources["RkBody"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 8, 14, 0) });
            OpenCustom(L.T("por ler", "unread"), new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }

        private async void OpenPerson(Human p)
        {
            UIElement page = await PersonPage.BuildAsync(p, CloseDetail);   // a correction changes the joins: asked again, the person comes right
            OpenCustom(p.Name, page);
        }

        /// <summary>Where the tiles, the toasts and the asks lead: a panel, a news section, or a page over the hub.</summary>
        private async void Select(string header)
        {
            if (DetailTitles.ContainsKey(header)) { OpenDetail(header); return; }
            if (header == "por ler") { OpenWaiting(); return; }
            CloseDetail();   // a toast may come with a page open over the hub
            if (header == "notícias" || header == "desporto" || Topics.Find(header) != null)
            {
                _hub.Show(Read);
                await ShowSectionAsync(header);
                return;
            }
            _hub.Show(Math.Max(0, Array.IndexOf(HubOrder, header)));
        }
    }
}

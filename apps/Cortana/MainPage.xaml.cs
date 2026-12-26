using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Calls;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Cortana
{
    public sealed partial class MainPage : Page
    {
        private WeatherNow _weather;
        private List<Headline> _news = new List<Headline>(), _sport = new List<Headline>();
        private List<Appt> _agenda = new List<Appt>();
        private List<GameRow> _games = new List<GameRow>();
        private bool _loading, _loadingSettings;
        private string _cheer;   // the line for the club, kept so the greeting can be redone alone
        private readonly Windows.UI.Xaml.DispatcherTimer _liveTimer = new Windows.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };

        public MainPage()
        {
            this.InitializeComponent();
            this.NavigationCacheMode = NavigationCacheMode.Required;
            Greeting.Text = Hello();
            ApplyLanguage();
            ArrangeHub();   // four panels: hoje · social · ler · tempo
            Loaded += (s, e) => Breathe();
            Loaded += (s, e) => { if (!_timedFirst) { _timedFirst = true; Data.Note("arranque: primeiro ecrã em " + App.Clock.ElapsedMilliseconds + " ms"); } };
            // back to the app after hours (it stays in memory): the greeting follows the clock, not the moment the page was made
            Window.Current.VisibilityChanged += (s, e) =>
            {
                if (!e.Visible) { _hiddenAt = DateTime.UtcNow; return; }
                Greeting.Text = Hello() + (_cheer == null ? string.Empty : "\n" + _cheer);
                Task unread = ShowUnreadAsync();   // what came while the person was in the Zap or the X
                if (_hub.Panel != Social) _loadedCats.Remove("social");   // and the panel reads it anew when it is reached
                if (_section == "guardados") { Task later = LoadLaterAsync(); }   // a page shared from another app meanwhile
                // away for more than ten minutes: the news, weather and agenda are asked for again (what is still fresh is kept)
                if (_hiddenAt != DateTime.MinValue && (DateTime.UtcNow - _hiddenAt).TotalMinutes > 10 && Frame != null && Frame.Content == this)
                {
                    _hiddenAt = DateTime.MinValue;
                    Task back = RefreshAsync(false);
                    if (_hub.Panel == Social) { Task social = LoadSocialAsync(); }
                }
            };
            // while the app is open the scores are renewed every minute, and only when something is on or about to be
            _liveTimer.Tick += async (s, e) => { if (_games.Any(g => !g.IsHeader && g.State != "post")) await LoadGamesAsync(); };
            _liveTimer.Start();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            ApplyLanguage();   // the page is kept: a language changed in the profile shows on the way back
            RebuildTopics();   // and so are the chips: a changed country or language redraws them
            DrawDay();
            Greeting.Text = Hello();
            Windows.ApplicationModel.DataTransfer.DataTransferManager.GetForCurrentView().DataRequested += OnShareRequested;
            _loadingSettings = true;
            AlertWeather.IsOn = Data.Flag("alertWeather", true);
            AlertNews.IsOn = Data.Flag("alertNews", true);
            AlertSport.IsOn = Data.Flag("alertSport", true);
            UseGps.IsOn = Data.Flag("useGps", true);
            CityBox.Text = Data.Text("place", string.Empty);
            _loadingSettings = false;
            // the last answer first, so there is something to read while the new one comes
            // (back from a story the list is left as it was, at the place it was)
            if (e.NavigationMode != NavigationMode.Back || _news.Count == 0) ShowNews(Data.Unpack(Data.Kept("news")), Data.Unpack(Data.Kept("sport")));
            else if (_section == "guardados") await LoadLaterAsync();
            if (_weather == null) { WeatherNow kept = Data.UnpackWeather(Data.Kept("weather")); if (kept != null) { _weather = kept; ShowWeather(); } }   // _weatherAt stays old: it is asked for again
            GoToPending();
            await RefreshAsync();
        }

        // "Bom dia" with the name and a line of her own under it
        private static string Hello() { return Persona.Greeting() + "\n" + Persona.Opening(); }

        public async void GoToPending()
        {
            if (App.Listen) { App.Listen = false; App.PendingTab = null; CloseSheet(); await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => Mic_Click(this, null)); return; }
            string asked = App.PendingAsk; App.PendingAsk = null;
            if (!string.IsNullOrEmpty(asked))
            {
                App.PendingTab = null;
                try
                {
                    await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => { });   // on a cold start the window is not active yet, and could not open another app
                    CloseSheet();
                    if (App.AskNow) await AnswerAsync(asked); else AskBox.Text = asked;
                }
                catch (Exception ex) { Rocka.Falhas.Report(ex); }
                return;
            }
            string tab = App.PendingTab;
            App.PendingTab = null;
            if (tab == null) return;
            CloseSheet();
            Select(tab == "weather" ? "tempo" : tab == "games" ? "jogos" : tab == "news" ? "notícias" : tab == "sport" ? "desporto" : tab == "agenda" ? "agenda" : "hoje");
        }

        // ---- loading ----

        private DateTime _weatherAt = DateTime.MinValue;
        private string _weatherFor;   // the place asked for: another city in the settings is asked at once
        private bool _timedFirst, _timedFresh;
        private DateTime _hiddenAt = DateTime.MinValue;

        // force: the person asked for what is new (a tap, a changed city); otherwise what came a short while ago is not asked for again
        private async Task RefreshAsync(bool force = false)
        {
            if (_loading) return;
            _loading = true;
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;
            // whatever fails on the way, the bar goes away and the next refresh is not blocked
            try
            {
                await RefreshPartsAsync(force);
                if (!_timedFresh) { _timedFresh = true; Data.Note("arranque: dados frescos em " + App.Clock.ElapsedMilliseconds + " ms"); }
            }
            catch (Exception ex) { Data.Note("atualizar falhou: " + ex.GetType().Name); }
            finally
            {
                Progress.IsIndeterminate = false;
                Progress.Visibility = Visibility.Collapsed;
                _loading = false;
            }
        }

        private async Task RefreshPartsAsync(bool force)
        {
            Greeting.Text = Hello();
            Task unread = ShowUnreadAsync();
            string where = Data.Text("place", string.Empty) + "|" + Data.Flag("useGps", true);
            bool weatherYoung = !force && where == _weatherFor && _weather != null && (DateTime.UtcNow - _weatherAt).TotalMinutes < 10;
            _weatherFor = where;
            bool newsYoung = !force && _news.Count > 0 && Data.KeptAgeSeconds("news") < 300 && Data.KeptAgeSeconds("sport") < 300;
            // each part is shown as soon as it arrives, not after the slowest one
            Task weatherUi = weatherYoung ? Task.FromResult(0) : ShowWeatherWhenReady(Guard(Data.WeatherAsync()));
            Task newsUi = newsYoung ? Task.FromResult(0) : ShowNewsWhenReady(Guard(Data.FeedsAsync(Data.NewsFeeds, Data.MaxHeadlines)), Guard(Data.FeedsAsync(Data.SportFeeds, Data.MaxHeadlines)));
            Task agendaUi = ShowAgendaWhenReady(Guard(Data.AgendaAsync(14)));
            Task games = LoadGamesAsync();
            // the lock screen gets the weather as soon as it is here, not after the slow feeds and games
            await Task.WhenAll(weatherUi, agendaUi);
            try { await Live.ShareAsync(_weather, _sport, _agenda); } catch (Exception) { }
            await Task.WhenAll(newsUi, games);
            try { Live.Tile(_weather, _news, _sport, _agenda, Games.Highlights(_games, 2).Select(Games.Line).ToList(), await Live.WaitingAsync()); } catch (Exception) { }
            // a second time only because the sport arrived after the first (the weather went to the lock screen as soon as it came)
            try { await Live.ShareAsync(_weather, _sport, _agenda); } catch (Exception) { }
        }

        private async Task ShowWeatherWhenReady(Task<WeatherNow> task)
        {
            WeatherNow weather = await task;
            Data.Note("tela: tempo " + (weather != null));
            if (weather != null) { _weather = weather; _weatherAt = DateTime.UtcNow; ShowWeather(); Data.Keep("weather", Data.PackWeather(weather)); }
            else if (Data.NoPlace && _weather == null)
            {
                string ask = L.T("Sem localização. Escreve a tua cidade nas definições.", "No location. Type your city in settings.");
                WPlace.Text = string.Empty;
                WText.Text = ask;
                _noPlace = ask;
                DrawDay();
            }
        }

        private async Task ShowNewsWhenReady(Task<List<Headline>> n, Task<List<Headline>> s)
        {
            List<Headline> news = await n, sport = await s;
            Data.Note("tela: noticias " + (news == null ? -1 : news.Count) + ", desporto " + (sport == null ? -1 : sport.Count));
            if (news != null && news.Count > 0) Data.Keep("news", Data.Pack(news));
            if (sport != null && sport.Count > 0) Data.Keep("sport", Data.Pack(sport));
            ShowNews(news != null && news.Count > 0 ? news : _news, sport != null && sport.Count > 0 ? sport : _sport);
            if (news == null || news.Count == 0) NewsStatus.Text = _news.Count == 0 ? L.T("Sem ligação às notícias. Puxa para atualizar mais tarde.", "No connection to the news. Try again later.") : string.Empty;
        }

        private async Task ShowAgendaWhenReady(Task<List<Appt>> a)
        {
            _agenda = await a ?? new List<Appt>();
            Data.Note("tela: agenda " + _agenda.Count);
            ShowAgenda();
        }

        private async Task LoadGamesAsync()
        {
            try
            {
                List<GameRow> list = await Games.TodayAsync();
                _games = list;
                GamesList.ItemsSource = list;
                GamesStatus.Text = list.Count == 0 ? L.T("Hoje não há jogos nas principais ligas.", "No games in the main leagues today.") : string.Empty;
                List<GameRow> top = Games.Highlights(list, 3);
                HomeGames.ItemsSource = top;
                GamesCard.Visibility = top.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { Data.Note("jogos: " + ex.GetType().Name + " " + ex.Message); }
        }

        private async void Game_Click(object sender, ItemClickEventArgs e)
        {
            GameRow g = e.ClickedItem as GameRow;
            Uri uri;
            if (g != null && !g.IsHeader && Uri.TryCreate(g.Link, UriKind.Absolute, out uri)) await Web.OpenAsync(uri);
        }

        private void GamesCard_Tapped(object sender, TappedRoutedEventArgs e) { Select("jogos"); }

        private static async Task<T> Guard<T>(Task<T> task) where T : class
        {
            try { return await task; }
            catch (Exception ex) { Data.Note("falhou: " + ex.GetType().Name + " " + ex.Message); return null; }   // a card left empty says why in the log
        }

        private void ShowWeather()
        {
            WeatherNow w = _weather;
            WRemark.Text = Persona.WeatherWord(w);   // a word of her own under the numbers
            WPlace.Text = w.Place;
            WTemp.Text = w.Temp + "°";
            WText.Text = w.Text + " · " + w.Min + "°/" + w.Max + "°";
            WDetail.Text = L.T("sensação de ", "feels like ") + w.Feels + L.T("° · vento ", "° · wind ") + Math.Round(w.Wind) + (Profile.Imperial ? " mph · " : " km/h · ") + L.T("chuva ", "rain ") + w.RainNext12 + "%";
            WDays.ItemsSource = w.Days;
            DrawDay();
        }

        private void ShowNews(List<Headline> news, List<Headline> sport)
        {
            _news = news ?? new List<Headline>();
            _sport = Persona.PortoFirst(sport);   // our club first
            NewsList.ItemsSource = NewsRow.Of(_news);
            SportList.ItemsSource = NewsRow.Of(_sport);
            string cheer = Persona.PortoLine(_sport);
            _cheer = cheer;
            Greeting.Text = Hello() + (cheer == null ? string.Empty : "\n" + cheer);   // a word for the club when there is news of it
            if (_news.Count > 0) NewsStatus.Text = string.Empty;
            SportStatus.Text = _sport.Count == 0 ? L.T("Sem desporto de momento.", "No sport news right now.") : string.Empty;
        }

        private void ShowAgenda()
        {
            AgendaList.ItemsSource = _agenda;
            AgendaStatus.Text = _agenda.Count == 0 ? L.T("Nada marcado nos próximos 14 dias. A agenda mostra os calendários que tens no telemóvel (Definições, Contas) e os lembretes das Notas.", "Nothing in the next 14 days. The agenda shows the calendars on the phone (Settings, Accounts) and the reminders of Notes.") : string.Empty;
            DrawDay();
        }

        // ---- taps ----

        private Headline _sharing;

        private void OnShareRequested(Windows.ApplicationModel.DataTransfer.DataTransferManager sender, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs args)
        {
            Uri link;
            if (_sharing == null || !Uri.TryCreate(_sharing.Link ?? string.Empty, UriKind.Absolute, out link)) { args.Request.FailWithDisplayText(L.T("Nada para partilhar.", "Nothing to share.")); return; }
            args.Request.Data.Properties.Title = _sharing.Title;
            args.Request.Data.SetWebLink(link);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            Windows.ApplicationModel.DataTransfer.DataTransferManager.GetForCurrentView().DataRequested -= OnShareRequested;
        }

        // ---- the other kinds of news: each loads when it is first looked at, and keeps its last answer ----

        private readonly HashSet<string> _loadedCats = new HashSet<string>();

        // ---- social: the posts every app leaves in the shared folder, newest first ----

        private async System.Threading.Tasks.Task LoadSocialAsync()
        {
            List<SocialItem> items = await SocialItem.LoadAsync();
            SocialList.ItemsSource = items;
            SocialEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- what is waiting in the other apps (a tile of "hoje") ----

        private async System.Threading.Tasks.Task ShowUnreadAsync()
        {
            List<Rocka.Resumo> all;
            try { all = await Rocka.Resumo.ReadAllAsync(); } catch (Exception) { return; }
#if DEBUG
            all = Fakes.Summaries();
#endif
            var waiting = all.Where(r => r.App != "cortana" && r.Count > 0).OrderByDescending(r => r.Count).ToList();
            Rocka.Resumo som = all.FirstOrDefault(r => r.App == "som");
            // what the Stream is playing, from the summary it leaves (fresh for 3 hours; it clears it when it stops)
            _playing = som != null && som.Lines.Count > 0 && som.Lines[0].Length > 0 && (DateTimeOffset.UtcNow - som.Updated).TotalHours < 3 ? som : null;
            _waiting = waiting;
            try { _ended = (await Rocka.Passos.ReadAsync(true)).Where(p => p.Expired).ToList(); } catch (Exception) { _ended = new List<Rocka.Passo>(); }
#if DEBUG
            _ended = Fakes.Ended();
#endif
            DrawDay();
            DrawSuite();
        }

        // another app of the set, opened where the ask points; a word when it is not installed
        private async Task OpenAppAsync(string uri, string say, string app)
        {
            Sheet.Visibility = Visibility.Visible;
            bool ok = false;
            try { ok = await Windows.System.Launcher.LaunchUriAsync(new Uri(uri)); } catch (Exception) { }
            AnswerText.Text = ok ? say : L.T("Não consegui abrir a app ", "I couldn't open the app ") + app + L.T(". Está instalada?", ". Is it installed?");
        }

        private async void Link_ItemClick(object sender, ItemClickEventArgs e)
        {
            LinkItem item = e.ClickedItem as LinkItem;
            if (item == null) return;
            if (item.App != null) await item.App.GoAsync();
            else if (!string.IsNullOrEmpty(item.Open)) await Rocka.Links.OpenAsync(item.Open);
        }

        // ---- ler mais tarde ----

        private string _laterShown;

        private async System.Threading.Tasks.Task LoadLaterAsync()
        {
            List<Headline> items;
            try { items = await ReadLater.AllAsync(); }
            catch (Exception ex) { Say(Rocka.Falhas.Say(ex)); return; }
            string links = string.Join("\n", items.Select(h => h.Link));
            if (links != _laterShown) { _laterShown = links; LaterList.ItemsSource = NewsRow.Of(items); }   // unchanged: the place in the list stays
            LaterEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ReadStory(Headline h)
        {
            if (h != null && !string.IsNullOrEmpty(h.Link)) Frame.Navigate(typeof(ReadPage), Data.Pack(new List<Headline> { h }));
        }

        // a long touch on a story: keep it (or let it go), share it, or open it outside
        private async void StoryMenu(FrameworkElement element, Headline h)
        {
            bool kept = false;
            try { kept = await ReadLater.ContainsAsync(h.Link); } catch (Exception) { }
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem keep = new MenuFlyoutItem { Text = kept ? L.T("tirar dos guardados", "remove from saved") : L.T("guardar", "save") };
            keep.Click += async (s, a) => { try { await ReadLater.ToggleAsync(h); if (_section == "guardados") await LoadLaterAsync(); } catch (Exception ex) { Say(Rocka.Falhas.Say(ex)); } };
            MenuFlyoutItem share = new MenuFlyoutItem { Text = L.T("partilhar", "share") };
            share.Click += (s, a) => { _sharing = h; Windows.ApplicationModel.DataTransfer.DataTransferManager.ShowShareUI(); };
            MenuFlyoutItem browser = new MenuFlyoutItem { Text = L.T("abrir no navegador", "open in the browser") };
            browser.Click += async (s, a) => { Uri u; if (Uri.TryCreate(h.Link, UriKind.Absolute, out u)) await Web.OpenAsync(u); };
            menu.Items.Add(keep);
            menu.Items.Add(share);
            menu.Items.Add(browser);
            try { menu.ShowAt(element); } catch (Exception) { }   // scrolled away meanwhile
        }

        // ↻ in the bottom bar: what is new for the tab in sight (the social posts, a news section, or the day)
        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            _hub.ShowTitle(true);
            if (_hub.Panel == Social) { await LoadSocialAsync(); return; }
            if (_hub.Panel == Read && _section == "guardados") { await LoadLaterAsync(); return; }
            if (_hub.Panel == Read && _section != "notícias" && _section != "desporto") { await LoadSectionAsync(_section); return; }
            await RefreshAsync(true);
        }

        // a long touch on a post: open it, and for a WhatsApp message, answer it from here (the Zap opens the conversation with the
        // words already in the box; it sends only on the touch there)
        private void Social_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) SocialMenu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Social_RightTapped(object sender, RightTappedRoutedEventArgs e) { SocialMenu(sender as FrameworkElement); }

        private void SocialMenu(FrameworkElement element)
        {
            SocialItem item = element?.DataContext as SocialItem;
            if (item == null) return;
            MenuFlyout menu = new MenuFlyout();
            string link = item.Post.Link ?? string.Empty;
            const string ZapChat = "rocka-zap:?chat=";
            if (item.Post.App == "zap" && link.StartsWith(ZapChat, StringComparison.Ordinal))
            {
                string chat = Uri.UnescapeDataString(link.Substring(ZapChat.Length));
                MenuFlyoutItem reply = new MenuFlyoutItem { Text = "responder" };
                reply.Click += async (s, a) => await QuickReplyAsync(chat, item.Post.Handle == "conversa" || item.Post.Handle == "grupo" ? item.Who : item.Post.Handle);
                menu.Items.Add(reply);
            }
            MenuFlyoutItem open = new MenuFlyoutItem { Text = L.T("abrir", "open") };
            open.Click += async (s, a) => await item.OpenAsync();
            menu.Items.Add(open);
            menu.ShowAt(element);
        }

        // ---- answering from the card: the Zap or the X does it in the background (app services rocka.zap and rocka.x) ----

        // "responder" opens (or closes) the box inside the card itself: the card grows and the ones below move down
        private void SocialReply_Click(object sender, RoutedEventArgs e)
        {
            StackPanel outer = ((sender as FrameworkElement)?.Parent as FrameworkElement)?.Parent as StackPanel;
            if (outer == null || outer.Children.Count < 3) return;
            Grid boxRow = (Grid)outer.Children[1];
            bool open = boxRow.Visibility != Visibility.Visible;
            boxRow.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            outer.Children[2].Visibility = Visibility.Collapsed;
            TextBox box = (TextBox)boxRow.Children[0];
            SocialItem item = outer.DataContext as SocialItem;
            if (item != null) box.PlaceholderText = L.T("responder a ", "reply to ") + item.ReplyTo;
            if (open) box.Focus(FocusState.Programmatic);
        }

        private async void SocialSend_Click(object sender, RoutedEventArgs e)
        {
            Button send = sender as Button;
            Grid boxRow = send?.Parent as Grid;
            StackPanel outer = boxRow?.Parent as StackPanel;
            SocialItem item = outer?.DataContext as SocialItem;
            if (item == null) return;
            TextBox box = (TextBox)boxRow.Children[0];
            TextBlock status = (TextBlock)outer.Children[2];
            string text = box.Text.Trim();
            if (text.Length == 0) return;
            if (item.ZapChat == null && text.Length > 280)
            {
                status.Text = L.T("tem mais de 280 caracteres: encurta-a", "over 280 characters: make it shorter"); status.Visibility = Visibility.Visible;
                return;
            }
            send.IsEnabled = false;
            status.Text = L.T("a enviar…", "sending…"); status.Visibility = Visibility.Visible;
            var ask = new Windows.Foundation.Collections.ValueSet { ["do"] = "reply", ["text"] = text };
            string error;
            if (item.ZapChat != null) { ask["chat"] = item.ZapChat; error = await AskAppAsync("rocka.zap", "Rocka.Zap5_dq4cmwdyh1fdt", ask); }
            else { ask["id"] = item.TweetId; error = await AskAppAsync("rocka.x", "Rocka.Xis_dq4cmwdyh1fdt", ask); }
            send.IsEnabled = true;
            if (error == null)
            {
                box.Text = string.Empty; boxRow.Visibility = Visibility.Collapsed;
                status.Text = "✓ " + L.T("resposta enviada a ", "reply sent to ") + item.ReplyTo;
                return;
            }
            // the app did not answer: the conversation opens with the words already written (sent only by the touch there)
            if (item.ZapChat != null && error.StartsWith("guardada", StringComparison.Ordinal))
            {
                // the Zap kept it and will send it with the same id: opening with the text again would send it twice
                box.Text = string.Empty; boxRow.Visibility = Visibility.Collapsed; status.Text = L.T("por confirmar: está na conversa do Zap", "not confirmed: it is in the Zap conversation");
                await Launcher.LaunchUriAsync(new Uri("rocka-zap:?chat=" + Uri.EscapeDataString(item.ZapChat)));
                return;
            }
            if (item.ZapChat != null && error == Unknown)
            {
                // it was asked and no answer came: it may have gone. The words stay here and the conversation opens without them, to see
                status.Text = L.T("não sei se foi: vê na conversa antes de repetir", "not sure it went: look in the chat before sending again");
                await Launcher.LaunchUriAsync(new Uri("rocka-zap:?chat=" + Uri.EscapeDataString(item.ZapChat)));
                return;
            }
            if (item.ZapChat != null) { status.Visibility = Visibility.Collapsed; await Launcher.LaunchUriAsync(new Uri("rocka-zap:?escrever&chat=" + Uri.EscapeDataString(item.ZapChat) + "&texto=" + Uri.EscapeDataString(text))); }
            else status.Text = error == Unknown ? L.T("não sei se foi: vê no X antes de repetir", "not sure it went: look on X before sending again") : L.T("não foi enviada: ", "not sent: ") + error;
        }

        private async void SocialLike_Click(object sender, RoutedEventArgs e)
        {
            SocialItem item = (sender as FrameworkElement)?.DataContext as SocialItem;
            if (item == null || item.TweetId == null) return;
            string error = await AskAppAsync("rocka.x", "Rocka.Xis_dq4cmwdyh1fdt", new Windows.Foundation.Collections.ValueSet { ["do"] = "like", ["id"] = item.TweetId });
            Say(error == null ? L.T("Gosto dado.", "Liked.") : L.T("Não deu: ", "Couldn't: ") + (error == Unknown ? L.T("a app não respondeu", "the app did not answer") : error));
        }

        // the app was asked and the line fell before it answered: neither done nor refused
        private const string Unknown = "?";

        /// <summary>Asks one of our apps to do something in the background; null when it is done, or why not.</summary>
        private static async Task<string> AskAppAsync(string service, string family, Windows.Foundation.Collections.ValueSet message)
        {
            bool asked = false;
            try
            {
                using (var c = new Windows.ApplicationModel.AppService.AppServiceConnection { AppServiceName = service, PackageFamilyName = family })
                {
                    var status = await c.OpenAsync();
                    if (status != Windows.ApplicationModel.AppService.AppServiceConnectionStatus.Success) return L.T("a app não está instalada ou não respondeu", "the app is not installed or did not answer");
                    asked = true;
                    var response = await c.SendMessageAsync(message);
                    if (response.Status != Windows.ApplicationModel.AppService.AppServiceResponseStatus.Success) return Unknown;
                    if (response.Message.ContainsKey("ok")) return null;
                    return response.Message.ContainsKey("error") ? response.Message["error"] as string : Unknown;
                }
            }
            catch (Exception ex) { return asked ? Unknown : Rocka.Falhas.Say(ex); }
        }

        private void Say(string text)
        {
            EndSearch();
            Sheet.Visibility = Visibility.Visible;
            SaidText.Text = string.Empty;
            AnswerText.Text = text;
            PeopleList.ItemsSource = null;
        }

        private static async System.Threading.Tasks.Task QuickReplyAsync(string chat, string to)
        {
            TextBox box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, PlaceholderText = "a tua resposta", InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Chat) } } };
            ContentDialog d = new ContentDialog { Title = "Responder a " + to, Content = box, PrimaryButtonText = "continuar no Zap", SecondaryButtonText = "cancelar" };
            if (await d.ShowAsync() != ContentDialogResult.Primary || box.Text.Trim().Length == 0) return;
            string text = box.Text.Trim();
            if (text.Length > 2000) text = text.Substring(0, 2000);
            await Launcher.LaunchUriAsync(new Uri("rocka-zap:?escrever&chat=" + Uri.EscapeDataString(chat) + "&texto=" + Uri.EscapeDataString(text)));
        }

        private async void Social_ItemClick(object sender, ItemClickEventArgs e)
        {
            SocialItem item = e.ClickedItem as SocialItem;
            if (item != null) await item.OpenAsync();
        }

        // what a tab, a news section or a detail needs, the first time it is shown
        private async Task LoadSectionAsync(string header)
        {
            switch (header)
            {
                case "social": await LoadSocialAsync(); break;
                case "guardados": await LoadLaterAsync(); break;
                case "ligações": LinksList.ItemsSource = await LinkItem.LoadAsync(); break;
                case "desporto": break;
                default:
                    Topic t = Topics.Find(header);
                    TopicPage page;
                    if (t != null && _topicPages.TryGetValue(t.Key, out page)) await LoadCategoryAsync("t_" + t.Key, t.AllFeeds(), page.List, page.Status);
                    break;
            }
        }

        private async Task LoadCategoryAsync(string key, string[][] feeds, ListView list, TextBlock status)
        {
            List<Headline> kept = Data.Unpack(Data.Kept(key));
            if (kept.Count > 0) list.ItemsSource = NewsRow.Of(kept); else status.Text = L.T("a carregar...", "loading...");
            List<Headline> fresh = await Guard(Data.FeedsAsync(feeds, 40));
            if (fresh != null && fresh.Count > 0)
            {
                Data.Keep(key, Data.Pack(fresh));
                list.ItemsSource = NewsRow.Of(fresh);
                status.Text = string.Empty;
            }
            else if (kept.Count == 0) { status.Text = L.T("Sem ligação a esta secção. Tenta mais tarde.", "Couldn't load this section. Try later."); _loadedCats.Remove(key.StartsWith("t_") ? key.Substring(2) : key); }
        }

        // ---- settings ----

        private void Toggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loadingSettings) return;
            Data.SetFlag("alertWeather", AlertWeather.IsOn);
            Data.SetFlag("alertNews", AlertNews.IsOn);
            Data.SetFlag("alertSport", AlertSport.IsOn);
            Data.SetFlag("useGps", UseGps.IsOn);
        }

        private async void City_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || CityBox.Text.Trim().Length == 0) return;
            e.Handled = true;
            CityBox.IsEnabled = false; CityBox.IsEnabled = true;   // puts the keyboard away
            CityStatus.Text = L.T("a procurar...", "searching...");
            try
            {
                string place = await Data.FindCityAsync(CityBox.Text.Trim());
                CityStatus.Text = place == null ? L.T("Cidade não encontrada.", "City not found.") : place + L.T(" guardada.", " saved.");
                if (place != null) { UseGps.IsOn = false; await RefreshAsync(true); }
            }
            catch (Exception) { CityStatus.Text = L.T("Sem ligação.", "No connection."); }
        }

        // ---- asking ----

        private async void Ask_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            AskBox.IsEnabled = false; AskBox.IsEnabled = true;   // puts the keyboard away, the answer has the screen
            await AnswerAsync(AskBox.Text);
        }

        private void Profile_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SetupPage)); }

        // the page's fixed words in the profile's language; each tab keeps its Portuguese name in Tag, which is what the code looks for
        private static readonly Dictionary<string, string> TabNames = new Dictionary<string, string>
        {
            { "hoje", "today" }, { "tempo", "weather" }, { "jogos", "games" }, { "notícias", "news" }, { "mundo", "world" }, { "desporto", "sport" },
            { "economia", "business" }, { "tecnologia", "tech" }, { "futebol", "football" }, { "ações", "markets" }, { "política", "politics" },
            { "irão", "iran" }, { "IA", "AI" }, { "startups", "startups" }, { "cultura", "culture" }, { "agenda", "agenda" }, { "avisos", "alerts" },
            { "social", "social" }, { "ler", "read" }, { "eu", "me" }, { "ligações", "links" }, { "as tuas apps", "your apps" }, { "como está cada app", "how each app is doing" }, { "jogos de hoje", "today's games" }, { "guardados", "saved" },
            { "definições", "settings" }
        };

        /// <summary>A tab or section key (kept in Portuguese, it is stored) as the person sees it, in the app's language.</summary>
        private static string Shown(string key)
        {
            string en;
            return key != null && TabNames.TryGetValue(key, out en) ? L.T(key, en) : key;
        }

        private void ApplyLanguage()
        {
            HomeHead.Text = Shown("hoje");
            SocialHead.Text = Shown("social");
            ReadHead.Text = Shown("ler");
            WeatherHead.Text = Shown("tempo");
            LinksLink.Content = Shown("como está cada app");
            SuiteLabel.Text = Shown("as tuas apps");
            MeLink.Content = Shown("eu");
            SettingsLink.Content = Shown("definições");
            GamesLabel.Text = L.T("futebol hoje", "football today");
            AskBox.PlaceholderText = L.T("Pergunta-me qualquer coisa", "Ask me anything");
            ProfileButton.Content = L.T("mudar o perfil (nome, país, clube, fontes)", "change profile (name, country, club, sources)");
            AlertWeather.Header = L.T("tempo", "weather");
            AlertWeather.OnContent = L.T("às 8h, 14h e 19h, e alertas de mau tempo do IPMA", "at 8am, 2pm and 7pm");
            AlertNews.Header = L.T("notícias", "news");
            AlertNews.OnContent = L.T("uma notícia de cada vez, no máximo uma por hora", "one story at a time, at most one an hour");
            AlertSport.Header = L.T("desporto", "sport");
            AlertSport.OnContent = L.T("no máximo um aviso de duas em duas horas", "at most one alert every two hours");
            foreach (ToggleSwitch s in new[] { AlertWeather, AlertNews, AlertSport }) s.OffContent = L.T("desligado", "off");
            PinLabel.Text = L.T("no ecrã inicial do Windows", "on Windows' start screen"); PinTalk.Content = L.T("fixar: falar com a Aura", "pin: talk to Aura"); PinDay.Content = L.T("fixar: o meu dia", "pin: my day"); PinRead.Content = L.T("fixar: o que tenho por ler", "pin: what is unread");
            UseGps.Header = L.T("o tempo usa", "weather uses");
            UseGps.OnContent = L.T("a minha localização", "my location");
            UseGps.OffContent = L.T("a cidade escolhida", "the chosen city");
            CityBox.PlaceholderText = L.T("cidade (para quando a localização está desligada)", "city (when location is off)");
        }

        // the ring breathes, slowly, as Cortana's did while waiting
        private void Breathe()
        {
            Windows.UI.Xaml.Media.Animation.Storyboard story = new Windows.UI.Xaml.Media.Animation.Storyboard { RepeatBehavior = Windows.UI.Xaml.Media.Animation.RepeatBehavior.Forever, AutoReverse = true };
            foreach (string axis in new[] { "ScaleX", "ScaleY" })
            {
                Windows.UI.Xaml.Media.Animation.DoubleAnimation a = new Windows.UI.Xaml.Media.Animation.DoubleAnimation { From = 0.94, To = 1.04, Duration = TimeSpan.FromMilliseconds(1600), EasingFunction = new Windows.UI.Xaml.Media.Animation.SineEase { EasingMode = Windows.UI.Xaml.Media.Animation.EasingMode.EaseInOut } };
                Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(a, RingPulse);
                Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(a, axis);
                story.Children.Add(a);
            }
            story.Begin();
        }

        private async void Pin_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Button b = (Button)sender; bool done = b == PinTalk ? await Live.PinAsync("ouvir", L.T("falar", "talk"), "ouvir", "Square150x150Logo.png")
                    : b == PinDay ? await Live.PinAsync("dia", L.T("o meu dia", "my day"), "ask:" + L.T("como é o meu dia", "how is my day"), "Suite/Agenda.png")
                    : await Live.PinAsync("porler", L.T("por ler", "unread"), "ask:" + L.T("o que tenho por ler", "what is unread"), "Suite/Zap5.png");
                CityStatus.Text = done ? L.T("Está no ecrã inicial.", "It is on the start screen.") : L.T("Não foi fixado.", "Not pinned.");
            }
            catch (Exception ex) { CityStatus.Text = Rocka.Falhas.Say(ex); }
        }

        // touching Cortana listens, as the circle always did
        private void Ring_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e) { Mic_Click(sender, null); }

        // one button for both: with words in the box it sends them, empty it listens
        private void Ask_Changed(object sender, TextChangedEventArgs e)
        {
            bool words = AskBox.Text.Trim().Length > 0;
            MicButton.Content = words ? "\uE724" : "\uE720";
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(MicButton, words ? L.T("enviar", "send") : L.T("microfone", "microphone"));
        }

        private async void AskOrListen_Click(object sender, RoutedEventArgs e)
        {
            if (AskBox.Text.Trim().Length > 0) await AnswerAsync(AskBox.Text); else Mic_Click(sender, e);
        }

        private async void Mic_Click(object sender, RoutedEventArgs e)
        {
            EndSearch();
            SaidText.Text = L.T("a ouvir...", "listening...");
            AnswerText.Text = string.Empty;
            PeopleList.ItemsSource = null;
            Sheet.Visibility = Visibility.Visible;
            try
            {
                string said = await Voice.ListenAsync(s => SaidText.Text = s);
                if (said == null) { SaidText.Text = L.T("Não percebi.", "I didn't catch that."); AnswerText.Text = L.T("Tenta outra vez, mais perto do telemóvel.", "Try again, closer to the phone."); return; }
                await AnswerAsync(said);
            }
            catch (Exception ex)
            {
                SaidText.Text = L.T("A voz não está disponível.", "Voice isn't available.");
                AnswerText.Text = Rocka.Falhas.Say(ex);
            }
        }

        private async Task AnswerAsync(string said)
        {
            AskBox.Text = string.Empty;
            EndSearch();
            Ask ask = Voice.Understand(said);
            SaidText.Text = string.IsNullOrWhiteSpace(said) ? string.Empty : "“" + said.Trim() + "”";
            AnswerText.Text = string.Empty;
            PeopleList.ItemsSource = null;
            switch (ask.Intent)
            {
                case Intent.Weather:
                    Sheet.Visibility = Visibility.Collapsed;
                    Select("tempo");
                    if (_weather != null) await Voice.SpeakAsync(Player, L.T("Estão ", "It's ") + _weather.Temp + L.T(" graus, ", " degrees, ") + _weather.Text + ". " + (_weather.RainNext12 >= 40 ? L.T("Há ", "There's a ") + _weather.RainNext12 + L.T(" por cento de chuva nas próximas horas.", " percent chance of rain in the next hours.") : L.T("Sem chuva prevista.", "No rain expected.")));
                    break;
                case Intent.News: Sheet.Visibility = Visibility.Collapsed; Select("notícias"); break;
                case Intent.Sport: Sheet.Visibility = Visibility.Collapsed; Select(_games.Count > 0 ? "jogos" : "desporto"); break;
                case Intent.Agenda: Sheet.Visibility = Visibility.Collapsed; Select("agenda"); break;
                case Intent.Home: Sheet.Visibility = Visibility.Collapsed; Select("hoje"); break;
                case Intent.Day:
                {
                    // the three things a day starts with, in one answer: the weather, the next appointment, and what waits in the apps
                    List<string> parts = new List<string>();
                    if (_weather != null) parts.Add(Persona.WeatherWord(_weather) + " " + Persona.WeatherLine(_weather));
                    List<Appt> booked = _agenda; bool read = true;
                    if (booked == null || booked.Count == 0) try { booked = await Data.AgendaAsync(14); read = Data.AgendaRead || booked.Count > 0; } catch (Exception) { read = false; }   // from her tile the first reading may still be on its way
                    Appt next = read ? Appt.Next(booked) : null; parts.Add(!read ? L.T("Não consegui ler a agenda.", "I could not read the calendar.") : next == null ? L.T("Não tens nada marcado.", "Nothing is booked.") : Persona.Reminder(next)); parts.Add(await Brain.UnreadAsync());
                    string day = string.Join("\n", parts);
                    Sheet.Visibility = Visibility.Visible; AnswerText.Text = day; await Voice.SpeakAsync(Player, day);
                    break;
                }
                case Intent.Unread:
                {
                    // what every app left in the shared folder: how many, where, and the last few by who wrote them
                    string say = await Brain.UnreadAsync();
                    Sheet.Visibility = Visibility.Visible;
                    AnswerText.Text = say;
                    await Voice.SpeakAsync(Player, say);
                    break;
                }
                case Intent.FromPerson:
                {
                    var answer = await Brain.FromPersonAsync(ask.Subject);
                    Sheet.Visibility = Visibility.Visible;
                    AnswerText.Text = answer.Item1;
                    await Voice.SpeakAsync(Player, answer.Item1);
                    if (answer.Item2 != null) { Sheet.Visibility = Visibility.Collapsed; OpenPerson(answer.Item2); }
                    break;
                }
                case Intent.Remind:
                {
                    // saved by the Notas without leaving here; it rings at the time even with the app closed
                    string say = await Lembrar.SaveAsync(ask.Subject);
                    Sheet.Visibility = Visibility.Visible;
                    AnswerText.Text = say;
                    await Voice.SpeakAsync(Player, say);
                    try { _agenda = await Data.AgendaAsync(14) ?? new List<Appt>(); ShowAgenda(); } catch (Exception) { }
                    break;
                }
                case Intent.Reminders:
                {
                    string say = await Lembrar.ListAsync();
                    Sheet.Visibility = Visibility.Visible;
                    AnswerText.Text = say;
                    await Voice.SpeakAsync(Player, say);
                    break;
                }
                case Intent.NewEvent:
                {
                    Rocka.Quando q = Rocka.Quando.Parse(ask.Subject, DateTime.Now);
                    string title = q.Text.Length > 0 ? q.Text : ask.Subject;
                    foreach (string lead in new[] { "marca ", "marcar ", "cria um evento ", "novo evento ", "agendar ", "schedule ", "add an event ", "add event ", "book " })
                        if (title.StartsWith(lead, StringComparison.OrdinalIgnoreCase)) { title = title.Substring(lead.Length); break; }
                    string uri = "rocka-agenda:?novo&titulo=" + Uri.EscapeDataString(title.Trim()) + (q.When.HasValue ? "&quando=" + new DateTimeOffset(q.When.Value).ToUnixTimeSeconds() : string.Empty);
                    await OpenAppAsync(uri, L.T("Abri a Agenda com o evento preenchido: confirma e guarda.", "I opened Agenda with the event filled in: check it and save."), "Agenda");
                    break;
                }
                case Intent.Radio: await OpenAppAsync("rocka-som:?radio=" + Uri.EscapeDataString(ask.Subject), L.T("A abrir o Stream nas rádios.", "Opening Stream on the radios."), "Stream"); break;
                case Intent.Music: await OpenAppAsync("rocka-som:?musica=" + Uri.EscapeDataString(ask.Subject), L.T("A abrir o Stream.", "Opening Stream."), "Stream"); break;
                case Intent.Video: await OpenAppAsync("rocka-tubo:?procurar=" + Uri.EscapeDataString(ask.Subject), L.T("A procurar no Tubo.", "Searching in Tubo."), "Tubo"); break;
                case Intent.Clip: await OpenAppAsync("rocka-clipe:?" + ask.Subject, L.T("A abrir o Clipe.", "Opening Clipe."), "Clipe"); break;
                case Intent.WhereAmI: await OpenAppAsync("geo:0,0", L.T("A abrir os Mapas na tua posição.", "Opening Maps at where you are."), "Mapas"); break;
                case Intent.Navigate: await OpenAppAsync("geo:0,0?q=" + Uri.EscapeDataString(ask.Subject), L.T("A abrir os Mapas: ", "Opening Maps: ") + ask.Subject + ".", "Mapas"); break;
                case Intent.Call:
                case Intent.Message:
                    Sheet.Visibility = Visibility.Visible;
                    _messaging = ask.Intent == Intent.Message;
                    List<Person> people = await Data.PeopleAsync(ask.Subject);
                    if (people.Count == 0) AnswerText.Text = L.T("Não encontrei “", "I couldn't find “") + ask.Subject + L.T("” nos contactos.", "” in your contacts.");
                    else
                    {
                        AnswerText.Text = _messaging ? L.T("A quem enviar mensagem?", "Who do you want to text?") : L.T("A quem ligar?", "Who do you want to call?");
                        PeopleList.ItemsSource = people;
                    }
                    break;
                case Intent.Search when Rocka.Achar.Palavras(ask.Subject).Length > 0: await FindAsync(ask.Subject); break;
                default:
                    Sheet.Visibility = Visibility.Collapsed;
                    await WebAsync(ask.Subject);
                    break;
            }
        }

        private bool _messaging;

        // a reminder in the agenda opens in the Notas; an appointment opens the phone's calendar on its day
        private async void AgendaItem_Click(object sender, ItemClickEventArgs e)
        {
            Appt a = e.ClickedItem as Appt;
            if (a == null) return;
            try
            {
                if (!string.IsNullOrEmpty(a.Open)) await Rocka.Links.OpenAsync(a.Open);
                else await Windows.ApplicationModel.Appointments.AppointmentManager.ShowTimeFrameAsync(new DateTimeOffset(a.Start.Date), TimeSpan.FromDays(1));
            }
            catch (Exception) { }
        }

        // a contact was picked: the call or the message is only started, never made without this tap
        private async void Person_Click(object sender, ItemClickEventArgs e)
        {
            Person p = e.ClickedItem as Person;
            if (p == null || string.IsNullOrEmpty(p.Phone)) { AnswerText.Text = L.T("Este contacto não tem número.", "This contact has no number."); return; }
            Sheet.Visibility = Visibility.Collapsed;
            if (_messaging) await Launcher.LaunchUriAsync(new Uri("sms:" + p.Phone));
            else PhoneCallManager.ShowPhoneCallUI(p.Phone, p.Name);
        }

        private void Sheet_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (e.OriginalSource == Sheet) CloseSheet();
        }

        // development tour: each tab in turn, as screenshots (see Shots)
        public async void Tour()
        {
            await Task.Delay(25000);
            string[] names = { "hoje", "social", "ler", "tempo" };
            for (int i = 0; i < names.Length; i++)
            {
                _hub.Show(i);
                await Task.Delay(4200);
                await Shots.ShotAsync("0" + (i + 1) + "-" + names[i]);
            }
            if (_news.Count > 0)
            {
                Frame.Navigate(typeof(ReadPage), Data.Pack(new List<Headline> { _news.FirstOrDefault(h => !string.IsNullOrEmpty(h.Thumb)) ?? _news[0] }));
                await Task.Delay(9000);
                await Shots.ShotAsync("11-leitura");
                Rocka.Falhas.Leave(this);
                await Task.Delay(1500);
            }
            SaidText.Text = "\u201cligar ao pedro\u201d";
            AnswerText.Text = "Nao encontrei o contacto.";
            Sheet.Visibility = Visibility.Visible;
            await Task.Delay(800);
            await Shots.ShotAsync("07-pergunta");
            await Shots.DoneAsync();
        }

        public bool CloseSheet()
        {
            if (Sheet.Visibility != Visibility.Visible) return false;
            Sheet.Visibility = Visibility.Collapsed;
            EndSearch();
            return true;
        }
    }
}

using System.Linq;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Tubo
{
    // Three lists of videos: what is most watched in Portugal, a search, and the newest of the channels followed here. A touch on a
    // video opens it in our browser, which is where it plays; a long touch follows or unfollows its channel.
    public sealed partial class MainPage : Page
    {
        private bool _trendLoaded, _channelsLoaded;
        private DateTime _lastSearch = DateTime.MinValue;

        public MainPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = Windows.UI.Xaml.Navigation.NavigationCacheMode.Required;
            Loaded += (s, e) => { if (!_trendLoaded) LoadTrending(); };   // no key and no account needed
            // back after half an hour or more: the first list is asked for again; the channels when their tab is next opened
            Window.Current.VisibilityChanged += (s, a) =>
            {
                if (!a.Visible) { _hiddenAt = DateTime.UtcNow; return; }
                if (_hiddenAt == DateTime.MinValue || (DateTime.UtcNow - _hiddenAt).TotalMinutes < 30 || !(Frame != null && Frame.Content == this)) return;
                _hiddenAt = DateTime.MinValue;
                _channelsLoaded = _shortsLoaded = false;
                _shortsLoaded = false;
                if (Tabs.SelectedIndex == 2) LoadChannels(); else if (Tabs.SelectedIndex == 5) ReloadLists(); else if (Tabs.SelectedIndex == 6) LoadShorts(); else LoadTrending();
            };
        }

        private DateTime _hiddenAt = DateTime.MinValue;

        private readonly HashSet<TextBlock> _running = new HashSet<TextBlock>();
        private readonly Dictionary<TextBlock, Func<Task>> _queued = new Dictionary<TextBlock, Func<Task>>();

        // One load at a time for each tab (its status line is its name), and none holds back the others. after: a search asked for while
        // the tab is still loading is done next (the newest one only), not lost. False only when it failed.
        private async Task<bool> RunAsync(TextBlock status, Func<Task> work, bool after = false)
        {
            if (_running.Contains(status)) { if (after) _queued[status] = work; return true; }
            _running.Add(status);
            Busy.Visibility = Visibility.Visible;
            bool ok = false;
            try
            {
                while (work != null)
                {
                    status.Text = string.Empty;
                    ok = false;
                    try { await work(); ok = true; }
                    catch (ApiException ex) { status.Text = ex.Message; }
                    catch (Exception ex) { status.Text = "Não consegui falar com o YouTube: " + Rocka.Falhas.Say(ex); }
                    _queued.TryGetValue(status, out work);
                    _queued.Remove(status);
                }
            }
            finally
            {
                _running.Remove(status);
                if (_running.Count == 0) Busy.Visibility = Visibility.Collapsed;
            }
            return ok;
        }

        private async void LoadTrending()
        {
            _trendLoaded = true;
            // the last list kept on the phone is on screen at once, while the new one is asked for
            bool cached = false;
            if (TrendList.ItemsSource == null)
            {
                List<Video> kept = await Api.LoadListAsync("trending");
                if (kept.Count > 0) { TrendList.ItemsSource = kept; cached = true; }
            }
            await RunAsync(TrendStatus, async () =>
            {
                List<Video> list = await Api.TrendingAsync();
                TrendList.ItemsSource = list;
                // the live tile, the ecosystem's way (Common\LiveTile): the newest five, thumbnail behind, channel and title
                System.Threading.Tasks.Task tile = Rocka.LiveTile.ShowAsync(list.Take(5).Select(v => new Rocka.TileItem { Head = v.Channel, Body = v.Title, ImageUrl = v.ThumbUrl }).ToList());
                if (list.Count == 0) TrendStatus.Text = "O YouTube não devolveu vídeos.";
                else await Api.SaveListAsync("trending", list);
            });
            if (TrendStatus.Text.Length > 0)
            {
                _trendLoaded = false;
                if (cached || TrendList.ItemsSource != null) TrendStatus.Text = string.Empty;   // offline: the kept list stays
                else TrendList.ItemsSource = null;
            }
        }

        private async void LoadHistory()
        {
            List<Video> list;
            try { list = await Api.HistoryAsync(); }
            catch (Exception ex) { HistoryStatus.Text = Rocka.Falhas.Say(ex); return; }
            HistoryList.ItemsSource = list;
            HistoryStatus.Text = list.Count == 0 ? "Os vídeos que abrires ficam aqui, só neste telemóvel." : string.Empty;
        }

        private async void ClearHistory_Click(object sender, RoutedEventArgs e)
        {
            await Api.ClearHistoryAsync();
            LoadHistory();
        }

        protected override void OnNavigatedTo(Windows.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (Tabs.SelectedIndex == 3) LoadHistory();   // back from a video: it is now first in "vistos"
        }

        private async void LoadChannels()
        {
            _channelsLoaded = true;
#if !DEBUG
            // signed in or out in another of our apps meanwhile: its channels come or go
            try { await Api.FollowAccountAsync(); } catch (Exception ex) { Rocka.Falhas.Report(ex); }
#endif
            if (Api.Channels.Count == 0)
            {
                ChannelList.ItemsSource = null;
                ChannelStatus.Text = "Ainda não segues nenhum canal. Mantém o dedo num vídeo e escolhe \"seguir o canal\". Os canais ficam guardados só neste telemóvel.";
                return;
            }
            bool ok = await RunAsync(ChannelStatus, async () =>
            {
                List<Video> list = await Api.FollowedAsync();
                ChannelList.ItemsSource = list;
                if (list.Count > 0) { System.Threading.Tasks.Task share = Rocka.SocialPost.WriteAsync("tubo", list.Take(20).Select(v => new Rocka.SocialPost
                {
                    Who = v.Channel, Text = v.Title, Image = v.ThumbUrl, Link = "rocka-tubo:?v=" + Uri.EscapeDataString(v.Id), Time = v.When.Year > 2000 ? v.When.ToUnixTimeSeconds() : 0
                }).Where(x => x.Time > 0).ToList()); }   // an empty answer does not wipe what the Cortana shows
                if (list.Count == 0) ChannelStatus.Text = "Os canais que segues não têm vídeos recentes.";
            }, true);   // a channel just followed, while the list was still coming, counts
            if (!ok) _channelsLoaded = _shortsLoaded = false;
        }

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Tabs.SelectedIndex == 0 && !_trendLoaded) LoadTrending();
            else if (Tabs.SelectedIndex == 2 && !_channelsLoaded) LoadChannels();
            else if (Tabs.SelectedIndex == 3) LoadHistory();
            else if (Tabs.SelectedIndex == 4) LoadLater();
            else if (Tabs.SelectedIndex == 5) LoadPlaylists();
            else if (Tabs.SelectedIndex == 6 && !_shortsLoaded) LoadShorts();
            ShowBack();
        }

        private bool _shortsLoaded;

        private async void LoadShorts()
        {
            _shortsLoaded = true;
            bool ok = await RunAsync(ShortStatus, async () =>
            {
                List<Video> list = await Api.ShortsAsync();
                ShortList.ItemsSource = list;
                if (list.Count == 0) ShortStatus.Text = Rocka.Lang.L("Não encontrei Shorts. Segue canais para veres os deles aqui.");
            }, true);
            if (ok) return;
            _shortsLoaded = false;
            if (ShortList.ItemsSource != null) ShortStatus.Text = string.Empty;   // the list there was stays
        }

        private string _listsOf;   // whose lists are on the page

        // the account may have changed in another of our apps: what was another's leaves the page
        private async void LoadPlaylists()
        {
            await Rocka.ContaGoogle.ReadAsync();
            if (_listsOf != Rocka.ContaGoogle.Which)
            {
                _listsOf = Rocka.ContaGoogle.Which;
                PlayList.ItemsSource = null;
                PlayVideos.ItemsSource = null;
                if (PlayVideos.Visibility == Visibility.Visible) { CloseList(); return; }
            }
            if (PlayVideos.Visibility == Visibility.Visible) { if (PlayVideos.ItemsSource == null) LoadOpenList(); return; }
            string who = _listsOf;
            await RunAsync(ListStatus, async () =>
            {
                List<Playlist> list = await Api.PlaylistsAsync();
                if (who != Rocka.ContaGoogle.Which) return;
                PlayList.ItemsSource = list;
                if (list.Count == 0 && PlayVideos.Visibility == Visibility.Collapsed) ListStatus.Text = Rocka.Lang.L("Ainda não tens listas de reprodução na tua conta.");
            }, true);
        }

        private void ReloadLists()
        {
            if (PlayVideos.Visibility == Visibility.Visible) PlayVideos.ItemsSource = null;
            LoadPlaylists();
        }

        private string _openList;

        private void Playlist_Click(object sender, ItemClickEventArgs e)
        {
            Playlist p = e.ClickedItem as Playlist;
            if (p == null) return;
            _openList = p.Id;
            ListBack.Content = "\u2039  " + p.Name;
            ListBack.Visibility = PlayVideos.Visibility = Visibility.Visible;
            PlayList.Visibility = Visibility.Collapsed;
            PlayVideos.ItemsSource = null;
            ShowBack();
            LoadOpenList();
        }

        private async void LoadOpenList()
        {
            string id = _openList;
            await RunAsync(ListStatus, async () =>
            {
                List<Video> list;
                try { list = await Api.PlaylistVideosAsync(id); }
                catch (Exception) when (_openList != id) { return; }   // closed meanwhile: its trouble goes with it
                if (_openList != id) return;
                PlayVideos.ItemsSource = list;
                if (list.Count == 0) ListStatus.Text = Rocka.Lang.L("Esta lista não tem vídeos para ver.");
            }, true);
        }

        private void ListBack_Click(object sender, RoutedEventArgs e) { CloseList(); }

        private void CloseList()
        {
            _openList = null;
            ListStatus.Text = string.Empty;
            ListBack.Visibility = PlayVideos.Visibility = Visibility.Collapsed;
            PlayList.Visibility = Visibility.Visible;
            ShowBack();
            if (PlayList.ItemsSource == null) LoadPlaylists();
        }

        private bool ListOpen { get { return Tabs.SelectedIndex == 5 && PlayVideos.Visibility == Visibility.Visible; } }

        // the title bar's arrow on the PC; on the phone the back key is there anyway
        private void ShowBack()
        {
            if (Frame == null || Frame.Content != this) return;
            Windows.UI.Core.SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility =
                ListOpen || Frame.CanGoBack ? Windows.UI.Core.AppViewBackButtonVisibility.Visible : Windows.UI.Core.AppViewBackButtonVisibility.Collapsed;
        }

        /// <summary>Back with a playlist open closes it, before anything else does.</summary>
        public bool TryCloseList()
        {
            if (!ListOpen) return false;
            CloseList();
            return true;
        }

        private async void LoadLater()
        {
            List<Video> list;
            try { list = await Api.LaterAsync(); }
            catch (Exception ex) { LaterStatus.Text = Rocka.Falhas.Say(ex); return; }
            LaterList.ItemsSource = list;
            LaterStatus.Text = list.Count == 0 ? Rocka.Lang.L("Mantém o dedo num vídeo e escolhe \"ver depois\". Fica guardado só neste telemóvel.") : string.Empty;
        }

        // the subscriptions without signing in: the file Google Takeout gives (YouTube > subscricoes > subscriptions.csv)
        private async void ImportCsv_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Windows.Storage.Pickers.FileOpenPicker pick = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads };
                pick.FileTypeFilter.Add(".csv");
                Windows.Storage.StorageFile f = await pick.PickSingleFileAsync();
                if (f == null) return;
                int n = Api.ImportCsv(await Windows.Storage.FileIO.ReadTextAsync(f));
                _channelsLoaded = _shortsLoaded = false;
                await new Windows.UI.Popups.MessageDialog(n > 0 ? Rocka.Lang.L("Canais novos seguidos: ") + n : Rocka.Lang.L("Não encontrei canais novos nesse ficheiro. É o subscriptions.csv do Google Takeout?")).ShowAsync();
                if (Tabs.SelectedIndex == 2) LoadChannels();
            }
            catch (Exception ex) { await new Windows.UI.Popups.MessageDialog(Rocka.Falhas.Say(ex), Rocka.Lang.L("Não importei")).ShowAsync(); }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (Tabs.SelectedIndex == 0) LoadTrending();
            else if (Tabs.SelectedIndex == 2) LoadChannels();
            else if (Tabs.SelectedIndex == 5) ReloadLists();
            else if (Tabs.SelectedIndex == 6) LoadShorts();
        }

        // a search is asked for with Enter, not while typing: each one costs a hundredth of the day's allowance
        /// <summary>From the Cortana: a search, already done, on its tab.</summary>
        public void Find(string words)
        {
            Tabs.SelectedItem = FindTab;
            SearchBox.Text = words ?? string.Empty;
            _lastSearch = DateTime.MinValue;
            Search();
        }

        private void Search_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            Search();
        }

        private async void Search()
        {
            string text = SearchBox.Text.Trim();
            if (text.Length < 2 || (DateTime.UtcNow - _lastSearch).TotalSeconds < 2) return;
            _lastSearch = DateTime.UtcNow;
            SearchList.ItemsSource = null;
            SearchBox.IsEnabled = false; SearchBox.IsEnabled = true;   // puts the keyboard away
            await RunAsync(SearchStatus, async () =>
            {
                List<Video> list = await Api.SearchAsync(text);
                SearchList.ItemsSource = list;
                if (list.Count == 0) SearchStatus.Text = "Nada encontrado.";
            }, true);
        }

        private async void Video_Click(object sender, ItemClickEventArgs e)
        {
            Video v = e.ClickedItem as Video;
            if (v == null) return;
            PlayerPage.Vertical = sender == ShortList;
            PlayerPage.Queue = sender == PlayVideos ? PlayVideos.ItemsSource as System.Collections.Generic.IList<Video>
                : sender == ShortList ? ShortList.ItemsSource as System.Collections.Generic.IList<Video> : null;
            PlayerPage.Place = PlayerPage.Queue == null ? -1 : PlayerPage.Queue.IndexOf(v);
            Frame.Navigate(typeof(PlayerPage), v);
        }

        private void Video_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) VideoMenu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Video_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) VideoMenu(sender as FrameworkElement);
        }

        private void VideoMenu(FrameworkElement element)
        {
            Video v = element != null ? element.DataContext as Video : null;
            if (v == null) return;
            MenuFlyout menu = new MenuFlyout();
            if (!string.IsNullOrEmpty(v.ChannelId))
            {
                bool follows = Api.Follows(v.ChannelId);
                MenuFlyoutItem follow = new MenuFlyoutItem { Text = (follows ? "deixar de seguir " : "seguir o canal ") + v.Channel };
                follow.Click += (s, a) => { Api.SetFollow(v.ChannelId, v.Channel, !follows); _channelsLoaded = _shortsLoaded = false; };
                menu.Items.Add(follow);
            }
            MenuFlyoutItem later = new MenuFlyoutItem { Text = Tabs.SelectedIndex == 4 ? Rocka.Lang.L("tirar de ver depois") : Rocka.Lang.L("ver depois") };
            bool keep = Tabs.SelectedIndex != 4;
            later.Click += async (s, a) => { try { await Api.SetLaterAsync(v, keep); if (Tabs.SelectedIndex == 4) LoadLater(); } catch (Exception ex) { Rocka.Falhas.Tell(Rocka.Falhas.Say(ex), ex); } };
            menu.Items.Add(later);
            MenuFlyoutItem share = new MenuFlyoutItem { Text = "partilhar..." };
            share.Click += (s, a) => Rocka.Share.Link(v.Title, "https://youtu.be/" + v.Id);
            menu.Items.Add(share);
            MenuFlyoutItem copy = new MenuFlyoutItem { Text = "copiar a ligação" };
            copy.Click += (s, a) =>
            {
                Windows.ApplicationModel.DataTransfer.DataPackage package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText("https://youtu.be/" + v.Id);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            };
            menu.Items.Add(copy);
            menu.ShowAt(element);
        }

        private async void Key_Click(object sender, RoutedEventArgs e)
        {
            StackPanel panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = "Para pesquisar e ver os vídeos em destaque, o Short usa a API oficial do YouTube, que pede uma chave tua. É gratuita e só se cria uma vez, no PC:\n\n1. Abre console.cloud.google.com e entra com a tua conta Google.\n2. Cria um projeto (qualquer nome).\n3. Em \"APIs e serviços › Biblioteca\", procura \"YouTube Data API v3\" e ativa-a.\n4. Em \"Credenciais › Criar credenciais › Chave de API\", copia a chave (começa por AIza).\n5. Cola-a aqui; fica guardada no cofre do telemóvel.\n\nSem chave, os vídeos que abres por ligação tocam na mesma.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 10)
            });
            HyperlinkButton console = new HyperlinkButton { Content = "abrir a consola da Google", Margin = new Thickness(0, 0, 0, 8) };
            console.Click += async (s, a) => await Rocka.Links.OpenAsync("https://console.cloud.google.com/apis/library/youtube.googleapis.com");
            panel.Children.Add(console);
            TextBox box = new TextBox { PlaceholderText = "AIza...", IsSpellCheckEnabled = false, Text = Api.Key == null ? string.Empty : "(já guardada: escreve outra para a trocar)" };
            box.GotFocus += (s, a) => { if (box.Text.StartsWith("(", StringComparison.Ordinal)) box.Text = string.Empty; };
            panel.Children.Add(box);
            ContentDialog dialog = new ContentDialog { Title = "Chave da Google", Content = new ScrollViewer { Content = panel, MaxHeight = 460 }, PrimaryButtonText = "guardar", SecondaryButtonText = "agora não" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) { if (!_trendLoaded) LoadTrending(); return; }
            string text = box.Text.Trim();
            if (text.Length == 0 || text.StartsWith("(", StringComparison.Ordinal)) return;
            Api.Key = text;
            _trendLoaded = _channelsLoaded = _shortsLoaded = false;
            if (Tabs.SelectedIndex == 0) LoadTrending(); else if (Tabs.SelectedIndex == 2) LoadChannels();
        }

        // The account, as a TV signs in: the client once (id and secret, from the person's own Google Cloud project), then a short code
        // accepted at google.com/device on any screen. The subscriptions then fill "canais". Signed in already: an offer to sign out.
        private void SignIn_Click(object sender, RoutedEventArgs e) { StartSignIn(); }

        /// <summary>Also opened by the ecosystem's step (rocka-tubo:?fazer=google).</summary>
        public async void StartSignIn()
        {
            if (_signing) return;   // asked again while a window of it is open: only one can be
            _signing = true;
            try { await SignInAsync(); }
            catch (Exception ex) { Rocka.Falhas.Report(ex); }
            finally { _signing = false; }
        }

        private bool _signing;

        // the account is one for all our apps (Common\ContaGoogle.cs); here it brings the subscriptions
        private async System.Threading.Tasks.Task SignInAsync()
        {
            await Rocka.ContaGoogle.ReadAsync();
            bool there = await Rocka.EntrarGoogle.AbrirAsync(Rocka.ContaGoogle.YouTube);
            try
            {
                if (Tabs.SelectedIndex == 5) ReloadLists();
                int n = await Api.FollowAccountAsync();
                if (n < 0) return;
                _channelsLoaded = _shortsLoaded = false;
                if (!there) { if (Tabs.SelectedIndex == 2) LoadChannels(); return; }
                await new Windows.UI.Popups.MessageDialog("Entraste. " + n + " subscrições passaram para \"canais\"; o gosto no vídeo vai para a tua conta.").ShowAsync();
                if (Tabs.SelectedIndex == 2) LoadChannels();
            }
            catch (Exception ex) { await new Windows.UI.Popups.MessageDialog("Entraste, mas as subscrições não vieram: " + Rocka.Falhas.Say(ex)).ShowAsync(); }
        }

        /// <summary>The look every app shares: theme and background picture (docs/design-w10m-plano.md 3).</summary>
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
    }
}

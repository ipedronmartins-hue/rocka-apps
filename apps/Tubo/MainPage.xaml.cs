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
                _channelsLoaded = false;
                if (Tabs.SelectedIndex == 2) LoadChannels(); else LoadTrending();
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
                if (list.Count == 0) ChannelStatus.Text = "Os canais que segues não têm vídeos recentes.";
            }, true);   // a channel just followed, while the list was still coming, counts
            if (!ok) _channelsLoaded = false;
        }

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Tabs.SelectedIndex == 0 && !_trendLoaded) LoadTrending();
            else if (Tabs.SelectedIndex == 2 && !_channelsLoaded) LoadChannels();
            else if (Tabs.SelectedIndex == 3) LoadHistory();
            else if (Tabs.SelectedIndex == 4) LoadLater();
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
                _channelsLoaded = false;
                await new Windows.UI.Popups.MessageDialog(n > 0 ? Rocka.Lang.L("Canais novos seguidos: ") + n : Rocka.Lang.L("Não encontrei canais novos nesse ficheiro. É o subscriptions.csv do Google Takeout?")).ShowAsync();
                if (Tabs.SelectedIndex == 2) LoadChannels();
            }
            catch (Exception ex) { await new Windows.UI.Popups.MessageDialog(Rocka.Falhas.Say(ex), Rocka.Lang.L("Não importei")).ShowAsync(); }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (Tabs.SelectedIndex == 0) LoadTrending();
            else if (Tabs.SelectedIndex == 2) LoadChannels();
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
            if (v != null) Frame.Navigate(typeof(PlayerPage), v);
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
                follow.Click += (s, a) => { Api.SetFollow(v.ChannelId, v.Channel, !follows); _channelsLoaded = false; };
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
            _trendLoaded = _channelsLoaded = false;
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

        private async System.Threading.Tasks.Task SignInAsync()
        {
            if (GoogleAuth.SignedIn)
            {
                ContentDialog leave = new ContentDialog { Title = "Conta Google", Content = new TextBlock { Text = "Estás com a tua conta. Sair?", TextWrapping = TextWrapping.Wrap }, PrimaryButtonText = "sair", SecondaryButtonText = "ficar" };
                if (await leave.ShowAsync() == ContentDialogResult.Primary) { GoogleAuth.SignOut(); System.Threading.Tasks.Task step = Rocka.Passos.MarkAsync("tubo", "tubo.google", false); }
                return;
            }
            if (!GoogleAuth.HasClient)
            {
                StackPanel p = new StackPanel();
                // the whole way, as Google asks for it today (developers.google.com/identity/protocols/oauth2/limited-input-device)
                string[] guide =
                {
                    "Uma vez só, no PC, em console.cloud.google.com, no mesmo projeto da chave:",
                    "1. APIs e serviços > Biblioteca > \"YouTube Data API v3\" > Ativar.",
                    "2. Google Auth Platform > Branding: nome (ex. Tubo) e o teu email.",
                    "3. Google Auth Platform > Audience: \"External\". Junta o teu email em \"Test users\", ou toca em \"Publish app\" (assim a entrada não caduca ao fim de 7 dias; aparece só um aviso de app não verificada, que podes aceitar).",
                    "4. Google Auth Platform > Clients > Create client > tipo \"TVs and Limited Input devices\" > Create.",
                    "5. No fim, toca em \"Download JSON\", passa o ficheiro para o telemóvel e abre-o aqui. Ou escreve os dois valores. Ficam só no cofre do telemóvel."
                };
                foreach (string line in guide) p.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 6) });
                TextBox id = new TextBox { PlaceholderText = "ID de cliente (...apps.googleusercontent.com)", IsSpellCheckEnabled = false };
                PasswordBox secret = new PasswordBox { PlaceholderText = "segredo do cliente", Margin = new Thickness(0, 8, 0, 0) };
                Button file = new Button { Content = "abrir o ficheiro da Google (.json)", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 10) };
                file.Click += async (s, a) =>
                {
                    try
                    {
                        var pick = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
                        pick.FileTypeFilter.Add(".json");
                        Windows.Storage.StorageFile f = await pick.PickSingleFileAsync();
                        if (f == null) return;
                        string[] client = GoogleAuth.ReadClient(await Windows.Storage.FileIO.ReadTextAsync(f));
                        if (client == null) { file.Content = "esse ficheiro não é o do cliente. Escolher outro"; return; }
                        id.Text = client[0];
                        secret.Password = client[1];
                        file.Content = "lido: toca em seguinte";
                    }
                    catch (Exception ex) { file.Content = Rocka.Falhas.Say(ex); }
                };
                p.Children.Add(file); p.Children.Add(id); p.Children.Add(secret);
                ContentDialog ask = new ContentDialog { Title = "Cliente Google", Content = new ScrollViewer { Content = p, MaxHeight = 420 }, PrimaryButtonText = "seguinte", SecondaryButtonText = "cancelar" };
                if (await ask.ShowAsync() != ContentDialogResult.Primary || id.Text.Trim().Length == 0 || secret.Password.Trim().Length == 0) return;
                GoogleAuth.ClientId = id.Text.Trim();
                GoogleAuth.ClientSecret = secret.Password.Trim();
            }
            Windows.Data.Json.JsonObject start;
            try { start = await GoogleAuth.StartAsync(); }
            catch (Exception ex)
            {
                if (ex.Message.Contains("não reconhece o cliente")) GoogleAuth.ForgetClient();   // written again next time
                await new Windows.UI.Popups.MessageDialog(Rocka.Falhas.Say(ex), "Entrar com a Google").ShowAsync();
                return;
            }
            string code = start.GetNamedString("user_code", string.Empty), url = start.GetNamedString("verification_url", "google.com/device");
            StackPanel show = new StackPanel();
            // another phone, where the person is signed in already, reads it: one tap to accept there. The page may still ask for the code, so it stays below
            show.Children.Add(new TextBlock { Text = "Lê este QR com a câmara de outro telemóvel e aceita lá.", FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            try { show.Children.Add(Rocka.QrView.Make((url.StartsWith("http") ? url : "https://" + url) + "?user_code=" + Uri.EscapeDataString(code), 180)); }
            catch (Exception) { }   // the written code below does the same
            TextBlock state = new TextBlock { Text = "à espera que aceites...", FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) };
            show.Children.Add(state);
            show.Children.Add(new TextBlock { Text = "Se a página pedir o código, ou sem câmara, abre:", FontSize = 15, TextWrapping = TextWrapping.Wrap });
            show.Children.Add(new TextBlock { Text = url.Replace("https://", string.Empty), FontSize = 20, Foreground = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["Brand"], Margin = new Thickness(0, 4, 0, 10) });
            show.Children.Add(new TextBlock { Text = "e escreve o código:", FontSize = 15 });
            show.Children.Add(new TextBlock { Text = code, FontSize = 40, FontWeight = Windows.UI.Text.FontWeights.Light, CharacterSpacing = 120, Margin = new Thickness(0, 4, 0, 10) });
            // on this same phone: the code is copied and the page opens in the browser; entering there is with your own email and password
            Button here = new Button { Content = "entrar aqui no telemóvel", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 10) };
            here.Click += async (s, a) =>
            {
                var copy = new Windows.ApplicationModel.DataTransfer.DataPackage();
                copy.SetText(code);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(copy);
                // in our own metro browser (as every link of the set); the phone's browser when it is not installed
                Uri page = new Uri(url.StartsWith("http") ? url : "https://" + url);
                if (!await Rocka.Links.OpenAsync(page, false)) await Windows.System.Launcher.LaunchUriAsync(page);
            };
            show.Children.Add(here);
            show.Children.Add(new TextBlock { Text = "O código fica copiado: na página, entra com o teu email e palavra-passe da Google, cola o código e aceita. Depois volta aqui.", FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            bool closed = false, ours = false;   // ours: closed by the app, not by the person
            ContentDialog wait = new ContentDialog { Title = "Entrar com a Google", Content = new ScrollViewer { Content = show, MaxHeight = 460 }, SecondaryButtonText = "cancelar" };
            wait.Closed += (s, a) => closed = true;
            // the person is looking at the other phone: this one must not go to sleep and lose the wait
            Windows.System.Display.DisplayRequest awake = new Windows.System.Display.DisplayRequest();
            try { awake.RequestActive(); } catch (Exception) { awake = null; }
            bool ok = false;
            string failed = null;
            try { Windows.Foundation.IAsyncOperation<ContentDialogResult> shown = wait.ShowAsync(); ok = await GoogleAuth.WaitAsync(start, () => closed); } catch (Exception ex) { failed = Rocka.Falhas.Say(ex); }
            if (awake != null) try { awake.RequestRelease(); } catch (Exception) { }
            if (!closed) { ours = true; wait.Hide(); }
            if (!ok) { if (ours) await new Windows.UI.Popups.MessageDialog(failed ?? GoogleAuth.LastError ?? "O código expirou. Toca de novo em \"entrar com QR\".", "Entrar com a Google").ShowAsync(); return; }
            System.Threading.Tasks.Task done = Rocka.Passos.MarkAsync("tubo", "tubo.google", true);
            try
            {
                int n = await Api.ImportSubscriptionsAsync();
                _channelsLoaded = false;
                await new Windows.UI.Popups.MessageDialog("Entraste. " + n + " subscrições passaram para \"canais\"; o gosto no vídeo vai para a tua conta.").ShowAsync();
                if (Tabs.SelectedIndex == 2) LoadChannels();
            }
            catch (Exception ex) { await new Windows.UI.Popups.MessageDialog("Entraste, mas as subscrições não vieram: " + Rocka.Falhas.Say(ex)).ShowAsync(); }
        }
    
        /// <summary>The look every app shares: theme and background picture (docs/design-w10m-plano.md 3).</summary>
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
    }
}

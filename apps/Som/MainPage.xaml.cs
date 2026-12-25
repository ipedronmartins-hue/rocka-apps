using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Som
{
    /// <summary>
    /// Music, Metro style: radio stations, the Internet Archive's free music, the phone's own songs and YouTube Music, with the
    /// favourites kept here. Radio, archive and phone songs go on with the screen off; a YouTube song plays in YouTube's own player,
    /// shown small at the bottom, and only while the app is on screen.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private List<Track> _albums;            // the archive's albums, kept while one album's songs are shown
        private List<Track> _youQueue = new List<Track>();
        private int _youAt = -1;
        private bool _youPlaying, _mineLoaded, _radioLoaded;

        private void Thanks_Click(object sender, RoutedEventArgs e) { Rocka.Obrigado.Mostrar(); }

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            Rocka.YouTubePlayer.Attach(Tube);
            EventHandler changed = async (s, e) => { try { await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, ShowNow); } catch (Exception) { } };
            Player.Changed += changed;
            Unloaded += (s, e) => { Player.Changed -= changed; Podcasts.Told -= Pod_Told; };   // let go when the app goes to the background (App drops the page)
            Loaded += (s, e) => { Player.Changed -= changed; Player.Changed += changed; Podcasts.Told -= Pod_Told; Podcasts.Told += Pod_Told; if (!Podcasts.AnySaving) PodSaving.Visibility = Visibility.Collapsed; ShowNow(); };
            EventHandler<BackRequestedEventArgs> back = (s, a) =>
            {
                if (Tabs.SelectedItem == PodTab && (_show != null || _found)) { PodBack_Click(null, null); a.Handled = true; }
                else if (Tabs.SelectedItem == ArchiveTab && _albums != null) { ArchiveBack_Click(null, null); a.Handled = true; }
            };
            // the app leaves the screen: YouTube's player cannot go on (it is a page), so it pauses and says so on return
            WindowVisibilityChangedEventHandler seen = (s, a) => { if (!a.Visible && _youPlaying) TubeCommand(false); };
            // held only while the page is on the screen: it is made anew after the background, and the old one must be let go
            Loaded += (s, e) =>
            {
                SystemNavigationManager.GetForCurrentView().BackRequested -= back;
                SystemNavigationManager.GetForCurrentView().BackRequested += back;
                Window.Current.VisibilityChanged -= seen;
                Window.Current.VisibilityChanged += seen;
            };
            Unloaded += (s, e) =>
            {
                SystemNavigationManager.GetForCurrentView().BackRequested -= back;
                Window.Current.VisibilityChanged -= seen;
            };
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            if (Tabs.SelectedItem == null || Tabs.SelectedItem == HomeTab) LoadHome();
            Task resume = Podcasts.ResumeAsync();
        }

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
                    catch (Exception ex) { status.Text = Rocka.Lang.L("Não consegui: ") + Rocka.Falhas.Say(ex); }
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

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Tabs.SelectedItem == MineTab && !_mineLoaded) LoadMine();
            else if (Tabs.SelectedItem == HomeTab) LoadHome();
            else if (Tabs.SelectedItem == RadioTab && !_radioLoaded) LoadRadios(string.Empty);
            else if (Tabs.SelectedItem == PodTab && _show == null && !_found) LoadShows();
            else if (Tabs.SelectedItem == FavTab) LoadFav();
            else if (Tabs.SelectedItem == YouTab) { Task show = ShowAccountAsync(); }
            else if (Tabs.SelectedItem == ArchiveTab && ArchiveList.ItemsSource == null) LoadArchive(string.Empty);
        }

        // ---- the lists ----

        private async void LoadRadios(string words)
        {
            _radioLoaded = true;
            bool ok = await RunAsync(RadioStatus, async () =>
            {
                List<Track> list = await Sources.RadiosAsync(words);
                RadioList.ItemsSource = list;
                if (list.Count == 0) RadioStatus.Text = Rocka.Lang.L("Nenhuma rádio com esse nome.");
            }, true);
            if (!ok) _radioLoaded = false;
        }

        private void RadioBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            LoadRadios(RadioBox.Text);
            RadioList.Focus(FocusState.Programmatic);
        }

        private async void LoadArchive(string words)
        {
            await RunAsync(ArchiveStatus, async () =>
            {
                List<Track> list = await Sources.ArchiveSearchAsync(words);
                _albums = null;   // only now: an album still opening when the search was asked for comes before it
                ArchiveBack.Visibility = Visibility.Collapsed;
                ArchiveList.ItemsSource = list;
                if (list.Count == 0) ArchiveStatus.Text = Rocka.Lang.L("Nada encontrado. Experimenta um género (jazz, fado, rock) ou um artista.");
            }, true);
        }

        private void ArchiveBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            LoadArchive(ArchiveBox.Text);
            ArchiveList.Focus(FocusState.Programmatic);
        }

        private void ArchiveBack_Click(object sender, RoutedEventArgs e)
        {
            if (_albums == null) return;
            ArchiveList.ItemsSource = _albums;
            _albums = null;
            ArchiveStatus.Text = string.Empty;
            ArchiveBack.Visibility = Visibility.Collapsed;
        }

        private async void LoadMine()
        {
            _mineLoaded = true;
            bool ok = await RunAsync(MineStatus, async () =>
            {
                List<Track> list = await Sources.LocalAsync();
                MineList.ItemsSource = list;
                if (list.Count == 0) MineStatus.Text = Rocka.Lang.L("Não há músicas na pasta Música do telemóvel. Passa-as do PC por cabo, ou descarrega do separador \"arquivo\".");
            });
            if (!ok) _mineLoaded = false;
        }

        private async void LoadFav()
        {
            List<Track> list;
            try { list = await Sources.LoadAsync("guardadas"); }
            catch (Exception ex) { FavStatus.Text = Rocka.Falhas.Say(ex); return; }
            FavList.ItemsSource = list;
            FavStatus.Text = list.Count == 0 ? Rocka.Lang.L("Mantém o dedo numa rádio ou música e escolhe \"guardar\". Fica só neste telemóvel.") : string.Empty;
        }

        /// <summary>From the Cortana: a radio or music search, already done, on its tab.</summary>
        public void Ask(bool radio, string words)
        {
            words = (words ?? string.Empty).Trim();
            if (radio)
            {
                _radioLoaded = true;
                Tabs.SelectedItem = RadioTab;
                RadioBox.Text = words;
                LoadRadios(words);
            }
            else
            {
                Tabs.SelectedItem = YouTab;
                YouBox.Text = words;
                if (words.Length > 0) SearchYou();
            }
        }

#if DEBUG
        /// <summary>For the tests on the PC: plays the first song found, as a touch would.</summary>
        public async void PlayFirst()
        {
            for (int i = 0; i < 30 && !(YouList.ItemsSource is List<Track> && ((List<Track>)YouList.ItemsSource).Count > 0); i++) await Task.Delay(500);
            List<Track> list = YouList.ItemsSource as List<Track>;
            if (list != null && list.Count > 0) PlayTube(list, list[0]);
        }
        public void TestCommand(string c) { if (c == "guarda") { Task save = Podcasts.SaveAsync(((List<Track>)PodList.ItemsSource)[0]); return; } if (c.StartsWith("id")) { Track t = new Track { Kind = Kind.YouTube, Id = c.Substring(2), Title = c }; PlayTube(new List<Track> { t }, t); } else if (c == "next") Next_Click(null, null); else Play_Click(null, null); }
#endif

        // ---- the person's own YouTube, with the Google account every app of ours shares ----

        internal async Task ShowAccountAsync()
        {
            try { await Rocka.ContaGoogle.ReadAsync(); } catch (Exception) { }
            bool there = Rocka.ContaGoogle.Can(Rocka.ContaGoogle.YouTube);
            if (_mineOf != null && _mineOf != Rocka.ContaGoogle.Which) { YouList.ItemsSource = null; YouStatus.Text = string.Empty; _mineOf = null; }   // out of that account: its music is not left on the page
            LikedButton.Visibility = ListsButton.Visibility = there ? Visibility.Visible : Visibility.Collapsed;
            GoogleButton.Content = there ? Rocka.Lang.L("conta") : Rocka.Lang.L("entrar com a Google");
        }

        private async void Google_Click(object sender, RoutedEventArgs e)
        {
            bool before = Rocka.ContaGoogle.SignedIn;
            bool there = await Rocka.EntrarGoogle.AbrirAsync(Rocka.ContaGoogle.YouTube);
            await ShowAccountAsync();
            if (there && !before) Liked_Click(null, null);
        }

        private async void Liked_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(YouStatus, async () => ShowMine(await ContaTube.LikedAsync()));
            await ShowAccountAsync();   // the sign-in may have ended meanwhile
        }

        private string _mineOf;   // the account whose music is in the list, or null

        private void ShowMine(List<Track> list)
        {
            string of = Rocka.ContaGoogle.Which;
            if (of.Length == 0) { YouList.ItemsSource = null; YouStatus.Text = string.Empty; _mineOf = null; return; }   // signed out while it was coming
            _mineOf = of;
            YouList.ItemsSource = list;
            YouStatus.Text = list.Count == 0 ? Rocka.Lang.L("Não há músicas aqui.") : string.Empty;
        }

        private async void Lists_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(YouStatus, async () =>
            {
                List<KeyValuePair<string, string>> lists = await ContaTube.ListsAsync();
                if (lists.Count == 0) { YouStatus.Text = Rocka.Lang.L("A tua conta não tem listas."); return; }
                MenuFlyout menu = new MenuFlyout();
                foreach (KeyValuePair<string, string> one in lists)
                {
                    string id = one.Key;
                    MenuFlyoutItem item = new MenuFlyoutItem { Text = one.Value };
                    item.Click += async (s, a) => await RunAsync(YouStatus, async () => ShowMine(await ContaTube.SongsAsync(id)));
                    menu.Items.Add(item);
                }
                menu.ShowAt(ListsButton);
            });
            await ShowAccountAsync();
        }

        private void YouBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || string.IsNullOrWhiteSpace(YouBox.Text)) return;
            SearchYou();
        }

        private async void SearchYou()
        {
            YouList.Focus(FocusState.Programmatic);
            string words = YouBox.Text.Trim();
            await RunAsync(YouStatus, async () =>
            {
                List<Track> list = (await Rocka.YouTubeWeb.SongsAsync(words)).Select(Of).ToList();
                YouList.ItemsSource = list;
                _mineOf = null;
                YouStatus.Text = list.Count == 0 ? Rocka.Lang.L("O YouTube Music não devolveu músicas.") : string.Empty;
            }, true);
        }

        private static Track Of(Rocka.YtItem y)
        {
            return new Track { Kind = Kind.YouTube, Id = y.Id, Title = y.Title, Artist = y.Channel, Length = y.Length, Cover = y.Thumb };
        }

        // ---- playing ----

        private async void Track_Click(object sender, ItemClickEventArgs e)
        {
            Track t = e.ClickedItem as Track;
            if (t == null) return;
            List<Track> list = ((ListView)sender).ItemsSource as List<Track> ?? new List<Track> { t };
            if (t.Kind == Kind.Show) { Tabs.SelectedItem = PodTab; OpenShow(t); return; }
            if (sender == GoList || sender == NewList || sender == OldList || sender == KeptList) list = new List<Track> { t };
            // an archive album opens into its songs
            if (t.Kind == Kind.Archive && string.IsNullOrEmpty(t.Url))
            {
                List<Track> albums = sender == ArchiveList ? list : ArchiveList.ItemsSource as List<Track>;
                await RunAsync(ArchiveStatus, async () =>
                {
                    List<Track> songs = await Sources.ArchiveItemAsync(t);
                    if (songs.Count == 0) { ArchiveStatus.Text = Rocka.Lang.L("Este álbum não tem MP3 para ouvir."); return; }
                    _albums = albums;
                    ArchiveList.ItemsSource = songs;
                    ArchiveBack.Visibility = albums != null ? Visibility.Visible : Visibility.Collapsed;
                    Tabs.SelectedItem = ArchiveTab;
                });
                return;
            }
            int at = list.IndexOf(t);
            if (t.Kind == Kind.YouTube) { PlayTube(list.Where(x => x.Kind == Kind.YouTube).ToList(), t); return; }
            StopTube();
            // a station plays alone; songs play on through the list (only the ones that are not YouTube)
            if (t.Kind == Kind.Radio) await Player.PlayAsync(new List<Track> { t }, 0);
            // a podcast goes on to the episode that came out after: its list has the newest first
            else if (t.Kind == Kind.Episode)
            {
                List<Track> q = list.Where(x => x.Kind == Kind.Episode).Reverse().ToList();
                await Player.PlayAsync(q, Math.Max(0, q.IndexOf(t)));
            }
            else
            {
                List<Track> q = list.Where(x => x.Kind != Kind.YouTube && x.Kind != Kind.Radio && x.Kind != Kind.Show && x.Kind != Kind.Episode && (x.Kind != Kind.Archive || !string.IsNullOrEmpty(x.Url))).ToList();
                await Player.PlayAsync(q, Math.Max(0, q.IndexOf(t)));
            }
        }

        internal void LeaveTube() { StopTube(); ShowNow(); }

        private void ShowNow()
        {
            if (_youPlaying || _youFailed && Player.Current == null) return;
            Track t = Player.Current;
            NowBar.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
            if (t == null) return;
            NowTitle.Text = t.Title ?? string.Empty;
            NowSub.Text = Player.Error != null ? Rocka.Lang.L("Não toca: ") + Player.Error : t.Artist ?? string.Empty;
            PlayButton.Content = Player.Playing ? "" : "";
        }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            if (_youFailed && Player.Current == null) { AskTube(_youAt); return; }
            if (_youPlaying) { _youWantPause = !_youPaused; TubeCommand(_youPaused); return; }
            Player.Toggle();
        }

        private async void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_youPlaying || _youFailed && Player.Current == null) { NextTube(); return; }
            await Player.NextAsync();
        }

        private async void Prev_Click(object sender, RoutedEventArgs e)
        {
            if (_youPlaying || _youFailed && Player.Current == null) { if (_youAt > 0) AskTube(_youAt - 1); return; }
            await Player.PreviousAsync();
        }

        // ---- YouTube: its own embedded player, asked how it goes; nothing of it plays with the screen off ----

        private bool _youPaused, _youFailed;
        private bool _youWantPause;        // the person's own pause: it holds even while the player is still starting
        private Track _youAsked;           // the song that was touched, not one that only came next
        private List<Track> _mixFor;       // the queue whose mix is still on its way
        private bool _nextWanted;          // the next song was asked for before that mix arrived
        private int _tubeRun, _misses;
        private const string Metro = "Rocka.Navegador_dq4cmwdyh1fdt";

        private async void PlayTube(List<Track> list, Track t)
        {
            Player.Clear();
            bool mixed = list.Count <= 1 || Tabs.SelectedItem == YouTab;
            _youQueue = mixed ? new List<Track> { t } : list;
            _youAt = Math.Max(0, _youQueue.IndexOf(t));
            _mixFor = mixed ? _youQueue : null;
            _nextWanted = false;
            AskTube(_youAt);
            if (!mixed) return;
            // one song from a search: what follows is YouTube Music's own mix of it, asked for while the song already starts
            List<Track> queue = _youQueue;
            List<Track> mix = new List<Track>();
            try { mix = (await Rocka.YouTubeWeb.MixAsync(t.Id)).Select(Of).Where(x => x.Id != t.Id).ToList(); }
            catch (Exception) { }   // no mix: the song plays alone
            if (_mixFor != queue) return;   // something else plays now
            _mixFor = null;
            queue.AddRange(mix);
            if (_nextWanted) { _nextWanted = false; NextTube(); }
        }

        private void AskTube(int at)
        {
            _youAt = at;
            _youAsked = at >= 0 && at < _youQueue.Count ? _youQueue[at] : null;
            _misses = 0;
            OpenTube();
        }

        private void OpenTube()
        {
            Track t = _youAt >= 0 && _youAt < _youQueue.Count ? _youQueue[_youAt] : null;
            if (t == null) { StopTube(); return; }
            _youPlaying = true;
            _youPaused = _youFailed = _youWantPause = false;
            NowBar.Visibility = Visibility.Visible;
            Tube.Visibility = Visibility.Visible;
            Tube.Height = Math.Max(200, Math.Round(Window.Current.Bounds.Width * 9 / 16));   // YouTube's player does not work smaller than 200
            NowTitle.Text = t.Title ?? string.Empty;
            NowSub.Text = Rocka.Lang.L("a arrancar o leitor do YouTube…");
            PlayButton.Content = "\uE769";
            int run = ++_tubeRun;
            try { Rocka.YouTubePlayer.Open(Tube, t.Id, "rocka.som", run.ToString()); }
            catch (Exception ex) { FailTube(t, Rocka.Falhas.Say(ex)); return; }
            WatchTube(run, t);
        }

        // On the phone the player takes its time to read its two megabytes of script: 45 seconds before giving up, as in Tubo.
        private async void WatchTube(int run, Track t)
        {
            bool started = false;
            string last = null;
            int still = 0, ready = 0, i = 0;   // checks in a row with no sign of life; checks waiting for a touch
            while (true)
            {
                await Task.Delay(started ? 1500 : 1000);
                if (run != _tubeRun || !_youPlaying) return;
                if (!Window.Current.Visible) continue;   // away from the screen: not the player's fault
                string st = await Rocka.YouTubePlayer.SongAsync(Tube, t.Id, run.ToString());
                if (run != _tubeRun || !_youPlaying) return;
#if DEBUG
                // on the PC: silent, and how it went is written down for the tests
                try { string at = await Tube.InvokeScriptAsync("eval", new[] { "(function(){var v=document.querySelector('video');if(!v)return '-';v.muted=true;return v.currentTime.toFixed(1)})()" }); System.IO.File.AppendAllText(Windows.Storage.ApplicationData.Current.LocalFolder.Path + "\\player.txt", t.Id + " " + i + " " + st + " | " + at + "\n"); } catch (Exception) { }
                if (run != _tubeRun) return;
#endif
                i++;
                last = st ?? last;
                if (st == "ended") { NextTube(); return; }
                if (st == "playing" || st == "paused")
                {
                    if (!started) { Task heard = Escuta.NoteAsync(t, 0, 0, false, true); }
                    if (!started) NowSub.Text = (t.Artist ?? string.Empty) + " · " + Rocka.Lang.L("YouTube, só com o ecrã ligado");
                    started = true;
                    _misses = still = 0;
                    if (_youWantPause && st == "playing") { await Rocka.YouTubePlayer.PlayAsync(Tube, false); if (run != _tubeRun) return; }
                    _youPaused = _youWantPause || st == "paused";
                    PlayButton.Content = _youPaused ? "\uE768" : "\uE769";
                    continue;
                }
                if (st != null && st.StartsWith("error", StringComparison.Ordinal)) break;
                if (st == "ready")
                {
                    // the page is there and waits: asked to start, and after a while the person is told that a touch does it
                    still = 0;
                    if (started || _youWantPause) continue;
                    ready++;
                    if (ready >= 2 && ready <= 8) await Rocka.YouTubePlayer.PlayAsync(Tube, true);
                    if (run != _tubeRun) return;
                    if (ready == 8) { _youPaused = true; PlayButton.Content = "\uE768"; NowSub.Text = Rocka.Lang.L("Toca no leitor para começar."); }
                }
                else if (++still >= (started ? 30 : 45)) break;   // buffering, an advert, or a page that died
            }
            int colon = last == null ? -1 : last.IndexOf(": ", StringComparison.Ordinal);
            FailTube(t, colon > 0 ? last.Substring(colon + 2) : string.Empty);
        }

        // The song that was asked for goes to Metro when YouTube's player refuses it here (some owners allow it only on YouTube's own
        // site); one that only came next in the queue is passed over, three at most. What happened stays written in the bar.
        private async void FailTube(Track t, string why)
        {
            bool asked = t == _youAsked;
            if (!asked && ++_misses < 3 && _youAt + 1 < _youQueue.Count) { _youAt++; OpenTube(); return; }
            int run = ++_tubeRun;
            CloseTube();
            _youFailed = true;
            NowBar.Visibility = Visibility.Visible;
            NowTitle.Text = t.Title ?? string.Empty;
            PlayButton.Content = "\uE768";   // tries it again
            string reason = why.Length > 0 ? " (" + why + ")" : string.Empty;
            Uri watch = new Uri("https://m.youtube.com/watch?v=" + Uri.EscapeDataString(t.Id));
            bool metro = false;
            try { metro = await Windows.System.Launcher.QueryUriSupportAsync(watch, Windows.System.LaunchQuerySupportType.Uri, Metro) == Windows.System.LaunchQuerySupportStatus.Available; } catch (Exception) { }
            if (run != _tubeRun) return;   // something else was asked for meanwhile
            NowSub.Text = Rocka.Lang.L(!metro ? "O YouTube não tocou aqui. Instala o Metro para a ouvir lá." : asked ? "O YouTube não tocou aqui; abri no Metro." : "O YouTube não tocou aqui.") + reason;
            if (!metro || !asked || !Window.Current.Visible) return;
            try { await Windows.System.Launcher.LaunchUriAsync(watch, new Windows.System.LauncherOptions { TargetApplicationPackageFamilyName = Metro }); } catch (Exception) { }
        }

        private void NextTube()
        {
            if (_youAt + 1 < _youQueue.Count) { _youAt++; OpenTube(); }
            else if (_mixFor != null && _mixFor == _youQueue) _nextWanted = true;   // the mix says what comes next
            else StopTube();
        }

        private void CloseTube()
        {
            _youPlaying = false;
            try { Tube.NavigateToString("<html><body style=\"background:#000\"></body></html>"); } catch (Exception) { }
            Tube.Visibility = Visibility.Collapsed;
            Tube.Height = 0;
        }

        private void StopTube()
        {
            _youFailed = _nextWanted = false;
            _mixFor = null;
            _tubeRun++;
            if (_youPlaying || Tube.Visibility == Visibility.Visible) CloseTube();
            ShowNow();
        }

        private async void TubeCommand(bool play)
        {
            _youPaused = !play;
            PlayButton.Content = play ? "\uE769" : "\uE768";
            await Rocka.YouTubePlayer.PlayAsync(Tube, play);
        }

        // ---- holding a row: keep, download, a mix ----

        private void Track_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) Menu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Track_RightTapped(object sender, RightTappedRoutedEventArgs e) { Menu(sender as FrameworkElement); e.Handled = true; }

        private async void Menu(FrameworkElement row)
        {
            Track t = row?.DataContext as Track;
            if (t == null) return;
            List<Track> fav;
            try { fav = await Sources.LoadAsync("guardadas"); }
            catch (Exception ex) { Rocka.Falhas.Tell(Rocka.Falhas.Say(ex), ex); return; }
            bool kept = fav.Any(x => x.Kind == t.Kind && x.Id == t.Id);
            MenuFlyout m = new MenuFlyout();
            Add(m, kept ? Rocka.Lang.L("tirar das guardadas") : Rocka.Lang.L("guardar"), async () =>
            {
                List<Track> now = await Sources.LoadAsync("guardadas");
                now.RemoveAll(x => x.Kind == t.Kind && x.Id == t.Id);
                if (!kept) now.Insert(0, t);
                await Sources.SaveAsync("guardadas", now);
                if (Tabs.SelectedItem == FavTab) LoadFav();
            });
            if (t.Kind == Kind.Archive && !string.IsNullOrEmpty(t.Url))
                Add(m, Rocka.Lang.L("descarregar para ouvir sem rede"), async () =>
                {
                    ArchiveStatus.Text = Rocka.Lang.L("A descarregar...");
                    try
                    {
                        await Sources.DownloadAsync(t, new Progress<double>(p => ArchiveStatus.Text = Rocka.Lang.L("A descarregar... ") + (int)(p * 100) + "%"));
                        ArchiveStatus.Text = Rocka.Lang.L("Guardada em Música > Som. Está em \"minhas\".");
                        _mineLoaded = false;
                    }
                    catch (Exception ex) { ArchiveStatus.Text = Rocka.Lang.L("Não descarreguei: ") + Rocka.Falhas.Say(ex); }
                });
            if (t.Kind == Kind.Episode) EpisodeMenu(m, t);
            if (t.Kind == Kind.Episode || t.Kind == Kind.Local || t.Kind == Kind.Archive && !string.IsNullOrEmpty(t.Url))
                Add(m, Rocka.Lang.L("tocar a seguir"), async () => { StopTube(); await Player.PlayNextAsync(t); });
            if (Tabs.SelectedItem == HomeTab)
                Add(m, Rocka.Lang.L("tirar dos recentes"), async () => { await Escuta.RemoveAsync(t); LoadHome(); });
            if (t.Kind == Kind.YouTube)
                Add(m, Rocka.Lang.L("tocar a mistura desta música"), () => { PlayTube(new List<Track> { t }, t); return Task.FromResult(0); });
            m.ShowAt(row);
        }

        private static void Add(MenuFlyout m, string text, Func<Task> act)
        {
            MenuFlyoutItem i = new MenuFlyoutItem { Text = text };
            i.Click += async (s, e) => { try { await act(); } catch (Exception ex) { Rocka.Falhas.Tell(Rocka.Falhas.Say(ex), ex); } };
            m.Items.Add(i);
        }
    }
}

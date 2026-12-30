using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.System;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Casa
{
    /// <summary>The home over Windows (nextgen/documentation, Fluent Mobile): the hour over a land that follows the day and a sheet with what is used, the Aura on one side, every app on the other, the action center above. Reads what the apps leave; asks nothing of the internet.</summary>
    public sealed partial class MainPage : Page
    {
        private const double Strip = 72;   // the strip above the hour, seen only while the start is pulled down
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) }, _clock = new DispatcherTimer();
        private List<Mosaico> _tiles = new List<Mosaico>(); private HashSet<string> _here = new HashSet<string>(); private bool _reading, _asking; private string _drawn, _apps, _day; private double _from = double.MaxValue, _cell = 84; private const double High = 84;
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        private static ApplicationDataContainer S { get { return ApplicationData.Current.LocalSettings; } }

        public MainPage()
        {
            this.InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Required;
            Ask.PlaceholderText = T("perguntar à Aura", "ask Aura"); Find.PlaceholderText = T("pesquisar ou perguntar", "search or ask"); Ring.Source = Coisas.Imagem("aura"); PullText.Text = T("centro de ações", "action center"); GoOnHead.Text = T("Continuar", "Continue"); YoursHead.Text = T("As tuas apps", "Your apps"); AppsHead.Text = "Apps"; SearchText.Text = T("procurar", "search"); AutomationProperties.SetName(SearchButton, SearchText.Text);
            AutomationProperties.SetName(AuraButton, "Aura"); AutomationProperties.SetName(AgainButton, T("atualizar", "refresh")); AutomationProperties.SetName(Ask, Ask.PlaceholderText); AutomationProperties.SetName(Find, Find.PlaceholderText); AutomationProperties.SetName(AllButton, T("todas as apps", "all apps"));
            _tick.Tick += async (s, e) => await LiveAsync(); _clock.Tick += (s, e) => Horas(); SizeChanged += (s, e) => { Measure(); _drawn = _apps = null; if (_tiles.Count > 0) { Draw(); Apps(); } };
            Centre.Outra = LiveAsync; Centre.Ca = Here; Centre.Mais = () => Frame.Navigate(typeof(RapidasPage));
            Window.Current.VisibilityChanged += async (s, e) => { if (e.Visible) { _unposed = 0; _tick.Start(); Horas(); await RefreshAsync(true); } else { _tick.Stop(); _clock.Stop(); Largar(); Nomear(); Centre.Largar(); await DormirAsync(); } };
            Rocka.Ui.Aparencia.Mudou += () => { Picture(); _drawn = _apps = _day = null; if (_tiles.Count == 0) return; Draw(); Apps(); Centre.Cores(); if (_folder != null) Pasta(_folder); };
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = Windows.Graphics.Display.DisplayOrientations.Portrait;
            Picture(); Measure(); _tick.Start(); Horas(); if (_tiles.Count > 0) Draw(); await RefreshAsync(false);
        }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { Largar(); FecharPasta(); Centre.Largar(); }
        internal Task DormirAsync() { return Centre.DormirAsync(); }

        /// <summary>Back: one step nearer to the start, which is where it ends.</summary>
        internal void Inicio()
        {
            if (Centre.Aberto) Centre.Voltar(); else if (_folder != null) FecharPasta(); else if (_edit != null) Edit(null); else if (Panels.SelectedIndex == 2 && Zoom.Visibility == Visibility.Visible && !Zoom.IsZoomedInViewActive) Zoom.IsZoomedInViewActive = true; else if (Panels.SelectedIndex == 2 && Find.Text.Length > 0) Find.Text = string.Empty;
            else if (Panels.SelectedIndex != 1) Panels.SelectedIndex = 1; else HomeScroll.ChangeView(null, Strip, null);
        }

        /// <summary>Asked for from outside (the Windows button, the Trinco, its icon): the start, whatever was open.</summary>
        internal void AoInicio() { for (int i = 0; i < 4 && Centre.Aberto; i++) Centre.Voltar(); FecharPasta(); if (_edit != null) Edit(null); Panels.SelectedIndex = 1; HomeScroll.ChangeView(null, Strip, null); }

        private void Picture()
        {
            // the land, or the picture chosen for every app: then it is seen whole behind the hour, a little through the sheet, and under its veil where there is only text
            bool photo = Photo; Land.Visibility = photo ? Visibility.Collapsed : Visibility.Visible; if (!photo) Land.Mostrar(Agora); Shade.Visibility = photo ? Visibility.Visible : Visibility.Collapsed; Weekday.Foreground = Named("RkInk"); Today.Foreground = Named(photo ? "RkInk" : "CasaMuted"); Root.Background = photo ? new SolidColorBrush(Windows.UI.Color.FromArgb(70, 0, 0, 0)) : Named("CasaBack"); AuraSide.Background = AppsSide.Background = photo ? Veiled() : null; Tinta();
            SolidColorBrush sheet = (SolidColorBrush)Named("CasaBack"); Windows.UI.Color c = sheet.Color; if (photo) c.A = (byte)(255 * (100 - Vidro * .4) / 100); Sheet.Background = new SolidColorBrush(c);
        }
        /// <summary>The sheet's own colour over the picture where there is only text: strong enough to read on any photo.</summary>
        private static Brush Veiled() { Windows.UI.Color c = ((SolidColorBrush)Named("CasaBack")).Color; c.A = 217; return new SolidColorBrush(c); }
        private void Tinta() { Brush ink = new SolidColorBrush(Photo ? Windows.UI.Colors.White : Paisagem.Tinta(Agora)); Hour.Foreground = Sky.Foreground = Date.Foreground = CentreSign.Foreground = CentreCount.Foreground = PullText.Foreground = ink; }
        private static DateTime Agora
        {
            get
            {
#if DEBUG
                // the pictures of the other parts of the day (hora.txt in the app's folder)
                int h; string f = System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "hora.txt"); if (System.IO.File.Exists(f) && int.TryParse(System.IO.File.ReadAllText(f), out h)) return DateTime.Today.AddHours(h).AddMinutes(DateTime.Now.Minute);
#endif
                return DateTime.Now;
            }
        }
        private int _part = -1;
        /// <summary>The hour, on the minute; the land changes with it.</summary>
        private void Horas()
        {
            DateTime n = Agora; Hour.Text = n.ToString("H:mm", System.Globalization.CultureInfo.InvariantCulture); Date.Text = Dia(); if (!Photo) Land.Mostrar(n); if (_part != Nucleo.Parte(n.Hour)) { _part = Nucleo.Parte(n.Hour); Tinta(); }
            _clock.Interval = TimeSpan.FromSeconds(60.2 - n.Second - n.Millisecond / 1000.0); _clock.Start();
        }
        private void Measure() { _cell = Math.Floor((Math.Min(Math.Max(320, ActualWidth > 0 ? ActualWidth : 360), 520) - 24) / Nucleo.Colunas); }
        internal void Tell(string s) { Say.Text = s ?? string.Empty; SayBox.Visibility = Say.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        private void Say_Tapped(object sender, TappedRoutedEventArgs e) { Tell(null); }

        private async Task RefreshAsync(bool again)
        {
            if (Reading()) { _full |= again; return; }
            try
            {
                if (_tiles.Count == 0)
                {
                    // at once, with what was there the last time; then what is there now
                    Instaladas.Lembradas(); _here = Coisas.Guardadas(); _tiles = Nucleo.Ler(Kept() ?? Nucleo.Primeiros, Coisas.Todas.Select(c => c.Chave).ToList());
                    if (_here.Count > 1) { Draw(); Apps(); }
                    if (App.Simples) Tell(T("A Home fechou-se três vezes seguidas ao abrir. Abriu agora em modo simples, sem os avisos do telemóvel; da próxima vez volta ao normal.", "Home closed three times in a row while opening. It is now in simple mode, without the phone's notifications; next time it is back to normal."));
                }
                await Avisos.LerAsync(); _here = await Coisas.CaAsync(again); await Avisos.ListaAsync(_here); Draw(); Apps();
            }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "refresh"); Tell(Rocka.Falhas.Say(ex)); }
            finally { _reading = false; }
            await AgainAsync();
            // the rest of the phone's apps come after, on their own: the home is already there to be touched
            bool changed = await Instaladas.LerAsync(); if (Instaladas.Faltou && _retries++ < 3) { Instaladas.Faltou = false; _drawn = _apps = _groups = _recent = null; changed = true; } if (changed) { Draw(); Apps(); }
        }
        /// <summary>While it is in front: what the apps left since.</summary>
        private bool _more, _full; private DateTime _since;
        /// <summary>One look at a time; what is asked meanwhile is done at its end. One that Windows never answered does not hold the home for ever.</summary>
        private bool Reading() { if (_reading && (DateTime.UtcNow - _since).TotalSeconds < 40) return _more = true; _reading = true; _more = false; _since = DateTime.UtcNow; return false; }
        private async Task AgainAsync() { if (!_more || !Window.Current.Visible) return; _more = false; if (_full) { _full = false; await RefreshAsync(true); } else await LiveAsync(); }
        private async Task LiveAsync() { if (Reading()) return; try { await Avisos.LerAsync(); await Avisos.ListaAsync(_here); Draw(); } catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "live"); } finally { _reading = false; } await AgainAsync(); }

        private bool Here(string key) { return key[0] == '@' ? Instaladas.Todas.Any(c => c.Chave == key) : _here.Contains(key); }

        // ---- pulled down: the action center ----

        private void Home_Sized(object sender, SizeChangedEventArgs e) { HomeAll.MinHeight = e.NewSize.Height + Strip; HomeScroll.UpdateLayout(); HomeScroll.ChangeView(null, Strip, null, true); }
        private void Home_Touched(object sender, object e) { _from = HomeScroll.VerticalOffset; }
        private void Home_Moved(object sender, ScrollViewerViewChangedEventArgs e)
        {
            // only a finger that began at the top pulls: a throw that ends there stops at the hour
            if (!Centre.Aberto && _from <= Strip + 1 && HomeScroll.VerticalOffset < 12) { _from = double.MaxValue; Centre.Abrir(); }
            if (!e.IsIntermediate) { _from = double.MaxValue; if (HomeScroll.VerticalOffset < Strip) HomeScroll.ChangeView(null, Strip, null, Centre.Aberto); }
        }
        private void Centre_Click(object sender, RoutedEventArgs e) { Centre.Abrir(); }
        private void All_Click(object sender, RoutedEventArgs e) { Panels.SelectedIndex = 2; }

        // ---- the sheet ----

        private void Draw()
        {
            int news = Avisos.Lista.Count; CentreCount.Text = news > 0 ? news.ToString() : string.Empty; CentreCount.Margin = new Thickness(news > 0 ? 8 : 0, 0, 0, 0); AutomationProperties.SetName(CentreButton, T("centro de ações", "action center") + (news > 0 ? ", " + news : string.Empty));
            if (Centre.Aberto) Centre.Desenhar(); Hoje(); Ceu(); foreach (Celula x in _all) Conte(x, Avisos.PorLer(x.De));
            if (_dragging) return;   // nothing moves under a finger
            Continuar();
            // (the picture for the Trinco waits for the last change of all)
            // drawn again only when something in them changed: coming back to the home must not blink
            List<Tuple<Mosaico, Coisa, string[]>> all = _tiles.Where(Seen).Select(m => { Coisa c = m.Pasta ? DaPasta(m) : Coisas.De(m.Chave); return Tuple.Create(m, c, m.Pasta ? TextoDaPasta(m) : new[] { Conta(Avisos.PorLer(c)) }); }).ToList();
            string now = string.Join("|", all.Select(a => a.Item1.Chave + string.Join("/", a.Item3))) + Look + (_edit ?? "."); Retratar(); if (now == _drawn) return; _drawn = now;
            Lay(all);
        }

        private void Ceu() { string[] w = Nucleo.Tempo(Avisos.DaAura(3)); Sky.Text = w == null ? string.Empty : w[0] + ", " + w[1] + (w[2].Length > 0 ? ", " + w[2] + "%" : string.Empty); Sky.Visibility = w == null ? Visibility.Collapsed : Visibility.Visible; AutomationProperties.SetName(HourButton, Hour.Text + ". " + Sky.Text + ". " + Date.Text); }
        private void Hour_Click(object sender, RoutedEventArgs e) { Panels.SelectedIndex = 0; }
        private async void Search_Click(object sender, RoutedEventArgs e) { Panels.SelectedIndex = 2; await Task.Delay(260); if (Panels.SelectedIndex == 2) Find.Focus(FocusState.Programmatic); }   // when the page has come: before, the keyboard would push it aside

        private static string Dia() { return DateTime.Now.ToString(T("dddd, d 'de' MMMM", "dddd, d MMMM"), new System.Globalization.CultureInfo(T("pt-PT", "en-GB"))); }

        /// <summary>An app or a folder on the sheet: touched it opens, held it is put in order.</summary>
        private FrameworkElement Tile(Mosaico m, Coisa c, string[] t)
        {
            Celula x = Uma(c, m.Pasta ? Miniaturas(m) : Desenho(c, 44)); Conte(x, m.Pasta ? m.Dentro.Where(Here).Select(Coisas.De).Sum(a => Avisos.PorLer(a)) : Avisos.PorLer(c)); Button b = x.El; b.IsHitTestVisible = _edit == null; bool held = false;
            b.Click += async (s, e) => { if (held) { held = false; return; } if (m.Pasta) Pasta(m); else await OpenAsync(c); };
            b.Holding += (s, e) => { if (e.HoldingState == Windows.UI.Input.HoldingState.Started) { held = true; Edit(m.Chave); } };
            b.RightTapped += (s, e) => { if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) Arrange(b, m); };
            return b;
        }
        private static bool Photo { get { return !App.Simples && Rocka.Ui.Aparencia.TemImagem(); } }
        /// <summary>How much of the picture is seen through the sheet, 0 to 70, of which less than half is taken (past that the words get lost). Without a picture it is always solid.</summary>
        internal static int Vidro { get { object v = S.Values["vidro"]; return v is int ? Math.Max(0, Math.Min(70, (int)v)) : 40; } set { S.Values["vidro"] = value; } }
        private static string Look { get { return Rocka.Ui.Aparencia.Escuro + Colour.ToString() + (Photo ? Vidro : 0); } }
        private static Windows.UI.Color Colour { get { SolidColorBrush b = Accent as SolidColorBrush; return b == null ? Windows.UI.Colors.Blue : b.Color; } }
        internal static Brush OnAccent { get { Windows.UI.Color c = Colour; return new SolidColorBrush(Nucleo.Claro(c.R, c.G, c.B) ? Windows.UI.Colors.Black : Windows.UI.Colors.White); } }
        private static Brush Accent { get { return (Brush)Application.Current.Resources["SystemControlBackgroundAccentBrush"]; } }
        /// <summary>The brush of the look chosen now. Application.Current.Resources answers with the theme the app started in, and a home stays open for days.</summary>
        internal static Brush Named(string key) { return In(Application.Current.Resources, key) ?? (Brush)Application.Current.Resources[key]; }
        private static Brush In(ResourceDictionary d, string key)
        {
            object t, b;
            if (d.ThemeDictionaries.TryGetValue(Rocka.Ui.Aparencia.Escuro ? "Dark" : "Light", out t) && t is ResourceDictionary && ((ResourceDictionary)t).TryGetValue(key, out b) && b is Brush) return (Brush)b;
            for (int i = d.MergedDictionaries.Count - 1; i >= 0; i--) { Brush f = In(d.MergedDictionaries[i], key); if (f != null) return f; }
            return null;
        }
        private static TextBlock Words(string s, double size, Brush b, FontWeight weight, int lines) { return new TextBlock { Text = s, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Foreground = b, FontWeight = weight, MaxLines = lines, TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis }; }

        private void Arrange(FrameworkElement at, Mosaico m)
        {
            MenuFlyout f = new MenuFlyout(); Action<string, Action> add = (t, what) => { MenuFlyoutItem i = new MenuFlyoutItem { Text = t }; i.Click += (s, e) => { what(); Keep(); }; f.Items.Add(i); };
            add(T("para trás", "move back"), () => Move(m, -1)); add(T("para a frente", "move forward"), () => Move(m, 1)); add(T("para o princípio", "to the top"), () => Nucleo.Mover(_tiles, m.Chave, -_tiles.IndexOf(m)));
            add(m.Pasta ? T("desfazer a pasta", "undo the folder") : T("tirar do início", "remove from home"), () => Fora(m)); f.ShowAt(at);
        }
        // the neighbour that is seen: tiles of apps that are not on the phone keep their place, without counting as a step
        private void Move(Mosaico m, int way) { do { if (!Nucleo.Mover(_tiles, m.Chave, way)) return; } while (_tiles.IndexOf(m) - way is int o && o >= 0 && o < _tiles.Count && !Seen(_tiles[o])); }
        private void Keep()
        {
            // in pieces: one value of the settings holds no more than 8 KB, and the keys of the phone's apps are long
            string s = Nucleo.Escrever(_tiles); int n = 0; for (int i = 0; i < s.Length; i += 3000) S.Values["inicio" + n++] = s.Substring(i, Math.Min(3000, s.Length - i));
            S.Values["inicio"] = n; while (S.Values.Remove("inicio" + n)) n++; Draw();
        }
        private static string Kept() { object n = S.Values["inicio"]; if (!(n is int)) return n as string; string s = string.Empty; for (int i = 0; i < (int)n; i++) s += S.Values["inicio" + i] as string; return s; }

        private async Task OpenAsync(Coisa c) { if (c.Chave == "agora") { Panels.SelectedIndex = 0; return; } Tell(await Coisas.AbrirAsync(c)); if (Panels.SelectedIndex == 2) Recent(); }

        // ---- the Aura's side: the day ----

        private void Hoje()
        {
            Ordens();
            string[] w = Nucleo.Tempo(Avisos.DaAura(3)); string next = Avisos.DaAura(1); Rocka.Resumo news = Avisos.Um("noticias"); if (news != null && (DateTimeOffset.UtcNow - news.Updated).TotalDays > 2) news = null;
            string now = Dia() + (w == null ? "" : string.Join("/", w)) + next + (news == null ? "" : string.Join("/", news.Lines) + Nucleo.Ha(news.Updated, DateTimeOffset.UtcNow)) + _here.Contains("noticias") + _here.Contains("tempo") + _here.Contains("agenda"); if (now == _day) return; _day = now;
            System.Globalization.CultureInfo lang = new System.Globalization.CultureInfo(T("pt-PT", "en-GB")); string day = DateTime.Now.ToString("dddd", lang).Split('-')[0]; Weekday.Text = char.ToUpper(day[0]) + day.Substring(1); Today.Text = DateTime.Now.ToString(T("d 'de' MMMM", "d MMMM"), lang); Day.Children.Clear();
            if (_here.Contains("tempo")) Card(w == null ? T("Abre a Aura uma vez para o tempo aparecer aqui.", "Open Aura once and the weather shows here.") : w[0], w == null ? "" : w[1] + (w[2].Length == 0 ? "" : ", " + w[2] + T("% de probabilidade de chuva", "% chance of rain")), w == null ? "aura" : "tempo", w == null ? 16 : 44);
            Linha n = Nucleo.Partir(next); if (_here.Contains("agenda")) Card(n.Quem.Length == 0 ? T("Nada marcado", "Nothing planned") : n.Que.Length > 0 ? n.Que : n.Quem, n.Que.Length > 0 ? n.Quem : "", "agenda");
            if (!_here.Contains("noticias")) return;
            TextBlock head = Words(T("Notícias", "News") + (news == null ? "" : ", " + (Nucleo.Ha(news.Updated, DateTimeOffset.UtcNow) == "agora" ? T("de agora", "now") : T("há ", "") + Nucleo.Ha(news.Updated, DateTimeOffset.UtcNow) + T("", " ago"))), 15, Named("RkInk"), FontWeights.SemiBold, 1); head.Margin = new Thickness(2, 12, 0, 6); Day.Children.Add(head);
            List<string> lines = news == null ? new List<string>() : news.Lines.Where(x => !string.IsNullOrWhiteSpace(x)).ToList(); foreach (string s in lines) Card(s, "", "noticias");
            if (lines.Count == 0) Card(T("Abre as Notícias para as ler e para os títulos aparecerem aqui.", "Open News to read them and to have the headlines here."), "", "noticias");
        }
        /// <summary>A card: the whole of it is the touch.</summary>
        private void Card(string first, string second, string opens, double size = 16)
        {
            StackPanel p = new StackPanel { Margin = new Thickness(14, 11, 14, 12), VerticalAlignment = VerticalAlignment.Center }; TextBlock a = Words(first, size, Named("RkInk"), size > 30 ? FontWeights.SemiBold : FontWeights.Normal, 3); if (size > 30) a.Margin = new Thickness(0, -8, 0, 0); p.Children.Add(a); if (second.Length > 0) p.Children.Add(Words(second, 15, Named("CasaMuted"), FontWeights.Normal, 2));
            Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = p, MinHeight = 48, Margin = new Thickness(0, 0, 0, 8), Background = Named("CasaCard"), HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(b, first + ". " + second); b.Click += async (s, e) => { Coisa c = Coisas.De(opens); if (c != null) Tell(await Coisas.AbrirAsync(c)); }; Day.Children.Add(b);
        }
        private async void Ask_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            string q = Ask.Text.Trim(); if (e.Key != VirtualKey.Enter || q.Length == 0) return; e.Handled = true; if (_asking) return; _asking = true;
            try { string said = await Coisas.PerguntarAsync(q); if (said.Length == 0) Ask.Text = string.Empty; Tell(said); } finally { _asking = false; }
        }

        // ---- every app, one search ----

        private void Apps()
        {
            string q = Find.Text.Trim(); List<Coisa> l = new List<Coisa>(); Recent();
            foreach (Coisa c in Coisas.Todas) { if (!Here(c.Chave) || (q.Length == 0 && c.Chave.StartsWith("def-", StringComparison.Ordinal))) continue; c.Nota = Nucleo.Nota(c.Nome, c.Outras, q); if (c.Nota > 0) l.Add(c); }
            l = l.OrderByDescending(c => q.Length == 0 ? 0 : c.Nota).ThenBy(c => Nucleo.Simples(c.Nome), StringComparer.Ordinal).ToList(); if (q.Length > 0 && q == _notesFor) l.AddRange(_notes); if (q.Length > 0) l.Add(new Coisa { Chave = "perguntar", Nome = T("perguntar à Aura: “", "ask Aura: “") + q + "”", Endereco = q });
            Vista(); if (q.Length > 0) { Found.ItemsSource = new System.Collections.ObjectModel.ObservableCollection<Coisa>(l); return; }
            l.RemoveAll(c => c.Chave == "agora"); Agrupar(l);   // the now is the top of the start
            // the same list keeps its place: opening an app and coming back does not jump to the top
            string now = string.Join("\n", l.Select(c => c.Chave + c.Nome)); if (now == _apps) return; _apps = now;
            List<Grupo> all = "abcdefghijklmnopqrstuvwxyz#".Select(x => { Grupo g = new Grupo { Letra = x.ToString() }; g.AddRange(l.Where(c => Nucleo.Letra(c.Nome) == x)); g.Forca = g.Count > 0 ? 1 : .35; return g; }).ToList();
            Letters.Source = all; Jump.ItemsSource = Letters.View.CollectionGroups;
        }
        private string _recent; private int _retries;   // a logo that never comes does not make the page again at every return
        private void Recent()
        {
            List<Coisa> l = Coisas.Ultimas().Where(c => Here(c.Chave)).Take(2).ToList(); string now = string.Join(",", l.Select(c => c.Chave)); if (now == _recent) return; _recent = now; Last.Children.Clear();
            foreach (Coisa c in l) { Button b = new Button { Style = (Style)Application.Current.Resources["Cartao"], Content = Desenho(c, 30), Width = 48, Height = 48, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, c.Nome); b.Click += async (s, e) => await OpenAsync(c); Last.Children.Add(b); }
        }
        private void Find_Changed(object sender, TextChangedEventArgs e) { Tell(null); Apps(); NasNotas(Find.Text.Trim()); }
        private async void Find_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // Enter opens the app whose name begins with it; anything else is a question
            if (e.Key != VirtualKey.Enter || Find.Text.Trim().Length == 0) return; e.Handled = true;
            Apps(); IList<Coisa> l = Found.ItemsSource as IList<Coisa>; if (l == null || l.Count == 0) return; await ChosenAsync(l.First().Nota == 3 ? l.First() : l.Last());
        }
        private async void App_Click(object sender, ItemClickEventArgs e) { await ChosenAsync((Coisa)e.ClickedItem); }
        private async Task ChosenAsync(Coisa c) { if (c.Chave == "agora") { await OpenAsync(c); return; } if (_asking) return; _asking = true; try { string said = c.Chave == "perguntar" ? await Coisas.PerguntarAsync(c.Endereco) : c.Chave == "achado" ? await Coisas.AbrirAsync(Coisas.De("notas"), c.Endereco) : await Coisas.AbrirAsync(c); if (said.Length == 0) Find.Text = string.Empty; Tell(said); Recent(); } finally { _asking = false; } }
        private void App_Holding(object sender, HoldingRoutedEventArgs e) { if (e.HoldingState == Windows.UI.Input.HoldingState.Started) Pin(e.OriginalSource as FrameworkElement, null); }
        private void App_Right(object sender, RightTappedRoutedEventArgs e) { if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) Pin(e.OriginalSource as FrameworkElement, null); }
        private void Pin(FrameworkElement at, Action closed)
        {
            Coisa c = at == null ? null : at.DataContext as Coisa; if (c == null || c.Chave == "perguntar" || c.Chave == "achado") return; bool on = _tiles.Any(x => x.Chave == c.Chave || x.Pasta && x.Dentro.Contains(c.Chave));
            MenuFlyout f = new MenuFlyout(); MenuFlyoutItem i = new MenuFlyoutItem { Text = !on ? T("pôr no início", "add to home") : T("tirar do início", "remove from home") }; i.Click += (s, e) => { if (!on) _tiles.Add(new Mosaico { Chave = c.Chave, Tam = 'm' }); else Nucleo.Tirar(_tiles, c.Chave); Keep(); }; f.Items.Add(i);
            MenuFlyoutItem w = new MenuFlyoutItem { Text = T("fixar no ecrã do Windows", "pin to Windows' start") }; w.Click += async (s, e) => Tell(await Coisas.FixarAsync(c)); f.Items.Add(w); if (closed != null) f.Closed += (s, e) => closed(); f.ShowAt(at);
        }

        private void Panels_Changed(object sender, SelectionChangedEventArgs e) { if (SayBox != null) Tell(null); if (_edit != null) Edit(null); if (Panels != null && Panels.SelectedIndex == 0 && Orders != null) { Ordens(); var go = RenovarAsync(false); } }
        private async void Aura_Click(object sender, RoutedEventArgs e) { Tell(await Coisas.PerguntarAsync(null)); }
    }

    /// <summary>The apps of one letter.</summary>
    public sealed class Grupo : List<Coisa> { public string Letra { get; set; } public double Forca { get; set; } }
}

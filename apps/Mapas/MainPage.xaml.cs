using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Data.Json;
using Windows.Devices.Geolocation;
using Windows.Devices.Sensors;
using Windows.Media.SpeechSynthesis;
using Windows.Storage;
using Windows.System;
using Windows.System.Display;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Maps;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;
using Windows.Web.Http;

namespace Mapas
{
    // The map is the phone's own map control. What it draws comes from OpenStreetMap by default (the phone's own online maps may no
    // longer answer), or from the phone's maps, which also work offline once downloaded in Settings. Places are found with Nominatim and
    // routes come from the OSRM servers of OpenStreetMap Germany: all three are free, ask for no key, and are for light personal use.
    // The GPS runs only while the app is open: following, guiding and recording keep the screen on, and stop when the app is closed.
    public sealed partial class MainPage : Page
    {
        private const string Agent = "RockaMapas/1.1 (app pessoal para Windows 10 Mobile)";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly CultureInfo Pt = new CultureInfo("pt-PT");

        private readonly HttpClient _http = new HttpClient();
        private MapIcon _me, _pin;
        private MapPolyline _line, _trackLine;
        private MapPolygon _accuracy;
        private Geopoint _here;
        private Place _place;
        private bool _openTiles, _started;
        private DateTime _lastSearch = DateTime.MinValue;

        // live GPS
        private Geolocator _locator;
        private bool _following;
        private Compass _compass;
        private bool _compassMode;
        private DisplayRequest _awake;
        private bool _awakeHeld;

        // guiding
        private Route _route;
        private Place _dest;
        private double _bestTo = double.MaxValue;
        private string _mode;
        private int _step;
        private bool _farSaid, _nearSaid;
        private int _off;
        private bool _join;
        private DateTime _lastReroute = DateTime.MinValue;
        private bool _rerouting;

        // recording
        private Track _track;

        private string _shareText, _shareTitle;
        private bool _sheetPlaces;

        private void Thanks_Click(object sender, RoutedEventArgs e) { Rocka.Obrigado.Mostrar(); }

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            _http.DefaultRequestHeaders.UserAgent.TryParseAdd(Agent);
            _http.DefaultRequestHeaders.AcceptLanguage.TryParseAdd("pt-PT,pt;q=0.9");
            object kept;
            _openTiles = !(ApplicationData.Current.LocalSettings.Values.TryGetValue("tiles", out kept) && kept is string && (string)kept == "phone");
            ApplyTiles();
            VoiceButton.Label = VoiceOn ? Rocka.Lang.L("voz: ligada") : Rocka.Lang.L("voz: desligada");
            DataTransferManager.GetForCurrentView().DataRequested += OnShare;
            SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) => { if (Back()) a.Handled = true; };
            Map.ActualCameraChanging += (s, a) =>
            {
                if (a.ChangeReason != MapCameraChangeReason.UserInteraction || !_following || _route != null) return;
                _following = false;
                FollowButton.IsChecked = false;
                UpdateAwake();
            };
            _wasOnline = Tiles.Online;
            Tiles.Missed += () => { var again = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { if (_openTiles) ApplyTiles(); }); };
            Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += OnNetwork;
            Loaded += async (s, e) =>
            {
                if (_started) return;
                _started = true;
                try { var load = Store.LoadAsync(); } catch (Exception) { }
                bool shown = false;
                if (_pending != null) { Place p = _pending; _pending = null; try { await ChooseAsync(p, true); shown = true; } catch (Exception) { } }
                if (shown) return;   // the place that came in stays in view
                await Map.TrySetViewAsync(new Geopoint(new BasicGeoposition { Latitude = 39.6, Longitude = -8.0 }), 6.5);   // Portugal, until the phone says where it is
                await LocateAsync(false);
            };
        }

        // ---- opened by a link (geo:) ----

        private Place _pending;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            string link = e.Parameter as string;
            if (!string.IsNullOrEmpty(link)) OpenLink(link);
        }

        // "casa", "trabalho": one of the owner's saved places, by its name (accents and capitals ignored)
        private static async Task<Place> SavedNamedAsync(string name)
        {
            await Store.LoadAsync();
            CompareInfo ci = CultureInfo.InvariantCulture.CompareInfo;
            string n = (name ?? string.Empty).Trim();
            foreach (string lead in new[] { "a ", "o ", "ao ", "à ", "para ", "the " }) if (n.StartsWith(lead, StringComparison.OrdinalIgnoreCase)) { n = n.Substring(lead.Length); break; }
            return Store.Places.FirstOrDefault(x => ci.Compare(x.Name ?? string.Empty, n, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0);
        }

        /// <summary>geo:lat,lon or geo:0,0?q=lat,lon(name) or geo:0,0?q=morada.</summary>
        public async void OpenLink(string link)
        {
            try
            {
                string body = link.Substring(link.IndexOf(':') + 1);
                string query = null;
                int q = body.IndexOf('?');
                if (q >= 0) { query = body.Substring(q + 1); body = body.Substring(0, q); }
                string[] ll = body.Split(';')[0].Split(',');
                double lat = 0, lon = 0;
                if (ll.Length >= 2) { double.TryParse(ll[0], NumberStyles.Float, Inv, out lat); double.TryParse(ll[1], NumberStyles.Float, Inv, out lon); }
                string text = null;
                if (query != null)
                    foreach (string part in query.Split('&'))
                        if (part.StartsWith("q=", StringComparison.OrdinalIgnoreCase)) text = Uri.UnescapeDataString(part.Substring(2).Replace('+', ' '));
                Place p = null;
                if (text != null)
                {
                    // q=lat,lon(name)
                    string name = null;
                    int paren = text.IndexOf('(');
                    if (paren > 0) { name = text.Substring(paren + 1).TrimEnd(')'); text = text.Substring(0, paren); }
                    string[] qp = text.Split(',');
                    double a, b;
                    if (qp.Length == 2 && double.TryParse(qp[0].Trim(), NumberStyles.Float, Inv, out a) && double.TryParse(qp[1].Trim(), NumberStyles.Float, Inv, out b))
                        p = new Place { Name = name ?? Rocka.Lang.L("Ponto partilhado"), Where = Coords(a, b), Lat = a, Lon = b };
                    else if ((p = await SavedNamedAsync(text)) != null) { }
                    else
                    {
                        // an address: searched
                        SearchPanel.Visibility = Visibility.Visible;
                        SearchBox.Text = text;
                        await SearchAsync(text);
                        return;
                    }
                }
                else if (lat != 0 || lon != 0) p = new Place { Name = Rocka.Lang.L("Ponto partilhado"), Where = Coords(lat, lon), Lat = lat, Lon = lon };
                if (p == null && text == null && lat == 0 && lon == 0) { await LocateAsync(true); return; }   // geo:0,0 — "onde estou"
                if (p == null || Math.Abs(p.Lat) > 90 || Math.Abs(p.Lon) > 180) return;
                if (!_started || _route != null) { _pending = p; if (_route != null) Say(Rocka.Lang.L("O lugar recebido abre quando parares a navegação.")); }
                else await ChooseAsync(p, true);
            }
            catch (Exception) { Say(Rocka.Lang.L("Não percebi esse endereço de mapa.")); }
        }

        private static string Coords(double lat, double lon) { return lat.ToString("0.00000", Pt) + " ; " + lon.ToString("0.00000", Pt); }

        private bool Back()
        {
            if (Sheet.Visibility == Visibility.Visible) { Sheet.Visibility = Visibility.Collapsed; return true; }
            if (SearchPanel.Visibility == Visibility.Visible) { SearchPanel.Visibility = Visibility.Collapsed; return true; }
            if (PlaceBar.Visibility == Visibility.Visible && _route == null) { PlaceBar.Visibility = Visibility.Collapsed; return true; }
            return false;
        }

        // ---- what the map is drawn from ----

        private void ApplyTiles()
        {
            Map.TileSources.Clear();
            if (_openTiles)
            {
                Map.TileSources.Add(new MapTileSource(Tiles.Source(Agent)) { Layer = MapTileLayer.BackgroundReplacement, IsFadingEnabled = false });
                Map.Style = MapStyle.None;
            }
            else Map.Style = MapStyle.Road;
            Credit.Visibility = _openTiles ? Visibility.Visible : Visibility.Collapsed;
            TilesButton.Label = _openTiles ? Rocka.Lang.L("usar os mapas do telemóvel") : Rocka.Lang.L("usar o OpenStreetMap");
        }

        private async void Credit_Tapped(object sender, TappedRoutedEventArgs e)
        {
            try { await Rocka.Links.OpenAsync(new Uri("https://www.openstreetmap.org/copyright")); } catch (Exception) { }
        }

        private async void Forget_Click(object sender, RoutedEventArgs e)
        {
            long size = await Task.Run(() => Tiles.Size());
            ContentDialog d = new ContentDialog
            {
                Title = Rocka.Lang.L("Apagar o mapa já visto?"),
                Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = Rocka.Lang.L("As zonas que já viste ficam no telemóvel, para abrirem depressa e quando a rede falha. Ocupam agora") + " " + (size / 1048576.0).ToString("0.0") + " MB." },
                PrimaryButtonText = Rocka.Lang.L("apagar"), SecondaryButtonText = Rocka.Lang.L("cancelar")
            };
            try { if (await d.ShowAsync() != ContentDialogResult.Primary) return; } catch (Exception) { return; }
            await Task.Run(() => Tiles.Clear());
            ApplyTiles();
        }

        // the network came back: the pieces that were missing are asked for again
        private bool _wasOnline = true;

        private void OnNetwork(object sender)
        {
            var ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
            {
                bool now = Tiles.Online;
                if (now && !_wasOnline && _openTiles) ApplyTiles();
                _wasOnline = now;
            });
        }

        private void Tiles_Click(object sender, RoutedEventArgs e)
        {
            _openTiles = !_openTiles;
            ApplicationData.Current.LocalSettings.Values["tiles"] = _openTiles ? "open" : "phone";
            ApplyTiles();
            Say(_openTiles ? Rocka.Lang.L("Mapa do OpenStreetMap: sem internet só mostra as zonas que já viste.") : Rocka.Lang.L("Mapas do telemóvel: funcionam sem internet nas regiões descarregadas em Definições > Sistema > Mapas offline."));
        }

        private async void Offline_Click(object sender, RoutedEventArgs e)
        {
            try { await Launcher.LaunchUriAsync(new Uri("ms-settings:maps")); } catch (Exception) { }
        }

        // ---- messages and voice ----

        private void Say(string text)
        {
            Note.Text = text ?? string.Empty;
            NoteBox.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Note_Tapped(object sender, TappedRoutedEventArgs e) { Say(null); }

        private static bool VoiceOn
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["voice"]; return !(v is bool) || (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["voice"] = value; }
        }

        private void Voice_Click(object sender, RoutedEventArgs e)
        {
            VoiceOn = !VoiceOn;
            VoiceButton.Label = VoiceOn ? Rocka.Lang.L("voz: ligada") : Rocka.Lang.L("voz: desligada");
        }

        private SpeechSynthesizer _synth;

        // spoken offline, in the phone's language when it has that voice
        private async void Speak(string text)
        {
            if (!VoiceOn || string.IsNullOrEmpty(text)) return;
            try
            {
                if (_synth == null)
                {
                    _synth = new SpeechSynthesizer();
                    string lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                    VoiceInformation v = SpeechSynthesizer.AllVoices.FirstOrDefault(x => x.Language.StartsWith(lang, StringComparison.OrdinalIgnoreCase))
                        ?? SpeechSynthesizer.AllVoices.FirstOrDefault(x => x.Language.StartsWith("pt", StringComparison.OrdinalIgnoreCase));
                    if (v != null) _synth.Voice = v;
                }
                SpeechSynthesisStream s = await _synth.SynthesizeTextToStreamAsync(text);
                Voice.SetSource(s, s.ContentType);
            }
            catch (Exception) { }
        }

        // ---- the screen stays on while the GPS is in use ----

        private void UpdateAwake()
        {
            bool want = _following || _route != null || _track != null;
            if (want == _awakeHeld) return;
            try
            {
                if (_awake == null) _awake = new DisplayRequest();
                if (want) _awake.RequestActive(); else _awake.RequestRelease();
                _awakeHeld = want;
            }
            catch (Exception) { }
            bool gps = want;
            if (gps && _locator == null) StartGps();
            else if (!gps && _locator != null) StopGps();
            InfoCard.Visibility = gps ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- where the phone is ----

        private async Task<bool> AllowedAsync(bool asked)
        {
            GeolocationAccessStatus access = await Geolocator.RequestAccessAsync();
            if (access == GeolocationAccessStatus.Allowed) return true;
            if (asked) Say(Rocka.Lang.L("A app não tem acesso à localização. Liga-a em Definições > Privacidade > Localização."));
            return false;
        }

        private async Task LocateAsync(bool asked)
        {
            Busy.Visibility = Visibility.Visible;
            try
            {
                if (!await AllowedAsync(asked)) return;
                Geolocator locator = new Geolocator { DesiredAccuracyInMeters = 50 };
                Geoposition position = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(20));
                ShowMe(position);
                await Map.TrySetViewAsync(_here, Math.Max(Map.ZoomLevel, 15));
            }
            catch (Exception ex)
            {
                if (asked) Say(Geo.Part("Não consegui saber onde estás: ") + Rocka.Falhas.Say(ex));
            }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        private void ShowMe(Geoposition position)
        {
            BasicGeoposition p = position.Coordinate.Point.Position;
            _here = new Geopoint(new BasicGeoposition { Latitude = p.Latitude, Longitude = p.Longitude });
            if (_me == null)
            {
                _me = new MapIcon { Title = Rocka.Lang.L("estás aqui"), ZIndex = 5, CollisionBehaviorDesired = MapElementCollisionBehavior.RemainVisible, NormalizedAnchorPoint = new Windows.Foundation.Point(0.5, 0.5) };
                Map.MapElements.Add(_me);
            }
            _me.Location = _here;
            double acc = position.Coordinate.Accuracy;
            if (acc > 0 && acc < 500)
            {
                if (_accuracy == null)
                {
                    _accuracy = new MapPolygon { FillColor = Color.FromArgb(40, 15, 120, 215), StrokeColor = Color.FromArgb(120, 15, 120, 215), StrokeThickness = 1, ZIndex = 1 };
                    Map.MapElements.Add(_accuracy);
                }
                _accuracy.Path = new Geopath(Geo.Circle(_here.Position, acc));
                _accuracy.Visible = true;
            }
            else if (_accuracy != null) _accuracy.Visible = false;
        }

        private async void Follow_Click(object sender, RoutedEventArgs e)
        {
            bool on = FollowButton.IsChecked == true;
            if (on && !await AllowedAsync(true)) { FollowButton.IsChecked = false; return; }
            _following = on;
            UpdateAwake();
            if (on && _here != null) await Map.TrySetViewAsync(_here, Math.Max(Map.ZoomLevel, 16));
            Say(on ? Rocka.Lang.L("A seguir-te. O ecrã fica ligado enquanto o mapa está aberto.") : null);
        }

        private void StartGps()
        {
            _locator = new Geolocator { DesiredAccuracy = PositionAccuracy.High, MovementThreshold = 2, ReportInterval = 1000 };
            _locator.PositionChanged += OnPosition;
            _locator.StatusChanged += OnStatus;
        }

        private void OnStatus(Geolocator sender, StatusChangedEventArgs a)
        {
            var ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (_locator != sender) return;
                if (a.Status == PositionStatus.Disabled) Say(Rocka.Lang.L("A localização do telemóvel está desligada."));
                else if (a.Status == PositionStatus.NoData || a.Status == PositionStatus.Initializing) InfoText.Text = Rocka.Lang.L("à procura de satélites...");
            });
        }

        private void StopGps()
        {
            if (_locator == null) return;
            _locator.PositionChanged -= OnPosition;
            _locator.StatusChanged -= OnStatus;
            _locator = null;
        }

        private void OnPosition(Geolocator sender, PositionChangedEventArgs args)
        {
            Geoposition p = args.Position;
            var ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => Moved(p));
        }

        private async void Moved(Geoposition p)
        {
            if (_locator == null) return;
            ShowMe(p);
            Geocoordinate c = p.Coordinate;
            double speed = c.Speed.HasValue && !double.IsNaN(c.Speed.Value) ? c.Speed.Value : 0;
            SpeedText.Text = Math.Round(speed * 3.6) + " km/h";
            string alt = c.Point.Position.Altitude != 0 ? Geo.Part("altitude ") + Math.Round(c.Point.Position.Altitude) + " m · " : string.Empty;
            InfoText.Text = alt + "± " + Math.Round(c.Accuracy) + " m" + (_track != null ? " · " + Geo.Part("a gravar ") + Geo.Distance(_track.Metres) : string.Empty);

            if (_track != null) Record(p);
            if (_route != null) Guide(c, speed);

            if (_following || _route != null)
            {
                double? heading = null;
                if (_compassMode) heading = Map.Heading;
                else if (_route != null && speed > 2 && c.Heading.HasValue && !double.IsNaN(c.Heading.Value)) heading = c.Heading.Value;
                await Map.TrySetViewAsync(_here, null, heading, null, _compassMode ? MapAnimationKind.None : MapAnimationKind.Linear);
            }
        }

        // ---- compass ----

        private void Compass_Click(object sender, RoutedEventArgs e)
        {
            if (!_compassMode)
            {
                _compass = Compass.GetDefault();
                if (_compass == null) { Say(Rocka.Lang.L("Este telemóvel não tem bússola.")); return; }
                _compass.ReportInterval = Math.Max(_compass.MinimumReportInterval, 100);
                _compass.ReadingChanged += OnCompass;
                _compassMode = true;
            }
            else
            {
                if (_compass != null) _compass.ReadingChanged -= OnCompass;
                _compass = null;
                _compassMode = false;
                var ignore = Map.TrySetViewAsync(Map.Center, null, 0, null, MapAnimationKind.Default);
            }
            CompassButton.Label = _compassMode ? Rocka.Lang.L("mapa com o norte em cima") : Rocka.Lang.L("rodar o mapa com a bússola");
        }

        private double _lastHeading = -999;

        private void OnCompass(Compass sender, CompassReadingChangedEventArgs args)
        {
            double h = args.Reading.HeadingTrueNorth ?? args.Reading.HeadingMagneticNorth;
            if (Math.Abs(h - _lastHeading) < 3) return;
            _lastHeading = h;
            var ignore = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { if (_compassMode) Map.Heading = h; });
        }

        // ---- finding places ----

        private void Find_Click(object sender, RoutedEventArgs e)
        {
            bool show = SearchPanel.Visibility != Visibility.Visible;
            SearchPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            SearchBox.Focus(FocusState.Programmatic);
            if (SearchBox.Text.Trim().Length == 0) ShowKnown();
        }

        // before anything is typed: where the owner has been looking
        private async void ShowKnown()
        {
            List<Place> known = await Store.KnownAsync(null);
            if (SearchBox.Text.Trim().Length > 0) return;
            Results.ItemsSource = known;
            SearchStatus.Text = known.Count == 0 ? string.Empty : Rocka.Lang.L("guardados e recentes");
        }

        private async void Search_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            await SearchAsync(SearchBox.Text.Trim());
        }

        private async Task SearchAsync(string text)
        {
            if (text.Length < 2) return;
            // the search service asks for no more than one request a second
            if ((DateTime.UtcNow - _lastSearch).TotalSeconds < 1.2) return;
            _lastSearch = DateTime.UtcNow;
            SearchBox.IsEnabled = false; SearchBox.IsEnabled = true;   // puts the keyboard away
            Results.ItemsSource = null;
            SearchStatus.Text = Rocka.Lang.L("a procurar...");
            Busy.Visibility = Visibility.Visible;
            try
            {
                // places near what the map shows come first
                BasicGeoposition c = Map.Center.Position;
                string url = "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=10&accept-language=" + CultureInfo.CurrentUICulture.TwoLetterISOLanguageName + "&q=" + Uri.EscapeDataString(text)
                    + "&viewbox=" + (c.Longitude - 1.5).ToString(Inv) + "," + (c.Latitude + 1.0).ToString(Inv) + "," + (c.Longitude + 1.5).ToString(Inv) + "," + (c.Latitude - 1.0).ToString(Inv);
                JsonArray found = JsonArray.Parse(await Rocka.Prazo.Within(_http.GetStringAsync(new Uri(url)), 25));
                List<Place> places = new List<Place>();
                foreach (IJsonValue v in found)
                {
                    JsonObject o = v.GetObject();
                    string full = o.GetNamedString("display_name", string.Empty);
                    double lat, lon;
                    if (!double.TryParse(o.GetNamedString("lat", string.Empty), NumberStyles.Float, Inv, out lat) || !double.TryParse(o.GetNamedString("lon", string.Empty), NumberStyles.Float, Inv, out lon)) continue;
                    int cut = full.IndexOf(", ", StringComparison.Ordinal);
                    places.Add(new Place { Name = cut > 0 ? full.Substring(0, cut) : full, Where = cut > 0 ? full.Substring(cut + 2) : string.Empty, Lat = lat, Lon = lon });
                }
                Results.ItemsSource = places;
                SearchStatus.Text = places.Count == 0 ? Rocka.Lang.L("Nada encontrado com esse nome.") : string.Empty;
            }
            catch (Exception ex)
            {
                List<Place> known = await Store.KnownAsync(text);
                Results.ItemsSource = known;
                SearchStatus.Text = known.Count > 0 ? Rocka.Lang.L("Sem resposta da internet: só os teus lugares guardados e recentes.") : Geo.Part("A procura falhou: ") + Rocka.Falhas.Say(ex);
            }
            Busy.Visibility = Visibility.Collapsed;
        }

        private async void Result_Click(object sender, ItemClickEventArgs e)
        {
            Place p = e.ClickedItem as Place;
            if (p == null) return;
            SearchPanel.Visibility = Visibility.Collapsed;
            await ChooseAsync(p, true);
            await Store.AddRecentAsync(p);
        }

        // a long touch on the map chooses that point
        private async void Map_Holding(MapControl sender, MapInputEventArgs args)
        {
            if (_route != null) return;
            BasicGeoposition g = args.Location.Position;
            await ChooseAsync(new Place { Name = Rocka.Lang.L("Ponto no mapa"), Where = Coords(g.Latitude, g.Longitude), Lat = g.Latitude, Lon = g.Longitude }, false);
        }

        private async Task ChooseAsync(Place p, bool move)
        {
            _place = p;
            Geopoint point = new Geopoint(new BasicGeoposition { Latitude = p.Lat, Longitude = p.Lon });
            if (_pin == null)
            {
                _pin = new MapIcon { ZIndex = 6, CollisionBehaviorDesired = MapElementCollisionBehavior.RemainVisible, NormalizedAnchorPoint = new Windows.Foundation.Point(0.5, 1.0) };
                Map.MapElements.Add(_pin);
            }
            _pin.Location = point;
            _pin.Title = p.Name;
            RemoveLine();
            PlaceName.Text = p.Name;
            RouteText.Text = p.Where;
            GoButton.Visibility = FarButton.Visibility = Visibility.Collapsed;
            try { await Store.LoadAsync(); } catch (Exception) { }   // the place still shows; the star says what is wrong when it is touched
            StarButton.Content = Store.IsSaved(p) ? "" : "";
            PlaceBar.Visibility = Visibility.Visible;
            if (move) await Map.TrySetViewAsync(point, Math.Max(Map.ZoomLevel, 15));
        }

        // ---- the way there ----

        private void RemoveLine()
        {
            if (_line != null) { Map.MapElements.Remove(_line); _line = null; }
        }

        private async Task<Route> FetchRouteAsync(BasicGeoposition from, Place to, string mode, bool keep)
        {
            // BRouter: free, no key, and still speaks TLS 1.2 (routing.openstreetmap.de became TLS 1.3 only, which the phone cannot open)
            string profile = mode == "foot" ? "hiking-mountain" : mode == "bike" ? "trekking" : "car-fast";
            string url = "https://brouter.de/brouter?lonlats=" + from.Longitude.ToString(Inv) + "," + from.Latitude.ToString(Inv) + "|"
                + to.Lon.ToString(Inv) + "," + to.Lat.ToString(Inv) + "&profile=" + profile + "&alternativeidx=0&format=geojson&timode=2";
            string body = await Rocka.Prazo.Within(_http.GetStringAsync(new Uri(url)), 25);
            JsonObject root;
            if (!JsonObject.TryParse(body, out root)) return null;   // BRouter answers errors as plain text
            Route r = Route.ParseBRouter(root);
            if (r == null || r.Points.Count < 2) return null;
            if (keep) try { await Store.SaveWayAsync(to, mode, r, body); } catch (Exception) { }   // full phone: it still guides now
            return r;
        }

        // with no answer: a way drawn before to the same place, if the phone is on it or close to it
        private async Task<Route> KeptRouteAsync(BasicGeoposition from, Place to, string mode)
        {
            BasicGeoposition end = new BasicGeoposition { Latitude = to.Lat, Longitude = to.Lon };
            foreach (Way w in await Store.WaysListAsync())
            {
                if (w.Mode != mode || Geo.Metres(end, new BasicGeoposition { Latitude = w.To.Lat, Longitude = w.To.Lon }) > 100) continue;
                Route r = await Store.OpenWayAsync(w);
                if (r != null && Geo.ToLine(from, r.Points) < 500) return r;
            }
            return null;
        }

        private void DrawRoute(Route r)
        {
            RemoveLine();
            _line = new MapPolyline { Path = new Geopath(r.Points), StrokeThickness = 6, StrokeColor = Color.FromArgb(230, 15, 120, 215), ZIndex = 3 };
            Map.MapElements.Add(_line);
        }

        internal static string ModeName(string mode) { return mode == "foot" ? Rocka.Lang.L("A pé") : mode == "bike" ? Rocka.Lang.L("De bicicleta") : Rocka.Lang.L("De carro"); }

        private Route _preview;

        private async void Route_Click(object sender, RoutedEventArgs e)
        {
            if (_place == null || _route != null) return;
            string mode = (string)((Button)sender).Tag;
            if (_here == null) await LocateAsync(true);
            if (_here == null) { RouteText.Text = Rocka.Lang.L("Preciso de saber onde estás para traçar o percurso."); return; }
            Busy.Visibility = Visibility.Visible;
            RouteText.Text = Rocka.Lang.L("a traçar o percurso...");
            FarButton.Visibility = Visibility.Collapsed;
            GoButton.Visibility = Visibility.Collapsed;   // or it would start the one drawn before
            _preview = null;
            RemoveLine();
            try
            {
                Place to = _place;
                Route r;
                try { r = await FetchRouteAsync(_here.Position, to, mode, true); }
                catch (Exception) { r = await KeptRouteAsync(_here.Position, to, mode); if (r == null) throw; }
                if (_place != to || _route != null) return;   // another place was chosen meanwhile
                if (r == null) { RouteText.Text = Rocka.Lang.L("Não há percurso até lá assim."); return; }
                _preview = r;
                _mode = mode;
                DrawRoute(r);
                RouteText.Text = ModeName(mode) + ": " + Geo.Distance(r.Distance) + " · " + Geo.Duration(r.Duration) + (mode == "car" ? Geo.Part(" (sem contar com o trânsito)") : string.Empty) + (r.Kept ? "\n" + Rocka.Lang.L("Sem internet: caminho guardado de outra vez.") : string.Empty);
                GoButton.Visibility = Visibility.Visible;
                GeoboundingBox box = GeoboundingBox.TryCompute(r.Points);
                if (box != null) await Map.TrySetViewBoundsAsync(box, new Thickness(30, 40, 30, 220), MapAnimationKind.Default);
            }
            catch (Exception ex)
            {
                if (_place == null || _route != null) return;
                bool refused = unchecked((uint)ex.HResult) == 0x80190190;   // BRouter gives up on what takes it long: some 400 km in a straight line, less when it is busy
                double metres = Geo.Metres(_here.Position, new BasicGeoposition { Latitude = _place.Lat, Longitude = _place.Lon });
                if (refused && metres > 200000)
                {
                    _farMode = mode;
                    RouteText.Text = Rocka.Lang.L("É longe demais para o serviço de percursos desta app. O Metro mostra o caminho no site do OpenStreetMap, sem indicações por voz.");
                    FarButton.Visibility = Visibility.Visible;
                }
                else RouteText.Text = refused ? Rocka.Lang.L("O serviço de percursos está ocupado. Tenta outra vez daqui a um minuto.") : Geo.Part("O percurso falhou: ") + Rocka.Falhas.Say(ex);
            }
            finally { Busy.Visibility = Visibility.Collapsed; }
        }

        private string _farMode;

        private async void Far_Click(object sender, RoutedEventArgs e)
        {
            if (_place == null || _here == null) return;
            BasicGeoposition a = _here.Position;
            string engine = _farMode == "foot" ? "fossgis_osrm_foot" : _farMode == "bike" ? "fossgis_osrm_bike" : "fossgis_osrm_car";
            string route = a.Latitude.ToString("0.#####", Inv) + "," + a.Longitude.ToString("0.#####", Inv) + ";" + _place.Lat.ToString("0.#####", Inv) + "," + _place.Lon.ToString("0.#####", Inv);
            try { await Rocka.Links.OpenAsync(new Uri("https://www.openstreetmap.org/directions?engine=" + engine + "&route=" + Uri.EscapeDataString(route))); } catch (Exception) { }
        }

        // ---- guiding, turn by turn ----

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            if (_preview == null || !await AllowedAsync(true)) return;
            _dest = _place;
            StartGuide(_preview);
            PlaceBar.Visibility = Visibility.Collapsed;
            NavBar.Visibility = Visibility.Visible;
            NavCard.Visibility = Visibility.Visible;
            Bar.Visibility = Visibility.Collapsed;
            UpdateAwake();
            if (_here != null) await Map.TrySetViewAsync(_here, 17);
            if (_route != null && _route.Steps.Count > 0) Speak(_route.Steps[_route.Kept && _here != null ? _step : 0].Text);
        }

        private void StartGuide(Route r)
        {
            _route = r;
            _dest = _dest ?? _place;
            _bestTo = double.MaxValue;
            _step = r.Kept && _here != null ? r.StepFrom(_here.Position) : r.Steps.Count > 1 ? 1 : 0;
            _farSaid = _nearSaid = false;
            _off = 0;
            _join = true;
            ShowStep(double.NaN);
        }

        private void ShowStep(double metres)
        {
            if (_route == null || _step >= _route.Steps.Count) return;
            Step s = _route.Steps[_step];
            NavGlyph.Text = s.Glyph;
            NavText.Text = s.Text;
            NavIn.Text = double.IsNaN(metres) ? string.Empty : Geo.Distance(metres);
        }

        private void Guide(Geocoordinate c, double speed)
        {
            if (_route == null || _step >= _route.Steps.Count) return;
            BasicGeoposition here = c.Point.Position;
            // a way kept from another day may be joined anywhere: the manoeuvre is found from where the phone really is
            bool on = c.Accuracy < 60 && Geo.ToLine(here, _route.Points) < 60;
            if (_route.Kept && on && _join)
            {
                _join = false;
                int from = _route.StepFrom(here);
                if (from != _step) { _step = from; _bestTo = double.MaxValue; _farSaid = _nearSaid = false; Speak(_route.Steps[_step].Text); }
            }
            Step s = _route.Steps[_step];
            double to = Geo.Metres(here, s.At);
            bool car = _mode == "car";

            bool arrive = s.Type == "arrive";
            if (!_farSaid && to < (car ? 400 : 120) && to > (car ? 80 : 35))
            {
                _farSaid = true;
                Speak(arrive ? Geo.Part("O destino fica a ") + Geo.Distance(Math.Round(to / 50) * 50) : Geo.Part("Daqui a ") + Geo.Distance(Math.Round(to / 50) * 50) + ", " + LowerFirst(s.Text));
            }
            if (!_nearSaid && !arrive && to < (car ? 50 : 20))
            {
                _nearSaid = true;
                Speak(s.Text);
            }
            // passed: close enough, or it was near and is now getting further, or the next manoeuvre is already closer (a missed fix)
            bool next = _step + 1 < _route.Steps.Count && Geo.Metres(here, _route.Steps[_step + 1].At) < to;
            bool away = _bestTo < (car ? 60 : 30) && to > _bestTo + 15;
            _bestTo = Math.Min(_bestTo, to);
            if (to < (car ? 25 : 12) || away || next)
            {
                if (arrive) { StopGuide(Rocka.Lang.L("Chegaste ao destino.")); return; }
                _step++;
                _bestTo = double.MaxValue;
                _farSaid = _nearSaid = false;
                if (_step >= _route.Steps.Count) { StopGuide(Rocka.Lang.L("Chegaste ao destino.")); return; }
                s = _route.Steps[_step];
                to = Geo.Metres(here, s.At);
            }
            ShowStep(to);

            double left = to;
            for (int k = _step; k < _route.Steps.Count; k++) left += _route.Steps[k].Distance;
            double pace = _route.Duration > 0 ? _route.Distance / _route.Duration : 10;
            NavLeft.Text = Geo.Distance(left) + " · " + Geo.Duration(left / pace);
            NavEta.Text = Geo.Part("chegada às ") + DateTime.Now.AddSeconds(left / pace).ToString("HH:mm");

            // away from the line three times in a row: a new way from here (at most every 15 s)
            if (c.Accuracy < 40 && Geo.ToLine(here, _route.Points) > (car ? 60 : 40)) _off++; else _off = 0;
            if (_off >= 3) _join = true;
            if (_off >= 3 && !_rerouting && (DateTime.UtcNow - _lastReroute).TotalSeconds > 15) Reroute(here);
        }

        private static string LowerFirst(string s) { return string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1); }

        private async void Reroute(BasicGeoposition from)
        {
            _rerouting = true;
            _lastReroute = DateTime.UtcNow;
            _off = 0;
            try
            {
                Place to = _dest;
                if (to == null) return;
                Route r = await FetchRouteAsync(from, to, _mode, false);
                if (r != null && _route != null)
                {
                    DrawRoute(r);
                    StartGuide(r);
                    Speak(Rocka.Lang.L("A recalcular o percurso."));
                }
            }
            catch (Exception) { if (_route != null) Say(Rocka.Lang.L("Estás fora do caminho e não há internet para traçar outro: segue a linha azul.")); }
            _rerouting = false;
        }

        private void StopNav_Click(object sender, RoutedEventArgs e) { StopGuide(null); }

        private void StopGuide(string message)
        {
            _route = null;
            _dest = null;
            NavBar.Visibility = Visibility.Collapsed;
            NavCard.Visibility = Visibility.Collapsed;
            Bar.Visibility = Visibility.Visible;
            if (_place != null) PlaceBar.Visibility = Visibility.Visible;
            if (message != null) { Say(message); Speak(message); }
            var ignore = Map.TrySetViewAsync(Map.Center, null, 0, null, MapAnimationKind.Default);
            UpdateAwake();
            if (_pending != null) { Place p = _pending; _pending = null; var open = ChooseAsync(p, true); }
        }

        // ---- saved places ----

        private async void Star_Click(object sender, RoutedEventArgs e)
        {
            try { await StarAsync(); }
            catch (Exception ex) { Say(Rocka.Falhas.Say(ex)); }
        }

        private async Task StarAsync()
        {
            if (_place == null) return;
            await Store.LoadAsync();
            Place saved = Store.Places.FirstOrDefault(x => Math.Abs(x.Lat - _place.Lat) < 1e-5 && Math.Abs(x.Lon - _place.Lon) < 1e-5);
            if (saved != null)
            {
                Store.Places.Remove(saved);
                await Store.SavePlacesAsync();
                StarButton.Content = "";
                Say(Rocka.Lang.L("Lugar retirado."));
                return;
            }
            TextBox name = new TextBox { Text = _place.Name ?? string.Empty, PlaceholderText = Rocka.Lang.L("nome (casa, trabalho...)") };
            ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("Guardar lugar"), Content = name, PrimaryButtonText = Rocka.Lang.L("guardar"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            Store.Places.Insert(0, new Place { Name = string.IsNullOrWhiteSpace(name.Text) ? _place.Name : name.Text.Trim(), Where = _place.Where, Lat = _place.Lat, Lon = _place.Lon });
            await Store.SavePlacesAsync();
            StarButton.Content = "";
            Say(Rocka.Lang.L("Lugar guardado."));
        }

        private async void Places_Click(object sender, RoutedEventArgs e)
        {
            try { await Store.LoadAsync(); }
            catch (Exception ex) { Say(Rocka.Falhas.Say(ex)); return; }
            _sheetPlaces = true;
            SheetTitle.Text = Rocka.Lang.L("lugares");
            SheetHint.Text = Store.Places.Count == 0 ? Rocka.Lang.L("Ainda não guardaste lugares. Escolhe um sítio e toca na estrela.") : Rocka.Lang.L("Toca para ver no mapa; mantém premido para apagar.");
            foreach (Place p in Store.Places) p.Far = _here == null ? string.Empty : Geo.Part("a ") + Geo.Distance(Geo.Metres(_here.Position, new BasicGeoposition { Latitude = p.Lat, Longitude = p.Lon }));
            SheetList.ItemsSource = null;
            SheetList.ItemsSource = Store.Places.ToList();
            Sheet.Visibility = Visibility.Visible;
        }

        private async void SheetItem_Click(object sender, ItemClickEventArgs e)
        {
            Sheet.Visibility = Visibility.Collapsed;
            Place p = e.ClickedItem as Place;
            if (p != null) { await ChooseAsync(p, true); return; }
            Track t = e.ClickedItem as Track;
            if (t != null) { ShowTrack(t); return; }
            Way w = e.ClickedItem as Way;
            if (w != null) try { await OpenWayAsync(w); } catch (Exception ex) { Say(Rocka.Falhas.Say(ex)); }
        }

        private void SheetItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            FrameworkElement at = sender as FrameworkElement;
            object item = at?.DataContext;
            MenuFlyout m = new MenuFlyout();
            if (item is Track)
            {
                Track t = (Track)item;
                MenuFlyoutItem gpx = new MenuFlyoutItem { Text = Rocka.Lang.L("exportar GPX para Transferências") };
                gpx.Click += async (s, a) =>
                {
                    try { Say(Geo.Part("Guardado em Transferências: ") + await Store.ExportGpxAsync(t)); }
                    catch (Exception ex) { Say(Geo.Part("Não exportei: ") + Rocka.Falhas.Say(ex)); }
                };
                m.Items.Add(gpx);
            }
            MenuFlyoutItem del = new MenuFlyoutItem { Text = Rocka.Lang.L("apagar") };
            del.Click += async (s, a) =>
            {
                try
                {
                    if (item is Place) { Store.Places.Remove((Place)item); await Store.SavePlacesAsync(); Places_Click(null, null); }
                    else if (item is Way) { await Store.DeleteWayAsync((Way)item); Ways_Click(null, null); }
                    else if (item is Track) { await Store.DeleteTrackAsync((Track)item); Tracks_Click(null, null); }
                }
                catch (Exception ex) { Say(Rocka.Falhas.Say(ex)); }
            };
            m.Items.Add(del);
            if (at != null) m.ShowAt(at);
        }

        // ---- sharing (only on a touch) ----

        private void SharePlace_Click(object sender, RoutedEventArgs e)
        {
            if (_place == null) return;
            Share(_place.Name, _place.Lat, _place.Lon);
        }

        private async void ShareMe_Click(object sender, RoutedEventArgs e)
        {
            if (_here == null) await LocateAsync(true);
            if (_here != null) Share(Rocka.Lang.L("Estou aqui"), _here.Position.Latitude, _here.Position.Longitude);
        }

        private void Share(string title, double lat, double lon)
        {
            string la = lat.ToString("0.00000", Inv), lo = lon.ToString("0.00000", Inv);
            _shareTitle = title;
            _shareText = title + ": https://www.openstreetmap.org/?mlat=" + la + "&mlon=" + lo + "#map=17/" + la + "/" + lo;
            DataTransferManager.ShowShareUI();
        }

        private void OnShare(DataTransferManager sender, DataRequestedEventArgs e)
        {
            if (_shareText == null) return;
            e.Request.Data.Properties.Title = _shareTitle ?? "Mapas";
            e.Request.Data.SetText(_shareText);
        }

        // ---- recording a track ----

        private async void Record_Click(object sender, RoutedEventArgs e)
        {
            if (RecordButton.IsChecked == true)
            {
                if (!await AllowedAsync(true)) { RecordButton.IsChecked = false; return; }
                _track = new Track { Start = DateTime.UtcNow.Ticks };
                if (_trackLine != null) Map.MapElements.Remove(_trackLine);
                _trackLine = null;
                UpdateAwake();
                Say(Rocka.Lang.L("A gravar o percurso. Mantém a app aberta: fechada, a gravação para."));
                return;
            }
            Track t = _track;
            _track = null;
            UpdateAwake();
            if (t == null || t.Points.Count < 2) { Say(Rocka.Lang.L("Percurso demasiado curto: não foi guardado.")); return; }
            t.Seconds = (t.Points[t.Points.Count - 1].Ticks - t.Points[0].Ticks) / (double)TimeSpan.TicksPerSecond;
            try { await Store.SaveTrackAsync(t); Say(Geo.Part("Percurso guardado: ") + t.Where); }
            catch (Exception ex) { Say(Geo.Part("Não guardei o percurso: ") + Rocka.Falhas.Say(ex)); }
        }

        private void Record(Geoposition p)
        {
            Geocoordinate c = p.Coordinate;
            if (c.Accuracy > 50) return;
            TrackPoint now = new TrackPoint { Lat = c.Point.Position.Latitude, Lon = c.Point.Position.Longitude, Alt = c.Point.Position.Altitude, Ticks = DateTime.UtcNow.Ticks };
            if (_track.Points.Count > 0)
            {
                double step = Geo.Metres(_track.Points[_track.Points.Count - 1].Pos, now.Pos);
                if (step < 5) return;
                _track.Metres += step;
            }
            _track.Points.Add(now);
            if (_track.Points.Count < 2) return;
            if (_trackLine == null)
            {
                _trackLine = new MapPolyline { StrokeThickness = 4, StrokeColor = Color.FromArgb(230, 220, 60, 40), ZIndex = 2 };
                Map.MapElements.Add(_trackLine);
            }
            if (_track.Points.Count % 5 == 0 || _track.Points.Count < 10) _trackLine.Path = new Geopath(_track.Points.Select(x => x.Pos));
        }

        private async void Tracks_Click(object sender, RoutedEventArgs e)
        {
            _sheetPlaces = false;
            SheetTitle.Text = Rocka.Lang.L("percursos");
            List<Track> list = await Store.TracksListAsync();
            SheetHint.Text = list.Count == 0 ? Rocka.Lang.L("Ainda não gravaste percursos. Toca em «gravar» na barra.") : Rocka.Lang.L("Toca para ver no mapa; mantém premido para exportar ou apagar.");
            SheetList.ItemsSource = list;
            Sheet.Visibility = Visibility.Visible;
        }

        private async void Ways_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _sheetPlaces = false;
                List<Way> list = await Store.WaysListAsync();
                SheetTitle.Text = Rocka.Lang.L("caminhos");
                SheetHint.Text = list.Count == 0 ? Rocka.Lang.L("Cada caminho que traças fica aqui, para seguires sem internet.") : Rocka.Lang.L("Os últimos caminhos que traçaste: guiam-te sem internet. Mantém premido para apagar.");
                SheetList.ItemsSource = list;
                Sheet.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { Say(Rocka.Falhas.Say(ex)); }
        }

        private async Task OpenWayAsync(Way w)
        {
            if (_route != null) return;
            Route r = await Store.OpenWayAsync(w);
            if (r == null) { Say(Rocka.Lang.L("Este caminho não se deixa ler: traça-o outra vez.")); return; }
            await ChooseAsync(w.To, false);
            _preview = r;
            _mode = w.Mode;
            DrawRoute(r);
            RouteText.Text = w.Where + "\n" + Rocka.Lang.L("guardado a") + " " + w.Far;
            GoButton.Visibility = Visibility.Visible;
            GeoboundingBox box = GeoboundingBox.TryCompute(r.Points);
            if (box != null) await Map.TrySetViewBoundsAsync(box, new Thickness(30, 40, 30, 220), MapAnimationKind.Default);
        }

        private async void ShowTrack(Track t)
        {
            if (t.Points.Count < 2) return;
            if (_trackLine != null) Map.MapElements.Remove(_trackLine);
            _trackLine = new MapPolyline { StrokeThickness = 4, StrokeColor = Color.FromArgb(230, 220, 60, 40), ZIndex = 2, Path = new Geopath(t.Points.Select(x => x.Pos)) };
            Map.MapElements.Add(_trackLine);
            Say(t.Name + " · " + t.Where);
            GeoboundingBox box = GeoboundingBox.TryCompute(t.Points.Select(x => x.Pos));
            if (box != null) await Map.TrySetViewBoundsAsync(box, new Thickness(30), MapAnimationKind.Default);
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (_route != null) StopGuide(null);
            RemoveLine();
            if (_pin != null) { Map.MapElements.Remove(_pin); _pin = null; }
            if (_trackLine != null && _track == null) { Map.MapElements.Remove(_trackLine); _trackLine = null; }
            _place = null;
            _preview = null;
            PlaceBar.Visibility = Visibility.Collapsed;
            SearchPanel.Visibility = Visibility.Collapsed;
            Say(null);
        }
    }
}

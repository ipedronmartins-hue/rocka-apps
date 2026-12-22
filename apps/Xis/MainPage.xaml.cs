using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Xis
{
    // The hub: "para ti" (X's own choice), "em alta" (what is trending and its most liked posts), "a seguir" (the people followed, newest
    // first), the notifications, and the owner. Each panel asks X the first time it is reached; the two timelines open with what was kept.
    public sealed partial class MainPage : Page
    {
        public const int ForYou = 0, Trends = 1, Following = 2, Alerts = 3, Me = 4;

        private readonly Feed _following = new Feed("following-v2", c => XApi.FollowingAsync(c));
        private readonly Feed _forYou = new Feed("foryou-v2", c => XApi.ForYouAsync(c));
        private readonly Feed _top = new Feed(null, c => XApi.TopAsync(c)) { Whole = true };   // not kept: these are other people's, and go stale in hours
        private readonly Rocka.Ui.Panorama _hub;

        public MainPage()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;   // back from a post keeps the place in the list
            FollowingList.ItemsSource = _following.Items;
            ForYouList.ItemsSource = _forYou.Items;
            TopList.ItemsSource = _top.Items;
            foreach (Feed f in new[] { _following, _forYou, _top })
            {
                f.Busy = b =>
                {
                    Busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed;
                    if (!b && f == _top) TopHead.Text = Rocka.Lang.L(f.Items.Count > 0 ? "as mais gostadas das tuas listas" : "Nada para mostrar.");
                };
                f.Failed = Failed;
            }
            _hub = new Rocka.Ui.Panorama(Pano, Sky, BigTitle, TitleBar, "ms-appx:///Assets/Hub.jpg", ForYouPanel, TrendsPanel, FollowingPanel, AlertsPanel, MePanel)
            {
                Arrived = Arrive, Resized = DrawTrends, TitleShown = s => PaintBell(), Trace = s => XApi.Log(s)
            };
            _hub.Watch(ForYouList);
            _hub.Watch(TopList);
            _hub.Watch(FollowingList);
            _hub.Watch(AlertList);
        }

        private bool _first = true;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            TweetView.Say = Say;
            App.BackHandler = () => _hub.Back();
            XApi.Restore();
            if (_first)
            {
                _first = false;
                // the timeline read last time (as the phone app remembers it); "para ti" the first time
                object tab = Windows.Storage.ApplicationData.Current.LocalSettings.Values["tab"];
                if (tab is int && (int)tab == 1) _hub.StartAt(Following, true);
                HookReturn();
            }
            else if (e.NavigationMode == NavigationMode.New) StartOver();   // signed in again, maybe with another account: nothing of the last one stays
            if (App.StartPanel >= 0) { if (App.StartPanel == Alerts) _alertsAt = DateTime.MinValue; _hub.StartAt(App.StartPanel, false); App.StartPanel = -1; }
            ShowBell();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) { App.BackHandler = null; }

        private int _account;   // an answer asked by the account that left is thrown away

        private void StartOver()
        {
            _account++;
            _trendsBusy = _alertsBusy = false;
            BellBadge.Tag = null;
            foreach (Feed f in new[] { _following, _forYou, _top }) f.Reset();
            TrendTiles.Children.Clear();
            _trends.Clear();
            _allTrends = false;
            _trendsAt = _trendsTried = _alertsAt = DateTime.MinValue;
            AlertList.ItemsSource = null;
            AlertsNote.Text = MeName.Text = MeHandle.Text = string.Empty;
            MeFace.Source = null;
            MeNumbers.Visibility = Visibility.Collapsed;
            _meLoaded = false;
            _hub.StartAt(ForYou, true);
        }

        /// <summary>A toast touched while the page is in sight.</summary>
        public void ShowPanel(int panel)
        {
            if (panel == Alerts) _alertsAt = DateTime.MinValue;
            _hub.Show(panel);
        }

        // ---- the panels ----

        private Feed Current { get { return _hub.Panel == ForYou ? _forYou : _hub.Panel == Following ? _following : _hub.Panel == Trends ? _top : null; } }
        private ListView CurrentList { get { return _hub.Panel == ForYou ? ForYouList : _hub.Panel == Following ? FollowingList : _hub.Panel == Trends ? TopList : _hub.Panel == Alerts ? AlertList : null; } }

        private async void Arrive(int panel)
        {
            if (panel == ForYou || panel == Following)
                try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["tab"] = panel == Following ? 1 : 0; } catch (Exception) { }
            if (panel == Trends) LoadTrends(false);
            else if (panel == Alerts) LoadAlerts();
            else if (panel == Me) LoadMe();
            Feed f = Current;
            if (f != null) await f.StartAsync();
        }

        private static DateTime _hiddenAt = DateTime.MinValue;

        // back after a quarter of an hour or more: the list in view is renewed without the bar (a shorter trip keeps the place read)
        private void HookReturn()
        {
            Window.Current.VisibilityChanged += async (s, e) =>
            {
                if (!e.Visible) { _hiddenAt = DateTime.UtcNow; return; }
                if (_hiddenAt == DateTime.MinValue || (DateTime.UtcNow - _hiddenAt).TotalMinutes < 15 || !(Frame != null && Frame.Content == this)) return;
                _hiddenAt = DateTime.MinValue;
                Feed f = Current;
                try { if (f != null) await f.RefreshAsync(false); } catch (Exception) { }
            };
        }

        private void PanelTitle_Tapped(object sender, TappedRoutedEventArgs e) { ScrollTop(); }

        private void ScrollTop()
        {
            ListView list = CurrentList;
            ScrollViewer v = list != null ? Rocka.Ui.Panorama.Find<ScrollViewer>(list) : null;
            if (v != null) v.ChangeView(null, 0, null);
            _hub.ShowTitle(true);
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Say(null);
            ScrollTop();
            if (_hub.Panel == Trends) LoadTrends(true);
            else if (_hub.Panel == Alerts) { _alertsAt = DateTime.MinValue; LoadAlerts(); }
            else if (_hub.Panel == Me) { _meLoaded = false; LoadMe(); }
            Feed f = Current;
            if (f != null) await f.RefreshAsync(true);
        }

        // the last rows coming on screen ask for the next page
        private async void List_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            Feed f = sender == ForYouList ? _forYou : sender == TopList ? _top : _following;
            if (!args.InRecycleQueue && args.ItemIndex >= f.Items.Count - 5) await f.MoreAsync();
        }

        // ---- what is trending ----

        private static readonly Brush Deep = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x17, 0x3A, 0x63));
        private DateTime _trendsAt = DateTime.MinValue, _trendsTried = DateTime.MinValue;
        private bool _trendsBusy, _allTrends;
        private List<Trend> _trends = new List<Trend>();

        private async void LoadTrends(bool asked)
        {
            if (_trendsBusy || (!asked && (DateTime.UtcNow - _trendsAt).TotalMinutes < 15)) return;
            if (!asked && (DateTime.UtcNow - _trendsTried).TotalMinutes < 3) return;   // it has just failed
            _trendsTried = DateTime.UtcNow;
            _trendsBusy = true;
            int account = _account;
            TrendsNote.Visibility = Visibility.Collapsed;
            try
            {
                List<Trend> list = await XApi.TrendsAsync();
                if (account != _account) return;
                _trends = list;
                _trendsAt = DateTime.UtcNow;
                DrawTrends();
                if (_trends.Count == 0) NoTrends(Rocka.Lang.L("O X não deu os temas do momento."));
            }
            catch (Exception) when (account != _account) { }
            catch (XException ex) { if (ex.NeedsLogin) { App.ToLogin(); return; } NoTrends(Rocka.Lang.L("Os temas não vieram: ") + ex.Message); }
            catch (Exception ex) { NoTrends(Rocka.Lang.L("Os temas não vieram: ") + Rocka.Falhas.Say(ex)); }
            finally { if (account == _account) _trendsBusy = false; }
        }

        private void NoTrends(string why)
        {
            TrendsNote.Text = why;
            TrendsNote.Visibility = Visibility.Visible;
        }

        // the first one wide, the others two by two
        private void DrawTrends()
        {
            double w = Rocka.Ui.Panorama.ColumnWidth, cell = Math.Floor((w + 6) / 2), side = cell - 6;
            TrendTiles.ItemWidth = cell;
            TrendTiles.ItemHeight = 112;
            TrendTiles.Children.Clear();
            int shown = _allTrends ? _trends.Count : Math.Min(5, _trends.Count);
            for (int i = 0; i < shown; i++)
            {
                Trend t = _trends[i];
                Button tile = Rocka.Ui.HubTiles.Words(null, i == 0 ? cell * 2 - 6 : side, 106, t.Name, t.Line, i == 0 ? 34 : 22, i % 4 == 0 ? (Brush)Application.Current.Resources["BrandDeep"] : Deep, i == 0 ? 1 : 2);
                if (i == 0) Rocka.Ui.HubTiles.Span(tile, 2, 1);
                tile.Click += (s, e) => Frame.Navigate(typeof(SearchPage), t);
                TrendTiles.Children.Add(tile);
            }
            MoreTrends.Visibility = shown < _trends.Count ? Visibility.Visible : Visibility.Collapsed;
        }

        private void MoreTrends_Click(object sender, RoutedEventArgs e) { _allTrends = true; DrawTrends(); }

        // ---- notifications: who did what. A touch opens the post it is about here; anything else opens in our browser ----

        private DateTime _alertsAt = DateTime.MinValue;
        private bool _alertsBusy;

        private async void LoadAlerts()
        {
            bool news = BellBadge.Tag != null;
            BellBadge.Tag = null;
            PaintBell();
            if (_alertsBusy || (!news && (DateTime.UtcNow - _alertsAt).TotalMinutes < 10)) return;   // back from a post, the place in the list stays
            _alertsBusy = true;
            int account = _account;
            Busy.Visibility = Visibility.Visible;
            AlertsNote.Text = string.Empty;
            try
            {
                List<Notif> list = await XApi.NotificationsAsync();
                if (account != _account) return;
                AlertList.ItemsSource = list;
                _alertsAt = DateTime.UtcNow;
                if (list.Count == 0) AlertsNote.Text = Rocka.Lang.L("Sem notificações.");
                XNotify.MarkSeen();
            }
            catch (Exception) when (account != _account) { }
            catch (XException ex) { if (ex.NeedsLogin) { App.ToLogin(); return; } AlertsFailed(ex.Message); }
            catch (Exception ex) { AlertsFailed(Rocka.Lang.L("Não carregou: ") + Rocka.Falhas.Say(ex)); }
            finally { if (account == _account) _alertsBusy = false; Busy.Visibility = Visibility.Collapsed; }
        }

        // over a list already there the reason goes in the strip at the foot, not on top of the rows
        private void AlertsFailed(string why)
        {
            if (AlertList.Items.Count == 0) AlertsNote.Text = why; else Say(why);
        }

        private async void Alert_ItemClick(object sender, ItemClickEventArgs e)
        {
            Notif n = e.ClickedItem as Notif;
            if (n == null) return;
            if (!string.IsNullOrEmpty(n.TweetId)) { Frame.Navigate(typeof(TweetPage), new TweetArgs { Id = n.TweetId }); return; }
            Uri u;
            if (!string.IsNullOrEmpty(n.Url) && Uri.TryCreate(n.Url.StartsWith("/", StringComparison.Ordinal) ? "https://x.com" + n.Url : n.Url, UriKind.Absolute, out u))
            {
                // a person's page: their posts, here; otherwise our browser
                if (u.Host.EndsWith("x.com", StringComparison.Ordinal) && u.Segments.Length == 2 && !u.AbsolutePath.StartsWith("/i/", StringComparison.Ordinal))
                    Frame.Navigate(typeof(ProfilePage), u.Segments[1].Trim('/'));
                else await Rocka.Links.OpenAsync(u, false);
            }
        }

        private async void ShowBell()
        {
            try
            {
                int[] counts = await XApi.BadgeAsync();
                BellCount.Text = counts[0] > 99 ? "99+" : counts[0].ToString();
                BellBadge.Tag = counts[0] > 0 && _hub.Panel != Alerts ? "novos" : null;
                PaintBell();
            }
            catch (Exception) { }
        }

        private void PaintBell() { BellBadge.Visibility = BellBadge.Tag != null && TitleBar.IsHitTestVisible ? Visibility.Visible : Visibility.Collapsed; }

        private void Bell_Click(object sender, RoutedEventArgs e) { _alertsAt = DateTime.MinValue; _hub.Show(Alerts); }

        // ---- the owner ----

        private bool _meLoaded;

        private async void LoadMe()
        {
            if (_meLoaded) return;
            _meLoaded = true;
            int account = _account;
            try
            {
                string handle = XApi.MyHandle;
                if (handle.Length == 0)
                {
                    _meLoaded = false;
                    MeName.Text = Rocka.Lang.L("quem és?");
                    MeHandle.Text = Rocka.Lang.L("toca e escreve o teu @");
                    return;
                }
                MeName.Text = string.Empty;
                MeHandle.Text = "@" + handle;
                Profile p = await XApi.ProfileAsync(handle);
                if (account != _account || handle != XApi.MyHandle) return;
                MeName.Text = p.Name;
                MeFollowers.Text = p.Followers > 0 ? XApi.Count(p.Followers) : "0";
                MeFollowing.Text = p.Following > 0 ? XApi.Count(p.Following) : "0";
                MeNumbers.Visibility = Visibility.Visible;
                Uri u;
                if (Uri.TryCreate(p.AvatarUrl, UriKind.Absolute, out u)) MeFace.Source = new BitmapImage(u) { DecodePixelWidth = 96, DecodePixelType = DecodePixelType.Logical };
            }
            catch (XException ex) when (ex.OnlySite) { if (account == _account) MeName.Text = XApi.MyHandle; }   // the name stays; a touch leads to the page, which says why
            catch (Exception ex) { if (account != _account) return; _meLoaded = false; Failed(ex); }
        }

        private async void Me_Click(object sender, RoutedEventArgs e)
        {
            if (XApi.MyHandle.Length > 0) Frame.Navigate(typeof(ProfilePage), XApi.MyHandle); else await AskHandleAsync();
        }

        private async void ChangeHandle_Click(object sender, RoutedEventArgs e) { await AskHandleAsync(); }

        // X no longer says whose account this is, so the person does; a slip is put right with "mudar o meu @"
        private async Task AskHandleAsync()
        {
            TextBox box = new TextBox { Text = XApi.MyHandle, PlaceholderText = "@", IsSpellCheckEnabled = false, MaxLength = 16 };
            ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("o teu @ no X"), Content = box, PrimaryButtonText = Rocka.Lang.L("guardar"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            if (!XApi.SetMyHandle(box.Text)) { Say(Rocka.Lang.L("Isso não parece um nome do X.")); return; }
            _meLoaded = false;
            MeFace.Source = null;
            MeNumbers.Visibility = Visibility.Collapsed;
            LoadMe();
        }

        private void Saved_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SearchPage), SearchPage.Saved); }
        private void Search_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SearchPage)); }
        private void Settings_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SettingsPage)); }   // alerts, diagnostics, the account
        private void Steps_Click(object sender, RoutedEventArgs e) { Rocka.Ui.PassosView.ShowSheet(); }   // the ecosystem's steps, as in every app
        private void Title_Tapped(object sender, TappedRoutedEventArgs e) { Rocka.Ui.PassosView.ShowSheet(); }

        private async void Compose_Click(object sender, RoutedEventArgs e)
        {
            if (await Compose.ShowAsync(null, Say)) await _following.RefreshAsync(false);
        }

        // ---- what went wrong, in the strip at the foot ----

        private void Failed(Exception ex)
        {
            XException x = ex as XException;
            if (x != null && x.NeedsLogin) { App.ToLogin(); return; }
            Say(Rocka.Falhas.Say(ex));
        }

        private void Say(string text)
        {
            Status.Text = text ?? string.Empty;
            StatusBox.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Status_Tapped(object sender, TappedRoutedEventArgs e) { Say(null); }
    }

    // a new post, a reply or a quote, in a small window over the page; a photo can go with it
    internal static class Compose
    {
        public static async Task<bool> ShowAsync(Tweet replyTo, Action<string> say, string text = null, Tweet quote = null, StorageFile photo = null)
        {
            string note = null;
            while (true)
            {
                TextBox box = new TextBox { Text = text ?? string.Empty, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 280, MinHeight = 100, MaxHeight = 200, PlaceholderText = Rocka.Lang.L(replyTo != null ? "Responder a @" : quote != null ? "O que dizes disto?" : "O que está a acontecer?") + (replyTo != null ? replyTo.Handle : string.Empty), InputScope = Scope() };
                TextBlock left = new TextBlock { Text = (280 - box.Text.Length).ToString(), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                box.TextChanged += (s, a) => left.Text = (280 - box.Text.Length).ToString();

                Image picture = new Image { MaxHeight = 150, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
                Button add = new Button();
                Func<Task> draw = async () =>
                {
                    add.Content = Rocka.Lang.L(photo == null ? "juntar fotografia" : "tirar a fotografia");
                    picture.Visibility = photo == null ? Visibility.Collapsed : Visibility.Visible;
                    if (photo == null) { picture.Source = null; return; }
                    try
                    {
                        using (var thumb = await photo.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.PicturesView, 400))
                        {
                            BitmapImage shown = new BitmapImage();
                            await shown.SetSourceAsync(thumb);
                            picture.Source = shown;
                        }
                    }
                    catch (Exception) { }   // no small picture to show: the photo still goes
                };
                add.Click += async (s, a) =>
                {
                    if (photo != null) photo = null;
                    else
                    {
                        FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                        foreach (string kind in new[] { ".jpg", ".jpeg", ".png", ".bmp" }) picker.FileTypeFilter.Add(kind);
                        try { photo = await picker.PickSingleFileAsync(); } catch (Exception) { }
                    }
                    await draw();
                };
                await draw();

                Grid foot = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                foot.Children.Add(add);
                foot.Children.Add(left);
                StackPanel panel = new StackPanel();
                if (note != null) panel.Children.Add(new TextBlock { Text = note, FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["RkError"], Margin = new Thickness(0, 0, 0, 8) });
                panel.Children.Add(box);
                if (quote != null)
                    panel.Children.Add(new TextBlock { Text = "@" + quote.Handle + ": " + quote.Text, FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)Application.Current.Resources["RkMuted"], Margin = new Thickness(0, 8, 0, 0) });
                panel.Children.Add(picture);
                panel.Children.Add(foot);
                ContentDialog d = new ContentDialog
                {
                    Title = Rocka.Lang.L(replyTo != null ? "Responder" : quote != null ? "Citar" : "Publicar"), Content = panel,
                    PrimaryButtonText = Rocka.Lang.L(replyTo == null ? "publicar" : "responder"), SecondaryButtonText = Rocka.Lang.L("cancelar")
                };
                if (await d.ShowAsync() != ContentDialogResult.Primary) return false;
                text = box.Text;
                if (text.Trim().Length == 0 && photo == null) return false;
                try
                {
                    say(Rocka.Lang.L("a enviar..."));
                    await XApi.PostAsync(text.Trim(), replyTo == null ? null : replyTo.Id, quote, photo == null ? null : await JpegAsync(photo));
                    say(Rocka.Lang.L(replyTo == null ? "Publicado." : "Resposta enviada."));
                    return true;
                }
                catch (XException ex) { say(string.Empty); if (ex.NeedsLogin) { App.ToLogin(); return false; } note = Rocka.Lang.L("Não seguiu: ") + ex.Message; }
                catch (Exception ex) { say(string.Empty); note = Rocka.Lang.L("Não seguiu: ") + Rocka.Falhas.Say(ex); }
                // it did not go: the window opens again with the same words and photo, and why
            }
        }

        // turned the right way up, at most 2048 on the long side: what X shows, and a photo of the camera does not take minutes to go.
        // A new file is written, so where it was taken and with what phone do not go with it.
        private static async Task<Windows.Storage.Streams.IBuffer> JpegAsync(StorageFile file)
        {
            using (var input = await file.OpenReadAsync())
            {
                BitmapDecoder from = await BitmapDecoder.CreateAsync(input);
                double scale = Math.Min(1.0, 2048.0 / Math.Max(from.PixelWidth, from.PixelHeight));
                BitmapTransform to = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, Math.Round(from.PixelWidth * scale)), ScaledHeight = (uint)Math.Max(1, Math.Round(from.PixelHeight * scale)), InterpolationMode = BitmapInterpolationMode.Fant };
                SoftwareBitmap read;
                try { read = await from.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, to, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb); }
                // a picture whose colour profile cannot be applied (a screenshot, a PNG from an app): read as it is
                catch (Exception) { read = await from.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, to, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage); }
                using (SoftwareBitmap pixels = read)
                using (var output = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                {
                    BitmapPropertySet quality = new BitmapPropertySet();
                    quality.Add("ImageQuality", new BitmapTypedValue(0.88, Windows.Foundation.PropertyType.Single));
                    BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, quality);
                    enc.SetSoftwareBitmap(pixels);
                    await enc.FlushAsync();
                    output.Seek(0);
                    Windows.Storage.Streams.Buffer bytes = new Windows.Storage.Streams.Buffer((uint)output.Size);
                    return await output.ReadAsync(bytes, (uint)output.Size, Windows.Storage.Streams.InputStreamOptions.None);
                }
            }
        }

        private static InputScope Scope()
        {
            InputScope s = new InputScope();
            s.Names.Add(new InputScopeName { NameValue = InputScopeNameValue.Chat });
            return s;
        }
    }
}

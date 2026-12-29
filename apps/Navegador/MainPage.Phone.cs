using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.ExtendedExecution;
using Windows.Graphics.Display;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Navegador
{
    /// <summary>A file on its way: how much has come, of how much, how fast.</summary>
    public sealed class Incoming : INotifyPropertyChanged
    {
        public readonly string File;
        private readonly Queue<KeyValuePair<DateTime, long>> _past = new Queue<KeyValuePair<DateTime, long>>();

        public Incoming(string file) { File = file; Name = Path.GetFileNameWithoutExtension(file); }

        public string Name { get; private set; }
        public string Detail { get; private set; }
        public double Percent { get; private set; }
        public bool Known { get; private set; }
        public bool Unknown { get { return !Known; } }

        public void Step(long came, long whole)
        {
            DateTime now = DateTime.UtcNow;
            _past.Enqueue(new KeyValuePair<DateTime, long>(now, came));
            while (_past.Count > 6) _past.Dequeue();   // over the last few seconds: from one second to the next it jumps
            double seconds = (now - _past.Peek().Key).TotalSeconds, speed = seconds > 0.5 ? Math.Max(0, came - _past.Peek().Value) / seconds : 0;
            Known = whole > 0 && came <= whole;
            Percent = Known ? 100.0 * came / whole : 0;
            Detail = Known ? (int)Percent + "% · " + MainPage.Bytes(came) + " / " + MainPage.Bytes(whole) : MainPage.Bytes(came);
            if (speed > 0) Detail += " · " + MainPage.Bytes(speed) + "/s";
            if (Known && speed > 0)
            {
                double rest = (whole - came) / speed;
                Detail += " · " + (rest < 60 ? Math.Ceiling(rest) + " s" : rest < 3600 ? Math.Ceiling(rest / 60) + " min" : (rest / 3600).ToString("0.0", Rocka.Lang.Dates) + " h");
            }
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) foreach (string p in new[] { "Detail", "Percent", "Unknown" }) h(this, new PropertyChangedEventArgs(p));
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>
    /// What the phone has to do for the engine: full screen, turning, sound with the screen off, downloads with another app in front.
    /// The engine's other interface, Chrome's own, was tried on 22/12/2026 and left out: it looks nothing like the phone and is slower
    /// (docs/navegador-plano.md).
    /// </summary>
    public sealed partial class MainPage
    {
        private const string StoppedText = "O motor parou. Fecha o Metro nas apps recentes e volta a abri-lo.";
        private bool _stopped;

        // the engine is gone for this run: the bar stays, with the settings and the log
        private void EngineStopped()
        {
            Log.Write("navegador: o motor parou");
            _started = false;
            _stopped = true;
            _current = null;   // nothing in the bar reaches the engine any more
            _tabs.Clear();
            UpdateTabCount();
            Sink.IsTabStop = false;
            FollowSound();
            KeepRunning();
            Splash.Visibility = Visibility.Collapsed;
            if (!Browser.IsSite) Bar.Visibility = Start.Visibility = Visibility.Visible;   // a site's own app has neither
            Fatal(Rocka.Lang.L(StoppedText));
        }

        // nothing works any more. A site's own app has no bar and no start page to fall back on: the words stay, and a touch closes the app
        private void Fatal(string text)
        {
            if (!Browser.IsSite) { ShowNotice(text); return; }
            Splash.Visibility = Visibility.Collapsed;   // it would hide the words
            if (text == Rocka.Lang.L(StoppedText)) text = Rocka.Lang.L("O motor parou.");
            ShowNotice(text + " " + Rocka.Lang.L("Toca aqui para fechar a app e abre-a outra vez."), () => Application.Current.Exit(), true);
        }

        private bool _offline;

        // a site's own app has no reload button: without a network the words stay until a touch tries again, or a page comes
        private void SiteOffline()
        {
            bool off = false;
            try { off = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile() == null; } catch (Exception) { }
            if (off == _offline || _stopped) return;
            _offline = off;
            if (!off) { Notice.Visibility = Visibility.Collapsed; return; }
            ShowNotice(Rocka.Lang.L("Sem ligação à internet.") + " " + Rocka.Lang.L("Toca aqui para tentar outra vez."), () => { _offline = false; if (_started && _current != null) Engine.venetium_w10m_tab_reload(_current.Id); }, true);
        }

        // said, never a reason not to try: the address may be in the house's own network
        private void SayIfOffline()
        {
            try { if (Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile() == null) ShowNotice(Rocka.Lang.L("Sem ligação à internet.")); }
            catch (Exception) { }
        }

        private void CloseSheets()
        {
            _folder = string.Empty;
            HoldShade.Visibility = ReaderSheet.Visibility = SettingsSheet.Visibility = ListSheet.Visibility = MenuShade.Visibility = TabsSheet.Visibility = Visibility.Collapsed;
        }

        private void SetFullscreen(bool on)
        {
            Bar.Visibility = on || Browser.IsSite ? Visibility.Collapsed : Visibility.Visible;
            try
            {
                ApplicationView view = ApplicationView.GetForCurrentView();
                if (on) view.TryEnterFullScreenMode(); else view.ExitFullScreenMode();
            }
            catch (Exception) { }
        }

        private void ReportScreen()
        {
            DisplayInformation d = DisplayInformation.GetForCurrentView();
            int w = (int)d.ScreenWidthInRawPixels, h = (int)d.ScreenHeightInRawPixels;
            bool lying = d.CurrentOrientation == DisplayOrientations.Landscape || d.CurrentOrientation == DisplayOrientations.LandscapeFlipped;
            if (lying != (w > h)) { int t = w; w = h; h = t; }
            Engine.venetium_w10m_set_screen(w, h);
            Engine.venetium_w10m_set_dpi((int)d.RawDpiX);
        }

        // ---- sound with the screen off: chosen in the menu, remembered for the site ----

        private MediaPlayer _silent;
        private SystemMediaTransportControls _controls;
        private bool _soundPaused;   // paused on the lock screen: nothing until the page or the choice changes

        // Windows keeps an app going with the screen off only while a player of its own plays and its media controls were there before the
        // sound: this one plays a second of silence over and over. The engine does not say when a page plays, so it follows the site.
        private async void SetUpMedia()
        {
            try
            {
                _silent = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media, IsLoopingEnabled = true, AutoPlay = false };
                _silent.CommandManager.IsEnabled = false;
                _controls = _silent.SystemMediaTransportControls;
                _controls.ButtonPressed += (s, a) => Ui(() => { _soundPaused = a.Button != SystemMediaTransportControlsButton.Play; if (_current != null) Order(_current, Make(_soundPaused ? "pause" : "play")); FollowSound(); });
                _controls.IsPlayEnabled = _controls.IsPauseEnabled = true;
                _controls.IsEnabled = false;
                // back in front of the person: the pause of the lock screen is over
                Window.Current.VisibilityChanged += (s, a) =>
                {
                    if (!a.Visible) PauseUnwanted();
                    else if (_soundPaused) { _soundPaused = false; FollowSound(); }
                };
                InMemoryRandomAccessStream wav = new InMemoryRandomAccessStream();
                using (DataWriter w = new DataWriter(wav) { ByteOrder = ByteOrder.LittleEndian })
                {
                    const uint Rate = 8000, Data = Rate * 2;   // one second, mono, 16 bits
                    w.WriteString("RIFF"); w.WriteUInt32(36 + Data); w.WriteString("WAVEfmt "); w.WriteUInt32(16);
                    w.WriteUInt16(1); w.WriteUInt16(1); w.WriteUInt32(Rate); w.WriteUInt32(Rate * 2); w.WriteUInt16(2); w.WriteUInt16(16);
                    w.WriteString("data"); w.WriteUInt32(Data); w.WriteBytes(new byte[Data]);
                    await w.StoreAsync();
                    w.DetachStream();
                }
                wav.Seek(0);
                _silent.Source = MediaSource.CreateFromStream(wav, "audio/wav");
                FollowSound();
            }
            catch (Exception ex) { Log.Write("som: " + ex.Message); }
        }

        private bool SoundHere { get { return _current != null && !_current.IsBlank && Browser.KeepsSound(_current.Host); } }

        private string _soundTold;   // what the lock screen was last told

        // after each change of page, tab or choice; the page tells its progress many times, the phone hears only what is new
        private void FollowSound()
        {
            if (_controls == null) return;
            string now = SoundHere ? _current.Url + "\n" + _current.Title : null;
            if (now == null || _soundTold == null || now.Split('\n')[0] != _soundTold.Split('\n')[0]) _soundPaused = false;   // another page: the pause was for the one before
            if (now != null) now += _soundPaused ? "\npaused" : "\nplaying";
            if (now == _soundTold) return;
            _soundTold = now;
            try
            {
                if (now == null)
                {
                    _silent.Pause();
                    _controls.PlaybackStatus = MediaPlaybackStatus.Closed;
                    _controls.IsEnabled = false;
                    return;
                }
                if (_soundPaused) _silent.Pause(); else _silent.Play();
                _controls.IsEnabled = true;
                SystemMediaTransportControlsDisplayUpdater show = _controls.DisplayUpdater;
                show.Type = MediaPlaybackType.Music;
                show.MusicProperties.Title = _current.Title ?? string.Empty;
                show.MusicProperties.Artist = _current.Host;
                show.Update();
                _controls.PlaybackStatus = _soundPaused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Playing;
            }
            catch (Exception ex) { Log.Write("som: " + ex.Message); }
        }

        private void Sound_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            if (_current == null || _current.IsBlank) { ShowNotice(Rocka.Lang.L("Abre primeiro uma página.")); return; }
            bool on = !SoundHere;
            Browser.KeepSound(_current.Host, on);
            _soundPaused = false;
            FollowSound();
            ShowNotice(on ? _current.Host + ": " + Rocka.Lang.L("o som continua com o ecrã bloqueado. A pausa no ecrã de bloqueio para-o e poupa a bateria.") : _current.Host + ": " + Rocka.Lang.L("o som para com o ecrã bloqueado."));
        }

        // ---- downloads ----

        // where the engine writes, beside the profile; SaveDownload copies each finished file to the phone's Transferências
        private static string Staging { get { return Path.Combine(ApplicationData.Current.LocalFolder.Path, "Downloads"); } }

        private ExtendedExecutionSession _running;
        private bool _askingToRun;
        private int _downloads;   // coming in
        private int _saving;      // being copied to Transferências
        private Dictionary<string, long> _sizes = new Dictionary<string, long>();
        private readonly Dictionary<string, int> _still = new Dictionary<string, int>();

        private readonly ObservableCollection<Incoming> _going = new ObservableCollection<Incoming>();
        private readonly Dictionary<string, long> _totals = new Dictionary<string, long>();   // file name -> whole size, when the site tells it

        // "download: address -> path" when one starts, "download: stopped, state 2, reason 20" when one breaks off
        private async void DownloadLine(string line)
        {
            if (line.StartsWith("download: stopped", StringComparison.Ordinal)) 
            {
                if (_awaiting.Count > 0) { _awaiting.RemoveAt(0); return; }   // asked for with the cross
                _brokenOff = DateTime.UtcNow;
                ShowNotice(Rocka.Lang.L("A transferência parou a meio. Tenta outra vez."));
                return;
            }
            int arrow = line.LastIndexOf(" -> ", StringComparison.Ordinal);
            if (arrow < 0) return;
            string url = line.Substring(10, arrow - 10), path = line.Substring(arrow + 4), name = Path.GetFileName(path);
            _refused.Remove(path);   // the name of one stopped before, used again
            if (!AskFirst(path, url)) ShowNotice(Rocka.Lang.L("A transferir") + " " + name);
            Uri u;
            if (!IsWeb(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return;
            try
            {
                // the engine does not say how big it is: the site is asked, without the file
                using (var ask = new Windows.Web.Http.HttpRequestMessage(Windows.Web.Http.HttpMethod.Head, u))
                using (var stop = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (var r = await Web.SendRequestAsync(ask).AsTask(stop.Token))
                {
                    ulong? size = r.Content.Headers.ContentLength;
                    bool aPage = r.Content.Headers.ContentType != null && r.Content.Headers.ContentType.MediaType == "text/html" && !name.EndsWith("html", StringComparison.OrdinalIgnoreCase);   // a sign-in page, not the file
                    if (r.IsSuccessStatusCode && size.HasValue && size.Value > 0 && !aPage && r.Content.Headers.ContentEncoding.Count == 0) { _totals[name] = (long)size.Value; AskSize(path, (long)size.Value); }
                }
            }
            catch (Exception) { }   // then only what has come in is shown
        }

        internal static string Bytes(double n)
        {
            var c = Rocka.Lang.Dates;
            return n >= 1073741824 ? (n / 1073741824).ToString("0.00", c) + " GB" : n >= 1048576 ? (n / 1048576).ToString("0.0", c) + " MB" : (n / 1024).ToString("0", c) + " KB";
        }

        // those under way are the unfinished files that grow (one left behind by an earlier run does not)
        private async void WatchDownloads()
        {
            GoingList.ItemsSource = _going;
            string[] left = await Task.Run(() => Unfinished());
            foreach (string f in left) { _sizes[f] = Size(f); _still[f] = 99; }
            while (!_stopped)
            {
                await Task.Delay(_going.Count > 0 ? 1000 : 2000);
                try
                {
                    Dictionary<string, long> now = await Task.Run(() => { var d = new Dictionary<string, long>(); foreach (string f in Unfinished()) d[f] = Size(f); return d; });
                    int going = 0;
                    foreach (var f in now)
                    {
                        long before;
                        bool known = _sizes.TryGetValue(f.Key, out before);
                        int still;
                        _still.TryGetValue(f.Key, out still);
                        _still[f.Key] = still = known && before == f.Value ? still + 1 : 0;
                        if (still >= 30) continue;   // half a minute without a byte: stopped
                        string path = PathOf(f.Key);
                        if (_refused.ContainsKey(path)) continue;
                        going++;
                        if (Asking(path)) continue;   // not on its way for the person yet
                        Incoming x = _going.FirstOrDefault(i => i.File == f.Key);
                        if (x == null) _going.Add(x = new Incoming(f.Key));
                        long whole;
                        _totals.TryGetValue(x.Name, out whole);
                        x.Step(Math.Max(0, f.Value), whole);
                    }
                    for (int i = _going.Count - 1; i >= 0; i--)
                    {
                        string f = _going[i].File;
                        if (now.ContainsKey(f) && _still[f] < 30 && !_refused.ContainsKey(PathOf(f))) continue;
                        _totals.Remove(_going[i].Name);
                        _going.RemoveAt(i);
                        if (ListSheet.Visibility == Visibility.Visible && _list == Lists.Downloads) FillList();
                    }
                    _sizes = now;
                    ShowGoing();
                    if (going != _downloads) { _downloads = going; KeepRunning(); }
                }
                catch (Exception ex) { Log.Write("transferencia: " + ex.Message); }
            }
            _going.Clear();
            ShowGoing();
        }

        // one line over the bar for as long as something comes in; it opens the list
        private void ShowGoing()
        {
            GoingBar.Visibility = _going.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (_going.Count == 0) return;
            Incoming x = _going[0];
            GoingName.Text = _going.Count == 1 ? x.Name : x.Name + " +" + (_going.Count - 1);
            GoingDetail.Text = x.Detail;
            GoingProgress.IsIndeterminate = !x.Known;
            GoingProgress.Value = x.Percent;
        }

        private void Going_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e) { OpenList(Lists.Downloads); }

        private static string[] Unfinished()
        {
            try { return Directory.Exists(Staging) ? Directory.GetFiles(Staging, "*.crdownload") : new string[0]; }
            catch (Exception) { return new string[0]; }
        }

        // asked of the open file: the folder's own listing tells an old size while the engine is writing
        private static long Size(string file)
        {
            try { using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return f.Length; }
            catch (Exception) { return -1; }
        }

        // while something downloads the phone is asked not to stop the app when another comes to the front
        private bool Busy { get { return _saving > 0 || (_downloads > 0 && !_stopped); } }

        private async void KeepRunning()
        {
            if (!Busy) { _running?.Dispose(); _running = null; return; }
            if (_running != null || _askingToRun) return;
            _askingToRun = true;
            ExtendedExecutionSession session = new ExtendedExecutionSession { Reason = ExtendedExecutionReason.Unspecified, Description = "download" };
            session.Revoked += (s, a) => Ui(() => { if (_running != session) return; _running.Dispose(); _running = null; if (a.Reason == ExtendedExecutionRevokedReason.Resumed) KeepRunning(); });   // taken back by the phone: asked for again on coming back
            bool ok = false;
            try { ok = await session.RequestExtensionAsync() == ExtendedExecutionResult.Allowed; }
            catch (Exception ex) { Log.Write("transferencia: " + ex.Message); }
            _askingToRun = false;
            if (ok && Busy) _running = session; else session.Dispose();
        }

        // a finished file that never reached Transferências (no room, or the app was ended half way) is tried again at the next start. What
        // else is there for more than two days are copies kept by earlier versions and downloads that broke off.
        private void SaveUnsaved()
        {
            string[] unsaved = Browser.Unsaved;
            AskAgain();
            string[] asked = _wanted.Select(w => w.Name).ToArray();
            string dir = Staging;
            var ignore = Task.Run(() =>
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    foreach (string f in Directory.GetFiles(dir))
                        if (!unsaved.Contains(Path.GetFileName(f)) && !asked.Contains(Path.GetFileName(f)) && File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-2)) File.Delete(f);
                }
                catch (Exception ex) { Log.Write("transferencia: limpeza " + ex.Message); }
            });
            foreach (string name in unsaved)
                if (File.Exists(Path.Combine(dir, name))) SaveDownload(Path.Combine(dir, name)); else Browser.SetUnsaved(name, false);
        }

        // ---- settings ----

        private void FillLook()
        {
            FolderButton.Content = FolderName;
            AskSwitch.IsOn = Browser.AskDownloads;
            KeepSwitch.IsOn = Browser.KeepTabs;
            BrowserOnly.Visibility = Browser.IsSite ? Visibility.Collapsed : Visibility.Visible;
            if (ThemeBox.Items.Count == 0) foreach (string t in new[] { "igual às outras apps", "escuro", "claro" }) ThemeBox.Items.Add(Rocka.Lang.L(t));
            ThemeBox.SelectedIndex = Browser.Theme;
        }

        private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_settingUp || ThemeBox.SelectedIndex < 0) return;
            Browser.Theme = ThemeBox.SelectedIndex;
            ShowNotice(Rocka.Lang.L("Fica ativo quando abrires a app de novo."));
        }
    }
}

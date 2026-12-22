using System;
using System.Collections.Generic;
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
            ShowNotice(Rocka.Lang.L(StoppedText));
        }

        // said, never a reason not to try: the address may be in the house's own network
        private void SayIfOffline()
        {
            try { if (Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile() == null) ShowNotice(Rocka.Lang.L("Sem ligação à internet.")); }
            catch (Exception) { }
        }

        private void CloseSheets()
        {
            ReaderSheet.Visibility = SettingsSheet.Visibility = ListSheet.Visibility = MenuShade.Visibility = TabsSheet.Visibility = Visibility.Collapsed;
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
                _controls.ButtonPressed += (s, a) => Ui(() => { _soundPaused = a.Button != SystemMediaTransportControlsButton.Play; FollowSound(); });
                _controls.IsPlayEnabled = _controls.IsPauseEnabled = true;
                _controls.IsEnabled = false;
                // back in front of the person: the pause of the lock screen is over
                Window.Current.VisibilityChanged += (s, a) => { if (a.Visible && _soundPaused) { _soundPaused = false; FollowSound(); } };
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

        // the engine says only when one is over: those under way are the unfinished files that grow (one left behind by an earlier run does not)
        private async void WatchDownloads()
        {
            string[] left = await Task.Run(() => Unfinished());
            foreach (string f in left) { _sizes[f] = Size(f); _still[f] = 99; }
            while (!_stopped)
            {
                await Task.Delay(2000);
                try
                {
                    Dictionary<string, long> now = await Task.Run(() => { var d = new Dictionary<string, long>(); foreach (string f in Unfinished()) d[f] = Size(f); return d; });
                    int going = 0;
                    foreach (var f in now)
                    {
                        long before;
                        bool known = _sizes.TryGetValue(f.Key, out before);
                        if (!known) ShowNotice(Rocka.Lang.L("A transferir") + " " + Path.GetFileNameWithoutExtension(f.Key));
                        int still;
                        _still.TryGetValue(f.Key, out still);
                        _still[f.Key] = still = known && before == f.Value ? still + 1 : 0;
                        if (still < 15) going++;   // half a minute without a byte: stopped
                    }
                    _sizes = now;
                    if (going != _downloads) { _downloads = going; KeepRunning(); }
                }
                catch (Exception ex) { Log.Write("transferencia: " + ex.Message); }
            }
        }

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
            string dir = Staging;
            var ignore = Task.Run(() =>
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    foreach (string f in Directory.GetFiles(dir))
                        if (!unsaved.Contains(Path.GetFileName(f)) && File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-2)) File.Delete(f);
                }
                catch (Exception ex) { Log.Write("transferencia: limpeza " + ex.Message); }
            });
            foreach (string name in unsaved)
                if (File.Exists(Path.Combine(dir, name))) SaveDownload(Path.Combine(dir, name)); else Browser.SetUnsaved(name, false);
        }

        // ---- settings ----

        private void FillLook()
        {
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

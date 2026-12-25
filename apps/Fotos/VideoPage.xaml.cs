using System;
using System.Collections.Generic;
using Windows.Graphics.Display;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.System.Display;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Fotos
{
    /// <summary>A video of the phone, on the whole screen and lying down when it is wider than tall. Where it was left is kept for the last twenty.</summary>
    public sealed partial class VideoPage : Page
    {
        internal static StorageFile Next;
        private StorageFile _file; private MediaPlayer _player; private DisplayRequest _awake; private double _from;

        public VideoPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _file = Next; Next = null;
            if (_file == null) { Problem.Visibility = Visibility.Visible; ProblemText.Text = "O vídeo já não está aberto. Volta atrás e escolhe-o outra vez."; ((Button)Problem.Children[1]).Visibility = Visibility.Collapsed; return; }
            // the media events come on a thread of their own
            _player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Movie, AutoPlay = true };
            _player.MediaOpened += (s, a) => { var go = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, Opened); };
            _player.MediaFailed += (s, a) => { string why = a.Error.ToString(); var go = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => Failed(why)); };
            _player.MediaEnded += (s, a) => { var go = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => Keep(0)); };
            _player.PlaybackSession.PlaybackStateChanged += (s, a) => { var go = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, Awake); };
            _from = Kept(); _player.Source = MediaSource.CreateFromStorageFile(_file);
            Screen.SetMediaPlayer(_player);
            Window.Current.VisibilityChanged += Seen; Application.Current.Suspending += Leaving;
            Bar(false);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.None; Bar(true);
            if (_player == null) return;
            Window.Current.VisibilityChanged -= Seen; Application.Current.Suspending -= Leaving;
            Keep(null); Screen.SetMediaPlayer(null);
            MediaSource source = _player.Source as MediaSource; _player.Source = null; _player.Dispose(); _player = null; Awake(); if (source != null) source.Dispose();
        }

        // the screen stays lit only while the video moves
        private void Awake()
        {
            bool on = false; try { on = _player != null && (_player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing || _player.PlaybackSession.PlaybackState == MediaPlaybackState.Buffering); } catch (Exception) { }
            if (on == (_awake != null)) return;
            try { if (on) { DisplayRequest d = new DisplayRequest(); d.RequestActive(); _awake = d; } else { DisplayRequest d = _awake; _awake = null; d.RequestRelease(); } } catch (Exception) { }
        }

        private void Opened()
        {
            if (_player == null) return;
            MediaPlaybackSession s = _player.PlaybackSession;
            if (_from > 0 && _from < s.NaturalDuration.TotalSeconds - 10) s.Position = TimeSpan.FromSeconds(_from);
            _from = 0;
            if (s.NaturalVideoWidth > s.NaturalVideoHeight) DisplayInformation.AutoRotationPreferences = DisplayOrientations.Landscape | DisplayOrientations.LandscapeFlipped;
        }

        private void Failed(string why)
        {
            if (_player == null) return;
            Rocka.Falhas.Write("fotos", new InvalidOperationException("video " + why), "video");
            Screen.Visibility = Visibility.Collapsed; Problem.Visibility = Visibility.Visible;
            ProblemText.Text = "O telemóvel não consegue tocar este vídeo. O formato pode ser mais novo do que ele.";
        }

        private async void Other_Click(object sender, RoutedEventArgs e)
        {
            try { if (_file != null) await Windows.System.Launcher.LaunchFileAsync(_file, new Windows.System.LauncherOptions { DisplayApplicationPicker = true }); }
            catch (Exception x) { ProblemText.Text = Rocka.Falhas.Say(x); }
        }

        private void Seen(object sender, Windows.UI.Core.VisibilityChangedEventArgs e) { if (!e.Visible && _player != null) { _player.Pause(); Keep(null); } }
        private void Leaving(object sender, Windows.ApplicationModel.SuspendingEventArgs e) { Keep(null); }

        private static void Bar(bool on)
        {
            try { ApplicationView v = ApplicationView.GetForCurrentView(); if (on) v.ExitFullScreenMode(); else v.TryEnterFullScreenMode(); } catch (Exception) { }
        }

        // ---- where each was left: "name/when it was made|second", the newest first ----

        private const string Key = "videos";
        private string Mark { get { return (_file.Name + "/" + _file.DateCreated.ToUnixTimeSeconds()).Replace('|', '_').Replace('\n', '_'); } }
        private static List<string> All() { return new List<string>(((ApplicationData.Current.LocalSettings.Values[Key] as string) ?? string.Empty).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)); }

        private double Kept()
        {
            double at; foreach (string l in All()) if (l.StartsWith(Mark + "|", StringComparison.Ordinal)) return double.TryParse(l.Substring(Mark.Length + 1), out at) ? at : 0;
            return 0;
        }

        private void Keep(double? at)
        {
            try
            {
                MediaPlaybackSession s = _player == null ? null : _player.PlaybackSession; if (s == null || s.NaturalDuration.TotalSeconds < 60 && at == null || _from > 0) return;
                int second = (int)(at ?? s.Position.TotalSeconds); if (second > s.NaturalDuration.TotalSeconds - 10) second = 0;
                List<string> l = All(); l.RemoveAll(x => x.StartsWith(Mark + "|", StringComparison.Ordinal)); if (second > 5) l.Insert(0, Mark + "|" + second);
                while (l.Count > 20) l.RemoveAt(20);
                while (l.Count > 0 && string.Join("\n", l).Length > 3500) l.RemoveAt(l.Count - 1);   // one setting holds 8 KB
                ApplicationData.Current.LocalSettings.Values[Key] = string.Join("\n", l);
            }
            catch (Exception) { }
        }
    }
}

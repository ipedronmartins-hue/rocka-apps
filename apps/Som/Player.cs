using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Som
{
    /// <summary>
    /// Radio, archive songs and the phone's songs, in the background (the screen off, the app away): one MediaPlayer, the system's
    /// volume panel and lock screen show what plays and its buttons. YouTube songs are not here: they play in the page's player.
    /// </summary>
    internal static class Player
    {
        public static readonly MediaPlayer Media = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media };
        private static List<Track> _queue = new List<Track>();
        private static int _at = -1;

        /// <summary>What plays changed, or whether it plays (raised off the UI thread).</summary>
        public static event EventHandler Changed;

        public static Track Current { get { return _at >= 0 && _at < _queue.Count ? _queue[_at] : null; } }
        public static bool Playing { get { return Media.PlaybackSession.PlaybackState == MediaPlaybackState.Playing || Media.PlaybackSession.PlaybackState == MediaPlaybackState.Opening || Media.PlaybackSession.PlaybackState == MediaPlaybackState.Buffering; } }
        public static string Error { get; private set; }

        static Player()
        {
            Media.CommandManager.IsEnabled = true;
            Media.CommandManager.NextBehavior.EnablingRule = MediaCommandEnablingRule.Always;
            Media.CommandManager.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
            Media.CommandManager.NextReceived += (s, e) => { e.Handled = true; var go = NextAsync(); };
            Media.CommandManager.PreviousReceived += (s, e) => { e.Handled = true; var go = PreviousAsync(); };
            Media.MediaEnded += (s, e) => { var go = NextAsync(); };
            Media.MediaFailed += (s, e) => { Error = e.ErrorMessage; Tell(); };
            Media.PlaybackSession.PlaybackStateChanged += (s, e) => Tell();
        }

        private static void Tell() { Changed?.Invoke(null, EventArgs.Empty); var w = TellCortanaAsync(); }

        private static string _told;
        private static readonly System.Threading.SemaphoreSlim TellGate = new System.Threading.SemaphoreSlim(1, 1);

        // what is playing, for the Cortana's "a tocar" card: the title and who, or nothing when stopped (count 0: it is not a message).
        // One writing at a time; the state is read inside, so the last writing is always the latest state.
        private static async Task TellCortanaAsync()
        {
            await TellGate.WaitAsync();
            try
            {
            Track t = Current;
            bool on = t != null && Playing;
            string key = on ? t.Title + "|" + t.Artist : string.Empty;
            if (key == _told) return;
            _told = key;
            try
            {
                Rocka.Resumo r = new Rocka.Resumo { App = "som", Count = 0, Title = "Stream" };
                if (on) { r.Lines.Add(t.Title ?? string.Empty); r.Lines.Add(t.Artist ?? string.Empty); r.Private.AddRange(r.Lines); }
                await r.WriteAsync();
            }
            catch (Exception) { }
            }
            finally { TellGate.Release(); }
        }

        public static async Task PlayAsync(List<Track> queue, int at)
        {
            _queue = new List<Track>(queue);
            _at = at;
            await OpenAsync();
        }

        private static async Task OpenAsync()
        {
            Track t = Current;
            if (t == null) return;
            Error = null;
            MediaSource source;
            try
            {
                if (t.Kind == Kind.Local)
                {
                    StorageFile f = t.File ?? await StorageFile.GetFileFromPathAsync(t.Id);
                    source = MediaSource.CreateFromStorageFile(f);
                }
                else source = MediaSource.CreateFromUri(new Uri(t.Url));
            }
            catch (Exception ex) { Error = Rocka.Falhas.Say(ex); Tell(); return; }
            MediaPlaybackItem item = new MediaPlaybackItem(source);
            MediaItemDisplayProperties d = item.GetDisplayProperties();
            d.Type = MediaPlaybackType.Music;
            d.MusicProperties.Title = t.Title ?? string.Empty;
            d.MusicProperties.Artist = t.Artist ?? string.Empty;
            Uri cover;
            if (!string.IsNullOrEmpty(t.Cover) && Uri.TryCreate(t.Cover, UriKind.Absolute, out cover)) d.Thumbnail = RandomAccessStreamReference.CreateFromUri(cover);
            item.ApplyDisplayProperties(d);
            Media.Source = item;
            Media.Play();
            Tell();
        }

        public static void Toggle()
        {
            if (Current == null) return;
            if (Playing) Media.Pause(); else Media.Play();
        }

        public static void Stop()
        {
            Media.Pause();
            Tell();
        }

        /// <summary>Nothing left to play here (a YouTube song takes over): the lock screen's next/previous no longer start a song.</summary>
        public static void Clear()
        {
            Media.Pause();
            Media.Source = null;
            _queue = new List<Track>();
            _at = -1;
            Tell();
        }

        public static async Task NextAsync()
        {
            if (_queue.Count == 0) return;
            if (Current != null && Current.Kind == Kind.Radio) return;   // a station has no "next"
            if (_at + 1 >= _queue.Count) { Media.Pause(); Tell(); return; }
            _at++;
            await OpenAsync();
        }

        public static async Task PreviousAsync()
        {
            if (_queue.Count == 0 || (Current != null && Current.Kind == Kind.Radio)) return;
            if (Media.PlaybackSession.Position.TotalSeconds > 4 || _at == 0) { Media.PlaybackSession.Position = TimeSpan.Zero; return; }
            _at--;
            await OpenAsync();
        }
    }
}

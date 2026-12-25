using System;
using System.Collections.Generic;
using System.Linq;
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

        public static Track Current { get { lock (Sync) return _at >= 0 && _at < _queue.Count ? _queue[_at] : null; } }
        private static readonly object Sync = new object();   // the page and the lock screen both change the queue
        public static bool Playing { get { return Media.PlaybackSession.PlaybackState == MediaPlaybackState.Playing || Media.PlaybackSession.PlaybackState == MediaPlaybackState.Opening || Media.PlaybackSession.PlaybackState == MediaPlaybackState.Buffering; } }
        public static string Error { get; private set; }

        static Player()
        {
            Media.CommandManager.IsEnabled = true;
            Media.CommandManager.NextBehavior.EnablingRule = MediaCommandEnablingRule.Always;
            Media.CommandManager.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
            Media.CommandManager.NextReceived += (s, e) => { e.Handled = true; var go = NextAsync(); };
            Media.CommandManager.PreviousReceived += (s, e) => { e.Handled = true; var go = PreviousAsync(); };
            // the lock screen's play, after an end or a failure, opens it anew as the page's does
            Media.CommandManager.PlayReceived += (s, e) => { if (Current != null && (_ended || Error != null)) { e.Handled = true; var again = OpenAsync(); } };
            Media.MediaEnded += (s, e) => { if (_sourceRun == _run) { var go = EndedAsync(); } };   // not the one that was left just now
            Media.MediaOpened += (s, e) => { if (_sourceRun == _run) Opened(); else _early = _run; };
            Media.PlaybackSession.PositionChanged += (s, e) => Heard(false);
#if DEBUG
            Media.IsMuted = true;   // the tests on the PC make no noise
#endif
            Media.MediaFailed += (s, e) => { Error = e.ErrorMessage; Tell(); };
            Media.PlaybackSession.PlaybackStateChanged += (s, e) => { if (s.PlaybackState == MediaPlaybackState.Paused) Heard(true); Tell(); };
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
            Heard(true);
            lock (Sync)
            {
                _queue = new List<Track>(queue);
                _order = null;
                _at = at;
                if (Shuffle && Current != null && Current.Kind != Kind.Episode) Mix();   // episodes keep their order
                QueueVersion++;
            }
            await OpenAsync();
        }

        // ---- the queue, as the person sees and changes it (from the UI thread) ----

        public static int QueueVersion { get; private set; }
        public static int At { get { return _at; } }
        public static List<Track> Queue { get { lock (Sync) return new List<Track>(_queue); } }
        private static List<Track> _order;   // the list's own order, while it plays shuffled

        public static bool Shuffle { get; private set; }
        public static int Repeat { get; private set; }   // 0 no, 1 the whole list, 2 this one

        public static void SetShuffle(bool on)
        {
            lock (Sync)
            {
            Shuffle = on;
            Track t = Current;
            if (on) Mix();
            else if (_order != null)
            {
                // back to the list's order, without what was taken out meanwhile and with what was put in at the end
                List<Track> back = _order.Where(_queue.Contains).ToList();
                back.AddRange(_queue.Where(x => !_order.Contains(x)));
                _queue = back;
                _order = null;
                _at = t == null ? -1 : _queue.IndexOf(t);
            }
            QueueVersion++;
            }
            Tell();
        }

        // what plays goes first and the rest after it in any order
        private static void Mix()
        {
            Track t = Current;
            if (t == null || _queue.Count < 2) return;
            if (_order == null) _order = new List<Track>(_queue);
            List<Track> rest = _queue.Where(x => x != t).ToList();
            Random any = new Random();
            for (int i = rest.Count - 1; i > 0; i--) { int j = any.Next(i + 1); Track x = rest[i]; rest[i] = rest[j]; rest[j] = x; }
            rest.Insert(0, t);
            _queue = rest;
            _at = 0;
        }

        public static void SetRepeat(int how) { Repeat = how; Tell(); }

        /// <summary>Right after what plays now (or alone, when nothing does).</summary>
        public static async Task PlayNextAsync(Track t)
        {
            if (Current == null || Current.Kind == Kind.Radio) { await PlayAsync(new List<Track> { t }, 0); return; }
            if (Current.Kind == t.Kind && Current.Id == t.Id) return;
            lock (Sync)
            {
            Track now = Current;
            List<Track> q = new List<Track>(_queue);
            q.RemoveAll(x => x != now && x.Kind == t.Kind && x.Id == t.Id);
            q.Insert(q.IndexOf(now) + 1, t);
            _queue = q;
            _at = q.IndexOf(now);
            QueueVersion++;
            }
            Tell();
        }

        public static void Remove(Track t)
        {
            lock (Sync)
            {
            Track now = Current;
            if (t == now) return;
            List<Track> q = new List<Track>(_queue);
            q.Remove(t);
            _queue = q;
            _at = q.IndexOf(now);
            QueueVersion++;
            }
            Tell();
        }

        public static async Task JumpAsync(Track t)
        {
            Heard(true);
            lock (Sync)
            {
                int at = _queue.IndexOf(t);
                if (at < 0) return;
                _at = at;
            }
            await OpenAsync();
        }

        // ---- where it goes ----

        public static double Position { get { return Media.PlaybackSession.Position.TotalSeconds; } }
        public static double Length { get { Track t = Current; double d = Media.PlaybackSession.NaturalDuration.TotalSeconds; return t == null || t.Kind == Kind.Radio ? 0 : d > 0 && d < 360000 ? d : t.Seconds; } }

        public static void Seek(double seconds)
        {
            if (Current == null || Current.Kind == Kind.Radio || !_open) return;
            double end = Length;
            if (end > 0) seconds = Math.Min(seconds, end - 1);
            Media.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Max(0, seconds));
        }

        private static double? _rate;

        /// <summary>How fast episodes are spoken; music always plays as it is.</summary>
        public static double Rate
        {
            get
            {
                if (_rate == null) { object v; _rate = ApplicationData.Current.LocalSettings.Values.TryGetValue("velocidade", out v) && v is double ? (double)v : 1; }
                return _rate.Value;
            }
            set
            {
                _rate = value;
                ApplicationData.Current.LocalSettings.Values["velocidade"] = value;
                if (Current != null && Current.Kind == Kind.Episode) Media.PlaybackSession.PlaybackRate = value;
                Tell();
            }
        }

        private static bool _open;           // what is in Current is open and at its place: only now does its position mean something
        private static int _sourceRun = -1, _early = -1;   // the opening whose source is ready; one whose "opened" came before that
        private static bool _ended;          // it came to its end: play opens it from the start
        private static double _from;         // where the episode goes on from
        private static DateTime _noted;

        private static void Opened()
        {
            Track t = Current;
            if (t == null) return;
            try
            {
                if (_from > 0) Media.PlaybackSession.Position = TimeSpan.FromSeconds(_from);
                Media.PlaybackSession.PlaybackRate = t.Kind == Kind.Episode ? Rate : 1;
            }
            catch (Exception ex) { Rocka.Falhas.Write("abrir", ex, null); }
            _open = true;   // _from stays: if the system says "opened" once more, it goes to the same place
            Tell();
        }

        // written down every fifteen seconds and at each stop (now: at once, and into the file)
        private static void Heard(bool now)
        {
            Track t = Current;
            if (t == null || !_open || t.Kind == Kind.Radio) return;
            if (!now && (DateTime.UtcNow - _noted).TotalSeconds < 15) return;
            double at = Position;
            if (at < 5) return;
            _noted = DateTime.UtcNow;
            Task w = Escuta.NoteAsync(t, at, Length, false, true);
        }

        // ---- going to sleep ----

        private static Windows.System.Threading.ThreadPoolTimer _sleep;
        public static DateTime SleepAt { get; private set; }     // MinValue: no
        public static bool SleepAtEnd { get; private set; }

        /// <summary>minutes: 0 never, -1 when what plays ends.</summary>
        public static void SetSleep(int minutes)
        {
            _sleep?.Cancel();
            _sleep = null;
            SleepAt = DateTime.MinValue;
            SleepAtEnd = minutes < 0;
            if (minutes > 0)
            {
                SleepAt = DateTime.Now.AddMinutes(minutes);
                Windows.System.Threading.ThreadPoolTimer mine = null;
                mine = Windows.System.Threading.ThreadPoolTimer.CreateTimer(x => { if (x != _sleep) return; SleepAt = DateTime.MinValue; _sleep = null; Media.Pause(); Tell(); }, TimeSpan.FromMinutes(minutes));
                _sleep = mine;
            }
            Tell();
        }

        private static async Task EndedAsync()
        {
            Track t = Current;
            _open = false;
            _ended = true;
            if (t != null && t.Kind != Kind.Radio) await Escuta.NoteAsync(t, 0, 0, true, true);
            if (t != Current) return;   // something else was asked for meanwhile
            if (SleepAtEnd) { SleepAtEnd = false; Media.Pause(); Tell(); return; }
            if (Repeat == 2) { await OpenAsync(); return; }
            await NextAsync();
        }

        private static int _run;

        private static async Task OpenAsync()
        {
            Track t = Current;
            if (t == null) return;
            Error = null;
            _open = _ended = false;
            int run = ++_run;
            double from = t.Kind == Kind.Episode ? await Escuta.StoppedAtAsync(t) : 0;
            MediaSource source;
            try
            {
                if (t.Kind == Kind.Local)
                {
                    StorageFile f = t.File ?? await StorageFile.GetFileFromPathAsync(t.Id);
                    source = MediaSource.CreateFromStorageFile(f);
                }
                else if (t.Kind == Kind.Episode && Podcasts.Saved(t)) source = MediaSource.CreateFromStorageFile(await Podcasts.FileAsync(t));
                else source = MediaSource.CreateFromUri(new Uri(t.Url));
            }
            catch (Exception ex) { if (run == _run) { Error = Rocka.Falhas.Say(ex); Tell(); } return; }
            if (run != _run) return;   // something else was asked for while this one was being opened
            source.OpenOperationCompleted += (s, e) =>
            {
                if (e.Error != null || run != _run) return;
                _sourceRun = run;
                if (_early == run) Opened();
            };
            MediaPlaybackItem item = new MediaPlaybackItem(source);
            MediaItemDisplayProperties d = item.GetDisplayProperties();
            d.Type = MediaPlaybackType.Music;
            d.MusicProperties.Title = t.Title ?? string.Empty;
            d.MusicProperties.Artist = t.Artist ?? string.Empty;
            Uri cover;
            if (!string.IsNullOrEmpty(t.Cover) && Uri.TryCreate(t.Cover, UriKind.Absolute, out cover)) d.Thumbnail = RandomAccessStreamReference.CreateFromUri(cover);
            item.ApplyDisplayProperties(d);
            _from = from;
            Media.Source = item;
            Media.Play();
            if (t.Kind == Kind.Radio) { Task w = Escuta.NoteAsync(t, 0, 0, false, true); }
            Tell();
        }

        public static void Toggle()
        {
            if (Current == null) return;
            if (Playing) Media.Pause();
            else if (Error != null || Media.Source == null || _ended) { var again = OpenAsync(); }   // it had failed: opened anew
            else Media.Play();
        }

        public static void Stop()
        {
            Media.Pause();
            Tell();
        }

        /// <summary>Nothing left to play here (a YouTube song takes over): the lock screen's next/previous no longer start a song.</summary>
        public static void Clear()
        {
            Heard(true);
            _run++;
            _open = false;
            Media.Pause();
            Media.Source = null;
            lock (Sync) { _queue = new List<Track>(); _at = -1; }
            _order = null;
            QueueVersion++;
            _at = -1;
            Tell();
        }

        public static async Task NextAsync()
        {
            if (_queue.Count == 0) return;
            if (Current != null && Current.Kind == Kind.Radio) return;   // a station has no "next"
            Heard(true);
            bool more = true;
            lock (Sync)
            {
                if (_at + 1 < _queue.Count) _at++;
                else if (Repeat == 1) _at = 0;
                else more = false;
            }
            if (!more) { Media.Pause(); Tell(); return; }
            await OpenAsync();
        }

        public static async Task PreviousAsync()
        {
            if (_queue.Count == 0 || (Current != null && Current.Kind == Kind.Radio)) return;
            if (Media.PlaybackSession.Position.TotalSeconds > 4 || _at == 0) { Media.PlaybackSession.Position = TimeSpan.Zero; return; }
            Heard(true);
            lock (Sync) if (_at > 0) _at--;
            await OpenAsync();
        }
    }
}

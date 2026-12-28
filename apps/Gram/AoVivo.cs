using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.Networking;
using Windows.Networking.Sockets;
using Windows.UI.Core;

namespace Gram
{
    /// <summary>
    /// Instagram's live connection, open only while the app is on screen. It says "this conversation has something new"; the pages then
    /// read it as they always did, so a kind of message this file has never heard of still shows. Without it nothing is lost: the pages
    /// go on asking by themselves (ThreadPage, every ten seconds). A refused sign-in is not repeated: the account comes first.
    /// </summary>
    internal static class AoVivo
    {
        /// <summary>A conversation has something new; null: read all again. Seen: only a "seen". On the screen's thread.</summary>
        public static event Action<string, bool> Arrived;
        /// <summary>Someone else is writing, or stopped. On the screen's thread.</summary>
        public static event Action<Mqttot.Writing> Writes;
        /// <summary>The server is telling us what is new.</summary>
        public static bool On { get; private set; }

        private const int KeepAlive = 60;
        private static readonly object Gate = new object();
        private static CancellationTokenSource _run;
        private static CoreDispatcher _screen;
        private static bool _attached, _visible, _refused;
        private static long _seq, _at;
        private static DateTime _pointed, _notBefore;

        /// <summary>News may be read now. After "too many requests" or a refusal, no reading that nobody asked for by touch.</summary>
        public static bool MayRead { get { return DateTime.UtcNow >= _notBefore; } }

        /// <summary>How the last reading of messages went (Ig.Check).</summary>
        public static void Answered(int status, bool ok) { _notBefore = ok ? DateTime.MinValue : DateTime.UtcNow.AddMinutes(status == 429 || status >= 500 || status == 0 ? 2 : 30); }

        // to the file and to the diagnostics line; never a key or a word of a message
        private static void Note(string line) { Ui.Trace(line); Ig.LastLog += line + "\n"; }

        private static bool Mine(CancellationToken stop) { return _run != null && _run.Token == stop; }   // inside the lock

        /// <summary>Where the inbox just read stands: news are asked from there on.</summary>
        public static void Point(string seq, string at)
        {
            long s, a;
            if (!long.TryParse(seq, out s) || s <= 0) return;
            if (!long.TryParse(at, out a)) a = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (Gate) { if (s < _seq) return; _seq = s; _at = a; _pointed = DateTime.UtcNow; }
        }

        /// <summary>From a page with messages, on the screen's thread; as often as it likes.</summary>
        public static void Start()
        {
#if DEBUG
            if (Ig.Fake) return;
#endif
            if (!_attached)
            {
                _attached = true;
                CoreWindow window = CoreWindow.GetForCurrentThread();
                _visible = window.Visible;
                _screen = window.Dispatcher;
                CoreApplication.EnteredBackground += (s, e) => { _visible = false; Stop(); };
                CoreApplication.LeavingBackground += (s, e) => { _visible = true; Go(); };
            }
            Go();
        }

        /// <summary>The session ended: another one starts clean.</summary>
        public static void Forget() { Stop(); lock (Gate) { _seq = 0; _at = 0; _refused = false; _notBefore = DateTime.MinValue; } }

        /// <summary>The same account with a newer sign-in.</summary>
        public static void Renew() { Forget(); if (_attached) Go(); }

        private static void Go()
        {
            lock (Gate)
            {
                if (_run != null || _refused || !_visible || !Core.Ready || Core.Client == null) return;
                _run = new CancellationTokenSource();
                CancellationToken stop = _run.Token;
                Task.Run(() => LoopAsync(stop));
            }
        }

        private static void Stop()
        {
            CancellationTokenSource run;
            lock (Gate) { run = _run; _run = null; On = false; }
            if (run != null) run.Cancel();   // not disposed: the loop may still be looking at it
        }

        private static async Task LoopAsync(CancellationToken stop)
        {
            int failures = 0;
            while (!stop.IsCancellationRequested)
            {
                DateTime began = DateTime.UtcNow;
                try { await OneAsync(stop).ConfigureAwait(false); }
                catch (RefusedException ex) { Note("ao vivo: recusado " + ex.Message); lock (Gate) { if (Mine(stop)) { _refused = true; _run = null; On = false; } } return; }
                catch (IgException ex)
                {
                    Note("ao vivo: caixa " + ex.Status);
                    // refused for good (signed out, a check to do): the pages say it; busy: a long wait
                    if (ex.NeedsLogin || (ex.Status != 429 && ex.Status < 500 && ex.Status != 0)) { lock (Gate) { if (Mine(stop)) { _refused = true; _run = null; On = false; } } return; }
                    failures = Math.Max(failures, 2);
                }
                catch (Exception ex) { if (!stop.IsCancellationRequested) Note("ao vivo: " + ex.GetType().Name + " " + ex.Message); }
                if (stop.IsCancellationRequested) return;
                lock (Gate) { if (!Mine(stop)) return; On = false; }
                failures = (DateTime.UtcNow - began).TotalMinutes > 2 ? 0 : failures + 1;
                int wait = failures == 0 ? 3 : failures == 1 ? 10 : failures == 2 ? 30 : failures < 6 ? 120 : 600;
                try { await Task.Delay(TimeSpan.FromSeconds(wait), stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }

        private sealed class RefusedException : Exception { public RefusedException(string m) : base(m) { } }

        private static async Task OneAsync(CancellationToken stop)
        {
            var client = Core.Client;
            if (client == null || !Core.Ready) return;
            // the page is usually reading the inbox at this same moment: its answer is waited for, not asked for twice
            for (int i = 0; i < 20 && Interlocked.Read(ref _seq) == 0; i++) await Task.Delay(500, stop).ConfigureAwait(false);
            if (Interlocked.Read(ref _seq) == 0) await Ig.InboxAsync().ConfigureAwait(false);   // it leaves the point behind
            Mqttot.Keys keys = client.LiveKeys();
            if (keys == null || Interlocked.Read(ref _seq) == 0) throw new RefusedException("sem sessão ou sem ponto");

            using (StreamSocket socket = new StreamSocket())
            using (CancellationTokenSource mine = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                socket.Control.NoDelay = true;
                await socket.ConnectAsync(new HostName("edge-mqtt.facebook.com"), "443", SocketProtectionLevel.Tls12).AsTask(Limit(mine, 20)).ConfigureAwait(false);
                // cancelling closes the socket: the read that is waiting ends with an error
                using (mine.Token.Register(() => { try { socket.Dispose(); } catch (Exception) { } }))
                {
                    Stream input = socket.InputStream.AsStreamForRead(16384);
                    SemaphoreSlim one = new SemaphoreSlim(1, 1);
                    Func<byte[], Task> send = async b =>
                    {
                        await one.WaitAsync(mine.Token).ConfigureAwait(false);
                        try { await socket.OutputStream.WriteAsync(b.AsBuffer()).AsTask(mine.Token).ConfigureAwait(false); }
                        finally { one.Release(); }
                    };
                    long heard = DateTime.UtcNow.Ticks;
                    Task pings = null;
                    try
                    {
                        await send(Mqttot.Connect(keys, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() & 0xFFFFFFFF, KeepAlive)).ConfigureAwait(false);
                        // silent for longer than two pings: the network is gone without saying so
                        pings = Task.Run(async () =>
                        {
                            try
                            {
                                while (true)
                                {
                                    await Task.Delay(TimeSpan.FromSeconds(20), mine.Token).ConfigureAwait(false);
                                    double silent = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - Interlocked.Read(ref heard)).TotalSeconds;
                                    if (silent > 100 || (!On && silent > 30)) { Close(mine); return; }
                                    if (On && silent > 35) await send(Mqttot.Ping()).ConfigureAwait(false);
                                }
                            }
                            catch (Exception) { Close(mine); }
                        });

                        int id = 0;
                        while (true)
                        {
                            Mqttot.Packet p = await Mqttot.ReadAsync(input).ConfigureAwait(false);
                            if (p == null) throw new IOException("o servidor fechou");
                            if (stop.IsCancellationRequested) return;
                            Interlocked.Exchange(ref heard, DateTime.UtcNow.Ticks);
                            if (p.Type == 2)
                            {
                                int code = p.Body.Length > 1 ? p.Body[1] : 255;
                                if (code == 3) throw new IgException("servidor ocupado", false, 503);
                                if (code != 0) throw new RefusedException("código " + code);
                                await send(Mqttot.Publish(Mqttot.IrisSub, Iris(keys), ++id)).ConfigureAwait(false);
                                await send(Mqttot.Publish(Mqttot.RealtimeSub, Mqttot.TypingText(keys.UserId), ++id)).ConfigureAwait(false);
                                await send(Mqttot.Publish(Mqttot.Pubsub, Mqttot.PeopleText(keys.UserId), ++id)).ConfigureAwait(false);
                            }
                            else if (p.Type == 3)
                            {
                                Mqttot.Message m = null;
                                try { m = Mqttot.Read(p); } catch (Exception ex) { Note("ao vivo: não li " + ex.GetType().Name); }
                                if (m == null) continue;
                                if (m.Answer) await send(Mqttot.Received(m.Id)).ConfigureAwait(false);
                                if (m.Topic == Mqttot.IrisAnswer)
                                {
                                    if (Mqttot.Refused(m.Text))
                                    {
                                        // our point is too old: the inbox is read again, and asked from there; the loop waits before the next try
                                        lock (Gate) _seq = 0;
                                        Tell(null, false);
                                        throw new IOException("ponto antigo");
                                    }
                                    if (!On) { Note("ao vivo: ligado"); bool old; lock (Gate) { if (!Mine(stop)) return; On = true; old = (DateTime.UtcNow - _pointed).TotalSeconds > 30; } if (old) Tell(null, false); }   // from a fresh point the server itself tells what came since
                                }
                                else Hear(m, keys.UserId.ToString());
                            }
                        }
                    }
                    finally { Close(mine); }
                }
            }
        }

        private static void Close(CancellationTokenSource c) { try { c.Cancel(); } catch (ObjectDisposedException) { } }

        private static CancellationToken Limit(CancellationTokenSource of, int seconds)
        {
            CancellationTokenSource t = CancellationTokenSource.CreateLinkedTokenSource(of.Token);
            t.CancelAfter(TimeSpan.FromSeconds(seconds));
            return t.Token;
        }

        private static string Iris(Mqttot.Keys keys) { lock (Gate) return Mqttot.IrisText(_seq, _at, keys.AppVersion); }

        private static void Hear(Mqttot.Message m, string me)
        {
            Mqttot.Writing w = Mqttot.WritingOf(m.Text);
            if (w != null) { if (w.User != me) Screen(() => { Action<Mqttot.Writing> h = Writes; if (h != null) h(w); }); return; }
            if (m.Topic != Mqttot.MessageSync) return;
            long seq = Mqttot.SeqOf(m.Text);
            lock (Gate) if (seq > _seq) { _seq = seq; _at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
            foreach (Mqttot.News n in Mqttot.NewsOf(m.Text, me)) Tell(n.Thread, n.Seen);
        }

        private static void Tell(string thread, bool seen) { Screen(() => { Action<string, bool> h = Arrived; if (h != null) h(thread, seen); }); }

        private static void Screen(Action what)
        {
            CoreDispatcher d = _screen;
            if (d == null) return;
            var run = d.RunAsync(CoreDispatcherPriority.Normal, () => { try { if (_visible) what(); } catch (Exception ex) { Note("ao vivo: página " + ex.Message); } });
        }
    }
}

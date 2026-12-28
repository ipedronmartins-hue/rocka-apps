using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using System.Threading.Tasks;

namespace Xis
{
    // One list of posts: what was kept on the phone first, then X asked quietly (new posts go on top, the place in the list stays),
    // and the next page when the end comes in sight.
    internal sealed class Feed
    {
        public readonly ObservableCollection<Tweet> Items = new ObservableCollection<Tweet>();
        private readonly HashSet<string> _ids = new HashSet<string>();
        private readonly Func<string, Task<TweetPage<Tweet>>> _fetch;
        private readonly string _keep;
        private string _next;
        private bool _busy;
        public bool Started;
        /// <summary>Each answer is the whole list, in its own order: it takes the place of the last one.</summary>
        public bool Whole;
        private static bool _timed;

        /// <summary>A person's own page: shows their posts even when they are silenced or blocked.</summary>
        public bool Theirs;

        // the lists alive, for what must leave all of them at once
        private static readonly List<WeakReference<Feed>> All = new List<WeakReference<Feed>>();

        public Feed(string keep, Func<string, Task<TweetPage<Tweet>>> fetch)
        {
            _keep = keep; _fetch = fetch;
            Feed gone;
            All.RemoveAll(w => !w.TryGetTarget(out gone));
            All.Add(new WeakReference<Feed>(this));
        }

        /// <summary>Takes out of every list what is not to be seen any more (a post taken down, a person silenced or blocked).</summary>
        public static void Sift()
        {
            foreach (WeakReference<Feed> w in All.ToList())
            {
                Feed f;
                if (!w.TryGetTarget(out f)) continue;
                bool some = false;
                for (int i = f.Items.Count - 1; i >= 0; i--)
                {
                    Tweet t = f.Items[i];
                    if (!XApi.Hidden(t, f.Theirs)) continue;
                    f.Items.RemoveAt(i);
                    f._ids.Remove(t.Id);   // a person let back in brings their posts back
                    some = true;
                }
                if (f._keep == null) continue;
                if (some) { Task keep = XApi.KeepAsync(f._keep, f.Items); f.ShareOut(); }
                else if (f.Items.Count == 0) { Task kept = SiftKeptAsync(f._keep); }   // not opened yet: its kept list would bring them back
            }
        }

        private static async Task SiftKeptAsync(string name)
        {
            List<Tweet> kept = await XApi.KeptAsync(name);
            int before = kept.Count;
            kept.RemoveAll(t => XApi.Hidden(t));
            if (kept.Count < before) await XApi.KeepAsync(name, kept);
        }

        private bool New(Tweet t) { return !XApi.Hidden(t, Theirs) && _ids.Add(t.Id); }

        /// <summary>Busy changes: true while X is asked with nothing on screen (only then the bar shows).</summary>
        public Action<bool> Busy = b => { };
        public Action<Exception> Failed = e => { };

        private int _turn;   // an answer that comes after a Reset belongs to the account that left

        /// <summary>Empty again, as before the first StartAsync (another account signed in).</summary>
        public void Reset()
        {
            _turn++;
            Items.Clear(); _ids.Clear();
            _next = null; _busy = false; Started = false; _fails = 0; _retryAt = DateTime.MinValue;
        }

        public async Task StartAsync()
        {
            if (Started) return;
            Started = true;
            if (_keep != null && Items.Count == 0)
            {
                int turn = _turn;
                List<Tweet> kept = await XApi.KeptAsync(_keep);
                if (turn != _turn) return;
                foreach (Tweet t in kept) if (New(t)) Items.Add(t);
                XApi.Log("arranque: lista guardada (" + Items.Count + ") aos " + App.Clock.ElapsedMilliseconds + " ms");
                // young enough: shown as it is, nothing asked (pull ↻ for new ones)
                if (Items.Count > 0 && await XApi.KeptAgeSecondsAsync(_keep) < 180) return;
            }
            await RefreshAsync(false);
        }

        public async Task RefreshAsync(bool asked)
        {
            if (_busy) return;
            if (!asked && Items.Count > 0 && XApi.RateLeft < 3) return;   // X is near its limit: the kept list will do
            _busy = true;
            int turn = _turn;
            bool loud = asked || Items.Count == 0;
            if (loud) Busy(true);
            try
            {
                TweetPage<Tweet> page = await _fetch(null);
                if (turn != _turn) return;
                if (Items.Count == 0 || Whole || asked && Items.Count > 0 && !Overlaps(page))
                {
                    // nothing on screen, or so much is new that nothing joins: the list starts over
                    Items.Clear(); _ids.Clear();
                    foreach (Tweet t in page.Items) if (New(t)) Items.Add(t);
                    _next = page.Next;
                }
                else
                {
                    int at = 0;
                    foreach (Tweet t in page.Items) if (New(t)) Items.Insert(at++, t);
                    if (_next == null) _next = page.Next;
                }
                if (_keep != null) { Task keep = XApi.KeepAsync(_keep, Items); }
                if (_keep != null && !_timed) { _timed = true; XApi.Log("arranque: publicações do X aos " + App.Clock.ElapsedMilliseconds + " ms"); }
                ShareOut();
            }
            catch (Exception ex)
            {
                if (turn != _turn) return;
                if (Items.Count == 0) Started = false;   // coming back to the list asks again
                // quiet or not, a kept list that could not be renewed says so: otherwise it just shows the same posts
                bool login = ex is XException && ((XException)ex).NeedsLogin;
                if (loud || login) Failed(ex);
                else if (_keep != null) Failed(new XException(Rocka.Lang.L("Não atualizou: estás a ver a lista guardada. ") + Rocka.Falhas.Say(ex)));
            }
            finally { if (loud) Busy(false); if (turn == _turn) _busy = false; }
        }

        // what the live tile, the Social app and the Cortana show of this list
        private void ShareOut()
        {
            if (_keep != null && _keep.StartsWith("following", StringComparison.Ordinal)) XNotify.UpdateTile(Items);   // the live tile shows the newest of "a seguir"
            if (_keep != null)
            {
                // and the Social app mixes the timeline last loaded ("para ti" or "a seguir") with the other apps
                Task share = Rocka.SocialPost.WriteAsync("x", Items.Take(60).Select(t => new Rocka.SocialPost
                {
                    Who = t.Name, Handle = "@" + t.Handle, Face = t.AvatarUrl, Text = t.Text, Image = t.PhotoUrl,
                    Link = "https://x.com/" + t.Handle + "/status/" + t.Id, Time = t.Time.ToUnixTimeSeconds()
                }).ToList());
                // the people of "a seguir" for the Cortana (pessoas-x.json, written only by X): who posted, by their handle
                if (_keep.StartsWith("following", StringComparison.Ordinal))
                {
                    Task people = Rocka.PessoaRede.WriteAsync("x", Items.Where(t => !string.IsNullOrEmpty(t.Handle)).GroupBy(t => t.Handle).Select(g => g.First()).Select(t => new Rocka.PessoaRede
                    {
                        Id = t.Handle, Name = t.Name, Handle = "@" + t.Handle, Photo = t.AvatarUrl,
                        Open = "rocka-x:?abrir&user=" + Uri.EscapeDataString(t.Handle)
                    }));
                }
            }
        }

        private bool Overlaps(TweetPage<Tweet> page)
        {
            foreach (Tweet t in page.Items) if (_ids.Contains(t.Id)) return true;
            return false;
        }

        private DateTime _retryAt = DateTime.MinValue;
        private int _fails;

        public async Task MoreAsync()
        {
            if (_busy || _next == null || DateTime.UtcNow < _retryAt) return;
            _busy = true;
            int turn = _turn;
            try
            {
                TweetPage<Tweet> page = await _fetch(_next);
                if (turn != _turn) return;
                foreach (Tweet t in page.Items) if (New(t)) Items.Add(t);
                _next = page.Items.Count > 0 ? page.Next : null;
                _fails = 0;
            }
            catch (Exception ex)
            {
                if (turn != _turn) return;
                _fails++;
                _retryAt = DateTime.UtcNow.AddSeconds(Math.Min(60, 5 << Math.Min(_fails - 1, 4)));
                Failed(ex);
            }
            finally { if (turn == _turn) _busy = false; }
        }
    }
}

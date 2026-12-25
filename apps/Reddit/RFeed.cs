using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;

namespace Reddit
{
    // One list of posts: the kept one first (home only), then Reddit asked quietly, and the next page when the end comes in sight.
    internal sealed class RFeed
    {
        public readonly ObservableCollection<RPost> Items = new ObservableCollection<RPost>();
        private readonly HashSet<string> _ids = new HashSet<string>();
        private readonly Func<string, Task<RPage<RPost>>> _fetch;
        private readonly bool _keep;
        private string _after;
        private bool _busy;
        public bool Started;
        public Action<bool> Busy = b => { };
        public Action<Exception> Failed = e => { };
        public Action<string> Note = s => { };   // null: nothing to say

        public RFeed(Func<string, Task<RPage<RPost>>> fetch, bool keep = false) { _fetch = fetch; _keep = keep; }

        public async Task StartAsync()
        {
            if (Started) return;
            Started = true;
            if (_keep) foreach (RPost p in await RApi.KeptAsync()) if (_ids.Add(p.Id)) Items.Add(p);
            await RefreshAsync(Items.Count == 0);
            if (Items.Count == 0) Started = false;   // nothing came: coming back to the page asks again
        }

        /// <summary>loud: the bar shows (asked for, or nothing on screen); the list starts over with what Reddit gives now.</summary>
        public async Task RefreshAsync(bool loud)
        {
            if (_busy) return;
            _busy = true;
            if (loud) Busy(true);
            try
            {
                RPage<RPost> page = await _fetch(null);
                Items.Clear(); _ids.Clear();
                foreach (RPost p in page.Items) if (_ids.Add(p.Id)) Items.Add(p);
                _after = page.After;
                Note(page.Note);
                if (_keep)
                {
                    Task keep = RApi.KeepAsync(Items);
                    // the home feed, for the Social app (title and text, the picture, the subreddit)
                    List<Rocka.SocialPost> social = new List<Rocka.SocialPost>();
                    foreach (RPost p in Items)
                        social.Add(new Rocka.SocialPost
                        {
                            Who = "r/" + p.Sub, Handle = "u/" + p.Author,
                            Text = p.Title + (string.IsNullOrWhiteSpace(p.SelfText) ? string.Empty : "\n" + p.SelfText),
                            Image = p.ImageUrl, Link = p.Permalink.StartsWith("http", StringComparison.Ordinal) ? p.Permalink : "https://www.reddit.com" + p.Permalink, Time = p.Created.ToUnixTimeSeconds()
                        });
                    Task share = Rocka.SocialPost.WriteAsync("reddit", social);
                    List<Rocka.TileItem> tile = new List<Rocka.TileItem>();
                    foreach (RPost p in Items)
                    {
                        if (tile.Count >= 5) break;
                        tile.Add(new Rocka.TileItem { Head = "r/" + p.Sub, Body = p.Title, ImageUrl = p.ImageUrl });
                    }
                    Task live = Rocka.LiveTile.ShowAsync(tile);
                }
            }
            catch (Exception ex)
            {
                // quiet or not, the home page says it could not update: otherwise it just keeps showing the same kept posts
                bool login = ex is RedditException && ((RedditException)ex).NeedsLogin;
                if (loud || login) Failed(ex);
                else if (_keep) Failed(new RedditException("Não atualizou: estás a ver a lista guardada. " + Rocka.Falhas.Say(ex)));
            }
            finally { if (loud) Busy(false); _busy = false; }
        }

        /// <summary>The newest posts, put on top of what is there (not clearing it): used when the app comes back after a while.</summary>
        public async Task TopUpAsync()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                RPage<RPost> page = await _fetch(null);
                if (page.Note != null) return;   // "hot" instead of the order asked for: not mixed into this list
                int at = 0;
                foreach (RPost p in page.Items) if (_ids.Add(p.Id)) Items.Insert(at++, p);
            }
            catch (Exception) { }
            finally { _busy = false; }
        }

        private DateTime _retryAt = DateTime.MinValue;
        private int _fails;

        public async Task MoreAsync()
        {
            if (_busy || _after == null || DateTime.UtcNow < _retryAt) return;
            _busy = true;
            try
            {
                RPage<RPost> page = await _fetch(_after);
                foreach (RPost p in page.Items) if (_ids.Add(p.Id)) Items.Add(p);
                _after = page.Items.Count > 0 ? page.After : null;
                _fails = 0;
            }
            catch (Exception ex)
            {
                _fails++;
                _retryAt = DateTime.UtcNow.AddSeconds(Math.Min(60, 5 << Math.Min(_fails - 1, 4)));   // not again at once for every row that scrolls by
                Failed(ex);
            }
            finally { _busy = false; }
        }
    }
}

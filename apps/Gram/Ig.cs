using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Insta10.ProtocolProbe.Direct;
using Insta10.ProtocolProbe.Discovery;
using Insta10.ProtocolProbe.Feed;
using Insta10.ProtocolProbe.Stories;

namespace Gram
{
    public sealed class IgException : Exception
    {
        public bool NeedsLogin;
        public int Status;
        public bool Unsure;   // it may have been done: the words say so, and nothing is repeated by itself
        public IgException(string message, bool needsLogin = false, int status = 0) : base(message) { NeedsLogin = needsLogin; Status = status; }
    }

    // What the pages ask of Instagram. The asking itself is done by the Insta10 engine (Core.Client); here its answers are turned into
    // the small objects the pages draw. Versions 1.0.x talked to the website's addresses with code of our own: signing in, the feed and
    // explore worked, the rest did not, and repeating refused requests under another name put the account at risk. That code is gone.
    internal static partial class Ig
    {
        public static string LastLog = string.Empty;   // the last few requests and how they went, for the diagnostics line

        // ---- off the screen's thread: the engine downloads and reads Instagram's answers (hundreds of KB of JSON) in the background;
        // only the light conversion to Gram's models comes back to the screen. Each call is timed for the diagnostics line.
        private static async Task<T> Off<T>(Func<Task<T>> work, [System.Runtime.CompilerServices.CallerMemberName] string who = "")
        {
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            try { return await Task.Run(work); }
            finally { Perf.Note(who, clock.ElapsedMilliseconds); }
        }

        private static async Task Off(Func<Task> work, [System.Runtime.CompilerServices.CallerMemberName] string who = "")
        {
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            try { await Task.Run(work); }
            finally { Perf.Note(who, clock.ElapsedMilliseconds); }
        }

        public static string MyId { get { return Core.UserId; } }
        public static string MyName { get { return Core.Username; } }

        private static void Log(string what, uint status, string message)
        {
            Ui.Trace("pedido: " + what + " -> " + status + (string.IsNullOrWhiteSpace(message) ? string.Empty : " | " + (message.Length > 140 ? message.Substring(0, 140) : message)));
            LastLog = (LastLog.Length > 1600 ? LastLog.Substring(LastLog.Length - 1100) : LastLog)
                + DateTime.Now.ToString("HH:mm:ss") + " " + status + " " + what + (string.IsNullOrWhiteSpace(message) ? string.Empty : " | " + message) + "\n";
        }

        // every answer of the engine carries the HTTP status and Instagram's own words; anything but success becomes one clear sentence
        private static void Check(string what, uint status, bool ok, string message)
        {
            Log(what, status, ok ? null : message);
            if (what == "mensagens" || what == "conversa") AoVivo.Answered((int)status, ok);
            if (ok) { if (!SharedSession.IsDirect && Core.Ready) Rocka.Passos.Session("gram", "gram.entrar", true); return; }   // one writer: the Gram, whose account it is
            bool login;
            string sentence = Friendly.Explain(what, status, message, out login);
            if (login && !SharedSession.IsDirect && Core.Ready) Rocka.Passos.Session("gram", "gram.entrar", false);
            throw new IgException(sentence, login, (int)status);
        }

        // ---- what goes into a conversation: "not sent" is said only when it surely was not. The line cut, no answer, a fault of the server
        // or a page of another kind leave it unknown, and a second try has another number: it would be a second message.

        private static bool Doubt(InstagramDirectSendResult r) { return !r.IsProved && !r.NotPosted && (r.IsSuccess || r.StatusCode >= 500 || r.StatusCode == 408); }

        private static bool Doubt(Exception ex)
        {
            if (ex is IgException || ex.Data.Contains("notposted") || Rocka.Falhas.NeverLeft(ex)) return false;
            return ex is TimeoutException || (unchecked((uint)ex.HResult) & 0xFFFFF000) == 0x80072000;
        }

        private static IgException Unknown(string what, uint status, string message)
        {
            Log(what, status, message ?? "sem prova");
            return new IgException(Rocka.Lang.L("O Instagram não confirmou. Pode ter sido enviado: vê na conversa antes de repetir."), false, (int)status) { Unsure = true };
        }

        private static async Task Deliver(string what, Func<Task<InstagramDirectSendResult>> send)
        {
            InstagramDirectSendResult r;
            try { r = await Off(send, what); }
            catch (Exception ex) { if (Doubt(ex)) throw Unknown(what, 0, ex.GetType().Name); throw; }
            if (Doubt(r)) throw Unknown(what, r.StatusCode, r.Message);
            Check(what, r.StatusCode, r.IsSuccess, r.Message);
        }

        private static Insta10.ProtocolProbe.Protocol.InstagramProbeClient Client
        {
            get
            {
                if (Core.Client == null || !Core.Ready) throw new IgException("A sessão terminou. Entra de novo.", true);
                return Core.Client;
            }
        }

        public sealed class Page<T>
        {
            public List<T> Items = new List<T>();
            public string Next;     // null when there is no more
        }

        private static User UserOf(InstagramUserSummary u)
        {
            return u == null ? null : new User { Pk = u.Id, Username = u.Username, FullName = u.FullName, Pic = u.ProfilePictureUrl, Verified = u.IsVerified, Private = u.IsPrivate };
        }

        private static Post PostOf(InstagramFeedItem i)
        {
            if (i == null || string.IsNullOrWhiteSpace(i.Username)) return null;
            List<Slide> slides = new List<Slide>();
            if (i.CarouselItems != null && i.CarouselItems.Count > 0)
                foreach (InstagramCarouselItem c in i.CarouselItems) { if (!string.IsNullOrWhiteSpace(c.ImageUrl)) slides.Add(new Slide { ImageUrl = c.ImageUrl, VideoUrl = c.VideoUrl, KnownRatio = c.Ratio }); }
            if (slides.Count == 0 && !string.IsNullOrWhiteSpace(i.ImageUrl)) slides.Add(new Slide { ImageUrl = i.ImageUrl, VideoUrl = i.VideoUrl, KnownRatio = i.Ratio });
            if (slides.Count == 0) return null;
            return new Post
            {
                Raw = i,
                Pk = string.IsNullOrWhiteSpace(i.Pk) ? i.Id : i.Pk,
                Code = i.Code,
                User = new User { Pk = i.UserId, Username = i.Username, FullName = i.FullName, Pic = i.ProfilePictureUrl, Verified = i.IsVerified },
                Caption = i.Caption,
                TakenAt = i.TakenAt.ToUnixTimeSeconds(),
                Likes = i.LikeCount,
                Comments = i.CommentCount,
                Liked = i.HasLiked,
                Saved = i.HasViewerSaved,
                Slides = slides
            };
        }

        private static List<Post> PostsOf(IEnumerable<InstagramFeedItem> items)
        {
            List<Post> list = new List<Post>();
            HashSet<string> seen = new HashSet<string>();
            if (items == null) return list;
            foreach (InstagramFeedItem i in items)
            {
                Post p = PostOf(i);
                if (p != null && !string.IsNullOrEmpty(p.Pk) && seen.Add(p.Pk)) list.Add(p);
            }
            return list;
        }

        // ---- feed, stories, explore ----

#if DEBUG
        // on the PC, with no account: objects of the engine's own types, made the way Instagram's answers leave them (empty where it says nothing)
        public static bool Fake;
        private const string FakeImage = "ms-appdata:///local/demo/1.jpg";   // drawn by tools/shots.py
        private static string FakePicture(int n) { return "ms-appdata:///local/demo/" + (n % 6 + 1) + ".jpg"; }

        private static List<InstagramFeedItem> FakeItems()
        {
            List<InstagramFeedItem> list = new List<InstagramFeedItem>();
            for (int n = 0; n < 6; n++)
            {
                InstagramFeedItem i = new InstagramFeedItem { Id = "10" + n + "_5", Pk = "10" + n, Code = "c" + n, UserId = "7", Username = new[] { "marta.sails", "rui_hikes", "joana", "north.light", "tiago.p", "ines_draws" }[n % 6], ImageUrl = FakePicture(n), LikeCount = 48 + n * 37, CommentCount = 3 + n * 2 };
                if (n == 1) i.CarouselItems = new List<InstagramCarouselItem> { new InstagramCarouselItem { ImageUrl = FakePicture(3) }, new InstagramCarouselItem { ImageUrl = FakePicture(4), VideoUrl = "https://example.invalid/v.mp4" } };
                if (n == 2) i.ImageUrl = null;
                if (n != 1) i.Caption = n == 3 ? "Uma legenda bastante comprida, com mais do que duas linhas, para se ver onde as palavras param por cima da fotografia" : "Fim de tarde no farol";
                list.Add(i);
            }
            return list;
        }
#endif

        public static async Task<Page<Post>> FeedAsync(string next, bool pulled)
        {
#if DEBUG
            if (Fake) { await Task.Delay(300); return new Page<Post> { Items = PostsOf(FakeItems()), Next = null }; }
#endif
            InstagramFeedPage page = await Off(() => Client.GetTimelineFeedAsync(next, pulled && next == null));
            Check("feed", page.StatusCode, page.IsSuccess, page.Message);
            // what is paid for or merely suggested is left out: the feed is the people followed
            return new Page<Post> { Items = PostsOf(page.Items.Where(i => i != null && !i.EhInjetado)), Next = page.MoreAvailable ? page.NextMaxId : null };
        }

        public static async Task<List<Story>> StoriesAsync()
        {
#if DEBUG
            if (Fake)
            {
                await Task.Delay(200);
                return new[] { "ana", "rui", "marta", "tiago", "joana", "pedro", "luisa" }.Select((n, i) => new Story { Id = "7" + i, User = new User { Pk = "7" + i, Username = n, Pic = i == 2 ? null : FakePicture(i + 1) }, Seen = i > 3, Tray = new InstagramStoryTray { UserId = "7" + i, Username = n } }).ToList();
            }
#endif
            InstagramStoriesPage page = await Off(() => Client.GetStoriesTrayAsync());
            Check("stories", page.StatusCode, page.IsSuccess, page.Message);
            List<Story> list = new List<Story>();
            foreach (InstagramStoryTray t in page.Trays)
            {
                if (t == null || string.IsNullOrWhiteSpace(t.UserId) || t.EhSugestao) continue;
                list.Add(new Story { Id = t.UserId, User = new User { Pk = t.UserId, Username = t.Username, FullName = t.FullName, Pic = t.ProfileImageUrl, Verified = t.IsVerified }, Seen = !t.HasUnseen || SeenHere(t), Tray = t });
            }
            LastLog += "   > stories: " + list.Count + " de " + page.RawTrayCount + "\n";
            return SeenLast(list);
        }

        // ---- stories seen on this phone: Instagram takes a while to say so itself, so the app remembers it ----
        // per person: the newest picture seen (unix seconds) and when it was seen

        private static Dictionary<string, long[]> _seenHere;

        private static Dictionary<string, long[]> SeenStore
        {
            get
            {
                if (_seenHere != null) return _seenHere;
                _seenHere = new Dictionary<string, long[]>();
                object v = Windows.Storage.ApplicationData.Current.LocalSettings.Values["storiesSeen"];
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                foreach (string part in ((v as string) ?? string.Empty).Split('|'))
                {
                    string[] f = part.Split(',');
                    long upTo, at;
                    if (f.Length == 3 && long.TryParse(f[1], out upTo) && long.TryParse(f[2], out at) && now - at < 86400) _seenHere[f[0]] = new[] { upTo, at };
                }
                return _seenHere;
            }
        }

        /// <summary>Called when a person's stories were watched here: their ring goes grey and they go to the end of the row.</summary>
        public static void NoteSeen(Story story, List<Slide> slides)
        {
            if (story == null || story.HighlightId != null || string.IsNullOrEmpty(story.Id)) return;
            story.Seen = true;
            long upTo = 0;
            if (slides != null) foreach (Slide s in slides) if (s.TakenAt > upTo) upTo = s.TakenAt;
            SeenStore[story.Id] = new[] { upTo, DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
            List<string> parts = new List<string>();
            foreach (KeyValuePair<string, long[]> kv in SeenStore) parts.Add(kv.Key + "," + kv.Value[0] + "," + kv.Value[1]);
            Windows.Storage.ApplicationData.Current.LocalSettings.Values["storiesSeen"] = string.Join("|", parts);
        }

        private static bool SeenHere(InstagramStoryTray t)
        {
            long[] seen;
            if (!SeenStore.TryGetValue(t.UserId, out seen)) return false;
            if (t.Items.Count > 0)
            {
                long newest = 0;
                foreach (InstagramStoryItem i in t.Items) { long at = i.TakenAt.ToUnixTimeSeconds(); if (at > newest) newest = at; }
                return newest <= seen[0];   // nothing newer than what was watched
            }
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() - seen[1] < 6 * 3600;   // without the pictures to compare: trusted for a few hours
        }

        /// <summary>Not yet seen first, the seen ones after, each group in its own order, as in Instagram.</summary>
        public static List<Story> SeenLast(List<Story> list)
        {
            List<Story> sorted = new List<Story>();
            foreach (Story s in list) if (!s.Seen) sorted.Add(s);
            foreach (Story s in list) if (s.Seen) sorted.Add(s);
            return sorted;
        }

        /// <summary>The pictures and videos of a person's stories, and telling Instagram they were seen, as its own app does.</summary>
        /// <summary>Tells Instagram the pictures of a person's story were seen; it runs on its own, nothing waits for it.</summary>
        public static void MarkSeen(List<Slide> slides)
        {
            if (slides == null) return;
            List<InstagramStoryItem> items = new List<InstagramStoryItem>();
            foreach (Slide s in slides) { InstagramStoryItem raw = s.Raw as InstagramStoryItem; if (raw != null) items.Add(raw); }
            if (items.Count > 0) { Task done = MarkItemsSeenAsync(items); }
        }

        private static async Task MarkItemsSeenAsync(IList<InstagramStoryItem> items)
        {
            try { await Off(() => Client.MarkStoriesSeenAsync(items)); } catch (Exception) { }
        }

        /// <param name="markSeen">False when the stories are only being fetched ahead of time: they are not seen yet.</param>
        public static async Task<List<Slide>> StoryItemsAsync(Story story, bool markSeen = true)
        {
            InstagramStoryTray tray = story.Tray as InstagramStoryTray;
            IList<InstagramStoryItem> items = tray != null ? tray.Items : null;
            bool highlight = !string.IsNullOrEmpty(story.HighlightId);
            if (highlight) items = await HighlightItemsAsync(story);
            else
            {
                // The list of stories carries, at most, the first picture of each person. The whole set is always asked for; what came
                // with the list is only what is shown when that request fails.
                try
                {
                    InstagramStoriesPage page = await Off(() => Client.GetUserStoriesAsync(story.Id));
                    Check("stories de " + story.Name, page.StatusCode, page.IsSuccess, page.Message);
                    InstagramStoryTray got = page.Trays.FirstOrDefault();
                    if (got != null && got.Items != null && got.Items.Count > 0) items = got.Items;
                }
                catch (IgException ex)
                {
                    if (ex.NeedsLogin || items == null || items.Count == 0) throw;
                }
                Ui.Trace("stories de " + story.Name + ": " + (items == null ? 0 : items.Count) + " no total");
            }
            List<Slide> slides = new List<Slide>();
            if (items == null) return slides;
            foreach (InstagramStoryItem s in items)
                if (!string.IsNullOrWhiteSpace(s.ImageUrl)) slides.Add(new Slide { ImageUrl = s.ImageUrl, VideoUrl = s.VideoUrl, TakenAt = s.TakenAt.ToUnixTimeSeconds(), Raw = s });
            if (!highlight && markSeen) { Task seen = MarkItemsSeenAsync(items); }   // told in the background; a highlight is not a story to be marked as seen
            return slides;
        }

        /// <summary>A reel or post shared in a message, as a Post the post page can show (null when it is not one).</summary>
        public static Post PostFromShared(object shared)
        {
            InstagramFeedItem item = shared as InstagramFeedItem;
            return item == null ? null : PostOf(item);
        }

        /// <summary>The Post behind an instagram.com/reel/CODE or /p/CODE address: the code is the media id written in base 64.</summary>
        public static async Task<Post> PostFromLinkAsync(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Host.IndexOf("instagram.com", StringComparison.OrdinalIgnoreCase) < 0) return null;
            string[] parts = uri.AbsolutePath.Trim('/').Split('/');
            int at = Array.FindIndex(parts, x => x == "reel" || x == "reels" || x == "p" || x == "tv");
            if (at < 0 || at + 1 >= parts.Length) return null;
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
            string code = parts[at + 1];
            if (code.Length > 11) code = code.Substring(0, 11);   // private posts carry a longer code
            ulong id = 0;
            unchecked { foreach (char c in code) { int i = alphabet.IndexOf(c); if (i < 0) return null; id = id * 64 + (ulong)i; } }
            InstagramFeedItem item = await Off(() => Client.GetMediaInfoAsync(id.ToString()));
            return item == null ? null : PostOf(item);
        }

        // one page of the explore grid; Next is null when Instagram has no more, so the grid can scroll on without end
        public static async Task<Page<Post>> ExplorePageAsync(string next)
        {
#if DEBUG
            if (Fake) { await Task.Delay(200); return new Page<Post> { Items = PostsOf(FakeItems()), Next = null }; }
#endif
            var page = await Off(() => Client.GetExploreAsync(next));
            Check("explorar", page.StatusCode, page.StatusCode >= 200 && page.StatusCode < 300, page.Message);
            return new Page<Post> { Items = PostsOf(page.Items), Next = page.MoreAvailable && !string.IsNullOrWhiteSpace(page.NextMaxId) ? page.NextMaxId : null };
        }

        public static async Task<List<Post>> ExploreAsync()
        {
#if DEBUG
            if (Fake) { await Task.Delay(200); return PostsOf(FakeItems()); }
#endif
            var page = await Off(() => Client.GetExploreAsync());
            Check("explorar", page.StatusCode, page.StatusCode >= 200 && page.StatusCode < 300, page.Message);
            return PostsOf(page.Items);
        }

        // ---- a post ----

        public static async Task LikeAsync(Post p, bool like)
        {
            InstagramActionResult r = await Off(() => Client.SetMediaLikeAsync((InstagramFeedItem)p.Raw, like));
            Check(like ? "gosto" : "tirar gosto", r.StatusCode, r.IsSuccess, r.Message);
        }

        public static async Task SaveAsync(Post p, bool save)
        {
            InstagramActionResult r = await Off(() => Client.SetMediaSavedAsync((InstagramFeedItem)p.Raw, save));
            Check(save ? "guardar" : "tirar dos guardados", r.StatusCode, r.IsSuccess, r.Message);
        }

        private static string MediaId(Post p)
        {
            InstagramFeedItem raw = p.Raw as InstagramFeedItem;
            return raw != null && !string.IsNullOrWhiteSpace(raw.Id) ? raw.Id : p.Pk;
        }

        public static async Task<List<Comment>> CommentsAsync(Post p)
        {
            InstagramCommentsPage page = await Off(() => Client.GetMediaCommentsAsync(MediaId(p)));
            Check("comentários", page.StatusCode, page.IsSuccess, page.Message);
            List<Comment> list = new List<Comment>();
            foreach (InstagramComment c in page.Comments)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Username)) continue;
                list.Add(new Comment { User = new User { Pk = c.UserId, Username = c.Username, Pic = c.ProfilePictureUrl, Verified = c.IsVerified }, Text = c.Text ?? string.Empty, When = Ui.Ago(c.CreatedAt.ToUnixTimeSeconds()), Likes = (int)c.LikeCount });
            }
            return list;
        }

        public static async Task CommentAsync(Post p, string text)
        {
            InstagramActionResult r = await Off(() => Client.PostMediaCommentAsync(MediaId(p), text));
            Check("comentar", r.StatusCode, r.IsSuccess, r.Message);
        }

        // ---- people ----

        public static async Task<Profile> ProfileAsync(User who)
        {
#if DEBUG
            if (Fake) return new Profile { User = new User { Pk = "1", Username = "eu", FullName = "Nome de Teste", Pic = FakeImage }, Bio = string.Empty, Posts = 128, Followers = 342, Following = 291 };
#endif
            string pk = who.Pk;
            if (string.IsNullOrEmpty(pk) && !string.IsNullOrEmpty(who.Username))
            {
                User found = (await SearchAsync(who.Username)).FirstOrDefault(x => string.Equals(x.Username, who.Username, StringComparison.OrdinalIgnoreCase));
                if (found != null) pk = found.Pk;
            }
            if (string.IsNullOrEmpty(pk)) throw new IgException("Não encontrei esse perfil.");

            InstagramUserProfileResult r = await Off(() => Client.GetUserInfoAsync(pk));
            Check("perfil", r.StatusCode, r.IsSuccess && r.User != null, r.Message);
            InstagramUserProfile u = r.User;
            Profile p = new Profile
            {
                User = new User { Pk = string.IsNullOrWhiteSpace(u.Id) ? pk : u.Id, Username = u.Username ?? who.Username, FullName = u.FullName, Pic = u.ProfilePictureUrl ?? who.Pic, Verified = u.IsVerified, Private = u.IsPrivate },
                Bio = u.Biography ?? string.Empty,
                Link = u.ExternalUrl,
                Posts = u.MediaCount,
                Followers = u.FollowerCount,
                Following = u.FollowingCount,
                IFollow = u.IsFollowing,
                Requested = u.IsOutgoingRequest,
                FollowsMe = u.IsFollowedBy
            };
            if (!r.TemRelacionamento && pk != MyId)
            {
                try
                {
                    InstagramFriendshipResult f = await Off(() => Client.ObterRelacionamentoAsync(pk));
                    if (f.IsSuccess && f.HasFriendshipStatus) { p.IFollow = f.IsFollowing; p.Requested = f.IsOutgoingRequest; p.FollowsMe = f.IsFollowedBy; }
                }
                catch (Exception) { }
            }
            return p;
        }

        public static async Task<Page<Post>> UserPostsAsync(string userId, string next)
        {
            InstagramUserMediaPage page = await Off(() => Client.GetUserMediaAsync(userId, next));
            Check("publicações do perfil", page.StatusCode, page.IsSuccess, page.Message);
            return new Page<Post> { Items = PostsOf(page.Items), Next = page.MoreAvailable ? page.NextMaxId : null };
        }

        public static async Task FollowAsync(string userId, bool follow)
        {
            InstagramFriendshipResult r = await Off(() => Client.SetFollowAsync(userId, follow));
            Check(follow ? "seguir" : "deixar de seguir", r.StatusCode, r.IsSuccess, r.Message);
        }

        public static async Task<List<User>> SearchAsync(string query)
        {
            InstagramUserSearchResult r = await Off(() => Client.SearchUsersAsync(query));
            Check("procurar", r.StatusCode, r.IsSuccess, r.Message);
            return r.Users.Select(UserOf).Where(u => u != null && !string.IsNullOrWhiteSpace(u.Username)).ToList();
        }

        // ---- direct messages ----

        public static async Task<List<Thread>> InboxAsync()
        {
#if DEBUG
            if (Fake) { await Task.Delay(200); return LastInbox = new[] { "Marta", "Tiago", "Joana", "Rui", "Pedro" }.Select((n, i) => new Thread { Id = "t" + i, UserId = "9" + i, Title = n, Pic = i == 1 ? null : FakePicture(i + 2), Preview = i == 0 ? "Então, sábado sempre vais?" : "Tu: combinado", When = (i + 2) + " h", Unread = i == 0 || i == 2, Muted = i == 2 }).ToList(); }
#endif
            DateTime asked = DateTime.UtcNow;
            InstagramDirectInbox inbox = await Off(() => Client.GetDirectInboxAsync());
            Check("mensagens", inbox.StatusCode, inbox.IsSuccess, inbox.Message);
            AoVivo.Point(inbox.Seq, inbox.SnapshotAt);
            List<Thread> list = new List<Thread>();
            foreach (InstagramDirectThread t in inbox.Threads)
            {
                if (t == null || string.IsNullOrWhiteSpace(t.ThreadId)) continue;
                list.Add(new Thread
                {
                    Id = t.ThreadId,
                    UserId = t.UserId,
                    Title = !string.IsNullOrWhiteSpace(t.Title) ? t.Title : (t.Username ?? "conversa"),
                    Pic = t.AvatarUrl,
                    Preview = t.Preview ?? string.Empty,
                    When = Ui.Ago(t.LastActivity.ToUnixTimeSeconds()),
                    Unread = t.IsUnread,
                    Folder = t.Folder == 1 ? 1 : 0,
                    Muted = t.IsMuted,
                    Group = t.IsGroup
                });
            }
            KeepMutes(list, asked);
            LastInbox = list;
            return list;
        }

        /// <summary>Message requests (people the owner does not follow): accepted or deleted from the list itself.</summary>
        public static async Task<List<Thread>> RequestsAsync()
        {
            InstagramDirectInbox inbox = await Off(() => Client.GetDirectPendingInboxAsync());
            Check("pedidos de mensagem", inbox.StatusCode, inbox.IsSuccess, inbox.Message);
            List<Thread> list = new List<Thread>();
            foreach (InstagramDirectThread t in inbox.Threads)
            {
                if (t == null || string.IsNullOrWhiteSpace(t.ThreadId)) continue;
                list.Add(new Thread
                {
                    Id = t.ThreadId, UserId = t.UserId, Title = !string.IsNullOrWhiteSpace(t.Title) ? t.Title : (t.Username ?? "conversa"),
                    Pic = t.AvatarUrl, Preview = t.Preview ?? string.Empty, When = Ui.Ago(t.LastActivity.ToUnixTimeSeconds()), Unread = true, Folder = 2
                });
            }
            return list;
        }

        public static async Task<List<DirectItem>> ThreadAsync(string threadId)
        {
#if DEBUG
            if (Fake) { long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); return new List<DirectItem> { new DirectItem { Id = "1", From = "90", Text = "Olha só este sítio", Seconds = now - 900 }, new DirectItem { Id = "2", From = "90", PicUrl = FakeImage, Seconds = now - 880 }, new DirectItem { Id = "3", Mine = true, Text = "Que luz! Onde é?", Seconds = now - 600 }, new DirectItem { Id = "4", From = "90", Text = "Então, sábado sempre vais?", Seconds = now - 120 } }; }
#endif
            InstagramDirectThreadPage page = await Off(() => Client.GetDirectThreadAsync(threadId));
            Check("conversa", page.StatusCode, page.IsSuccess, page.Message);
            List<DirectItem> list = new List<DirectItem>();
            foreach (InstagramDirectMessage m in page.Messages)
            {
                if (m == null) continue;
                string text = m.Text;
                string pic = m.HasUsableMedia ? m.MediaUrl : null;
                // the engine's stand-in for a message it could not read says nothing; the type at least says what it was
                if (m.IsPlaceholder && pic != null) text = null;
                else if (m.IsPlaceholder || string.IsNullOrWhiteSpace(text)) text = "[" + (string.IsNullOrWhiteSpace(m.ItemType) ? "mensagem que esta app não lê" : m.ItemType) + "]";
                // a voice message: the bubble's own line says so (and plays it); no "[voice_media]" text
                if (!string.IsNullOrWhiteSpace(m.AudioUrl)) text = null;
                // something shared: whose it is and that it opens, under its picture
                if (!string.IsNullOrWhiteSpace(m.LinkUrl))
                {
                    string label = (string.IsNullOrWhiteSpace(m.SharedFrom) ? "partilha" : m.SharedFrom) + " · toca para abrir";
                    text = m.IsPlaceholder || string.IsNullOrWhiteSpace(text) || text.StartsWith("[", StringComparison.Ordinal) ? label : text + "\n" + label;
                }
                DirectItem d;
                list.Add(d = new DirectItem { ClientContext = m.ClientContext, VideoUrl = m.VideoUrl, AudioUrl = m.AudioUrl, AudioMs = m.AudioMs, ReplyText = m.ReplyText, ReplyMine = m.ReplyMine, Id = m.Id, Mine = m.IsMine, From = m.UserId, Text = text, PicUrl = pic, Link = m.LinkUrl, Shared = m.SharedMedia, Seconds = m.Timestamp.ToUnixTimeSeconds() }); d.SetReactions(m.Reactions, m.MyReaction);
            }
            List<DirectItem> ordered = list.OrderBy(x => x.Seconds).ToList();
            // "Visto" under the newest own message the other person has reached
            int seen = page.SeenItemId == null ? -1 : ordered.FindIndex(x => x.Id == page.SeenItemId);
            if (seen >= 0)
            {
                int lastMine = ordered.FindLastIndex(x => x.Mine);
                if (lastMine >= 0 && lastMine <= seen) ordered[lastMine].SetNote(Rocka.Lang.L("Visto"));
            }
            return ordered;
        }

        // ---- the conversation's actions ----

        public static async Task ReactAsync(string threadId, DirectItem item, string emoji)
        {
            bool remove = item.MyReaction == emoji;
            InstagramDirectSendResult r = await Off(() => Client.ReactToDirectItemAsync(threadId, item.Id, emoji, remove));
            Check(remove ? "tirar reação" : "reagir", r.StatusCode, r.IsSuccess, r.Message);
        }

        public static async Task UnsendAsync(string threadId, DirectItem item)
        {
            InstagramDirectSendResult r = await Off(() => Client.UnsendDirectItemAsync(threadId, item.Id, item.ClientContext));
            Check("anular envio", r.StatusCode, r.IsSuccess, r.Message);
        }

        public static async Task ReplyAsync(string threadId, DirectItem to, string text)
        {
            await Deliver("responder", () => Client.SendDirectReplyAsync(threadId, text, to.Id, to.ClientContext));
        }

        /// <summary>A voice message recorded on the phone (m4a) into a conversation.</summary>
        public static async Task SendVoiceAsync(string threadId, Windows.Storage.StorageFile file, int durationMs)
        {
            // Instagram draws the note's bars from this; the phone's recorder gives no levels, so the bars are even
            List<double> wave = Enumerable.Repeat(0.5, Math.Max(1, Math.Min(600, durationMs / 100))).ToList();
            await Deliver("enviar nota de voz", () => Client.SendDirectVoiceAsync(threadId, file, durationMs, wave));
        }

        /// <summary>A video of the phone into a conversation (made fit for Instagram first, as in publishing).</summary>
        public static async Task SendVideoAsync(string threadId, Windows.Storage.StorageFile file, IProgress<string> step)
        {
            Insta10.ProtocolProbe.Imaging.VideoPreparer.PreparedVideo v;
            try { v = await Insta10.ProtocolProbe.Imaging.VideoPreparer.PrepareAsync(file); }
            catch (Insta10.ProtocolProbe.Imaging.VideoPreparer.VideoRejection ex) { throw new IgException(Friendly.Pt(Rocka.Falhas.Say(ex))); }
            await Deliver("enviar vídeo", () => Client.SendDirectVideoAsync(threadId, v.File, v.CoverBytes, v.Width, v.Height, v.DurationMs, step));
        }

        /// <summary>Sends a text to a thread, or with <paramref name="userId"/> to a person. Returns the thread it went to, when known.</summary>
        public static async Task<string> SendDirectAsync(string threadId, string userId, string text, System.Threading.CancellationToken stop = default(System.Threading.CancellationToken), Func<bool> leaving = null)
        {
            await Deliver("enviar mensagem", () => threadId != null ? Client.SendDirectTextAsync(threadId, text, stop, leaving) : Client.SendDirectTextToUserAsync(userId, text));
            if (threadId != null) return threadId;
            // a first message makes the thread; the inbox says which one it is
            try
            {
                InstagramDirectInbox inbox = await Off(() => Client.GetDirectInboxAsync());
                InstagramDirectThread made = inbox.Threads.FirstOrDefault(t => t != null && t.UserId == userId && !t.IsGroup);
                return made != null ? made.ThreadId : null;
            }
            catch (Exception) { return null; }
        }
    }
}

namespace Gram
{
    // The twelve latest posts of the feed, kept for the next start: the screen is filled from disk while the new feed is on its way.
    // Only what drawing and liking need is kept, and only for the account that is signed in.
    // What the performance work is measured by: how long each call to Instagram takes (download and reading, in the background),
    // the time from opening the app to the first post on screen, and the memory used against the phone's limit.
    internal static class Perf
    {
        private static readonly System.Diagnostics.Stopwatch Since = System.Diagnostics.Stopwatch.StartNew();
        private static readonly List<string> Lines = new List<string>();
        public static long FirstPostMs = -1;

        public static void Note(string what, long ms)
        {
            lock (Lines)
            {
                Lines.Add(what.Replace("Async", string.Empty) + " " + ms + " ms");
                if (Lines.Count > 12) Lines.RemoveAt(0);
            }
        }

        // how long each page takes to be on screen (from the tap until the phone is idle again), the last five of each
        private static readonly Dictionary<string, List<long>> Pages = new Dictionary<string, List<long>>();

        /// <summary>A page measured: call at the start of OnNavigatedTo; the time is taken when the screen has been drawn.</summary>
        public static void PageOpened(Windows.UI.Core.CoreDispatcher d, string page)
        {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            var idle = d.RunIdleAsync(_ =>
            {
                lock (Pages)
                {
                    List<long> l;
                    if (!Pages.TryGetValue(page, out l)) Pages[page] = l = new List<long>();
                    l.Add(w.ElapsedMilliseconds);
                    if (l.Count > 5) l.RemoveAt(0);
                }
            });
        }

        /// <summary>Called once, when the first post of the feed is drawn.</summary>
        public static void FirstPost() { if (FirstPostMs < 0) FirstPostMs = Since.ElapsedMilliseconds; }

        public static string Report()
        {
            ulong used = Windows.System.MemoryManager.AppMemoryUsage >> 20, limit = Windows.System.MemoryManager.AppMemoryUsageLimit >> 20;
            string calls;
            lock (Lines) calls = string.Join(" · ", Lines);
            string pages;
            lock (Pages) pages = string.Join(" · ", Pages.Select(x => "abrir " + x.Key + ": " + (long)x.Value.Average() + " ms (" + x.Value.Count + "x)"));
            return "1.º post: " + (FirstPostMs < 0 ? "—" : FirstPostMs + " ms") + " · memória " + used + " de " + limit + " MB\n" + (pages.Length > 0 ? pages + "\n" : string.Empty) + calls;
        }
    }

    internal static class FeedCache
    {
        private const string FileName = "feed-cache.json";

        private static JsonValue S(string s) { return JsonValue.CreateStringValue(s ?? string.Empty); }
        private static string G(JsonObject o, string k) { return o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.String ? o.GetNamedString(k) : null; }
        private static double N(JsonObject o, string k) { return o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Number ? o.GetNamedNumber(k) : 0; }
        private static bool B(JsonObject o, string k) { return o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Boolean && o.GetNamedBoolean(k); }

        // when each file was kept and where its next page starts, as known after the last Save or Load
        private static readonly Dictionary<string, long> Saved = new Dictionary<string, long>();
        private static readonly Dictionary<string, string> Nexts = new Dictionary<string, string>();

        /// <summary>Seconds since this file was written; a huge number when there is none.</summary>
        public static long AgeSeconds(string file)
        {
            long t;
            return Saved.TryGetValue(file ?? FileName, out t) && t > 0 ? Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - t) : long.MaxValue / 2;
        }

        public static string NextOf(string file)
        {
            string n;
            return Nexts.TryGetValue(file ?? FileName, out n) && !string.IsNullOrEmpty(n) ? n : null;
        }

        public static Task SaveAsync(IEnumerable<Post> posts) { return SaveAsync(posts, FileName, 12, null); }

        public static async Task SaveAsync(IEnumerable<Post> posts, string file, int max, string next)
        {
            try
            {
                JsonArray a = new JsonArray();
                foreach (Post p in posts.Take(max))
                {
                    InstagramFeedItem raw = p.Raw as InstagramFeedItem;
                    if (raw == null) continue;
                    JsonObject o = new JsonObject();
                    o["id"] = S(raw.Id); o["pk"] = S(p.Pk); o["code"] = S(p.Code);
                    o["uid"] = S(p.User.Pk); o["un"] = S(p.User.Username); o["fn"] = S(p.User.FullName); o["pic"] = S(p.User.Pic);
                    o["cap"] = S(p.Caption);
                    o["at"] = JsonValue.CreateNumberValue(p.TakenAt);
                    o["likes"] = JsonValue.CreateNumberValue(p.Likes);
                    o["comments"] = JsonValue.CreateNumberValue(p.Comments);
                    o["liked"] = JsonValue.CreateBooleanValue(p.Liked);
                    o["saved"] = JsonValue.CreateBooleanValue(p.Saved);
                    JsonArray slides = new JsonArray();
                    foreach (Slide s in p.Slides)
                    {
                        JsonObject so = new JsonObject();
                        so["i"] = S(s.ImageUrl);
                        so["v"] = S(s.VideoUrl);
                        slides.Add(so);
                    }
                    o["s"] = slides;
                    a.Add(o);
                }
                JsonObject root = new JsonObject();
                root["me"] = S(Core.UserId);
                root["t"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                root["nx"] = S(next);
                root["posts"] = a;
                string text = root.Stringify();
                StorageFile target = await ApplicationData.Current.LocalFolder.CreateFileAsync(file, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(target, text);
                Saved[file] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); Nexts[file] = next;
            }
            catch (Exception) { }
        }

        public static Task<List<Post>> LoadAsync() { return LoadAsync(FileName); }

        public static async Task<List<Post>> LoadAsync(string fileName)
        {
            List<Post> list = new List<Post>();
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(fileName) as StorageFile;
                if (file == null) return list;
                JsonObject root;
                if (!JsonObject.TryParse(await FileIO.ReadTextAsync(file), out root)) return list;
                if (!string.Equals(G(root, "me") ?? string.Empty, Core.UserId ?? string.Empty, StringComparison.Ordinal)) return list;
                Saved[fileName] = (long)N(root, "t"); Nexts[fileName] = G(root, "nx");
                foreach (IJsonValue v in root.GetNamedArray("posts"))
                {
                    JsonObject o = v.GetObject();
                    List<Slide> slides = new List<Slide>();
                    foreach (IJsonValue sv in o.GetNamedArray("s"))
                    {
                        JsonObject so = sv.GetObject();
                        string image = G(so, "i"), video = G(so, "v");
                        if (!string.IsNullOrEmpty(image)) slides.Add(new Slide { ImageUrl = image, VideoUrl = string.IsNullOrEmpty(video) ? null : video });
                    }
                    if (slides.Count == 0 || string.IsNullOrEmpty(G(o, "pk"))) continue;
                    InstagramFeedItem raw = new InstagramFeedItem
                    {
                        Id = G(o, "id"), Pk = G(o, "pk"), Code = G(o, "code"), UserId = G(o, "uid"), Username = G(o, "un"), FullName = G(o, "fn"),
                        ProfilePictureUrl = G(o, "pic"), Caption = G(o, "cap"), HasLiked = B(o, "liked"), HasViewerSaved = B(o, "saved"),
                        LikeCount = (long)N(o, "likes"), CommentCount = (long)N(o, "comments")
                    };
                    list.Add(new Post
                    {
                        Raw = raw, Pk = G(o, "pk"), Code = G(o, "code"),
                        User = new User { Pk = G(o, "uid"), Username = G(o, "un"), FullName = G(o, "fn"), Pic = G(o, "pic") },
                        Caption = G(o, "cap"), TakenAt = (long)N(o, "at"), Likes = (long)N(o, "likes"), Comments = (long)N(o, "comments"),
                        Liked = B(o, "liked"), Saved = B(o, "saved"), Slides = slides
                    });
                }
            }
            catch (Exception) { list.Clear(); }
            return list;
        }
    }
}

namespace Gram
{
    // The row of stories (who has one, whether it was seen, the face), kept so it is there at once the next time. The pictures of the
    // stories themselves are always asked for when one is opened.
    internal static class StoryCache
    {
        private const string FileName = "stories-cache.json";
        private static long _saved;

        public static long AgeSeconds { get { return _saved > 0 ? Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - _saved) : long.MaxValue / 2; } }

        private static string G(JsonObject o, string k) { return o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.String ? o.GetNamedString(k) : null; }

        public static async Task SaveAsync(IEnumerable<Story> stories)
        {
            try
            {
                JsonArray a = new JsonArray();
                foreach (Story s in stories.Take(40))
                {
                    if (s.User == null || !string.IsNullOrEmpty(s.HighlightId)) continue;
                    JsonObject o = new JsonObject();
                    o["id"] = JsonValue.CreateStringValue(s.Id ?? string.Empty);
                    o["un"] = JsonValue.CreateStringValue(s.User.Username ?? string.Empty);
                    o["fn"] = JsonValue.CreateStringValue(s.User.FullName ?? string.Empty);
                    o["pic"] = JsonValue.CreateStringValue(s.User.Pic ?? string.Empty);
                    o["seen"] = JsonValue.CreateBooleanValue(s.Seen);
                    o["v"] = JsonValue.CreateBooleanValue(s.User.Verified);
                    a.Add(o);
                }
                JsonObject root = new JsonObject();
                root["me"] = JsonValue.CreateStringValue(Core.UserId ?? string.Empty);
                root["t"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                root["stories"] = a;
                string text = root.Stringify();
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(FileName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(file, text);
                _saved = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }
            catch (Exception) { }
        }

        public static async Task<List<Story>> LoadAsync()
        {
            List<Story> list = new List<Story>();
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(FileName) as StorageFile;
                if (file == null) return list;
                JsonObject root;
                if (!JsonObject.TryParse(await FileIO.ReadTextAsync(file), out root)) return list;
                if (!string.Equals(G(root, "me") ?? string.Empty, Core.UserId ?? string.Empty, StringComparison.Ordinal)) return list;
                _saved = root.ContainsKey("t") ? (long)root.GetNamedNumber("t") : 0;
                foreach (IJsonValue v in root.GetNamedArray("stories"))
                {
                    JsonObject o = v.GetObject();
                    string id = G(o, "id");
                    if (string.IsNullOrEmpty(id)) continue;
                    list.Add(new Story
                    {
                        Id = id,
                        Seen = o.ContainsKey("seen") && o.GetNamedBoolean("seen"),
                        User = new User { Pk = id, Username = G(o, "un"), FullName = G(o, "fn"), Pic = G(o, "pic"), Verified = o.ContainsKey("v") && o.GetNamedBoolean("v") }
                    });
                }
            }
            catch (Exception) { list.Clear(); }
            return list;
        }
    }
}

namespace Gram
{
    // What Instagram and the Insta10 engine say when something goes wrong is a mix of English, Brazilian Portuguese and internal detail
    // ("[com cabeçalho: ...; só cookie: ...]"). The screen gets one sentence in European Portuguese and a short code in brackets, which says
    // enough for the trace to be read from a photograph; the full text goes to the trace file only.
    internal static class Friendly
    {
        private static readonly string[][] Words =
        {
            new[] { "palavra-passe", "senha" }, new[] { "Palavra-passe", "Senha" }, new[] { "utilizador", "usuário" }, new[] { "utilizador", "usuario" },
            new[] { "app", "aplicativo" }, new[] { "App", "Aplicativo" }, new[] { "telemóvel", "celular" }, new[] { "ecrã", "tela" },
            new[] { "Conclui", "Conclua" }, new[] { "conclui", "conclua" }, new[] { "Aprova", "Aprove" }, new[] { "aprova", "aprove" },
            new[] { "toca em", "toque em" }, new[] { "Toca em", "Toque em" }, new[] { "Entra ", "Entre " }, new[] { "tenta", "tente" },
            new[] { "Tenta", "Tente" }, new[] { "espera", "aguarde" }, new[] { "Espera", "Aguarde" }, new[] { "tu", "você" },
            new[] { "Confirma", "Confirme" }, new[] { "confirma", "confirme" }, new[] { "Escreve", "Digite" }, new[] { "escreve", "digite" },
            new[] { "Escreve", "Informe" }, new[] { "outros aparelhos", "outros aparelhos" }, new[] { "câmara", "câmera" }, new[] { "ficheiro", "arquivo" }
        };

        public static string Pt(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            foreach (string[] w in Words) text = text.Replace(w[1], w[0]);
            // internal detail in square brackets belongs in the trace, not on the screen
            int bracket = text.IndexOf(" [", StringComparison.Ordinal);
            if (bracket > 20) text = text.Substring(0, bracket);
            return text.Length > 240 ? text.Substring(0, 240) + "..." : text;
        }

        public static string Explain(string what, uint status, string message, out bool needsLogin)
        {
            string m = (message ?? string.Empty).ToLowerInvariant();
            string code = " [" + what + ", " + status + "]";
            needsLogin = false;
            if (status == 0) return "Sem ligação ao Instagram. Vê a internet e tenta outra vez." + code;
            if (m.Contains("login_required") || m.Contains("user_has_logged_out") || status == 401)
            {
                needsLogin = true;
                return "A sessão terminou. Entra de novo." + code;
            }
            if (m.Contains("checkpoint") || m.Contains("challenge"))
                return "O Instagram quer confirmar que és tu. Faz isso no telemóvel principal e volta." + code;
            if (status == 429 || m.Contains("wait a few minutes") || m.Contains("please wait") || m.Contains("aguarde") || m.Contains("rate"))
                return "O Instagram pediu para esperar uns minutos, por haver pedidos a mais." + code;
            if (m.Contains("feedback_required") || m.Contains("action blocked") || m.Contains("try again later"))
                return "O Instagram bloqueou esta ação por agora. Espera algumas horas e tenta de novo." + code;
            if (m.Contains("spam") || m.Contains("sentry") || m.Contains("suspicious"))
                return "O Instagram achou o pedido suspeito e recusou-o. Espera um pouco antes de tentar." + code;
            if (status == 404) return "Isto já não existe no Instagram." + code;
            if (status == 403) return "O Instagram recusou o acesso." + code;
            if (status >= 500) return "O Instagram está com problemas neste momento. Tenta daqui a pouco." + code;
            if (status == 400) return "O Instagram não aceitou o pedido. Costuma ser defeito nosso: o registo guarda o pormenor." + code;
            return "O Instagram recusou o pedido." + code;
        }

        /// <summary>A sentence for a sign-in result that has no page of its own for its state.</summary>
        public static string Login(Insta10.ProtocolProbe.Protocol.InstagramLoginResult r)
        {
            string text = Pt(r.Message);
            if (text.Length == 0) text = "Não foi possível entrar.";
            return text + " [" + r.State + (r.StatusCode > 0 ? " " + r.StatusCode : string.Empty) + "]";
        }
    }
}

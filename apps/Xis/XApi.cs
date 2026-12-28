using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Xis
{
    public sealed class XException : Exception
    {
        public bool NeedsLogin;
        /// <summary>X shows this on its own site and to nobody else: the page offers the way there.</summary>
        public bool OnlySite;
        /// <summary>The line fell after a post was sent: it may be up. Never told as "not sent", or it would be written twice.</summary>
        public bool Unsure;
        /// <summary>The line failed, and X said nothing: worth trying again as it is.</summary>
        public bool Offline;
        internal static XException Site() { return new XException(Rocka.Lang.L("O X só deixa fazer isto no site dele.")) { OnlySite = true }; }
        public XException(string message, bool needsLogin = false) : base(message) { NeedsLogin = needsLogin; }
    }

    /// <summary>A post as the lists show it. Likes and reposts change in place, so the row redraws itself.</summary>
    /// <summary>One picture, GIF or video of a post.</summary>
    public sealed class MediaItem
    {
        public string Url;      // the picture (also the poster of a video)
        public double Ratio;    // height / width (0: unknown)
        public string Video;    // mp4, or null for a picture
        public bool IsVideo { get { return !string.IsNullOrEmpty(Video); } }
    }

    public sealed class Tweet : INotifyPropertyChanged
    {
        public string Id { get; set; }
        private string _text;
        public string Text { get { return _text; } set { _text = value; _pieces = null; } }
        public string Name { get; set; }
        public string Handle { get; set; }
        public string AvatarUrl { get; set; }
        public DateTimeOffset Time { get; set; }
        public string PhotoUrl { get; set; }
        public string VideoUrl { get; set; }
        public double PhotoRatio { get; set; }          // height / width of the first picture
        public string RepostedBy { get; set; }
        public string QuoteText { get; set; }
        public string QuoteHandle { get; set; }
        public string QuoteId { get; set; }
        public string QuotePhotoUrl { get; set; }
        /// <summary>X's number for the author (empty in lists kept by older versions).</summary>
        public string AuthorId { get; set; }
        public Poll Poll { get; set; }
        /// <summary>All the pictures and videos (up to 4); the first is also PhotoUrl / VideoUrl.</summary>
        public List<MediaItem> Media = new List<MediaItem>();
        public ImageSource QuotePhoto { get { return Img(QuotePhotoUrl, 240); } }
        public Visibility QuotePhotoVisibility { get { return string.IsNullOrEmpty(QuotePhotoUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public string ReplyTo { get; set; }
        public long Replies { get; set; }
        public long Reposts { get; set; }
        public long Likes { get; set; }
        public long Views { get; set; }
        public string ViewsText { get { return XApi.Count(Views); } }
        public Visibility ViewsVisibility { get { return Views > 0 ? Visibility.Visible : Visibility.Collapsed; } }
        public bool Liked { get; set; }
        public bool Reposted { get; set; }
        public bool Bookmarked { get; set; }
        public bool Verified { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(params string[] names) { PropertyChangedEventHandler h = PropertyChanged; if (h != null) foreach (string n in names) h(this, new PropertyChangedEventArgs(n)); }

        public ImageSource Avatar { get { return Img(AvatarUrl, 96); } }
        // made anew each time a row asks, at the width it is drawn: pictures kept decoded are what ends an app on a phone
        public ImageSource Photo { get { return Media.Count >= 2 ? null : Img(PhotoUrl, 480); } }   // 2-4 pictures: the grid draws them
        public Visibility PhotoVisibility { get { return string.IsNullOrEmpty(PhotoUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility VideoVisibility { get { return string.IsNullOrEmpty(VideoUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility RepostVisibility { get { return string.IsNullOrEmpty(RepostedBy) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility QuoteVisibility { get { return string.IsNullOrEmpty(QuoteText) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ReplyToVisibility { get { return string.IsNullOrEmpty(ReplyTo) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility VerifiedVisibility { get { return Verified ? Visibility.Visible : Visibility.Collapsed; } }
        public string RepostLine { get { return RepostedBy + Rocka.Lang.L(" republicou"); } }
        public string ReplyLine { get { return Rocka.Lang.L("em resposta a @") + ReplyTo; } }
        public string QuoteHead { get { return "@" + QuoteHandle; } }
        public string At { get { return "@" + Handle + " · " + XApi.Ago(Time); } }
        public string RepliesText { get { return XApi.Count(Replies); } }
        public string RepostsText { get { return XApi.Count(Reposts); } }
        public string LikesText { get { return XApi.Count(Likes); } }
        public string LikeGlyph { get { return Liked ? "" : ""; } }
        public Brush LikeBrush { get { return (Brush)Application.Current.Resources[Liked ? "LikeBrush" : "Muted"]; } }
        public Brush RepostBrush { get { return (Brush)Application.Current.Resources[Reposted ? "RepostBrush" : "Muted"]; } }

        // a long post shows its first ~200 characters (cut at a word) until touched, as in the phone app
        private const int Short = 200;
        public bool Expanded { get; private set; }
        public bool IsLong { get { return Pieces.Sum(p => p.Key.Length) > Short + 40; } }

        // The words and the links among them (a piece with no address is words). A link is shown short, as X does, and opens when touched.
        private List<KeyValuePair<string, Uri>> _pieces;
        private List<KeyValuePair<string, Uri>> Pieces { get { return _pieces ?? (_pieces = Split(_text, QuoteId)); } }
        private static readonly Regex Address = new Regex(@"https?://\S+", RegexOptions.IgnoreCase);

        private static List<KeyValuePair<string, Uri>> Split(string text, string quoteId)
        {
            List<KeyValuePair<string, Uri>> list = new List<KeyValuePair<string, Uri>>();
            text = text ?? string.Empty;
            int at = 0;
            foreach (Match m in Address.Matches(text))
            {
                string address = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'', '»', '”');
                Uri uri;
                if (!Uri.TryCreate(address, UriKind.Absolute, out uri)) continue;
                if (m.Index > at) list.Add(new KeyValuePair<string, Uri>(text.Substring(at, m.Index - at), null));
                at = m.Index + address.Length;
                if (!string.IsNullOrEmpty(quoteId) && uri.AbsolutePath.EndsWith("/status/" + quoteId, StringComparison.Ordinal)) continue;   // the quoted post is drawn below
                string label = Regex.Replace(address, "^https?://(www\\.)?", string.Empty, RegexOptions.IgnoreCase).TrimEnd('/');
                list.Add(new KeyValuePair<string, Uri>(label.Length > 30 ? label.Substring(0, 28) + "…" : label, uri));
            }
            if (at < text.Length) list.Add(new KeyValuePair<string, Uri>(text.Substring(at), null));
            if (list.Count > 0 && list[list.Count - 1].Value == null)
            {
                string end = list[list.Count - 1].Key.TrimEnd();
                list.RemoveAt(list.Count - 1);
                if (end.Length > 0) list.Add(new KeyValuePair<string, Uri>(end, null));
            }
            return list;
        }

        /// <summary>What is on the screen now: all of it, or the beginning of a long post.</summary>
        public List<KeyValuePair<string, Uri>> Shown()
        {
            if (!IsLong || Expanded) return Pieces;
            string all = string.Concat(Pieces.Select(p => p.Key));
            int cut = all.LastIndexOf(' ', Short);
            int left = cut > Short / 2 ? cut : Short;
            List<KeyValuePair<string, Uri>> list = new List<KeyValuePair<string, Uri>>();
            foreach (KeyValuePair<string, Uri> p in Pieces)
            {
                if (left <= 0) break;
                list.Add(p.Key.Length <= left ? p : new KeyValuePair<string, Uri>(p.Key.Substring(0, left).TrimEnd(), p.Value));
                left -= p.Key.Length;
            }
            list.Add(new KeyValuePair<string, Uri>("…", null));
            return list;
        }

        /// <summary>The post's words on one line of text, its links short.</summary>
        public string QuoteShown { get { return string.Concat(Split(QuoteText, null).Select(p => p.Key)); } }

        /// <summary>The first of the replies carries the word "respostas" above it.</summary>
        public bool FirstReply { get; set; }
        public Visibility FirstReplyVisibility { get { return FirstReply ? Visibility.Visible : Visibility.Collapsed; } }
        public string RepliesHead { get { return Rocka.Lang.L("respostas"); } }
        public Visibility MoreVisibility { get { return IsLong && !Expanded ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility TextVisibility { get { return Pieces.Count == 0 ? Visibility.Collapsed : Visibility.Visible; } }
        public void Expand() { if (Expanded) return; Expanded = true; Changed("MoreVisibility"); }

        public void SetLiked(bool on) { if (Liked == on) return; Liked = on; Likes = Math.Max(0, Likes + (on ? 1 : -1)); Changed("Liked", "LikeGlyph", "LikeBrush", "LikesText"); }
        public void SetReposted(bool on) { if (Reposted == on) return; Reposted = on; Reposts = Math.Max(0, Reposts + (on ? 1 : -1)); Changed("Reposted", "RepostBrush", "RepostsText"); }

        private static ImageSource Img(string url, int width)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return null;
            return new BitmapImage(u) { DecodePixelWidth = width, DecodePixelType = DecodePixelType.Logical };
        }
    }

    /// <summary>A subject many are writing about now, as X's own "Explorar" lists it.</summary>
    public sealed class Trend
    {
        public string Name;
        public string Line;    // "12,4 mil publicações", or where it is trending
        public string Query;   // what X searches when it is touched
    }

    /// <summary>A person's page: who they are and whether the owner follows them.</summary>
    public sealed class Profile
    {
        public string Id, Name, Handle, Bio, AvatarUrl, BannerUrl, Location, Site;
        public long Followers, Following, Posts;
        public bool Verified, FollowedByMe, FollowsMe;
    }

    /// <summary>A picture, a GIF or a video on its way to X.</summary>
    public sealed class Upload
    {
        public Windows.Storage.Streams.IBuffer Bytes;   // a photo, made ready in memory
        public StorageFile File;                        // a GIF or a video, read piece by piece
        public string Mime, Category;
        public bool Temporary;                          // the file is our own copy
        public string Sent;                             // all its bytes are there, X has not finished with it: a second try goes on from here
        public bool Closed;                             // X was told that was all
        public string Id;                               // set once it is up: a second try does not send it again
    }

    public sealed class TweetPage<T>
    {
        public List<T> Items = new List<T>();
        public string Next;
    }

    // X's own web API, with the owner's own session (the cookies of a sign-in made in the app's sign-in page). The password is never seen
    // or kept here: only the two session cookies, in the phone's vault. Nothing secret is ever written to the log.
    internal static partial class XApi
    {
        // the public key of X's own web client, the same for everyone who opens x.com
        private const string Bearer = "AAAAAAAAAAAAAAAAAAAAANRILgAAAAAAnNwIzUejRCOuH5E6I8xnZz4puTs%3D1Zv7ttfk8LF81IUq16cHjhLTvJu4FA33AGWWjCpTnA";
        private const string Vault = "RockaX";
        private static readonly Uri Site = new Uri("https://x.com/");
        private static readonly CultureInfo InPt = new CultureInfo("pt-PT");
        /// <summary>Dates and decimals as the app speaks: English on a phone that is not in Portuguese (list rows are bound, so Lang never reaches them).</summary>
        private static CultureInfo Pt { get { return Rocka.Lang.English ? CultureInfo.InvariantCulture : InPt; } }

        public static readonly HttpBaseProtocolFilter Filter = MakeFilter();
        private static readonly HttpClient Http = new HttpClient(Filter);

        private static HttpBaseProtocolFilter MakeFilter()
        {
            HttpBaseProtocolFilter f = new HttpBaseProtocolFilter();
            f.CacheControl.ReadBehavior = HttpCacheReadBehavior.MostRecent;   // a refresh must really ask
            f.CacheControl.WriteBehavior = HttpCacheWriteBehavior.NoCache;
            f.AllowUI = false;
            return f;
        }

#if DEBUG
        // on the PC, with no account: invented posts, so the pages can be seen and walked through
        public static bool Fake;
        private const string FakeImage = "ms-appdata:///local/demo/6.jpg";   // drawn by tools/shots.py
        private static string FakePicture(int n) { return "ms-appdata:///local/demo/" + (n % 6 + 1) + ".jpg"; }
        private static TweetPage<Tweet> FakePage(string seed, string focal = null)
        {
            string[] texts = { "O céu hoje decidiu exagerar. Ainda bem que alguém estava acordado.", "Três horas a subir, dez minutos a olhar. Repetia já.", "Alguém explique ao meu gato que é domingo.",
                "Uma publicação comprida para ver como fica: hoje de manhã apanhei o comboio das sete, que vinha cheio, e mesmo assim houve quem conseguisse dormir em pé até Entrecampos, com a mochila no chão e o casaco a fazer de almofada. Há talentos que não se ensinam e este é claramente um deles.",
                "Já toda a gente falou do assunto menos eu. Pronto, agora também falei. https://www.exemplo.pt/noticias/um-endereco-mesmo-muito-comprido-que-ocupava-seis-linhas?utm_term=Autofeed&utm_campaign=ed" };
            string[] who = { "Rui", "Inês Carvalho", "Marta", "Tiago", "Joana" };
            TweetPage<Tweet> p = new TweetPage<Tweet>();
            for (int i = 0; i < 10; i++)
            {
                Tweet t = new Tweet
                {
                    Id = i == 0 && focal != null ? focal : seed + i, Text = texts[i % 5], Name = who[i % 5], Handle = who[i % 5].Split(' ')[0].ToLowerInvariant(), Time = DateTimeOffset.UtcNow.AddMinutes(-7 * (i + 1)),
                    Likes = i == 0 ? 103000 : 412 * (i + 1), Reposts = i == 0 ? 2900 : 38, Replies = i == 0 ? 211 : 12, Views = i == 0 ? 378000 : 41200, Verified = i == 1, RepostedBy = i == 2 ? "Ana" : null, QuoteText = i == 4 ? "A frase de outra pessoa." : null, QuoteHandle = "outra", QuoteId = "q"
                };
                if (i == 2) t.Poll = FakePoll(1);
                if (i == 0 && seed == "seguir") { t.Poll = FakePoll(0); p.Items.Add(t); continue; }
                if (i % 3 == 0) { t.PhotoUrl = FakePicture(i / 3); t.PhotoRatio = 0.62; t.Media.Add(new MediaItem { Url = FakePicture(i / 3), Ratio = 0.62 }); }
                if (i == 1) for (int k = 0; k < 3; k++) t.Media.Add(new MediaItem { Url = FakeImage, Ratio = 1 });
                p.Items.Add(t);
            }
            return p;
        }
        private static Poll FakePoll(int mine)
        {
            Poll p = ToPoll(JsonObject.Parse("{\"rest_id\":\"card://1\",\"legacy\":{\"name\":\"poll3choice_text_only\",\"url\":\"card://1\",\"binding_values\":[" + string.Join(",", new[] { "choice1_label:Dormir até tarde", "choice1_count:612", "choice2_label:Ir ver o mar, mesmo a chover", "choice2_count:389", "choice3_label:Nada disto", "choice3_count:103",
                "end_datetime_utc:" + DateTimeOffset.UtcNow.AddHours(5.5).ToString("yyyy-MM-ddTHH:mm:ssZ"), "selected_choice:" + mine }.Select(v => "{\"key\":\"" + v.Split(':')[0] + "\",\"value\":{\"type\":\"STRING\",\"string_value\":\"" + v.Substring(v.IndexOf(':') + 1) + "\"}}")) + "]}}"));
            return UnpackPoll(JsonObject.Parse(PackPoll(p).Stringify()));   // through the kept list's own form too
        }
        // the shape X answers with: first the post alone with "more replies" behind a cursor, then the replies in their modules
        private static JsonObject FakeDetail(string id, string cursor)
        {
            Func<string, string, string, string, string> post = (key, who, text, to) => "{\"tweet_results\":{\"result\":{\"__typename\":\"Tweet\",\"rest_id\":\"" + key + "\",\"core\":{\"user_results\":{\"result\":{\"core\":{\"name\":\"" + who + "\",\"screen_name\":\"" + who.ToLowerInvariant() + "\"}}}},\"views\":{\"count\":\"5120\"},\"legacy\":{\"id_str\":\"" + key + "\",\"full_text\":\"" + text + "\",\"reply_count\":12,\"favorite_count\":34,\"created_at\":\"" + DateTimeOffset.UtcNow.AddMinutes(-25).ToString("ddd MMM dd HH:mm:ss +0000 yyyy", CultureInfo.InvariantCulture) + "\"" + (to == null ? "" : ",\"in_reply_to_screen_name\":\"" + to + "\"") + "}}}}";
            Func<string, string, string> next = (kind, value) => "{\"entryId\":\"cursor-" + kind + "-9\",\"content\":{\"itemContent\":{\"value\":\"" + value + "\"}}}";
            string entries = null;
            if (id == "sozinho") entries = "{\"entryId\":\"tweet-1\",\"content\":{\"itemContent\":" + post(id, "Rui", "Ninguém me liga.", null) + "}}";
            else if (cursor == null) entries = "{\"entryId\":\"tweet-1\",\"content\":{\"itemContent\":" + post(id, "Rui", "O céu hoje decidiu exagerar.", null) + "}}," + next("showmorethreads", "a");
            else
            {
                string[] who = { "Marta", "Tiago", "Joana", "Ana" }, said = { "Vi da janela. Nem fotografei, fiquei a olhar.", "Aqui choveu, como sempre.", "https://www.exemplo.pt/ceu/fotografias/de/hoje/com/um/nome/grande vale a pena", "Amanhã há mais?" };
                for (int i = 0; i < 4; i++)
                    entries += (i > 0 ? "," : "") + "{\"entryId\":\"conversationthread-" + cursor + i + "\",\"content\":{\"items\":[{\"item\":{\"itemContent\":" + post(cursor + i, who[i], said[i], "rui") + "}}]}}";
                if (cursor == "a") entries += "," + next("bottom", "b");
            }
            return JsonObject.Parse("{\"data\":{\"threaded_conversation_with_injections_v2\":{\"instructions\":[{\"type\":\"TimelineAddEntries\",\"entries\":[" + entries + "]}]}}}");
        }
        private static List<Trend> FakeTrends()
        {
            JsonObject r = JsonObject.Parse("{\"timeline\":{\"instructions\":[{\"entries\":[{\"content\":{\"items\":[{\"item\":{\"itemContent\":{\"__typename\":\"TimelineTrend\",\"name\":\"aurora boreal\",\"trend_url\":{\"url\":\"twitter://search/?query=%22aurora+boreal%22\"},\"trend_metadata\":{\"domain_context\":\"Em alta em Portugal\",\"meta_description\":\"48,2 mil publicações\"},\"grouped_trends\":[{\"name\":\"não entra\"}]}}}]}},{\"content\":{\"trend\":{\"name\":\"#Ericeira\",\"url\":{\"url\":\"twitter://search/?query=%23Ericeira\"},\"trendMetadata\":{\"metaDescription\":\"12,1 mil publicações\"}}}}]}]}}");
            List<Trend> l = new List<Trend>();
            CollectTrends(r, l, 0);
            foreach (string n in new[] { "mercúrio retrógrado", "o galão perfeito", "segunda-feira", "um nome mesmo muito comprido de tema", "greve" }) l.Add(new Trend { Name = n, Line = "Em alta em Portugal", Query = n.StartsWith("merc") ? "recusa" : n });
            return l;
        }
        private static List<Notif> FakeNotifs()
        {
            List<Notif> l = new List<Notif>();
            string[] icons = { "heart_icon", "person_icon", "retweet_icon", "reply_icon" }, texts = { "Marta e mais 11 pessoas gostaram da tua publicação", "Tiago começou a seguir-te", "Inês republicou a tua publicação", "Rui respondeu: só se for com bolo" };
            for (int i = 0; i < 8; i++) l.Add(new Notif { Icon = icons[i % 4], Text = texts[i % 4], TweetId = i % 4 == 1 ? null : "n" + i, Url = i % 4 == 1 ? "/tiago" : null, Quote = i % 4 == 0 ? "O céu hoje decidiu exagerar." : null, Time = DateTimeOffset.UtcNow.AddHours(-i - 1), Avatars = new List<string> { FakeImage, FakeImage } });
            return l;
        }
#endif

        // ---- the session ----

        private static PasswordCredential Stored(string name)
        {
            try { PasswordCredential c = new PasswordVault().Retrieve(Vault, name); c.RetrievePassword(); return c; }
            catch (Exception) { return null; }
        }

        public static bool SignedIn
        {
            get
            {
#if DEBUG
                if (Fake) return true;
#endif
                return Stored("auth_token") != null;
            }
        }

        /// <summary>The cookies of a sign-in (from the page or typed): kept in the vault and handed to the connection.</summary>
        public static void SaveSession(string authToken, string ct0)
        {
            Leave();   // maybe another account
            _noScripts = _trendsMoved = false;   // and X may give this one the site it did not give the last
            _lastDiscover = DateTime.MinValue;
            foreach (string f in new[] { "following-v2.json", "foryou-v2.json" })   // and the timelines kept were the last one's
                try { System.IO.File.Delete(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, f)); } catch (Exception) { }
            PasswordVault vault = new PasswordVault();
            foreach (string n in new[] { "auth_token", "ct0" }) { try { vault.Remove(vault.Retrieve(Vault, n)); } catch (Exception) { } }
            vault.Add(new PasswordCredential(Vault, "auth_token", authToken.Trim()));
            vault.Add(new PasswordCredential(Vault, "ct0", ct0.Trim()));
            PutCookie("auth_token", authToken.Trim(), true);
            PutCookie("ct0", ct0.Trim(), false);
            Rocka.Passos.Session("x", "x.entrar", true);   // a refusal at the first request says otherwise
        }

        private static void PutCookie(string name, string value, bool httpOnly)
        {
            HttpCookie c = new HttpCookie(name, ".x.com", "/") { Value = value, Secure = true, HttpOnly = httpOnly, Expires = DateTimeOffset.Now.AddYears(1) };
            Filter.CookieManager.SetCookie(c, false);
        }

        /// <summary>At start: the kept session goes back into the connection's cookies (they may have been cleared).</summary>
        public static void Restore()
        {
            if (Cookie("auth_token") != null) return;
            PasswordCredential a = Stored("auth_token"), c = Stored("ct0");
            if (a != null) PutCookie("auth_token", a.Password, true);
            if (c != null && Cookie("ct0") == null) PutCookie("ct0", c.Password, false);
        }

        public static string Cookie(string name)
        {
            foreach (HttpCookie c in Filter.CookieManager.GetCookies(Site)) if (c.Name == name && !string.IsNullOrEmpty(c.Value)) return c.Value;
            return null;
        }

        // another account may come next: nothing of this one stays in memory, on Start, in the action centre (an answer given from there
        // would go in the next one's name) or in the connection
        private static void Leave()
        {
            _session++;
            ApplicationData.Current.LocalSettings.Values.Remove("myHandle");
            Muted.Clear(); Blocked.Clear(); Deleted.Clear();
            System.Threading.Tasks.Task clearTile = Rocka.LiveTile.ShowAsync(new List<Rocka.TileItem>());
            try { Windows.UI.Notifications.BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear(); } catch (Exception) { }
            XNotify.Forget();
            ApplicationData.Current.LocalSettings.Values.Remove("seenN");
            ApplicationData.Current.LocalSettings.Values.Remove("seenD");
            System.Threading.Tasks.Task shared = Rocka.Formatos.ForgetAsync("x");   // what the lock, Social and the Cortana show of it
            foreach (HttpCookie c in Filter.CookieManager.GetCookies(Site).ToList()) Filter.CookieManager.DeleteCookie(c);
        }

        public static void SignOut()
        {
            Compose.DropDraft(); Leave();
            PasswordVault vault = new PasswordVault();
            foreach (string n in new[] { "auth_token", "ct0" }) { try { vault.Remove(vault.Retrieve(Vault, n)); } catch (Exception) { } }
            System.Threading.Tasks.Task step = Rocka.Passos.MarkAsync("x", "x.entrar", false);
        }

        // ---- a short log, for when something fails: what was asked and what came back, never a secret ----

        private static readonly List<string> LogLines = new List<string>();
        public static string LogText { get { lock (LogLines) return string.Join("\n", LogLines); } }
        public static void Log(string line)
        {
            lock (LogLines)
            {
                LogLines.Add(DateTime.Now.ToString("HH:mm:ss") + " " + line);
                if (LogLines.Count > 60) LogLines.RemoveAt(0);
            }
        }

        private static string Scrub(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string ct0 = Cookie("ct0"), auth = Cookie("auth_token");
            if (!string.IsNullOrEmpty(ct0)) s = s.Replace(ct0, "[ct0]");
            if (!string.IsNullOrEmpty(auth)) s = s.Replace(auth, "[auth]");
            return s.Replace(Bearer, "[bearer]");
        }

        // ---- the operations' ids: X renames them when it ships its site; found again in its own script when they stop working ----

        // as found in x.com's own scripts on 22 Nov 2026; replaced by what is found anew when X answers that one no longer exists
        private static readonly Dictionary<string, string> KnownIds = new Dictionary<string, string>
        {
            { "HomeLatestTimeline", "IVA5BUbeYPTrpYekQH7jiA" }, { "HomeTimeline", "KmJCeZ__ef1fNos7tKN_fg" },
            { "SearchTimeline", "vLHjqbDv7TPFMBkIIO1nOA" }, { "TweetDetail", "dQDdKtt882nl-Km98FJGSQ" },
            { "FavoriteTweet", "lI07N6Otwv1PhnEgXILM7A" }, { "UnfavoriteTweet", "ZYKSe-w7KEslx3JhSIk5LA" },
            { "CreateRetweet", "mbRO74GrOvSfRcJnlMapnQ" }, { "DeleteRetweet", "ZyZigVsNiFO6v1dEks1eWg" },
            { "CreateTweet", "l4hk8uVGvR-a8kzQ4nOhPA" }, { "DeleteTweet", "nxpZCY2K-I6QoFHAHeojFQ" }, { "ViewerBadgeCounts", "I7FbT7Bfw_If9nT5q6PUQQ" },
            { "GenericTimelineById", "UToImY30uYcerTaw8gu21w" },
            // from two public lists of X's operations, as of 23 Dec 2026 (fa0311/TwitterInternalAPIDocument and fa0311/twitter-openapi)
            { "ListsManagementPageTimeline", "-FupKF05Ug3TnndpCupGbQ" }, { "ListLatestTweetsTimeline", "7yT614JXCjkdG42WhigQ6A" }, { "ListOwnerships", "eV0Od3Yr3hqw0WOGw9PnqA" },
            { "ListAddMember", "-Kf1YVC1rNKkPvPFk7YXZw" }, { "ListRemoveMember", "_2o1-wSMWGFSi5HUscn1Hw" }, { "CreateList", "zdGzorOEOslDL4XEbe2INw" },
            { "CommunitiesMembershipsTimeline", "_C_LBOOkiibB3ruX40FrCw" }, { "CommunitiesMainPageTimeline", "bOf38Oa42nBd_U24yJNd2w" }, { "CommunitiesSearchQuery", "HKgnJbw10TZW41Na4ToaSw" },
            { "CommunityQuery", "-ElI1vg3dYbttVMhBhGdLw" }, { "CommunityTweetsTimeline", "vg996pAgb55qJhjvxOu18g" }, { "JoinCommunity", "3jItWhb1PKC9lute3hWWXA" }, { "LeaveCommunity", "0qehtlwzUschfhKTAv0lKQ" },
            { "UserByScreenName", "AMIBMjtxEEATh4z8V9GtRg" }, { "UserTweets", "mN2hRhHZqFTDnh7vOo1O7A" }, { "UserTweetsAndReplies", "JttRpZ1SFc67ffAiIdivOw" }, { "UserMedia", "o3AFZstutfMe1EMu7T_Rqg" },
            { "Bookmarks", "-o3LMml9J5Q8INq3-2dxlw" }, { "CreateBookmark", "aoDbu3RHznuiSkQ9aNM67Q" }, { "DeleteBookmark", "Wlmlj2-xzyS1GN3a6cj-mQ" }, { "NotificationsTimeline", "zKYZSMsrh_LCHnDFT0R8zw" }
        };

        // the ids the same operations also go by: X serves more than one for a while. Tried, in turn, when it says it does not know ours
        private static readonly Dictionary<string, string[]> Spares = new Dictionary<string, string[]>
        {
            { "DeleteTweet", new[] { "VaenaVgh5q5ih7kvyVjgtg" } }, { "ListsManagementPageTimeline", new[] { "63hg1vX6Dhom1I4fAMqWyQ", "47170qwZCt5aFo9cBwFoNA" } },
            { "ListLatestTweetsTimeline", new[] { "nw_39EewhGYUhqzNkxURYw", "HjsWc-nwwHKYwHenbHm-tw" } }, { "ListOwnerships", new[] { "8D-dnHD-K-cvlTwACRgdGw" } },
            { "CommunitiesMembershipsTimeline", new[] { "QXo-eKTsvhpCyFotNz2u6g" } }, { "CommunitiesMainPageTimeline", new[] { "4-4iuIdaLPpmxKnA3mr2LA" } }, { "CommunitiesSearchQuery", new[] { "daVUkhfHn7-Z8llpYVKJSw" } },
            { "CommunityQuery", new[] { "lUBKrilodgg9Nikaw3cIiA" } }, { "CommunityTweetsTimeline", new[] { "JhsGXFV-T74ynIxE1c15gg", "mhwSsmub4JZgHcs0dtsjrw" } },
            { "JoinCommunity", new[] { "xZQLbDwbI585YTG0QIpokw" } }, { "LeaveCommunity", new[] { "OoS6Kd4-noNLXPZYHtygeA" } },
            { "UserTweets", new[] { "7_KBXBpG0zBPRN6UCIV0-w" } }, { "UserTweetsAndReplies", new[] { "bnsYxFljT6y98rFwiGr3fw" } }, { "UserMedia", new[] { "QWOimofaocjeRda7Tm5pNA" } },
            { "Bookmarks", new[] { "fjf5b5Lu82lYMSBRhppK2g" } }, { "NotificationsTimeline", new[] { "XANkUc-HLIcCl8q85rGC2A" } }
        };

        private static string SpareAfter(string op, string id)
        {
            string[] others;
            if (!Spares.TryGetValue(op, out others)) return null;
            int at = Array.IndexOf(others, id) + 1;   // the first one, after any id that is not among them
            return at < others.Length ? others[at] : null;
        }

        private static string IdOf(string op)
        {
            // one found on this phone is newer than the built-in one
            string found = ApplicationData.Current.LocalSettings.Values["qid_" + op] as string;
            if (!string.IsNullOrEmpty(found)) return found;
            string id;
            return KnownIds.TryGetValue(op, out id) ? id : null;
        }

        private static DateTime _lastDiscover = DateTime.MinValue;
        private static bool _noScripts;   // X gave this account its new site, which names nothing the way we ask: not read again while the app is open

        /// <summary>Reads x.com's own script and keeps the id of every operation in it. A few MB, read once and let go.</summary>
        private static async Task DiscoverAsync()
        {
            if (_noScripts || (DateTime.UtcNow - _lastDiscover).TotalSeconds < 60) return;
            _lastDiscover = DateTime.UtcNow;
            // the signed-in page (x.com/ alone is now the signed-out one, which has none of this)
            string home;
            try { home = await GetTextAsync(new Uri("https://x.com/home")); }
            catch (Exception ex) { Log("ids das operações: sem ligação " + ex.HResult.ToString("X")); throw new XException("Sem ligação ao X."); }
            if (home.Length == 0) { Log("ids das operações: a página não veio"); return; }   // a pause or a fault of X's: says nothing about its site
            List<string> scripts = new List<string>();
            foreach (Match m in Regex.Matches(home, @"https://abs\.twimg\.com/responsive-web/client-web[^""']*/main[\w.~-]*\.js"))
                if (!scripts.Contains(m.Value)) scripts.Add(m.Value);
            // the timelines live in parts loaded on demand: the page's own map gives their names (id:"name") and versions (id:"hash")
            int start = home.IndexOf("t.u=e=>(({", StringComparison.Ordinal);
            int end = start < 0 ? -1 : home.IndexOf("+\"a.js\"", start, StringComparison.Ordinal);
            if (start >= 0 && end > start)
            {
                string map = home.Substring(start, end - start);
                Dictionary<string, string> names = new Dictionary<string, string>(), hashes = new Dictionary<string, string>();
                foreach (Match m in Regex.Matches(map, @"(\d+):""([\w.~-]+)"""))
                {
                    if (Regex.IsMatch(m.Groups[2].Value, "^[0-9a-f]{16}$")) hashes[m.Groups[1].Value] = m.Groups[2].Value;
                    else names[m.Groups[1].Value] = m.Groups[2].Value;
                }
                foreach (KeyValuePair<string, string> n in names)
                {
                    string hash;
                    if (!Regex.IsMatch(n.Value, "HomeTimeline|LoggedInMain|TweetDetail|Search|Notification|Profile|UserTweets|Bookmark|Explore|Trend|GenericTimeline") || !hashes.TryGetValue(n.Key, out hash)) continue;
                    string url = "https://abs.twimg.com/responsive-web/client-web/" + n.Value + "." + hash + "a.js";
                    if (!scripts.Contains(url)) scripts.Add(url);
                    if (scripts.Count > 20) break;
                }
            }
            home = null;
            _noScripts = scripts.Count == 0;
            int found = 0;
            foreach (string url in scripts)
            {
                string js;
                try { js = await GetTextAsync(new Uri(url)); } catch (Exception) { continue; }
                foreach (Match m in Regex.Matches(js, @"queryId:""([\w-]+)"",operationName:""(\w+)"""))
                {
                    KnownIds[m.Groups[2].Value] = m.Groups[1].Value;
                    ApplicationData.Current.LocalSettings.Values["qid_" + m.Groups[2].Value] = m.Groups[1].Value;
                    found++;
                }
                js = null;
            }
            Log("ids das operações: " + found + " em " + scripts.Count + " ficheiros");
        }

        // empty when X answers with anything but the page
        private static async Task<string> GetTextAsync(Uri u)
        {
            using (HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Get, u))
            {
                r.Headers.TryAppendWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
                using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                {
                    HttpResponseMessage res = await Http.SendRequestAsync(r).AsTask(limit.Token);
                    return res.IsSuccessStatusCode ? await Utf8Async(res) : string.Empty;
                }
            }
        }

        // X often sends no charset: read as UTF-8 always (otherwise "Vitória" comes out "VitÃ³ria")
        private static async Task<string> Utf8Async(HttpResponseMessage res)
        {
            Windows.Storage.Streams.IBuffer buffer = await res.Content.ReadAsBufferAsync();
            byte[] bytes = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(buffer);
            return Encoding.UTF8.GetString(bytes, 0, bytes.Length);
        }

        // ---- the "features" every query sends: X answers which are missing, and those are added and kept ----

        private const string BaseFeatures = "{\"rweb_video_screen_enabled\":false,\"profile_label_improvements_pcf_label_in_post_enabled\":true,\"rweb_tipjar_consumption_enabled\":true," +
            "\"verified_phone_label_enabled\":false,\"creator_subscriptions_tweet_preview_api_enabled\":true,\"responsive_web_graphql_timeline_navigation_enabled\":true," +
            "\"responsive_web_graphql_skip_user_profile_image_extensions_enabled\":false,\"premium_content_api_read_enabled\":false,\"communities_web_enable_tweet_community_results_fetch\":true," +
            "\"c9s_tweet_anatomy_moderator_badge_enabled\":true,\"responsive_web_grok_analyze_button_fetch_trends_enabled\":false,\"responsive_web_grok_analyze_post_followups_enabled\":false," +
            "\"responsive_web_jetfuel_frame\":false,\"responsive_web_grok_share_attachment_enabled\":true,\"articles_preview_enabled\":true,\"responsive_web_edit_tweet_api_enabled\":true," +
            "\"graphql_is_translatable_rweb_tweet_is_translatable_enabled\":true,\"view_counts_everywhere_api_enabled\":true,\"longform_notetweets_consumption_enabled\":true," +
            "\"responsive_web_twitter_article_tweet_consumption_enabled\":true,\"tweet_awards_web_tipping_enabled\":false,\"responsive_web_grok_show_grok_translated_post\":false," +
            "\"responsive_web_grok_analysis_button_from_backend\":false,\"creator_subscriptions_quote_tweet_preview_enabled\":false,\"freedom_of_speech_not_reach_fetch_enabled\":true," +
            "\"standardized_nudges_misinfo\":true,\"tweet_with_visibility_results_prefer_gql_limited_actions_policy_enabled\":true,\"longform_notetweets_rich_text_read_enabled\":true," +
            "\"longform_notetweets_inline_media_enabled\":true,\"responsive_web_grok_image_annotation_enabled\":true,\"responsive_web_enhance_cards_enabled\":false}";

        private static JsonObject Features()
        {
            JsonObject f = JsonObject.Parse(BaseFeatures);
            string extra = ApplicationData.Current.LocalSettings.Values["features_extra"] as string;
            if (!string.IsNullOrEmpty(extra)) foreach (string n in extra.Split(',')) if (n.Length > 0 && !f.ContainsKey(n)) f[n] = JsonValue.CreateBooleanValue(false);
            return f;
        }

        // "The following features cannot be null: a, b" -> a and b are kept, sent as false from now on
        private static bool LearnFeatures(string body)
        {
            Match m = Regex.Match(body ?? string.Empty, @"features cannot be null: ([\w, ]+)");
            if (!m.Success) return false;
            string extra = ApplicationData.Current.LocalSettings.Values["features_extra"] as string ?? string.Empty;
            List<string> all = extra.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            foreach (string n in m.Groups[1].Value.Split(',').Select(x => x.Trim())) if (n.Length > 0 && !all.Contains(n)) all.Add(n);
            ApplicationData.Current.LocalSettings.Values["features_extra"] = string.Join(",", all);
            return true;
        }

        // ---- one query ----

        public static int RateLeft = 99;

        private static async Task<JsonObject> GraphAsync(string op, JsonObject variables, bool post, bool features = true, int attempt = 0, string tryId = null, int session = 0)
        {
            if (session == 0) session = _session;
            if (!SignedIn) throw new XException("Entra na tua conta.", true);
            Restore();
            string id = tryId ?? IdOf(op);
            if (id == null) { await DiscoverAsync(); id = IdOf(op); }
            if (id == null) { Log(op + ": sem id"); throw XException.Site(); }

            Same(session);   // the search for the id takes its time
            string path = "https://x.com/i/api/graphql/" + id + "/" + op;
            HttpRequestMessage r;
            if (post)
            {
                JsonObject body = new JsonObject();
                body["variables"] = variables;
                if (features) body["features"] = Features();
                body["queryId"] = JsonValue.CreateStringValue(id);
                r = new HttpRequestMessage(HttpMethod.Post, new Uri(path)) { Content = new HttpStringContent(body.Stringify(), Windows.Storage.Streams.UnicodeEncoding.Utf8, "application/json") };
            }
            else
            {
                string q = "?variables=" + Uri.EscapeDataString(variables.Stringify()) + (features ? "&features=" + Uri.EscapeDataString(Features().Stringify()) : string.Empty);
                r = new HttpRequestMessage(HttpMethod.Get, new Uri(path + q));
            }
            AddHeaders(r);

            HttpResponseMessage res;
            string text;
            try
            {
                using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    res = await Http.SendRequestAsync(r).AsTask(limit.Token);
                text = await Utf8Async(res);
            }
            catch (Exception ex)
            {
                Log(op + ": sem ligação " + ex.HResult.ToString("X"));
                if (Once(op) && !Rocka.Falhas.NeverLeft(ex)) throw Doubt();
                throw new XException("Sem ligação ao X.");
            }
            finally { r.Dispose(); }

            Same(session);
            string left;
            if (res.Headers.TryGetValue("x-rate-limit-remaining", out left)) int.TryParse(left, out RateLeft);
            int code = (int)res.StatusCode;
            Log(op + ": " + code + (res.IsSuccessStatusCode ? string.Empty : " " + Scrub(text.Length > 220 ? text.Substring(0, 220) : text)));

            if (code == 401 || (code == 403 && (text.Contains("\"code\":32") || text.Contains("\"code\":89") || text.Contains("\"code\":353"))))
            {
                if (code == 403 && text.Contains("\"code\":353") && attempt == 0) return await GraphAsync(op, variables, post, features, attempt + 1, tryId, session);   // a renewed ct0: once more
                if (SignedIn) Rocka.Passos.Session("x", "x.entrar", false);
                throw new XException("A sessão do X terminou. Entra outra vez.", true);
            }
            if (code == 400 && LearnFeatures(text) && attempt < 2) return await GraphAsync(op, variables, post, features, attempt + 1, tryId, session);
            if (code == 404 || text.Contains("GRAPHQL_VALIDATION_FAILED"))
            {
                // the operation has another id now, or X answers this one only to its own site. The id we have is never dropped:
                // with the site written anew (Dec 2026) there may be none to put in its place
                if (tryId == null && attempt == 0) { await DiscoverAsync(); if (IdOf(op) != id) return await GraphAsync(op, variables, post, features, attempt + 1, null, session); }
                string spare = SpareAfter(op, id);
                if (spare != null) return await GraphAsync(op, variables, post, features, 0, spare, session);
                throw XException.Site();
            }
            if (code == 403 && text.Trim().Length < 4) throw XException.Site();   // refused with no reason given
            if (code == 429) throw new XException("O X pediu uma pausa (demasiados pedidos). Tenta daqui a uns minutos.");
            JsonObject root;
            if (Once(op) && code >= 500) throw Doubt();
            if (!JsonObject.TryParse(text, out root)) throw Once(op) && res.IsSuccessStatusCode ? Doubt() : new XException("O X respondeu algo inesperado (" + code + ").");
            if (!res.IsSuccessStatusCode && !root.ContainsKey("data")) throw new XException("O X recusou (" + code + "): " + FirstError(root));
            if (tryId != null) KnownIds[op] = id;   // this one works: asked first from now on
            if (SignedIn) Rocka.Passos.Session("x", "x.entrar", true);   // not the late answer of an account just signed out
            return root;
        }

        // what would be there twice if asked again after a doubt
        private static bool Once(string op) { return op == "CreateTweet" || op == "CreateList"; }

        public static int Session { get { return _session; } }

        // Asked in one account's name and the account changed meanwhile: nothing more is done with it. A late answer may also have put its
        // own cookies over the new account's, so those are set again
        private static void Same(int session)
        {
            if (session == _session) return;
            foreach (HttpCookie c in Filter.CookieManager.GetCookies(Site).ToList()) Filter.CookieManager.DeleteCookie(c);
            Restore();
            throw new XException(Rocka.Lang.L("A conta mudou entretanto."));
        }

        private static XException Doubt() { return new XException(Rocka.Lang.L("Não sei se foi: a ligação falhou a meio. Vê no X antes de repetir.")) { Unsure = true }; }

        // Each request goes as the app's own: X's site also signs its requests, and what asks for that signature is left to the site (XException.OnlySite)
        private static void AddHeaders(HttpRequestMessage r)
        {
            r.Headers.TryAppendWithoutValidation("authorization", "Bearer " + Bearer);
            r.Headers.TryAppendWithoutValidation("x-csrf-token", Cookie("ct0") ?? string.Empty);   // read fresh: X renews it
            r.Headers.TryAppendWithoutValidation("x-twitter-auth-type", "OAuth2Session");
            r.Headers.TryAppendWithoutValidation("x-twitter-active-user", "yes");
            r.Headers.TryAppendWithoutValidation("x-twitter-client-language", "pt");
            r.Headers.TryAppendWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
            r.Headers.TryAppendWithoutValidation("Referer", "https://x.com/home");
        }

        private static string FirstError(JsonObject root)
        {
            JsonArray errors = Arr(root, "errors");
            if (errors != null && errors.Count > 0) return Str(errors[0].GetObject(), "message");
            return string.Empty;
        }

        private static bool HasErrorCode(JsonObject root, int code)
        {
            JsonArray errors = Arr(root, "errors");
            if (errors == null) return false;
            foreach (IJsonValue e in errors) if (e.ValueType == JsonValueType.Object && (int)e.GetObject().GetNamedNumber("code", 0) == code) return true;
            return false;
        }

        // ---- reading what comes back ----

        private static string Str(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.String ? o.GetNamedString(k) : string.Empty; }
        private static JsonObject Obj(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Object ? o.GetNamedObject(k) : null; }
        private static JsonArray Arr(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Array ? o.GetNamedArray(k) : null; }
        private static long Num(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Number ? (long)o.GetNamedNumber(k) : 0; }
        private static bool Bool(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Boolean && o.GetNamedBoolean(k); }
        private static JsonObject Path(JsonObject o, params string[] keys) { foreach (string k in keys) { o = Obj(o, k); if (o == null) return null; } return o; }

        // the timeline sits at a different place for each query: the first "instructions" found, wherever it is
        private static JsonArray FindInstructions(JsonObject o, int depth = 0)
        {
            if (o == null || depth > 8) return null;
            JsonArray here = Arr(o, "instructions");
            if (here != null) return here;
            foreach (KeyValuePair<string, IJsonValue> kv in o)
                if (kv.Value.ValueType == JsonValueType.Object)
                {
                    JsonArray found = FindInstructions(kv.Value.GetObject(), depth + 1);
                    if (found != null) return found;
                }
            return null;
        }

        private static TweetPage<Tweet> ParseTimeline(JsonObject root)
        {
            TweetPage<Tweet> page = new TweetPage<Tweet>();
            JsonArray instructions = FindInstructions(Obj(root, "data"));
            if (instructions == null) return page;
            HashSet<string> seen = new HashSet<string>();
            foreach (IJsonValue iv in instructions)
            {
                if (iv.ValueType != JsonValueType.Object) continue;
                JsonObject ins = iv.GetObject();
                List<JsonObject> entries = new List<JsonObject>();
                JsonArray list = Arr(ins, "entries");
                if (list != null) foreach (IJsonValue e in list) if (e.ValueType == JsonValueType.Object) entries.Add(e.GetObject());
                JsonArray moduleItems = Arr(ins, "moduleItems");   // a profile's media grid arrives as items added to a module
                if (moduleItems != null)
                    foreach (IJsonValue e in moduleItems)
                        if (e.ValueType == JsonValueType.Object)
                        {
                            JsonObject mi = e.GetObject();
                            JsonObject wrapped = new JsonObject();
                            wrapped["items"] = new JsonArray { mi };
                            JsonObject fake = new JsonObject();
                            fake["entryId"] = JsonValue.CreateStringValue(Str(mi, "entryId"));
                            fake["content"] = wrapped;
                            entries.Add(fake);
                        }
                JsonObject single = Obj(ins, "entry");
                if (single != null) entries.Add(single);   // TimelineReplaceEntry: the next page's cursor comes this way
                foreach (JsonObject entry in entries)
                {
                    string entryId = Str(entry, "entryId");
                    JsonObject content = Obj(entry, "content");
                    if (entryId.StartsWith("cursor-bottom", StringComparison.Ordinal) || entryId.StartsWith("cursor-showmorethreads", StringComparison.Ordinal))
                    {
                        string v = Str(content, "value");
                        if (v.Length == 0) v = Str(Obj(content, "itemContent"), "value");
                        // "more replies" is the only way on that X gives under some posts
                        if (v.Length > 0 && (page.Next == null || entryId.StartsWith("cursor-bottom", StringComparison.Ordinal))) page.Next = v;
                        continue;
                    }
                    if (entryId.Contains("promoted") || entryId.StartsWith("tweetdetailrelatedtweets", StringComparison.Ordinal)) continue;   // ads, and "discover more" under a post: not its replies
                    // a single post, or a module of several (a conversation shown together)
                    List<JsonObject> results = new List<JsonObject>();
                    JsonObject one = Path(content, "itemContent", "tweet_results", "result");
                    if (one != null) results.Add(one);
                    JsonArray items = Arr(content, "items");
                    if (items != null)
                        foreach (IJsonValue it in items)
                        {
                            JsonObject r = it.ValueType == JsonValueType.Object ? Path(it.GetObject(), "item", "itemContent", "tweet_results", "result") : null;
                            if (r != null) results.Add(r);
                        }
                    foreach (JsonObject r in results)
                    {
                        if (Obj(r, "promotedMetadata") != null) continue;   // an ad dressed as a post
                        Tweet t = ToTweet(r);
                        if (t != null && seen.Add(t.Id)) page.Items.Add(t);
                    }
                }
            }
            return page;
        }

        private static JsonObject Unwrap(JsonObject r)
        {
            if (r == null) return null;
            string type = Str(r, "__typename");
            if (type == "TweetWithVisibilityResults") return Obj(r, "tweet");
            if (type == "TweetTombstone" || type == "TweetUnavailable") return null;
            return r;
        }

        private static Tweet ToTweet(JsonObject result)
        {
            JsonObject r = Unwrap(result);
            JsonObject legacy = Obj(r, "legacy");
            if (legacy == null) return null;

            // a repost: the post shown is the original, with who reposted it on top
            JsonObject inner = Unwrap(Path(legacy, "retweeted_status_result", "result"));
            if (inner != null)
            {
                Tweet original = ToTweet(inner);
                if (original != null) { string who, at; bool v; UserOf(r, out who, out at, out v); original.RepostedBy = who; return original; }
            }

            Tweet t = new Tweet { Id = Str(legacy, "id_str") };
            if (t.Id.Length == 0) t.Id = Str(r, "rest_id");
            string name, handle; bool verified;
            t.AvatarUrl = UserOf(r, out name, out handle, out verified);
            t.Name = name; t.Handle = handle; t.Verified = verified;
            t.AuthorId = Str(Path(r, "core", "user_results", "result"), "rest_id");
            t.Poll = ToPoll(Obj(r, "card"));

            string text = Str(Path(r, "note_tweet", "note_tweet_results", "result"), "text");   // a long post
            if (text.Length == 0) text = Str(legacy, "full_text");
            JsonObject entities = Obj(legacy, "entities");
            JsonArray urls = Arr(entities, "urls");
            if (urls != null) foreach (IJsonValue u in urls) { JsonObject uo = u.GetObject(); string s = Str(uo, "url"); if (s.Length > 0) text = text.Replace(s, Str(uo, "expanded_url")); }
            JsonArray media = Arr(Obj(legacy, "extended_entities"), "media") ?? Arr(entities, "media");
            if (media != null)
                foreach (IJsonValue mv in media)
                {
                    if (mv.ValueType != JsonValueType.Object || t.Media.Count >= 4) continue;
                    JsonObject m = mv.GetObject();
                    string link = Str(m, "url");
                    if (link.Length > 0) text = text.Replace(link, string.Empty);   // the picture's own t.co address, not text
                    MediaItem one = new MediaItem { Url = Str(m, "media_url_https") };
                    if (one.Url.Length == 0) continue;
                    JsonObject size = Path(m, "original_info");
                    long w = Num(size, "width"), h = Num(size, "height");
                    if (w > 0) one.Ratio = (double)h / w;
                    string type = Str(m, "type");
                    if (type == "video" || type == "animated_gif") one.Video = SmallestMp4(Arr(Obj(m, "video_info"), "variants"));
                    t.Media.Add(one);
                }
            if (t.Media.Count > 0) { t.PhotoUrl = t.Media[0].Url; t.PhotoRatio = t.Media[0].Ratio; t.VideoUrl = t.Media[0].Video; }
            t.Text = System.Net.WebUtility.HtmlDecode(text).Trim();
            long views;
            if (long.TryParse(Str(Obj(r, "views"), "count"), out views)) t.Views = views;
            t.Replies = Num(legacy, "reply_count");
            t.Reposts = Num(legacy, "retweet_count") + Num(legacy, "quote_count");
            t.Likes = Num(legacy, "favorite_count");
            t.Liked = Bool(legacy, "favorited");
            t.Reposted = Bool(legacy, "retweeted");
            t.Bookmarked = Bool(legacy, "bookmarked");
            t.ReplyTo = Str(legacy, "in_reply_to_screen_name");
            DateTimeOffset when;
            if (DateTimeOffset.TryParseExact(Str(legacy, "created_at"), "ddd MMM dd HH:mm:ss +0000 yyyy", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out when)) t.Time = when;

            JsonObject quoted = Unwrap(Path(r, "quoted_status_result", "result"));
            if (quoted != null)
            {
                Tweet q = ToTweet(quoted);
                if (q != null) { t.QuoteText = q.Text.Length > 0 ? q.Text : "…"; t.QuoteHandle = q.Handle; t.QuoteId = q.Id; t.QuotePhotoUrl = q.PhotoUrl; }
            }
            return t.Id.Length > 0 ? t : null;
        }

        // a poll comes as the post's card: "poll2choice_text_only", its answers and votes among the card's values
        private static Poll ToPoll(JsonObject card)
        {
            JsonObject c = Obj(card, "legacy") ?? card;
            string name = Str(c, "name");
            if (!Regex.IsMatch(name, "^poll[2-4]choice")) return null;
            Poll p = new Poll { CardName = name, CardUri = Str(c, "url") };
            if (p.CardUri.Length == 0) p.CardUri = Str(card, "rest_id");
            Dictionary<string, JsonObject> values = CardValues(c);
            Func<string, string> s = k => { JsonObject v; return values.TryGetValue(k, out v) ? Str(v, "string_value") : string.Empty; };
            for (int i = 1; i <= 4; i++)
            {
                string label = s("choice" + i + "_label");
                if (label.Length == 0) break;
                long n; long.TryParse(s("choice" + i + "_count"), out n);
                p.Choices.Add(new Poll.Choice { Label = System.Net.WebUtility.HtmlDecode(label), Votes = n });
            }
            int mine; if (int.TryParse(s("selected_choice"), out mine) && mine <= p.Choices.Count) p.Mine = Math.Max(0, mine);
            JsonObject final;
            p.Final = values.TryGetValue("counts_are_final", out final) && Bool(final, "boolean_value");
            DateTimeOffset ends;
            if (DateTimeOffset.TryParse(s("end_datetime_utc"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out ends)) p.Ends = ends;
            return p.Choices.Count >= 2 ? p : null;
        }

        // a list of { key, value } in a timeline, an object by key in the answer to a vote
        private static Dictionary<string, JsonObject> CardValues(JsonObject c)
        {
            Dictionary<string, JsonObject> values = new Dictionary<string, JsonObject>();
            JsonArray list = Arr(c, "binding_values");
            if (list != null) foreach (IJsonValue v in list) { JsonObject o = v.ValueType == JsonValueType.Object ? v.GetObject() : null; JsonObject one = Obj(o, "value"); if (one != null) values[Str(o, "key")] = one; }
            JsonObject byKey = Obj(c, "binding_values");
            if (byKey != null) foreach (KeyValuePair<string, IJsonValue> kv in byKey) if (kv.Value.ValueType == JsonValueType.Object) values[kv.Key] = kv.Value.GetObject();
            return values;
        }

        // the author: X moved these fields in 2025 (core / avatar), older answers keep them in legacy
        private static string UserOf(JsonObject r, out string name, out string handle, out bool verified)
        {
            JsonObject u = Path(r, "core", "user_results", "result");
            JsonObject core = Obj(u, "core"), legacy = Obj(u, "legacy");
            name = Str(core, "name"); if (name.Length == 0) name = Str(legacy, "name");
            handle = Str(core, "screen_name"); if (handle.Length == 0) handle = Str(legacy, "screen_name");
            verified = Bool(u, "is_blue_verified") || Bool(legacy, "verified");
            string avatar = Str(Obj(u, "avatar"), "image_url");
            if (avatar.Length == 0) avatar = Str(legacy, "profile_image_url_https");
            return avatar.Replace("_normal.", "_bigger.");
        }

        // the lightest mp4 (the phone's screen and data), never the streaming playlist
        private static string SmallestMp4(JsonArray variants)
        {
            if (variants == null) return null;
            string best = null; long bestRate = long.MaxValue;
            foreach (IJsonValue v in variants)
            {
                JsonObject o = v.GetObject();
                if (Str(o, "content_type") != "video/mp4") continue;
                long rate = Num(o, "bitrate");
                if (rate < bestRate) { bestRate = rate; best = Str(o, "url"); }
            }
            return best;
        }

        // ---- what the app asks for ----

        private static JsonObject Vars(params object[] kv)
        {
            JsonObject o = new JsonObject();
            for (int i = 0; i + 1 < kv.Length; i += 2)
            {
                string k = (string)kv[i]; object v = kv[i + 1];
                if (v == null) continue;
                if (v is string) o[k] = JsonValue.CreateStringValue((string)v);
                else if (v is bool) o[k] = JsonValue.CreateBooleanValue((bool)v);
                else if (v is int) o[k] = JsonValue.CreateNumberValue((int)v);
                else if (v is IJsonValue) o[k] = (IJsonValue)v;
            }
            return o;
        }

        /// <summary>"A seguir": the people followed, newest first.</summary>
        public static async Task<TweetPage<Tweet>> FollowingAsync(string cursor)
        {
#if DEBUG
            if (Fake) return FakePage("seguir");
#endif
            return ParseTimeline(await GraphAsync("HomeLatestTimeline", Vars("count", 20, "cursor", cursor, "includePromotedContent", false, "latestControlAvailable", true, "requestContext", cursor == null ? "launch" : null), true));
        }

        /// <summary>"Para ti": X's own choice.</summary>
        public static async Task<TweetPage<Tweet>> ForYouAsync(string cursor)
        {
#if DEBUG
            if (Fake) return FakePage("ti");
#endif
            return ParseTimeline(await GraphAsync("HomeTimeline", Vars("count", 20, "cursor", cursor, "includePromotedContent", false, "latestControlAvailable", true, "requestContext", cursor == null ? "launch" : null), true));
        }

        /// <summary>A search. trend: the one X makes when a trend is touched, the most liked first; otherwise the newest first.</summary>
        public static async Task<TweetPage<Tweet>> SearchAsync(string query, string cursor, bool trend = false)
        {
#if DEBUG
            if (Fake) { if (query == "recusa") throw XException.Site(); return FakePage(query); }
#endif
            return ParseTimeline(await GraphAsync("SearchTimeline", Vars("rawQuery", query, "count", 20, "cursor", cursor, "querySource", trend ? "trend_click" : "typed_query", "product", trend ? "Top" : "Latest"), false));
        }

        // ---- what is trending ----

        /// <summary>The most liked posts of the last two days in the owner's two timelines. X's own search is only for its site.</summary>
        public static async Task<TweetPage<Tweet>> TopAsync(string cursor)
        {
#if DEBUG
            if (Fake) return new TweetPage<Tweet> { Items = FakePage("alta").Items.OrderByDescending(t => t.Likes).ToList() };
#endif
            List<Tweet> all = new List<Tweet>();
            TweetPage<Tweet> first = await ForYouAsync(null);
            all.AddRange(first.Items);
            // the rest is a bonus: what has come so far is shown when one of these fails
            try { if (first.Next != null) all.AddRange((await ForYouAsync(first.Next)).Items); } catch (XException) { }
            try { all.AddRange((await FollowingAsync(null)).Items); } catch (XException) { }
            DateTimeOffset since = DateTimeOffset.UtcNow.AddDays(-2);
            return new TweetPage<Tweet> { Items = all.Where(t => t.Time > since).GroupBy(t => t.Id).Select(g => g.First()).OrderByDescending(t => t.Likes).Take(30).ToList() };
        }

        private static bool _trendsMoved;   // the first way stopped existing: not looked for again while the app is open (a few MB each time)

        /// <summary>The subjects of the moment, in X's own order. Asked as its "Explorar" page asks; failing that, the older way.</summary>
        public static async Task<List<Trend>> TrendsAsync()
        {
#if DEBUG
            if (Fake) return FakeTrends();
#endif
            List<Trend> list = new List<Trend>();
            if (!_trendsMoved)
            {
                try
                {
                    JsonObject r = await GraphAsync("GenericTimelineById", Vars("timelineId", "VGltZWxpbmU6DAC2CwABAAAACHRyZW5kaW5nAAA=", "count", 20, "withQuickPromoteEligibilityTweetFields", true), false);
                    CollectTrends(Obj(r, "data"), list, 0);
                    if (list.Count == 0) Log("temas: resposta sem temas");
                }
                catch (XException ex)
                {
                    if (ex.NeedsLogin) throw;
                    _trendsMoved = !ex.Message.StartsWith("Sem ligação", StringComparison.Ordinal) && !ex.Message.Contains("pausa");   // refused even after looking for its new id
                    Log("temas: " + ex.Message);
                }
            }
            if (list.Count == 0)
                CollectTrends(await GetJsonAsync("/i/api/2/guide.json", "?count=20&include_page_configuration=true&initial_tab_id=trending", "temas (guia)"), list, 0);
            return list;
        }

        // the list sits at a different depth in each of the two answers: every object that looks like a trend, in the order it comes.
        // The ones grouped under another ("em alta com...") are not gone into.
        private static void CollectTrends(IJsonValue v, List<Trend> list, int depth)
        {
            if (v == null || depth > 16 || list.Count >= 20) return;
            if (v.ValueType == JsonValueType.Array) { foreach (IJsonValue one in v.GetArray()) CollectTrends(one, list, depth + 1); return; }
            if (v.ValueType != JsonValueType.Object) return;
            JsonObject o = v.GetObject();
            string name = Str(o, "name");
            JsonObject about = Obj(o, "trend_metadata") ?? Obj(o, "trendMetadata");
            if (name.Length > 0 && (about != null || Str(o, "__typename") == "TimelineTrend"))
            {
                if (list.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))) return;
                string count = Str(about, "meta_description"), where = Str(about, "domain_context");
                if (count.Length == 0) count = Str(about, "metaDescription");
                if (where.Length == 0) where = Str(about, "domainContext");
                list.Add(new Trend { Name = name, Line = count.Length > 0 ? count : where, Query = TrendQuery(Str(Obj(o, "trend_url") ?? Obj(o, "url"), "url"), name) });
                return;
            }
            foreach (KeyValuePair<string, IJsonValue> kv in o) CollectTrends(kv.Value, list, depth + 1);
        }

        // X gives the address of the search itself (twitter://search?query=...); without it, the name
        private static string TrendQuery(string url, string name)
        {
            Match m = Regex.Match(url, @"[?&](?:query|q)=([^&]+)");
            if (m.Success) try { return Uri.UnescapeDataString(m.Groups[1].Value.Replace('+', ' ')); } catch (Exception) { }
            return name;
        }

        // one of X's older addresses, with the same signature as the rest
        private static async Task<JsonObject> GetJsonAsync(string path, string query, string what)
        {
            if (!SignedIn) throw new XException("Entra na tua conta.", true);
            Restore();
            int session = _session;
            using (HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Get, new Uri("https://x.com" + path + query)))
            {
                AddHeaders(r);
                HttpResponseMessage res;
                try
                {
                    using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                        res = await Http.SendRequestAsync(r).AsTask(limit.Token);
                }
                catch (Exception) { throw new XException("Sem ligação ao X."); }
                Same(session);
                int code = (int)res.StatusCode;
                Log(what + ": " + code);
                JsonObject root;   // a 401 here says nothing of the session: only the main queries decide that it ended
                if (!res.IsSuccessStatusCode || !JsonObject.TryParse(await Utf8Async(res), out root)) throw new XException("O X recusou (" + code + ").");
                return root;
            }
        }

        /// <summary>A post and its replies (the post itself first).</summary>
        public static async Task<TweetPage<Tweet>> DetailAsync(string id, string cursor = null, bool newest = false)
        {
#if DEBUG
            if (Fake) return ParseTimeline(FakeDetail(id, cursor));
#endif
            JsonObject root = await GraphAsync("TweetDetail", Vars("focalTweetId", id, "cursor", cursor, "referrer", cursor == null ? null : "tweet", "with_rux_injections", false, "rankingMode", newest ? "Recency" : "Relevance", "includePromotedContent", false,
                "withCommunity", true, "withQuickPromoteEligibilityTweetFields", false, "withBirdwatchNotes", false, "withVoice", true), false);
            TweetPage<Tweet> page = ParseTimeline(root);
            Log("conversa: " + page.Items.Count + " lidas de " + Kinds(root) + (page.Next != null ? "; há mais" : string.Empty));
            return page;
        }

        // what X sent, by kind and number only ("tweet 1, conversationthread 12, cursor 1"): tells an answer with no replies from one we failed to read
        private static string Kinds(JsonObject root)
        {
            Dictionary<string, int> kinds = new Dictionary<string, int>();
            JsonArray instructions = FindInstructions(Obj(root, "data"));
            if (instructions == null) return "nada";
            foreach (IJsonValue i in instructions)
            {
                JsonArray entries = i.ValueType == JsonValueType.Object ? Arr(i.GetObject(), "entries") ?? Arr(i.GetObject(), "moduleItems") : null;
                if (entries == null) continue;
                foreach (IJsonValue e in entries)
                {
                    string kind = e.ValueType == JsonValueType.Object ? Regex.Replace(Str(e.GetObject(), "entryId"), "-?[0-9].*$", string.Empty) : "?";
                    int n;
                    kinds[kind] = kinds.TryGetValue(kind, out n) ? n + 1 : 1;
                }
            }
            return kinds.Count == 0 ? "nada" : string.Join(", ", kinds.Select(k => k.Key + " " + k.Value));
        }

        public static async Task LikeAsync(Tweet t, bool on)
        {
            JsonObject r = await GraphAsync(on ? "FavoriteTweet" : "UnfavoriteTweet", Vars("tweet_id", t.Id), true, false);
            if (Arr(r, "errors") != null && !HasErrorCode(r, 139) && !HasErrorCode(r, 144)) throw new XException(FirstError(r));   // 139: already liked
        }

        public static async Task RepostAsync(Tweet t, bool on)
        {
            JsonObject r = on ? await GraphAsync("CreateRetweet", Vars("tweet_id", t.Id, "dark_request", false), true, false)
                              : await GraphAsync("DeleteRetweet", Vars("source_tweet_id", t.Id, "dark_request", false), true, false);
            if (Arr(r, "errors") != null && !HasErrorCode(r, 327)) throw new XException(FirstError(r));   // 327: already reposted
        }

        /// <summary>A new post, or a reply when replyTo is given. quote: the post it cites; files: up to four photos, or one video or GIF.</summary>
        public static async Task PostAsync(string text, string replyTo, Tweet quote = null, IList<Upload> files = null, Action<string> say = null, Group community = null, string poll = null, int session = 0)
        {
            if (session == 0) session = _session;
            Same(session);   // never in another's name
            JsonArray pictures = new JsonArray();
            if (files != null)
                foreach (Upload f in files)
                {
                    if (f.Id == null) f.Id = await UploadAsync(f, files.Count, files.IndexOf(f), say ?? (s => { }));
                    pictures.Add(Vars("media_id", f.Id, "tagged_users", new JsonArray()));
                }
            if (say != null) say(Rocka.Lang.L("a enviar..."));
            JsonObject media = Vars("media_entities", pictures, "possibly_sensitive", false);
            JsonObject v = Vars("tweet_text", text.Replace("\r\n", "\n").Replace('\r', '\n'), "dark_request", false, "media", media, "semantic_annotation_ids", new JsonArray());
            if (replyTo != null) v["reply"] = Vars("in_reply_to_tweet_id", replyTo, "exclude_reply_user_ids", new JsonArray());
            if (quote != null) v["attachment_url"] = JsonValue.CreateStringValue("https://x.com/" + quote.Handle + "/status/" + quote.Id);
            if (poll != null) v["card_uri"] = JsonValue.CreateStringValue(poll);
            if (community != null) { v["semantic_annotation_ids"] = new JsonArray { Vars("entity_id", community.Id, "group_id", "8", "domain_id", "31") }; v["broadcast"] = JsonValue.CreateBooleanValue(false); }
            JsonObject r = await GraphAsync("CreateTweet", v, true, true, 0, null, session);
            JsonObject made = Path(r, "data", "create_tweet", "tweet_results", "result");
            if (Str(made, "rest_id").Length > 0 || Str(Obj(made, "tweet"), "rest_id").Length > 0) return;
            if (Arr(r, "errors") != null) throw new XException(FirstError(r));
            throw new XException(Rocka.Lang.L("O X não confirmou a publicação. Vê no X antes de repetir.")) { Unsure = true };   // answered, with no post in it
        }

        // A file goes up in steps (its size, its bytes in pieces, done) and comes back as a number the post then carries.
        // After a video or a GIF, X still takes a while to make it its own: the post waits for that.
        private const uint PieceSize = 2 * 1024 * 1024;

        private static async Task<string> UploadAsync(Upload u, int count, int index, Action<string> say)
        {
            const string Where = "https://upload.x.com/i/media/upload.json?command=";
            bool video = u.Category == "tweet_video";
            string refused = Rocka.Lang.L(video ? "O X não aceitou o vídeo." : u.File != null ? "O X não aceitou o GIF." : "O X não aceitou a fotografia.");
            string doing = Rocka.Lang.L("a enviar...") + (count > 1 ? " " + (index + 1) + "/" + count : string.Empty);
            say(doing);
            if (u.Sent == null) await SendBytesAsync(u, Where, refused, doing, say);
            string id = u.Sent;
            try
            {
                JsonObject r;
                if (u.Closed) r = await StatusAsync(Where, id, refused);
                else { r = await UploadStepAsync(HttpMethod.Post, Where + "FINALIZE&media_id=" + id, null, 60, refused); u.Closed = true; }
                DateTime until = DateTime.UtcNow.AddMinutes(6);
                for (JsonObject work = Obj(r, "processing_info"); work != null; work = Obj(r, "processing_info"))
                {
                    string state = Str(work, "state");
                    if (state == "succeeded") break;
                    if (state == "failed") { string why = Str(Obj(work, "error"), "message"); throw new XException(refused + (why.Length > 0 ? " (" + why + ")" : string.Empty)); }
                    if (DateTime.UtcNow > until) throw new XException(refused);
                    say(Rocka.Lang.L("o X está a tratar do ficheiro..."));
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, Math.Min(15, Num(work, "check_after_secs")))));
                    r = await StatusAsync(Where, id, refused);
                }
                return id;
            }
            catch (XException ex) { if (!ex.Offline) { u.Sent = null; u.Closed = false; } throw; }   // refused: a second try sends it anew
        }

        // asked again a few times when the line fails: the file is already there
        private static async Task<JsonObject> StatusAsync(string where, string id, string refused)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return await UploadStepAsync(HttpMethod.Get, where + "STATUS&media_id=" + id, null, 30, refused); }
                catch (XException ex) { if (!ex.Offline || attempt >= 5) throw; }
                await Task.Delay(3000);
            }
        }

        private static async Task SendBytesAsync(Upload u, string Where, string refused, string doing, Action<string> say)
        {
            ulong size = u.File == null ? u.Bytes.Length : (await u.File.GetBasicPropertiesAsync()).Size;
            JsonObject r = await UploadStepAsync(HttpMethod.Post, Where + "INIT&total_bytes=" + size + "&media_type=" + Uri.EscapeDataString(u.Mime) + "&media_category=" + u.Category, null, 30, refused);
            string id = Str(r, "media_id_string");
            if (id.Length == 0) throw new XException(refused);
            if (u.File == null) await PieceAsync(Where, id, 0, u.Bytes, refused);
            else
                using (Windows.Storage.Streams.IRandomAccessStream from = await u.File.OpenReadAsync())
                {
                    int n = 0;
                    for (ulong at = 0; at < size; n++)
                    {
                        // read anew each time: a video is never whole in memory
                        Windows.Storage.Streams.IBuffer piece = await from.ReadAsync(new Windows.Storage.Streams.Buffer(PieceSize), PieceSize, Windows.Storage.Streams.InputStreamOptions.None);
                        if (piece.Length == 0) throw new XException(refused);
                        await PieceAsync(Where, id, n, piece, refused);
                        at += piece.Length;
                        say(doing + " " + (int)(100 * at / size) + "%");
                    }
                }
            u.Sent = id;
        }

        // one piece, tried again once: over a phone's network a single fault must not lose the whole video
        private static async Task PieceAsync(string where, string id, int n, Windows.Storage.Streams.IBuffer bytes, string refused)
        {
            for (int attempt = 0; ; attempt++)
            {
                HttpMultipartFormDataContent form = new HttpMultipartFormDataContent();
                form.Add(new HttpBufferContent(bytes), "media", "blob");
                try { await UploadStepAsync(HttpMethod.Post, where + "APPEND&media_id=" + id + "&segment_index=" + n, form, 120, refused); return; }   // a slow phone network has its time
                catch (XException ex) { if (ex.NeedsLogin || attempt > 0) throw; }
                await Task.Delay(1500);
            }
        }

        private static async Task<JsonObject> UploadStepAsync(HttpMethod how, string url, IHttpContent content, int seconds, string refused)
        {
            if (!SignedIn) throw new XException("Entra na tua conta.", true);
            Restore();
            int session = _session;
            using (HttpRequestMessage r = new HttpRequestMessage(how, new Uri(url)))
            {
                if (content != null) r.Content = content;
                AddHeaders(r);
                HttpResponseMessage res;
                try
                {
                    using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(seconds)))
                        res = await Http.SendRequestAsync(r).AsTask(limit.Token);
                }
                catch (Exception) { throw new XException("Sem ligação ao X.") { Offline = true }; }
                Same(session);
                int code = (int)res.StatusCode;
                Log("ficheiro: " + code);
                JsonObject root;
                if (!JsonObject.TryParse(await Utf8Async(res), out root)) root = new JsonObject();   // the bytes are answered with nothing at all
                if (!res.IsSuccessStatusCode) throw new XException(refused + " (" + code + ")");
                return root;
            }
        }

        // ---- one's own post taken down, and a vote ----

        /// <summary>Posts taken down here: X's lists may still bring them for a while.</summary>
        private static readonly HashSet<string> Deleted = new HashSet<string>();
        public static bool IsDeleted(string id) { return id != null && Deleted.Contains(id); }

        public static bool IsMine(Tweet t)
        {
            if (t == null) return false;
#if DEBUG
            if (Fake) return t.Handle == "joana";
#endif
            if (!string.IsNullOrEmpty(t.AuthorId) && t.AuthorId == MyId) return true;   // X does not always say whose session it is: the name then
            return MyHandle.Length > 0 && string.Equals(t.Handle, MyHandle, StringComparison.OrdinalIgnoreCase);
        }

        public static async Task DeleteAsync(Tweet t)
        {
#if DEBUG
            if (!Fake)
#endif
            {
                JsonObject r = await GraphAsync("DeleteTweet", Vars("tweet_id", t.Id, "dark_request", false), true, false);
                if (Arr(r, "errors") != null && !HasErrorCode(r, 144)) throw new XException(FirstError(r));   // 144: already gone
            }
            Deleted.Add(t.Id);
            TellChanged();
        }

        /// <summary>One vote, which X does not let change. The post's poll then has the votes.</summary>
        public static async Task VoteAsync(Tweet t, int choice)
        {
            Poll p = t.Poll;
#if DEBUG
            if (Fake) { p.Choices[choice - 1].Votes++; p.Mine = choice; return; }
#endif
            JsonObject r = await FormAsync("https://caps.x.com/v2/capi/passthrough/1", new Dictionary<string, string>
            {
                { "twitter:string:card_uri", p.CardUri }, { "twitter:long:original_tweet_id", t.Id }, { "twitter:string:response_card_name", p.CardName },
                { "twitter:string:cards_platform", "Web-12" }, { "twitter:string:selected_choice", choice.ToString(CultureInfo.InvariantCulture) }
            }, "votar");
            if (Arr(r, "errors") != null) throw new XException(FirstError(r));
            Dictionary<string, JsonObject> values = CardValues(Obj(r, "card"));
            bool fresh = false;
            for (int i = 0; i < p.Choices.Count; i++)
            {
                JsonObject v; long n;
                if (values.TryGetValue("choice" + (i + 1) + "_count", out v) && long.TryParse(Str(v, "string_value"), out n)) { p.Choices[i].Votes = n; fresh = true; }
            }
            if (!fresh) p.Choices[choice - 1].Votes++;   // X took it and did not tell the new numbers
            p.Mine = choice;
        }

        // ---- people silenced and blocked ----

        // what is known of each since the app opened (a profile seen, or something done here); X keeps the rest out of the lists itself
        private static readonly Dictionary<string, bool> Muted = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase), Blocked = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        public static bool IsMuted(string handle) { bool on; return handle != null && Muted.TryGetValue(handle, out on) && on; }
        public static bool IsBlocked(string handle) { bool on; return handle != null && Blocked.TryGetValue(handle, out on) && on; }

        /// <summary>A post went, or a person was silenced or blocked (or no longer): what is on screen looks again.</summary>
        public static event Action Changed;
        private static void TellChanged() { Feed.Sift(); Action h = Changed; if (h != null) h(); }

        /// <summary>True for a post no list shows. In a person's own page only what was taken down stays out.</summary>
        public static bool Hidden(Tweet t, bool theirPage = false) { return IsDeleted(t.Id) || !theirPage && (IsMuted(t.Handle) || IsBlocked(t.Handle)); }

        public static Task MuteAsync(string id, string handle, bool on) { return PersonAsync("mutes/users/", id, handle, on, Muted, on ? "silenciar" : "deixar de silenciar"); }
        public static Task BlockAsync(string id, string handle, bool on) { return PersonAsync("blocks/", id, handle, on, Blocked, on ? "bloquear" : "desbloquear"); }

        private static async Task PersonAsync(string what, string id, string handle, bool on, Dictionary<string, bool> known, string log)
        {
#if DEBUG
            if (!Fake)
#endif
            await FormAsync("https://x.com/i/api/1.1/" + what + (on ? "create" : "destroy") + ".json",
                new Dictionary<string, string> { { string.IsNullOrEmpty(id) ? "screen_name" : "user_id", string.IsNullOrEmpty(id) ? handle : id }, { "skip_status", "true" } }, log);
            known[handle] = on;
            TellChanged();
        }

        // a form sent as X's site does (follow, silence, block, vote)
        private static async Task<JsonObject> FormAsync(string url, Dictionary<string, string> fields, string what)
        {
            if (!SignedIn) throw new XException("Entra na tua conta.", true);
            Restore();
            int session = _session;
            using (HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Post, new Uri(url)))
            {
                AddHeaders(r);
                r.Content = new HttpFormUrlEncodedContent(fields);
                HttpResponseMessage res;
                string text;
                try
                {
                    using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                        res = await Http.SendRequestAsync(r).AsTask(limit.Token);
                    text = await Utf8Async(res);
                }
                catch (Exception ex) { Log(what + ": sem ligação " + ex.HResult.ToString("X")); throw new XException("Sem ligação ao X."); }
                Same(session);
                int code = (int)res.StatusCode;
                Log(what + ": " + code + (res.IsSuccessStatusCode ? string.Empty : " " + Scrub(text.Length > 220 ? text.Substring(0, 220) : text)));
                if (code == 401) throw new XException("A sessão do X terminou. Entra outra vez.", true);
                if (!res.IsSuccessStatusCode) throw new XException("O X recusou (" + code + ").");
                JsonObject root;
                return JsonObject.TryParse(text, out root) ? root : new JsonObject();
            }
        }

        // ---- saved posts ----

        public static async Task BookmarkAsync(Tweet t, bool on)
        {
            JsonObject r = await GraphAsync(on ? "CreateBookmark" : "DeleteBookmark", Vars("tweet_id", t.Id), true, false);
            if (Arr(r, "errors") != null && Obj(r, "data") == null) throw new XException(FirstError(r));
            t.Bookmarked = on;
        }

        public static async Task<TweetPage<Tweet>> BookmarksAsync(string cursor)
        {
#if DEBUG
            if (Fake) return FakePage("guardados");
#endif
            return ParseTimeline(await GraphAsync("Bookmarks", Vars("count", 20, "cursor", cursor, "includePromotedContent", false), false));
        }

        // ---- people ----

        public static async Task<Profile> ProfileAsync(string handle)
        {
#if DEBUG
            if (Fake) return new Profile { Id = "1", Name = "Ana Teste", Handle = handle, Bio = "Conta inventada.", AvatarUrl = FakeImage, Followers = 1284, Following = 310, Posts = 96 };
#endif
            JsonObject root = await GraphAsync("UserByScreenName", Vars("screen_name", handle, "withSafetyModeUserFields", true), false);
            JsonObject u = Path(root, "data", "user", "result");
            if (u == null) throw new XException("Esta conta não existe ou não está disponível.");
            JsonObject core = Obj(u, "core"), legacy = Obj(u, "legacy"), rel = Obj(u, "relationship_perspectives");
            Profile p = new Profile { Id = Str(u, "rest_id") };
            p.Name = Str(core, "name"); if (p.Name.Length == 0) p.Name = Str(legacy, "name");
            p.Handle = Str(core, "screen_name"); if (p.Handle.Length == 0) p.Handle = Str(legacy, "screen_name");
            if (p.Handle.Length == 0) p.Handle = handle;
            p.Bio = System.Net.WebUtility.HtmlDecode(Str(legacy, "description"));
            JsonArray bioUrls = Arr(Path(legacy, "entities", "description"), "urls");
            if (bioUrls != null) foreach (IJsonValue v in bioUrls) { JsonObject o = v.GetObject(); string s = Str(o, "url"); if (s.Length > 0) p.Bio = p.Bio.Replace(s, Str(o, "expanded_url")); }
            p.AvatarUrl = Str(Obj(u, "avatar"), "image_url"); if (p.AvatarUrl.Length == 0) p.AvatarUrl = Str(legacy, "profile_image_url_https");
            p.AvatarUrl = p.AvatarUrl.Replace("_normal.", "_200x200.");
            p.BannerUrl = Str(legacy, "profile_banner_url"); if (p.BannerUrl.Length > 0) p.BannerUrl += "/600x200";
            p.Location = Str(Obj(u, "location"), "location"); if (p.Location.Length == 0) p.Location = Str(legacy, "location");
            JsonArray siteUrls = Arr(Path(legacy, "entities", "url"), "urls");
            if (siteUrls != null && siteUrls.Count > 0) p.Site = Str(siteUrls[0].GetObject(), "expanded_url");
            p.Followers = Num(legacy, "followers_count");
            p.Following = Num(legacy, "friends_count");
            p.Posts = Num(legacy, "statuses_count");
            p.Verified = Bool(u, "is_blue_verified") || Bool(legacy, "verified");
            p.FollowedByMe = Bool(rel, "following") || Bool(legacy, "following");
            p.FollowsMe = Bool(rel, "followed_by") || Bool(legacy, "followed_by");
            Muted[p.Handle] = Bool(rel, "muting") || Bool(legacy, "muting");
            Blocked[p.Handle] = Bool(rel, "blocking") || Bool(legacy, "blocking");
            return p;
        }

        /// <summary>kind: "posts", "replies" or "media".</summary>
        public static async Task<TweetPage<Tweet>> UserTimelineAsync(string userId, string kind, string cursor)
        {
#if DEBUG
            if (Fake) return FakePage("perfil");
#endif
            string op = kind == "replies" ? "UserTweetsAndReplies" : kind == "media" ? "UserMedia" : "UserTweets";
            JsonObject v = Vars("userId", userId, "count", 20, "cursor", cursor, "includePromotedContent", false, "withQuickPromoteEligibilityTweetFields", false,
                "withVoice", true, "withV2Timeline", true, "withCommunity", true, "withClientEventToken", false, "withBirdwatchNotes", false);
            return ParseTimeline(await GraphAsync(op, v, false));
        }

        /// <summary>The owner's own @handle, as they wrote it once; empty when not known. X says whose session it is only to its own site.</summary>
        public static string MyHandle
        {
            get
            {
                return ApplicationData.Current.LocalSettings.Values["myHandle"] as string ?? string.Empty;
            }
        }

        /// <summary>False when it is no name X could have.</summary>
        public static bool SetMyHandle(string text)
        {
            string h = (text ?? string.Empty).Trim().TrimStart('@');
            if (!Regex.IsMatch(h, "^[A-Za-z0-9_]{1,15}$")) return false;
            ApplicationData.Current.LocalSettings.Values["myHandle"] = h;
            return true;
        }

        /// <summary>Follow or stop following: X's own REST form, as its site does.</summary>
        public static async Task FollowAsync(string userId, bool on)
        {
            await FormAsync("https://x.com/i/api/1.1/friendships/" + (on ? "create" : "destroy") + ".json",
                new Dictionary<string, string> { { "user_id", userId }, { "include_profile_interstitial_type", "1" }, { "skip_status", "true" } }, on ? "seguir" : "deixar de seguir");
        }

        // ---- notifications: who did what ----

        /// <summary>The notifications page of X: likes, follows, reposts, replies and mentions, newest first.</summary>
        public static async Task<List<Notif>> NotificationsAsync()
        {
#if DEBUG
            if (Fake) return FakeNotifs();
#endif
            if (IdOf("NotificationsTimeline") == null) { try { await DiscoverAsync(); } catch (Exception) { } }
            if (IdOf("NotificationsTimeline") != null)
            {
                try
                {
                    JsonObject r = await GraphAsync("NotificationsTimeline", Vars("timeline_type", "All", "count", 40), false);
                    List<Notif> list = ParseNotifications(r);
                    if (list.Count > 0) return list;
                }
                catch (XException ex) when (ex.OnlySite) { }   // the older address still answers
            }
            return await NotificationsRestAsync();
        }

        private static List<Notif> ParseNotifications(JsonObject root)
        {
            List<Notif> list = new List<Notif>();
            JsonArray instructions = FindInstructions(Obj(root, "data"));
            if (instructions == null) return list;
            foreach (IJsonValue iv in instructions)
            {
                JsonArray entries = iv.ValueType == JsonValueType.Object ? Arr(iv.GetObject(), "entries") : null;
                if (entries == null) continue;
                foreach (IJsonValue ev in entries)
                {
                    JsonObject entry = ev.GetObject();
                    JsonObject item = Path(entry, "content", "itemContent");
                    if (item == null) continue;
                    string type = Str(item, "__typename");
                    if (type == "TimelineNotification")
                    {
                        Notif n = new Notif { Text = Str(Obj(item, "rich_message"), "text"), Icon = Str(Obj(item, "notification_icon") ?? new JsonObject(), "id") };
                        if (n.Icon.Length == 0) n.Icon = Str(item, "notification_icon");
                        n.Url = Str(Obj(item, "notification_url"), "url");
                        long ms;
                        if (long.TryParse(Str(item, "timestamp_ms"), out ms)) n.Time = DateTimeOffset.FromUnixTimeMilliseconds(ms);
                        JsonObject agg = Path(item, "template", "aggregateUserActionsV1");
                        JsonArray from = Arr(agg, "fromUsers");
                        if (from != null)
                            foreach (IJsonValue u in from)
                            {
                                JsonObject ur = Path(u.GetObject(), "user_results", "result");
                                string nm, h; bool v;
                                string av = UserOf(new JsonObject { ["core"] = new JsonObject { ["user_results"] = new JsonObject { ["result"] = ur ?? new JsonObject() } } }, out nm, out h, out v);
                                if (av.Length > 0 && n.Avatars.Count < 4) n.Avatars.Add(av);
                            }
                        JsonArray targets = Arr(agg, "targetObjects");
                        if (targets != null && targets.Count > 0)
                        {
                            Tweet t = ToTweet(Path(targets[0].GetObject(), "tweet_results", "result"));
                            if (t != null) { n.TweetId = t.Id; n.Quote = t.Text; }
                        }
                        if (n.Text.Length > 0) list.Add(n);
                    }
                    else
                    {
                        // a reply or a mention: the post itself
                        Tweet t = ToTweet(Path(item, "tweet_results", "result"));
                        if (t != null) list.Add(new Notif { Text = t.Name + " respondeu ou mencionou-te", Quote = t.Text, TweetId = t.Id, Icon = "reply", Time = t.Time, Avatars = { t.AvatarUrl } });
                    }
                }
            }
            return list;
        }

        // the older address of the same page, for when the operation is not found in the site's scripts
        private static async Task<List<Notif>> NotificationsRestAsync()
        {
            const string path = "/i/api/2/notifications/all.json";
            string query = "?include_profile_interstitial_type=1&include_blocking=1&include_blocked_by=1&skip_status=1&cards_platform=Web-12&include_cards=1&include_ext_alt_text=true&tweet_mode=extended&count=40";
            using (HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Get, new Uri("https://x.com" + path + query)))
            {
                AddHeaders(r);
                HttpResponseMessage res;
                using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    res = await Http.SendRequestAsync(r).AsTask(limit.Token);
                string text = await Utf8Async(res);
                Log("notificações (antigas): " + (int)res.StatusCode);
                if ((int)res.StatusCode == 401) throw new XException("A sessão do X terminou. Entra outra vez.", true);
                JsonObject root;
                if (!res.IsSuccessStatusCode || !JsonObject.TryParse(text, out root)) throw new XException("O X não deu as notificações (" + (int)res.StatusCode + ").");
                JsonObject g = Obj(root, "globalObjects");
                JsonObject users = Obj(g, "users"), notes = Obj(g, "notifications"), tweets = Obj(g, "tweets");
                List<Notif> list = new List<Notif>();
                if (notes == null) return list;
                foreach (KeyValuePair<string, IJsonValue> kv in notes)
                {
                    JsonObject o = kv.Value.GetObject();
                    Notif n = new Notif { Text = Str(Obj(o, "message"), "text"), Icon = Str(Obj(o, "icon"), "id") };
                    long ms;
                    if (long.TryParse(Str(o, "timestampMs"), out ms)) n.Time = DateTimeOffset.FromUnixTimeMilliseconds(ms);
                    JsonObject agg = Path(o, "template", "aggregateUserActionsV1");
                    JsonArray from = Arr(agg, "fromUsers");
                    if (from != null && users != null)
                        foreach (IJsonValue u in from)
                        {
                            JsonObject user = Obj(users, Str(Obj(u.GetObject(), "user"), "id"));
                            string av = Str(user, "profile_image_url_https").Replace("_normal.", "_bigger.");
                            if (av.Length > 0 && n.Avatars.Count < 4) n.Avatars.Add(av);
                        }
                    JsonArray targets = Arr(agg, "targetObjects");
                    if (targets != null && targets.Count > 0)
                    {
                        n.TweetId = Str(Obj(targets[0].GetObject(), "tweet"), "id");
                        JsonObject tw = n.TweetId.Length > 0 ? Obj(tweets, n.TweetId) : null;
                        if (tw != null) n.Quote = System.Net.WebUtility.HtmlDecode(Str(tw, "full_text"));
                    }
                    if (n.Text.Length > 0) list.Add(n);
                }
                return list.OrderByDescending(n => n.Time).ToList();
            }
        }

        /// <summary>What is unread on X: notifications and messages (the counts X's own bell and envelope show).</summary>
        public static async Task<int[]> BadgeAsync()
        {
#if DEBUG
            if (Fake) return new[] { 3, 0 };
#endif
            JsonObject r = await GraphAsync("ViewerBadgeCounts", new JsonObject(), false);
            JsonObject counts = FindObject(Obj(r, "data"), "badge_counts");
            int ntab = 0, dm = 0;
            if (counts != null)
                foreach (KeyValuePair<string, IJsonValue> kv in counts)
                {
                    if (kv.Value.ValueType != JsonValueType.Number) continue;
                    int n = (int)kv.Value.GetNumber();
                    string k = kv.Key.ToLowerInvariant();
                    if (k.Contains("dm") || k.Contains("message")) dm = Math.Max(dm, n);
                    else if (k.Contains("ntab") || k.Contains("notification")) ntab = Math.Max(ntab, n);
                }
            else Log("contadores: resposta sem badge_counts");
            return new[] { ntab, dm };
        }

        private static JsonObject FindObject(JsonObject o, string key, int depth = 0)
        {
            if (o == null || depth > 8) return null;
            JsonObject here = Obj(o, key);
            if (here != null) return here;
            foreach (KeyValuePair<string, IJsonValue> kv in o)
                if (kv.Value.ValueType == JsonValueType.Object)
                {
                    JsonObject found = FindObject(kv.Value.GetObject(), key, depth + 1);
                    if (found != null) return found;
                }
            return null;
        }

        // ---- the last timeline, kept on the phone so the app opens with it on screen ----

        public static async Task KeepAsync(string name, IList<Tweet> list)
        {
            int session = _session;
            try
            {
                JsonArray a = new JsonArray();
                foreach (Tweet t in list.Take(40))
                {
                    JsonObject o = Vars("id", t.Id, "x", t.Text, "n", t.Name, "h", t.Handle, "a", t.AvatarUrl, "p", t.PhotoUrl, "v", t.VideoUrl, "rb", t.RepostedBy, "qt", t.QuoteText, "qh", t.QuoteHandle, "qi", t.QuoteId, "qp", t.QuotePhotoUrl, "m", PackMedia(t.Media), "rt", t.ReplyTo, "ai", t.AuthorId, "po", PackPoll(t.Poll),
                        "li", t.Liked, "re", t.Reposted, "bm", t.Bookmarked, "ve", t.Verified);
                    o["pr"] = JsonValue.CreateNumberValue(t.PhotoRatio);
                    o["vw"] = JsonValue.CreateNumberValue(t.Views); o["c"] = JsonValue.CreateNumberValue(t.Replies); o["r"] = JsonValue.CreateNumberValue(t.Reposts); o["l"] = JsonValue.CreateNumberValue(t.Likes);
                    o["t"] = JsonValue.CreateNumberValue(t.Time.ToUnixTimeSeconds());
                    a.Add(o);
                }
                // written aside and then put in place: a cut in the middle never leaves half a file
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                StorageFile tmp = await folder.CreateFileAsync(name + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, a.Stringify());
                if (session != _session) { await tmp.DeleteAsync(); return; }   // another account's by now
                await tmp.RenameAsync(name + ".json", NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
        }

        private static JsonObject PackPoll(Poll p)
        {
            if (p == null) return null;
            JsonArray labels = new JsonArray(), votes = new JsonArray();
            foreach (Poll.Choice c in p.Choices) { labels.Add(JsonValue.CreateStringValue(c.Label)); votes.Add(JsonValue.CreateNumberValue(c.Votes)); }
            JsonObject o = Vars("u", p.CardUri, "n", p.CardName, "l", labels, "v", votes, "m", p.Mine, "f", p.Final);
            if (p.Ends.Year > 2000) o["e"] = JsonValue.CreateNumberValue(p.Ends.ToUnixTimeSeconds());
            return o;
        }

        private static Poll UnpackPoll(JsonObject o)
        {
            JsonArray labels = Arr(o, "l"), votes = Arr(o, "v");
            if (labels == null || votes == null || labels.Count != votes.Count) return null;
            Poll p = new Poll { CardUri = Str(o, "u"), CardName = Str(o, "n"), Mine = (int)Num(o, "m"), Final = Bool(o, "f") };
            if (Num(o, "e") > 0) p.Ends = DateTimeOffset.FromUnixTimeSeconds(Num(o, "e"));
            for (int i = 0; i < labels.Count; i++) p.Choices.Add(new Poll.Choice { Label = labels[i].GetString(), Votes = (long)votes[i].GetNumber() });
            return p;
        }

        // url TAB ratio TAB video, one per line (addresses never hold tabs or new lines)
        private static string PackMedia(List<MediaItem> list)
        {
            if (list == null || list.Count == 0) return null;
            return string.Join("\n", list.Select(m => m.Url + "\t" + m.Ratio.ToString(CultureInfo.InvariantCulture) + "\t" + (m.Video ?? string.Empty)));
        }

        private static List<MediaItem> UnpackMedia(string s)
        {
            List<MediaItem> list = new List<MediaItem>();
            if (string.IsNullOrEmpty(s)) return list;
            foreach (string line in s.Split('\n'))
            {
                string[] p = line.Split('\t');
                if (p.Length < 3 || p[0].Length == 0) continue;
                double r; double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out r);
                list.Add(new MediaItem { Url = p[0], Ratio = r, Video = p[2].Length == 0 ? null : p[2] });
            }
            return list;
        }

        public static async Task<List<Tweet>> KeptAsync(string name)
        {
            List<Tweet> list = new List<Tweet>();
            try
            {
                StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(name + ".json") as StorageFile;
                JsonArray a;
                if (f == null || !JsonArray.TryParse(await FileIO.ReadTextAsync(f), out a)) return list;
                foreach (IJsonValue v in a)
                {
                    JsonObject o = v.GetObject();
                    Func<string, string> s = k => { string x = Str(o, k); return x.Length == 0 ? null : x; };
                    Tweet kept;
                    list.Add(kept = new Tweet
                    {
                        Id = Str(o, "id"), Text = Str(o, "x"), Name = Str(o, "n"), Handle = Str(o, "h"), AvatarUrl = s("a"), PhotoUrl = s("p"), VideoUrl = s("v"), RepostedBy = s("rb"),
                        QuoteText = s("qt"), QuoteHandle = s("qh"), ReplyTo = s("rt"), Liked = Bool(o, "li"), Reposted = Bool(o, "re"), Verified = Bool(o, "ve"),
                        PhotoRatio = o.GetNamedNumber("pr", 0), Views = Num(o, "vw"), Replies = Num(o, "c"), Reposts = Num(o, "r"), Likes = Num(o, "l"), Time = DateTimeOffset.FromUnixTimeSeconds(Num(o, "t")),
                        QuoteId = s("qi"), QuotePhotoUrl = s("qp"), Bookmarked = Bool(o, "bm"), AuthorId = s("ai"), Poll = UnpackPoll(Obj(o, "po"))
                    });
                    kept.Media = UnpackMedia(Str(o, "m"));
                    if (kept.Media.Count == 0 && kept.PhotoUrl != null) kept.Media.Add(new MediaItem { Url = kept.PhotoUrl, Ratio = kept.PhotoRatio, Video = kept.VideoUrl });
                }
            }
            catch (Exception) { }
            return list;
        }

        public static async Task<double> KeptAgeSecondsAsync(string name)
        {
            try
            {
                StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(name + ".json") as StorageFile;
                if (f == null) return double.MaxValue;
                Windows.Storage.FileProperties.BasicProperties p = await f.GetBasicPropertiesAsync();
                return (DateTimeOffset.Now - p.DateModified).TotalSeconds;
            }
            catch (Exception) { return double.MaxValue; }
        }

        // ---- words ----

        /// <summary>The owner's own account id, from X's "twid" cookie (u=123...); null when unknown.</summary>
        public static string MyId
        {
            get { string t = Cookie("twid"); if (string.IsNullOrEmpty(t)) return null; t = Uri.UnescapeDataString(t); return t.StartsWith("u=") ? t.Substring(2) : null; }
        }

        public static string Count(long n)
        {
            if (n <= 0) return string.Empty;
            if (n < 1000) return n.ToString(Pt);
            if (n < 1000000) return (n / 1000.0).ToString(n < 10000 ? "0.#" : "0", Pt) + Rocka.Lang.L(" mil");
            return (n / 1000000.0).ToString("0.#", Pt) + " M";
        }

        public static string Ago(DateTimeOffset when)
        {
            if (when.Year < 2000) return string.Empty;
            TimeSpan d = DateTimeOffset.UtcNow - when;
            if (d.TotalMinutes < 1) return Rocka.Lang.L("agora");
            if (d.TotalHours < 1) return (int)d.TotalMinutes + " min";
            if (d.TotalDays < 1) return (int)d.TotalHours + " h";
            if (d.TotalDays < 7) return (int)d.TotalDays + " d";
            return when.ToLocalTime().ToString(when.Year == DateTime.Now.Year ? "d MMM" : "d MMM yyyy", Pt);
        }
    }
}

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
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Reddit
{
    public sealed class RedditException : Exception
    {
        public bool NeedsLogin;
        public bool Refused;     // a 403: Reddit does not give this reading, whatever the session
        public RedditException(string message, bool needsLogin = false) : base(message) { NeedsLogin = needsLogin; }
    }

    /// <summary>A post. The vote changes in place, so the row redraws itself.</summary>
    public sealed class RPost : INotifyPropertyChanged
    {
        public string Id { get; set; }          // base36, for /comments/{id}
        public string Name { get; set; }        // t3_..., for votes and replies
        public string Title { get; set; }
        public string Sub { get; set; }
        public string Author { get; set; }
        public long Score { get; set; }
        public long Comments { get; set; }
        public int Likes { get; set; }          // 1 up, -1 down, 0 none
        public bool Saved { get; set; }
        public DateTimeOffset Created { get; set; }
        public string SelfText { get; set; }
        public string Url { get; set; }
        public string Permalink { get; set; }
        public string Domain { get; set; }
        public string ImageUrl { get; set; }
        public double ImageRatio { get; set; }
        public string VideoHls { get; set; }
        public string VideoMp4 { get; set; }
        public List<string> Gallery { get; set; } = new List<string>();
        public bool Nsfw { get; set; }
        public bool Stickied { get; set; }
        public bool IsSelf { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(params string[] names) { PropertyChangedEventHandler h = PropertyChanged; if (h != null) foreach (string n in names) h(this, new PropertyChangedEventArgs(n)); }

        public string Meta { get { return "r/" + Sub + " · " + RApi.Ago(Created); } }
        public string Byline { get { return "u/" + Author + (string.IsNullOrEmpty(Domain) || IsSelf ? string.Empty : " · " + Domain); } }
        public string SubInitial { get { return string.IsNullOrEmpty(Sub) ? "r" : Sub.Substring(0, 1).ToUpperInvariant(); } }
        public Brush SubBrush { get { return RApi.ColourOf(Sub); } }
        public string ScoreText { get { return RApi.Count(Score); } }
        public string CommentsText { get { return RApi.Count(Comments); } }
        public Brush UpBrush { get { return Likes > 0 ? RApi.Orange : RApi.Muted; } }
        public Brush DownBrush { get { return Likes < 0 ? RApi.Blue : RApi.Muted; } }
        public Brush ScoreBrush { get { return Likes > 0 ? RApi.Orange : Likes < 0 ? RApi.Blue : RApi.Text; } }

        public ImageSource Image { get { Uri u; return string.IsNullOrEmpty(ImageUrl) || !Uri.TryCreate(ImageUrl, UriKind.Absolute, out u) ? null : new BitmapImage(u) { DecodePixelWidth = 480, DecodePixelType = DecodePixelType.Logical }; } }
        public double ImageHeight { get { double w = Window.Current.Bounds.Width - 24; return ImageRatio > 0 ? Math.Min(w * 1.3, Math.Round(w * ImageRatio)) : Math.Round(w * 9 / 16); } }
        public Visibility ImageVisibility { get { return string.IsNullOrEmpty(ImageUrl) || Nsfw ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility VideoVisibility { get { return string.IsNullOrEmpty(VideoHls) && string.IsNullOrEmpty(VideoMp4) ? Visibility.Collapsed : Visibility.Visible; } }
        public string GalleryText { get { return Gallery.Count > 1 ? "1 / " + Gallery.Count : string.Empty; } }
        public Visibility GalleryVisibility { get { return Gallery.Count > 1 ? Visibility.Visible : Visibility.Collapsed; } }
        public string SelfPreview { get { if (string.IsNullOrEmpty(SelfText)) return string.Empty; string t = SelfText.Replace("\n\n", " ").Replace('\n', ' '); return t.Length > 220 ? t.Substring(0, 220).TrimEnd() + "…" : t; } }
        public Visibility SelfVisibility { get { return string.IsNullOrEmpty(SelfText) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility NsfwVisibility { get { return Nsfw ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility LinkVisibility { get { return !IsSelf && string.IsNullOrEmpty(ImageUrl) && VideoVisibility == Visibility.Collapsed && !string.IsNullOrEmpty(Domain) ? Visibility.Visible : Visibility.Collapsed; } }

        /// <summary>Shown at once; the caller takes it back if Reddit refuses.</summary>
        public void SetVote(int dir)
        {
            Score += dir - Likes;
            Likes = dir;
            Changed("Likes", "UpBrush", "DownBrush", "ScoreBrush", "ScoreText");
        }
    }

    public sealed class RComment : INotifyPropertyChanged
    {
        public string Name { get; set; }
        public string Author { get; set; }
        public string Body { get; set; }
        public long Score { get; set; }
        public int Likes { get; set; }
        public int Depth { get; set; }
        public DateTimeOffset Created { get; set; }
        public bool IsOp { get; set; }
        public bool IsMore { get; set; }
        public int MoreCount { get; set; }
        public List<string> MoreIds { get; set; } = new List<string>();

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(params string[] names) { PropertyChangedEventHandler h = PropertyChanged; if (h != null) foreach (string n in names) h(this, new PropertyChangedEventArgs(n)); }

        public Thickness Indent { get { return new Thickness(12 + Math.Min(Depth, 6) * 14, 0, 12, 0); } }
        public Brush LineBrush { get { return RApi.DepthBrush(Depth); } }
        public string Meta { get { return Author + (IsOp ? " · OP" : string.Empty) + " · " + RApi.Ago(Created); } }
        public string ScoreText { get { return RApi.Count(Score); } }
        public Brush UpBrush { get { return Likes > 0 ? RApi.Orange : RApi.Muted; } }
        public Brush DownBrush { get { return Likes < 0 ? RApi.Blue : RApi.Muted; } }
        public string MoreText { get { return MoreCount > 0 ? Rocka.Lang.L("mais ") + MoreCount + (MoreCount == 1 ? Rocka.Lang.L(" resposta") : Rocka.Lang.L(" respostas")) : Rocka.Lang.L("continuar a conversa"); } }
        public Visibility CommentVisibility { get { return IsMore ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility MoreVisibility { get { return IsMore ? Visibility.Visible : Visibility.Collapsed; } }

        public void SetVote(int dir) { Score += dir - Likes; Likes = dir; Changed("Likes", "UpBrush", "DownBrush", "ScoreText"); }
    }

    public sealed class RSub
    {
        public string Name { get; set; }
        public string Title { get; set; }
        public long Subscribers { get; set; }
        public string IconUrl { get; set; }
        public bool Subscribed { get; set; }
        public string Initial { get { return string.IsNullOrEmpty(Name) ? "r" : Name.Substring(0, 1).ToUpperInvariant(); } }
        public Brush Colour { get { return RApi.ColourOf(Name); } }
        public ImageSource Icon { get { Uri u; return string.IsNullOrEmpty(IconUrl) || !Uri.TryCreate(IconUrl, UriKind.Absolute, out u) ? null : new BitmapImage(u) { DecodePixelWidth = 80 }; } }
        public string Line { get { return "r/" + Name + (Subscribers > 0 ? " · " + RApi.Count(Subscribers) + Rocka.Lang.L(" membros") : string.Empty); } }
    }

    public sealed class RMsg
    {
        public string Name { get; set; }
        public string Author { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }
        public DateTimeOffset Created { get; set; }
        public bool New { get; set; }
        public string Context { get; set; }
        public string Meta { get { return "u/" + Author + " · " + RApi.Ago(Created); } }
        public Windows.UI.Text.FontWeight Weight { get { return New ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal; } }
        public Visibility NewVisibility { get { return New ? Visibility.Visible : Visibility.Collapsed; } }
    }

    public sealed class RPage<T>
    {
        public List<T> Items = new List<T>();
        public string After;
        public string Note;      // said with the list: what came is not quite what was asked for
    }

    // Reddit with the owner's own session (the reddit_session cookie of a browser where he signed in), through the classic web API that
    // old.reddit uses: listings, comments, votes, replies, inbox, subscriptions. The cookie lives only in the phone's vault.
    internal static class RApi
    {
        private const string Vault = "RockaReddit";
        private const string Root = "https://old.reddit.com";
        private const string Agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";
        private static readonly CultureInfo InPt = new CultureInfo("pt-PT");
        /// <summary>Dates and decimals as the app speaks: English on a phone that is not in Portuguese (list rows are bound, so Lang never reaches them).</summary>
        private static CultureInfo Pt { get { return Rocka.Lang.English ? CultureInfo.InvariantCulture : InPt; } }

        public static readonly SolidColorBrush Orange = new SolidColorBrush(Color.FromArgb(255, 0xFF, 0x45, 0x00));
        public static readonly SolidColorBrush Blue = new SolidColorBrush(Color.FromArgb(255, 0x5A, 0x75, 0xF0));
        public static Brush Muted { get { return (Brush)Windows.UI.Xaml.Application.Current.Resources["RkMuted"]; } }
        public static Brush Text { get { return (Brush)Windows.UI.Xaml.Application.Current.Resources["RkInk"]; } }

        private static readonly HttpBaseProtocolFilter Filter = MakeFilter();
        private static readonly HttpClient Http = new HttpClient(Filter);

        private static HttpBaseProtocolFilter MakeFilter()
        {
            HttpBaseProtocolFilter f = new HttpBaseProtocolFilter();
            f.CacheControl.ReadBehavior = HttpCacheReadBehavior.MostRecent;
            f.CacheControl.WriteBehavior = HttpCacheWriteBehavior.NoCache;
            f.AllowUI = false;
            return f;
        }

        // ---- the session ----

        private static string Stored()
        {
            try { PasswordCredential c = new PasswordVault().Retrieve(Vault, "reddit_session"); c.RetrievePassword(); return c.Password; }
            catch (Exception) { return null; }
        }

#if DEBUG
        public static bool SignedIn { get { return true; } }   // invented rows, no account (Fakes)
#else
        public static bool SignedIn { get { return Stored() != null; } }
#endif

        /// <summary>There is a session in the vault, checked with Reddit or not.</summary>
        public static bool HasSession { get { return Stored() != null; } }

        /// <summary>Asks Reddit about the kept session: null when it is good, or what went wrong. Only Reddit's own refusal forgets it; with no
        /// network, a pause asked by Reddit or a server fault nobody said it was wrong, so it stays and can be tried again.</summary>
        public static async Task<Exception> ConfirmAsync(string how)
        {
            int saves = _saves;
            try
            {
                Me me = await MeAsync(true);
                Log("sessão de u/" + me.Name + how);
                return null;
            }
            catch (Exception ex)
            {
                RedditException r = ex as RedditException;
                if (r == null || !r.NeedsLogin) Log("sessão por confirmar, guardada");
                else if (saves == _saves && HasSession)   // not when another one was saved while Reddit was being asked about this
                    try { SignOut(); } catch (Exception bad) { Log("sessão recusada, por apagar " + bad.HResult.ToString("X")); }
                return ex;
            }
        }

        private static int _saves;
        /// <summary>How many sessions were saved since the app opened: a page that was filled under another one starts over.</summary>
        public static int Saves { get { return _saves; } }

        /// <summary>Before Reddit's own sign-in page opens: the kept session leaves the cookies (not the vault), or the page would take it for a new sign-in.</summary>
        public static void HideCookie()
        {
            try
            {
                foreach (string host in new[] { "https://www.reddit.com", Root })
                    foreach (HttpCookie c in Filter.CookieManager.GetCookies(new Uri(host)).Where(x => x.Name == "reddit_session").ToList()) Filter.CookieManager.DeleteCookie(c);
            }
            catch (Exception) { }
        }

        public static void SaveSession(string cookie)
        {
            _saves++;
            PasswordVault v = new PasswordVault();
            try { v.Remove(v.Retrieve(Vault, "reddit_session")); } catch (Exception) { }
            v.Add(new PasswordCredential(Vault, "reddit_session", cookie.Trim()));
            _me = null;
            Restore();
        }

        public static void Restore()
        {
            string s = Stored();
            if (s == null) return;
            foreach (string host in new[] { ".reddit.com" })
                Filter.CookieManager.SetCookie(new HttpCookie("reddit_session", host, "/") { Value = s, Secure = true, HttpOnly = true, Expires = DateTimeOffset.Now.AddYears(1) }, false);
        }

        // Reddit renews the session cookie from time to time (Set-Cookie): the new one replaces the kept one, or the next start would sign out
        private static void KeepRenewedSession()
        {
            try
            {
                string now = null;
                foreach (HttpCookie c in Filter.CookieManager.GetCookies(new Uri(Root))) if (c.Name == "reddit_session" && !string.IsNullOrEmpty(c.Value)) now = c.Value;
                string kept = Stored();
                if (now != null && kept != null && now != kept)
                {
                    PasswordVault v = new PasswordVault();
                    try { v.Remove(v.Retrieve(Vault, "reddit_session")); } catch (Exception) { }
                    v.Add(new PasswordCredential(Vault, "reddit_session", now));
                    Log("sessão renovada pelo Reddit");
                }
            }
            catch (Exception) { }
        }

        public static void SignOut()
        {
            PasswordVault v = new PasswordVault();
            try { v.Remove(v.Retrieve(Vault, "reddit_session")); } catch (Exception) { }
            foreach (HttpCookie c in Filter.CookieManager.GetCookies(new Uri(Root)).ToList()) Filter.CookieManager.DeleteCookie(c);
            _me = null;
            System.Threading.Tasks.Task step = Rocka.Passos.MarkAsync("reddit", "reddit.entrar", false);
        }

        // ---- a short log, never with the cookie ----

        private static readonly List<string> LogLines = new List<string>();
        public static string LogText { get { lock (LogLines) return string.Join("\n", LogLines); } }
        public static void Log(string line)
        {
            lock (LogLines) { LogLines.Add(DateTime.Now.ToString("HH:mm:ss") + " " + line); if (LogLines.Count > 60) LogLines.RemoveAt(0); }
        }

        // ---- who is signed in: name, the modhash every change needs, unread messages ----

        public sealed class Me { public string Name, Modhash; public int Inbox; public long Karma; }
        private static Me _me;
        private static DateTime _meAt;

        public static async Task<Me> MeAsync(bool fresh = false)
        {
#if DEBUG
            // entrada.txt in LocalState plays a sign-in that fails: "rede" (no network) or "recusa" (Reddit says no)
            string play = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "entrada.txt");
            string fail = System.IO.File.Exists(play) ? System.IO.File.ReadAllText(play).Trim() : string.Empty;
            if (fail == "rede") throw new RedditException("Sem ligação ao Reddit.");
            if (fail == "recusa") throw new RedditException("O Reddit não reconheceu a sessão. Entra outra vez.", true);
            return await System.Threading.Tasks.Task.FromResult(new Me { Name = "early_bird", Inbox = 1, Karma = 12400 });
#else
            if (_me != null && !fresh && (DateTime.UtcNow - _meAt).TotalMinutes < 20) return _me;
            JsonObject o = await GetAsync("/api/me.json");
            JsonObject d = Obj(o, "data");
            if (d == null || Str(d, "name").Length == 0)
            {
                if (SignedIn) Rocka.Passos.Session("reddit", "reddit.entrar", false);
                throw new RedditException("O Reddit não reconheceu a sessão. Entra outra vez.", true);
            }
            if (SignedIn) Rocka.Passos.Session("reddit", "reddit.entrar", true);
            _me = new Me { Name = Str(d, "name"), Modhash = Str(d, "modhash"), Inbox = (int)Num(d, "inbox_count"), Karma = Num(d, "link_karma") + Num(d, "comment_karma") };
            _meAt = DateTime.UtcNow;
            return _me;
#endif
        }

        // ---- requests ----

        private static string Utf8(Windows.Storage.Streams.IBuffer b)
        {
            byte[] bytes = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(b);
            return Encoding.UTF8.GetString(bytes, 0, bytes.Length);
        }

        private static async Task<string> SendAsync(HttpRequestMessage r, string what)
        {
            if (!SignedIn) throw new RedditException("Entra na tua conta do Reddit.", true);
            Restore();
            r.Headers.TryAppendWithoutValidation("User-Agent", Agent);
            HttpResponseMessage res;
            try
            {
                using (System.Threading.CancellationTokenSource limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    res = await Http.SendRequestAsync(r).AsTask(limit.Token);
            }
            catch (Exception ex) { Log(what + ": sem ligação " + ex.HResult.ToString("X")); throw new RedditException("Sem ligação ao Reddit."); }
            string text = Utf8(await res.Content.ReadAsBufferAsync());
            int code = (int)res.StatusCode;
            Log(what + ": " + code);
            KeepRenewedSession();
            if (code == 401)   // a 403 is Reddit refusing the reading, not the end of the session
            {
                if (SignedIn) Rocka.Passos.Session("reddit", "reddit.entrar", false);
                throw new RedditException("A sessão do Reddit terminou. Entra outra vez.", true);
            }
            if (code == 429) throw new RedditException("O Reddit pediu uma pausa. Tenta daqui a um minuto.");
            if (code >= 300 && code < 400)
            {
                // a reading sent on to Reddit's full address (a post asked for by its id goes to /r/sub/comments/id/title/): followed once,
                // on Reddit only; anything else (a sign-in page) is the session that ended
                Uri to = res.Headers.Location;
                if (to != null && !to.IsAbsoluteUri) to = new Uri(new Uri(Root), to);
                if (r.Method == HttpMethod.Get && to != null && to.Host.EndsWith("reddit.com", StringComparison.OrdinalIgnoreCase) && !to.AbsolutePath.Contains("login") && !what.StartsWith("->", StringComparison.Ordinal))
                {
                    string target = to.AbsoluteUri;
                    if (!to.Host.Equals(new Uri(Root).Host, StringComparison.OrdinalIgnoreCase)) target = Root + to.PathAndQuery;   // kept on old.reddit, where the session is
                    if (!target.Contains("raw_json=1")) target += (target.Contains("?") ? "&" : "?") + "raw_json=1";
                    using (HttpRequestMessage again = new HttpRequestMessage(HttpMethod.Get, new Uri(target)))
                        return await SendAsync(again, "-> " + to.AbsolutePath);
                }
                throw new RedditException("O Reddit mandou para outra página (" + code + "): a sessão pode ter terminado.", true);
            }
            if (code == 403 && r.Method == HttpMethod.Get && r.RequestUri.Host.StartsWith("old.", StringComparison.OrdinalIgnoreCase) && !what.StartsWith("www ", StringComparison.Ordinal))
            {
                // old.reddit refuses some readings (only "hot" is let through for some accounts): the same reading on www, once,
                // with the same session (the cookies are for all of .reddit.com)
                Log(what + ": 403 em old (" + Why403(text) + "), a tentar em www");
                using (HttpRequestMessage again = new HttpRequestMessage(HttpMethod.Get, new Uri("https://www.reddit.com" + r.RequestUri.PathAndQuery)))
                    return await SendAsync(again, "www " + what);
            }
            if (code == 403)
            {
                Log(what + ": 403 (" + Why403(text) + ")");
                if (r.Method == HttpMethod.Get) throw new RedditException(Rocka.Lang.L("O Reddit não deixa a app ler isto (403).") + " " + Rocka.Lang.L("Motivo:") + " " + Why403(text), false) { Refused = true };
            }
            if (!res.IsSuccessStatusCode) throw new RedditException("O Reddit recusou (" + code + ").");
            return text;
        }

        // a short reason from a refusal, without anything of the session: Reddit's JSON "reason"/"message", or the page's title
        private static string Why403(string text)
        {
            if (string.IsNullOrEmpty(text)) return "vazio";
            Match m = Regex.Match(text, "\"(reason|message)\"\\s*:\\s*\"([^\"]{1,80})\"");
            if (m.Success) return m.Groups[2].Value;
            m = Regex.Match(text, "<title>([^<]{1,80})</title>", RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value.Trim();
            return text.TrimStart().StartsWith("<") ? "página html" : "outro";
        }

        private static async Task<JsonObject> GetAsync(string pathAndQuery)
        {
            string sep = pathAndQuery.Contains("?") ? "&" : "?";
            using (HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Get, new Uri(Root + pathAndQuery + sep + "raw_json=1")))
            {
                string text = await SendAsync(r, pathAndQuery.Split('?')[0]);
                JsonObject o;
                if (JsonObject.TryParse(text, out o)) return o;
                JsonArray a;
                if (JsonArray.TryParse(text, out a)) { JsonObject w = new JsonObject(); w["array"] = a; return w; }
                throw new RedditException("O Reddit respondeu algo inesperado.");
            }
        }

        private static async Task<JsonObject> PostAsync(string path, Dictionary<string, string> form)
        {
            Me me = await MeAsync();
            form["uh"] = me.Modhash;
            using (HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Post, new Uri(Root + path)) { Content = new HttpFormUrlEncodedContent(form) })
            {
                r.Headers.TryAppendWithoutValidation("X-Modhash", me.Modhash);
                string text = await SendAsync(r, path);
                JsonObject o;
                JsonObject.TryParse(text, out o);
                JsonArray errors = Arr(Obj(o, "json"), "errors");
                if (errors != null && errors.Count > 0)
                {
                    JsonArray first = errors[0].ValueType == JsonValueType.Array ? errors[0].GetArray() : null;
                    throw new RedditException(first != null && first.Count > 1 ? first[1].GetString() : "O Reddit recusou.");
                }
                return o ?? new JsonObject();
            }
        }

        // ---- reading what comes back ----

        private static string Str(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.String ? o.GetNamedString(k) : string.Empty; }
        private static JsonObject Obj(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Object ? o.GetNamedObject(k) : null; }
        private static JsonArray Arr(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Array ? o.GetNamedArray(k) : null; }
        private static long Num(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Number ? (long)o.GetNamedNumber(k) : 0; }
        private static bool Bool(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o.GetNamedValue(k).ValueType == JsonValueType.Boolean && o.GetNamedBoolean(k); }
        private static int LikesOf(JsonObject d) { if (d == null || !d.ContainsKey("likes")) return 0; IJsonValue v = d.GetNamedValue("likes"); return v.ValueType == JsonValueType.Boolean ? (v.GetBoolean() ? 1 : -1) : 0; }
        private static DateTimeOffset When(JsonObject d) { double s = d != null && d.ContainsKey("created_utc") && d.GetNamedValue("created_utc").ValueType == JsonValueType.Number ? d.GetNamedNumber("created_utc") : 0; return DateTimeOffset.FromUnixTimeSeconds((long)s); }
        private static string Html(string s) { return System.Net.WebUtility.HtmlDecode(s ?? string.Empty); }

        private static RPost ToPost(JsonObject d)
        {
            if (d == null) return null;
            RPost p = new RPost
            {
                Id = Str(d, "id"), Name = Str(d, "name"), Title = Html(Str(d, "title")), Sub = Str(d, "subreddit"), Author = Str(d, "author"),
                Score = Num(d, "score"), Comments = Num(d, "num_comments"), Likes = LikesOf(d), Saved = Bool(d, "saved"), Created = When(d),
                SelfText = Html(Str(d, "selftext")).Trim(), Url = Html(Str(d, "url")), Permalink = "https://www.reddit.com" + Str(d, "permalink"),
                Domain = Str(d, "domain"), Nsfw = Bool(d, "over_18"), Stickied = Bool(d, "stickied"), IsSelf = Bool(d, "is_self")
            };
            // a crosspost: the picture or video are on the original
            JsonArray cross = Arr(d, "crosspost_parent_list");
            JsonObject media = cross != null && cross.Count > 0 && cross[0].ValueType == JsonValueType.Object ? cross[0].GetObject() : d;
            if (Obj(d, "preview") == null && Obj(d, "secure_media") == null && Obj(d, "media_metadata") == null) d = media;
            // the picture: the preview at about phone width (the source is often several MB)
            JsonArray images = Arr(Obj(d, "preview"), "images");
            if (images != null && images.Count > 0)
            {
                JsonObject img = images[0].GetObject();
                JsonObject best = Obj(img, "source");
                JsonArray res = Arr(img, "resolutions");
                if (res != null) foreach (IJsonValue r in res) { JsonObject ro = r.GetObject(); if (Num(ro, "width") >= 600) { best = ro; break; } best = ro; }
                if (best != null) { p.ImageUrl = Html(Str(best, "url")); long w = Num(best, "width"), h = Num(best, "height"); if (w > 0) p.ImageRatio = (double)h / w; }
            }
            // a gallery: the pictures in order
            JsonObject meta = Obj(d, "media_metadata");
            JsonArray order = Arr(Obj(d, "gallery_data"), "items");
            if (meta != null && order != null)
                foreach (IJsonValue it in order)
                {
                    JsonObject m = Obj(meta, Str(it.GetObject(), "media_id"));
                    JsonArray pv = Arr(m, "p");
                    JsonObject pick = Obj(m, "s");
                    if (pv != null) foreach (IJsonValue x in pv) { JsonObject xo = x.GetObject(); pick = xo; if (Num(xo, "x") >= 600) break; }
                    string u = Html(Str(pick, "u"));
                    if (u.Length > 0) p.Gallery.Add(u);
                    if (p.ImageUrl == null && u.Length > 0) { p.ImageUrl = u; long w = Num(pick, "x"), h = Num(pick, "y"); if (w > 0) p.ImageRatio = (double)h / w; }
                }
            // a Reddit video: the streaming address carries the sound, the plain mp4 does not
            JsonObject video = Obj(Obj(d, "secure_media"), "reddit_video") ?? Obj(Obj(d, "media"), "reddit_video");
            if (video != null) { p.VideoHls = Html(Str(video, "hls_url")); p.VideoMp4 = Html(Str(video, "fallback_url")); }
            if (p.ImageUrl == null && Regex.IsMatch(p.Url ?? string.Empty, @"\.(jpg|jpeg|png|gif|webp)(\?|$)", RegexOptions.IgnoreCase)) p.ImageUrl = p.Url;
            return p.Id.Length > 0 ? p : null;
        }

        private static RPage<RPost> Listing(JsonObject o)
        {
            RPage<RPost> page = new RPage<RPost>();
            JsonObject data = Obj(o, "data");
            JsonArray children = Arr(data, "children");
            if (children != null)
                foreach (IJsonValue c in children)
                {
                    JsonObject co = c.GetObject();
                    if (Str(co, "kind") != "t3") continue;
                    RPost p = ToPost(Obj(co, "data"));
                    if (p != null) page.Items.Add(p);
                }
            string after = Str(data, "after");
            page.After = after.Length > 0 ? after : null;
            return page;
        }

        // ---- what the app asks for ----

        public static readonly string[] Sorts = { "best", "hot", "new", "top" };
        public static readonly string[] SortNames = { "melhores", "em alta", "novos", "top do dia" };

        private static string SortPath(string sort) { return sort == "top" ? "top.json?t=day&" : sort + ".json?"; }

#if DEBUG
        // entrada.txt with "listas" plays a Reddit that gives only "hot"; "nada", one that gives no list at all
        private static async Task<RPage<RPost>> PlayListAsync(string sub, string sort)
        {
            await Task.Delay(1);
            string play = System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "entrada.txt");
            string fail = System.IO.File.Exists(play) ? System.IO.File.ReadAllText(play).Trim() : string.Empty;
            if (fail == "nada" || fail == "listas" && sort != "hot") throw new RedditException(Rocka.Lang.L("O Reddit não deixa a app ler isto (403).") + " " + Rocka.Lang.L("Motivo:") + " Blocked") { Refused = true };
            return Fakes.Posts(sub);
        }
#else
        private static async Task<RPage<RPost>> ListAsync(string where, string sort, string after)
        {
            return Listing(await GetAsync(where + SortPath(sort) + "limit=25" + (after != null ? "&after=" + after.Replace(HotMark, string.Empty) : string.Empty)));
        }
#endif

        private const string HotMark = "hot:";   // before a page's "after": the list went on as "hot", so its next page is asked from "hot" too

        // For some accounts Reddit gives only "hot" and refuses the other orders: then "hot" is shown, and the page says so
        private static async Task<RPage<RPost>> SortedAsync(Func<string, Task<RPage<RPost>>> read, string sort, string after)
        {
            bool hot = after != null && after.StartsWith(HotMark, StringComparison.Ordinal);
            RedditException refused = null;
            if (!hot)
            {
                try { return await read(sort); }
                catch (RedditException ex) { if (!ex.Refused || sort == "hot" || after != null) throw; refused = ex; }
            }
            RPage<RPost> page;
            try { page = await read("hot"); }
            catch (RedditException ex) { if (refused != null && ex.Refused) throw refused; throw; }
            if (page.After != null) page.After = HotMark + page.After;
            if (refused != null) page.Note = "O Reddit recusou esta ordem (403): estás a ver em alta.";
            return page;
        }

        /// <summary>The front page: the communities subscribed to, in Reddit's own order.</summary>
        public static async Task<RPage<RPost>> HomeAsync(string sort, string after)
        {
#if DEBUG
            return await SortedAsync(s => PlayListAsync(null, s), sort, after);
#else
            return await SortedAsync(s => ListAsync("/", s, after), sort, after);
#endif
        }

        public static async Task<RPage<RPost>> SubAsync(string sub, string sort, string after)
        {
#if DEBUG
            return await SortedAsync(s => PlayListAsync(sub, s), sort, after);
#else
            return await SortedAsync(s => ListAsync("/r/" + Uri.EscapeDataString(sub) + "/", s, after), sort, after);
#endif
        }

        public static async Task<RPage<RPost>> SearchAsync(string q, string after)
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Fakes.Posts(null));
#else
            return Listing(await GetAsync("/search.json?q=" + Uri.EscapeDataString(q) + "&sort=relevance&limit=25" + (after != null ? "&after=" + after : string.Empty)));
#endif
        }

        /// <summary>A post with its comments, the tree laid flat (each with its depth); "more" rows can be opened later.</summary>
        public static async Task<Tuple<RPost, List<RComment>>> PostAsync(string id)
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Fakes.Post(id));
#else
            JsonObject o = await GetAsync("/comments/" + id + "/.json?limit=200&depth=8");
            JsonArray a = Arr(o, "array");
            if (a == null || a.Count < 2) throw new RedditException("Publicação não encontrada.");
            RPost post = Listing(a[0].GetObject()).Items.FirstOrDefault();
            List<RComment> list = new List<RComment>();
            Flatten(Arr(Obj(a[1].GetObject(), "data"), "children"), 0, post != null ? post.Author : null, list);
            return Tuple.Create(post, list);
#endif
        }

        private static void Flatten(JsonArray children, int depth, string op, List<RComment> list)
        {
            if (children == null) return;
            foreach (IJsonValue c in children)
            {
                if (c.ValueType != JsonValueType.Object) continue;   // one odd entry does not cost the whole thread
                JsonObject co = c.GetObject();
                JsonObject d = Obj(co, "data");
                string kind = Str(co, "kind");
                if (kind == "more")
                {
                    RComment m = new RComment { IsMore = true, Depth = Math.Max(0, (int)Num(d, "depth")), MoreCount = (int)Num(d, "count"), Name = Str(d, "parent_id") };
                    JsonArray ids = Arr(d, "children");
                    if (ids != null) foreach (IJsonValue i in ids) if (i.ValueType == JsonValueType.String) m.MoreIds.Add(i.GetString());
                    if (m.MoreIds.Count > 0 || m.MoreCount > 0) list.Add(m);
                    continue;
                }
                if (kind != "t1") continue;
                RComment cm = new RComment
                {
                    Name = Str(d, "name"), Author = Str(d, "author"), Body = Html(Str(d, "body")).Trim(), Score = Num(d, "score"), Likes = LikesOf(d),
                    Depth = depth, Created = When(d)
                };
                cm.IsOp = op != null && cm.Author == op;
                list.Add(cm);
                JsonObject replies = Obj(d, "replies");
                if (replies != null) Flatten(Arr(Obj(replies, "data"), "children"), depth + 1, op, list);
            }
        }

        /// <summary>The replies a "more" row stood for.</summary>
        public static async Task<List<RComment>> MoreAsync(string linkName, RComment more, string op)
        {
            List<RComment> list = new List<RComment>();
            if (more.MoreIds.Count == 0) return list;
            JsonObject o = await GetAsync("/api/morechildren.json?api_type=json&link_id=" + linkName + "&children=" + string.Join(",", more.MoreIds.Take(100)));
            JsonArray things = Arr(Obj(Obj(o, "json"), "data"), "things");
            if (things == null) return list;
            // they come flat, with their parents: depth rebuilt from the parent names
            Dictionary<string, int> depth = new Dictionary<string, int> { { more.Name, more.Depth - 1 } };
            foreach (IJsonValue t in things)
            {
                JsonObject d = Obj(t.GetObject(), "data");
                if (Str(t.GetObject(), "kind") != "t1") continue;
                int parent;
                int dep = depth.TryGetValue(Str(d, "parent_id"), out parent) ? parent + 1 : more.Depth;
                RComment c = new RComment { Name = Str(d, "name"), Author = Str(d, "author"), Body = Html(Str(d, "body")).Trim(), Score = Num(d, "score"), Likes = LikesOf(d), Depth = dep, Created = When(d) };
                c.IsOp = op != null && c.Author == op;
                depth[c.Name] = dep;
                list.Add(c);
            }
            return list;
        }

        public static Task VoteAsync(string name, int dir) { return PostAsync("/api/vote", new Dictionary<string, string> { { "id", name }, { "dir", dir.ToString() } }); }

        public static Task SaveAsync(string name, bool save) { return PostAsync(save ? "/api/save" : "/api/unsave", new Dictionary<string, string> { { "id", name } }); }

        /// <summary>A reply to a post (t3_) or a comment (t1_); the new comment comes back.</summary>
        public static async Task<RComment> ReplyAsync(string parent, string text, int parentDepth)
        {
            JsonObject o = await PostAsync("/api/comment", new Dictionary<string, string> { { "thing_id", parent }, { "text", text }, { "api_type", "json" } });
            JsonArray things = Arr(Obj(Obj(o, "json"), "data"), "things");
            JsonObject d = things != null && things.Count > 0 ? Obj(things[0].GetObject(), "data") : null;
            Me me = await MeAsync();
            return new RComment { Name = Str(d, "name"), Author = me.Name, Body = text, Score = 1, Likes = 1, Depth = parentDepth + 1, Created = DateTimeOffset.UtcNow };
        }

        /// <summary>
        /// A new post in a community: a link post when the body is just an address, otherwise a text post. Returns the post's address;
        /// the community's own refusal (rules, flair required, too new an account) comes back as the exception's message.
        /// </summary>
        public static async Task<string> SubmitAsync(string sub, string title, string body)
        {
            body = body ?? string.Empty;
            bool link = Uri.IsWellFormedUriString(body, UriKind.Absolute) && body.StartsWith("http", StringComparison.OrdinalIgnoreCase) && body.IndexOf(' ') < 0;
            Dictionary<string, string> form = new Dictionary<string, string>
            {
                { "sr", sub }, { "title", title }, { "kind", link ? "link" : "self" }, { "api_type", "json" }, { "resubmit", "true" }
            };
            if (link) form["url"] = body; else form["text"] = body;
            JsonObject o = await PostAsync("/api/submit", form);
            JsonObject json = Obj(o, "json");
            JsonArray errors = Arr(json, "errors");
            if (errors != null && errors.Count > 0)
            {
                JsonArray first = errors[0].GetArray();
                throw new InvalidOperationException(first.Count > 1 ? first.GetStringAt(1) : first.GetStringAt(0));
            }
            return Str(Obj(json, "data"), "url");
        }

        public static Task SubscribeAsync(string sub, bool on) { return PostAsync("/api/subscribe", new Dictionary<string, string> { { "action", on ? "sub" : "unsub" }, { "sr_name", sub } }); }

        public static async Task<List<RSub>> MySubsAsync()
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Fakes.Subs());
#else
            List<RSub> list = new List<RSub>();
            string after = null;
            for (int page = 0; page < 4; page++)
            {
                JsonObject o = await GetAsync("/subreddits/mine/subscriber.json?limit=100" + (after != null ? "&after=" + after : string.Empty));
                foreach (RSub s in Subs(o)) { s.Subscribed = true; list.Add(s); }
                after = Str(Obj(o, "data"), "after");
                if (after.Length == 0) break;
            }
            return list.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
#endif
        }

        public static async Task<List<RSub>> FindSubsAsync(string q)
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Fakes.Subs());
#else
            return Subs(await GetAsync("/subreddits/search.json?q=" + Uri.EscapeDataString(q) + "&limit=25"));
#endif
        }

        private static List<RSub> Subs(JsonObject o)
        {
            List<RSub> list = new List<RSub>();
            JsonArray children = Arr(Obj(o, "data"), "children");
            if (children == null) return list;
            foreach (IJsonValue c in children)
            {
                JsonObject d = Obj(c.GetObject(), "data");
                string icon = Html(Str(d, "community_icon"));
                if (icon.Length == 0) icon = Html(Str(d, "icon_img"));
                list.Add(new RSub { Name = Str(d, "display_name"), Title = Html(Str(d, "title")), Subscribers = Num(d, "subscribers"), IconUrl = icon.Split('?')[0].Length > 0 ? icon : null, Subscribed = Bool(d, "user_is_subscriber") });
            }
            return list;
        }

        public static async Task<List<RMsg>> InboxAsync()
        {
#if DEBUG
            return await System.Threading.Tasks.Task.FromResult(Fakes.Inbox());
#else
            JsonObject o = await GetAsync("/message/inbox.json?limit=50");
            List<RMsg> list = new List<RMsg>();
            JsonArray children = Arr(Obj(o, "data"), "children");
            if (children == null) return list;
            foreach (IJsonValue c in children)
            {
                JsonObject d = Obj(c.GetObject(), "data");
                string context = Str(d, "context");
                list.Add(new RMsg
                {
                    Name = Str(d, "name"), Author = Str(d, "author"), Subject = Html(Str(d, "subject")), Body = Html(Str(d, "body")).Trim(), Created = When(d), New = Bool(d, "new"),
                    Context = context.Length > 0 ? context : null
                });
            }
            return list;
#endif
        }

        public static Task ReadAllAsync() { return PostAsync("/api/read_all_messages", new Dictionary<string, string>()); }

        // ---- the last home feed, kept on the phone so the app opens with it ----

        public static async Task KeepAsync(IList<RPost> list)
        {
            try
            {
                JsonArray a = new JsonArray();
                foreach (RPost p in list.Take(30))
                {
                    JsonObject o = new JsonObject();
                    Action<string, string> s = (k, v) => o[k] = JsonValue.CreateStringValue(v ?? string.Empty);
                    s("id", p.Id); s("n", p.Name); s("t", p.Title); s("s", p.Sub); s("a", p.Author); s("x", p.SelfText); s("u", p.Url); s("p", p.Permalink); s("d", p.Domain); s("i", p.ImageUrl); s("vh", p.VideoHls); s("vm", p.VideoMp4);
                    o["sc"] = JsonValue.CreateNumberValue(p.Score); o["c"] = JsonValue.CreateNumberValue(p.Comments); o["l"] = JsonValue.CreateNumberValue(p.Likes);
                    o["r"] = JsonValue.CreateNumberValue(p.ImageRatio); o["w"] = JsonValue.CreateNumberValue(p.Created.ToUnixTimeSeconds());
                    o["nsfw"] = JsonValue.CreateBooleanValue(p.Nsfw); o["self"] = JsonValue.CreateBooleanValue(p.IsSelf);
                    JsonArray g = new JsonArray(); foreach (string x in p.Gallery) g.Add(JsonValue.CreateStringValue(x)); o["g"] = g;
                    a.Add(o);
                }
                StorageFile tmp = await ApplicationData.Current.LocalFolder.CreateFileAsync("home.tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, a.Stringify());
                await tmp.RenameAsync("home.json", NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
        }

        public static async Task<List<RPost>> KeptAsync()
        {
            List<RPost> list = new List<RPost>();
            try
            {
                StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync("home.json") as StorageFile;
                JsonArray a;
                if (f == null || !JsonArray.TryParse(await FileIO.ReadTextAsync(f), out a)) return list;
                foreach (IJsonValue v in a)
                {
                    JsonObject o = v.GetObject();
                    Func<string, string> s = k => { string x = Str(o, k); return x.Length == 0 ? null : x; };
                    RPost p = new RPost
                    {
                        Id = Str(o, "id"), Name = Str(o, "n"), Title = Str(o, "t"), Sub = Str(o, "s"), Author = Str(o, "a"), SelfText = s("x"), Url = s("u"), Permalink = s("p"), Domain = s("d"),
                        ImageUrl = s("i"), VideoHls = s("vh"), VideoMp4 = s("vm"), Score = Num(o, "sc"), Comments = Num(o, "c"), Likes = (int)Num(o, "l"), ImageRatio = o.GetNamedNumber("r", 0),
                        Created = DateTimeOffset.FromUnixTimeSeconds(Num(o, "w")), Nsfw = Bool(o, "nsfw"), IsSelf = Bool(o, "self")
                    };
                    JsonArray g = Arr(o, "g");
                    if (g != null) foreach (IJsonValue x in g) p.Gallery.Add(x.GetString());
                    list.Add(p);
                }
            }
            catch (Exception) { }
            return list;
        }

        // ---- words and colours ----

        public static string Count(long n)
        {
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
            if (d.TotalDays < 30) return (int)d.TotalDays + " d";
            return when.ToLocalTime().ToString(when.Year == DateTime.Now.Year ? "d MMM" : "MMM yyyy", Pt);
        }

        private static readonly Color[] Palette =
        {
            Color.FromArgb(255, 0xFF, 0x45, 0x00), Color.FromArgb(255, 0x00, 0x79, 0xD3), Color.FromArgb(255, 0x46, 0xD1, 0x60), Color.FromArgb(255, 0xFF, 0xB0, 0x00),
            Color.FromArgb(255, 0x94, 0x5A, 0xF2), Color.FromArgb(255, 0x0D, 0xD3, 0xBB), Color.FromArgb(255, 0xFF, 0x58, 0x5B), Color.FromArgb(255, 0x24, 0xA0, 0xED)
        };

        public static Brush ColourOf(string name)
        {
            int h = 0;
            foreach (char c in (name ?? string.Empty).ToLowerInvariant()) h = h * 31 + c;
            return new SolidColorBrush(Palette[Math.Abs(h) % Palette.Length]);
        }

        private static readonly Brush[] Depths = { new SolidColorBrush(Color.FromArgb(255, 0x34, 0x35, 0x36)), new SolidColorBrush(Color.FromArgb(255, 0x00, 0x79, 0xD3)), new SolidColorBrush(Color.FromArgb(255, 0x46, 0xD1, 0x60)), new SolidColorBrush(Color.FromArgb(255, 0xFF, 0xB0, 0x00)), new SolidColorBrush(Color.FromArgb(255, 0x94, 0x5A, 0xF2)), new SolidColorBrush(Color.FromArgb(255, 0xFF, 0x58, 0x5B)) };
        public static Brush DepthBrush(int depth) { return Depths[Math.Min(depth, Depths.Length - 1)]; }
    }
}

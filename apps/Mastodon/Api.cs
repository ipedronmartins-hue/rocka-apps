using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.Web.Http;

namespace Mastodon
{
    public sealed class MastodonException : Exception
    {
        public MastodonException(string message) : base(message) { }
    }

    // one post (a "toot"). A boost shows the boosted post, with who boosted it.
    public sealed class Toot : INotifyPropertyChanged
    {
        private bool _fav, _boost;
        private int _favs, _boosts;

        public string Id { get; set; }
        public string Url { get; set; }
        public string Name { get; set; }
        public string Acct { get; set; }
        public string AvatarUrl { get; set; }
        public string Text { get; set; }
        public string Spoiler { get; set; }
        public string BoostedBy { get; set; }
        public DateTimeOffset Created { get; set; }
        public int Replies { get; set; }
        public List<string> Images = new List<string>();
        public bool HasVideo { get; set; }
        public bool Sensitive { get; set; }

        public bool Favourited { get { return _fav; } set { _fav = value; Changed("FavBrush"); Changed("FavGlyph"); } }
        public bool Reblogged { get { return _boost; } set { _boost = value; Changed("BoostBrush"); } }
        public int Favs { get { return _favs; } set { _favs = value; Changed("FavText"); } }
        public int Boosts { get { return _boosts; } set { _boosts = value; Changed("BoostText"); } }

        public string Initials { get { return Palette.Initials(Name); } }
        public Brush Tint { get { return new SolidColorBrush(Palette.For(Acct)); } }
        public string Header { get { return Name + "  @" + Acct + " · " + Palette.Ago(Created); } }
        public string BoostLine { get { return string.IsNullOrEmpty(BoostedBy) ? string.Empty : BoostedBy + " partilhou"; } }
        public Visibility BoostVisibility { get { return string.IsNullOrEmpty(BoostedBy) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility SpoilerVisibility { get { return string.IsNullOrEmpty(Spoiler) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Body { get { return string.IsNullOrEmpty(Spoiler) ? Text : Text; } }
        public string ImageUrl { get { return Images.Count > 0 && !Sensitive ? Images[0] : null; } }
        public Visibility ImageVisibility { get { return ImageUrl != null ? Visibility.Visible : Visibility.Collapsed; } }
        public string MediaNote { get { return Sensitive && Images.Count > 0 ? Rocka.Lang.L("conteúdo sensível: ") + Images.Count + Rocka.Lang.L(" imagem(ns)") : (Images.Count > 1 ? "+" + (Images.Count - 1) + Rocka.Lang.L(" imagens") : (HasVideo ? Rocka.Lang.L("tem vídeo (abre no navegador)") : string.Empty)); } }
        public Visibility NoteVisibility { get { return MediaNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } }
        public string ReplyText { get { return Replies > 0 ? Replies.ToString() : string.Empty; } }
        public string BoostText { get { return _boosts > 0 ? _boosts.ToString() : string.Empty; } }
        public string FavText { get { return _favs > 0 ? _favs.ToString() : string.Empty; } }
        public string FavGlyph { get { return _fav ? "" : ""; } }
        public Brush FavBrush { get { return _fav ? new SolidColorBrush(Color.FromArgb(255, 255, 90, 110)) : (Brush)Windows.UI.Xaml.Application.Current.Resources["RkMuted"]; } }
        public Brush BoostBrush { get { return _boost ? new SolidColorBrush(Color.FromArgb(255, 99, 220, 140)) : (Brush)Windows.UI.Xaml.Application.Current.Resources["RkMuted"]; } }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(string n) { PropertyChangedEventHandler h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(n)); }
    }

    public sealed class Notif
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        public string Name { get; set; }
        public string Acct { get; set; }
        public string AvatarUrl { get; set; }
        public string Preview { get; set; }
        public DateTimeOffset Created { get; set; }
        public Toot Status;

        public string Line
        {
            get
            {
                switch (Kind)
                {
                    case "favourite": return Name + Rocka.Lang.L(" gostou da tua publicação");
                    case "reblog": return Name + Rocka.Lang.L(" partilhou a tua publicação");
                    case "follow": return Name + Rocka.Lang.L(" começou a seguir-te");
                    case "follow_request": return Name + Rocka.Lang.L(" quer seguir-te");
                    case "mention": return Name + Rocka.Lang.L(" mencionou-te");
                    case "poll": return Rocka.Lang.L("Uma votação terminou");
                    case "status": return Name + Rocka.Lang.L(" publicou");
                    default: return Name + " · " + Kind;
                }
            }
        }

        public string Glyph
        {
            get
            {
                switch (Kind)
                {
                    case "favourite": return "";
                    case "reblog": return "";
                    case "follow": case "follow_request": return "";
                    case "mention": return "";
                    default: return "";
                }
            }
        }

        public Brush GlyphBrush
        {
            get
            {
                switch (Kind)
                {
                    case "favourite": return new SolidColorBrush(Color.FromArgb(255, 255, 90, 110));
                    case "reblog": return new SolidColorBrush(Color.FromArgb(255, 99, 220, 140));
                    case "follow": case "follow_request": return new SolidColorBrush(Color.FromArgb(255, 99, 100, 255));
                    default: return (Brush)Windows.UI.Xaml.Application.Current.Resources["RkMuted"];
                }
            }
        }

        public string Initials { get { return Palette.Initials(Name); } }
        public Brush Tint { get { return new SolidColorBrush(Palette.For(Acct)); } }
        public string Meta { get { return "@" + Acct + " · " + Palette.Ago(Created); } }
        public Visibility PreviewVisibility { get { return string.IsNullOrEmpty(Preview) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    internal static class Palette
    {
        private static readonly Color[] Colours =
        {
            Color.FromArgb(255, 99, 100, 255), Color.FromArgb(255, 193, 53, 132), Color.FromArgb(255, 16, 124, 16), Color.FromArgb(255, 216, 59, 1),
            Color.FromArgb(255, 0, 130, 153), Color.FromArgb(255, 104, 33, 122), Color.FromArgb(255, 180, 0, 0), Color.FromArgb(255, 80, 80, 90)
        };

        public static Color For(string key)
        {
            int sum = 0;
            foreach (char c in key ?? string.Empty) sum += c;
            return Colours[sum % Colours.Length];
        }

        public static string Initials(string name)
        {
            string[] parts = (name ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            string first = parts[0].Substring(0, 1);
            return (parts.Length == 1 ? first : first + parts[parts.Length - 1].Substring(0, 1)).ToUpperInvariant();
        }

        public static string Ago(DateTimeOffset d)
        {
            TimeSpan t = DateTimeOffset.Now - d;
            if (t.TotalSeconds < 45) return Rocka.Lang.L("agora");
            if (t.TotalMinutes < 60) return Math.Max(1, (int)t.TotalMinutes) + " min";
            if (t.TotalHours < 24) return (int)t.TotalHours + " h";
            if (t.TotalDays < 7) return (int)t.TotalDays + " d";
            return d.LocalDateTime.ToString("d MMM", Rocka.Lingua.Culture);
        }
    }

    internal static class Html
    {
        // a Mastodon post is HTML: paragraphs and line breaks become lines, links keep their text, entities are decoded
        public static string ToText(string html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string s = Regex.Replace(html, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"</p>\s*<p>", "\n\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<[^>]+>", string.Empty);
            s = System.Net.WebUtility.HtmlDecode(s);
            return s.Trim();
        }
    }

    internal static class Api
    {
        private const string Vault = "Mastodon";
        private static HttpClient _http;

        public static string Instance { get; private set; }
        public static string Token { get; private set; }
        public static string MyAcct { get; private set; }
        public static bool SignedIn { get { return !string.IsNullOrEmpty(Token) && !string.IsNullOrEmpty(Instance); } }

        private static HttpClient Http
        {
            get
            {
                if (_http == null)
                {
                    _http = new HttpClient();
                    _http.DefaultRequestHeaders.TryAppendWithoutValidation("User-Agent", "Mastodon-Rocka/1.0 (Windows 10 Mobile)");
                }
                return _http;
            }
        }

        // ---- the saved session ----

        public static bool Load()
        {
            try
            {
                PasswordVault v = new PasswordVault();
                PasswordCredential c = v.FindAllByResource(Vault).FirstOrDefault(x => x.UserName != "app");
                if (c == null) return false;
                c.RetrievePassword();
                string[] parts = c.UserName.Split('|');
                Instance = parts[0];
                MyAcct = parts.Length > 1 ? parts[1] : string.Empty;
                Token = c.Password;
                return SignedIn;
            }
            catch (Exception) { return false; }
        }

        public static void SignOut()
        {
            try
            {
                PasswordVault v = new PasswordVault();
                foreach (PasswordCredential c in v.FindAllByResource(Vault).ToList()) v.Remove(c);
            }
            catch (Exception) { }
            Token = null;
            Instance = null;
        }

        // ---- requests ----

        private static HttpRequestMessage Request(HttpMethod m, string url)
        {
            HttpRequestMessage r = new HttpRequestMessage(m, new Uri(url));
            if (!string.IsNullOrEmpty(Token)) r.Headers.TryAppendWithoutValidation("Authorization", "Bearer " + Token);
            return r;
        }

        private static async Task<string> SendAsync(HttpRequestMessage r)
        {
            using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20)))
            {
                HttpResponseMessage resp = await Http.SendRequestAsync(r).AsTask(cts.Token);
                string body = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode)
                {
                    string why = null;
                    JsonObject o;
                    if (JsonObject.TryParse(body, out o)) why = Str(o, "error");
                    throw new MastodonException(string.IsNullOrEmpty(why) ? "HTTP " + (int)resp.StatusCode : why);
                }
                return body;
            }
        }

        private static string Base { get { return "https://" + Instance; } }

        private static async Task<string> GetAsync(string path)
        {
            return await SendAsync(Request(HttpMethod.Get, Base + path));
        }

        private static async Task<string> PostAsync(string path, IDictionary<string, string> form)
        {
            HttpRequestMessage r = Request(HttpMethod.Post, Base + path);
            r.Content = new HttpFormUrlEncodedContent(form);
            return await SendAsync(r);
        }

        // ---- signing in: the app is registered on the user's own server, no keys of ours ----

        public static string CleanInstance(string typed)
        {
            string s = (typed ?? string.Empty).Trim().ToLowerInvariant();
            s = Regex.Replace(s, @"^https?://", string.Empty);
            int slash = s.IndexOf('/');
            if (slash > 0) s = s.Substring(0, slash);
            int at = s.LastIndexOf('@');
            if (at >= 0) s = s.Substring(at + 1);
            return s;
        }

        public static async Task<Uri> BeginSignInAsync(string instance, string redirect)
        {
            Instance = CleanInstance(instance);
            HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Post, new Uri(Base + "/api/v1/apps"));
            r.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_name"] = "Mastodon (Rocka)",
                ["redirect_uris"] = redirect,
                ["scopes"] = "read write follow"
            });
            JsonObject app = JsonObject.Parse(await SendAsync(r));
            _clientId = Str(app, "client_id");
            _clientSecret = Str(app, "client_secret");
            string state = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
            // the phone may close the app while the browser is in front
            Windows.Storage.ApplicationData.Current.LocalSettings.Values["entrar"] = string.Join("|", state, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Instance, _clientId, _clientSecret);
            return new Uri(Base + "/oauth/authorize?state=" + state + "&response_type=code&scope=read+write+follow&client_id=" + Uri.EscapeDataString(_clientId) + "&redirect_uri=" + Uri.EscapeDataString(redirect));
        }

        private static string _clientId, _clientSecret;

        /// <summary>Where the server sends Metro back to: this app.</summary>
        public const string Return = "rocka-mastodon://entrar";

        /// <summary>The answer that came from Metro. False when nobody asked for it.</summary>
        public static async Task<bool> AnswerAsync(Uri answer)
        {
            var kept = Windows.Storage.ApplicationData.Current.LocalSettings.Values; string[] ask = (kept["entrar"] as string ?? string.Empty).Split('|');
            var q = new Dictionary<string, string>(); long at;
            foreach (string part in answer.Query.TrimStart('?').Split('&')) { int eq = part.IndexOf('='); if (eq > 0) q[part.Substring(0, eq)] = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' ')); }
            string state, code;
            if (ask.Length != 5 || !q.TryGetValue("state", out state) || state != ask[0]) return false;
            kept.Remove("entrar");   // good for one answer
            if (!long.TryParse(ask[1], out at) || DateTimeOffset.UtcNow.ToUnixTimeSeconds() - at > 1800) throw new InvalidOperationException(Rocka.Lingua.T("demorou demais. Toca outra vez em entrar.", "it took too long. Touch sign in again."));
            if (!q.TryGetValue("code", out code)) throw new InvalidOperationException(Rocka.Lingua.T("o servidor não autorizou.", "the server did not allow it."));
            Instance = ask[2]; _clientId = ask[3]; _clientSecret = ask[4];
            await FinishSignInAsync(code, Return);
            return true;
        }

        public static async Task FinishSignInAsync(string code, string redirect)
        {
            JsonObject t = JsonObject.Parse(await SendAsync(PostRequest(Base + "/oauth/token", new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = _clientId,
                ["client_secret"] = _clientSecret,
                ["redirect_uri"] = redirect,
                ["code"] = code,
                ["scope"] = "read write follow"
            })));
            Token = Str(t, "access_token");
            JsonObject me = JsonObject.Parse(await GetAsync("/api/v1/accounts/verify_credentials"));
            MyAcct = Str(me, "acct");
            PasswordVault v = new PasswordVault();
            v.Add(new PasswordCredential(Vault, Instance + "|" + MyAcct, Token));
        }

        private static HttpRequestMessage PostRequest(string url, IDictionary<string, string> form)
        {
            HttpRequestMessage r = new HttpRequestMessage(HttpMethod.Post, new Uri(url));
            r.Content = new HttpFormUrlEncodedContent(form);
            return r;
        }

        // ---- reading ----

        public static string Str(JsonObject o, string key)
        {
            IJsonValue v;
            if (o == null || !o.TryGetValue(key, out v)) return string.Empty;
            if (v.ValueType == JsonValueType.String) return v.GetString();
            if (v.ValueType == JsonValueType.Number) return ((long)v.GetNumber()).ToString(CultureInfo.InvariantCulture);
            if (v.ValueType == JsonValueType.Boolean) return v.GetBoolean() ? "true" : "false";
            return string.Empty;
        }

        private static int Num(JsonObject o, string key)
        {
            IJsonValue v;
            return o != null && o.TryGetValue(key, out v) && v.ValueType == JsonValueType.Number ? (int)v.GetNumber() : 0;
        }

        private static bool Flag(JsonObject o, string key)
        {
            IJsonValue v;
            return o != null && o.TryGetValue(key, out v) && v.ValueType == JsonValueType.Boolean && v.GetBoolean();
        }

        private static JsonObject Obj(JsonObject o, string key)
        {
            IJsonValue v;
            return o != null && o.TryGetValue(key, out v) && v.ValueType == JsonValueType.Object ? v.GetObject() : null;
        }

        public static Toot ParseToot(JsonObject s)
        {
            string boostedBy = null;
            JsonObject re = Obj(s, "reblog");
            if (re != null)
            {
                JsonObject who = Obj(s, "account");
                boostedBy = who != null ? (Str(who, "display_name").Length > 0 ? Str(who, "display_name") : Str(who, "acct")) : null;
                s = re;
            }
            JsonObject acc = Obj(s, "account");
            Toot t = new Toot
            {
                Id = Str(s, "id"),
                Url = Str(s, "url"),
                Name = Str(acc, "display_name").Length > 0 ? Str(acc, "display_name") : Str(acc, "username"),
                Acct = Str(acc, "acct"),
                AvatarUrl = Str(acc, "avatar"),
                Text = Html.ToText(Str(s, "content")),
                Spoiler = Str(s, "spoiler_text"),
                BoostedBy = boostedBy,
                Replies = Num(s, "replies_count"),
                Sensitive = Flag(s, "sensitive"),
                Created = DateTimeOffset.TryParse(Str(s, "created_at"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset d) ? d : DateTimeOffset.Now
            };
            t.Boosts = Num(s, "reblogs_count");
            t.Favs = Num(s, "favourites_count");
            t.Favourited = Flag(s, "favourited");
            t.Reblogged = Flag(s, "reblogged");
            IJsonValue media;
            if (s.TryGetValue("media_attachments", out media) && media.ValueType == JsonValueType.Array)
                foreach (IJsonValue m in media.GetArray())
                {
                    JsonObject mo = m.GetObject();
                    string type = Str(mo, "type");
                    if (type == "image") t.Images.Add(Str(mo, "preview_url").Length > 0 ? Str(mo, "preview_url") : Str(mo, "url"));
                    else if (type == "video" || type == "gifv") t.HasVideo = true;
                }
            return t;
        }

        public static async Task<List<Toot>> TimelineAsync(string kind, string maxId)
        {
            string path = kind == "home" ? "/api/v1/timelines/home?limit=30"
                : kind == "local" ? "/api/v1/timelines/public?local=true&limit=30"
                : "/api/v1/timelines/public?limit=30";
            if (!string.IsNullOrEmpty(maxId)) path += "&max_id=" + maxId;
            List<Toot> list = new List<Toot>();
            foreach (IJsonValue v in JsonArray.Parse(await GetAsync(path))) list.Add(ParseToot(v.GetObject()));
            return list;
        }

        public static async Task<List<Notif>> NotificationsAsync(string maxId, string sinceId)
        {
            string path = "/api/v1/notifications?limit=30";
            if (!string.IsNullOrEmpty(maxId)) path += "&max_id=" + maxId;
            if (!string.IsNullOrEmpty(sinceId)) path += "&since_id=" + sinceId;
            List<Notif> list = new List<Notif>();
            foreach (IJsonValue v in JsonArray.Parse(await GetAsync(path)))
            {
                JsonObject o = v.GetObject();
                JsonObject acc = Obj(o, "account");
                Notif n = new Notif
                {
                    Id = Str(o, "id"),
                    Kind = Str(o, "type"),
                    Name = Str(acc, "display_name").Length > 0 ? Str(acc, "display_name") : Str(acc, "username"),
                    Acct = Str(acc, "acct"),
                    AvatarUrl = Str(acc, "avatar"),
                    Created = DateTimeOffset.TryParse(Str(o, "created_at"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset d) ? d : DateTimeOffset.Now
                };
                JsonObject st = Obj(o, "status");
                if (st != null) { n.Status = ParseToot(st); n.Preview = n.Status.Text; }
                list.Add(n);
            }
            return list;
        }

        // a post with what came before it and what came after: the conversation
        public static async Task<Toot> OneAsync(string id) { return ParseToot(JsonObject.Parse(await GetAsync("/api/v1/statuses/" + id))); }

        public static async Task<List<Toot>> ThreadAsync(Toot t)
        {
            List<Toot> list = new List<Toot>();
            JsonObject ctx = JsonObject.Parse(await GetAsync("/api/v1/statuses/" + t.Id + "/context"));
            foreach (IJsonValue v in ctx.GetNamedArray("ancestors")) list.Add(ParseToot(v.GetObject()));
            list.Add(t);
            foreach (IJsonValue v in ctx.GetNamedArray("descendants")) list.Add(ParseToot(v.GetObject()));
            return list;
        }

        // ---- doing ----

        public static async Task SetFavouriteAsync(Toot t, bool on)
        {
            await PostAsync("/api/v1/statuses/" + t.Id + (on ? "/favourite" : "/unfavourite"), new Dictionary<string, string>());
        }

        public static async Task SetBoostAsync(Toot t, bool on)
        {
            await PostAsync("/api/v1/statuses/" + t.Id + (on ? "/reblog" : "/unreblog"), new Dictionary<string, string>());
        }

        public static async Task PostAsync(string text, string replyTo, string visibility, string spoiler)
        {
            Dictionary<string, string> form = new Dictionary<string, string> { ["status"] = text, ["visibility"] = visibility };
            if (!string.IsNullOrEmpty(replyTo)) form["in_reply_to_id"] = replyTo;
            if (!string.IsNullOrEmpty(spoiler)) form["spoiler_text"] = spoiler;
            await PostAsync("/api/v1/statuses", form);
        }
    }
}

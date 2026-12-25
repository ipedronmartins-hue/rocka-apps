using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Bluesky
{
    // Uma publicacao, ja pronta a mostrar (os campos de texto estao todos formatados aqui).
    public sealed class Post
    {
        public string Uri { get; set; }
        public string Cid { get; set; }
        public string Did { get; set; }
        public string LikeUri { get; set; }      // o teu gosto nesta publicacao (se existir)
        public string RepostUri { get; set; }
        public string RootUri { get; set; }      // raiz da conversa (para responder)
        public string RootCid { get; set; }
        public string Handle { get; set; }
        public string Name { get; set; }
        public string AvatarUrl { get; set; }
        public string Initials { get { return Look.Initials(string.IsNullOrEmpty(Name) ? Handle : Name); } }
        public Windows.UI.Xaml.Media.Brush Tint { get { return Look.Tint(Handle); } }
        public string Text { get; set; }
        public string HandleTime { get; set; }
        public string Counts { get; set; }
        public string Reason { get; set; }
        public string ImageUrl { get; set; }
        public string CardTitle { get; set; }
        public string CardText { get; set; }
        public string CardUri { get; set; }
        public string QuoteAuthor { get; set; }
        public string QuoteText { get; set; }
        public Thickness Indent { get; set; }
        public string Langs { get; set; }   // idiomas declarados pelo autor, por exemplo "pt,en" (vazio se nao declarou)
        public DateTimeOffset When { get; set; }

        public Visibility ReasonVisibility { get { return string.IsNullOrEmpty(Reason) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ImageVisibility { get { return string.IsNullOrEmpty(ImageUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility CardVisibility { get { return string.IsNullOrEmpty(CardTitle) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility QuoteVisibility { get { return string.IsNullOrEmpty(QuoteText) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility TextVisibility { get { return string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible; } }

        /// <summary>Endereco da publicacao no site (para abrir no browser).</summary>
        public string WebUrl
        {
            get
            {
                int slash = Uri == null ? -1 : Uri.LastIndexOf('/');
                return slash < 0 ? "https://bsky.app/" : "https://bsky.app/profile/" + Handle + "/post/" + Uri.Substring(slash + 1);
            }
        }
    }

    public sealed class Person
    {
        public string Did { get; set; }
        public string FollowUri { get; set; }   // o teu "seguir" nesta conta (se existir)
        public string Handle { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string AvatarUrl { get; set; }
        public string Initials { get { return Look.Initials(string.IsNullOrEmpty(Name) ? Handle : Name); } }
        public Windows.UI.Xaml.Media.Brush Tint { get { return Look.Tint(Handle); } }
        public string Stats { get; set; }
        public Visibility DescriptionVisibility { get { return string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    public sealed class FeedInfo
    {
        public string Uri { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string By { get; set; }
        public string AvatarUrl { get; set; }
        public string Initials { get { return Look.Initials(Name); } }
        public Windows.UI.Xaml.Media.Brush Tint { get { return Look.Tint(Name); } }
        public Visibility DescriptionVisibility { get { return string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    public sealed class PostPage
    {
        public List<Post> Posts = new List<Post>();
        public string Cursor;
    }

    // A API publica do Bluesky: sem conta, so leitura. Os pedidos vao diretos do telemovel (o certificado e aceite).
    internal static partial class Bsky
    {
        private const string LangKey = "langFilter";

        /// <summary>Filtrar o canal global pelos idiomas pt e en (as publicacoes sem idioma declarado passam sempre).</summary>
        public static bool LangFilterOn
        {
            get
            {
                object v;
                return !ApplicationData.Current.LocalSettings.Values.TryGetValue(LangKey, out v) || !(v is bool) || (bool)v;
            }
            set { ApplicationData.Current.LocalSettings.Values[LangKey] = value; }
        }

        public static bool Keep(Post p)
        {
            if (!LangFilterOn || string.IsNullOrEmpty(p.Langs)) return true;
            foreach (string l in p.Langs.Split(','))
                if (l == "pt" || l.StartsWith("pt-") || l == "en" || l.StartsWith("en-")) return true;
            return false;
        }

        public const string WhatsHot = "at://did:plc:z72i7hdynmk6r22z27h6tvur/app.bsky.feed.generator/whats-hot";
        private const string Api = "https://public.api.bsky.app/xrpc/";
        private static HttpClient _http;

        private static HttpClient Http
        {
            get
            {
                if (_http != null) return _http;
                HttpBaseProtocolFilter filter = new HttpBaseProtocolFilter();
                filter.AutomaticDecompression = true;
                filter.CacheControl.ReadBehavior = HttpCacheReadBehavior.MostRecent;
                HttpClient c = new HttpClient(filter);
                c.DefaultRequestHeaders.TryAppendWithoutValidation("Accept", "application/json");
                c.DefaultRequestHeaders.TryAppendWithoutValidation("User-Agent", "Bluesky-WP81/1.0");
                _http = c;
                return c;
            }
        }

        private static string Enc(string s) { return Uri.EscapeDataString(s ?? string.Empty); }

        private static async Task<JsonObject> GetAsync(string method, string query)
        {
            string url = Api + method + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query);
            string body = await Rocka.Prazo.Within(Http.GetStringAsync(new Uri(url)), 25);
            return JsonObject.Parse(body);
        }

        // ---------- pedidos ----------

        public static async Task<PostPage> FeedAsync(string feedUri, string cursor)
        {
            JsonObject root = await GetAsync("app.bsky.feed.getFeed", "feed=" + Enc(feedUri) + "&limit=25" + (cursor == null ? string.Empty : "&cursor=" + Enc(cursor)));
            return ParseFeed(root);
        }

        public static async Task<PostPage> AuthorAsync(string actor, string cursor, int limit)
        {
            JsonObject root = await GetAsync("app.bsky.feed.getAuthorFeed", "actor=" + Enc(actor) + "&filter=posts_no_replies&limit=" + limit + (cursor == null ? string.Empty : "&cursor=" + Enc(cursor)));
            return ParseFeed(root);
        }

        public static async Task<Person> ProfileAsync(string actor)
        {
            JsonObject o = await GetAsync("app.bsky.actor.getProfile", "actor=" + Enc(actor));
            return ParsePerson(o);
        }

        public static async Task<List<Person>> SearchPeopleAsync(string query)
        {
            JsonObject root = await GetAsync("app.bsky.actor.searchActors", "q=" + Enc(query) + "&limit=25");
            List<Person> list = new List<Person>();
            JsonArray arr = Arr(root, "actors");
            if (arr != null)
                foreach (IJsonValue v in arr)
                    if (v.ValueType == JsonValueType.Object) list.Add(ParsePerson(v.GetObject()));
            return list;
        }

        public static async Task<List<FeedInfo>> PopularFeedsAsync()
        {
            JsonObject root = await GetAsync("app.bsky.unspecced.getPopularFeedGenerators", "limit=30");
            List<FeedInfo> list = new List<FeedInfo>();
            JsonArray arr = Arr(root, "feeds");
            if (arr != null)
            {
                foreach (IJsonValue v in arr)
                {
                    if (v.ValueType != JsonValueType.Object) continue;
                    JsonObject o = v.GetObject();
                    JsonObject creator = Obj(o, "creator");
                    list.Add(new FeedInfo
                    {
                        Uri = Str(o, "uri"),
                        Name = Str(o, "displayName"),
                        Description = Str(o, "description"),
                        By = creator == null ? string.Empty : Rocka.Lang.L("de @") + Str(creator, "handle"),
                        AvatarUrl = Jpeg(Str(o, "avatar"))
                    });
                }
            }
            return list;
        }

        /// <summary>A conversa: as publicacoes de cima, a publicacao e as respostas (com recuo por nivel).</summary>
        public static async Task<List<Post>> ThreadAsync(string uri)
        {
            JsonObject root = await GetAsync("app.bsky.feed.getPostThread", "uri=" + Enc(uri) + "&depth=4&parentHeight=4");
            JsonObject thread = Obj(root, "thread");
            List<Post> list = new List<Post>();
            if (thread == null) return list;

            List<JsonObject> parents = new List<JsonObject>();
            JsonObject up = Obj(thread, "parent");
            while (up != null && parents.Count < 6)
            {
                parents.Insert(0, up);
                up = Obj(up, "parent");
            }
            foreach (JsonObject p in parents)
            {
                JsonObject view = Obj(p, "post");
                if (view != null) list.Add(ParsePost(view, null, 0));
            }
            JsonObject main = Obj(thread, "post");
            if (main != null) list.Add(ParsePost(main, null, 0));
            AddReplies(list, Arr(thread, "replies"), 1);
            return list;
        }

        private static void AddReplies(List<Post> list, JsonArray replies, int level)
        {
            if (replies == null || level > 4) return;
            foreach (IJsonValue v in replies)
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject r = v.GetObject();
                JsonObject view = Obj(r, "post");
                if (view == null) continue;   // publicacao apagada ou bloqueada
                list.Add(ParsePost(view, null, level));
                AddReplies(list, Arr(r, "replies"), level + 1);
            }
        }

        // ---------- leitura das respostas ----------

        private static PostPage ParseFeed(JsonObject root)
        {
            PostPage page = new PostPage();
            page.Cursor = root.ContainsKey("cursor") ? Str(root, "cursor") : null;
            JsonArray feed = Arr(root, "feed");
            if (feed == null) return page;
            foreach (IJsonValue v in feed)
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject item = v.GetObject();
                JsonObject post = Obj(item, "post");
                if (post == null) continue;
                string reason = null;
                JsonObject why = Obj(item, "reason");
                if (why != null && Str(why, "$type").EndsWith("reasonRepost"))
                {
                    JsonObject by = Obj(why, "by");
                    string who = by == null ? string.Empty : (Str(by, "displayName").Length > 0 ? Str(by, "displayName") : "@" + Str(by, "handle"));
                    reason = "repostado por " + who;
                }
                page.Posts.Add(ParsePost(post, reason, 0));
            }
            return page;
        }

        private static Post ParsePost(JsonObject post, string reason, int level)
        {
            JsonObject author = Obj(post, "author");
            JsonObject record = Obj(post, "record");
            Post p = new Post();
            p.Uri = Str(post, "uri");
            p.Cid = Str(post, "cid");
            p.Did = author == null ? string.Empty : Str(author, "did");
            JsonObject viewer = Obj(post, "viewer");
            if (viewer != null)
            {
                p.LikeUri = NullIfEmpty(Str(viewer, "like"));
                p.RepostUri = NullIfEmpty(Str(viewer, "repost"));
            }
            JsonObject replyInfo = record == null ? null : Obj(record, "reply");
            JsonObject rootRef = replyInfo == null ? null : Obj(replyInfo, "root");
            if (rootRef != null)
            {
                p.RootUri = Str(rootRef, "uri");
                p.RootCid = Str(rootRef, "cid");
            }
            p.Handle = author == null ? string.Empty : Str(author, "handle");
            string name = author == null ? string.Empty : Str(author, "displayName");
            p.Name = name.Length > 0 ? name : p.Handle;
            p.AvatarUrl = author == null ? null : Jpeg(Str(author, "avatar"));
            p.Text = record == null ? string.Empty : Str(record, "text");
            JsonArray langs = Arr(record, "langs");
            if (langs != null)
            {
                StringBuilder ls = new StringBuilder();
                foreach (IJsonValue lv in langs)
                    if (lv.ValueType == JsonValueType.String) ls.Append(ls.Length > 0 ? "," : string.Empty).Append(lv.GetString().ToLowerInvariant());
                p.Langs = ls.ToString();
            }
            p.Reason = reason;
            p.Indent = new Thickness(Math.Min(level, 3) * 14, 0, 0, 0);

            DateTimeOffset when = DateTimeOffset.Now;
            string stamp = record != null && record.ContainsKey("createdAt") ? Str(record, "createdAt") : Str(post, "indexedAt");
            DateTimeOffset parsed;
            if (DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out parsed)) when = parsed;
            p.When = when;
            p.HandleTime = "  @" + p.Handle + "  ·  " + Ago(when);

            int likes = (int)Num(post, "likeCount"), reposts = (int)Num(post, "repostCount"), replies = (int)Num(post, "replyCount");
            p.Counts = string.Format(likes == 1 ? Rocka.Lingua.T("{0} gosto", "{0} like") : Rocka.Lingua.T("{0} gostos", "{0} likes"), likes) + "  ·  "
                + string.Format(reposts == 1 ? Rocka.Lingua.T("{0} repostagem", "{0} repost") : Rocka.Lingua.T("{0} repostagens", "{0} reposts"), reposts) + "  ·  "
                + string.Format(replies == 1 ? Rocka.Lingua.T("{0} resposta", "{0} reply") : Rocka.Lingua.T("{0} respostas", "{0} replies"), replies);

            ParseEmbed(p, Obj(post, "embed"));
            return p;
        }

        private static void ParseEmbed(Post p, JsonObject embed)
        {
            if (embed == null) return;
            string type = Str(embed, "$type");

            if (type.EndsWith("images#view"))
            {
                JsonArray images = Arr(embed, "images");
                if (images != null && images.Count > 0 && images[0].ValueType == JsonValueType.Object)
                    p.ImageUrl = Jpeg(Str(images[0].GetObject(), "thumb"));
            }
            else if (type.EndsWith("video#view"))
            {
                p.ImageUrl = Jpeg(Str(embed, "thumbnail"));
                p.CardTitle = Rocka.Lang.L("vídeo");
                p.CardText = Rocka.Lang.L("toca para ver a publicação no site");
                p.CardUri = p.WebUrl;
            }
            else if (type.EndsWith("external#view"))
            {
                JsonObject ext = Obj(embed, "external");
                if (ext != null)
                {
                    p.CardTitle = Str(ext, "title");
                    p.CardText = Str(ext, "description");
                    p.CardUri = Str(ext, "uri");
                    if (string.IsNullOrEmpty(p.CardTitle)) p.CardTitle = p.CardUri;
                    if (string.IsNullOrEmpty(p.ImageUrl)) p.ImageUrl = Jpeg(Str(ext, "thumb"));
                }
            }
            else if (type.EndsWith("recordWithMedia#view"))
            {
                ParseEmbed(p, Obj(embed, "media"));
                ParseQuote(p, Obj(embed, "record"));
            }
            else if (type.EndsWith("record#view"))
            {
                ParseQuote(p, embed);
            }
        }

        private static void ParseQuote(Post p, JsonObject wrapper)
        {
            JsonObject rec = wrapper == null ? null : Obj(wrapper, "record");
            if (rec == null) return;
            JsonObject author = Obj(rec, "author");
            JsonObject value = Obj(rec, "value");
            if (value == null) return;
            string name = author == null ? string.Empty : (Str(author, "displayName").Length > 0 ? Str(author, "displayName") : "@" + Str(author, "handle"));
            p.QuoteAuthor = name;
            p.QuoteText = Str(value, "text");
        }

        private static Person ParsePerson(JsonObject o)
        {
            Person person = new Person();
            person.Did = Str(o, "did");
            JsonObject pv = Obj(o, "viewer");
            if (pv != null) person.FollowUri = NullIfEmpty(Str(pv, "following"));
            person.Handle = Str(o, "handle");
            string name = Str(o, "displayName");
            person.Name = name.Length > 0 ? name : person.Handle;
            person.Description = Str(o, "description");
            person.AvatarUrl = Jpeg(Str(o, "avatar"));
            if (o.ContainsKey("followersCount"))
                person.Stats = (int)Num(o, "followersCount") + Rocka.Lang.L(" seguidores  ·  ") + (int)Num(o, "followsCount") + Rocka.Lang.L(" a seguir  ·  ") + (int)Num(o, "postsCount") + Rocka.Lang.L(" publicações");
            return person;
        }

        // ---------- ajudas ----------

        public static string Ago(DateTimeOffset when)
        {
            TimeSpan d = DateTimeOffset.Now - when;
            if (d.TotalSeconds < 90) return Rocka.Lang.L("agora");
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " min";
            if (d.TotalHours < 24) return (int)d.TotalHours + " h";
            if (d.TotalDays < 7) return (int)d.TotalDays + " d";
            return when.ToLocalTime().ToString("d MMM", Rocka.Lingua.Culture);
        }

        private static string NullIfEmpty(string s) { return string.IsNullOrEmpty(s) ? null : s; }

        // o servidor de imagens (cdn.bsky.app) envia WebP se nao se pedir outro formato; o 8.1 nao descodifica WebP
        // true depois de entrar ou publicar: so entao o inicio e os avisos se refazem ao voltar a pagina principal
        public static bool HomeDirty;

        private static string Jpeg(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (url.IndexOf("cdn.bsky.app/img/", StringComparison.Ordinal) < 0) return url;
            // avatares em miniatura: o original tem 1000 px e as listas mostram 40-48 px
            url = url.Replace("/img/avatar/", "/img/avatar_thumbnail/");
            return url.LastIndexOf('@') > url.LastIndexOf('/') ? url : url + "@jpeg";
        }

        private static string Str(JsonObject o, string k)
        {
            if (o == null || !o.ContainsKey(k)) return string.Empty;
            IJsonValue v = o[k];
            return v.ValueType == JsonValueType.String ? v.GetString() : string.Empty;
        }

        private static double Num(JsonObject o, string k)
        {
            return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Number ? o.GetNamedNumber(k) : 0;
        }

        private static JsonObject Obj(JsonObject o, string k)
        {
            return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Object ? o.GetNamedObject(k) : null;
        }

        private static JsonArray Arr(JsonObject o, string k)
        {
            return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Array ? o.GetNamedArray(k) : null;
        }
    }

    // As contas que segues (so neste telemovel, sem conta no Bluesky): guardadas nas definicoes da app.
    internal static class Follows
    {
        private const string Key = "follows";
        private const string SeedKey = "followsSeeded";

        // contas de arranque (so se ainda nao houver lista): noticias e investigacao; tira-se o que nao interessar
        private static readonly string[] Seed =
        {
            "bsky.app", "bellingcat.com", "kyivindependent.com", "politico.com", "apnews.com", "theguardian.com"
        };

        public static List<string> Load()
        {
            List<string> list = new List<string>();
            try
            {
                ApplicationDataContainer s = ApplicationData.Current.LocalSettings;
                object seeded;
                if (!s.Values.TryGetValue(SeedKey, out seeded))
                {
                    list.AddRange(Seed);
                    Save(list);
                    s.Values[SeedKey] = true;
                    return list;
                }
                object raw;
                if (s.Values.TryGetValue(Key, out raw) && raw is string)
                {
                    JsonArray arr = JsonArray.Parse((string)raw);
                    foreach (IJsonValue v in arr)
                        if (v.ValueType == JsonValueType.String) list.Add(v.GetString());
                }
            }
            catch (Exception) { }
            return list;
        }

        public static void Save(List<string> list)
        {
            JsonArray arr = new JsonArray();
            foreach (string h in list) arr.Add(JsonValue.CreateStringValue(h));
            ApplicationData.Current.LocalSettings.Values[Key] = arr.Stringify();
        }

        public static bool Has(string handle)
        {
            foreach (string h in Load()) if (string.Equals(h, handle, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Segue ou deixa de seguir; devolve true se passou a seguir.</summary>
        public static bool Toggle(string handle)
        {
            List<string> list = Load();
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (string.Equals(list[i], handle, StringComparison.OrdinalIgnoreCase))
                {
                    list.RemoveAt(i);
                    Save(list);
                    return false;
                }
            }
            list.Insert(0, handle);
            Save(list);
            return true;
        }
    }
}

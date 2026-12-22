using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.Web.Http;

namespace Bluesky
{
    public sealed class BskyException : Exception
    {
        public int Status { get; private set; }
        public BskyException(int status, string message) : base(message) { Status = status; }
    }

    public sealed class Notif
    {
        public string AvatarUrl { get; set; }
        public string Who { get; set; }
        public string Reason { get; set; }
        public DateTimeOffset When { get; set; }
        public string Initials { get { return Look.Initials(Who); } }
        public Windows.UI.Xaml.Media.Brush Tint { get { return Look.Tint(Who); } }
        public string Line { get; set; }
        public string Text { get; set; }
        public string Meta { get; set; }
        public string SubjectUri { get; set; }
        public bool IsPostLike { get; set; }
        public Visibility TextVisibility { get { return string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    // Parte com conta: entrar com a palavra-passe de aplicacao (que se cria nas definicoes do Bluesky), ler a linha
    // cronologica e avisos, publicar, responder, gostar, repostar e seguir. A palavra-passe nunca e guardada: so a sessao.
    internal static partial class Bsky
    {
        private const string Pds = "https://bsky.social/xrpc/";
        private const string Vault = "Bluesky";
        private static string _access, _refresh;

        public static string MyHandle { get; private set; }
        public static string MyDid { get; private set; }
        public static bool LoggedIn { get { return !string.IsNullOrEmpty(_access); } }

        // ---------- sessao ----------

        public static bool RestoreSession()
        {
            try
            {
                PasswordVault vault = new PasswordVault();
                IReadOnlyList<PasswordCredential> all = vault.FindAllByResource(Vault);
                if (all.Count == 0) return false;
                PasswordCredential c = all[0];
                c.RetrievePassword();
                JsonObject o = JsonObject.Parse(c.Password);
                _access = Str(o, "a");
                _refresh = Str(o, "r");
                MyDid = Str(o, "d");
                MyHandle = c.UserName;
                return LoggedIn;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void SaveSession()
        {
            try
            {
                ClearVault();
                JsonObject o = new JsonObject();
                o["a"] = JsonValue.CreateStringValue(_access ?? string.Empty);
                o["r"] = JsonValue.CreateStringValue(_refresh ?? string.Empty);
                o["d"] = JsonValue.CreateStringValue(MyDid ?? string.Empty);
                new PasswordVault().Add(new PasswordCredential(Vault, MyHandle ?? "conta", o.Stringify()));
            }
            catch (Exception) { }
        }

        private static void ClearVault()
        {
            try
            {
                PasswordVault vault = new PasswordVault();
                foreach (PasswordCredential c in vault.FindAllByResource(Vault)) vault.Remove(c);
            }
            catch (Exception) { }
        }

        public static void Logout()
        {
            _access = null;
            _refresh = null;
            MyDid = null;
            MyHandle = null;
            ClearVault();
        }

        public static async Task LoginAsync(string identifier, string appPassword)
        {
            JsonObject body = new JsonObject();
            body["identifier"] = JsonValue.CreateStringValue(identifier.Trim().TrimStart('@'));
            body["password"] = JsonValue.CreateStringValue(appPassword.Trim());
            string resp = await SendAsync(HttpMethod.Post, "com.atproto.server.createSession", null, body.Stringify(), null);
            JsonObject o = JsonObject.Parse(resp);
            _access = Str(o, "accessJwt");
            _refresh = Str(o, "refreshJwt");
            MyDid = Str(o, "did");
            MyHandle = Str(o, "handle");
            SaveSession();
        }

        private static readonly System.Threading.SemaphoreSlim RefreshGate = new System.Threading.SemaphoreSlim(1, 1);

        // dois pedidos com o acesso expirado nao podem renovar ao mesmo tempo (o refresh token roda):
        // o segundo ve que o acesso ja mudou e reaproveita-o
        private static async Task<bool> RefreshAsync(string usedAccess)
        {
            await RefreshGate.WaitAsync();
            try
            {
                if (_access != usedAccess) return true;
                return await RefreshCoreAsync();
            }
            finally
            {
                RefreshGate.Release();
            }
        }

        private static async Task<bool> RefreshCoreAsync()
        {
            if (string.IsNullOrEmpty(_refresh)) return false;
            try
            {
                string resp = await SendAsync(HttpMethod.Post, "com.atproto.server.refreshSession", null, null, _refresh);
                JsonObject o = JsonObject.Parse(resp);
                _access = Str(o, "accessJwt");
                _refresh = Str(o, "refreshJwt");
                if (!string.IsNullOrEmpty(Str(o, "did"))) MyDid = Str(o, "did");
                if (!string.IsNullOrEmpty(Str(o, "handle"))) MyHandle = Str(o, "handle");
                SaveSession();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ---------- envio ----------

        private static async Task<string> SendAsync(HttpMethod method, string nsid, string query, string json, string bearer)
        {
            string url = Pds + nsid + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query);
            using (HttpRequestMessage req = new HttpRequestMessage(method, new Uri(url)))
            {
                if (!string.IsNullOrEmpty(bearer)) req.Headers.TryAppendWithoutValidation("Authorization", "Bearer " + bearer);
                if (json != null) req.Content = new HttpStringContent(json, Windows.Storage.Streams.UnicodeEncoding.Utf8, "application/json");
                using (HttpResponseMessage resp = await Rocka.Prazo.Within(Http.SendRequestAsync(req), 30))
                {
                    string text = resp.Content == null ? string.Empty : await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode) throw new BskyException((int)resp.StatusCode, ErrorText(text, (int)resp.StatusCode));
                    return text;
                }
            }
        }

        private static string ErrorText(string body, int status)
        {
            try
            {
                JsonObject o = JsonObject.Parse(body);
                string err = Str(o, "error"), msg = Str(o, "message");
                if (err.Length > 0 || msg.Length > 0) return (err + " " + msg).Trim();
            }
            catch (Exception) { }
            return "HTTP " + status;
        }

        // pedido com sessao; se o acesso expirou, renova-o uma vez e repete
        private static async Task<string> AuthAsync(HttpMethod method, string nsid, string query, string json)
        {
            if (!LoggedIn) throw new BskyException(401, "Sem sessão iniciada.");
            bool expired = false;
            string usedAccess = _access;
            try
            {
                return await SendAsync(method, nsid, query, json, usedAccess);
            }
            catch (BskyException ex)
            {
                if ((ex.Status == 400 || ex.Status == 401) && ex.Message.IndexOf("Expired", StringComparison.OrdinalIgnoreCase) >= 0) expired = true;
                else throw;
            }
            if (expired && await RefreshAsync(usedAccess)) return await SendAsync(method, nsid, query, json, _access);
            throw new BskyException(401, "A sessão expirou. Entra outra vez.");
        }

        // ---------- leitura com conta ----------

        public static async Task<PostPage> TimelineAsync(string cursor)
        {
            string resp = await AuthAsync(HttpMethod.Get, "app.bsky.feed.getTimeline", "limit=30" + (cursor == null ? string.Empty : "&cursor=" + Enc(cursor)), null);
            return ParseFeed(JsonObject.Parse(resp));
        }

        public static async Task<PostPage> SearchPostsAsync(string query)
        {
            string resp = await AuthAsync(HttpMethod.Get, "app.bsky.feed.searchPosts", "q=" + Enc(query) + "&limit=25&sort=latest", null);
            JsonObject root = JsonObject.Parse(resp);
            PostPage page = new PostPage();
            JsonArray posts = Arr(root, "posts");
            if (posts != null)
                foreach (IJsonValue v in posts)
                    if (v.ValueType == JsonValueType.Object) page.Posts.Add(ParsePost(v.GetObject(), null, 0));
            return page;
        }

        public static async Task<List<Notif>> NotificationsAsync()
        {
            string resp = await AuthAsync(HttpMethod.Get, "app.bsky.notification.listNotifications", "limit=40", null);
            JsonObject root = JsonObject.Parse(resp);
            List<Notif> list = new List<Notif>();
            JsonArray arr = Arr(root, "notifications");
            if (arr == null) return list;
            foreach (IJsonValue v in arr)
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject n = v.GetObject();
                JsonObject author = Obj(n, "author");
                JsonObject record = Obj(n, "record");
                string who = author == null ? "Alguém" : (Str(author, "displayName").Length > 0 ? Str(author, "displayName") : "@" + Str(author, "handle"));
                string reason = Str(n, "reason");
                string line;
                switch (reason)
                {
                    case "like": line = who + " gostou da tua publicação"; break;
                    case "repost": line = who + " repostou a tua publicação"; break;
                    case "follow": line = who + " começou a seguir-te"; break;
                    case "reply": line = who + " respondeu-te"; break;
                    case "mention": line = who + " mencionou-te"; break;
                    case "quote": line = who + " citou a tua publicação"; break;
                    default: line = who + " · " + reason; break;
                }
                DateTimeOffset when;
                string meta = string.Empty;
                if (DateTimeOffset.TryParse(Str(n, "indexedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out when)) meta = Ago(when);
                Notif item = new Notif
                {
                    Who = who,
                    Reason = reason,
                    When = when,
                    AvatarUrl = author == null ? null : Jpeg(Str(author, "avatar")),
                    Line = line,
                    Meta = meta,
                    Text = (reason == "reply" || reason == "mention" || reason == "quote") && record != null ? Str(record, "text") : string.Empty
                };
                if (reason == "reply" || reason == "mention" || reason == "quote") item.SubjectUri = Str(n, "uri");
                else if (reason == "like" || reason == "repost") item.SubjectUri = Str(n, "reasonSubject");
                list.Add(item);
            }
            return list;
        }

        // ---------- escrever ----------

        private static string Now()
        {
            return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        private static JsonObject Ref(string uri, string cid)
        {
            JsonObject o = new JsonObject();
            o["uri"] = JsonValue.CreateStringValue(uri);
            o["cid"] = JsonValue.CreateStringValue(cid);
            return o;
        }

        private static async Task<string> CreateRecordAsync(string collection, JsonObject record)
        {
            JsonObject body = new JsonObject();
            body["repo"] = JsonValue.CreateStringValue(MyDid);
            body["collection"] = JsonValue.CreateStringValue(collection);
            body["record"] = record;
            string resp = await AuthAsync(HttpMethod.Post, "com.atproto.repo.createRecord", null, body.Stringify());
            return Str(JsonObject.Parse(resp), "uri");
        }

        private static async Task DeleteRecordAsync(string collection, string recordUri)
        {
            JsonObject body = new JsonObject();
            body["repo"] = JsonValue.CreateStringValue(MyDid);
            body["collection"] = JsonValue.CreateStringValue(collection);
            body["rkey"] = JsonValue.CreateStringValue(recordUri.Substring(recordUri.LastIndexOf('/') + 1));
            await AuthAsync(HttpMethod.Post, "com.atproto.repo.deleteRecord", null, body.Stringify());
        }

        /// <summary>Publica (ou responde, se replyTo nao for nulo).</summary>
        public static async Task<string> PostAsync(string text, Post replyTo)
        {
            JsonObject rec = new JsonObject();
            rec["$type"] = JsonValue.CreateStringValue("app.bsky.feed.post");
            rec["text"] = JsonValue.CreateStringValue(text);
            rec["createdAt"] = JsonValue.CreateStringValue(Now());
            JsonArray langs = new JsonArray();
            langs.Add(JsonValue.CreateStringValue("pt"));
            rec["langs"] = langs;
            if (replyTo != null)
            {
                JsonObject reply = new JsonObject();
                reply["root"] = Ref(string.IsNullOrEmpty(replyTo.RootUri) ? replyTo.Uri : replyTo.RootUri, string.IsNullOrEmpty(replyTo.RootCid) ? replyTo.Cid : replyTo.RootCid);
                reply["parent"] = Ref(replyTo.Uri, replyTo.Cid);
                rec["reply"] = reply;
            }
            return await CreateRecordAsync("app.bsky.feed.post", rec);
        }

        /// <summary>Gosta ou deixa de gostar; devolve true se ficou com gosto.</summary>
        public static async Task<bool> ToggleLikeAsync(Post p)
        {
            if (!string.IsNullOrEmpty(p.LikeUri))
            {
                await DeleteRecordAsync("app.bsky.feed.like", p.LikeUri);
                p.LikeUri = null;
                return false;
            }
            JsonObject rec = new JsonObject();
            rec["$type"] = JsonValue.CreateStringValue("app.bsky.feed.like");
            rec["subject"] = Ref(p.Uri, p.Cid);
            rec["createdAt"] = JsonValue.CreateStringValue(Now());
            p.LikeUri = await CreateRecordAsync("app.bsky.feed.like", rec);
            return true;
        }

        public static async Task<bool> ToggleRepostAsync(Post p)
        {
            if (!string.IsNullOrEmpty(p.RepostUri))
            {
                await DeleteRecordAsync("app.bsky.feed.repost", p.RepostUri);
                p.RepostUri = null;
                return false;
            }
            JsonObject rec = new JsonObject();
            rec["$type"] = JsonValue.CreateStringValue("app.bsky.feed.repost");
            rec["subject"] = Ref(p.Uri, p.Cid);
            rec["createdAt"] = JsonValue.CreateStringValue(Now());
            p.RepostUri = await CreateRecordAsync("app.bsky.feed.repost", rec);
            return true;
        }

        /// <summary>Segue ou deixa de seguir uma conta no Bluesky; devolve true se passou a seguir.</summary>
        public static async Task<bool> ToggleFollowAsync(Person p)
        {
            if (!string.IsNullOrEmpty(p.FollowUri))
            {
                await DeleteRecordAsync("app.bsky.graph.follow", p.FollowUri);
                p.FollowUri = null;
                return false;
            }
            JsonObject rec = new JsonObject();
            rec["$type"] = JsonValue.CreateStringValue("app.bsky.graph.follow");
            rec["subject"] = JsonValue.CreateStringValue(p.Did);
            rec["createdAt"] = JsonValue.CreateStringValue(Now());
            p.FollowUri = await CreateRecordAsync("app.bsky.graph.follow", rec);
            return true;
        }

        /// <summary>O perfil com o estado de "seguir" (precisa da sessao para o saber).</summary>
        public static async Task<Person> ProfileAuthAsync(string actor)
        {
            string resp = await AuthAsync(HttpMethod.Get, "app.bsky.actor.getProfile", "actor=" + Enc(actor), null);
            return ParsePerson(JsonObject.Parse(resp));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Cryptography.Core;
using Windows.Storage.Streams;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Bluesky
{
    /// <summary>The server refused: its own word for it, and the number of the answer.</summary>
    internal sealed class OauthException : Exception
    {
        public readonly int Status; public readonly string Code;
        public OauthException(int status, string code, string text) : base(text) { Status = status; Code = code; }
    }

    /// <summary>
    /// Signing in on Bluesky's own page (atproto OAuth): the app is described by a public file, the first request goes ahead of the page (PAR), and every request is
    /// signed with a key made on this phone (DPoP), so that a token taken elsewhere is worth nothing. The password is never seen here.
    /// </summary>
    internal static class Oauth
    {
        public const string ClientId = "https://ipedronmartins-hue.github.io/rocka-apps/bluesky/client-metadata.json";
        public const string Scheme = "io.github.ipedronmartins-hue", Return = Scheme + ":/callback", Scope = "atproto transition:generic";
#if TESTES
        public static string Server = "https://bsky.social", Directory = "https://plc.directory/";
#else
        public const string Server = "https://bsky.social", Directory = "https://plc.directory/";
#endif

        // ---- the key and what is signed with it ----

        private static AsymmetricKeyAlgorithmProvider Ec { get { return AsymmetricKeyAlgorithmProvider.OpenAlgorithm(AsymmetricAlgorithmNames.EcdsaP256Sha256); } }
        public static string NewKey() { return Convert.ToBase64String(Ec.CreateKeyPair(256).Export(CryptographicPrivateKeyBlobType.BCryptPrivateKey).ToArray()); }
        private static CryptographicKey Open(string key) { return Ec.ImportKeyPair(Convert.FromBase64String(key).AsBuffer(), CryptographicPrivateKeyBlobType.BCryptPrivateKey); }

        public static string Web64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        private static string Web64(string s) { return Web64(Encoding.UTF8.GetBytes(s)); }
        private static byte[] Hash(string s) { return HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha256).HashData(Encoding.UTF8.GetBytes(s).AsBuffer()).ToArray(); }
        public static string Chance() { return Web64(Windows.Security.Cryptography.CryptographicBuffer.GenerateRandom(32).ToArray()); }

        private static JsonObject Json(params string[] pairs) { JsonObject o = new JsonObject(); for (int i = 0; i < pairs.Length; i += 2) o[pairs[i]] = JsonValue.CreateStringValue(pairs[i + 1]); return o; }

        // the phone's clock may be wrong, and a proof made at the wrong time is refused: the servers' own time is used
        private static double _ahead;
        private static readonly Dictionary<string, string> Nonces = new Dictionary<string, string>();

        /// <summary>The proof that goes with one request.</summary>
        public static string Proof(string key, string method, Uri to, string nonce, string token)
        {
            CryptographicKey k = Open(key);
            // the kept key is 4 bytes of kind, 4 of size, then x, y and the secret, 32 each
            byte[] blob = Convert.FromBase64String(key), x = new byte[32], y = new byte[32];
            if (blob.Length != 104) throw new InvalidOperationException("key");
            Array.Copy(blob, 8, x, 0, 32); Array.Copy(blob, 40, y, 0, 32);
            JsonObject head = Json("typ", "dpop+jwt", "alg", "ES256"); head["jwk"] = Json("kty", "EC", "crv", "P-256", "x", Web64(x), "y", Web64(y));
            string where = to.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
            JsonObject body = Json("jti", Chance(), "htm", method, "htu", where); body["iat"] = JsonValue.CreateNumberValue(Math.Floor(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - _ahead));
            if (nonce != null) body["nonce"] = JsonValue.CreateStringValue(nonce);
            if (token != null) body["ath"] = JsonValue.CreateStringValue(Web64(Hash(token)));
            string text = Web64(head.Stringify()) + "." + Web64(body.Stringify());
            return text + "." + Web64(CryptographicEngine.Sign(k, Encoding.UTF8.GetBytes(text).AsBuffer()).ToArray());
        }

        // ---- requests ----

        private static HttpClient _http;
        private static HttpClient Http
        {
            get
            {
                if (_http != null) return _http;
                HttpBaseProtocolFilter f = new HttpBaseProtocolFilter { AllowUI = false, AllowAutoRedirect = false, AutomaticDecompression = true };
                f.CacheControl.ReadBehavior = HttpCacheReadBehavior.MostRecent; f.CacheControl.WriteBehavior = HttpCacheWriteBehavior.NoCache;
                return _http = new HttpClient(f);
            }
        }

        private static string Str(JsonObject o, string name) { IJsonValue v; return o != null && o.TryGetValue(name, out v) && v.ValueType == JsonValueType.String ? v.GetString() : string.Empty; }

        /// <summary>One signed request; when the server asks for its number of the moment, it goes again with it. Nothing was done the first time.</summary>
        public static async Task<string> SendAsync(string key, HttpMethod method, Uri to, Func<IHttpContent> content, string token, int wait = 30000)
        {
            string origin = to.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
            for (int turn = 0; ; turn++)
            {
                string nonce; lock (Nonces) Nonces.TryGetValue(origin, out nonce);
                using (HttpRequestMessage q = new HttpRequestMessage(method, to))
                using (CancellationTokenSource stop = new CancellationTokenSource(wait))
                {
                    q.Headers.TryAppendWithoutValidation("Accept", "application/json");
                    if (key != null) q.Headers.TryAppendWithoutValidation("DPoP", Proof(key, method.Method, to, nonce, token));
                    if (token != null) q.Headers.TryAppendWithoutValidation("Authorization", "DPoP " + token);
                    if (content != null) q.Content = content();
                    HttpResponseMessage r;
                    try { r = await Http.SendRequestAsync(q).AsTask(stop.Token); }
                    catch (OperationCanceledException) { throw new TimeoutException(); }
                    using (r)
                    {
                        if (r.Headers.Date != null) { double off = (DateTimeOffset.UtcNow - r.Headers.Date.Value).TotalSeconds; _ahead = Math.Abs(off) > 5 ? off : 0; }
                        string fresh; if (r.Headers.TryGetValue("DPoP-Nonce", out fresh)) lock (Nonces) Nonces[origin] = fresh;
                        string text = r.Content == null ? string.Empty : await r.Content.ReadAsStringAsync();
                        if (r.IsSuccessStatusCode) return text;
                        JsonObject o; JsonObject.TryParse(text, out o); string code = Str(o, "error"), why = Str(o, "error_description"); if (why.Length == 0) why = Str(o, "message");
                        string asks; if (r.Headers.TryGetValue("WWW-Authenticate", out asks) && asks.IndexOf("use_dpop_nonce", StringComparison.Ordinal) >= 0) code = "use_dpop_nonce";
                        // the second reason: the first proof had the phone's wrong time
                        if (turn == 0 && key != null && (code == "use_dpop_nonce" || code == "invalid_dpop_proof")) continue;
                        throw new OauthException((int)r.StatusCode, code, (code + " " + why).Trim() is string t && t.Length > 0 ? t : "HTTP " + (int)r.StatusCode);
                    }
                }
            }
        }

        private static async Task<JsonObject> FormAsync(string key, string path, int wait, params string[] pairs)
        {
            Dictionary<string, string> form = new Dictionary<string, string>(); for (int i = 0; i < pairs.Length; i += 2) form[pairs[i]] = pairs[i + 1];
            string text = await SendAsync(key, HttpMethod.Post, new Uri(Server + path), () => new HttpFormUrlEncodedContent(form), null, wait);
            return text.Length == 0 ? new JsonObject() : JsonObject.Parse(text);
        }

        // ---- in ----

        /// <summary>What has to be kept until the page answers. The phone may close the app meanwhile.</summary>
        public sealed class Pedido { public string State, Proof, Key; public long At; }

        /// <summary>Tells Bluesky what is going to be asked, and gives the address of its page.</summary>
        public static async Task<Tuple<Uri, Pedido>> AskAsync()
        {
            Pedido p = new Pedido { State = Chance(), Proof = Chance(), Key = NewKey(), At = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
            JsonObject o = await FormAsync(p.Key, "/oauth/par", 30000, "client_id", ClientId, "response_type", "code", "redirect_uri", Return, "scope", Scope, "state", p.State, "code_challenge", Web64(Hash(p.Proof)), "code_challenge_method", "S256");
            string uri = Str(o, "request_uri"); if (uri.Length == 0) throw new InvalidOperationException("request_uri");
            return Tuple.Create(new Uri(Server + "/oauth/authorize?client_id=" + Uri.EscapeDataString(ClientId) + "&request_uri=" + Uri.EscapeDataString(uri)), p);
        }

        /// <summary>A session: the tokens, whose they are, the key they go with, and the server where the account lives.</summary>
        public sealed class Sessao { public string Access, Refresh, Did, Key, Home; public long Until; }

        public static Dictionary<string, string> Query(Uri u)
        {
            Dictionary<string, string> q = new Dictionary<string, string>();
            foreach (string part in u.Query.TrimStart('?').Split('&')) { int eq = part.IndexOf('='); if (eq > 0) q[part.Substring(0, eq)] = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' ')); }
            return q;
        }

        /// <summary>The page's answer. Null when nobody here asked for it.</summary>
        public static async Task<Sessao> AnswerAsync(Uri answer, Pedido p)
        {
            Dictionary<string, string> q = Query(answer); string state, iss, code, error;
            if (p == null || !q.TryGetValue("state", out state) || state != p.State) return null;
            if (!q.TryGetValue("iss", out iss) || iss != Server) throw new OauthException(0, "iss", "iss");   // another server's answer
            if (q.TryGetValue("error", out error)) throw new OauthException(0, error, error);
            if (!q.TryGetValue("code", out code)) throw new OauthException(0, "code", "code");
            Sessao s = new Sessao { Key = p.Key };
            Take(s, await FormAsync(p.Key, "/oauth/token", 30000, "grant_type", "authorization_code", "code", code, "redirect_uri", Return, "client_id", ClientId, "code_verifier", p.Proof));
            if (!s.Did.StartsWith("did:", StringComparison.Ordinal)) throw new OauthException(0, "sub", "sub");
            // the code served once: a network that fails here is tried again before giving up on a good sign-in
            for (int turn = 0; ; turn++)
            {
                try { s.Home = await HomeAsync(s.Did); break; }
                catch (Exception ex)
                {
                    if (turn < 2 && !(ex is OauthException && ((OauthException)ex).Code == "pds")) { await Task.Delay(1500); continue; }
                    try { await EndAsync(s); } catch (Exception) { }   // nothing is left open on the server
                    throw;
                }
            }
            return s;
        }

        private static void Take(Sessao s, JsonObject o)
        {
            string access = Str(o, "access_token"), refresh = Str(o, "refresh_token"), sub = Str(o, "sub");
            if (access.Length == 0 || refresh.Length == 0 || !string.Equals(Str(o, "token_type"), "DPoP", StringComparison.OrdinalIgnoreCase)) throw new OauthException(0, "token", "token");
            if (s.Did != null && sub != s.Did) throw new OauthException(0, "sub", "sub");
            IJsonValue v; double lasts = o.TryGetValue("expires_in", out v) && v.ValueType == JsonValueType.Number ? v.GetNumber() : 600;
            s.Access = access; s.Refresh = refresh; s.Did = sub; s.Until = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (long)lasts - 60;
        }

        // where the account lives, from the public directory; that server has to say that Bluesky's page may speak for it
        private static async Task<string> HomeAsync(string did)
        {
            Uri doc = did.StartsWith("did:web:", StringComparison.Ordinal) ? new Uri("https://" + did.Substring(8) + "/.well-known/did.json") : new Uri(Directory + did);
            JsonObject o = JsonObject.Parse(await SendAsync(null, HttpMethod.Get, doc, null, null)); string home = null; IJsonValue list;
            if (Str(o, "id") == did && o.TryGetValue("service", out list) && list.ValueType == JsonValueType.Array)
                foreach (IJsonValue v in list.GetArray())
                    if (v.ValueType == JsonValueType.Object && Str(v.GetObject(), "id").EndsWith("#atproto_pds", StringComparison.Ordinal)) { home = Str(v.GetObject(), "serviceEndpoint").TrimEnd('/'); break; }
            if (string.IsNullOrEmpty(home) || !Good(home)) throw new OauthException(0, "pds", "pds");
            JsonObject says = JsonObject.Parse(await SendAsync(null, HttpMethod.Get, new Uri(home + "/.well-known/oauth-protected-resource"), null, null));
            if (says.TryGetValue("authorization_servers", out list) && list.ValueType == JsonValueType.Array)
                foreach (IJsonValue v in list.GetArray()) if (v.ValueType == JsonValueType.String && v.GetString() == Server) return home;
            throw new OauthException(0, "pds", "pds");
        }
        private static bool Good(string home)
        {
#if TESTES
            return true;
#else
            return home.StartsWith("https://", StringComparison.Ordinal);
#endif
        }

        /// <summary>New tokens for the old ones, which stop counting at once: whoever calls keeps them before anything else.</summary>
        public static async Task RefreshAsync(Sessao s) { Take(s, await FormAsync(s.Key, "/oauth/token", 12000, "grant_type", "refresh_token", "refresh_token", s.Refresh, "client_id", ClientId)); }
        public static Task EndAsync(Sessao s) { return FormAsync(s.Key, "/oauth/revoke", 12000, "token", s.Refresh, "client_id", ClientId); }
    }
}

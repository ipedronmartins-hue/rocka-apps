using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;
using Windows.Web.Http;

namespace Rocka
{
    /// <summary>
    /// The person's Google account, one for all our apps: signed in once in any of them, there in the others (as Gram and Direct share theirs).
    /// Signed in as a TV signs in (OAuth 2.0 for limited-input devices): a QR code or a short code, accepted on another screen. No password and
    /// no browser cookie ever reach an app. The client is the person's own, made in their Google Cloud project, never another app's. It and the
    /// authorisation are kept in the folder only our apps see, encrypted for this phone's user. Signing out in one signs out of all.
    /// What this way of signing in allows is Google's list: YouTube, and in Drive only the files our apps put there. Gmail, Photos, Calendar
    /// and Contacts are not in it (developers.google.com/identity/protocols/oauth2/limited-input-device, "Allowed scopes").
    /// </summary>
    internal static class ContaGoogle
    {
        public const string YouTube = "https://www.googleapis.com/auth/youtube", Drive = "https://www.googleapis.com/auth/drive.file";
        private const string FileName = "google.partilha.bin", OldVault = "RockaTubo";
        private static readonly HttpClient Http = new HttpClient();
        private static readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);
        private static JsonObject _kept = new JsonObject();
        private static DateTimeOffset _keptFrom = DateTimeOffset.MinValue;
        private static string _access;
        private static DateTimeOffset _accessUntil;

        /// <summary>Why the last sign-in did not happen, in words that say what to do; null when nothing went wrong.</summary>
        public static string LastError;

        private static string Of(string name) { return _kept.GetNamedString(name, string.Empty); }

        // as it was at the last ReadAsync
        public static bool HasClient { get { return Of("id").Length > 0 && Of("secret").Length > 0; } }
        public static bool SignedIn { get { return HasClient && Of("refresh").Length > 0; } }
        public static bool Can(string scope) { return SignedIn && (" " + Of("scope") + " ").Contains(" " + scope + " "); }

        /// <summary>Changes with every sign-in, empty when out: how an app knows that what it keeps belongs to another account.</summary>
        public static string Which { get { return !SignedIn ? string.Empty : Of("which").Length > 0 ? Of("which") : "1"; } }

        private static StorageFolder Folder() { return ApplicationData.Current.GetPublisherCacheFolder("resumos"); }

        /// <summary>What the apps know now: another one may have signed in or out meanwhile. Called when a page opens and before each use.</summary>
        public static async Task ReadAsync()
        {
            await _one.WaitAsync();
            try { await ReadCoreAsync(); }
            finally { _one.Release(); }
        }

        private static async Task ReadCoreAsync()
        {
            StorageFile f = await Folder().TryGetItemAsync(FileName) as StorageFile;
            if (f == null && _keptFrom != DateTimeOffset.MinValue)
            {
                await Task.Delay(300);   // another app may be putting a new one in its place just now
                f = await Folder().TryGetItemAsync(FileName) as StorageFile;
            }
            if (f == null)
            {
                if (_keptFrom != DateTimeOffset.MinValue) { _kept = new JsonObject(); _keptFrom = DateTimeOffset.MinValue; _access = null; }
                await FromOldVaultAsync();
                return;
            }
            DateTimeOffset at = (await f.GetBasicPropertiesAsync()).DateModified;
            if (at == _keptFrom) return;
            JsonObject o;
            try
            {
                var clear = await new DataProtectionProvider().UnprotectAsync(await FileIO.ReadBufferAsync(f));
                if (!JsonObject.TryParse(CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, clear), out o)) return;
            }
            catch (Exception) { return; }   // being written, or not ours to open: what was known stays
            if (o.GetNamedString("refresh", string.Empty) != Of("refresh")) _access = null;
            _kept = o;
            _keptFrom = at;
        }

        // the Short kept the account only for itself, in its vault (up to 1.2): it goes to the shared place once
        private static async Task FromOldVaultAsync()
        {
            JsonObject o = new JsonObject();
            try
            {
                PasswordVault v = new PasswordVault();
                foreach (PasswordCredential c in v.FindAllByResource(OldVault))
                {
                    c.RetrievePassword();
                    string to = c.UserName == "clientId" ? "id" : c.UserName == "clientSecret" ? "secret" : c.UserName == "refresh" ? "refresh" : null;
                    if (to != null) o[to] = JsonValue.CreateStringValue(c.Password);
                }
                if (o.Count == 0) return;
                o["scope"] = JsonValue.CreateStringValue(YouTube);
                await WriteCoreAsync(o);
                foreach (PasswordCredential c in v.FindAllByResource(OldVault)) if (c.UserName == "clientId" || c.UserName == "clientSecret" || c.UserName == "refresh") v.Remove(c);
            }
            catch (Exception) { }   // no such vault: nobody signed in
        }

        private static async Task WriteCoreAsync(JsonObject o)
        {
            var locked = await new DataProtectionProvider("LOCAL=user").ProtectAsync(CryptographicBuffer.ConvertStringToBinary(o.Stringify(), BinaryStringEncoding.Utf8));
            StorageFolder dir = Folder();
            StorageFile tmp = await dir.CreateFileAsync("google.partilha." + Guid.NewGuid().ToString("N") + ".tmp", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBufferAsync(tmp, locked);
            await tmp.RenameAsync(FileName, NameCollisionOption.ReplaceExisting);
            _kept = o;
            _keptFrom = (await tmp.GetBasicPropertiesAsync()).DateModified;
        }

        private static async Task ChangeAsync(Action<JsonObject> change)
        {
            await _one.WaitAsync();
            try
            {
                await ReadCoreAsync();
                JsonObject o = JsonObject.Parse(_kept.Stringify());
                change(o);
                await WriteCoreAsync(o);
            }
            finally { _one.Release(); }
        }

        /// <summary>Out of the account in every app. The client stays, so coming back is only the QR.</summary>
        public static async Task SignOutAsync()
        {
            _access = null;
            await ChangeAsync(o => { o.Remove("refresh"); o.Remove("scope"); });
            await Formatos.ForgetAsync("tubo");   // its channels' videos, on the Cortana's page
        }

        public static Task SetClientAsync(string id, string secret)
        {
            return ChangeAsync(o => { o.Remove("refresh"); o.Remove("scope"); o["id"] = JsonValue.CreateStringValue(id.Trim()); o["secret"] = JsonValue.CreateStringValue(secret.Trim()); });
        }

        // what the old client was given is worth nothing to another
        public static Task ForgetClientAsync() { _access = null; return ChangeAsync(o => { o.Remove("id"); o.Remove("secret"); o.Remove("refresh"); o.Remove("scope"); }); }

        private static bool BadClient(string error) { return error == "invalid_client" || error == "deleted_client"; }

        /// <summary>Id and secret out of the file Google's console gives ("Download JSON"); null when it is another file.</summary>
        public static string[] ReadClient(string json)
        {
            JsonObject all;
            if (!JsonObject.TryParse(json, out all)) return null;
            foreach (string kind in new[] { "installed", "web" })
            {
                if (!all.ContainsKey(kind) || all[kind].ValueType != JsonValueType.Object) continue;
                JsonObject o = all[kind].GetObject();
                string id = o.GetNamedString("client_id", string.Empty), secret = o.GetNamedString("client_secret", string.Empty);
                if (id.Length > 0 && secret.Length > 0) return new[] { id, secret };
            }
            return null;
        }

        // Google's error words, turned into what to do
        private static string Explain(string error, string detail)
        {
            switch (error)
            {
                case "invalid_client":
                case "deleted_client":
                    return Lingua.T("A Google não reconhece o cliente. Confirma que o ficheiro é o certo e que o cliente é do tipo \"TVs and Limited Input devices\". Toca outra vez em entrar para o voltares a escolher.",
                        "Google does not know this client. Check that it is the right file and that the client is of the type \"TVs and Limited Input devices\". Touch sign in again to choose it again.");
                case "access_denied":
                    return Lingua.T("A Google recusou a entrada. O mais provável: o teu projeto está em \"Testing\" e o teu email não está na lista. Em Google Auth Platform > Audience, junta-o a \"Test users\" ou publica a app. Depois tenta de novo.",
                        "Google refused. Most likely your project is in \"Testing\" and your email is not on its list. In Google Auth Platform > Audience, add it to \"Test users\" or publish the app. Then try again.");
                case "invalid_grant":
                case "expired_token":
                    return Lingua.T("O código expirou ou já foi usado. Toca de novo em entrar para receberes outro.", "The code expired or was used already. Touch sign in again for a new one.");
                case "org_internal":
                    return Lingua.T("Este cliente só aceita contas da organização. Em Google Auth Platform > Audience, escolhe \"External\".", "This client only takes the organisation's accounts. In Google Auth Platform > Audience, choose \"External\".");
                case "admin_policy_enforced":
                    return Lingua.T("A conta Google tem uma regra do administrador que bloqueia esta app.", "An administrator's rule on this Google account blocks the app.");
                default:
                    return Lingua.T("A Google respondeu: ", "Google answered: ") + error + (string.IsNullOrEmpty(detail) ? string.Empty : " (" + detail + ")");
            }
        }

        private static async Task<JsonObject> PostAsync(string url, Dictionary<string, string> form)
        {
            using (HttpFormUrlEncodedContent body = new HttpFormUrlEncodedContent(form))
            using (HttpResponseMessage r = await Prazo.Within(Http.PostAsync(new Uri(url), body), 30))
            {
                JsonObject o;
                if (!JsonObject.TryParse(await r.Content.ReadAsStringAsync(), out o)) throw new InvalidOperationException(Lingua.T("A Google respondeu com algo inesperado (", "Google answered something unexpected (") + (int)r.StatusCode + ").");
                return o;
            }
        }

        /// <summary>The code to show and where to type it; then <see cref="WaitAsync"/> until the person accepts.</summary>
        public static async Task<JsonObject> StartAsync()
        {
            JsonObject o = null;
            // everything at once, so no other app has to ask again; YouTube alone when Google does not take Drive for this project
            foreach (string scope in new[] { YouTube + " " + Drive, YouTube })
            {
                o = await PostAsync("https://oauth2.googleapis.com/device/code", new Dictionary<string, string> { { "client_id", Of("id") }, { "scope", scope } });
                if (o.GetNamedString("error", string.Empty) != "invalid_scope") break;
            }
            string error = o.GetNamedString("error", string.Empty);
            if (BadClient(error)) await ForgetClientAsync();   // chosen again next time
            if (error.Length > 0) throw new InvalidOperationException(Explain(error, o.GetNamedString("error_description", string.Empty)));
            return o;
        }

        /// <summary>Asks, at the pace Google says, whether the code was accepted. True when signed in; false when refused or expired.</summary>
        public static async Task<bool> WaitAsync(JsonObject start, Func<bool> cancelled)
        {
            string device = start.GetNamedString("device_code", string.Empty);
            int every = Math.Max(5, (int)start.GetNamedNumber("interval", 5));
            DateTimeOffset until = DateTimeOffset.UtcNow.AddSeconds(start.GetNamedNumber("expires_in", 900));
            LastError = null;
            while (DateTimeOffset.UtcNow < until && !cancelled())
            {
                await Task.Delay(every * 1000);
                if (cancelled()) return false;
                JsonObject o;
                try
                {
                    o = await PostAsync("https://oauth2.googleapis.com/token", new Dictionary<string, string>
                    {
                        { "client_id", Of("id") }, { "client_secret", Of("secret") }, { "device_code", device }, { "grant_type", "urn:ietf:params:oauth:grant-type:device_code" }
                    });
                }
                catch (Exception ex)
                {
                    // the network drops while the person is busy on the other phone (screen off, Wi-Fi asleep): the code is still good, ask again
                    LastError = Falhas.Say(ex);
                    continue;
                }
                LastError = null;
                string error = o.GetNamedString("error", string.Empty);
                if (error == "authorization_pending") continue;
                if (error == "slow_down") { every += 5; continue; }
                if (BadClient(error)) await ForgetClientAsync();   // the secret is only looked at here: chosen again next time
                if (error.Length > 0) { LastError = Explain(error, o.GetNamedString("error_description", string.Empty)); return false; }
                string refresh = o.GetNamedString("refresh_token", string.Empty), scope = o.GetNamedString("scope", string.Empty);
                if (refresh.Length == 0) { LastError = Lingua.T("A Google aceitou, mas não deu uma entrada que dure. Tenta outra vez.", "Google accepted, but did not give a lasting sign-in. Try again."); return false; }
                await ChangeAsync(k => { k["refresh"] = JsonValue.CreateStringValue(refresh); k["scope"] = JsonValue.CreateStringValue(scope); k["which"] = JsonValue.CreateStringValue(Guid.NewGuid().ToString("N")); });
                Fresh(o);
                return true;
            }
            return false;
        }

        private static void Fresh(JsonObject o)
        {
            string got = o.GetNamedString("access_token", string.Empty);   // the system refuses null as the word for "not there"
            _access = got.Length > 0 ? got : null;
            _accessUntil = DateTimeOffset.UtcNow.AddSeconds(o.GetNamedNumber("expires_in", 3600) - 120);
        }

        /// <summary>The service refused the token before its time: the next <see cref="TokenAsync"/> asks for a new one.</summary>
        public static void Stale() { _access = null; }

        /// <summary>A valid access token, renewed when old; null when not signed in.</summary>
        public static async Task<string> TokenAsync()
        {
            await ReadAsync();
            if (!SignedIn) return null;
            if (_access != null && DateTimeOffset.UtcNow < _accessUntil) return _access;
            string refresh = Of("refresh");
            JsonObject o = await PostAsync("https://oauth2.googleapis.com/token", new Dictionary<string, string>
            {
                { "client_id", Of("id") }, { "client_secret", Of("secret") }, { "refresh_token", refresh }, { "grant_type", "refresh_token" }
            });
            string error = o.GetNamedString("error", string.Empty);
            if (error == "invalid_grant")
            {
                // ended at Google (after 7 days while the project is in testing, or revoked): out in every app, unless one has just signed in again
                await ReadAsync();
                if (Of("refresh") == refresh) { await SignOutAsync(); Passos.Session("tubo", "tubo.google", false); }
                return null;
            }
            if (BadClient(error)) await ForgetClientAsync();
            if (error.Length > 0) throw new InvalidOperationException(Explain(error, o.GetNamedString("error_description", string.Empty)));
            Fresh(o);
            return _access;
        }
    }
}

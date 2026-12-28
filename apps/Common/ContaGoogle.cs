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
    /// Signed in on Google's own page, in Metro, with the usual email and password (OAuth 2.0 for installed apps, with PKCE): Google sends the browser to an
    /// address of this phone, and Metro hands it to the app that asked. A client of the TV kind, from before, still works: signed in as a TV signs in (OAuth 2.0 for limited-input devices): a QR code or a short code, accepted on another screen. No password and
    /// no browser cookie ever reach an app. The client is the person's own, made in their Google Cloud project, never another app's. It and the
    /// authorisation are kept in the folder only our apps see, encrypted for this phone's user. Signing out in one signs out of all.
    /// What the TV way allows is Google's list: YouTube, and in Drive only the files our apps put there. Gmail, Photos, Calendar
    /// and Contacts are not in it (developers.google.com/identity/protocols/oauth2/limited-input-device, "Allowed scopes").
    /// </summary>
    internal static class ContaGoogle
    {
        public const string YouTube = "https://www.googleapis.com/auth/youtube", Drive = "https://www.googleapis.com/auth/drive.file", Mail = "https://mail.google.com/",
            DriveAll = "https://www.googleapis.com/auth/drive", Calendar = "https://www.googleapis.com/auth/calendar", Tasks = "https://www.googleapis.com/auth/tasks", Contacts = "https://www.googleapis.com/auth/contacts.readonly",
            PhotosSend = "https://www.googleapis.com/auth/photoslibrary.appendonly", PhotosSent = "https://www.googleapis.com/auth/photoslibrary.readonly.appcreateddata", PhotosPick = "https://www.googleapis.com/auth/photospicker.mediaitems.readonly";
        // Google does not let an installed app add permissions bit by bit, so its page is asked for the whole suite at once (docs/google-suite-plano.md).
        // "Drive" goes with "DriveAll": the versions of our apps from before only know that name
        private static readonly string[] Suite = { Mail, YouTube, Drive, DriveAll, Calendar, Tasks, Contacts, PhotosSend, PhotosSent, PhotosPick };
        /// <summary>What only a sign-in on Google's page gives; the TV way knows YouTube and Drive's own files.</summary>
        public static bool OnlyByPage(string scope) { return scope != null && scope != YouTube && scope != Drive; }
        /// <summary>Where Google sends the browser back to; Metro knows it (MainPage.TabState) and opens the app named in it.</summary>
        public const string Return = "http://127.0.0.1:53682/";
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
        /// <summary>The client signs in on a page (type "Desktop app"), and not with a code as a TV does.</summary>
        public static bool ByPage { get { return (HasClient && Of("page").Length > 0) || Waiting; } }
        // a client chosen while another is in use: it takes its place only once it has signed in
        private static bool Waiting { get { return Of("id2").Length > 0 && Of("secret2").Length > 0; } }
        private static string PageId { get { return Of(Waiting ? "id2" : "id"); } }
        private static string PageSecret { get { return Of(Waiting ? "secret2" : "secret"); } }
        /// <summary>The address of the account; empty when it came in the TV way.</summary>
        public static string Email { get { return SignedIn ? Of("email") : string.Empty; } }
        public static bool SignedIn { get { return HasClient && Of("refresh").Length > 0; } }
        public static bool Can(string scope) { return SignedIn && (Has(Of("scope"), scope) || (scope == Drive && Has(Of("scope"), DriveAll))); }
        private static bool Has(string all, string scope) { return (" " + all + " ").Contains(" " + scope + " "); }

        /// <summary>The person, by the number Google gives them: the same however many times they sign in, unlike <see cref="Which"/> in older versions. Empty when out.</summary>
        public static string Person { get { return !SignedIn ? string.Empty : Of("sub").Length > 0 && Of("subwhich") == Of("which") ? Of("sub") : Of("email").Length > 0 ? Of("email") : Which; } }

        /// <summary>Another for each account (the same person coming back finds the same), empty when out: how an app knows that what it keeps belongs to another account.</summary>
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
            await ChangeAsync(o => { o.Remove("refresh"); o.Remove("scope"); o.Remove("email"); });
            await Formatos.ForgetAsync("tubo");   // its channels' videos, on the Cortana's page
        }

        public static Task SetClientAsync(string id, string secret, bool page)
        {
            if (page && SignedIn) return ChangeAsync(o => { o["id2"] = JsonValue.CreateStringValue(id.Trim()); o["secret2"] = JsonValue.CreateStringValue(secret.Trim()); });
            return ChangeAsync(o => { o.Remove("refresh"); o.Remove("scope"); o.Remove("email"); o.Remove("page"); o.Remove("id2"); o.Remove("secret2"); if (page) o["page"] = JsonValue.CreateStringValue("1"); o["id"] = JsonValue.CreateStringValue(id.Trim()); o["secret"] = JsonValue.CreateStringValue(secret.Trim()); });
        }

        // what the old client was given is worth nothing to another
        private static Task ForgetClientAsync(string id)
        {
            if (Of("id2") == id) return ChangeAsync(o => { if (o.GetNamedString("id2", string.Empty) != id) return; o.Remove("id2"); o.Remove("secret2"); });
            if (Of("id") != id) return Task.FromResult(0);   // another has taken its place meanwhile
            _access = null; return ChangeAsync(o => { if (o.GetNamedString("id", string.Empty) != id) return; o.Remove("id"); o.Remove("secret"); o.Remove("refresh"); o.Remove("scope"); o.Remove("email"); o.Remove("page"); });
        }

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
                // only the kind that comes back to an address of this device says "http://localhost" in its file
                bool page = false; IJsonValue to;
                if (kind == "installed" && o.TryGetValue("redirect_uris", out to) && to.ValueType == JsonValueType.Array) foreach (IJsonValue v in to.GetArray()) page |= v.ValueType == JsonValueType.String && v.GetString().StartsWith("http://localhost", StringComparison.Ordinal);
                if (id.Length > 0 && secret.Length > 0) return new[] { id, secret, page ? "1" : string.Empty };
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
                    return Lingua.T("A Google não reconhece o cliente. Confirma que o ficheiro é o certo e que o cliente é do tipo \"Desktop app\". Toca outra vez em entrar para o voltares a escolher.",
                        "Google does not know this client. Check that it is the right file and that the client is of the type \"Desktop app\". Touch sign in again to choose it again.");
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

        // ---- on Google's page, in Metro ----

        private static string Web64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        private static string Chance() { byte[] b; CryptographicBuffer.CopyToByteArray(CryptographicBuffer.GenerateRandom(32), out b); return Web64(b); }

        /// <summary>The address of Google's page for this app ("rocka-gmail"). What proves that the answer is for this question waits in the app's own settings: the phone may close the app while the browser is in front.</summary>
        public static string PageAsk(string app)
        {
            string state = Chance(), proof = Chance(); byte[] hash;
            CryptographicBuffer.CopyToByteArray(Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm("SHA256").HashData(CryptographicBuffer.ConvertStringToBinary(proof, BinaryStringEncoding.Utf8)), out hash);
            ApplicationData.Current.LocalSettings.Values["google-volta"] = state + "|" + proof + "|" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + "|" + app;
            // everything at once, so no other app has to ask again
            return "https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent&client_id=" + Uri.EscapeDataString(PageId) + "&redirect_uri=" + Uri.EscapeDataString(Return + app)
                + "&scope=" + Uri.EscapeDataString("openid email " + string.Join(" ", Suite)) + "&state=" + state + "&code_challenge_method=S256&code_challenge=" + Web64(hash);
        }

        public static void PageForget() { ApplicationData.Current.LocalSettings.Values.Remove("google-volta"); }

        /// <summary>What Google's page answered. True when signed in; false, with LastError, when not. An answer nobody asked for is ignored (null).</summary>
        public static async Task<bool?> PageAnswerAsync(Uri answer)
        {
            Dictionary<string, string> q = new Dictionary<string, string>();
            foreach (string part in answer.Query.TrimStart('?').Split('&')) { int eq = part.IndexOf('='); if (eq > 0) q[part.Substring(0, eq)] = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' ')); }
            object kept; string state, code, error;
            string[] ask = ApplicationData.Current.LocalSettings.Values.TryGetValue("google-volta", out kept) ? (kept as string ?? string.Empty).Split('|') : new string[0];
            long at;
            if (ask.Length != 4 || !q.TryGetValue("state", out state) || state != ask[0] || !long.TryParse(ask[2], out at)) return null;
            PageForget();   // good for one answer
            LastError = null;
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - at > 1800) { LastError = Explain("expired_token", null); return false; }
            if (q.TryGetValue("error", out error)) { LastError = Explain(error, null); return false; }
            if (!q.TryGetValue("code", out code)) { LastError = Explain("invalid_grant", null); return false; }
            await ReadAsync();
            string id = PageId, secret = PageSecret;
            JsonObject o = await PostAsync("https://oauth2.googleapis.com/token", new Dictionary<string, string>
            {
                { "client_id", id }, { "client_secret", secret }, { "code", code }, { "code_verifier", ask[1] }, { "redirect_uri", Return + ask[3] }, { "grant_type", "authorization_code" }
            });
            error = o.GetNamedString("error", string.Empty);
            if (BadClient(error)) await ForgetClientAsync(id);
            if (error.Length > 0) { LastError = Explain(error, o.GetNamedString("error_description", string.Empty)); return false; }
            string refresh = o.GetNamedString("refresh_token", string.Empty), scope = o.GetNamedString("scope", string.Empty), email = Card(o.GetNamedString("id_token", string.Empty), "email"), sub = Card(o.GetNamedString("id_token", string.Empty), "sub");
            if (refresh.Length == 0 || email.Length == 0) { LastError = Lingua.T("A Google aceitou, mas não deu uma entrada que dure. Tenta outra vez.", "Google accepted, but did not give a lasting sign-in. Try again."); return false; }
            await ReadAsync();   // what is there now: another app may have signed in meanwhile
            // the number only counts with the "which" it was written with: an older version of our apps changes that one and leaves the number behind
            bool known = Of("sub").Length > 0 && Of("subwhich") == Of("which");
            bool same = known ? Of("sub") == sub : string.Equals(Of("email"), email, StringComparison.OrdinalIgnoreCase);
            // something left unticked this time would take from our other apps what they had
            if (SignedIn) foreach (string had in Suite) if (Has(Of("scope"), had) && !Has(scope, had) && !(had == Drive && Has(scope, DriveAll)))
            {
                LastError = Lingua.T("Desta vez ficou menos marcado do que antes, por isso mantive a entrada que já tinhas. Entra outra vez e deixa tudo marcado. Se queres mesmo tirar permissões, sai primeiro da conta.", "Fewer boxes were ticked than before, so the sign-in you had was kept. Sign in again and leave everything ticked. If you do want to remove permissions, sign out first.");
                return false;
            }
            string which = same && Of("which").Length > 0 ? Of("which") : Guid.NewGuid().ToString("N");   // the same person: what the apps keep is still theirs
            await ChangeAsync(k => { k["sub"] = JsonValue.CreateStringValue(sub); k["subwhich"] = JsonValue.CreateStringValue(which); k["id"] = JsonValue.CreateStringValue(id); k["secret"] = JsonValue.CreateStringValue(secret); k["page"] = JsonValue.CreateStringValue("1"); k.Remove("id2"); k.Remove("secret2"); k["refresh"] = JsonValue.CreateStringValue(refresh); k["scope"] = JsonValue.CreateStringValue(scope); k["email"] = JsonValue.CreateStringValue(email); k["which"] = JsonValue.CreateStringValue(which); });
            Fresh(o);
            return true;
        }

        // the address, or the account's own number, inside the card Google sends with the token, straight from its server
        private static string Card(string card, string what)
        {
            try
            {
                string b = card.Split('.')[1].Replace('-', '+').Replace('_', '/');
                byte[] raw = Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '='));
                return JsonObject.Parse(System.Text.Encoding.UTF8.GetString(raw, 0, raw.Length)).GetNamedString(what, string.Empty);
            }
            catch (Exception) { return string.Empty; }
        }

        // ---- as a TV ----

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
            if (BadClient(error)) await ForgetClientAsync(Of("id"));   // chosen again next time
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
                if (BadClient(error)) await ForgetClientAsync(Of("id"));   // the secret is only looked at here: chosen again next time
                if (error.Length > 0) { LastError = Explain(error, o.GetNamedString("error_description", string.Empty)); return false; }
                string refresh = o.GetNamedString("refresh_token", string.Empty), scope = o.GetNamedString("scope", string.Empty);
                if (refresh.Length == 0) { LastError = Lingua.T("A Google aceitou, mas não deu uma entrada que dure. Tenta outra vez.", "Google accepted, but did not give a lasting sign-in. Try again."); return false; }
                await ChangeAsync(k => { k["refresh"] = JsonValue.CreateStringValue(refresh); k["scope"] = JsonValue.CreateStringValue(scope); k.Remove("sub"); k["which"] = JsonValue.CreateStringValue(Guid.NewGuid().ToString("N")); });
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
            string refresh = Of("refresh"), client = Of("id");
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
            if (BadClient(error)) await ForgetClientAsync(client);
            if (error.Length > 0) throw new InvalidOperationException(Explain(error, o.GetNamedString("error_description", string.Empty)));
            if (Of("refresh") != refresh) return await TokenAsync();   // another account came in meanwhile: this token is of the one before
            Fresh(o);
            return _access;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Web.Http;

namespace Tubo
{
    /// <summary>
    /// The person's own Google account, signed in as a TV signs in (OAuth 2.0 for limited-input devices): the phone shows a short code,
    /// the person accepts it at google.com/device on any screen, and Google hands this app a token that renews itself. No password and
    /// no browser cookie ever reach the app. The client (id and secret) is the person's own, made in their Google Cloud project; it and
    /// the tokens live only in the phone's vault.
    /// </summary>
    internal static class GoogleAuth
    {
        private const string Vault = "RockaTubo";
        private const string Scope = "https://www.googleapis.com/auth/youtube";
        private static readonly HttpClient Http = new HttpClient();
        private static string _access;
        private static DateTimeOffset _accessUntil;

        private static string Get(string name)
        {
            try { PasswordCredential c = new PasswordVault().Retrieve(Vault, name); c.RetrievePassword(); return c.Password; }
            catch (Exception) { return null; }
        }

        private static void Set(string name, string value)
        {
            PasswordVault vault = new PasswordVault();
            try { vault.Remove(vault.Retrieve(Vault, name)); } catch (Exception) { }
            if (!string.IsNullOrWhiteSpace(value)) vault.Add(new PasswordCredential(Vault, name, value.Trim()));
        }

        public static string ClientId { get { return Get("clientId"); } set { Set("clientId", value); } }
        public static string ClientSecret { get { return Get("clientSecret"); } set { Set("clientSecret", value); } }
        public static bool HasClient { get { return !string.IsNullOrEmpty(ClientId) && !string.IsNullOrEmpty(ClientSecret); } }
        public static bool SignedIn { get { return !string.IsNullOrEmpty(Get("refresh")); } }

        public static void SignOut() { Set("refresh", null); _access = null; }

        /// <summary>Why the last sign-in did not happen, in words that say what to do; null when nothing went wrong.</summary>
        public static string LastError;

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

        public static void ForgetClient() { ClientId = null; ClientSecret = null; }

        // Google's error words, turned into what to do (developers.google.com/identity/protocols/oauth2/limited-input-device)
        private static string Explain(string error, string detail)
        {
            switch (error)
            {
                case "invalid_client":
                    return "A Google não reconhece o cliente. Confirma que copiaste o ID e o segredo certos e que o cliente é do tipo \"TVs and Limited Input devices\" (TV e dispositivos de entrada limitada). Toca outra vez em \"entrar com QR\" para os voltar a escrever.";
                case "access_denied":
                    return "A Google recusou a entrada. O mais provável: a app está em \"Testing\" e o teu email não está na lista de utilizadores de teste. Em Google Auth Platform > Audience, junta o teu email a \"Test users\" (ou publica a app). Depois tenta de novo.";
                case "invalid_grant":
                    return "O código expirou ou já foi usado. Toca de novo em \"entrar com QR\" para receber um código novo.";
                case "org_internal":
                    return "Este cliente só aceita contas da organização. Em Google Auth Platform > Audience, escolhe \"External\".";
                case "admin_policy_enforced":
                    return "A conta Google tem uma regra do administrador que bloqueia esta app.";
                case "invalid_scope":
                    return "A Google não aceitou a permissão do YouTube. Confirma que a \"YouTube Data API v3\" está ativada no projeto.";
                default:
                    return "A Google respondeu: " + error + (string.IsNullOrEmpty(detail) ? string.Empty : " (" + detail + ")");
            }
        }

        private static async Task<JsonObject> PostAsync(string url, Dictionary<string, string> form)
        {
            using (HttpFormUrlEncodedContent body = new HttpFormUrlEncodedContent(form))
            using (HttpResponseMessage r = await Rocka.Prazo.Within(Http.PostAsync(new Uri(url), body), 30))
            {
                JsonObject o;
                if (!JsonObject.TryParse(await r.Content.ReadAsStringAsync(), out o)) throw new ApiException("A Google respondeu com algo inesperado (" + (int)r.StatusCode + ").");
                return o;
            }
        }

        /// <summary>The code to show and where to type it; then <see cref="WaitAsync"/> until the person accepts.</summary>
        public static async Task<JsonObject> StartAsync()
        {
            JsonObject o = await PostAsync("https://oauth2.googleapis.com/device/code", new Dictionary<string, string> { { "client_id", ClientId }, { "scope", Scope } });
            if (o.ContainsKey("error")) throw new ApiException(Explain(o.GetNamedString("error", string.Empty), o.GetNamedString("error_description", string.Empty)));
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
                JsonObject o;
                try
                {
                    o = await PostAsync("https://oauth2.googleapis.com/token", new Dictionary<string, string>
                    {
                        { "client_id", ClientId }, { "client_secret", ClientSecret }, { "device_code", device },
                        { "grant_type", "urn:ietf:params:oauth:grant-type:device_code" }
                    });
                }
                catch (Exception ex)
                {
                    // the network drops while the person is busy on the other phone (screen off, Wi-Fi asleep): the code is still good, ask again
                    LastError = Rocka.Falhas.Say(ex);
                    continue;
                }
                LastError = null;
                string error = o.GetNamedString("error", string.Empty);
                if (error == "authorization_pending") continue;
                if (error == "slow_down") { every += 5; continue; }
                if (error.Length > 0) { LastError = Explain(error, o.GetNamedString("error_description", string.Empty)); return false; }
                Keep(o);
                return true;
            }
            return false;
        }

        private static void Keep(JsonObject o)
        {
            _access = o.GetNamedString("access_token", null);
            _accessUntil = DateTimeOffset.UtcNow.AddSeconds(o.GetNamedNumber("expires_in", 3600) - 120);
            string refresh = o.GetNamedString("refresh_token", string.Empty);
            if (refresh.Length > 0) Set("refresh", refresh);
        }

        /// <summary>A valid access token, renewed when old; null when not signed in.</summary>
        public static async Task<string> TokenAsync()
        {
            if (_access != null && DateTimeOffset.UtcNow < _accessUntil) return _access;
            string refresh = Get("refresh");
            if (string.IsNullOrEmpty(refresh) || !HasClient) return null;
            JsonObject o = await PostAsync("https://oauth2.googleapis.com/token", new Dictionary<string, string>
            {
                { "client_id", ClientId }, { "client_secret", ClientSecret }, { "refresh_token", refresh }, { "grant_type", "refresh_token" }
            });
            if (o.ContainsKey("error"))
            {
                if (o.GetNamedString("error", string.Empty) == "invalid_grant")
                {
                    SignOut();   // ended at Google (after 7 days while the project is in testing, or revoked): signed out here too
                    Rocka.Passos.Session("tubo", "tubo.google", false);
                }
                return null;
            }
            Keep(o);
            return _access;
        }
    }
}

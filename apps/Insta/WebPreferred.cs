using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    // Our addition to the Insta10 client. When the app login answers with a Bloks two-step prompt (a code sent by WhatsApp or SMS that
    // the mobile endpoint cannot take), this signs in through the website login instead, whose two-step answer carries an identifier the
    // existing CompleteTwoFactorAsync can finish with a typed code. One attempt per call; the caller decides when to make it.
    public sealed partial class InstagramProbeClient
    {
        public async Task<InstagramLoginResult> LoginViaWebForTwoFactorAsync(string username, string password)
        {
            InstagramLoginResult result = await LoginViaWebAsync(username, password);
            _caa2SvEntryContext = null;
            _pendingTwoFactorFromCaa = false;
            _pendingTwoFactorFromWeb = result.UsedWebFallback && result.State == InstagramLoginState.TwoFactorRequired;
            if (result.State == InstagramLoginState.TwoFactorRequired)
            {
                _pendingUsername = username;
                _pendingTwoFactorIdentifier = result.TwoFactorIdentifier;
                _pendingVerificationMethod = result.TotpEnabled ? "3" :
                    (result.SmsEnabled ? "1" :
                    (result.WhatsappEnabled ? "4" :
                    (result.BackupCodesAvailable ? "2" : "3")));
                _pendingPassword = password;
                _loginAttemptCount++;
            }
            return result;
        }

        // which login opened the pending two-step: shown when a code is refused, so a report says which path failed
        public string TwoFactorPath
        {
            get { return _pendingTwoFactorFromWeb ? "site" : (_pendingTwoFactorFromCaa ? "caa" : "app"); }
        }

        // Asks for a new code on the pending login, on the path that opened it. The answer can carry a new identifier, and the new code
        // only matches that one. Returns null when the server accepted, otherwise the reason.
        public async Task<string> RequestNewTwoFactorCodeAsync()
        {
            if (string.IsNullOrWhiteSpace(_pendingUsername) || string.IsNullOrWhiteSpace(_pendingTwoFactorIdentifier))
                return "Já não há um início de sessão pendente.";

            uint status;
            string body;
            if (_pendingTwoFactorFromWeb)
            {
                var csrf = await EnsureWebCsrfTokenAsync();
                var form = new Dictionary<string, string>
                {
                    ["username"] = _pendingUsername,
                    ["identifier"] = _pendingTwoFactorIdentifier
                };
                var outcome = new InstagramLoginResult();
                body = await PostWebTwoFactorAsync("api/v1/web/accounts/send_two_factor_login_sms/", form, csrf, outcome);
                if (outcome.StatusCode == 404)
                    body = await PostWebTwoFactorAsync("accounts/send_two_factor_login_sms/", form, csrf, outcome);
                status = outcome.StatusCode;
            }
            else
            {
                var data = new Dictionary<string, object>
                {
                    ["username"] = _pendingUsername,
                    ["two_factor_identifier"] = _pendingTwoFactorIdentifier,
                    ["verification_method"] = _pendingVerificationMethod,
                    ["phone_id"] = _identity.PhoneId,
                    ["guid"] = _identity.DeviceGuid,
                    ["device_id"] = _identity.AndroidId,
                    ["_csrftoken"] = GetCookieValue("csrftoken"),
                    ["waterfall_id"] = Guid.NewGuid().ToString()
                };
                var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/accounts/send_two_factor_login_sms/"));
                request.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["signed_body"] = "SIGNATURE." + BuildJson(data).Stringify()
                });
                using (request)
                using (var response = await SendPacedAsync(_http, request, HttpCompletionOption.ResponseContentRead))
                {
                    body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                    status = (uint)response.StatusCode;
                }
            }

            JsonObject json;
            bool parsed = JsonObject.TryParse(body ?? string.Empty, out json);
            if (parsed)
            {
                var identifier = FindScalarStringRecursive(json, "two_factor_identifier");
                if (!string.IsNullOrWhiteSpace(identifier)) _pendingTwoFactorIdentifier = identifier;
            }
            if (status >= 200 && status < 300) return null;
            var message = parsed ? GetString(json, "message") : null;
            return "HTTP " + status + (string.IsNullOrWhiteSpace(message) ? string.Empty : ": " + message);
        }
    }
}

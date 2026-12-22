using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.59 — o segundo caminho de login: o do próprio site.
    ///
    /// POR QUE ELE EXISTE
    ///
    /// O endpoint móvel clássico (`api/v1/accounts/login/`) deixou de atender
    /// uma parte das contas. As criadas recentemente são as mais afetadas: o
    /// Instagram as move para o fluxo CAA/Bloks do aplicativo oficial e, no
    /// endpoint clássico, sobra uma resposta que engana — quase sempre
    /// `bad_password` com a senha CERTA. Foi esse o relato que abriu esta
    /// fase: "conta nova não entra, e a senha está certa".
    ///
    /// O fluxo CAA depende de atestação do Android Keystore e de um contexto
    /// emitido pelo servidor para o aplicativo oficial. Não existe caminho
    /// honesto para reproduzi-lo aqui, e o projeto já registrou isso na 5.57.
    ///
    /// O que existe e funciona é o login do site: `www.instagram.com`, o mesmo
    /// que o navegador do Lumia faria. Ele devolve `sessionid` e `ds_user_id`
    /// de verdade, e a API móvel aceita essa sessão — é o mesmo par que o
    /// aplicativo passa a usar depois.
    ///
    /// O QUE ISTO NÃO É
    ///
    /// Não contorna verificação nenhuma. 2FA e checkpoint continuam sendo
    /// pedidos pelo servidor e apresentados ao usuário do mesmo jeito; o que
    /// muda é o endereço que recebe a senha. A senha continua saindo por HTTPS
    /// e não é gravada em lugar nenhum.
    ///
    /// DETALHE DE IMPLEMENTAÇÃO
    ///
    /// O `HttpClient` do site é separado do móvel de propósito: os dois
    /// declaram `User-Agent` e `X-IG-App-ID` diferentes, e misturar cabeçalho
    /// padrão de um no outro produz requisição com dois valores para a mesma
    /// chave. Os dois compartilham o MESMO `HttpBaseProtocolFilter`, então o
    /// pote de cookies é único — é assim que a sessão obtida no site passa a
    /// valer para `i.instagram.com` sem nenhuma cópia manual.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        // App ID público do site. Diferente do móvel (`_profile.AppId`).
        private const string WebAppId = "936619743392459";

        private const string WebUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        private HttpClient _webHttp;

        private HttpClient WebHttp
        {
            get
            {
                if (_webHttp == null) _webHttp = new HttpClient(_filter);
                return _webHttp;
            }
        }

        /// <summary>
        /// Envia usuário e senha para o login do site e, quando o Instagram
        /// aceita, adota a sessão resultante no cliente móvel.
        /// </summary>
        public async Task<InstagramLoginResult> LoginViaWebAsync(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username)) throw new ArgumentException("Informe o usuário.", nameof(username));
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Informe a senha.", nameof(password));

            var stopwatch = Stopwatch.StartNew();
            var result = new InstagramLoginResult
            {
                Username = username.Trim(),
                UsedWebFallback = true,
                WebFallbackTried = true
            };

            var csrf = await EnsureWebCsrfTokenAsync();
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

            // Formato do próprio formulário do site quando a chave pública não
            // está disponível para o navegador. A versão 0 significa "sem
            // camada extra": a proteção é o HTTPS, exatamente como no site.
            var form = new Dictionary<string, string>
            {
                ["enc_password"] = "#PWD_INSTAGRAM_BROWSER:0:" + timestamp + ":" + password,
                ["username"] = result.Username,
                ["queryParams"] = "{}",
                ["optIntoOneTap"] = "false",
                ["trustedDeviceRecords"] = "{}"
            };

            var request = CreateWebRequest(HttpMethod.Post,
                new Uri(WebRoot, "api/v1/web/accounts/login/ajax/"), csrf);
            request.Content = new HttpFormUrlEncodedContent(form);

            using (request)
            using (var response = await SendPacedAsync(WebHttp, request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                stopwatch.Stop();
                UpdateDynamicHeaders(response);
                if ((uint)response.StatusCode != 429) _pacer.ForgetLastRejection();
                ParseWebLoginResponse(result, (uint)response.StatusCode, body);
            }

            result.Elapsed = stopwatch.Elapsed;
            if (result.State == InstagramLoginState.Success)
                return await AdoptWebSessionAsync(result);
            return result;
        }

        /// <summary>
        /// Conclui o 2FA quando ele foi aberto pelo login do site. O
        /// identificador emitido lá não vale no endpoint móvel.
        /// </summary>
        public async Task<InstagramLoginResult> CompleteWebTwoFactorAsync(
            string verificationCode, bool trustThisDevice)
        {
            if (string.IsNullOrWhiteSpace(_pendingUsername) || string.IsNullOrWhiteSpace(_pendingTwoFactorIdentifier))
                throw new InvalidOperationException("Não existe um login 2FA pendente nesta execução.");

            var stopwatch = Stopwatch.StartNew();
            var result = new InstagramLoginResult
            {
                Username = _pendingUsername,
                UsedWebFallback = true,
                WebFallbackTried = true
            };

            var csrf = await EnsureWebCsrfTokenAsync();
            var form = new Dictionary<string, string>
            {
                ["username"] = _pendingUsername,
                ["verificationCode"] = NormalizeVerificationCode(verificationCode),
                ["identifier"] = _pendingTwoFactorIdentifier,
                ["queryParams"] = "{}",
                ["trust_signal"] = trustThisDevice ? "true" : "false"
            };

            var body = await PostWebTwoFactorAsync("api/v1/web/accounts/login/ajax/two_factor/", form, csrf, result);

            // O caminho antigo continua respondendo para parte das contas.
            if (result.StatusCode == 404)
                body = await PostWebTwoFactorAsync("accounts/login/ajax/two_factor/", form, csrf, result);

            stopwatch.Stop();
            ParseWebLoginResponse(result, result.StatusCode, body);
            result.Elapsed = stopwatch.Elapsed;

            if (result.State == InstagramLoginState.Success)
                return await AdoptWebSessionAsync(result);
            return result;
        }

        private async Task<string> PostWebTwoFactorAsync(
            string path, IDictionary<string, string> form, string csrf, InstagramLoginResult result)
        {
            var request = CreateWebRequest(HttpMethod.Post, new Uri(WebRoot, path), csrf);
            request.Content = new HttpFormUrlEncodedContent(form);
            using (request)
            using (var response = await SendPacedAsync(WebHttp, request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                if ((uint)response.StatusCode != 429) _pacer.ForgetLastRejection();
                result.StatusCode = (uint)response.StatusCode;
                return body;
            }
        }

        /// <summary>
        /// O site exige o `csrftoken` no cabeçalho. Ele chega como cookie; se
        /// ainda não existir, uma consulta leve ao próprio site o emite.
        /// </summary>
        private async Task<string> EnsureWebCsrfTokenAsync()
        {
            // Lido SÓ do domínio do site. O `i.instagram.com` também emite um
            // `csrftoken`, e mandar o token de um domínio no cabeçalho enquanto
            // o navegador manda o cookie do outro é o jeito mais fácil de
            // levar 403 sem entender por quê.
            var existente = GetWebCookieValue("csrftoken");
            if (!string.IsNullOrWhiteSpace(existente)) return existente;

            // Só os cabeçalhos interessam aqui — a página inteira do login
            // custaria centenas de KB num aparelho que pode estar em 3G.
            foreach (var caminho in new[] { "data/shared_data/", "accounts/login/" })
            {
                try
                {
                    var request = CreateWebRequest(HttpMethod.Get, new Uri(WebRoot, caminho), null);
                    using (request)
                    using (await SendPacedAsync(WebHttp, request, HttpCompletionOption.ResponseHeadersRead))
                    {
                    }
                }
                catch
                {
                    // Sem token o POST ainda pode passar; quem decide é a
                    // resposta do login, não esta chamada.
                }

                existente = GetWebCookieValue("csrftoken");
                if (!string.IsNullOrWhiteSpace(existente)) return existente;
            }
            return string.Empty;
        }

        /// <summary>
        /// O `Accept-Language` no formato que um navegador manda: a língua da
        /// pessoa primeiro, com peso, e inglês no fim. Vem do mesmo locale que
        /// o cliente móvel declara, para os dois não se contradizerem.
        /// </summary>
        private string BuildWebAcceptLanguage()
        {
            var tag = (_profile.Locale ?? "en_US").Replace('_', '-');
            var idioma = tag.Split('-')[0];
            if (tag.Equals("en-US", StringComparison.OrdinalIgnoreCase)) return "en-US,en;q=0.9";
            return tag + "," + idioma + ";q=0.9,en-US;q=0.8,en;q=0.7";
        }

        private string GetWebCookieValue(string name)
        {
            foreach (var cookie in _filter.CookieManager.GetCookies(WebRoot))
            {
                if (string.Equals(cookie.Name, name, StringComparison.OrdinalIgnoreCase))
                    return cookie.Value;
            }
            return string.Empty;
        }

        private HttpRequestMessage CreateWebRequest(HttpMethod method, Uri uri, string csrfToken)
        {
            var request = new HttpRequestMessage(method, uri);
            request.Headers.TryAppendWithoutValidation("User-Agent", WebUserAgent);
            request.Headers.TryAppendWithoutValidation("Accept", "*/*");
            // Fase 5.61 — era literal em pt-BR. O `auth_platform` (5.60) ainda
            // usa este caminho, e um navegador que declara português para um
            // usuário alemão contradiz o resto da sessão. Ver DeviceLocale.cs.
            request.Headers.TryAppendWithoutValidation("Accept-Language", BuildWebAcceptLanguage());
            request.Headers.TryAppendWithoutValidation("Referer", "https://www.instagram.com/accounts/login/");
            request.Headers.TryAppendWithoutValidation("x-ig-app-id", WebAppId);

            if (string.Equals(method.Method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.TryAppendWithoutValidation("Origin", "https://www.instagram.com");
                request.Headers.TryAppendWithoutValidation("X-Requested-With", "XMLHttpRequest");
                request.Headers.TryAppendWithoutValidation("X-Instagram-AJAX", "1");
            }
            if (!string.IsNullOrWhiteSpace(csrfToken))
                request.Headers.TryAppendWithoutValidation("X-CSRFToken", csrfToken);
            return request;
        }

        private void ParseWebLoginResponse(InstagramLoginResult result, uint statusCode, string body)
        {
            result.StatusCode = statusCode;

            JsonObject json;
            if (!JsonObject.TryParse(body ?? string.Empty, out json))
            {
                result.State = InstagramLoginState.Failed;
                result.Message = statusCode == 429
                    ? "O Instagram pediu para aguardar antes de tentar de novo."
                    : "O login do site respondeu com uma página, não com dados.";
                if (statusCode == 429) result.State = InstagramLoginState.RateLimited;
                return;
            }

            result.Message = GetString(json, "message");
            result.ErrorType = GetString(json, "error_type");

            if (GetBool(json, "authenticated"))
            {
                result.State = InstagramLoginState.Success;
                result.UserId = GetScalarString(json, "userId", GetWebCookieValue("ds_user_id"));
                return;
            }

            if (GetBool(json, "two_factor_required"))
            {
                var info = GetObject(json, "two_factor_info") ?? FindObjectRecursive(json, "two_factor_info");
                result.State = InstagramLoginState.TwoFactorRequired;
                result.TwoFactorIdentifier = GetScalarString(info, "two_factor_identifier");
                if (string.IsNullOrWhiteSpace(result.TwoFactorIdentifier))
                    result.TwoFactorIdentifier = FindScalarStringRecursive(json, "two_factor_identifier");
                result.TotpEnabled = GetBool(info, "totp_two_factor_on");
                result.SmsEnabled = GetBool(info, "sms_two_factor_on");
                result.WhatsappEnabled = GetBool(info, "whatsapp_two_factor_on") ||
                                         GetBool(info, "is_whatsapp_two_factor_enabled");
                result.BackupCodesAvailable = GetBool(info, "has_backup_codes") ||
                                              ContainsRecursive(info, "backup_codes");
                result.ObfuscatedPhoneNumber = GetScalarString(info, "obfuscated_phone_number");
                result.ObfuscatedEmail = GetScalarString(info, "obfuscated_email");
                result.Username = GetScalarString(info, "username", result.Username);
                result.Message = "O Instagram pediu o código de verificação em duas etapas.";
                return;
            }

            var checkpoint = GetScalarString(json, "checkpoint_url");
            if (string.IsNullOrWhiteSpace(checkpoint))
                checkpoint = FindScalarStringRecursive(json, "checkpoint_url");
            if (!string.IsNullOrWhiteSpace(checkpoint) ||
                string.Equals(result.Message, "checkpoint_required", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(result.Message, "challenge_required", StringComparison.OrdinalIgnoreCase))
            {
                result.State = InstagramLoginState.ChallengeRequired;
                result.ChallengePath = checkpoint;
                // O checkpoint aberto pelo site é uma tela do site. Tentar
                // concluí-lo pelo caminho clássico da API é o erro que a 5.59
                // está corrigindo.
                result.RequiresExternalFlow = true;
                result.Message = "O Instagram pediu uma confirmação de segurança na página oficial. " +
                                 "Conclua lá e volte para retomar o mesmo login.";
                return;
            }

            var texto = ((result.ErrorType ?? string.Empty) + " " + (result.Message ?? string.Empty)).ToLowerInvariant();
            if (GetBool(json, "spam") || statusCode == 429 ||
                texto.Contains("please wait") || texto.Contains("aguarde alguns"))
            {
                result.State = InstagramLoginState.RateLimited;
                if (string.IsNullOrWhiteSpace(result.Message))
                    result.Message = "O Instagram pediu para aguardar antes de tentar de novo.";
                return;
            }

            // `user:false` é a resposta do site para um nome que não existe.
            if (json.ContainsKey("user") && !GetBool(json, "user"))
            {
                result.State = InstagramLoginState.InvalidUser;
                if (string.IsNullOrWhiteSpace(result.Message))
                    result.Message = "O Instagram não encontrou uma conta com esse nome de usuário.";
                return;
            }

            if (json.ContainsKey("authenticated"))
            {
                result.State = InstagramLoginState.BadPassword;
                if (string.IsNullOrWhiteSpace(result.Message))
                    result.Message = "O Instagram recusou a senha também no login do site.";
                return;
            }

            result.State = InstagramLoginState.Failed;
            if (string.IsNullOrWhiteSpace(result.Message))
                result.Message = "O login do site não concluiu e não informou o motivo.";
        }

        /// <summary>
        /// Passa a sessão criada no site para o cliente móvel e confirma que a
        /// API do aplicativo a aceita. Sem essa confirmação o usuário entraria
        /// numa tela que falharia na primeira requisição do Feed.
        /// </summary>
        private async Task<InstagramLoginResult> AdoptWebSessionAsync(InstagramLoginResult result)
        {
            // O cookie que interessa é o que o site acabou de emitir; um
            // `sessionid` antigo em `i.instagram.com` não serve aqui.
            var sessionId = GetWebCookieValue("sessionid");
            if (string.IsNullOrWhiteSpace(sessionId)) sessionId = GetCookieValue("sessionid");

            var userId = result.UserId;
            if (string.IsNullOrWhiteSpace(userId)) userId = GetWebCookieValue("ds_user_id");
            if (string.IsNullOrWhiteSpace(userId)) userId = GetCookieValue("ds_user_id");

            if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(userId))
            {
                result.State = InstagramLoginState.Failed;
                result.Message = "O Instagram aceitou o login, mas não devolveu a sessão para o aplicativo.";
                return result;
            }

            var autorizacaoAnterior = _authorization;
            var usuarioAnterior = _userId;

            _userId = userId;
            _authorization = BuildBearerFromWebSession(userId, sessionId);

            // Duas tentativas: com o cabeçalho `Authorization` (o que o
            // aplicativo Android usa hoje) e, se ele não for aceito, só com o
            // cookie — que é como o site conversa com a mesma API.
            if (!await ConfirmMobileSessionAsync(result))
            {
                var notaComCabecalho = _lastConfirmNote;
                _authorization = null;
                if (!await ConfirmMobileSessionAsync(result))
                {
                    _authorization = autorizacaoAnterior;
                    _userId = usuarioAnterior;
                    // the web session is valid: kept (in memory, this run) so that another way of using it can be tried without a new code
                    _webKeptUser = result.Username;
                    _webKeptUserId = userId;
                    _webKeptSession = sessionId;
                    result.State = InstagramLoginState.Failed;
                    result.Message = "O login do site foi aceito, mas a API do aplicativo recusou essa sessão. [com cabeçalho: " + notaComCabecalho + "; só cookie: " + _lastConfirmNote + "]";
                    return result;
                }
            }

            result.State = InstagramLoginState.Success;
            result.UserId = _userId;
            result.Session = CaptureSession(result.Username, result.UserId);
            result.Message = "Sessão obtida pelo login do site.";
            ClearPendingLoginState();
            return result;
        }

        private string _lastConfirmNote = string.Empty;
        private string _webKeptUser, _webKeptUserId, _webKeptSession;

        public bool HasKeptWebSession { get { return !string.IsNullOrWhiteSpace(_webKeptSession); } }

        // another go at the kept web session: no new login and no new code
        public async Task<InstagramLoginResult> RetryKeptWebSessionAsync()
        {
            var result = new InstagramLoginResult { Username = _webKeptUser, UserId = _webKeptUserId, UsedWebFallback = true, WebFallbackTried = true, State = InstagramLoginState.Success };
            return await AdoptWebSessionAsync(result);
        }

        private async Task<bool> ConfirmMobileSessionAsync(InstagramLoginResult result)
        {
            _lastConfirmNote = "sem resposta";
            try
            {
                var request = CreateRequest(HttpMethod.Get,
                    new Uri(ApiRoot, "api/v1/accounts/current_user/?edit=true"));
                using (request)
                using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
                {
                    var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                    UpdateDynamicHeaders(response);
                    // what the server said, without anything private: the status and its own message and error type
                    JsonObject said;
                    string how = string.Empty;
                    if (JsonObject.TryParse(body ?? string.Empty, out said))
                        how = (GetString(said, "error_type") + " " + GetString(said, "message") + " " + GetString(said, "status")).Trim();
                    _lastConfirmNote = "HTTP " + (uint)response.StatusCode + (how.Length > 0 ? " " + how : string.Empty);
                    if ((uint)response.StatusCode < 200 || (uint)response.StatusCode >= 300) return false;

                    JsonObject root;
                    if (!JsonObject.TryParse(body ?? string.Empty, out root)) return false;
                    var user = GetObject(root, "user") ?? GetObject(root, "logged_in_user");
                    if (user == null) { _lastConfirmNote += " sem utilizador na resposta"; return false; }

                    result.Username = GetScalarString(user, "username", result.Username);
                    var pk = GetScalarString(user, "pk", _userId);
                    if (!string.IsNullOrWhiteSpace(pk)) _userId = pk;
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// O cabeçalho `Authorization` do cliente Android é o par
        /// `ds_user_id`/`sessionid` em Base64, prefixado por `IGT:2:`. É o
        /// mesmo par que o site acabou de emitir.
        /// </summary>
        private static string BuildBearerFromWebSession(string userId, string sessionId)
        {
            var payload = new JsonObject();
            payload["ds_user_id"] = JsonValue.CreateStringValue(userId);
            payload["sessionid"] = JsonValue.CreateStringValue(sessionId);
            payload["should_use_header_over_cookies"] = JsonValue.CreateBooleanValue(true);
            var bytes = Encoding.UTF8.GetBytes(payload.Stringify());
            return "Bearer IGT:2:" + Convert.ToBase64String(bytes);
        }
    }
}

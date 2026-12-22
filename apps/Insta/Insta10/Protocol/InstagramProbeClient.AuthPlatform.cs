using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.60 — confirmação por código da plataforma de autenticação nova,
    /// DENTRO do aplicativo.
    ///
    /// DE ONDE VEIO ISTO
    ///
    /// Parte das contas passou a receber, no lugar do checkpoint clássico, a
    /// tela `instagram.com/auth_platform/codeentry/?apc=...` — "Verifique seu
    /// email". Ela não responde no caminho `api/v1/challenge/...`, e até a
    /// 5.59.1 a única saída do aplicativo era mandar a pessoa para o navegador.
    ///
    /// A captura de rede de uma confirmação real mostrou o que a página faz:
    ///
    ///   POST https://www.instagram.com/api/graphql
    ///   fb_api_req_friendly_name = useAuthPlatformSubmitCodeMutation
    ///   doc_id                   = 25017097917894476
    ///   variables = {"input":{"actor_id":"0","client_mutation_id":"1",
    ///                         "code":"<6 dígitos>",
    ///                         "encrypted_ap_context":"<o apc da URL>"}}
    ///
    /// E a linha do tempo da captura mostrou o essencial: entre essa mutação e
    /// o estado logado não há mais nenhuma autenticação. É ela que cria a
    /// sessão — o `Set-Cookie` não aparece no HAR porque o Chrome remove
    /// cookies da exportação, mas sete segundos depois o navegador já estava
    /// buscando o feed.
    ///
    /// LIMITE HONESTO
    ///
    /// `doc_id` é o identificador de uma consulta persistida do Relay e pode
    /// mudar quando a Meta publica uma versão nova do site. Por isso o valor
    /// conhecido é só o ponto de partida: o cliente tenta extrair o `doc_id`
    /// atual da própria página antes de usar o de fábrica, e, se a mutação
    /// falhar, o caminho do navegador continua disponível na mesma tela.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        private const string AuthPlatformDocId = "25017097917894476";
        private const string AuthPlatformFriendlyName = "useAuthPlatformSubmitCodeMutation";
        private const string AuthPlatformAsbdId = "359341";
        // O `apc` capturado tinha 2004 caracteres. O piso é folgado de
        // propósito: serve só para separar um contexto de verdade de uma
        // palavra solta como "checkpoint_required".
        private const int TamanhoMinimoDoContexto = 64;

        private string _authPlatformContext;   // o `apc`
        private string _authPlatformLsd;
        private string _authPlatformDocId;

        public bool HasPendingAuthPlatform
        {
            get { return !string.IsNullOrWhiteSpace(_authPlatformContext); }
        }

        public void ForgetAuthPlatform()
        {
            _authPlatformContext = null;
            _authPlatformLsd = null;
            _authPlatformDocId = null;
        }

        /// <summary>
        /// Guarda o `apc` que veio na URL da confirmação. Aceita a URL inteira
        /// ou só o valor.
        /// </summary>
        public bool RememberAuthPlatformContext(string urlOuContexto)
        {
            var apc = ExtrairApc(urlOuContexto);
            if (string.IsNullOrWhiteSpace(apc)) return false;
            _authPlatformContext = apc;
            _authPlatformLsd = null;
            _authPlatformDocId = null;
            return true;
        }

        internal static string ExtrairApc(string urlOuContexto)
        {
            var texto = (urlOuContexto ?? string.Empty).Trim();
            if (texto.Length == 0) return null;

            var marca = texto.IndexOf("apc=", StringComparison.OrdinalIgnoreCase);
            if (marca < 0)
            {
                // Sem `apc=` só aceitamos o texto cru quando ele TEM CARA de
                // contexto: o valor real passa de dois mil caracteres e não é
                // caminho. Sem esta guarda, uma resposta como
                // "checkpoint_required" ou "challenge_required" seria tomada
                // por contexto e a tela ofereceria um campo de código que não
                // teria como funcionar.
                if (texto.IndexOf('/') >= 0) return null;
                return texto.Length >= TamanhoMinimoDoContexto ? texto : null;
            }

            var valor = texto.Substring(marca + 4);
            var fim = valor.IndexOfAny(new[] { '&', '#' });
            if (fim >= 0) valor = valor.Substring(0, fim);
            valor = Uri.UnescapeDataString(valor);
            return valor.Length >= TamanhoMinimoDoContexto ? valor : null;
        }

        /// <summary>
        /// Abre a página oficial da confirmação para obter o `csrftoken` e o
        /// token `lsd` que o site exige em toda chamada GraphQL. Também tenta
        /// ler o `doc_id` vigente, para não depender de um valor de fábrica.
        /// </summary>
        private async Task PrepareAuthPlatformAsync()
        {
            if (!HasPendingAuthPlatform) return;
            if (!string.IsNullOrWhiteSpace(_authPlatformLsd)) return;

            var uri = new Uri(WebRoot,
                "auth_platform/codeentry/?apc=" + Uri.EscapeDataString(_authPlatformContext));
            var request = CreateWebRequest(HttpMethod.Get, uri, null);
            using (request)
            using (var response = await SendPacedAsync(WebHttp, request, HttpCompletionOption.ResponseContentRead))
            {
                var html = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                _authPlatformLsd = ExtrairLsd(html);
                _authPlatformDocId = ExtrairDocId(html);
            }
        }

        internal static string ExtrairLsd(string html)
        {
            if (string.IsNullOrEmpty(html)) return null;

            // Formato do bootstrap do site: ["LSD",[],{"token":"..."},...]
            var m = Regex.Match(html, "\"LSD\"\\s*,\\s*\\[\\]\\s*,\\s*\\{\\s*\"token\"\\s*:\\s*\"([^\"]+)\"");
            if (m.Success) return m.Groups[1].Value;

            m = Regex.Match(html, "name=\"lsd\"\\s+value=\"([^\"]+)\"");
            if (m.Success) return m.Groups[1].Value;

            m = Regex.Match(html, "\"lsd\"\\s*:\\s*\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>
        /// O `doc_id` da mutação aparece no pacote Relay da página. Ler dali é
        /// o que mantém isto funcionando quando a Meta publica uma versão nova.
        /// </summary>
        internal static string ExtrairDocId(string html)
        {
            if (string.IsNullOrEmpty(html)) return null;
            var m = Regex.Match(html,
                AuthPlatformFriendlyName + "[\\s\\S]{0,600}?\"(?:doc_id|id)\"\\s*:\\s*\"?(\\d{8,})\"?");
            if (m.Success) return m.Groups[1].Value;

            m = Regex.Match(html,
                "\"(?:doc_id|id)\"\\s*:\\s*\"?(\\d{8,})\"?[\\s\\S]{0,600}?" + AuthPlatformFriendlyName);
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>
        /// Envia o código recebido por e-mail. Em caso de sucesso a própria
        /// resposta cria a sessão, que é então adotada pelo cliente móvel — o
        /// mesmo caminho do login pelo site.
        /// </summary>
        public async Task<InstagramLoginResult> SubmitAuthPlatformCodeAsync(string verificationCode)
        {
            if (!HasPendingAuthPlatform)
                throw new InvalidOperationException("Não há uma confirmação da plataforma de autenticação pendente.");

            var codigo = NormalizeVerificationCode(verificationCode);
            if (codigo.Length < 4)
                throw new ArgumentException("Informe o código recebido.", nameof(verificationCode));

            var stopwatch = Stopwatch.StartNew();
            var result = new InstagramLoginResult
            {
                Username = _pendingUsername,
                UsedWebFallback = true,
                WebFallbackTried = true
            };

            await PrepareAuthPlatformAsync();

            var variables = new JsonObject();
            var input = new JsonObject();
            input["actor_id"] = JsonValue.CreateStringValue("0");
            input["client_mutation_id"] = JsonValue.CreateStringValue("1");
            input["code"] = JsonValue.CreateStringValue(codigo);
            input["encrypted_ap_context"] = JsonValue.CreateStringValue(_authPlatformContext);
            variables["input"] = input;

            var lsd = _authPlatformLsd ?? string.Empty;
            var docId = string.IsNullOrWhiteSpace(_authPlatformDocId) ? AuthPlatformDocId : _authPlatformDocId;

            var form = new Dictionary<string, string>
            {
                ["av"] = "0",
                ["__d"] = "www",
                ["__user"] = "0",
                ["__a"] = "1",
                ["__comet_req"] = "7",
                ["lsd"] = lsd,
                ["jazoest"] = GenerateJazoest(lsd),
                ["fb_api_caller_class"] = "RelayModern",
                ["fb_api_req_friendly_name"] = AuthPlatformFriendlyName,
                ["server_timestamps"] = "true",
                ["variables"] = variables.Stringify(),
                ["doc_id"] = docId
            };

            var request = CreateWebRequest(HttpMethod.Post, new Uri(WebRoot, "api/graphql"),
                GetWebCookieValue("csrftoken"));
            request.Headers.TryAppendWithoutValidation("x-fb-friendly-name", AuthPlatformFriendlyName);
            request.Headers.TryAppendWithoutValidation("x-asbd-id", AuthPlatformAsbdId);
            if (!string.IsNullOrWhiteSpace(lsd))
                request.Headers.TryAppendWithoutValidation("x-fb-lsd", lsd);
            request.Content = new HttpFormUrlEncodedContent(form);

            string body;
            using (request)
            using (var response = await SendPacedAsync(WebHttp, request, HttpCompletionOption.ResponseContentRead))
            {
                body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                result.StatusCode = (uint)response.StatusCode;
                if ((uint)response.StatusCode != 429) _pacer.ForgetLastRejection();
            }
            stopwatch.Stop();
            result.Elapsed = stopwatch.Elapsed;

            // O sinal que vale é a sessão ter nascido. A forma exata do corpo
            // do Relay muda com o tempo; o cookie, não.
            if (!string.IsNullOrWhiteSpace(GetWebCookieValue("sessionid")))
            {
                ForgetAuthPlatform();
                ForgetChallenge();
                return await AdoptWebSessionAsync(result);
            }

            AplicarErroDoAuthPlatform(result, body);
            return result;
        }

        private static void AplicarErroDoAuthPlatform(InstagramLoginResult result, string body)
        {
            var texto = body ?? string.Empty;

            // Relay devolve `errors` quando o doc_id ou o token não valem, e
            // uma mensagem de negócio quando o código está errado.
            var mensagem = PrimeiraOcorrencia(texto, "\"summary\"\\s*:\\s*\"([^\"]+)\"") ??
                           PrimeiraOcorrencia(texto, "\"description\"\\s*:\\s*\"([^\"]+)\"") ??
                           PrimeiraOcorrencia(texto, "\"message\"\\s*:\\s*\"([^\"]+)\"");

            var minusculo = texto.ToLowerInvariant();
            if (minusculo.Contains("code") &&
                (minusculo.Contains("incorrect") || minusculo.Contains("invalid") || minusculo.Contains("wrong")))
            {
                result.State = InstagramLoginState.Failed;
                result.Message = string.IsNullOrWhiteSpace(mensagem)
                    ? "O código não foi aceito. Confira e tente de novo."
                    : mensagem;
                return;
            }

            result.State = InstagramLoginState.ChallengeRequired;
            result.RequiresExternalFlow = true;
            result.Message = string.IsNullOrWhiteSpace(mensagem)
                ? "O Instagram não concluiu a confirmação por aqui. Abra a página oficial e conclua por lá."
                : mensagem;
        }

        private static string PrimeiraOcorrencia(string texto, string padrao)
        {
            var m = Regex.Match(texto ?? string.Empty, padrao);
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>Endereço oficial desta confirmação, para o navegador.</summary>
        public Uri GetAuthPlatformBrowserUri()
        {
            if (!HasPendingAuthPlatform) return null;
            return new Uri(WebRoot,
                "auth_platform/codeentry/?apc=" + Uri.EscapeDataString(_authPlatformContext));
        }
    }
}

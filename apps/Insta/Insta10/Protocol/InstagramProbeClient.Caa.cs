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
    /// Fase 5.64 — o login CAA/Bloks, que é o caminho que o Instagram usa hoje.
    ///
    /// POR QUE ESTE ARQUIVO EXISTE
    ///
    /// Contas criadas recentemente não são atendidas pelo endpoint clássico
    /// `accounts/login/`. Ele responde `bad_password` com a senha CERTA — e,
    /// pior, o simples fato de tentar por ali marca a conta: o relato desta
    /// fase é o Instagram forçando troca de senha depois de UMA tentativa.
    ///
    /// A 5.61 removeu o login pelo site e a 5.62 parou de repetir tentativas.
    /// Nenhum dos dois resolveu, e o teste no aparelho confirmou o motivo: o
    /// problema não é repetição nem cabeçalho faltando. É estar usando o
    /// caminho de autenticação errado.
    ///
    /// A 5.57 registrou que este caminho seria impossível aqui, por depender de
    /// atestação do Android Keystore. Essa conclusão estava errada, e o erro é
    /// específico: a atestação de hardware realmente não existe num Lumia — e é
    /// exatamente por isso que o protocolo prevê declarar que ela não está
    /// disponível. Ver <see cref="ParametrosDeAtestacao"/>.
    ///
    /// A SEQUÊNCIA
    ///
    ///   1. registrar a identidade do aparelho   (graphql_www, uma vez só)
    ///   2. abrir a tela de login                 -> devolve o `aac`
    ///   3. pedir o nonce de atestação            -> devolve `challenge_nonce`
    ///   4. preflight do OAuth com o usuário
    ///   5. enviar a senha                        -> devolve a sessão
    ///
    /// Tudo em `b.i.instagram.com`, não em `i.instagram.com`.
    ///
    /// O QUE ISTO NÃO É
    ///
    /// Não contorna verificação nenhuma. 2FA e checkpoint continuam sendo
    /// pedidos pelo servidor e apresentados do mesmo jeito. A senha continua
    /// saindo no mesmo formato `#PWD_INSTAGRAM:4:` de sempre e não é gravada.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        private static readonly Uri CaaRoot = new Uri("https://b.i.instagram.com/");

        private const string AcaoDadosDoCliente =
            "com.bloks.www.bloks.caa.login.process_client_data_and_redirect";
        private const string AcaoOauthToken =
            "com.bloks.www.caa.login.oauth.token.fetch.async";
        private const string AcaoEnviarLogin =
            "com.bloks.www.bloks.caa.login.async.send_login_request";

        // Identificador da consulta persistida usada no registro da identidade.
        // É o equivalente de um `doc_id` do Relay: muda quando a Meta publica
        // uma versão nova do aplicativo. Se o registro começar a falhar em
        // massa, este valor é o primeiro suspeito.
        private const string DocIdRegistroUsdid = "124930351917786857261002920888";

        private const string GrupoDeExperimento = "caa_iteration_v3_perf_ig_4";

        // Fase 5.68 — os três apps Bloks da verificação em duas etapas da
        // plataforma de autenticação (o 2FA "moderno").
        private const string Ap2SvEntrypoint = "com.bloks.www.ap.two_step_verification.entrypoint_async";
        private const string Ap2SvCodeEntry = "com.bloks.www.ap.two_step_verification.code_entry";
        private const string Ap2SvCodeEntryAsync = "com.bloks.www.ap.two_step_verification.code_entry_async";

        private UsdidIdentity _usdid;
        private string _caaAac;
        private string _caaWaterfallId;
        private string _atestacaoNonce;

        // Fase 5.68 — o contexto do entrypoint de 2FA, guardado da resposta do
        // envio de senha para ser usado quando a pessoa digitar o código.
        private string _caa2SvEntryContext;

        // Rocka — Instagram now answers accounts with an authenticator app with the newer family of screens
        // (`com.bloks.www.two_step_verification.entrypoint`), which carries a `two_step_verification_context` instead of the
        // `context_data` of the `ap.` family above. Kept here until the code is typed. See CompletarNovo2SvAsync.
        private string _caa2SvContextoNovo;
        private const string Novo2SvEntrypoint = "com.bloks.www.two_step_verification.entrypoint";
        private const string Novo2SvVerifyCode = "com.bloks.www.two_step_verification.verify_code.async";

        public bool TemDoisFatoresCaaPendente
        {
            get { return !string.IsNullOrWhiteSpace(_caa2SvEntryContext) || !string.IsNullOrWhiteSpace(_caa2SvContextoNovo); }
        }

        internal void Esquecer2SvCaa()
        {
            _caa2SvEntryContext = null;
            _caa2SvContextoNovo = null;
        }

        /// <summary>Diagnóstico: em que ponto do preparo o CAA parou.</summary>
        public string CaaEstado { get; private set; }

        /// <summary>
        /// Diagnóstico: a última resposta do envio de senha, redigida. É a
        /// peça que faltava para conferir a extração da sessão e o formato do
        /// desafio de aprovação contra uma resposta real.
        /// </summary>
        public string CaaUltimaRespostaRedigida { get; private set; }

        /// <summary>
        /// Fase 5.66 — há um login CAA aguardando aprovação de dispositivo?
        /// Enquanto o contexto (`aac`/waterfall) da tentativa original existir,
        /// a retomada reaproveita ELE em vez de começar outra tentativa — que
        /// é o que gerava uma notificação nova a cada toque em "Já confirmei".
        /// </summary>
        public bool TemLoginCaaPendente
        {
            get { return !string.IsNullOrWhiteSpace(_caaAac) && !string.IsNullOrWhiteSpace(_caaWaterfallId); }
        }

        private UsdidIdentity Usdid
        {
            get
            {
                if (_usdid == null)
                {
                    try { _usdid = UsdidIdentity.ObterOuCriar(); }
                    catch (Exception ex)
                    {
                        CaaEstado = "identidade do aparelho indisponível: " + ex.Message;
                    }
                }
                return _usdid;
            }
        }

        /// <summary>
        /// O cabeçalho assinado que identifica este aparelho. Vai em toda
        /// requisição depois que a identidade existe — inclusive nas do
        /// endpoint clássico, porque é assim no cliente oficial.
        /// </summary>
        private string CabecalhoUsdid()
        {
            try
            {
                var identidade = Usdid;
                return identidade != null && identidade.Existe ? identidade.Cabecalho() : null;
            }
            catch { return null; }
        }

        // =================================================================
        // A atestação declarada como INDISPONÍVEL.
        //
        // `-1013` é o código de "keystore não utilizável". `signed_nonce` e
        // `key_hash` vão vazios porque não há chave de hardware para assinar —
        // que é a verdade num Lumia. O servidor aceita esse estado; é o mesmo
        // que um aparelho Android sem keystore utilizável reporta.
        //
        // Nada aqui é falsificado. Se um dia o Instagram passar a exigir
        // atestação de hardware de verdade, este caminho para de funcionar e
        // não haverá o que fazer — e isso estará explícito, em vez de escondido
        // atrás de um valor inventado.
        // =================================================================
        private const int ErroKeystoreIndisponivel = -1013;

        private string ParametrosDeAtestacao()
        {
            if (string.IsNullOrWhiteSpace(_atestacaoNonce)) return null;
            var item = Obj(
                "version", 2,
                "type", "keystore",
                "errors", Arr(ErroKeystoreIndisponivel),
                "challenge_nonce", _atestacaoNonce,
                "signed_nonce", string.Empty,
                "key_hash", string.Empty);
            return Obj("attestation", Arr(item)).Stringify();
        }

        // =================================================================
        // O envelope de toda requisição Bloks. Note que NÃO leva
        // `signed_body`/`SIGNATURE` — diferente do resto do login.
        // =================================================================
        private Dictionary<string, string> EnvelopeBloks(JsonObject parametros)
        {
            var contexto = Obj(
                "bloks_version", _profile.BloksVersioningId,
                "styles_id", "instagram");
            return new Dictionary<string, string>
            {
                ["params"] = parametros.Stringify(),
                ["_uuid"] = _identity.DeviceGuid,
                ["bk_client_context"] = contexto.Stringify(),
                ["bloks_versioning_id"] = _profile.BloksVersioningId
            };
        }

        private async Task<JsonObject> AcaoBloksAsync(
            string acao, JsonObject parametros, string cabecalhoAtestacao = null)
        {
            var uri = new Uri(CaaRoot, "api/v1/bloks/async_action/" + acao + "/");
            var request = CreateRequest(HttpMethod.Post, uri);
            request.Headers.TryAppendWithoutValidation(
                "X-FB-Friendly-Name", "IgApi: bloks/async_action/" + acao + "/");
            if (!string.IsNullOrWhiteSpace(cabecalhoAtestacao))
                request.Headers.TryAppendWithoutValidation("X-IG-Attest-Params", cabecalhoAtestacao);
            request.Content = new HttpFormUrlEncodedContent(EnvelopeBloks(parametros));

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                if ((uint)response.StatusCode != 429) _pacer.ForgetLastRejection();

                // Fase 5.66 — a resposta do envio de senha e a mais importante
                // para diagnosticar o fluxo de aprovacao, e foi escrita sem
                // nunca ter sido vista. Guardar (redigida) permite conferir.
                if (string.Equals(acao, AcaoEnviarLogin, StringComparison.Ordinal))
                    CaaUltimaRespostaRedigida = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 600);

                JsonObject json;
                if (!JsonObject.TryParse(body ?? string.Empty, out json))
                    throw new InvalidOperationException(
                        "O Instagram respondeu ao passo '" + acao + "' com uma página, não com dados.");
                return json;
            }
        }

        /// <summary>
        /// Informações de rede que o cliente Android envia junto do login. Os
        /// valores nulos são nulos de propósito: é o que um aparelho sem
        /// permissão de telefonia reporta, e é a nossa situação.
        /// </summary>
        private JsonObject InfoDeRede()
        {
            var assinatura = Obj(
                "network_type", null,
                "is_data_roaming", 0,
                "is_esim", null,
                "is_gsm_roaming", 0,
                "is_sim_sms_capable", null,
                "is_mobile_data_enabled", 1,
                "sim_carrier_id", 1,
                "sim_carrier_id_name", null,
                "sim_state", 5,
                "sim_operator", null,
                "sim_operator_name", null,
                "signal_strength", null,
                "group_id_level_1", null,
                "network_operator", null);

            var ehWifi = !DescribeConnectionType().StartsWith("MOBILE", StringComparison.OrdinalIgnoreCase);
            return Obj(
                "active_subscriptions_info", null,
                "default_subscription_info", assinatura,
                "is_airplane_mode", 0,
                "is_active_network_cellular", ehWifi ? 0 : 1,
                "is_device_sms_capable", 1,
                "sim_count", 1,
                "is_wifi", ehWifi ? 1 : 0);
        }

        // =================================================================
        // Passo 1 — registrar a identidade do aparelho.
        //
        // GraphQL do `graphql_www`, uma vez só por instalação. Depois disso o
        // `X-Meta-Usdid` passa a valer.
        // =================================================================
        private async Task<bool> RegistrarUsdidAsync()
        {
            var identidade = Usdid;
            if (identidade == null || !identidade.Existe) return false;
            if (identidade.Registrado) return true;

            var sensivel = Obj("sensitive_string_value", identidade.TokenDeRegistro(_profile.AppId));
            var fdid = Obj("sensitive_string_value", _identity.PhoneId);
            var variaveis = Obj("input", Obj("usdid_token", sensivel, "fdid", fdid));

            var form = new Dictionary<string, string>
            {
                ["method"] = "post",
                ["pretty"] = "false",
                ["format"] = "json",
                ["server_timestamps"] = "true",
                ["locale"] = "user",
                ["purpose"] = "fetch",
                ["fb_api_req_friendly_name"] = "IGUSDIDRegistrationMutation",
                ["enable_canonical_naming"] = "true",
                ["enable_canonical_variable_overrides"] = "true",
                ["enable_canonical_naming_ambiguous_type_prefixing"] = "true",
                ["client_doc_id"] = DocIdRegistroUsdid,
                ["variables"] = variaveis.Stringify()
            };

            var request = CreateRequest(HttpMethod.Post, new Uri(CaaRoot, "graphql_www"));
            request.Headers.TryAppendWithoutValidation("X-FB-Friendly-Name", "IGUSDIDRegistrationMutation");
            request.Headers.TryAppendWithoutValidation("X-Client-Doc-Id", DocIdRegistroUsdid);
            request.Headers.TryAppendWithoutValidation("X-Root-Field-Name", "usdid_registration");
            request.Headers.TryAppendWithoutValidation("X-Graphql-Client-Library", "pando");
            request.Content = new HttpFormUrlEncodedContent(form);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                if ((uint)response.StatusCode != 429) _pacer.ForgetLastRejection();

                JsonObject json;
                if (!JsonObject.TryParse(body ?? string.Empty, out json)) return false;
                // A chave do resultado carrega o nome do campo raiz; procurar
                // por `success` em qualquer profundidade é mais estável que
                // depender do nome exato.
                var sucesso = ContainsRecursive(json, "success") &&
                              !string.IsNullOrWhiteSpace(FindScalarStringRecursive(json, "success"))
                    ? string.Equals(FindScalarStringRecursive(json, "success"), "true", StringComparison.OrdinalIgnoreCase)
                    : BuscarBooleanoRecursivo(json, "success");
                identidade.MarcarRegistrado(sucesso);
                return sucesso;
            }
        }

        // =================================================================
        // Passo 2 — abrir a tela de login e guardar o `aac`.
        // =================================================================
        private async Task ObterAacAsync()
        {
            _caaWaterfallId = Guid.NewGuid().ToString();
            _caaAac = null;

            var parametros = Obj(
                "is_from_logged_out", false,
                "logged_out_user", string.Empty,
                "qpl_join_id", null,
                "family_device_id", _identity.PhoneId,
                "device_id", _identity.AndroidId,
                "offline_experiment_group", GrupoDeExperimento,
                "waterfall_id", _caaWaterfallId,
                "logout_source", string.Empty,
                "show_internal_settings", false,
                "last_auto_login_time", 0,
                "disable_auto_login", false,
                "qe_device_id", _identity.DeviceGuid,
                "use_auto_login_interstitial", true,
                "disable_recursive_auto_login_interstitial", true,
                "auto_login_interstitial_experiment_group_name", string.Empty,
                "is_from_logged_in_switcher", false,
                "switcher_logged_in_uid", string.Empty,
                "account_list", new JsonArray(),
                "blocked_uid", new JsonArray(),
                "INTERNAL_INFRA_THEME", "THREE_NEUTRAL_GRAY",
                "layered_homepage_experiment_group", "Deploy: Not in Experiment",
                "launched_url", string.Empty,
                "sim_phone_numbers", new JsonArray(),
                "is_from_registration_reminder", false);

            var resultado = await AcaoBloksAsync(AcaoDadosDoCliente, parametros);
            _caaAac = ExtrairAac(resultado);
        }

        /// <summary>
        /// O `aac` vem numa lista de nós do `bloks_payload`, no que tiver
        /// `key = CAA_ACCOUNT_ACCESS_CONTEXT:aac`.
        /// </summary>
        internal static string ExtrairAac(JsonObject resultado)
        {
            var layout = GetObject(resultado, "layout");
            var payload = GetObject(layout, "bloks_payload");
            if (payload == null || !payload.ContainsKey("data")) return null;
            if (payload["data"].ValueType != JsonValueType.Array) return null;

            foreach (var no in payload["data"].GetArray())
            {
                if (no.ValueType != JsonValueType.Object) continue;
                var dados = GetObject(no.GetObject(), "data");
                if (dados == null) continue;
                if (!string.Equals(GetScalarString(dados, "key"),
                        "CAA_ACCOUNT_ACCESS_CONTEXT:aac", StringComparison.Ordinal)) continue;

                var inicial = GetScalarString(dados, "initial");
                if (!string.IsNullOrWhiteSpace(inicial)) return inicial;

                // Algumas respostas trazem o valor embrulhado em código Bloks.
                var lispy = GetScalarString(dados, "initial_lispy");
                if (!string.IsNullOrWhiteSpace(lispy))
                {
                    var extraido = PrimeiroTextoJson(lispy, 0);
                    if (!string.IsNullOrWhiteSpace(extraido)) return extraido;
                }
            }
            return null;
        }

        // =================================================================
        // Passo 3 — o nonce de atestação.
        // =================================================================
        private async Task ObterNonceDeAtestacaoAsync()
        {
            _atestacaoNonce = null;
            var form = new Dictionary<string, string>
            {
                ["app_scoped_device_id"] = _identity.DeviceGuid,
                ["key_hash"] = string.Empty
            };

            var request = CreateRequest(HttpMethod.Post,
                new Uri(CaaRoot, "api/v1/attestation/create_android_keystore/"));
            request.Headers.TryAppendWithoutValidation(
                "X-FB-Friendly-Name", "IgApi: attestation/create_android_keystore/");
            request.Content = new HttpFormUrlEncodedContent(form);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                if ((uint)response.StatusCode != 429) _pacer.ForgetLastRejection();

                JsonObject json;
                if (JsonObject.TryParse(body ?? string.Empty, out json))
                    _atestacaoNonce = GetScalarString(json, "challenge_nonce");
            }
        }

        // =================================================================
        // Passo 4 — preflight do OAuth, com o nome de usuário e antes da senha.
        // =================================================================
        private async Task PreflightOauthAsync(string username)
        {
            var entrada = Obj(
                "username_input", username,
                "si_device_param_network_info", InfoDeRede(),
                "aac", _caaAac,
                "lois_settings", Obj("lois_token", string.Empty),
                "cloud_trust_token", null,
                "zero_balance_state", string.Empty,
                "network_bssid", null);

            var servidor = Obj(
                "is_from_logged_out", 0,
                "layered_homepage_experiment_group", "Deploy: Not in Experiment",
                "device_id", _identity.AndroidId,
                "login_surface", "login_home",
                "waterfall_id", _caaWaterfallId,
                "INTERNAL__latency_qpl_instance_id", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                "is_platform_login", 0,
                "login_entry_point", "logged_out",
                "INTERNAL__latency_qpl_marker_id", 36707139,
                "family_device_id", _identity.PhoneId,
                "offline_experiment_group", GrupoDeExperimento,
                "access_flow_version", "pre_mt_behavior",
                "is_from_logged_in_switcher", 0,
                "qe_device_id", _identity.DeviceGuid);

            await AcaoBloksAsync(AcaoOauthToken,
                Obj("client_input_params", entrada, "server_params", servidor));
        }

        // =================================================================
        // Passo 5 — a senha.
        // =================================================================
        private async Task<JsonObject> EnviarLoginCaaAsync(
            string username, string senhaCriptografada, bool asciiPuro, bool dispararSucesso = false)
        {
            // As telas recentes emitem identificadores curtos em base36 para os
            // campos de texto. Um prefixo só de hexadecimal é aceito pela VM
            // mas pode voltar 404 com corpo nulo — daí o sufixo.
            var idDoCampo = Guid.NewGuid().ToString("N").Substring(0, 4) + "ig";

            var entrada = Obj(
                "blocked_uids", new JsonArray(),
                "aac", _caaAac,
                "sim_phones", new JsonArray(),
                "aymh_accounts", new JsonArray(),
                "network_bssid", null,
                "secure_family_device_id", string.Empty,
                "has_granted_read_contacts_permissions", 0,
                "auth_secure_device_id", string.Empty,
                "has_whatsapp_installed", 0,
                "si_device_param_network_info", InfoDeRede(),
                "password", senhaCriptografada,
                "sso_token_map_json_string", string.Empty,
                "block_store_machine_id", string.Empty,
                "ig_vetted_device_nonces", null,
                "cloud_trust_token", null,
                "event_flow", "login_manual",
                "password_contains_non_ascii", asciiPuro ? "false" : "true",
                "client_known_key_hash", string.Empty,
                "sso_accounts_auth_data", new JsonArray(),
                "encrypted_msisdn", string.Empty,
                "has_granted_read_phone_permissions", 0,
                "app_manager_id", string.Empty,
                "should_show_nested_nta_from_aymh", 0,
                "device_id", _identity.AndroidId,
                "zero_balance_state", string.Empty,
                "login_attempt_count", 1,
                "machine_id", _mid ?? string.Empty,
                "flash_call_permission_status", Obj(
                    "READ_PHONE_STATE", "DENIED",
                    "READ_CALL_LOG", "DENIED",
                    "ANSWER_PHONE_CALLS", "DENIED"),
                "accounts_list", new JsonArray(),
                "gms_incoming_call_retriever_eligibility", "eligible",
                "family_device_id", _identity.PhoneId,
                "fb_ig_device_id", new JsonArray(),
                "device_emails", new JsonArray(),
                "try_num", 1,
                "lois_settings", Obj("lois_token", string.Empty),
                "event_step", "home_page",
                "headers_infra_flow_id", string.Empty,
                "openid_tokens", new JsonObject(),
                "contact_point", username);

            var servidor = Obj(
                // Fase 5.67 — na retomada pós-aprovação de dispositivo, pede
                // ao servidor que DISPARE a ação de sucesso. A resposta da
                // tentativa inicial devolve `override_login_success_action`
                // como prop, e a conclusão do fluxo "é você?" é reenviar com
                // este sinalizador em 1. Reenviar com 0 (o que a 5.66 fazia)
                // só devolve a mesma casca pendente. Ver o comentário em
                // RetomarLoginCaaAsync.
                "should_trigger_override_login_2fa_action", 0,
                "is_from_logged_out", 0,
                "should_trigger_override_login_success_action", dispararSucesso ? 1 : 0,
                "login_credential_type", "none",
                "server_login_source", "login",
                "waterfall_id", _caaWaterfallId,
                "two_step_login_type", "one_step_login",
                "login_source", "Login",
                "is_platform_login", 0,
                "login_entry_point", "logged_out",
                "INTERNAL__latency_qpl_marker_id", 36707139,
                "is_from_aymh", 0,
                "offline_experiment_group", GrupoDeExperimento,
                "is_from_landing_page", 0,
                "left_nav_button_action", "NONE",
                "password_text_input_id", idDoCampo + ":82",
                "is_from_empty_password", 0,
                "is_from_msplit_fallback", 0,
                "ar_event_source", "login_home_page",
                "qe_device_id", _identity.DeviceGuid,
                "username_text_input_id", idDoCampo + ":81",
                "layered_homepage_experiment_group", "Deploy: Not in Experiment",
                "device_id", _identity.AndroidId,
                "login_surface", "login_home",
                "INTERNAL__latency_qpl_instance_id", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                "reg_flow_source", "login_home_native_integration_point",
                "is_caa_perf_enabled", 1,
                "credential_type", "password",
                "is_from_password_entry_page", 0,
                "caller", "gslr",
                "family_device_id", _identity.PhoneId,
                "is_from_assistive_id", 0,
                "access_flow_version", "pre_mt_behavior",
                "is_from_logged_in_switcher", 0);

            return await AcaoBloksAsync(AcaoEnviarLogin,
                Obj("client_input_params", entrada, "server_params", servidor),
                ParametrosDeAtestacao());
        }

        // =================================================================
        // O ponto de entrada.
        // =================================================================
        public async Task<InstagramLoginResult> LoginViaCaaAsync(string username, string password)
        {
            var cronometro = Stopwatch.StartNew();
            var resultado = new InstagramLoginResult
            {
                Username = (username ?? string.Empty).Trim(),
                UsouCaa = true
            };

            try
            {
                CaaEstado = "registrando identidade do aparelho";
                await RegistrarUsdidAsync();

                // =========================================================
                // Fase 5.70 — uma segunda chance para falha de REDE.
                //
                // `b.i.instagram.com` anuncia IPv6 antes de IPv4. Numa máquina
                // sem IPv6 roteável (o caso do PC de teste), toda conexão paga
                // um tempo de espera no IPv6 antes de cair para o IPv4 — e sob
                // qualquer lentidão isso vira "não foi possível estabelecer
                // conexão".
                //
                // Sem esta retentativa, um tropeço de rede derrubava o caminho
                // moderno inteiro e o login caía silenciosamente no endpoint
                // clássico — justamente o que marca conta nova. Uma segunda
                // tentativa curta resolve o tropeço sem insistir de verdade.
                // =========================================================
                CaaEstado = "abrindo a tela de login";
                try
                {
                    await ObterAacAsync();
                }
                catch (Exception exRede)
                {
                    CaaEstado = "abrindo a tela de login (2ª tentativa após falha de rede)";
                    Debug.WriteLine("CAA passo 2 falhou, repetindo: " + exRede.Message);
                    await Task.Delay(900);
                    await ObterAacAsync();
                }
                if (string.IsNullOrWhiteSpace(_caaAac))
                {
                    cronometro.Stop();
                    resultado.State = InstagramLoginState.Failed;
                    resultado.CaaPreflightIncompleto = true;
                    resultado.Elapsed = cronometro.Elapsed;
                    resultado.Message = "O Instagram não forneceu o contexto de acesso necessário " +
                                        "para o login moderno.";
                    CaaEstado = "sem `aac`";
                    return resultado;
                }

                CaaEstado = "pedindo o nonce de atestação";
                await ObterNonceDeAtestacaoAsync();

                CaaEstado = "preflight do OAuth";
                await PreflightOauthAsync(resultado.Username);

                CaaEstado = "criptografando a senha";
                var chave = await FetchPasswordEncryptionKeyAsync();
                var criptografada = InstagramPasswordEncryptor.Encrypt(password, chave);

                CaaEstado = "enviando a senha";
                var resposta = await EnviarLoginCaaAsync(resultado.Username, criptografada, EhAsciiPuro(password));

                cronometro.Stop();
                resultado.Elapsed = cronometro.Elapsed;
                InterpretarRespostaCaa(resultado, resposta);
                CaaEstado = "concluído: " + resultado.State;
                return resultado;
            }
            catch (Exception ex)
            {
                cronometro.Stop();
                resultado.State = InstagramLoginState.Failed;
                // A excecao aconteceu ANTES de o servidor responder sobre a
                // credencial. O caminho classico ainda pode ser tentado.
                resultado.CaaPreflightIncompleto = true;
                resultado.Elapsed = cronometro.Elapsed;
                resultado.Message = ex.Message;
                CaaEstado = "falhou em '" + CaaEstado + "': " + ex.Message;
                return resultado;
            }
        }

        // =================================================================
        // Fase 5.66 — retomar a MESMA tentativa depois da aprovação.
        //
        // O relato: o CAA pede "confirme que é você" (aprovação de outro
        // dispositivo), a pessoa aprova no navegador, e ao voltar o login não
        // completa — pede confirmação de novo, empilhando notificações.
        //
        // A causa: a retomada refazia o login CAA INTEIRO, e o passo 2
        // (`process_client_data`) gera um `waterfall_id` novo. Cada retomada
        // era, para o servidor, uma tentativa NOVA e não-aprovada — enquanto a
        // aprovação que a pessoa deu valia para a tentativa ANTERIOR.
        //
        // Aqui o `aac` e o `waterfall_id` da tentativa original são
        // reaproveitados. Só o nonce de atestação é renovado (é de uso único e
        // não dispara notificação) e a senha é reenviada NO MESMO contexto —
        // que é a tentativa que a pessoa acabou de aprovar. Nenhuma
        // notificação nova é criada.
        //
        // HONESTIDADE: que reenviar no mesmo contexto RETORNE a sessão depois
        // da aprovação é o comportamento esperado do fluxo, mas não pôde ser
        // verificado sem uma resposta real. Por isso `CaaUltimaRespostaRedigida`
        // existe: se ainda assim não completar, a resposta crua dirá o que
        // falta. Sem contexto salvo, devolve null e o chamador decide.
        // =================================================================
        public async Task<InstagramLoginResult> RetomarLoginCaaAsync(string username, string password)
        {
            if (!TemLoginCaaPendente) return null;

            var cronometro = Stopwatch.StartNew();
            var resultado = new InstagramLoginResult
            {
                Username = (username ?? string.Empty).Trim(),
                UsouCaa = true
            };

            try
            {
                CaaEstado = "renovando o nonce de atestação (retomada)";
                await ObterNonceDeAtestacaoAsync();

                CaaEstado = "criptografando a senha (retomada)";
                var chave = await FetchPasswordEncryptionKeyAsync();
                var criptografada = InstagramPasswordEncryptor.Encrypt(password, chave);

                CaaEstado = "reenviando no mesmo contexto, disparando a ação de sucesso";
                // dispararSucesso: true — ver o comentário grande abaixo e o
                // sinalizador em EnviarLoginCaaAsync. É a diferença entre
                // reenviar a senha (devolve pendência) e pedir ao servidor que
                // conclua o login já aprovado.
                var resposta = await EnviarLoginCaaAsync(
                    resultado.Username, criptografada, EhAsciiPuro(password), dispararSucesso: true);

                cronometro.Stop();
                resultado.Elapsed = cronometro.Elapsed;
                InterpretarRespostaCaa(resultado, resposta);
                CaaEstado = "retomada concluída: " + resultado.State;
                return resultado;
            }
            catch (Exception ex)
            {
                cronometro.Stop();
                resultado.State = InstagramLoginState.Failed;
                resultado.CaaPreflightIncompleto = true;
                resultado.Elapsed = cronometro.Elapsed;
                resultado.Message = ex.Message;
                CaaEstado = "retomada falhou em '" + CaaEstado + "': " + ex.Message;
                return resultado;
            }
        }

        private static bool EhAsciiPuro(string texto)
        {
            foreach (var c in texto ?? string.Empty) if (c > 127) return false;
            return true;
        }

        // =================================================================
        // Fase 5.68 — a verificação em duas etapas via Bloks (2FA "moderno").
        //
        // POR QUE ISTO EXISTE
        //
        // Quando a conta TEM 2FA por aplicativo autenticador, o CAA não manda a
        // aprovação de dispositivo ("é você?"): manda o entrypoint da
        // verificação em duas etapas, com um `context_data`. Esse é o caminho
        // que a pessoa controla — ela digita o código do autenticador e entra,
        // sem depender de aprovar em outro aparelho.
        //
        // O fluxo tem três passos encadeados, cada um devolvendo o contexto do
        // próximo, embutido no código Bloks da resposta:
        //
        //   entrypoint_async  -> contexto do code_entry
        //   code_entry        -> contexto do code_entry_async
        //   code_entry_async  -> a sessão (com o código de 6 dígitos)
        //
        // O contexto do PRIMEIRO passo vem na resposta do envio de senha e é
        // guardado em `_caa2SvEntryContext`. Os outros dois são obtidos na
        // hora em que a pessoa envia o código.
        // =================================================================

        /// <summary>Conclui o 2FA moderno com o código digitado pela pessoa.</summary>
        public async Task<InstagramLoginResult> CompletarCaaDoisFatoresAsync(string codigo)
        {
            var cronometro = Stopwatch.StartNew();
            var resultado = new InstagramLoginResult { Username = _pendingUsername, UsouCaa = true };

            var limpo = NormalizeVerificationCode(codigo);
            if (string.IsNullOrWhiteSpace(_caa2SvEntryContext) && !string.IsNullOrWhiteSpace(_caa2SvContextoNovo))
                return await CompletarNovo2SvAsync(resultado, limpo, cronometro);
            if (string.IsNullOrWhiteSpace(_caa2SvEntryContext))
            {
                resultado.State = InstagramLoginState.Failed;
                resultado.Message = "A verificação em duas etapas não está mais pendente. Entre novamente.";
                return resultado;
            }
            if (limpo.Length < 6)
            {
                resultado.State = InstagramLoginState.TwoFactorRequired;
                resultado.CaaTwoFactor = true;
                resultado.Message = "Digite o código de 6 dígitos do aplicativo autenticador.";
                return resultado;
            }

            try
            {
                CaaEstado = "2FA: abrindo o entrypoint";
                var entrada = await Ap2SvEntrypointAsync(_caa2SvEntryContext);
                var ctxCode = ExtrairContextData(entrada, Ap2SvCodeEntry);
                if (string.IsNullOrWhiteSpace(ctxCode))
                    throw new InvalidOperationException("O Instagram não devolveu o contexto da tela de código.");

                CaaEstado = "2FA: abrindo a tela de código";
                var telaCode = await Ap2SvAbrirCodeEntryAsync(ctxCode);
                var ctxSubmit = ExtrairContextData(telaCode, Ap2SvCodeEntryAsync);
                if (string.IsNullOrWhiteSpace(ctxSubmit))
                    throw new InvalidOperationException("O Instagram não devolveu o contexto de envio do código.");

                CaaEstado = "2FA: enviando o código";
                var final = await Ap2SvSubmitCodeAsync(ctxSubmit, limpo);

                cronometro.Stop();
                resultado.Elapsed = cronometro.Elapsed;
                if (AplicarRespostaDeLogin(resultado, final))
                {
                    Esquecer2SvCaa();
                    ClearPendingLoginState();
                    CaaEstado = "2FA: concluído com sessão";
                    return resultado;
                }

                // Não entrou: quase sempre código errado. Mantém o 2FA pendente
                // para a pessoa tentar de novo sem recomeçar o login.
                var texto = TodoOTexto(final).ToLowerInvariant();
                resultado.State = InstagramLoginState.TwoFactorRequired;
                resultado.CaaTwoFactor = true;
                resultado.Message = texto.IndexOf("incorrect", StringComparison.Ordinal) >= 0 ||
                                    texto.IndexOf("invalid", StringComparison.Ordinal) >= 0 ||
                                    texto.IndexOf("código", StringComparison.Ordinal) >= 0
                    ? "Código incorreto. Confira no aplicativo autenticador e tente de novo."
                    : "O código não foi aceito. Gere um novo no autenticador e tente de novo.";
                CaaUltimaRespostaRedigida = Diagnostics.Redactor.SafePreview(TodoOTexto(final), 600);
                return resultado;
            }
            catch (Exception ex)
            {
                cronometro.Stop();
                resultado.Elapsed = cronometro.Elapsed;
                resultado.State = InstagramLoginState.TwoFactorRequired;
                resultado.CaaTwoFactor = true;
                resultado.Message = "Não foi possível concluir a verificação: " + ex.Message;
                CaaEstado = "2FA falhou em '" + CaaEstado + "': " + ex.Message;
                return resultado;
            }
        }

        // Rocka — the newer family: one request, straight to `verify_code.async`, with the code of the authenticator app. The names of
        // the fields are the ones the current Instagram app sends. Nothing here asks Instagram to send an SMS or a WhatsApp message.
        private async Task<InstagramLoginResult> CompletarNovo2SvAsync(InstagramLoginResult resultado, string limpo, Stopwatch cronometro)
        {
            if (limpo.Length < 6)
            {
                resultado.State = InstagramLoginState.TwoFactorRequired;
                resultado.CaaTwoFactor = true;
                resultado.Message = "Digite o código de 6 dígitos do aplicativo autenticador.";
                return resultado;
            }
            try
            {
                CaaEstado = "2FA novo: enviando o código";
                var parametros = Obj(
                    "client_input_params", Obj(
                        "auth_secure_device_id", string.Empty,
                        "block_store_machine_id", string.Empty,
                        "code", limpo,
                        "should_trust_device", 1,
                        "family_device_id", _identity.PhoneId,
                        "device_id", _identity.AndroidId,
                        "cloud_trust_token", null,
                        "network_bssid", null,
                        "machine_id", _mid ?? string.Empty),
                    "server_params", Obj(
                        "should_fallback_to_sms", 0,
                        "spectra_reg_login_data", null,
                        "challenge", "totp",
                        "two_step_verification_context", _caa2SvContextoNovo,
                        "flow_source", "two_factor_login",
                        "INTERNAL__latency_qpl_marker_id", 36707139,
                        "INTERNAL__latency_qpl_instance_id", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        "device_id", _identity.AndroidId,
                        "machine_id", _mid ?? string.Empty));
                var final = await AcaoBloksAsync(Novo2SvVerifyCode, parametros);

                cronometro.Stop();
                resultado.Elapsed = cronometro.Elapsed;
                CaaUltimaRespostaRedigida = Diagnostics.Redactor.SafePreview(TodoOTexto(final), 600);
                if (AplicarRespostaDeLogin(resultado, final))
                {
                    Esquecer2SvCaa();
                    ClearPendingLoginState();
                    CaaEstado = "2FA novo: concluído com sessão";
                    return resultado;
                }

                var texto = TodoOTexto(final).ToLowerInvariant();
                var codigoErrado = texto.IndexOf("incorrect", StringComparison.Ordinal) >= 0 ||
                                   texto.IndexOf("invalid", StringComparison.Ordinal) >= 0 ||
                                   texto.IndexOf("check the code", StringComparison.Ordinal) >= 0;
                resultado.State = InstagramLoginState.TwoFactorRequired;
                resultado.CaaTwoFactor = true;
                resultado.Message = codigoErrado
                    ? "Código incorreto. Confira no aplicativo autenticador e tente de novo."
                    : "O Instagram respondeu ao código sem abrir a sessão. Não repita: o registo guarda a resposta.";
                CaaEstado = "2FA novo: sem sessão (" + (codigoErrado ? "código recusado" : "resposta não reconhecida") + ")";
                return resultado;
            }
            catch (Exception ex)
            {
                cronometro.Stop();
                resultado.Elapsed = cronometro.Elapsed;
                resultado.State = InstagramLoginState.TwoFactorRequired;
                resultado.CaaTwoFactor = true;
                resultado.Message = "Não foi possível concluir a verificação: " + ex.Message;
                CaaEstado = "2FA novo falhou em '" + CaaEstado + "': " + ex.Message;
                return resultado;
            }
        }

        // The context of the newer family, wherever it is: a plain JSON field, a field inside Bloks code escaped any number of times,
        // or a Bloks map of keys and values next to the entrypoint.
        private string ExtrairContextoNovo2Sv(JsonObject resposta)
        {
            var direto = ExtrairContextoDeDoisFatores(resposta);
            if (!string.IsNullOrWhiteSpace(direto) && direto.Length >= 8 && direto.IndexOf('(') < 0) return direto;

            var achado = System.Text.RegularExpressions.Regex.Match(TodoOTexto(resposta),
                @"two_step_verification_context(?:\\)*""\s*:\s*(?:\\)*""([A-Za-z0-9_\-:.=+/]{8,})");
            if (achado.Success) return achado.Groups[1].Value;

            var ancorado = ExtrairContextData(resposta, Novo2SvEntrypoint, "two_step_verification_context");
            if (!string.IsNullOrWhiteSpace(ancorado)) return ancorado;

            return ValorEmQualquerMapaBloks(resposta, "two_step_verification_context");
        }

        // Rocka — the value of a key in any Bloks map of the answer, wherever the map is: `(f4i (dkc "k1" "k2") (dkc "v1" "v2"))`.
        // The anchored search above wants the map right after an app's id; a real answer (2026-11-13) has the entrypoint and no map there.
        internal static string ValorEmQualquerMapaBloks(JsonObject resultado, string chave)
        {
            var strings = new List<string>();
            ColetarStrings(resultado, strings);
            foreach (var texto in strings)
            {
                if (texto.IndexOf(chave, StringComparison.Ordinal) < 0) continue;
                var pos = 0;
                while (true)
                {
                    var mapStart = texto.IndexOf("(f4i", pos, StringComparison.Ordinal);
                    if (mapStart < 0) break;
                    var expressao = ExpressaoParentizada(texto, mapStart);
                    if (string.IsNullOrEmpty(expressao)) { pos = mapStart + 4; continue; }
                    var grupos = new List<List<string>>();
                    var cursor = 0;
                    while (true)
                    {
                        var gStart = expressao.IndexOf("(dkc", cursor, StringComparison.Ordinal);
                        if (gStart < 0) break;
                        var grupo = ExpressaoParentizada(expressao, gStart);
                        if (string.IsNullOrEmpty(grupo)) break;
                        grupos.Add(LiteraisDeTexto(grupo));
                        cursor = gStart + grupo.Length;
                    }
                    for (var i = 0; i + 1 < grupos.Count; i++)
                    {
                        var idx = grupos[i].IndexOf(chave);
                        if (idx >= 0 && idx < grupos[i + 1].Count && grupos[i + 1][idx].Length >= 8) return grupos[i + 1][idx];
                    }
                    pos = mapStart + 4;   // maps inside this one are looked at too
                }
            }
            return null;
        }

        /// <summary>Rocka — what the answer to the password had about the two-step check, for the log: which marks, and the text around them.</summary>
        public string Caa2SvDiagnostico { get; private set; }

        private void Anotar2Sv(string textoBruto)
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var marca in new[] { "ap.two_step_verification.entrypoint_async", "www.two_step_verification.entrypoint", "two_step_verification_context",
                                              "context_data", "method_picker", "enter_totp_code", "(f4i", "(dkc", "totp", "whatsapp", "sms" })
                {
                    var n = 0;
                    for (var i = textoBruto.IndexOf(marca, StringComparison.OrdinalIgnoreCase); i >= 0; i = textoBruto.IndexOf(marca, i + marca.Length, StringComparison.OrdinalIgnoreCase)) n++;
                    sb.Append(marca).Append('=').Append(n).Append(' ');
                }
                sb.Append("| tamanho ").Append(textoBruto.Length);
                foreach (var ancora in new[] { "two_step_verification.entrypoint", "two_step_verification_context" })
                {
                    var em = textoBruto.IndexOf(ancora, StringComparison.OrdinalIgnoreCase);
                    if (em < 0) continue;
                    var de = Math.Max(0, em - 500);
                    sb.Append(" | perto de ").Append(ancora).Append(": ")
                      .Append(Diagnostics.Redactor.SafePreview(textoBruto.Substring(de, Math.Min(1600, textoBruto.Length - de)), 1600));
                }
                Caa2SvDiagnostico = sb.ToString();
            }
            catch (Exception ex) { Caa2SvDiagnostico = "sem diagnóstico: " + ex.Message; }
        }

        private Task<JsonObject> Ap2SvEntrypointAsync(string contextData)
        {
            var parametros = Obj(
                "client_input_params", Obj(
                    "auth_secure_device_id", string.Empty,
                    "accounts_list", new JsonArray(),
                    "has_whatsapp_installed", 0,
                    "family_device_id", _identity.PhoneId,
                    "machine_id", _mid ?? string.Empty),
                "server_params", Obj(
                    "use_open_instead_of_push", 0,
                    "context_data", contextData,
                    "INTERNAL__latency_qpl_marker_id", 36707139,
                    "INTERNAL__latency_qpl_instance_id", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    "device_id", _identity.DeviceGuid,
                    "use_close_instead_of_back", 0));
            return AcaoBloksAsync(Ap2SvEntrypoint, parametros);
        }

        private Task<JsonObject> Ap2SvAbrirCodeEntryAsync(string contextData)
        {
            var parametros = Obj(
                "client_input_params", Obj("aac", _caaAac),
                "server_params", Obj(
                    "context_data", contextData,
                    "show_close_button", 0,
                    "device_id", _identity.DeviceGuid,
                    "INTERNAL_INFRA_screen_id", "generic_code_entry",
                    "is_dismissable", 1));
            return AppBloksAsync(Ap2SvCodeEntry, parametros);
        }

        private Task<JsonObject> Ap2SvSubmitCodeAsync(string contextData, string codigo)
        {
            var parametros = Obj(
                "client_input_params", Obj(
                    "auth_secure_device_id", string.Empty,
                    "aac", _caaAac,
                    "code", codigo,
                    "family_device_id", _identity.PhoneId,
                    "device_id", _identity.AndroidId,
                    "machine_id", _mid ?? string.Empty),
                "server_params", Obj(
                    "context_data", contextData,
                    "INTERNAL__latency_qpl_marker_id", 36707139,
                    "INTERNAL__latency_qpl_instance_id", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    "device_id", _identity.DeviceGuid));
            return AcaoBloksAsync(Ap2SvCodeEntryAsync, parametros);
        }

        /// <summary>Requisição Bloks a `bloks/apps/{app}/` (não `async_action`).</summary>
        private async Task<JsonObject> AppBloksAsync(string app, JsonObject parametros)
        {
            var uri = new Uri(CaaRoot, "api/v1/bloks/apps/" + app + "/");
            var request = CreateRequest(HttpMethod.Post, uri);
            request.Content = new HttpFormUrlEncodedContent(EnvelopeBloks(parametros));
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                if ((uint)response.StatusCode != 429) _pacer.ForgetLastRejection();
                JsonObject json;
                if (!JsonObject.TryParse(body ?? string.Empty, out json))
                    throw new InvalidOperationException(
                        "O Instagram respondeu ao app Bloks '" + app + "' com uma página, não com dados.");
                return json;
            }
        }

        // =================================================================
        // O parser do código Bloks — o `context_data` de cada passo vem
        // encadeado ao id do próximo app, dentro de uma expressão em estilo
        // lisp. É porto direto do que o cliente de referência faz; a lógica é
        // frágil por natureza (formato interno da Meta), mas é a única forma
        // de obter o contexto sem rodar a VM do Bloks.
        // =================================================================
        internal static string ExtrairContextData(JsonObject resultado, string appId)
        {
            return ExtrairContextData(resultado, appId, "context_data");
        }

        internal static string ExtrairContextData(JsonObject resultado, string appId, string chave)
        {
            var strings = new List<string>();
            ColetarStrings(resultado, strings);

            foreach (var texto in strings)
            {
                var pos = 0;
                while (true)
                {
                    var achou = texto.IndexOf(appId, pos, StringComparison.Ordinal);
                    if (achou < 0) break;
                    var fimAncora = achou + appId.Length;
                    // A âncora não pode ser um prefixo de outro id (ex.: ..._async).
                    if (fimAncora < texto.Length && EhContinuacaoDeId(texto[fimAncora])) { pos = fimAncora; continue; }

                    var mapStart = texto.IndexOf("(f4i", fimAncora, StringComparison.Ordinal);
                    if (mapStart < 0) { pos = fimAncora; continue; }

                    // Se houver outro app Bloks antes do mapa, este não é o par.
                    var proximoApp = ProximoAppBloks(texto, fimAncora);
                    if (proximoApp >= 0 && proximoApp < mapStart) { pos = fimAncora; continue; }

                    var expressao = ExpressaoParentizada(texto, mapStart);
                    if (string.IsNullOrEmpty(expressao)) { pos = fimAncora; continue; }

                    var grupos = new List<List<string>>();
                    var cursor = 0;
                    while (true)
                    {
                        var gStart = expressao.IndexOf("(dkc", cursor, StringComparison.Ordinal);
                        if (gStart < 0) break;
                        var grupo = ExpressaoParentizada(expressao, gStart);
                        if (string.IsNullOrEmpty(grupo)) break;
                        grupos.Add(LiteraisDeTexto(grupo));
                        cursor = gStart + grupo.Length;
                    }

                    for (var i = 0; i + 1 < grupos.Count; i++)
                    {
                        var chaves = grupos[i];
                        var valores = grupos[i + 1];
                        var idx = chaves.IndexOf(chave);
                        if (idx >= 0 && idx < valores.Count) return valores[idx];
                    }
                    pos = fimAncora;
                }
            }
            return null;
        }

        private static bool EhContinuacaoDeId(char c)
        {
            return c == '_' || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }

        private static int ProximoAppBloks(string texto, int inicio)
        {
            var marca = texto.IndexOf("com.bloks.", inicio, StringComparison.Ordinal);
            if (marca <= 0) return marca;
            // Não conta se o caractere anterior faz parte de um identificador.
            var anterior = texto[marca - 1];
            return EhContinuacaoDeId(anterior) ? ProximoAppBloks(texto, marca + 10) : marca;
        }

        private static string ExpressaoParentizada(string valor, int inicio)
        {
            var profundidade = 0;
            var emString = false;
            var escapado = false;
            for (var i = inicio; i < valor.Length; i++)
            {
                var c = valor[i];
                if (emString)
                {
                    if (escapado) escapado = false;
                    else if (c == '\\') escapado = true;
                    else if (c == '"') emString = false;
                    continue;
                }
                if (c == '"') emString = true;
                else if (c == '(') profundidade++;
                else if (c == ')')
                {
                    profundidade--;
                    if (profundidade == 0) return valor.Substring(inicio, i - inicio + 1);
                }
            }
            return string.Empty;
        }

        private static List<string> LiteraisDeTexto(string valor)
        {
            var saida = new List<string>();
            var i = 0;
            while (i < valor.Length)
            {
                if (valor[i] != '"') { i++; continue; }
                int fim;
                var texto = LerTextoJson(valor, i, out fim);
                if (texto != null) saida.Add(texto);
                i = fim > i ? fim : i + 1;
            }
            return saida;
        }

        private static void ColetarStrings(IJsonValue valor, List<string> saida)
        {
            if (valor == null) return;
            switch (valor.ValueType)
            {
                case JsonValueType.String:
                    saida.Add(valor.GetString());
                    break;
                case JsonValueType.Object:
                    foreach (var par in valor.GetObject()) ColetarStrings(par.Value, saida);
                    break;
                case JsonValueType.Array:
                    foreach (var item in valor.GetArray()) ColetarStrings(item, saida);
                    break;
            }
        }

        private void InterpretarRespostaCaa(InstagramLoginResult resultado, JsonObject resposta)
        {
            if (AplicarRespostaDeLogin(resultado, resposta)) return;

            var textoBruto = TodoOTexto(resposta);

            // =========================================================
            // Fase 5.67 — a "casca de aprovação de dispositivo".
            //
            // O fluxo "é você que está tentando entrar?" devolve uma resposta
            // SEM sessão, sem contexto de 2FA e sem o entrypoint de 2FA
            // (`ap.two_step_verification.entrypoint`) — só as props
            // `override_login_success_action` / `fallback_triggered`. Uma
            // captura real (0.1.1.3) confirmou esse formato.
            //
            // Antes isto caía em BloksTwoFactorRequired e mandava a pessoa
            // "abrir o fluxo oficial de 2FA", o que não existe para este caso.
            // Reconhecendo a casca, a mensagem passa a ser a certa: aprovar no
            // outro aparelho e retomar — e a retomada dispara a ação de
            // sucesso (ver RetomarLoginCaaAsync).
            //
            // A distinção do 2FA REAL é o entrypoint da plataforma de 2FA
            // (`AP_2SV_ENTRYPOINT`), que é o mesmo critério do cliente de
            // referência.
            // =========================================================
            var temEntrypoint2Sv =
                textoBruto.IndexOf("two_step_verification.entrypoint", StringComparison.OrdinalIgnoreCase) >= 0;
            var ehCascaDeAprovacao =
                !temEntrypoint2Sv &&
                (textoBruto.IndexOf("override_login_success_action", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 textoBruto.IndexOf("CAA_LOGIN_FALLBACK", StringComparison.OrdinalIgnoreCase) >= 0);

            if (ehCascaDeAprovacao)
            {
                resultado.State = InstagramLoginState.ChallengeRequired;
                resultado.RequiresExternalFlow = true;
                resultado.AprovacaoDeDispositivoPendente = true;
                resultado.Message = "O Instagram enviou um aviso de \"é você?\" para os seus outros " +
                                    "aparelhos. Aprove lá e toque em \"Já confirmei\".";
                return;
            }

            // =========================================================
            // Fase 5.68 — 2FA moderno de verdade, concluído AQUI.
            //
            // A conta com 2FA por autenticador recebe o entrypoint da
            // verificação em duas etapas. Guardamos o `context_data` dele e
            // pedimos o código na tela de 2FA que o aplicativo já tem — sem
            // mandar ninguém para "o fluxo oficial". Ver
            // CompletarCaaDoisFatoresAsync.
            // =========================================================
            if (temEntrypoint2Sv)
            {
                var ctxEntrada = ExtrairContextData(resposta, Ap2SvEntrypoint);
                if (!string.IsNullOrWhiteSpace(ctxEntrada))
                {
                    _caa2SvEntryContext = ctxEntrada;
                    resultado.State = InstagramLoginState.TwoFactorRequired;
                    resultado.CaaTwoFactor = true;
                    resultado.TotpEnabled = true; // a tela do autenticador é a via desta conta
                    resultado.Message = "Digite o código do aplicativo autenticador (Google/Microsoft Authenticator).";
                    return;
                }
                // Rocka — the newer family of the same check: its context has another name.
                var ctxNovo = ExtrairContextoNovo2Sv(resposta);
                if (!string.IsNullOrWhiteSpace(ctxNovo))
                {
                    _caa2SvContextoNovo = ctxNovo;
                    resultado.State = InstagramLoginState.TwoFactorRequired;
                    resultado.CaaTwoFactor = true;
                    resultado.TotpEnabled = true;
                    resultado.Message = "Digite o código do aplicativo autenticador (Google/Microsoft Authenticator).";
                    CaaEstado = "2FA novo: contexto guardado (" + ctxNovo.Length + " caracteres)";
                    return;
                }
                // Entrypoint presente mas sem contexto extraível: cai no
                // caminho antigo em vez de mentir que dá para digitar.
                Anotar2Sv(textoBruto);
                CaaEstado = "2FA: entrypoint sem contexto legível";
                resultado.State = InstagramLoginState.BloksTwoFactorRequired;
                resultado.Message = "A conta pede verificação em duas etapas. " +
                                    "Conclua no fluxo oficial e volte para retomar o login.";
                return;
            }

            var contexto = ExtrairContextoDeDoisFatores(resposta);
            if (!string.IsNullOrWhiteSpace(contexto) && contexto.Length >= 8 && contexto.IndexOf('(') < 0)
            {
                // Rocka — the context is there, only without the entrypoint's name beside it: the code can be typed just the same.
                _caa2SvContextoNovo = contexto;
                resultado.State = InstagramLoginState.TwoFactorRequired;
                resultado.CaaTwoFactor = true;
                resultado.TotpEnabled = true;
                resultado.Message = "Digite o código do aplicativo autenticador (Google/Microsoft Authenticator).";
                return;
            }
            if (!string.IsNullOrWhiteSpace(contexto))
            {
                Anotar2Sv(textoBruto);
                resultado.State = InstagramLoginState.BloksTwoFactorRequired;
                resultado.TwoFactorIdentifier = contexto;
                resultado.Message = "A conta pede verificação em duas etapas. " +
                                    "Conclua no fluxo oficial e volte para retomar o login.";
                return;
            }

            if (textoBruto.IndexOf("checkpoint", StringComparison.OrdinalIgnoreCase) >= 0 ||
                textoBruto.IndexOf("challenge", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                resultado.State = InstagramLoginState.ChallengeRequired;
                resultado.RequiresExternalFlow = true;
                resultado.Message = "O Instagram pediu uma confirmação de segurança.";
                return;
            }

            // Só aqui a senha pode ser dada como recusada: o caminho moderno
            // respondeu e não entregou sessão nem etapa a cumprir.
            resultado.State = InstagramLoginState.BadPassword;
            resultado.CredentialsExplicitlyRejected =
                textoBruto.IndexOf("incorrect", StringComparison.OrdinalIgnoreCase) >= 0 ||
                textoBruto.IndexOf("senha", StringComparison.OrdinalIgnoreCase) >= 0 ||
                textoBruto.IndexOf("password you entered", StringComparison.OrdinalIgnoreCase) >= 0;
            resultado.Message = "O Instagram recusou o login desta conta também pelo caminho moderno.";
        }

        // =================================================================
        // A sessão vem serializada DUAS vezes dentro de `bloks_payload.action`:
        // uma string de código Bloks que contém uma string JSON que contém
        // outras strings JSON. Não é bonito, mas é o formato.
        // =================================================================
        private bool AplicarRespostaDeLogin(InstagramLoginResult resultado, JsonObject resposta)
        {
            var layout = GetObject(resposta, "layout");
            var payload = GetObject(layout, "bloks_payload");
            var acao = GetScalarString(payload, "action");
            if (string.IsNullOrWhiteSpace(acao)) return false;

            JsonObject envelope = null;
            var i = 0;
            while (i < acao.Length)
            {
                if (acao[i] != '"') { i++; continue; }
                int fim;
                var texto = LerTextoJson(acao, i, out fim);
                i = fim > i ? fim : i + 1;
                if (texto == null || texto.IndexOf("login_response", StringComparison.Ordinal) < 0) continue;
                JsonObject candidato;
                if (JsonObject.TryParse(texto, out candidato) && candidato.ContainsKey("login_response"))
                {
                    envelope = candidato;
                    break;
                }
            }
            if (envelope == null) return false;

            var cabecalhos = AnalisarObjetoEmTexto(GetScalarString(envelope, "headers"));
            var autorizacao = PrimeiroValor(cabecalhos, "IG-Set-Authorization", "ig-set-authorization");
            var cookiesCrus = GetScalarString(envelope, "cookies");
            var cookies = AnalisarCookies(cookiesCrus);

            string sessionId;
            cookies.TryGetValue("sessionid", out sessionId);
            if (string.IsNullOrWhiteSpace(autorizacao) && string.IsNullOrWhiteSpace(sessionId)) return false;

            foreach (var par in cookies)
            {
                try
                {
                    var cookie = new HttpCookie(par.Key, ".instagram.com", "/") { Value = par.Value };
                    _filter.CookieManager.SetCookie(cookie);
                }
                catch { /* um cookie ilegível não invalida a sessão */ }
            }

            if (!string.IsNullOrWhiteSpace(autorizacao)) _authorization = autorizacao;

            var rur = PrimeiroValor(cabecalhos, "IG-Set-IG-U-RUR", "ig-set-ig-u-rur");
            if (!string.IsNullOrWhiteSpace(rur)) _igURur = rur;
            var claim = PrimeiroValor(cabecalhos, "X-IG-Set-WWW-Claim", "x-ig-set-www-claim");
            if (!string.IsNullOrWhiteSpace(claim)) _wwwClaim = claim;

            string userId;
            if (!cookies.TryGetValue("ds_user_id", out userId) || string.IsNullOrWhiteSpace(userId))
            {
                var loginJson = AnalisarObjetoEmTexto(GetScalarString(envelope, "login_response"));
                loginJson.TryGetValue("pk", out userId);
                if (string.IsNullOrWhiteSpace(userId)) loginJson.TryGetValue("user_id", out userId);
            }
            if (!string.IsNullOrWhiteSpace(userId)) _userId = userId;

            resultado.State = InstagramLoginState.Success;
            resultado.UserId = _userId;
            resultado.Message = "Sessão obtida pelo login moderno.";
            resultado.Session = CaptureSession(resultado.Username, _userId);
            return true;
        }

        private static string PrimeiroValor(IDictionary<string, string> mapa, params string[] chaves)
        {
            foreach (var chave in chaves)
            {
                string valor;
                if (mapa.TryGetValue(chave, out valor) && !string.IsNullOrWhiteSpace(valor)) return valor;
            }
            return null;
        }

        /// <summary>Lê um objeto JSON que veio como TEXTO dentro de outro JSON.</summary>
        private static Dictionary<string, string> AnalisarObjetoEmTexto(string texto)
        {
            var mapa = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            JsonObject json;
            if (string.IsNullOrWhiteSpace(texto) || !JsonObject.TryParse(texto, out json)) return mapa;
            foreach (var par in json)
            {
                if (par.Value.ValueType == JsonValueType.String) mapa[par.Key] = par.Value.GetString();
                else mapa[par.Key] = par.Value.Stringify();
            }
            return mapa;
        }

        /// <summary>
        /// Separa os cookies do texto cru de `Set-Cookie`. Split por vírgula
        /// não serve: o campo `Expires` tem vírgula dentro.
        /// </summary>
        internal static Dictionary<string, string> AnalisarCookies(string cru)
        {
            var mapa = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(cru)) return mapa;

            foreach (var pedaco in cru.Split(new[] { "Set-Cookie:" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var primeiro = pedaco.Split(';')[0].Trim();
                var igual = primeiro.IndexOf('=');
                if (igual <= 0) continue;
                var nome = primeiro.Substring(0, igual).Trim();
                var valor = primeiro.Substring(igual + 1).Trim();
                if (nome.Length > 0 && valor.Length > 0) mapa[nome] = valor;
            }
            return mapa;
        }

        private string ExtrairContextoDeDoisFatores(JsonObject resposta)
        {
            var direto = FindScalarStringRecursive(resposta, "two_step_verification_context");
            if (!string.IsNullOrWhiteSpace(direto)) return direto;

            var acao = GetScalarString(GetObject(GetObject(resposta, "layout"), "bloks_payload"), "action");
            if (string.IsNullOrWhiteSpace(acao)) return null;
            var marca = acao.IndexOf("two_step_verification_context", StringComparison.Ordinal);
            if (marca < 0) return null;
            return PrimeiroTextoJson(acao, marca);
        }

        private static string TodoOTexto(JsonObject resposta)
        {
            try { return resposta == null ? string.Empty : resposta.Stringify(); }
            catch { return string.Empty; }
        }

        /// <summary>
        /// Lê o literal de texto JSON que começa em <paramref name="inicio"/> e
        /// devolve o valor já decodificado.
        /// </summary>
        internal static string LerTextoJson(string origem, int inicio, out int fim)
        {
            fim = inicio;
            if (origem == null || inicio >= origem.Length || origem[inicio] != '"') return null;

            var i = inicio + 1;
            while (i < origem.Length)
            {
                if (origem[i] == '\\') { i += 2; continue; }
                if (origem[i] == '"')
                {
                    fim = i + 1;
                    var literal = origem.Substring(inicio, fim - inicio);
                    try
                    {
                        var valor = JsonValue.Parse(literal);
                        return valor.ValueType == JsonValueType.String ? valor.GetString() : null;
                    }
                    catch { return null; }
                }
                i++;
            }
            return null;
        }

        /// <summary>Primeiro literal de texto JSON a partir de uma posição.</summary>
        internal static string PrimeiroTextoJson(string origem, int inicio)
        {
            for (var i = inicio; i < (origem == null ? 0 : origem.Length); i++)
            {
                if (origem[i] != '"') continue;
                int fim;
                var texto = LerTextoJson(origem, i, out fim);
                if (!string.IsNullOrWhiteSpace(texto)) return texto;
                if (fim > i) i = fim - 1;
            }
            return null;
        }

        private static bool BuscarBooleanoRecursivo(IJsonValue valor, string chave)
        {
            if (valor == null) return false;
            if (valor.ValueType == JsonValueType.Object)
            {
                var obj = valor.GetObject();
                foreach (var par in obj)
                {
                    if (string.Equals(par.Key, chave, StringComparison.OrdinalIgnoreCase) &&
                        par.Value.ValueType == JsonValueType.Boolean && par.Value.GetBoolean())
                        return true;
                    if (BuscarBooleanoRecursivo(par.Value, chave)) return true;
                }
            }
            else if (valor.ValueType == JsonValueType.Array)
            {
                foreach (var item in valor.GetArray())
                    if (BuscarBooleanoRecursivo(item, chave)) return true;
            }
            return false;
        }

        // ---- construtores compactos de JSON ----

        private static JsonObject Obj(params object[] pares)
        {
            var obj = new JsonObject();
            for (var i = 0; i + 1 < pares.Length; i += 2)
                obj[Convert.ToString(pares[i], CultureInfo.InvariantCulture)] = Valor(pares[i + 1]);
            return obj;
        }

        private static JsonArray Arr(params object[] itens)
        {
            var arr = new JsonArray();
            foreach (var item in itens) arr.Add(Valor(item));
            return arr;
        }

        private static IJsonValue Valor(object valor)
        {
            if (valor == null) return JsonValue.CreateNullValue();
            var jv = valor as IJsonValue;
            if (jv != null) return jv;
            if (valor is bool) return JsonValue.CreateBooleanValue((bool)valor);
            if (valor is int) return JsonValue.CreateNumberValue((int)valor);
            if (valor is long) return JsonValue.CreateNumberValue((long)valor);
            if (valor is double) return JsonValue.CreateNumberValue((double)valor);
            return JsonValue.CreateStringValue(Convert.ToString(valor, CultureInfo.InvariantCulture));
        }
    }
}

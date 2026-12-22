using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    public enum InstagramChallengeStep
    {
        Unknown,
        /// <summary>O servidor quer que o usuário escolha e-mail ou SMS.</summary>
        ChooseMethod,
        /// <summary>O código foi enviado; falta digitá-lo.</summary>
        AwaitingCode,
        /// <summary>Challenge concluído — o login pode ser repetido.</summary>
        Completed,
        /// <summary>Código recusado; pode tentar de novo.</summary>
        WrongCode,
        /// <summary>
        /// Fase 5.63 — o Instagram não quer um código: quer uma senha nova.
        /// É o checkpoint que aparece depois de o login ser marcado como
        /// suspeito, e até aqui era um beco sem saída dentro do aplicativo.
        /// </summary>
        ChangePassword,
        /// <summary>A senha nova foi recusada (curta demais, fraca, igual à anterior).</summary>
        PasswordRejected,
        /// <summary>Não dá para concluir por aqui (fluxo Bloks/web).</summary>
        NotSupported,
        Failed
    }

    public sealed class InstagramChallengeState
    {
        public InstagramChallengeStep Step { get; set; }
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public string ApiPath { get; set; }
        public bool EmailAvailable { get; set; }
        public bool SmsAvailable { get; set; }
        public string EmailHint { get; set; }
        public string PhoneHint { get; set; }
        public IList<string> RootKeys { get; set; } = new List<string>();
        public string RawBodyPreview { get; set; }

        public string ToSafeLog()
        {
            var text = "Checkpoint: " + Step + " | HTTP " + StatusCode;
            if (EmailAvailable || SmsAvailable)
                text += " | métodos: " + (EmailAvailable ? "e-mail " : string.Empty) +
                        (SmsAvailable ? "SMS" : string.Empty);
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            if (RootKeys.Count > 0) text += " | raiz: " + string.Join(", ", RootKeys);
            if (!string.IsNullOrWhiteSpace(RawBodyPreview)) text += "\nResposta: " + RawBodyPreview;
            return text;
        }
    }

    /// <summary>
    /// Fase 5.15 — checkpoint por código, dentro do aplicativo.
    ///
    /// Até aqui o Insta10 apenas DETECTAVA o checkpoint e mandava o usuário
    /// resolver no aplicativo oficial ou no navegador. Num Lumia que é o único
    /// aparelho da pessoa, isso é um beco sem saída.
    ///
    /// O cliente oficial resolve o checkpoint por uma tela Bloks embutida.
    /// `WebView` é proibido no build 15063, então aqui o fluxo é nativo, usando
    /// o caminho clássico da API:
    ///
    ///   1. GET  no `api_path` que veio na resposta do login → diz quais formas
    ///      de verificação existem (e-mail = 1, SMS = 0).
    ///   2. POST no mesmo caminho com `choice` → dispara o envio do código.
    ///   3. POST no mesmo caminho com `security_code` → conclui.
    ///
    /// IMPORTANTE, e é o motivo de este arquivo existir: isto NÃO contorna a
    /// verificação. Ele apenas apresenta ao usuário a mesma verificação que o
    /// Instagram pediu, para que ela possa ser respondida no aparelho que a
    /// pessoa tem em mãos. Se o servidor exigir o fluxo Bloks, o cliente diz
    /// isso e para — não há tentativa de driblar a exigência.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        private string _challengePath;
        private Uri _challengeBrowserUri;

        // =================================================================
        // Fase 5.63 — o `challenge_context`.
        //
        // Valor OPACO emitido pelo servidor. Não é para ser decodificado nem
        // construído: é devolvido exatamente como chegou. O passo de troca de
        // senha depende dele, e ele pode chegar em dois lugares — na resposta
        // do login (dentro do objeto `challenge`) ou na resposta do próprio
        // checkpoint. Por isso é capturado nos dois.
        // =================================================================
        private string _challengeContext;

        public bool HasPendingChallenge
        {
            get { return !string.IsNullOrWhiteSpace(_challengePath); }
        }

        public bool HasChallengeContext
        {
            get { return !string.IsNullOrWhiteSpace(_challengeContext); }
        }

        public void RememberChallengePath(string apiPath)
        {
            _challengePath = NormalizeChallengePath(apiPath);
            _challengeBrowserUri = BuildChallengeBrowserUri(apiPath, _challengePath);
        }

        /// <summary>
        /// Guarda o contexto opaco do checkpoint. Só sobrescreve com um valor
        /// de verdade — uma resposta que não traga o campo não pode apagar o
        /// que já foi capturado antes.
        /// </summary>
        internal void RememberChallengeContext(string contexto)
        {
            if (!string.IsNullOrWhiteSpace(contexto)) _challengeContext = contexto;
        }

        public Uri GetPendingChallengeBrowserUri()
        {
            return _challengeBrowserUri ?? new Uri("https://www.instagram.com/accounts/login/");
        }

        public void ForgetChallenge()
        {
            _challengePath = null;
            _challengeBrowserUri = null;
            _challengeContext = null;
        }

        // =================================================================
        // Fase 5.63 — a troca de senha exigida pelo checkpoint.
        //
        // POR QUE ESTE PASSO EXISTE
        //
        // Quando o Instagram marca um login como suspeito, parte das contas
        // não recebe pedido de código: recebe `step_name: change_password`, ou
        // seja, "escolha uma senha nova para continuar". Até a 5.62 esse passo
        // caía em `Unknown` -> `Failed`, e a tela dizia que não foi possível
        // concluir. A pessoa ficava sem saída DENTRO do aplicativo e precisava
        // de outro aparelho — que num Lumia que é o único telefone da pessoa
        // é o mesmo que não ter saída.
        //
        // COMO O CLIENTE OFICIAL FAZ
        //
        // Não é pelo caminho clássico `api/v1/challenge/...`. É um destino
        // Bloks, com a senha nova nos DOIS campos e o contexto opaco devolvido
        // sem alteração:
        //
        //   POST api/v1/bloks/apps/com.instagram.challenge.navigation.take_challenge/
        //     challenge_context      = <opaco, como veio>
        //     enc_new_password1      = #PWD_INSTAGRAM:4:...
        //     enc_new_password2      = #PWD_INSTAGRAM:4:...   (mesmo valor)
        //     _uuid, bk_client_context, bloks_versioning_id
        //     has_follow_up_screens  = 0
        //
        // Form-urlencoded, SEM `signed_body`/SIGNATURE — diferente do resto do
        // login. A criptografia é a mesma que o projeto já tem desde sempre
        // (`InstagramPasswordEncryptor`), sem uma linha de código novo.
        //
        // O QUE ISTO NÃO É
        //
        // Não contorna o checkpoint. É a mesma exigência que o Instagram fez,
        // apresentada no aparelho que a pessoa tem na mão. A senha nova é
        // escolhida por ela, vai criptografada e não é gravada em lugar nenhum.
        // =================================================================
        private const string CaminhoTrocaDeSenha =
            "api/v1/bloks/apps/com.instagram.challenge.navigation.take_challenge/";

        /// <summary>
        /// Envia a senha nova exigida pelo checkpoint. Devolve
        /// <see cref="InstagramChallengeStep.Completed"/> quando o Instagram
        /// aceita — e nesse ponto a senha ANTIGA deixou de valer.
        /// </summary>
        public async Task<InstagramChallengeState> SubmitNewPasswordAsync(string novaSenha)
        {
            var state = new InstagramChallengeState();

            if (!HasChallengeContext)
            {
                state.Step = InstagramChallengeStep.Failed;
                state.Message = "O Instagram pediu uma senha nova, mas não enviou o contexto " +
                                "necessário para concluir aqui. Conclua na página oficial.";
                return state;
            }
            if (string.IsNullOrEmpty(novaSenha) || novaSenha.Length < 6)
            {
                // O próprio Instagram recusa abaixo de 6; barrar aqui evita
                // gastar uma tentativa de checkpoint com algo que já se sabe.
                state.Step = InstagramChallengeStep.PasswordRejected;
                state.Message = "A senha nova precisa ter pelo menos 6 caracteres.";
                return state;
            }

            string senhaCriptografada;
            try
            {
                var chave = await FetchPasswordEncryptionKeyAsync();
                senhaCriptografada = InstagramPasswordEncryptor.Encrypt(novaSenha, chave);
            }
            catch (Exception ex)
            {
                state.Step = InstagramChallengeStep.Failed;
                state.Message = ex.Message;
                return state;
            }

            var contextoBloks = new JsonObject();
            contextoBloks["bloks_version"] = JsonValue.CreateStringValue(_profile.BloksVersioningId);
            contextoBloks["styles_id"] = JsonValue.CreateStringValue("instagram");

            var data = new Dictionary<string, string>
            {
                ["challenge_context"] = _challengeContext,
                ["enc_new_password1"] = senhaCriptografada,
                ["enc_new_password2"] = senhaCriptografada,
                ["_uuid"] = _identity.DeviceGuid,
                ["has_follow_up_screens"] = "0",
                ["bk_client_context"] = contextoBloks.Stringify(),
                ["bloks_versioning_id"] = _profile.BloksVersioningId
            };

            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, CaminhoTrocaDeSenha));
            request.Content = new HttpFormUrlEncodedContent(data);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                // 400 aqui é resposta de negócio (senha fraca, por exemplo), não
                // excesso de ritmo. Mesmo raciocínio da 5.59 no login.
                if ((uint)response.StatusCode != 429) _pacer.ForgetLastRejection();
                InterpretarTrocaDeSenha(state, (uint)response.StatusCode, body);
                return state;
            }
        }

        private void InterpretarTrocaDeSenha(InstagramChallengeState state, uint statusCode, string body)
        {
            state.StatusCode = statusCode;
            state.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 300);

            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                state.Step = InstagramChallengeStep.Failed;
                state.Message = "O Instagram respondeu com uma página, não com dados. " +
                                "Esta troca de senha precisa ser concluída na página oficial.";
                return;
            }

            var status = GetString(root, "status");
            var mensagem = GetString(root, "message");
            if (string.IsNullOrWhiteSpace(mensagem))
                mensagem = FindScalarStringRecursive(root, "error_message");

            if (string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase))
            {
                state.Step = InstagramChallengeStep.Completed;
                state.Message = "Senha alterada. Entre novamente usando a senha NOVA.";
                // A senha guardada em memória para retomar o login é a ANTIGA,
                // e ela acabou de deixar de valer. Reenviá-la produziria uma
                // recusa — e mais uma tentativa marcada. Ver ClearPendingLoginState.
                ClearPendingLoginState();
                ForgetChallenge();
                return;
            }

            // Recusas típicas: senha curta, fraca, ou igual a uma anterior.
            var texto = (mensagem ?? string.Empty).ToLowerInvariant();
            if (statusCode == 400 || texto.Contains("password") || texto.Contains("senha"))
            {
                state.Step = InstagramChallengeStep.PasswordRejected;
                state.Message = string.IsNullOrWhiteSpace(mensagem)
                    ? "O Instagram recusou essa senha. Tente outra, mais longa e diferente das anteriores."
                    : mensagem;
                return;
            }

            state.Step = InstagramChallengeStep.Failed;
            state.Message = string.IsNullOrWhiteSpace(mensagem)
                ? "Não foi possível concluir a troca de senha por aqui."
                : mensagem;
        }

        /// <summary>Passo 1 — descobrir quais formas de verificação existem.</summary>
        public async Task<InstagramChallengeState> LoadChallengeAsync()
        {
            var state = new InstagramChallengeState();
            if (!HasPendingChallenge)
            {
                state.Step = InstagramChallengeStep.Failed;
                state.Message = "Nenhum checkpoint pendente nesta sessão.";
                return state;
            }

            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, _challengePath));
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                // `podeConcluir: false` — ver o comentário em InterpretChallengeBody.
                // Este passo só CONSULTA o checkpoint; ele nunca conclui nada.
                InterpretChallengeBody(state, (uint)response.StatusCode, body, false);

                if (state.Step == InstagramChallengeStep.Unknown)
                    state.Step = state.EmailAvailable || state.SmsAvailable
                        ? InstagramChallengeStep.ChooseMethod
                        : InstagramChallengeStep.NotSupported;
                return state;
            }
        }

        /// <summary>Passo 2 — pedir o envio do código. useSms=false envia por e-mail.</summary>
        public async Task<InstagramChallengeState> RequestChallengeCodeAsync(bool useSms)
        {
            var state = new InstagramChallengeState();
            if (!HasPendingChallenge)
            {
                state.Step = InstagramChallengeStep.Failed;
                state.Message = "Nenhum checkpoint pendente nesta sessão.";
                return state;
            }

            // 0 = SMS, 1 = e-mail. É a convenção do endpoint clássico.
            var data = new Dictionary<string, string>
            {
                ["choice"] = useSms ? "0" : "1",
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["guid"] = _identity.DeviceGuid,
                ["_csrftoken"] = GetCookieValue("csrftoken")
            };
            return await PostChallengeAsync(data, InstagramChallengeStep.AwaitingCode);
        }

        /// <summary>Passo 3 — enviar o código que o usuário recebeu.</summary>
        public async Task<InstagramChallengeState> SubmitChallengeCodeAsync(string code)
        {
            var state = new InstagramChallengeState();
            if (!HasPendingChallenge)
            {
                state.Step = InstagramChallengeStep.Failed;
                state.Message = "Nenhum checkpoint pendente nesta sessão.";
                return state;
            }

            var limpo = NormalizeVerificationCode(code);
            if (limpo.Length < 4)
            {
                state.Step = InstagramChallengeStep.WrongCode;
                state.Message = "Digite o código recebido.";
                return state;
            }

            var data = new Dictionary<string, string>
            {
                ["security_code"] = limpo,
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["guid"] = _identity.DeviceGuid,
                ["_csrftoken"] = GetCookieValue("csrftoken")
            };
            return await PostChallengeAsync(data, InstagramChallengeStep.Completed);
        }

        private async Task<InstagramChallengeState> PostChallengeAsync(
            IDictionary<string, string> data, InstagramChallengeStep passoEsperado)
        {
            var state = new InstagramChallengeState();
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, _challengePath));
            request.Content = new HttpFormUrlEncodedContent(data);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                InterpretChallengeBody(state, (uint)response.StatusCode, body,
                    passoEsperado == InstagramChallengeStep.Completed);

                if (state.Step == InstagramChallengeStep.Unknown)
                {
                    var ok = state.StatusCode >= 200 && state.StatusCode < 300;
                    state.Step = ok ? passoEsperado : InstagramChallengeStep.Failed;
                }
                if (state.Step == InstagramChallengeStep.Completed) ForgetChallenge();
                return state;
            }
        }

        /// <param name="podeConcluir">
        /// Fase 5.59.1 — ESTE parâmetro é a correção do login em loop.
        ///
        /// Até aqui, QUALQUER resposta com `status: ok` e sem `step_name` era
        /// lida como "checkpoint concluído". Só que `status: ok` numa CONSULTA
        /// significa apenas que a requisição deu certo. O resultado era o ciclo
        /// que apareceu no aparelho:
        ///
        ///   login → checkpoint → consulta o checkpoint → "concluído" →
        ///   retoma o login → checkpoint → consulta → "concluído" → ...
        ///
        /// A tela ficava presa em "Confirmação concluída. Retomando o login…"
        /// e cada volta disparava uma rodada inteira de requisições. Não era só
        /// um incômodo visual: é o padrão de tráfego que faz o Instagram
        /// restringir a conta.
        ///
        /// Conclusão agora exige uma AÇÃO: só o envio do código pode terminar
        /// em `Completed`. Uma consulta jamais conclui.
        /// </param>
        private void InterpretChallengeBody(
            InstagramChallengeState state, uint statusCode, string body, bool podeConcluir)
        {
            state.StatusCode = statusCode;

            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                // Resposta em HTML significa fluxo web/Bloks — não dá para
                // concluir aqui, e dizer isso é melhor que falhar em silêncio.
                state.Step = InstagramChallengeStep.NotSupported;
                state.Message = "O Instagram respondeu com uma página, não com dados. " +
                                "Este checkpoint precisa ser concluído no aplicativo oficial ou no navegador.";
                state.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 300);
                return;
            }

            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!state.RootKeys.Contains(pair.Key)) state.RootKeys.Add(pair.Key);
            }

            state.Message = GetString(root, "message");
            var status = GetString(root, "status");
            var acao = GetString(root, "action");
            var tipoErro = GetString(root, "error_type");

            // Fase 5.63 — o contexto opaco pode chegar em qualquer resposta do
            // checkpoint. Capturar sempre, sobrescrevendo só com valor real.
            RememberChallengeContext(GetScalarString(root, "challenge_context"));
            if (!HasChallengeContext)
                RememberChallengeContext(FindScalarStringRecursive(root, "challenge_context"));

            // Formas de verificação disponíveis.
            var stepData = GetObject(root, "step_data") ?? FindObjectRecursive(root, "step_data");
            if (stepData != null)
            {
                state.EmailHint = GetString(stepData, "email");
                if (string.IsNullOrWhiteSpace(state.EmailHint))
                    state.EmailHint = GetString(stepData, "obfuscated_email");
                state.PhoneHint = GetString(stepData, "phone_number");
                if (string.IsNullOrWhiteSpace(state.PhoneHint))
                    state.PhoneHint = GetString(stepData, "obfuscated_phone_number");
                state.EmailAvailable = !string.IsNullOrWhiteSpace(state.EmailHint) ||
                                       GetBool(stepData, "email_available");
                state.SmsAvailable = !string.IsNullOrWhiteSpace(state.PhoneHint) ||
                                     GetBool(stepData, "sms_available");
            }

            var stepName = GetString(root, "step_name");
            if (string.IsNullOrWhiteSpace(stepName))
                stepName = FindScalarStringRecursive(root, "step_name");
            if (string.Equals(stepName, "select_verify_method", StringComparison.OrdinalIgnoreCase))
                state.Step = InstagramChallengeStep.ChooseMethod;
            else if (string.Equals(stepName, "verify_code", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(stepName, "verify_email", StringComparison.OrdinalIgnoreCase))
                state.Step = InstagramChallengeStep.AwaitingCode;
            // =========================================================
            // Fase 5.63 — o checkpoint que pede senha nova.
            //
            // Este é o passo que a 5.62 identificou como beco sem saída: o
            // Instagram não quer um código, quer que a pessoa escolha outra
            // senha. Sem contexto opaco não há como concluir por aqui, e aí
            // a página oficial continua sendo a saída — dizer isso é melhor
            // que oferecer um campo que não funcionaria.
            // =========================================================
            else if (string.Equals(stepName, "change_password", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(stepName, "reset_password", StringComparison.OrdinalIgnoreCase))
            {
                if (HasChallengeContext)
                {
                    state.Step = InstagramChallengeStep.ChangePassword;
                    state.Message = "O Instagram exige uma senha nova para liberar esta conta.";
                }
                else
                {
                    state.Step = InstagramChallengeStep.NotSupported;
                    state.Message = "O Instagram exige uma senha nova, mas não enviou o contexto " +
                                    "necessário para concluir aqui. Use a página oficial.";
                }
            }
            else if (string.Equals(stepName, "delta_login_review", StringComparison.OrdinalIgnoreCase))
            {
                state.Step = InstagramChallengeStep.NotSupported;
                state.Message = "Este checkpoint pede a revisão de um login recente. " +
                                "Confirme no aplicativo oficial e depois entre aqui de novo.";
            }

            if (podeConcluir &&
                (string.Equals(acao, "close", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase) &&
                     string.IsNullOrWhiteSpace(stepName)))
            {
                state.Step = InstagramChallengeStep.Completed;
                if (string.IsNullOrWhiteSpace(state.Message))
                    state.Message = "Checkpoint concluído. Entre novamente.";
            }
            else if (!podeConcluir && state.Step == InstagramChallengeStep.Unknown &&
                     string.IsNullOrWhiteSpace(stepName) &&
                     !state.EmailAvailable && !state.SmsAvailable)
            {
                // Consulta que não ofereceu nenhuma forma de código e não
                // nomeou um passo: não dá para seguir por aqui. Antes isto
                // virava "concluído" e alimentava o ciclo.
                state.Step = InstagramChallengeStep.NotSupported;
                state.Message = "Esta confirmação não pode ser concluída pelo caminho clássico. " +
                                "Abra a página oficial do Instagram, conclua a verificação e volte.";
            }

            var combinado = ((tipoErro ?? string.Empty) + " " + (state.Message ?? string.Empty)).ToLowerInvariant();
            if (combinado.Contains("invalid") && combinado.Contains("code"))
            {
                state.Step = InstagramChallengeStep.WrongCode;
                if (string.IsNullOrWhiteSpace(state.Message))
                    state.Message = "Código incorreto. Confira e tente de novo.";
            }

            if (state.Step == InstagramChallengeStep.Unknown &&
                string.Equals(status, "fail", StringComparison.OrdinalIgnoreCase))
            {
                state.Step = InstagramChallengeStep.Failed;
                state.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 400);
            }
        }

        private static Uri BuildChallengeBrowserUri(string original, string normalizedApiPath)
        {
            // Fase 5.59.1 — CORREÇÃO DA 5.59.
            //
            // Na 5.59 eu descartei as URLs de `auth_platform` supondo que não
            // fossem navegáveis. Estava errado, e a evidência é direta: a
            // página `instagram.com/auth_platform/codeentry/?apc=...` abre
            // normalmente no navegador e pede o código enviado por e-mail.
            //
            // O que NÃO pode ser perdido é o parâmetro `apc`: ele identifica
            // ESTA tentativa de confirmação. Sem ele a página não sabe o que
            // verificar, e era exatamente isso que a versão anterior fazia ao
            // mandar todo mundo para a tela de login genérica.
            Uri absolute;
            if (Uri.TryCreate(original ?? string.Empty, UriKind.Absolute, out absolute) &&
                IsTrustedInstagramHost(absolute.Host))
            {
                var path = absolute.AbsolutePath ?? string.Empty;
                if (path.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase))
                    path = path.Substring("/api/v1".Length);
                if (!path.StartsWith("/")) path = "/" + path;
                return new Uri("https://www.instagram.com" + path + absolute.Query);
            }

            // Caminho relativo (ex.: "/auth_platform/codeentry/?apc=..."). Aqui
            // usamos o texto ORIGINAL, não o normalizado: a normalização joga
            // fora a query, e a query é o que identifica a confirmação.
            var relativo = (original ?? string.Empty).Trim();
            if (relativo.Length > 0 && !relativo.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                if (!relativo.StartsWith("/")) relativo = "/" + relativo;
                if (relativo.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase))
                    relativo = relativo.Substring("/api/v1".Length);

                Uri montada;
                if (Uri.TryCreate("https://www.instagram.com" + relativo, UriKind.Absolute, out montada))
                    return montada;
            }

            var normalized = normalizedApiPath ?? string.Empty;
            if (normalized.StartsWith("api/v1/", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring("api/v1/".Length);
            if (normalized.StartsWith("challenge/", StringComparison.OrdinalIgnoreCase))
                return new Uri("https://www.instagram.com/" + normalized);

            return null;
        }

        private static bool IsTrustedInstagramHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            return string.Equals(host, "instagram.com", StringComparison.OrdinalIgnoreCase) ||
                   host.EndsWith(".instagram.com", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeChallengePath(string apiPath)
        {
            if (string.IsNullOrWhiteSpace(apiPath)) return null;
            var caminho = apiPath.Trim();
            if (caminho.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                Uri absoluta;
                if (Uri.TryCreate(caminho, UriKind.Absolute, out absoluta))
                    caminho = absoluta.AbsolutePath;
            }
            caminho = caminho.TrimStart('/');
            // O api_path costuma vir como "challenge/12345/abcdef/".
            if (!caminho.StartsWith("api/v1/", StringComparison.OrdinalIgnoreCase))
                caminho = "api/v1/" + caminho;
            if (!caminho.EndsWith("/")) caminho += "/";
            return caminho;
        }
    }
}

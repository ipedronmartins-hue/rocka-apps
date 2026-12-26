using Insta10.ProtocolProbe.Diagnostics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Insta10.ProtocolProbe.Protocol
{
    public sealed partial class InstagramProbeClient : IDisposable
    {
        private static readonly Uri ApiRoot = new Uri("https://i.instagram.com/");
        private static readonly Uri WebRoot = new Uri("https://www.instagram.com/");
        private readonly InstagramCompatibilityProfile _profile;
        private readonly DeviceIdentity _identity;
        private readonly HttpBaseProtocolFilter _filter;
        private readonly HttpClient _http;
        private string _authorization;
        private string _directRegionHint;
        private string _mid;
        private string _wwwClaim = "0";
        private string _igURur;
        private string _userId;
        // Fase 4.4 (Prioridade 6): um cliente movel real usa UM session_id para
        // toda a sessao do aplicativo. Ate a 4.3 o Feed e os Stories geravam GUIDs
        // independentes (_clientSessionId e _traySessionId), o que e uma
        // inconsistencia de fingerprint gratuita. Agora ha um so.
        //
        // Fase 5.32: "um so" nao bastava, porque era `readonly` de INSTANCIA — e
        // `RecreateClient()` roda em toda restauracao de sessao e em todo login,
        // criando um cliente novo e portanto um `session_id` novo. Na pratica,
        // cada abertura do aplicativo declarava uma sessao diferente. Agora vem
        // do AppSession, que sobrevive ao RecreateClient e so roda quando deve.
        private string _sessionId { get { return AppSession.SessionId; } }
        // Fase 5.4: toda requisicao passa por aqui. Ver RequestPacer.cs para o
        // porque — resumidamente, o aplicativo estava produzindo rajadas com
        // intervalos identicos, que e a assinatura mais obvia de automacao.
        private readonly RequestPacer _pacer = new RequestPacer();

        public string PacerState { get { return _pacer.DescribeState(); } }

        // =================================================================
        // Fase 5.36 — "visto" pela posicao de leitura, nao pelo que baixou.
        //
        // Ate aqui, `client_seen_store_media_list`/`seen_posts` era construido
        // por `NoteSeenMedia`, chamado apos CADA pagina — ou seja, marcava
        // como "visto" tudo que o cliente ja tinha BAIXADO, mesmo publicacoes
        // que a pessoa nunca rolou ate ver. E semantica errada: "visto" para
        // o Instagram significa passado pelos olhos, nao presente na memoria
        // do aparelho.
        //
        // O Winsta11 acerta isso assim: `GetSeenMediaIds()` olha o INDICE do
        // item marcado como "em reproducao" na lista e devolve so os IDs
        // ACIMA dele — o que a pessoa efetivamente rolou e passou.
        //
        // Esta classe nao tem acesso a interface (fica em Protocol/, a UI
        // fica em MainPage.xaml.cs), entao a leitura da posicao de rolagem
        // vem de fora, por este delegado. Quando nao esta plugado (Reels,
        // testes isolados, ou telas que ainda nao tem rolagem rastreada), o
        // comportamento cai para o antigo — `NoteSeenMedia` continua
        // acumulando por baixo, e `BuildSeenMediaList` usa aquele acumulo.
        // Nada quebra se o provedor nao existir; ele so melhora a precisao
        // quando existe.
        // =================================================================
        public Func<IEnumerable<string>> SeenMediaProvider { get; set; }

        // =================================================================
        // Fase 5.32 — parada dura quando o Instagram sinaliza restricao.
        //
        // O RequestPacer recua em 429/400/403, mas recuar e continuar
        // tentando. Quando a resposta e `feedback_required`,
        // `checkpoint_required` ou `challenge_required`, o servidor nao esta
        // pedindo para ir mais devagar: esta dizendo que a conta foi
        // restringida. Insistir em ritmo lento e o que transforma 24 h de
        // restricao em algo pior.
        //
        // A partir daqui as cargas AUTOMATICAS param. O usuario continua
        // podendo forcar uma atualizacao na mao — a decisao e dele, mas
        // informada.
        // =================================================================
        public bool ContaRestrita { get; private set; }
        public string RestricaoMotivo { get; private set; }

        public void LimparRestricao()
        {
            ContaRestrita = false;
            RestricaoMotivo = null;
        }

        private void NotarPossivelRestricao(uint statusCode, string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return;

            string motivo = null;
            if (body.IndexOf("feedback_required", StringComparison.OrdinalIgnoreCase) >= 0)
                motivo = "O Instagram respondeu 'feedback_required': a conta está com ações limitadas.";
            else if (body.IndexOf("checkpoint_required", StringComparison.OrdinalIgnoreCase) >= 0)
                motivo = "O Instagram pediu verificação de segurança (checkpoint) para esta conta.";
            else if (body.IndexOf("challenge_required", StringComparison.OrdinalIgnoreCase) >= 0)
                motivo = "O Instagram pediu um desafio de verificação para esta conta.";
            else if (body.IndexOf("consent_required", StringComparison.OrdinalIgnoreCase) >= 0)
                motivo = "O Instagram está pedindo um consentimento pendente na conta.";
            else if (statusCode == 429)
                motivo = "O Instagram respondeu 429: requisições demais em pouco tempo.";

            if (motivo == null) return;

            ContaRestrita = true;
            RestricaoMotivo = motivo;
        }

        // Marcado pela camada de interface enquanto um gesto do usuario esta sendo
        // atendido. Ver MainPage.GuardAsync.
        private int _interactiveDepth;
        public void BeginInteractive() { _interactiveDepth++; }
        public void EndInteractive() { if (_interactiveDepth > 0) _interactiveDepth--; }

        private async Task<HttpResponseMessage> SendPacedAsync(
            HttpRequestMessage request,
            HttpCompletionOption option = HttpCompletionOption.ResponseContentRead)
        {
            return await SendPacedAsync(_http, request, option);
        }

        private async Task<HttpResponseMessage> SendPacedAsync(
            HttpClient client,
            HttpRequestMessage request,
            HttpCompletionOption option = HttpCompletionOption.ResponseContentRead,
            System.Threading.CancellationToken stop = default(System.Threading.CancellationToken),
            Func<bool> leaving = null)
        {
            await _pacer.WaitTurnAsync(_interactiveDepth > 0, stop);
            // Rocka: asked at the last moment before it leaves; "no" (given up meanwhile) and it is never sent
            if (leaving != null && !leaving()) throw new OperationCanceledException();
            // Fase 5.61 — o cronômetro alimenta os cabeçalhos de banda. Só
            // mede o envio em si: a espera do pacer, acima, não é rede.
            var cronometro = Stopwatch.StartNew();
            // a request that never answers must not hold the feed or the inbox for ever (uploads get longer)
            double seconds = 30;
            if (request.Method.Method != "GET")
            {
                ulong size;
                seconds = 90 + (request.Content != null && request.Content.TryComputeLength(out size) ? size / 50000.0 : 0);   // and 50 KB a second
            }
            HttpResponseMessage response;
            try
            {
                using (var limit = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(seconds));
                    response = await client.SendRequestAsync(request, option).AsTask(limit.Token);
                }
            }
            catch (TaskCanceledException)
            {
                throw new TimeoutException(request.Method.Method == "GET"
                    ? "O Instagram demorou demasiado a responder."
                    : "O Instagram demorou demasiado a responder. Pode ter sido enviado: confirma antes de repetir.");
            }
            cronometro.Stop();
            _pacer.NoteResponse((uint)response.StatusCode);
            NotarBanda(response, cronometro.Elapsed.TotalMilliseconds);
            return response;
        }

        /// <summary>
        /// Soma o que esta resposta trouxe ao acumulado da sessão. Usa o
        /// `Content-Length` quando o servidor informa — é o único tamanho
        /// disponível sem forçar a leitura do corpo, e as requisições que usam
        /// `ResponseHeadersRead` não devem ser forçadas a ler.
        /// </summary>
        private static void NotarBanda(HttpResponseMessage response, double milissegundos)
        {
            try
            {
                if (response == null || response.Content == null) return;
                var tamanho = response.Content.Headers.ContentLength;
                if (!tamanho.HasValue) return;
                AppSession.NotarTransferencia((long)tamanho.Value, milissegundos);
            }
            catch
            {
                // Medição é diagnóstico: nunca pode derrubar uma requisição.
            }
        }
        private string _pendingUsername;
        private string _pendingTwoFactorIdentifier;
        private string _pendingVerificationMethod = "3";
        // Fase 5.20 — ver comentario em cima de RetryPendingLoginAfterChallengeAsync.
        // Mantida em memoria (nunca em disco) so enquanto um checkpoint desta MESMA
        // tentativa de login esta aberto; limpa em qualquer desfecho terminal.
        private string _pendingPassword;
        private int _loginAttemptCount;
        private int _challengeResumeCount;
        // Teto de retomadas automáticas do MESMO checkpoint. Ver o comentário
        // em RetryPendingLoginAfterChallengeAsync.
        private const int MaxRetomadasDeCheckpoint = 3;
        // Fase 5.59 — o 2FA pendente nasceu do login do site, e nao do
        // endpoint movel. Os dois usam corpos e URLs diferentes.
        private bool _pendingTwoFactorFromWeb;
        // Fase 5.68 — o 2FA pendente e do fluxo CAA/Bloks (conta com
        // autenticador). Concluido por CompletarCaaDoisFatoresAsync.
        private bool _pendingTwoFactorFromCaa;

        // =================================================================
        // Fase 5.59 — a chave de criptografia da senha nao pode depender de
        // UMA resposta.
        //
        // Ate aqui `FetchPasswordEncryptionKeyAsync()` fazia um unico
        // `GET qe/sync/` e, se aquela resposta nao trouxesse os dois
        // cabecalhos, LANCAVA — e o login inteiro morria com "o Instagram
        // respondeu, mas nao forneceu os cabecalhos". Nao era uma conta
        // recusada nem senha errada: era o cliente desistindo.
        //
        // Os cabecalhos `ig-set-password-encryption-*` vem em varias
        // respostas de `i.instagram.com`, inclusive no `launcher/sync` que ja
        // roda logo antes. Guardando o ultimo valor visto, o caminho normal
        // deixa de depender de uma resposta especifica.
        // =================================================================
        private string _passwordKeyId;
        private string _passwordPublicKey;

        public InstagramProbeClient(InstagramCompatibilityProfile profile, DeviceIdentity identity)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _identity = identity ?? throw new ArgumentNullException(nameof(identity));
            _filter = new HttpBaseProtocolFilter
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = true,
                UseProxy = true
            };
            _http = new HttpClient(_filter);
            _http.DefaultRequestHeaders.UserAgent.TryParseAdd(_profile.UserAgent);
            // Fase 5.61 — era literal em "pt-BR, en-US". Ver DeviceLocale.cs.
            AddHeader("Accept-Language", _profile.AcceptLanguage);
            AddHeader("X-IG-App-Locale", _profile.Locale);
            AddHeader("X-IG-Device-Locale", _profile.Locale);
            AddHeader("X-IG-Mapped-Locale", _profile.Locale);
            AddHeader("X-IG-App-Startup-Country", _profile.Country);
            AddHeader("X-Bloks-Version-Id", _profile.BloksVersioningId);
            AddHeader("X-Bloks-Is-Layout-RTL", "false");
            AddHeader("X-Bloks-Is-Panorama-Enabled", "true");
            AddHeader("X-IG-Device-ID", _identity.DeviceGuid);
            AddHeader("X-IG-Family-Device-ID", _identity.PhoneId);
            AddHeader("X-IG-Android-ID", _identity.AndroidId);
            AddHeader("X-IG-Timezone-Offset", GetTimezoneOffsetSeconds());
            AddHeader("X-IG-Capabilities", "3brTv10=");
            AddHeader("X-IG-App-ID", _profile.AppId);
            AddHeader("X-FB-HTTP-Engine", "Tigon/MNS/TCP");
            AddHeader("X-Tigon-Is-Retry", "False");
            AddHeader("X-Zero-Balance", "INIT");
            AddHeader("X-Zero-State", "unknown");
        }

        public async Task<ProbeResult> ProbeRootAsync()
        {
            var uri = new Uri(ApiRoot, "api/v1/");
            return await SendProbeAsync("HTTPS/API root", CreateRequest(HttpMethod.Get, uri));
        }

        public async Task<ProbeResult> ProbeLauncherAsync()
        {
            var form = new Dictionary<string, string>
            {
                ["id"] = _identity.DeviceGuid,
                ["server_config_retrieval"] = "1"
            };
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/launcher/sync/"));
            request.Content = new HttpFormUrlEncodedContent(form);
            return await SendProbeAsync("launcher/sync", request);
        }

        public async Task<PasswordEncryptionKey> FetchPasswordEncryptionKeyAsync()
        {
            // O `qe/sync` continua sendo a consulta preferida — é de onde o
            // cliente Android tira a chave. A diferença é que agora ele não é
            // a ÚNICA fonte: o que vale é o último par visto em qualquer
            // resposta (ver `_passwordKeyId`).
            await TryReadEncryptionKeyAsync("api/v1/qe/sync/");

            var chave = BuildPasswordEncryptionKey();
            if (chave != null) return chave;

            // Segunda chance pelo `launcher/sync`, que também devolve o par e
            // já é aceito sem sessão.
            await TryReadEncryptionKeyAsync("api/v1/launcher/sync/");
            chave = BuildPasswordEncryptionKey();
            if (chave != null) return chave;

            throw new InvalidOperationException(
                "O Instagram respondeu, mas não forneceu a chave de criptografia de login. " +
                "Isso costuma ser rede intermediária (Wi-Fi público, proxy ou DNS) alterando a resposta. " +
                "Tente pelos dados móveis ou em outra rede.");
        }

        private async Task TryReadEncryptionKeyAsync(string path)
        {
            try
            {
                var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, path));
                using (request)
                using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
                {
                    UpdateDynamicHeaders(response);
                }
            }
            catch
            {
                // Uma falha aqui não decide nada: quem decide é ter ou não o
                // par de chaves no fim das tentativas.
            }
        }

        private PasswordEncryptionKey BuildPasswordEncryptionKey()
        {
            int keyId;
            if (string.IsNullOrWhiteSpace(_passwordKeyId) ||
                string.IsNullOrWhiteSpace(_passwordPublicKey) ||
                !int.TryParse(_passwordKeyId, NumberStyles.Integer, CultureInfo.InvariantCulture, out keyId))
                return null;
            return new PasswordEncryptionKey { KeyId = keyId, PublicKeyBase64 = _passwordPublicKey };
        }

        // =================================================================
        // Fase 5.62 — o freio para contas que o endpoint clássico não atende.
        //
        // Quando uma conta recebe `bad_password` SEM afirmação de credencial,
        // a leitura mais provável é que o Instagram não atende mais aquela
        // conta por aqui (ver ParseLoginResponse). Cada nova tentativa com a
        // mesma conta é outro POST de senha de um aparelho que o servidor já
        // não reconhece — ou seja, mais um evento marcado, sem chance nenhuma
        // de mudar o desfecho.
        //
        // A partir daqui a segunda tentativa não sai do aparelho: o cliente
        // devolve o mesmo resultado com a orientação, sem tocar na rede.
        //
        // O bloqueio vive só nesta sessão de aplicativo, de propósito. Se a
        // pessoa ativar a verificação em duas etapas e reabrir o aplicativo,
        // ganha uma tentativa nova sem precisar de nada — e é exatamente esse
        // o caminho que costuma funcionar.
        //
        // `forcar` existe porque a heurística pode errar: a tela oferece
        // "tentar mesmo assim" para quem tem certeza.
        // =================================================================
        private readonly HashSet<string> _contasSemLoginClassico =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool ContaFoiRecusadaSemAfirmacaoDeSenha(string username)
        {
            return !string.IsNullOrWhiteSpace(username) &&
                   _contasSemLoginClassico.Contains(username.Trim());
        }

        /// <summary>
        /// Login pedido pela pessoa. Um gesto humano sempre começa um ciclo
        /// novo — é por isso que o teto de retomadas zera aqui e nunca atrapalha
        /// quem confirmou de verdade e está tentando de novo.
        /// </summary>
        /// <param name="forcar">
        /// Ignora o freio da Fase 5.62 e manda a senha assim mesmo.
        /// </param>
        public Task<InstagramLoginResult> LoginAsync(string username, string password, bool forcar = false)
        {
            _challengeResumeCount = 0;

            var limpo = (username ?? string.Empty).Trim();
            if (forcar) _contasSemLoginClassico.Remove(limpo);
            else if (ContaFoiRecusadaSemAfirmacaoDeSenha(limpo))
            {
                // Nada sai do aparelho. Devolve o mesmo desfecho da tentativa
                // anterior, que é o que a tela já sabe apresentar.
                return Task.FromResult(new InstagramLoginResult
                {
                    State = InstagramLoginState.BadPassword,
                    Username = limpo,
                    CredentialsExplicitlyRejected = false,
                    BloqueadoSemTentar = true,
                    Message = "O Instagram já recusou esta conta neste caminho nesta sessão. " +
                              "Tentar de novo agora não muda o resultado e conta como mais uma tentativa."
                });
            }

            return LoginInternalAsync(username, password);
        }

        private async Task<InstagramLoginResult> LoginInternalAsync(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username)) throw new ArgumentException("Informe o usuário.", nameof(username));
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Informe a senha.", nameof(password));

            username = username.Trim();

            // Fase 5.20: ate a 5.19 este metodo sempre mandava login_attempt_count=0,
            // mesmo quando esta era, na pratica, a segunda ou terceira tentativa do
            // MESMO fluxo (ex.: repetindo o login logo apos concluir um checkpoint).
            // Cada chamada parecia ao servidor uma tentativa isolada e desconectada
            // das anteriores. Se o nome de usuario mudou, e um fluxo novo de fato.
            if (!string.Equals(_pendingUsername, username, StringComparison.OrdinalIgnoreCase))
            {
                _loginAttemptCount = 0;
                _challengeResumeCount = 0;
            }

            // =================================================================
            // Fase 5.35 — o handshake de login ja existia pela metade.
            //
            // Ate aqui, `ProbeLauncherInternalAsync()` (launcher/sync) e
            // `FetchPasswordEncryptionKeyAsync()` ja rodavam ANTES do POST de
            // senha — mas em silencio: nenhum dos dois tinha uma linha no log.
            // O log so mostrava "Login: iniciando..." seguido de
            // "Login: Success", dando a impressao de que o POST de senha era
            // a unica coisa que saia do cliente antes do login. Nao era.
            //
            // O Winsta11 (via InstagramApiSharp) faz o mesmo tipo de preparo
            // antes do login — `SendRequestsBeforeLoginAsync()` — e o
            // encaixe entre o que ja tinhamos e o que a referencia faz e
            // exato. So faltava tornar visivel.
            // =================================================================
            await SendRequestsBeforeLoginAsync();

            // =================================================================
            // Fase 5.64 — o CAA vem PRIMEIRO, e a ordem é o ponto todo.
            //
            // Seria mais seguro deixá-lo como reserva, atrás do endpoint
            // clássico — é o que a implementação de referência faz, e não
            // regrediria nada se o CAA estiver quebrado.
            //
            // Só que isso não corrigiria o defeito relatado. O problema NÃO é
            // que o endpoint clássico responde errado para conta nova: é que
            // TENTAR por ali já marca a conta. O teste no aparelho confirmou —
            // uma única tentativa, senha certa, e o Instagram força troca de
            // senha. Com o clássico primeiro, aquele POST continuaria saindo, a
            // conta continuaria sendo marcada, e o CAA depois encontraria uma
            // senha que acabou de deixar de valer.
            //
            // Então o clássico só roda quando o CAA NÃO CONSEGUIU PERGUNTAR —
            // falha de rede, contexto de acesso ausente, resposta ilegível.
            // Nesses casos nada foi perguntado ao servidor sobre a conta, e o
            // caminho antigo (que funciona hoje para contas estabelecidas)
            // continua disponível como estava.
            //
            // Se o CAA chegou a receber uma RESPOSTA sobre a credencial, ela
            // vale. Tentar de novo pelo caminho antigo seria exatamente a
            // tentativa dobrada que a 5.61 removeu.
            // =================================================================
            var result = await LoginViaCaaAsync(username, password);

            if (result.CaaPreflightIncompleto)
            {
                var classico = await SendMobileLoginRequestAsync(username, password);
                classico.CaaTentado = true;
                classico.CaaFalhaDePreparo = result.Message;
                result = classico;
            }

            // =================================================================
            // Fase 5.69 — 2FA de conta usa o caminho CLÁSSICO, que é sólido.
            //
            // Quando a conta tem 2FA, o CAA devolve o entrypoint da verificação
            // em duas etapas embutido num formato Bloks interno (embedded
            // payloads, expressões `(dnh …)`) que muda com frequência e é
            // caro/frágil de decodificar — a captura real da 5.68 mostrou que
            // o parser portado não pegava esse formato.
            //
            // Não é preciso decodificá-lo. O endpoint clássico `accounts/login/`
            // atende 2FA de forma limpa: devolve `two_factor_required` com um
            // `two_factor_identifier`, concluído por `accounts/two_factor_login/`
            // — o fluxo que ESTE cliente já tinha e testado, e que era o que
            // fazia o login com 2FA funcionar antes de todo o CAA.
            //
            // Importante: isto NÃO reintroduz a marcação de conta nova. Aquilo
            // acontecia quando o clássico devolvia checkpoint para conta SEM
            // 2FA. Uma conta COM 2FA devolve `two_factor_required`, que é a
            // verificação legítima, não uma marca. E só chega aqui quando o CAA
            // já indicou que há 2FA.
            //
            // Se o clássico, por qualquer motivo, não devolver um identificador
            // utilizável, mantém-se o resultado do CAA (que ao menos avisa que
            // há 2FA), em vez de piorar.
            // =================================================================
            var caaPediu2Fa = result.State == InstagramLoginState.BloksTwoFactorRequired ||
                              (result.State == InstagramLoginState.TwoFactorRequired && result.CaaTwoFactor);
            if (caaPediu2Fa)
            {
                InstagramLoginResult classico2Fa = null;
                try { classico2Fa = await SendMobileLoginRequestAsync(username, password); }
                catch { /* mantém o resultado do CAA se o clássico falhar */ }

                if (classico2Fa != null &&
                    classico2Fa.State == InstagramLoginState.TwoFactorRequired &&
                    !string.IsNullOrWhiteSpace(classico2Fa.TwoFactorIdentifier))
                {
                    // Caminho clássico de 2FA: limpa o contexto CAA para o
                    // desfecho ser concluído por `accounts/two_factor_login/`.
                    Esquecer2SvCaa();
                    classico2Fa.CaaTwoFactor = false;
                    result = classico2Fa;
                }
            }

            // =================================================================
            // Fase 5.59 — o segundo caminho de login.
            //
            // MOTIVO: contas criadas recentemente não são atendidas pelo
            // endpoint móvel clássico. O Instagram move essas contas para o
            // fluxo CAA/Bloks do aplicativo oficial, e o que sobra em
            // `accounts/login/` é uma resposta enganosa — normalmente
            // `bad_password` com a senha CERTA, às vezes um erro genérico.
            // Era exatamente o relato: "conta nova não entra, senha correta".
            //
            // O fluxo CAA depende de atestação de dispositivo Android e de um
            // contexto emitido pelo servidor; não há como reproduzi-lo num
            // pacote UWP, e fingir que há seria pior do que não ter.
            //
            // O que EXISTE e funciona para essas contas é o login do próprio
            // site — o mesmo que o navegador do Lumia faria. Ele devolve
            // `sessionid` e `ds_user_id` reais, que a API móvel aceita. Não é
            // contorno de verificação: 2FA e checkpoint continuam sendo
            // exigidos e apresentados do mesmo jeito.
            //
            // A tentativa só acontece depois de o caminho móvel ter falhado, e
            // só quando a falha NÃO é um limite temporário — insistir durante
            // um 429 é o que transforma espera em bloqueio.
            // =================================================================
            if (ShouldTryWebLoginAfter(result))
            {
                InstagramLoginResult web = null;
                try
                {
                    web = await LoginViaWebAsync(username, password);
                }
                catch (Exception ex)
                {
                    if (result != null) result.WebFallbackMessage = ex.Message;
                }
                result = ChooseBetterLoginResult(result, web);
            }

            _pendingTwoFactorFromWeb = result.UsedWebFallback &&
                                       result.State == InstagramLoginState.TwoFactorRequired;
            // Fase 5.68 — o 2FA moderno é concluído pelo caminho CAA, não pelo
            // clássico nem pelo do site. Ver CompleteTwoFactorAsync.
            _pendingTwoFactorFromCaa = result.CaaTwoFactor &&
                                       result.State == InstagramLoginState.TwoFactorRequired;

            if (result.State == InstagramLoginState.TwoFactorRequired)
            {
                _pendingUsername = username;
                _pendingTwoFactorIdentifier = result.TwoFactorIdentifier;
                _pendingVerificationMethod = result.TotpEnabled ? "3" :
                    (result.SmsEnabled ? "1" :
                    (result.WhatsappEnabled ? "4" :
                    (result.BackupCodesAvailable ? "2" : "3")));
                // O endpoint 2FA não reenviará a senha, mas a mantemos somente em memória
                // até o desfecho. Algumas contas recebem um checkpoint logo depois
                // do código; nesse caso a mesma tentativa ainda pode ser retomada.
                _pendingPassword = password;
                _loginAttemptCount++;
            }
            else if (result.State == InstagramLoginState.BloksTwoFactorRequired)
            {
                // O fluxo CAA nao fornece o two_factor_identifier classico.
                // Mantemos a tentativa original somente em memoria para que,
                // depois de a pessoa concluir a tela oficial no navegador, o
                // cliente possa consultar a sessao e tentar retomar o mesmo login.
                _pendingUsername = username;
                _pendingTwoFactorIdentifier = result.TwoFactorIdentifier;
                _pendingPassword = password;
                _loginAttemptCount++;
            }
            else if (result.State == InstagramLoginState.ChallengeRequired)
            {
                // Fase 5.20 — o ponto central da correcao. Ate aqui, ao pedir
                // checkpoint o cliente esquecia usuario e senha: depois de resolver
                // a verificacao, a unica saida era digitar tudo de novo do zero, o
                // que o servidor le como uma tentativa de login nova e desconectada.
                // A senha fica apenas em memoria enquanto ESTA confirmacao existe.
                _pendingUsername = username;
                _pendingPassword = password;
                _loginAttemptCount++;
            }
            else if (!result.IsSuccess)
            {
                // Fase 5.62 — anota a conta no freio quando a recusa NAO afirmou
                // credencial. Ver o comentario em cima de `_contasSemLoginClassico`.
                if (result.State == InstagramLoginState.BadPassword &&
                    !result.CredentialsExplicitlyRejected)
                    _contasSemLoginClassico.Add(username);

                // Senha recusada, usuario inexistente, limite ou outro erro terminal
                // nao podem deixar credenciais de uma tentativa anterior penduradas.
                ClearPendingLoginState();
            }
            return result;
        }

        /// <summary>
        /// O POST de senha do endpoint móvel clássico. Separado de
        /// <see cref="LoginAsync"/> na 5.59 porque agora existe um segundo
        /// caminho, e misturar os dois no mesmo método escondia qual deles
        /// tinha produzido cada resposta.
        /// </summary>
        private async Task<InstagramLoginResult> SendMobileLoginRequestAsync(string username, string password)
        {
            PasswordEncryptionKey encryptionKey;
            string encryptedPassword;
            try
            {
                encryptionKey = await FetchPasswordEncryptionKeyAsync();
                encryptedPassword = InstagramPasswordEncryptor.Encrypt(password, encryptionKey);
            }
            catch (Exception ex)
            {
                // Sem a chave não há POST de senha possível. Antes da 5.59
                // isto subia como exceção e a tela mostrava só o texto do erro;
                // agora vira um resultado, e o login do site ainda tem chance.
                return new InstagramLoginResult
                {
                    State = InstagramLoginState.Failed,
                    Username = username,
                    Message = ex.Message
                };
            }

            var data = new Dictionary<string, object>
            {
                ["jazoest"] = GenerateJazoest(_identity.PhoneId),
                ["country_codes"] = "[{\"country_code\":\"" + _profile.CountryCallingCode + "\",\"source\":[\"default\"]}]",
                ["phone_id"] = _identity.PhoneId,
                ["enc_password"] = encryptedPassword,
                ["username"] = username,
                ["adid"] = _identity.AdvertisingId,
                ["guid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["google_tokens"] = "[]",
                ["login_attempt_count"] = _loginAttemptCount.ToString(CultureInfo.InvariantCulture)
            };

            var result = await SendLoginRequestAsync("accounts/login/", data, username);
            result.PreLoginHandshakeDone = true;
            return result;
        }

        // =================================================================
        // Fase 5.61 — o login do site está DESLIGADO, e o motivo importa.
        //
        // A 5.59 criou este segundo caminho para atender as contas que o
        // endpoint móvel recusa. A intenção estava certa; o efeito, não.
        //
        // Visto do lado do servidor, o que este cliente produzia era isto:
        //
        //   POST i.instagram.com/api/v1/accounts/login/
        //        User-Agent: Instagram 428... Android (...; Pixel 8 Pro; ...)
        //   POST www.instagram.com/api/v1/web/accounts/login/ajax/   (~1 s depois)
        //        User-Agent: Mozilla/5.0 (Windows NT 10.0; Win64; x64) ... Chrome/120
        //
        // Um telefone Android e um PC com Windows tentando a MESMA conta, com
        // um segundo de intervalo, do mesmo endereço e do mesmo pote de
        // cookies (`_filter` é compartilhado entre os dois HttpClient). Esse é
        // o padrão literal de "detectamos uma tentativa de login incomum", e a
        // resposta padrão do Instagram para ele é abrir o checkpoint de
        // `change_password` — que é exatamente o relato que abriu esta fase:
        // "no primeiro login o aplicativo faz o Instagram pedir troca de senha".
        //
        // Agravava por dois lados:
        //   - a senha ia em `#PWD_INSTAGRAM_BROWSER:0:`, ou seja, em TEXTO
        //     PURO no corpo do POST. O formulário real do site hoje busca a
        //     chave pública e envia a versão 10, selada. A versão 0 é caminho
        //     legado e não se parece com navegador nenhum;
        //   - `BadPassword` e `InvalidUser` entravam na lista, então TODO erro
        //     de digitação virava duas tentativas em dois endpoints, acelerando
        //     tanto o limite de tentativas quanto a marcação de risco.
        //
        // O caminho certo para as contas que o endpoint clássico não atende é
        // o CAA/Bloks, e ele É reproduzível aqui — a atestação que a 5.57 deu
        // como impeditiva é declarada como INDISPONÍVEL pelo cliente
        // (`errors: [-1013]`, `signed_nonce` vazio) e o servidor aceita esse
        // estado. Isso entra num lote próprio.
        //
        // Até lá, não tentar é melhor que tentar assim: uma conta nova que não
        // entra continua não entrando, mas para de sair marcada da tentativa.
        //
        // O código do site continua inteiro em WebLogin.cs de propósito — a
        // conclusão do 2FA e do checkpoint abertos pelo site ainda o usam, e
        // reavaliar depois é mais fácil com ele à mão do que reescrito.
        // =================================================================
        // `static readonly` e não `const` de propósito: com `const` o
        // compilador prova que o resto de `ShouldTryWebLoginAfter` é
        // inalcançável e enche o build de CS0162, escondendo avisos que
        // importam. O critério original fica legível para quem for reavaliar.
        private static readonly bool LoginPeloSiteHabilitado = false;

        /// <summary>
        /// Quando vale tentar o login do site depois do caminho móvel. Só
        /// desfechos em que a resposta móvel não é confiável ou não leva a
        /// lugar nenhum — nunca durante um limite temporário.
        /// </summary>
        private static bool ShouldTryWebLoginAfter(InstagramLoginResult result)
        {
            if (!LoginPeloSiteHabilitado) return false;
            if (result == null) return true;
            switch (result.State)
            {
                // `bad_password` e `invalid_user` entram aqui de propósito: são
                // as duas respostas que o endpoint móvel dá para uma conta que
                // ele simplesmente não atende mais. Quando a senha estiver
                // mesmo errada, o site diz o mesmo e o desfecho não muda.
                case InstagramLoginState.BadPassword:
                case InstagramLoginState.InvalidUser:
                case InstagramLoginState.BloksTwoFactorRequired:
                case InstagramLoginState.Failed:
                case InstagramLoginState.Unknown:
                    return true;
                default:
                    return false;
            }
        }

        private static InstagramLoginResult ChooseBetterLoginResult(
            InstagramLoginResult mobile, InstagramLoginResult web)
        {
            if (web == null)
            {
                if (mobile != null) mobile.WebFallbackTried = true;
                return mobile;
            }
            if (mobile == null) return web;

            if (RankLoginState(web.State) > RankLoginState(mobile.State))
            {
                web.WebFallbackTried = true;
                web.UsedWebFallback = true;
                if (web.Elapsed == TimeSpan.Zero) web.Elapsed = mobile.Elapsed;
                return web;
            }

            mobile.WebFallbackTried = true;
            if (string.IsNullOrWhiteSpace(mobile.WebFallbackMessage))
                mobile.WebFallbackMessage = string.IsNullOrWhiteSpace(web.Message)
                    ? web.State.ToString()
                    : web.Message;
            return mobile;
        }

        /// <summary>
        /// Quanto cada desfecho vale quando os dois caminhos respondem. Entrar
        /// vale mais que uma etapa a cumprir, que por sua vez vale mais que uma
        /// recusa — e uma recusa informativa vale mais que um erro sem nome.
        /// </summary>
        private static int RankLoginState(InstagramLoginState state)
        {
            switch (state)
            {
                case InstagramLoginState.Success: return 6;
                case InstagramLoginState.TwoFactorRequired: return 5;
                case InstagramLoginState.ChallengeRequired: return 4;
                case InstagramLoginState.BadPassword: return 3;
                case InstagramLoginState.InvalidUser: return 3;
                // Recusa informativa e terminal: saber que a conta está
                // suspensa vale mais que um erro sem nome.
                case InstagramLoginState.AccountSuspended: return 3;
                case InstagramLoginState.BloksTwoFactorRequired: return 2;
                case InstagramLoginState.RateLimited: return 1;
                default: return 0;
            }
        }

        /// <summary>
        /// Fase 5.57.0. Retoma o mesmo login depois de um checkpoint. Primeiro
        /// verifica se o proprio checkpoint ja criou a sessao; so reenviamos a
        /// senha quando a sessao ainda nao existe. Assim evitamos o ciclo
        /// confirmar -> novo POST de senha -> confirmar outra vez.
        /// </summary>
        /// <param name="iniciadoPeloUsuario">
        /// true quando a pessoa tocou em "Já confirmei". Gesto humano zera o
        /// teto de retomadas; retomada automática (logo depois do código) conta.
        /// </param>
        public async Task<InstagramLoginResult> RetryPendingLoginAfterChallengeAsync(
            bool iniciadoPeloUsuario = true)
        {
            if (iniciadoPeloUsuario) _challengeResumeCount = 0;

            var recovered = await TryRecoverSessionAfterChallengeAsync();
            if (recovered != null) return recovered;

            // =================================================================
            // Fase 5.66 — se a tentativa pendente é do CAA e o contexto ainda
            // existe, retomar SEM recomeçar. Recomeçar (o que este método fazia
            // até aqui) gerava um `waterfall_id` novo, e a aprovação que a
            // pessoa deu valia para o contexto ANTERIOR — daí o ciclo de
            // "confirme de novo" com uma notificação nova a cada toque.
            //
            // A retomada reaproveita o mesmo `aac`/waterfall aprovado e reenvia
            // só a senha. Se ela responder algo que não seja "aprovação
            // pendente de novo", esse desfecho vale. Se voltar a pedir
            // aprovação, aí sim caímos no reenvio completo abaixo, respeitando
            // o teto — mas isso deixou de ser o caminho normal.
            // =================================================================
            if (TemLoginCaaPendente &&
                !string.IsNullOrWhiteSpace(_pendingUsername) &&
                !string.IsNullOrWhiteSpace(_pendingPassword))
            {
                var retomadaCaa = await RetomarLoginCaaAsync(_pendingUsername, _pendingPassword);
                if (retomadaCaa != null)
                {
                    if (retomadaCaa.IsSuccess)
                    {
                        ClearPendingLoginState();
                        return retomadaCaa;
                    }
                    // A retomada respondeu, mas ainda não entrou (aprovação
                    // ainda propagando, ou outro estado). Devolve esse desfecho
                    // em vez de recomeçar e gerar notificação nova.
                    if (!retomadaCaa.CaaPreflightIncompleto)
                    {
                        if (retomadaCaa.State == InstagramLoginState.BloksTwoFactorRequired ||
                            retomadaCaa.State == InstagramLoginState.ChallengeRequired)
                        {
                            _pendingTwoFactorFromWeb = false;
                            _loginAttemptCount++;
                        }
                        return retomadaCaa;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(_pendingUsername) || string.IsNullOrWhiteSpace(_pendingPassword))
                throw new InvalidOperationException(
                    "Não há um login pendente para repetir depois do checkpoint. Entre novamente com usuário e senha.");

            // =================================================================
            // Fase 5.59.1 — o freio que a 5.57 tirou, de volta com o motivo
            // certo.
            //
            // A 5.57 removeu o limite de duas retomadas porque ele disparava
            // mesmo depois de confirmações legítimas, e a premissa era "cada
            // ciclo exige ação humana". Essa premissa estava errada: o cliente
            // retomava sozinho sempre que a consulta ao checkpoint respondia
            // `status: ok`, e isso produziu o login em ciclo infinito visto no
            // aparelho — "Confirmação concluída. Retomando o login…" para
            // sempre, com uma rodada de requisições a cada volta.
            //
            // A causa de raiz foi corrigida em InterpretChallengeBody (uma
            // consulta não conclui mais nada). Este teto é a segunda barreira:
            // por mais que algo volte a chamar em cadeia, o ciclo para aqui, e
            // o usuário recebe uma instrução em vez de um giro infinito.
            //
            // O contador zera quando um login novo começa, no sucesso e no
            // logout — ou seja, uma pessoa que confirmou de verdade e tocou em
            // "Já confirmei" nunca esbarra nele.
            // =================================================================
            if (_challengeResumeCount >= MaxRetomadasDeCheckpoint)
                throw new InvalidOperationException(
                    "A confirmação foi retomada várias vezes seguidas e o Instagram continua pedindo verificação. " +
                    "Conclua a verificação na página oficial do Instagram e entre novamente com usuário e senha.");

            _challengeResumeCount++;
            await Task.Delay(1200);
            var username = _pendingUsername;
            var password = _pendingPassword;
            // Interno de propósito: `LoginAsync` zeraria o contador que acabou
            // de ser incrementado, e o teto nunca chegaria a valer.
            return await LoginInternalAsync(username, password);
        }

        private async Task<InstagramLoginResult> TryRecoverSessionAfterChallengeAsync()
        {
            if (string.IsNullOrWhiteSpace(_authorization) &&
                string.IsNullOrWhiteSpace(GetCookieValue("sessionid")))
                return null;

            var request = CreateRequest(HttpMethod.Get,
                new Uri(ApiRoot, "api/v1/accounts/current_user/?edit=true"));
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                if ((uint)response.StatusCode < 200 || (uint)response.StatusCode >= 300) return null;

                JsonObject root;
                if (!JsonObject.TryParse(body ?? string.Empty, out root)) return null;
                var user = GetObject(root, "user") ?? GetObject(root, "logged_in_user");
                if (user == null) return null;

                var username = GetScalarString(user, "username", _pendingUsername);
                var userId = GetScalarString(user, "pk", GetCookieValue("ds_user_id"));
                if (string.IsNullOrWhiteSpace(userId)) return null;

                _userId = userId;
                var result = new InstagramLoginResult
                {
                    State = InstagramLoginState.Success,
                    StatusCode = (uint)response.StatusCode,
                    Username = username,
                    UserId = userId,
                    Message = "A confirmação concluiu a sessão sem exigir um novo envio de senha."
                };
                result.Session = CaptureSession(result.Username, result.UserId);
                ClearPendingLoginState();
                return result;
            }
        }

        public bool HasPendingChallengeLogin
        {
            get { return !string.IsNullOrWhiteSpace(_pendingUsername) && !string.IsNullOrWhiteSpace(_pendingPassword); }
        }

        public InstagramTwoFactorMethod PendingTwoFactorMethod
        {
            get
            {
                int value;
                if (!int.TryParse(_pendingVerificationMethod, out value))
                    return InstagramTwoFactorMethod.Authenticator;
                return Enum.IsDefined(typeof(InstagramTwoFactorMethod), value)
                    ? (InstagramTwoFactorMethod)value
                    : InstagramTwoFactorMethod.Authenticator;
            }
        }

        public void SetTwoFactorVerificationMethod(InstagramTwoFactorMethod method)
        {
            _pendingVerificationMethod = ((int)method).ToString(CultureInfo.InvariantCulture);
        }

        public Task<InstagramLoginResult> CompleteTwoFactorAsync(string verificationCode)
        {
            return CompleteTwoFactorAsync(verificationCode, true);
        }

        public async Task<InstagramLoginResult> CompleteTwoFactorAsync(
            string verificationCode, bool trustThisDevice)
        {
            if (string.IsNullOrWhiteSpace(verificationCode))
                throw new ArgumentException("Informe o código de verificação.", nameof(verificationCode));

            // Fase 5.68 — o 2FA moderno (CAA/Bloks) é concluído aqui. Vem ANTES
            // da guarda do identificador clássico de propósito: este fluxo não
            // usa `two_factor_identifier`, e sim o contexto guardado em
            // `_caa2SvEntryContext`.
            if (_pendingTwoFactorFromCaa)
            {
                if (string.IsNullOrWhiteSpace(_pendingUsername) || !TemDoisFatoresCaaPendente)
                    throw new InvalidOperationException("Não existe um login 2FA pendente nesta execução.");
                return await CompletarCaaDoisFatoresAsync(verificationCode);
            }

            if (string.IsNullOrWhiteSpace(_pendingUsername) || string.IsNullOrWhiteSpace(_pendingTwoFactorIdentifier))
                throw new InvalidOperationException("Não existe um login 2FA pendente nesta execução.");

            // O 2FA precisa ser concluído no MESMO caminho que o abriu: o
            // identificador emitido pelo site não vale no endpoint móvel e
            // vice-versa.
            if (_pendingTwoFactorFromWeb)
                return await CompleteWebTwoFactorAsync(verificationCode, trustThisDevice);

            var data = new Dictionary<string, object>
            {
                ["verification_code"] = NormalizeVerificationCode(verificationCode),
                ["phone_id"] = _identity.PhoneId,
                ["_csrftoken"] = GetCookieValue("csrftoken"),
                ["two_factor_identifier"] = _pendingTwoFactorIdentifier,
                ["username"] = _pendingUsername,
                ["trust_this_device"] = trustThisDevice ? "1" : "0",
                ["guid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["waterfall_id"] = Guid.NewGuid().ToString(),
                ["verification_method"] = _pendingVerificationMethod
            };
            return await SendLoginRequestAsync("accounts/two_factor_login/", data, _pendingUsername);
        }

        public async Task<ProbeResult> ResendTwoFactorSmsAsync()
        {
            if (string.IsNullOrWhiteSpace(_pendingUsername) || string.IsNullOrWhiteSpace(_pendingTwoFactorIdentifier))
                throw new InvalidOperationException("Não existe um login 2FA pendente nesta execução.");

            var data = new Dictionary<string, object>
            {
                ["username"] = _pendingUsername,
                ["two_factor_identifier"] = _pendingTwoFactorIdentifier,
                ["verification_method"] = ((int)InstagramTwoFactorMethod.Sms).ToString(CultureInfo.InvariantCulture),
                ["phone_id"] = _identity.PhoneId,
                ["guid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["_csrftoken"] = GetCookieValue("csrftoken"),
                ["waterfall_id"] = Guid.NewGuid().ToString()
            };

            var request = CreateRequest(HttpMethod.Post,
                new Uri(ApiRoot, "api/v1/accounts/send_two_factor_login_sms/"));
            var json = BuildJson(data).Stringify();
            request.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
            {
                ["signed_body"] = "SIGNATURE." + json
            });
            return await SendProbeAsync("2FA/reenviar SMS", request);
        }

        private static string NormalizeVerificationCode(string code)
        {
            return (code ?? string.Empty).Trim()
                .Replace(" ", string.Empty)
                .Replace("-", string.Empty)
                .Replace(".", string.Empty);
        }

        public async Task<ProbeResult> ProbeCurrentUserAsync()
        {
            if (string.IsNullOrWhiteSpace(_authorization) && string.IsNullOrWhiteSpace(GetCookieValue("sessionid")))
                throw new InvalidOperationException("Nenhuma sessão foi carregada.");
            var uri = new Uri(ApiRoot, "api/v1/accounts/current_user/?edit=true");
            return await SendProbeAsync("Sessão/current_user", CreateRequest(HttpMethod.Get, uri));
        }

        public void RestoreSession(InstagramSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (!string.IsNullOrWhiteSpace(session.DeviceGuid) && session.DeviceGuid != _identity.DeviceGuid)
                throw new InvalidOperationException("A sessão pertence a outra identidade de dispositivo.");

            _authorization = session.Authorization;
            _mid = session.Mid;
            _wwwClaim = string.IsNullOrWhiteSpace(session.WwwClaim) ? "0" : session.WwwClaim;
            _igURur = session.IgURur;
            _userId = session.UserId;
            foreach (var saved in session.Cookies ?? new List<InstagramSessionCookie>())
            {
                if (string.IsNullOrWhiteSpace(saved.Name) || string.IsNullOrWhiteSpace(saved.Domain)) continue;
                var cookie = new HttpCookie(saved.Name, saved.Domain, string.IsNullOrWhiteSpace(saved.Path) ? "/" : saved.Path)
                {
                    Value = saved.Value ?? string.Empty,
                    Secure = saved.Secure,
                    HttpOnly = saved.HttpOnly,
                    Expires = saved.Expires
                };
                _filter.CookieManager.SetCookie(cookie);
            }
        }

        public void ClearCookies()
        {
            foreach (var uri in new[] { ApiRoot, WebRoot })
            {
                foreach (var cookie in _filter.CookieManager.GetCookies(uri).ToList())
                    _filter.CookieManager.DeleteCookie(cookie);
            }
            _authorization = null;
            _mid = null;
            _wwwClaim = "0";
            _igURur = null;
            _userId = null;
            ClearPendingLoginState();
            _contasSemLoginClassico.Clear();
            // Fase 5.64 — o contexto de acesso e o nonce sao de UMA tentativa.
            // A identidade do aparelho (UsdidIdentity) NAO sai daqui: ela e
            // equivalente ao DeviceGuid e sobrevive ao logout, como deve.
            _caaAac = null;
            _atestacaoNonce = null;
            _caaWaterfallId = null;
            ForgetAuthPlatform();
            ForgetChallenge();
        }


        private void ClearPendingLoginState()
        {
            _pendingUsername = null;
            _pendingTwoFactorIdentifier = null;
            _pendingVerificationMethod = "3";
            _pendingPassword = null;
            _pendingTwoFactorFromWeb = false;
            _pendingTwoFactorFromCaa = false;
            Esquecer2SvCaa();
            _loginAttemptCount = 0;
            _challengeResumeCount = 0;
        }

        private async Task ProbeLauncherInternalAsync()
        {
            var form = new Dictionary<string, string>
            {
                ["id"] = _identity.DeviceGuid,
                ["server_config_retrieval"] = "1"
            };
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/launcher/sync/"));
            request.Content = new HttpFormUrlEncodedContent(form);
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                UpdateDynamicHeaders(response);
            }
        }

        // =================================================================
        // Fase 5.59 — o preparo que faltava antes do POST de senha.
        //
        // Até a 5.58 o cliente chegava em `accounts/login/` tendo feito uma
        // única chamada anônima (`launcher/sync`). O aplicativo Android chega
        // com o aparelho já apresentado: token de tarifa zero, prefill do
        // ponto de contato e a sincronização de experimentos. A diferença não
        // é cosmética — um dispositivo que aparece pela primeira vez direto no
        // POST de senha é o perfil que mais recebe checkpoint, e checkpoint
        // que o cliente não consegue concluir é exatamente o relato de "não
        // entra nem com conta antiga".
        //
        // Nenhuma destas chamadas pode derrubar o login: todas são
        // tolerantes a falha por construção. Se o Instagram recusar qualquer
        // uma, o POST de senha acontece do mesmo jeito, como antes.
        // =================================================================
        private async Task SendRequestsBeforeLoginAsync()
        {
            await RunToleranteAsync(ProbeLauncherInternalAsync);
            await RunToleranteAsync(FetchZeroRatingTokenAsync);
            await RunToleranteAsync(PrefillContactPointAsync);
        }

        private static async Task RunToleranteAsync(Func<Task> acao)
        {
            try { await acao(); }
            catch { /* preparo é precaução, não pré-requisito. */ }
        }

        private async Task FetchZeroRatingTokenAsync()
        {
            var uri = new Uri(ApiRoot,
                "api/v1/zr/token/result/?device_id=" + Uri.EscapeDataString(_identity.DeviceGuid) +
                "&token_hash=&custom_device_id=" + Uri.EscapeDataString(_identity.AndroidId) +
                "&fetch_reason=token_expired");
            var request = CreateRequest(HttpMethod.Get, uri);
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                UpdateDynamicHeaders(response);
            }
        }

        private async Task PrefillContactPointAsync()
        {
            var data = new Dictionary<string, object>
            {
                ["phone_id"] = _identity.PhoneId,
                ["usage"] = "prefill"
            };
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/accounts/contact_point_prefill/"));
            request.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
            {
                ["signed_body"] = "SIGNATURE." + BuildJson(data).Stringify()
            });
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                UpdateDynamicHeaders(response);
            }
        }

        private async Task<InstagramLoginResult> SendLoginRequestAsync(
            string endpoint,
            IDictionary<string, object> data,
            string requestedUsername)
        {
            var stopwatch = Stopwatch.StartNew();
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/" + endpoint));
            var json = BuildJson(data).Stringify();
            request.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
            {
                ["signed_body"] = "SIGNATURE." + json
            });

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                stopwatch.Stop();
                UpdateDynamicHeaders(response);
                var result = ParseLoginResponse((uint)response.StatusCode, body, requestedUsername);
                result.Elapsed = stopwatch.Elapsed;

                // Ver `RequestPacer.ForgetLastRejection`. 2FA, checkpoint e
                // senha recusada chegam como HTTP 400 e não são limite de
                // ritmo; sem isto, cada etapa do login empilhava recuo em cima
                // da etapa seguinte.
                if (result.State != InstagramLoginState.RateLimited) _pacer.ForgetLastRejection();

                if (result.IsSuccess)
                {
                    result.Session = CaptureSession(result.Username, result.UserId);
                    ClearPendingLoginState();
                }
                return result;
            }
        }

        private InstagramLoginResult ParseLoginResponse(uint statusCode, string body, string requestedUsername)
        {
            JsonObject json;
            var result = new InstagramLoginResult { StatusCode = statusCode, Username = requestedUsername };
            if (!JsonObject.TryParse(body ?? string.Empty, out json))
            {
                result.State = InstagramLoginState.Failed;
                result.Message = "Resposta não JSON do Instagram.";
                return result;
            }

            result.Message = GetString(json, "message");
            result.ErrorType = GetString(json, "error_type");
            var authenticated = GetBool(json, "authenticated");
            JsonObject loggedInUser = GetObject(json, "logged_in_user");
            if (statusCode >= 200 && statusCode < 300 && (authenticated || loggedInUser != null))
            {
                result.State = InstagramLoginState.Success;
                result.Username = GetScalarString(loggedInUser, "username", requestedUsername);
                result.UserId = GetScalarString(loggedInUser, "pk", GetCookieValue("ds_user_id"));
                _userId = result.UserId;
                return result;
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
                if (string.IsNullOrWhiteSpace(result.ObfuscatedPhoneNumber))
                    result.ObfuscatedPhoneNumber = FindScalarStringRecursive(json, "obfuscated_phone_number");
                result.ObfuscatedEmail = GetScalarString(info, "obfuscated_email");
                if (string.IsNullOrWhiteSpace(result.ObfuscatedEmail))
                    result.ObfuscatedEmail = FindScalarStringRecursive(json, "obfuscated_email");
                if (string.IsNullOrWhiteSpace(result.TwoFactorIdentifier) &&
                    ContainsRecursive(json, "two_step_verification_context"))
                {
                    result.State = InstagramLoginState.BloksTwoFactorRequired;
                    result.Message = "A conta exige a confirmação interativa Bloks/CAA. Abra o fluxo oficial no navegador e volte para retomar o login.";
                }
                return result;
            }

            if (ContainsRecursive(json, "two_step_verification_context"))
            {
                result.State = InstagramLoginState.BloksTwoFactorRequired;
                result.Message = "A conta exige a confirmação interativa Bloks/CAA. Abra o fluxo oficial no navegador e volte para retomar o login.";
                return result;
            }

            var challenge = GetObject(json, "challenge") ?? FindObjectRecursive(json, "challenge");
            var challengePath = GetScalarString(challenge, "api_path",
                GetScalarString(challenge, "url",
                GetScalarString(json, "challenge_url", GetScalarString(json, "checkpoint_url"))));
            if (string.IsNullOrWhiteSpace(challengePath) && challenge != null)
                challengePath = FindScalarStringRecursive(challenge, "api_path");
            if (string.IsNullOrWhiteSpace(challengePath))
                challengePath = FindScalarStringRecursive(json, "checkpoint_url");
            if (string.IsNullOrWhiteSpace(challengePath))
                challengePath = FindScalarStringRecursive(json, "challenge_url");

            if (challenge != null || !string.IsNullOrWhiteSpace(challengePath) ||
                ContainsRecursive(json, "challenge_context") ||
                string.Equals(result.ErrorType, "checkpoint_challenge_required", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(result.Message, "challenge_required", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(result.Message, "checkpoint_required", StringComparison.OrdinalIgnoreCase))
            {
                // =========================================================
                // Fase 5.61 — conta suspensa não é um desafio a cumprir.
                //
                // O Instagram sinaliza suspensão como `challenge_required`,
                // mas com `/suspended/` na URL. Até aqui isso abria a tela
                // de código do checkpoint clássico, que nunca teria como
                // concluir: não há código nenhum a receber. A pessoa ficava
                // pedindo e-mail e SMS que não chegam.
                //
                // É o mesmo critério que o cliente de referência usa.
                // =========================================================
                var urlDoDesafio = GetScalarString(challenge, "url") + " " + (challengePath ?? string.Empty);
                if (urlDoDesafio.IndexOf("/suspended/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (body ?? string.Empty).IndexOf("\"/suspended/", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    result.State = InstagramLoginState.AccountSuspended;
                    result.ChallengePath = challengePath;
                    result.RequiresExternalFlow = true;
                    result.Message = "O Instagram suspendeu esta conta. A contestação só pode ser feita " +
                                     "na página oficial — não há código de verificação para este caso.";
                    return result;
                }

                result.State = InstagramLoginState.ChallengeRequired;
                result.ChallengePath = challengePath;
                // Fase 5.63 — o contexto opaco costuma vir já na resposta do
                // login, dentro do objeto `challenge`. Capturar aqui evita
                // depender de ele reaparecer na consulta seguinte.
                RememberChallengeContext(GetScalarString(challenge, "challenge_context"));
                if (!HasChallengeContext)
                    RememberChallengeContext(FindScalarStringRecursive(json, "challenge_context"));
                // =========================================================
                // Fase 5.59 — a confirmação que a API clássica não atende.
                //
                // O Instagram passou a mandar parte dos checkpoints para
                // `/auth_platform/`, uma tela interativa da plataforma de
                // autenticação nova. Ela NÃO responde no caminho clássico
                // `api/v1/challenge/...`: devolve 404. Até aqui o cliente
                // tentava assim mesmo, o 404 virava "não foi possível
                // concluir a confirmação" e o usuário ficava sem saída
                // nenhuma — nem código, nem página oficial.
                //
                // Reconhecendo o caso, a tela já abre no caminho que
                // funciona: a página oficial, com a retomada do mesmo login
                // depois. Mesma decisão que a 5.15 tomou para o Bloks.
                // =========================================================
                // `auth_platform` aparece como VALOR (a URL da confirmação),
                // não como chave — por isso a busca é no corpo bruto.
                result.RequiresExternalFlow = MencionaFluxoExterno(challengePath) ||
                                              ContainsRecursive(json, "two_step_verification_context") ||
                                              (body ?? string.Empty).IndexOf(
                                                  "auth_platform", StringComparison.OrdinalIgnoreCase) >= 0;
                result.Message = result.RequiresExternalFlow
                    ? "O Instagram pediu uma confirmação que só a página oficial atende. Abra a tela oficial, conclua e volte para retomar o mesmo login."
                    : "O Instagram solicitou uma confirmação de segurança. Conclua o código ou abra a tela oficial quando o fluxo clássico não estiver disponível.";
                return result;
            }

            // =================================================================
            // Fase 5.61 — decide por `error_type`, não por texto em inglês.
            //
            // Até a 5.60 a classificação final procurava "incorrect password",
            // "password you entered", "user_not_found", "doesn't belong to an
            // account" num campo que juntava `error_type` e `message`. O
            // problema: `message` volta NO IDIOMA DA CONTA. Uma conta em
            // alemão, russo ou árabe não casava com nada e caía em `Failed`.
            //
            // E `Failed` era justamente um dos estados que disparavam o login
            // pelo site — ou seja, o defeito de idioma ALIMENTAVA o defeito de
            // segurança: o usuário que menos se parecia com quem desenvolveu
            // era o que mais recebia checkpoint.
            //
            // `error_type` é um código do servidor, não traduzido, e é o mesmo
            // campo que o cliente de referência usa para decidir. O casamento
            // por texto continua existindo, mas como último recurso — cobre as
            // respostas antigas que não trazem `error_type`.
            // =================================================================
            var errorType = (result.ErrorType ?? string.Empty).Trim().ToLowerInvariant();
            switch (errorType)
            {
                case "bad_password":
                    result.State = InstagramLoginState.BadPassword;
                    // =====================================================
                    // Fase 5.62 — `bad_password` tem DOIS significados.
                    //
                    // O endpoint clássico devolve `error_type: bad_password`
                    // tanto quando a senha está mesmo errada quanto quando o
                    // Instagram simplesmente não atende mais aquela conta por
                    // aqui (contas novas, movidas para o fluxo CAA). O
                    // segundo caso é o relato de "a senha está certa e ele
                    // diz que está errada".
                    //
                    // O que separa os dois é o corpo da resposta. Uma recusa
                    // de credencial DE VERDADE é a resposta do verificador de
                    // senha e vem completa:
                    //
                    //   { "message": "The password you entered is incorrect...",
                    //     "invalid_credentials": true,
                    //     "error_title": "Incorrect Password",
                    //     "buttons": [...], "error_type": "bad_password" }
                    //
                    // A recusa por conta não atendida é sintetizada antes de
                    // chegar no verificador: traz `bad_password` e pouco mais,
                    // sem `invalid_credentials` e sem `error_title`.
                    //
                    // ISTO É HEURÍSTICA, não certeza — por isso o desfecho vai
                    // para o log em `ToSafeLog()`. Se algum relato mostrar a
                    // combinação errada, o critério muda com dado na mão em
                    // vez de suposição.
                    // =====================================================
                    result.CredentialsExplicitlyRejected =
                        GetBool(json, "invalid_credentials") ||
                        ContainsRecursive(json, "invalid_credentials") ||
                        !string.IsNullOrWhiteSpace(GetScalarString(json, "error_title"));
                    return result;
                case "invalid_user":
                    result.State = InstagramLoginState.InvalidUser;
                    return result;
                case "rate_limit_error":
                case "sentry_block":
                    result.State = InstagramLoginState.RateLimited;
                    return result;
            }

            var combined = (errorType + " " + (result.Message ?? string.Empty)).ToLowerInvariant();
            if (combined.Contains("out of date") || combined.Contains("update your app") ||
                combined.Contains("upgrade your app") || combined.Contains("desatualizad"))
            {
                // Não é senha nem conta: é o par de versão do cliente sendo
                // recusado. Sem esta linha isso caía em "Failed" genérico e o
                // relato chegava como "não entra", sem a causa.
                result.State = InstagramLoginState.Failed;
                result.Message = "O Instagram recusou a versão declarada por este cliente. " +
                                 "É preciso atualizar o par de versão do aplicativo (Configurações → Compatibilidade).";
            }
            else if (combined.Contains("bad_password") || combined.Contains("incorrect password") ||
                     combined.Contains("password you entered"))
                result.State = InstagramLoginState.BadPassword;
            else if (combined.Contains("invalid_user") || combined.Contains("user_not_found") ||
                     combined.Contains("doesn't belong to an account") ||
                     combined.Contains("não pertence a uma conta"))
                result.State = InstagramLoginState.InvalidUser;
            else if (combined.Contains("please wait") || combined.Contains("aguarde alguns") || statusCode == 429)
                result.State = InstagramLoginState.RateLimited;
            else
                result.State = InstagramLoginState.Failed;
            return result;
        }

        /// <summary>
        /// Caminhos de confirmação que o fluxo clássico da API não resolve.
        /// </summary>
        private static bool MencionaFluxoExterno(string challengePath)
        {
            if (string.IsNullOrWhiteSpace(challengePath)) return false;
            var texto = challengePath.ToLowerInvariant();
            return texto.Contains("auth_platform") ||
                   texto.Contains("bloks") ||
                   texto.Contains("/accounts/login/") ||
                   texto.Contains("two_factor");
        }

        private InstagramSession CaptureSession(string username, string userId)
        {
            var session = new InstagramSession
            {
                Username = username,
                UserId = userId,
                Authorization = _authorization,
                Mid = _mid,
                WwwClaim = _wwwClaim,
                IgURur = _igURur,
                AppVersion = _profile.AppVersion,
                DeviceGuid = _identity.DeviceGuid,
                PhoneId = _identity.PhoneId,
                FamilyDeviceId = _identity.FamilyDeviceId,
                AndroidId = _identity.AndroidId,
                // Fase 5.61 — só para diagnóstico. Ver InstagramSession.
                Locale = _profile.Locale,
                Country = _profile.Country,
                SavedAt = DateTimeOffset.UtcNow
            };

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var uri in new[] { ApiRoot, WebRoot })
            {
                foreach (var cookie in _filter.CookieManager.GetCookies(uri))
                {
                    var key = cookie.Name + "|" + cookie.Domain + "|" + cookie.Path;
                    if (!seen.Add(key)) continue;
                    session.Cookies.Add(new InstagramSessionCookie
                    {
                        Name = cookie.Name,
                        Value = cookie.Value,
                        Domain = cookie.Domain,
                        Path = cookie.Path,
                        Secure = cookie.Secure,
                        HttpOnly = cookie.HttpOnly,
                        Expires = cookie.Expires
                    });
                }
            }
            return session;
        }

        private async Task<ProbeResult> SendProbeAsync(string name, HttpRequestMessage request)
        {
            var stopwatch = Stopwatch.StartNew();
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                stopwatch.Stop();
                UpdateDynamicHeaders(response);
                var cookies = _filter.CookieManager.GetCookies(ApiRoot)
                    .Select(c => c.Name)
                    .Distinct()
                    .OrderBy(n => n)
                    .ToList();
                return new ProbeResult
                {
                    Name = name,
                    Uri = request.RequestUri,
                    StatusCode = (uint)response.StatusCode,
                    ReasonPhrase = response.ReasonPhrase,
                    Elapsed = stopwatch.Elapsed,
                    BodyPreview = Redactor.SafePreview(body),
                    CookieNames = cookies
                };
            }
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, Uri uri)
        {
            var request = new HttpRequestMessage(method, uri);
            // Ate a 5.5 este cabecalho era fixo em "WIFI", definido uma vez na
            // construcao do cliente. Num Lumia que alterna entre Wi-Fi e dados
            // moveis o tempo todo, isso significava o aplicativo AFIRMAR algo
            // falso em toda requisicao. Nao e questao de disfarce: e informacao
            // errada saindo do cliente. Agora e lido por requisicao.
            request.Headers.TryAppendWithoutValidation("X-IG-Connection-Type", DescribeConnectionType());

            // =============================================================
            // Fase 5.61 — cabeçalhos que o cliente oficial manda em toda
            // requisição e este projeto nunca mandou.
            //
            // Sozinho nenhum derruba um login. Somados a um aparelho que o
            // servidor está vendo pela primeira vez, engrossam o perfil de
            // risco exatamente no momento em que ele mais pesa: a primeira
            // vez. Ver o comentário em AppSession sobre a medição de banda —
            // aqui os três valores são MEDIDOS, não sorteados.
            //
            // Dois cabeçalhos da lista ficaram DE FORA de propósito:
            //
            //   `X-IG-Nav-Chain` descreve por quais telas a pessoa passou
            //   até chegar nesta requisição. A referência manda uma trilha
            //   fixa de perfil próprio em tudo, inclusive no login — ou
            //   seja, afirma estar numa tela onde não está. Isso é o mesmo
            //   defeito que a 5.5 corrigiu no `X-IG-Connection-Type`.
            //   Mandá-lo certo exige a interface informar a tela atual, e
            //   isso é mudança maior que esta fase.
            //
            //   `X-Zero-Eh` vai vazio no cliente oficial. Um cabeçalho de
            //   valor vazio pela WinRT é lugar de comportamento surpresa, e
            //   ele não tem efeito conhecido. Fica para quando houver
            //   captura de rede que justifique.
            // =============================================================
            request.Headers.TryAppendWithoutValidation("X-IG-Bandwidth-Speed-KBPS", AppSession.BandwidthSpeedKbps);
            request.Headers.TryAppendWithoutValidation("X-IG-Bandwidth-TotalBytes-B", AppSession.BandwidthTotalBytes);
            request.Headers.TryAppendWithoutValidation("X-IG-Bandwidth-TotalTime-MS", AppSession.BandwidthTotalTimeMs);
            request.Headers.TryAppendWithoutValidation("X-IG-SALT-IDS", AppSession.SaltIds);
            request.Headers.TryAppendWithoutValidation("Priority", "u=3");
            request.Headers.TryAppendWithoutValidation("X-FB-Client-IP", "True");
            request.Headers.TryAppendWithoutValidation("X-FB-Server-Cluster", "True");
            // Acompanha o `X-IG-Connection-Type`, em vez de afirmar "wifi"
            // sempre como faz a referência.
            request.Headers.TryAppendWithoutValidation(
                "Zero-HTTP-Network-Interface",
                DescribeConnectionType().StartsWith("MOBILE", StringComparison.OrdinalIgnoreCase) ? "mobile" : "wifi");
            // Fase 5.32 — ESTA linha era a causa da restricao "Voce nao pode
            // criar varias sessoes". Ate aqui ela era:
            //
            //     "UFS-" + Guid.NewGuid() + "-1"
            //
            // ou seja, uma sessao de aplicativo NOVA a cada requisicao. Ver o
            // comentario grande em Protocol/AppSession.cs.
            request.Headers.TryAppendWithoutValidation("X-Pigeon-Session-Id", AppSession.PigeonSessionId);
            request.Headers.TryAppendWithoutValidation(
                "X-Pigeon-Rawclienttime",
                (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0).ToString("0.000", CultureInfo.InvariantCulture));
            request.Headers.TryAppendWithoutValidation("X-IG-WWW-Claim", string.IsNullOrWhiteSpace(_wwwClaim) ? "0" : _wwwClaim);
            request.Headers.TryAppendWithoutValidation("IG-INTENDED-USER-ID", string.IsNullOrWhiteSpace(_userId) ? "0" : _userId);
            if (!string.IsNullOrWhiteSpace(_mid)) request.Headers.TryAppendWithoutValidation("X-MID", _mid);
            // Fase 5.64 — a identidade assinada do aparelho. Vai em TODA
            // requisição, inclusive nas do endpoint clássico, porque é assim
            // no cliente oficial. Ver Protocol/UsdidIdentity.cs.
            var usdid = CabecalhoUsdid();
            if (!string.IsNullOrWhiteSpace(usdid))
                request.Headers.TryAppendWithoutValidation("X-Meta-Usdid", usdid);
            if (!string.IsNullOrWhiteSpace(_authorization)) request.Headers.TryAppendWithoutValidation("Authorization", _authorization);
            if (!string.IsNullOrWhiteSpace(_userId)) request.Headers.TryAppendWithoutValidation("IG-U-DS-USER-ID", _userId);
            if (!string.IsNullOrWhiteSpace(_igURur)) request.Headers.TryAppendWithoutValidation("IG-U-RUR", _igURur);
            // Reenvia a região do Direct quando o servidor já a informou.
            if (!string.IsNullOrWhiteSpace(_directRegionHint))
                request.Headers.TryAppendWithoutValidation("IG-U-IG-Direct-Region-Hint", _directRegionHint);
            return request;
        }

        /// <summary>
        /// Traduz a conexao atual para os valores que o cliente Android usa.
        /// Em duvida devolve WIFI, que era o comportamento anterior — melhor
        /// manter o padrao antigo do que inventar um valor.
        /// </summary>
        private static string DescribeConnectionType()
        {
            try
            {
                var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                if (profile == null) return "NONE";
                if (profile.IsWlanConnectionProfile) return "WIFI";
                if (profile.IsWwanConnectionProfile) return "MOBILE(LTE)";
                return "WIFI";
            }
            catch
            {
                return "WIFI";
            }
        }

        private void UpdateDynamicHeaders(HttpResponseMessage response)
        {
            string value;
            if (TryGetHeader(response, "ig-set-x-mid", out value)) _mid = value;
            if (TryGetHeader(response, "x-ig-set-www-claim", out value)) _wwwClaim = value;
            if (TryGetHeader(response, "ig-set-ig-u-rur", out value)) _igURur = value;
            if (TryGetHeader(response, "ig-set-authorization", out value)) _authorization = value;

            // Fase 5.59 — ver o comentario de `_passwordKeyId`. Qualquer
            // resposta que traga o par serve; a chave e do servidor, nao do
            // endpoint.
            if (TryGetHeader(response, "ig-set-password-encryption-key-id", out value)) _passwordKeyId = value;
            if (TryGetHeader(response, "ig-set-password-encryption-pub-key", out value)) _passwordPublicKey = value;

            // Fase 5.14 — dica de região do Direct.
            //
            // O Direct da Meta é dividido em regiões. O servidor devolve
            // `IG-Set-IG-U-IG-Direct-Region-Hint` e espera que o cliente reenvie
            // esse valor nas requisições seguintes, para que a escrita caia na
            // mesma região onde a conversa vive.
            //
            // Este cabeçalho NUNCA foi capturado por este projeto. Leitura
            // tolera a ausência (o servidor redireciona internamente), mas
            // escrita de mídia pode acabar na região errada e voltar como um
            // HTTP 500 genérico — que é exatamente o sintoma do
            // `photo_attachment`, com o diagnóstico marcando `região=não` em
            // todas as tentativas, inclusive nas que funcionaram por acaso.
            if (TryGetHeader(response, "ig-set-ig-u-ig-direct-region-hint", out value))
                _directRegionHint = value;
        }

        public bool HasDirectRegionHint
        {
            get { return !string.IsNullOrWhiteSpace(_directRegionHint); }
        }

        private string GetCookieValue(string name)
        {
            foreach (var uri in new[] { ApiRoot, WebRoot })
            {
                var cookie = _filter.CookieManager.GetCookies(uri)
                    .FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                if (cookie != null) return cookie.Value;
            }
            return string.Empty;
        }

        private static JsonObject BuildJson(IDictionary<string, object> values)
        {
            var obj = new JsonObject();
            foreach (var item in values)
            {
                obj[item.Key] = BuildJsonValue(item.Value);
            }
            return obj;
        }

        /// <summary>
        /// Fase 5.28 — extraído de `BuildJson` e ampliado para aninhamento.
        ///
        /// Os tipos que já existiam (null, bool, int, long e o fallback para
        /// string) se comportam EXATAMENTE como antes: os endpoints que já
        /// usavam `BuildJson` não mudam. O que entrou foi suporte a
        /// dicionário aninhado, array e double, exigidos pelo
        /// `media/configure/`, que leva `edits` e `extra` como objetos de
        /// verdade — não como texto.
        /// </summary>
        private static IJsonValue BuildJsonValue(object value)
        {
            if (value == null) return JsonValue.CreateNullValue();
            if (value is bool) return JsonValue.CreateBooleanValue((bool)value);
            if (value is int) return JsonValue.CreateNumberValue((int)value);
            if (value is long) return JsonValue.CreateNumberValue((long)value);
            if (value is double) return JsonValue.CreateNumberValue((double)value);

            var nested = value as IDictionary<string, object>;
            if (nested != null) return BuildJson(nested);

            var array = value as object[];
            if (array != null)
            {
                var jsonArray = new JsonArray();
                foreach (var element in array) jsonArray.Add(BuildJsonValue(element));
                return jsonArray;
            }

            return JsonValue.CreateStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static string GenerateJazoest(string symbols)
        {
            var sum = 0;
            foreach (var c in symbols ?? string.Empty) sum += c;
            return "2" + sum;
        }

        private static bool TryGetHeader(HttpResponseMessage response, string name, out string value)
        {
            value = null;
            return response != null && response.Headers.TryGetValue(name, out value) && !string.IsNullOrWhiteSpace(value);
        }

        private static string GetString(JsonObject obj, string key)
        {
            return obj != null && obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.String
                ? obj[key].GetString()
                : string.Empty;
        }

        private static bool GetBool(JsonObject obj, string key)
        {
            if (obj == null || !obj.ContainsKey(key)) return false;
            var value = obj[key];
            if (value.ValueType == JsonValueType.Boolean) return value.GetBoolean();
            if (value.ValueType == JsonValueType.Number) return Math.Abs(value.GetNumber()) > double.Epsilon;
            if (value.ValueType == JsonValueType.String)
            {
                var text = value.GetString();
                return string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) || text == "1";
            }
            return false;
        }

        private static JsonObject GetObject(JsonObject obj, string key)
        {
            return obj != null && obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.Object
                ? obj[key].GetObject()
                : null;
        }

        private static string GetScalarString(JsonObject obj, string key, string fallback = "")
        {
            if (obj == null || !obj.ContainsKey(key)) return fallback;
            var value = obj[key];
            if (value.ValueType == JsonValueType.String) return value.GetString();
            if (value.ValueType == JsonValueType.Number) return value.GetNumber().ToString("0", CultureInfo.InvariantCulture);
            return fallback;
        }

        private static bool ContainsRecursive(IJsonValue value, string key)
        {
            if (value == null) return false;
            if (value.ValueType == JsonValueType.Object)
            {
                var obj = value.GetObject();
                if (obj.ContainsKey(key)) return true;
                return obj.Any(pair => ContainsRecursive(pair.Value, key));
            }
            if (value.ValueType == JsonValueType.Array)
                return value.GetArray().Any(item => ContainsRecursive(item, key));
            return false;
        }

        private static JsonObject FindObjectRecursive(IJsonValue value, string key)
        {
            if (value == null) return null;
            if (value.ValueType == JsonValueType.Object)
            {
                var obj = value.GetObject();
                if (obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.Object)
                    return obj[key].GetObject();
                foreach (var pair in obj)
                {
                    var found = FindObjectRecursive(pair.Value, key);
                    if (found != null) return found;
                }
            }
            else if (value.ValueType == JsonValueType.Array)
            {
                foreach (var item in value.GetArray())
                {
                    var found = FindObjectRecursive(item, key);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static string FindScalarStringRecursive(IJsonValue value, string key)
        {
            if (value == null) return string.Empty;
            if (value.ValueType == JsonValueType.Object)
            {
                var obj = value.GetObject();
                if (obj.ContainsKey(key))
                {
                    var candidate = obj[key];
                    if (candidate.ValueType == JsonValueType.String) return candidate.GetString();
                    if (candidate.ValueType == JsonValueType.Number)
                        return candidate.GetNumber().ToString("0", CultureInfo.InvariantCulture);
                }
                foreach (var pair in obj)
                {
                    var found = FindScalarStringRecursive(pair.Value, key);
                    if (!string.IsNullOrWhiteSpace(found)) return found;
                }
            }
            else if (value.ValueType == JsonValueType.Array)
            {
                foreach (var item in value.GetArray())
                {
                    var found = FindScalarStringRecursive(item, key);
                    if (!string.IsNullOrWhiteSpace(found)) return found;
                }
            }
            return string.Empty;
        }

        private void AddHeader(string name, string value)
        {
            _http.DefaultRequestHeaders.TryAppendWithoutValidation(name, value);
        }

        // =================================================================
        // Fase 5.73 — o nome do fuso, em vez de um valor fixo.
        //
        // `device_timezone_name` ia sempre como "America/Bahia", tanto para
        // quem esta em Sao Paulo quanto para quem esta em Lisboa. E um sinal
        // que o Instagram usa para ranquear e para deteccao de automacao: um
        // aparelho cujo fuso declarado nunca muda, e nunca bate com o
        // `timezone_offset` enviado ao lado, e um aparelho incoerente.
        //
        // O Windows usa nomes proprios ("E. South America Standard Time"), e
        // nao os da IANA que o Instagram espera. A UWP nao expoe a conversao,
        // entao a tabela cobre os fusos em que este aplicativo e usado e cai
        // no offset como ultimo recurso — melhor um nome plausivel derivado do
        // relogio real do que um valor fixo que nunca corresponde.
        // =================================================================
        private static string NomeDoFusoHorario()
        {
            try
            {
                var offset = TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.Now);
                var minutos = (int)offset.TotalMinutes;
                switch (minutos)
                {
                    case -180: return "America/Sao_Paulo";
                    case -240: return "America/Manaus";
                    case -300: return "America/Rio_Branco";
                    case -120: return "America/Noronha";
                    case 0: return "Europe/Lisbon";
                    case 60: return "Europe/Madrid";
                    case 120: return "Europe/Berlin";
                    case -360: return "America/Chicago";
                    case -420: return "America/Denver";
                    case -480: return "America/Los_Angeles";
                }
                // Sem nome conhecido: um identificador POSIX valido derivado do
                // proprio offset. O sinal e invertido de proposito — e assim
                // que a familia "Etc/GMT" e definida.
                var horas = -(minutos / 60);
                return "Etc/GMT" + (horas >= 0 ? "+" : "") + horas.ToString(CultureInfo.InvariantCulture);
            }
            catch { return "America/Sao_Paulo"; }
        }

        private static string GetTimezoneOffsetSeconds()
        {
            return ((int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalSeconds).ToString();
        }

        // =================================================================
        // Fase 5.32 — bateria e carga de verdade.
        //
        // `battery_level` ia fixo em "100" e `is_charging` fixo em "0", em toda
        // requisicao, para sempre. Um aparelho que declara bateria cheia e
        // nunca carregando, por meses, e informacao falsa saindo do cliente —
        // exatamente o que a nota da 5.5 corrigiu no X-IG-Connection-Type:
        // "nao e questao de disfarce: e informacao errada saindo do cliente".
        //
        // `PowerManager` existe desde o 10.0.10240 e nao pede capability
        // nenhuma. Se por qualquer motivo a leitura falhar, voltamos aos
        // valores antigos — o comportamento de antes desta fase.
        // =================================================================
        private static string GetBatteryLevel()
        {
            try
            {
                var nivel = Windows.System.Power.PowerManager.RemainingChargePercent;
                if (nivel < 0) return "100";
                if (nivel > 100) return "100";
                return nivel.ToString(CultureInfo.InvariantCulture);
            }
            catch { return "100"; }
        }

        private static string GetIsCharging()
        {
            try
            {
                var estado = Windows.System.Power.PowerManager.BatteryStatus;
                return estado == Windows.System.Power.BatteryStatus.Charging ? "1" : "0";
            }
            catch { return "0"; }
        }

        public void Dispose()
        {
            _http.Dispose();
            if (_webHttp != null) _webHttp.Dispose();
        }
    }
}

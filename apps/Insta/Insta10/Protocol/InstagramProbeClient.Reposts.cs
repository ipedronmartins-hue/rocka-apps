using Insta10.ProtocolProbe.Discovery;
using Insta10.ProtocolProbe.Feed;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.102 — reposts.
    ///
    /// A DESCOBERTA: repostar e criar uma NOTA DE MIDIA.
    ///
    /// Nao existe endpoint chamado "repost". Procurar a palavra no pool de
    /// textos dos binarios — que foi a primeira tentativa — nao acha nada, e
    /// a conclusao tirada dali ("o endereco nao existe") estava errada: ele
    /// existe, so nao tem a palavra dentro.
    ///
    /// Lendo o bytecode do metodo `A01` de
    /// `com.instagram.reposts.data.network.OptimisticNetworkOperation`, que e
    /// a camada de rede dos reposts no APK 440.1.0.46.86, aparecem em
    /// sequencia `api/v1/media/create_note/v2/`, os campos do formulario, e
    /// depois `media/delete_note/` com `note_id`. `RepostsRepository.postRepost`
    /// fecha a conta: ele converte a resposta para `MediaNoteResponseIntf`.
    ///
    /// Isso explica os nomes que antes nao faziam sentido: `repost_thought_bubble`
    /// (a nota aparece como balao sobre a publicacao),
    /// `xdt_update_media_note_repost_text`, e `RepostMediaNoteItemFragment` no
    /// binario de iOS.
    ///
    /// CONFIRMADO, E ONDE
    ///
    ///   `media/create_note/v2/`,
    ///   `media/delete_note/` .............. bytecode do APK (metodo A01).
    ///   `/clips/reposts/user/` ............ binario do aplicativo de iOS.
    ///   `repost_grid_items`,
    ///   `repost_more_available`,
    ///   `repost_next_max_id` .............. pool de textos do APK.
    ///   `is_reposted_by_viewer`,
    ///   `repost_count`, `repost_id` ....... pool de textos do APK.
    ///   `xig_delete_repost`,
    ///   `xdt_update_media_note_repost_text`  alternativas GraphQL, nao usadas
    ///                                       aqui: o caminho REST basta.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        // =====================================================================
        // Leitura: a aba "Reposts" do perfil.
        //
        // DE ONDE ISTO VEIO
        //
        // Uma captura de rede da propria pagina de reposts na web
        // (`instagram.com/{usuario}/reposts/`) mostrou a requisicao inteira. O
        // que eu vinha tentando estava errado em dois eixos:
        //
        //   - o caminho REST `clips/reposts/user/` (do binario de iOS) nao
        //     existe mais: responde 404;
        //   - a consulta nao e a do aplicativo Android
        //     (`FetchUserRepostTimelineQuery`, cujo doc_id eu nunca achei),
        //     e sim a da web, `PolarisProfileRepostsTabContentQuery`.
        //
        // O campo raiz, porem, e o MESMO que o bytecode do APK ja tinha
        // apontado: `fetch__XDTUserDict`. As duas consultas leem a mesma
        // arvore; so o identificador e o dominio mudam.
        //
        // O QUE A CAPTURA DEU, LITERALMENTE
        //
        //   POST https://www.instagram.com/graphql/query
        //   doc_id = 37858584450423063
        //   X-FB-Friendly-Name: PolarisProfileRepostsTabContentQuery
        //   X-Root-Field-Name:  fetch__XDTUserDict
        //   X-IG-App-ID:        1217981644879628   (o da WEB, nao o do app)
        //   variables = {"user_id":"...",
        //                "__relay_internal__pv__PolarisShortDramaEnabledrelayprovider":false}
        //
        //   resposta: data.fetch__XDTUserDict.user_reposts_timeline
        //             -> repost_grid_items[].media
        //             -> repost_more_available, repost_next_max_id
        //
        // Os tres nomes da resposta sao exatamente os que o pool de textos do
        // APK ja mostrava. O parser nao precisou mudar por causa disso.
        // =====================================================================

        private const string RepostsDocId = "37858584450423063";
        private const string RepostsFriendlyName = "PolarisProfileRepostsTabContentQuery";
        private const string RepostsRootField = "fetch__XDTUserDict";

        /// <summary>App id da WEB. O do aplicativo movel nao serve nesta rota.</summary>
        private const string RepostsWebAppId = "1217981644879628";

        /// <summary>
        /// As publicacoes que uma conta repostou.
        ///
        /// Vai pelo dominio da web porque e la que a consulta existe. O
        /// `sessionid` obtido no login continua valendo em
        /// `www.instagram.com` — e o mesmo cookie —, e o `csrftoken` ja e
        /// guardado pelo cliente desde o login.
        /// </summary>
        public async Task<InstagramUserMediaPage> ObterRepostsDoPerfilAsync(string userId, string maxId = null, int count = 24)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID ausente.", nameof(userId));

            var variaveis = Obj(
                "user_id", userId,
                // Bandeira interna do Relay. Vai porque a captura mostra que
                // vai: consulta persistida recusa conjunto de variaveis que
                // nao bate com o que ela declara.
                "__relay_internal__pv__PolarisShortDramaEnabledrelayprovider", false);
            if (!string.IsNullOrWhiteSpace(maxId)) variaveis["max_id"] = JsonValue.CreateStringValue(maxId);

            // =========================================================
            // Fase 5.108 - os tokens de CSRF da web.
            //
            // A 5.107 mandou a consulta certa e recebeu HTTP 200 com dados
            // VAZIOS - a aba dizia "Nenhum repost" numa conta que tem cinco.
            // Comparando campo a campo o que este cliente enviava com o que o
            // navegador enviou na captura, faltavam tres coisas:
            //
            //   fb_dtsg   token de sessao do Comet (o "front-end" web)
            //   lsd       token de pagina, tambem no cabecalho X-FB-LSD
            //   jazoest   soma de verificacao do proprio fb_dtsg
            //
            // Sem eles o servidor nao rejeita: ele responde 200 com a arvore
            // vazia. E o pior tipo de falha, porque parece uma conta sem
            // reposts.
            //
            // `jazoest` NAO e um token: e derivado. "2" seguido da soma dos
            // codigos dos caracteres do `fb_dtsg`. Conferido contra a captura:
            // o token dela soma 26163, e o campo capturado e "26163".
            // =========================================================
            var tokens = await ObterTokensDaWebAsync();
            if (tokens == null || string.IsNullOrWhiteSpace(tokens.Item1))
                return new InstagramUserMediaPage
                {
                    StatusCode = 0,
                    Fonte = "PolarisProfileRepostsTabContentQuery",
                    Message = "Nao foi possivel obter os tokens da sessao web."
                };

            var corpo = new Dictionary<string, string>
            {
                ["fb_dtsg"] = tokens.Item1,
                ["jazoest"] = CalcularJazoest(tokens.Item1),
                ["lsd"] = tokens.Item2 ?? string.Empty,
                ["__d"] = "www",
                ["__user"] = "0",
                ["__a"] = "1",
                ["__comet_req"] = "7",
                ["fb_api_caller_class"] = "RelayModern",
                ["fb_api_req_friendly_name"] = RepostsFriendlyName,
                ["server_timestamps"] = "true",
                ["variables"] = variaveis.Stringify(),
                ["doc_id"] = RepostsDocId
            };

            var csrf = GetCookieValue("csrftoken");
            var pedido = CreateWebRequest(HttpMethod.Post, new Uri(WebRoot, "graphql/query"), csrf);
            pedido.Headers.TryAppendWithoutValidation("X-FB-Friendly-Name", RepostsFriendlyName);
            pedido.Headers.TryAppendWithoutValidation("X-Root-Field-Name", RepostsRootField);
            // Sobrescreve o app id que `CreateWebRequest` ja poe: esta rota
            // exige o da web.
            pedido.Headers.TryAppendWithoutValidation("X-IG-App-ID", RepostsWebAppId);
            if (!string.IsNullOrWhiteSpace(tokens.Item2))
                pedido.Headers.TryAppendWithoutValidation("X-FB-LSD", tokens.Item2);
            pedido.Headers.TryAppendWithoutValidation("X-ASBD-ID", "359341");
            // O `Referer` padrao de `CreateWebRequest` aponta para a tela de
            // login. Numa consulta de perfil isso e incoerente com a propria
            // requisicao.
            pedido.Headers.TryAppendWithoutValidation("Referer", "https://www.instagram.com/");
            pedido.Content = new HttpFormUrlEncodedContent(corpo);

            using (pedido)
            using (var resposta = await SendPacedAsync(pedido, HttpCompletionOption.ResponseContentRead))
            {
                var texto = resposta.Content == null ? string.Empty : await resposta.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(resposta);
                return ParseReposts((uint)resposta.StatusCode, texto);
            }
        }

        /// <summary>
        /// `fb_dtsg` e `lsd` da sessao web, buscados uma vez e guardados.
        ///
        /// Os dois vem embutidos no HTML de qualquer pagina de
        /// `www.instagram.com`. Com o cookie de sessao que o login ja deixou,
        /// eles saem ligados a conta; sem ele sairiam anonimos e a consulta
        /// voltaria vazia do mesmo jeito.
        ///
        /// Guardados em memoria porque valem pela sessao inteira: buscar a
        /// cada abertura da aba seria uma pagina de 600 KB por visita.
        /// </summary>
        private async Task<Tuple<string, string>> ObterTokensDaWebAsync()
        {
            if (!string.IsNullOrWhiteSpace(_fbDtsg)) return Tuple.Create(_fbDtsg, _lsd);

            try
            {
                var pedido = CreateWebRequest(HttpMethod.Get, WebRoot, null);
                using (pedido)
                using (var resposta = await SendPacedAsync(pedido, HttpCompletionOption.ResponseContentRead))
                {
                    if (resposta.Content == null) return null;
                    var html = await resposta.Content.ReadAsStringAsync();
                    _fbDtsg = ExtrairEntre(html, "\"dtsg\":{\"token\":\"", "\"");
                    _lsd = ExtrairEntre(html, "\"LSD\",[],{\"token\":\"", "\"");
                }
            }
            catch { return null; }

            return string.IsNullOrWhiteSpace(_fbDtsg) ? null : Tuple.Create(_fbDtsg, _lsd);
        }

        private string _fbDtsg;
        private string _lsd;

        /// <summary>
        /// Recorte simples entre duas marcas. Um analisador de HTML aqui seria
        /// exagero: os dois tokens estao dentro de JSON embutido em script, e
        /// o que se procura e uma sequencia literal.
        /// </summary>
        private static string ExtrairEntre(string texto, string inicio, string fim)
        {
            if (string.IsNullOrEmpty(texto)) return null;
            var i = texto.IndexOf(inicio, StringComparison.Ordinal);
            if (i < 0) return null;
            i += inicio.Length;
            var f = texto.IndexOf(fim, i, StringComparison.Ordinal);
            if (f <= i) return null;
            return texto.Substring(i, f - i);
        }

        /// <summary>
        /// "2" seguido da soma dos codigos dos caracteres do `fb_dtsg`.
        ///
        /// Nao e segredo nem token: e conferencia de integridade do formulario.
        /// Confirmado contra a captura de rede - o `fb_dtsg` dela soma
        /// exatamente o `jazoest` que o navegador enviou.
        /// </summary>
        private static string CalcularJazoest(string dtsg)
        {
            if (string.IsNullOrEmpty(dtsg)) return string.Empty;
            var soma = 0;
            foreach (var ch in dtsg) soma += ch;
            return "2" + soma.ToString(CultureInfo.InvariantCulture);
        }

        private InstagramUserMediaPage ParseReposts(uint statusCode, string body)
        {
            var page = new InstagramUserMediaPage { StatusCode = statusCode, Fonte = "PolarisProfileRepostsTabContentQuery" };

            // =========================================================
            // Fase 5.108 - o prefixo anti-sequestro.
            //
            // Descoberto disparando o pedido de verdade: quando o servidor
            // recusa, a resposta comeca com `for (;;);` antes do JSON. E uma
            // protecao classica contra leitura da resposta por <script> de
            // outro site - o JSON puro seria executavel, este nao e.
            //
            // Sem cortar esse prefixo, o parser dizia so "nao e JSON" e a
            // causa real (que vem em `errorSummary`) ficava escondida.
            // =========================================================
            var texto = (body ?? string.Empty).TrimStart();
            if (texto.StartsWith("for (;;);", StringComparison.Ordinal))
                texto = texto.Substring("for (;;);".Length);
            else if (texto.StartsWith("for(;;);", StringComparison.Ordinal))
                texto = texto.Substring("for(;;);".Length);

            JsonObject raiz;
            if (!JsonObject.TryParse(texto, out raiz))
            {
                page.Message = "Resposta dos reposts nao e JSON.";
                return page;
            }

            // Erro do dispatcher da Meta: vem com HTTP 200 e nao usa `errors`.
            var resumo = GetString(raiz, "errorSummary");
            if (!string.IsNullOrWhiteSpace(resumo))
            {
                var descricao = GetString(raiz, "errorDescription");
                page.Message = string.IsNullOrWhiteSpace(descricao) ? resumo : resumo + " - " + descricao;
                return page;
            }
            page.Message = GetString(raiz, "message");
            foreach (var par in raiz)
                if (!string.IsNullOrWhiteSpace(par.Key) && !page.RootKeys.Contains(par.Key))
                    page.RootKeys.Add(par.Key);

            // Erro de GraphQL vem com HTTP 200. Guardar a mensagem e o que
            // separa "consulta aposentada" de "conta sem reposts".
            if (raiz.ContainsKey("errors") && raiz["errors"].ValueType == JsonValueType.Array)
            {
                foreach (var erro in raiz["errors"].GetArray())
                {
                    if (erro.ValueType != JsonValueType.Object) continue;
                    var t = GetString(erro.GetObject(), "message");
                    if (string.IsNullOrWhiteSpace(t)) continue;
                    page.Message = string.IsNullOrWhiteSpace(page.Message) ? t : page.Message + "; " + t;
                    break;
                }
            }

            // Desce ate o objeto que carrega a lista, em vez de fixar o
            // caminho `data.fetch__XDTUserDict.user_reposts_timeline`: se o
            // envelope ganhar um nivel, a leitura continua achando.
            var timeline = AcharGradeDeReposts(GetObject(raiz, "data") ?? raiz, 0);
            if (timeline == null) return page;

            page.TimelineFound = true;
            foreach (var par in timeline)
                if (!string.IsNullOrWhiteSpace(par.Key) && !page.TimelineKeys.Contains(par.Key))
                    page.TimelineKeys.Add(par.Key);

            page.MoreAvailable = GetBool(timeline, "repost_more_available") || GetBool(timeline, "more_available");
            page.NextMaxId = GetScalarString(timeline, "repost_next_max_id", GetScalarString(timeline, "next_max_id"));

            foreach (var valor in timeline["repost_grid_items"].GetArray())
            {
                page.RawItemCount++;
                if (valor.ValueType != JsonValueType.Object) continue;
                var envelope = valor.GetObject();

                // O id do repost, quando vem, e o que permite desfazer. A
                // resposta da web envelopa so `media`, entao normalmente nao
                // vem — e por isso o registro local (Fase 5.106) continua
                // sendo a fonte do `note_id`.
                var idDoRepost = GetScalarString(envelope, "repost_id");

                var midia = GetObject(envelope, "media") ?? envelope;
                var item = ParseMedia(midia);
                if (item == null) { page.DroppedCount++; continue; }

                item.IsRepostedByViewer = true;
                if (!string.IsNullOrWhiteSpace(idDoRepost) && idDoRepost != item.Id)
                    item.RepostId = idDoRepost;
                page.Items.Add(item);
            }
            return page;
        }

        /// <summary>
        /// Acha o objeto que tem `repost_grid_items`, a qualquer profundidade
        /// razoavel.
        /// </summary>
        private static JsonObject AcharGradeDeReposts(JsonObject no, int profundidade)
        {
            if (no == null || profundidade > 6) return null;
            if (no.ContainsKey("repost_grid_items")
                && no["repost_grid_items"].ValueType == JsonValueType.Array) return no;
            foreach (var par in no)
            {
                if (par.Value == null || par.Value.ValueType != JsonValueType.Object) continue;
                var achado = AcharGradeDeReposts(par.Value.GetObject(), profundidade + 1);
                if (achado != null) return achado;
            }
            return null;
        }

        // =====================================================================
        // Escrita: repostar e desfazer.
        //
        // A FORMA CERTA, E O QUE EU TINHA ERRADO
        //
        // O instagrapi 2.18.18 traz `media_note_create`, que e exatamente este
        // fluxo. Comparando com o que este cliente mandava, eram CINCO
        // diferencas, e cada uma sozinha ja explicava o HTTP 400:
        //
        //   1. o corpo NAO e assinado. Todas as outras acoes deste cliente vao
        //      em `signed_body=SIGNATURE.{...}`; esta vai em formulario
        //      simples. Mandar assinado faz o servidor nao achar campo nenhum.
        //   2. `media_id` e o id COMPLETO (`pk_userid`), nao o `pk` sozinho.
        //   3. `note_style` = 13. Ele nao aparece na lista de campos que o
        //      bytecode monta, mas o servidor exige — e 13 e o valor de fio de
        //      REPOST, o mesmo numero que a leitura do <clinit> do enum
        //      `NoteStyle` ja tinha apontado. Eu tinha o numero certo e nao
        //      mandei, por excesso de cautela.
        //   4. `audience` = 7, nao 0. O 0 vem das Notas de perfil, que sao
        //      outra coisa.
        //   5. `inventory_source` = "recommended_clips_chaining_model" e
        //      `event_source` = "ufi" sao valores reais. Eu tinha inventado os
        //      dois, depois removido os dois — e a ausencia tambem quebra.
        //
        // Vale registrar o erro de metodo: `media_note_create` ja existia na
        // copia do instagrapi que eu tinha aqui desde o comeco. Nao apareceu
        // porque procurei pela palavra "repost", e a funcao nao a menciona em
        // lugar nenhum. Procurar pelo NOME DA FUNCIONALIDADE em vez de pelo
        // MECANISMO custou tres versoes.
        // =====================================================================

        /// <summary>Caminho de criacao, sem o `api/v1/` que o envio acrescenta.</summary>
        private const string CaminhoCriarRepost = "media/create_note/v2/";

        /// <summary>Caminho para desfazer. `note_id`, nao id de midia.</summary>
        private const string CaminhoApagarRepost = "media/delete_note/";

        /// <summary>Valor de fio de `NoteStyle.REPOST`.</summary>
        private const int EstiloDeNotaRepost = 13;

        /// <summary>Audiencia que o aplicativo oficial manda numa nota de midia.</summary>
        private const int AudienciaDaNotaDeMidia = 7;

        /// <summary>
        /// De onde a acao partiu. Os dois sao valores reais do aplicativo
        /// oficial; trocar por um nome inventado derruba o pedido.
        /// </summary>
        private const string OrigemDaNota = "recommended_clips_chaining_model";
        private const string EventoDaNota = "ufi";

        /// <summary>
        /// Reposta uma midia criando a nota presa a ela.
        /// </summary>
        /// <param name="mediaId">
        /// O id COMPLETO da midia (`pk_userid`), nao o `pk` sozinho.
        /// </param>
        /// <param name="texto">
        /// O Android permite repostar com um comentario junto. Vazio e o
        /// repost simples, que e o que a interface faz hoje.
        /// </param>
        public async Task<InstagramRepostResultado> RepostarAsync(string mediaId, string texto = null,
                                                                  string modulo = "clips_viewer_clips_tab")
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(mediaId))
                throw new ArgumentException("Id da midia ausente.", nameof(mediaId));

            var dados = new Dictionary<string, string>
            {
                ["inventory_source"] = OrigemDaNota,
                ["media_client_position"] = "0",
                ["media_id"] = mediaId,
                ["note_style"] = EstiloDeNotaRepost.ToString(CultureInfo.InvariantCulture),
                ["carousel_index"] = "-1",
                ["text"] = texto ?? string.Empty,
                ["_uuid"] = _identity.DeviceGuid,
                ["audience"] = AudienciaDaNotaDeMidia.ToString(CultureInfo.InvariantCulture),
                ["event_source"] = EventoDaNota,
                ["container_module"] = modulo
            };

            var bruto = await EnviarNotaDeMidiaAsync(CaminhoCriarRepost, dados);
            var resultado = new InstagramRepostResultado
            {
                StatusCode = bruto.Item1,
                Message = bruto.Item2 == null ? null : GetString(bruto.Item2, "message"),
                Status = bruto.Item2 == null ? null : GetString(bruto.Item2, "status")
            };
            if (bruto.Item2 != null) resultado.NoteId = AcharIdDaNota(bruto.Item2, 0);
            return resultado;
        }

        /// <summary>
        /// Desfaz um repost apagando a nota.
        /// </summary>
        /// <param name="noteId">
        /// O id DA NOTA. Nao e o id da midia — o proprio APK avisa disso na
        /// mensagem "Unable to find repost note id for deletion".
        /// </param>
        public async Task<InstagramRepostResultado> DesfazerRepostAsync(string noteId,
                                                                        string modulo = "clips_viewer_clips_tab")
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(noteId))
                throw new ArgumentException("Id da nota ausente.", nameof(noteId));

            var dados = new Dictionary<string, string>
            {
                ["inventory_source"] = OrigemDaNota,
                ["carousel_index"] = "-1",
                ["_uuid"] = _identity.DeviceGuid,
                ["event_source"] = EventoDaNota,
                ["container_module"] = modulo,
                ["note_id"] = noteId
            };

            var bruto = await EnviarNotaDeMidiaAsync(CaminhoApagarRepost, dados);
            return new InstagramRepostResultado
            {
                StatusCode = bruto.Item1,
                Message = bruto.Item2 == null ? null : GetString(bruto.Item2, "message"),
                Status = bruto.Item2 == null ? null : GetString(bruto.Item2, "status")
            };
        }

        /// <summary>
        /// Envia o formulario SEM assinatura, e devolve o JSON inteiro.
        ///
        /// Os dois pontos em que isto difere de `SendSignedActionAsync`:
        /// nao ha `signed_body` (os campos vao soltos), e a resposta volta
        /// completa — a criacao precisa do id da nota, que
        /// `InstagramActionResult` nao guardaria.
        /// </summary>
        private async Task<Tuple<uint, JsonObject>> EnviarNotaDeMidiaAsync(string endpoint,
                                                                           IDictionary<string, string> dados)
        {
            var pedido = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/" + endpoint));
            pedido.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "ClipsViewerFragment:clips_viewer_clips_tab:1:button::");
            pedido.Content = new HttpFormUrlEncodedContent(dados);

            using (pedido)
            using (var resposta = await SendPacedAsync(pedido, HttpCompletionOption.ResponseContentRead))
            {
                var corpo = resposta.Content == null ? string.Empty : await resposta.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(resposta);
                NotarPossivelRestricao((uint)resposta.StatusCode, corpo);
                JsonObject raiz;
                if (!JsonObject.TryParse(corpo ?? string.Empty, out raiz)) raiz = null;
                return Tuple.Create((uint)resposta.StatusCode, raiz);
            }
        }

        /// <summary>
        /// Acha o id da nota recem-criada na resposta.
        ///
        /// O envelope varia (`media_note`, `note`, `data`...), entao a busca e
        /// pela forma: um objeto que tenha `id` e algum campo de nota. Guardar
        /// esse id importa porque e a UNICA forma de desfazer depois.
        /// </summary>
        private static string AcharIdDaNota(JsonObject no, int profundidade)
        {
            if (no == null || profundidade > 5) return null;

            var pareceNota = no.ContainsKey("id")
                             && (no.ContainsKey("text") || no.ContainsKey("media_id")
                                 || no.ContainsKey("audience") || no.ContainsKey("note_style"));
            if (pareceNota)
            {
                var id = GetScalarString(no, "id");
                if (!string.IsNullOrWhiteSpace(id)) return id;
            }

            foreach (var par in no)
            {
                if (par.Value == null) continue;
                if (par.Value.ValueType == JsonValueType.Object)
                {
                    var achado = AcharIdDaNota(par.Value.GetObject(), profundidade + 1);
                    if (!string.IsNullOrWhiteSpace(achado)) return achado;
                }
                else if (par.Value.ValueType == JsonValueType.Array)
                {
                    foreach (var filho in par.Value.GetArray())
                    {
                        if (filho.ValueType != JsonValueType.Object) continue;
                        var achado = AcharIdDaNota(filho.GetObject(), profundidade + 1);
                        if (!string.IsNullOrWhiteSpace(achado)) return achado;
                    }
                }
            }
            return null;
        }
    }
}

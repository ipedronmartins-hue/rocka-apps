using Insta10.ProtocolProbe.Discovery;
using Insta10.ProtocolProbe.Feed;
using Insta10.ProtocolProbe.Stories;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    public sealed partial class InstagramProbeClient
    {
        /// <summary>
        /// Fase 5.75 — o id da conta autenticada, com recuperacao.
        ///
        /// Ate aqui isto era so `_userId`, e quando ele vinha vazio — sessao
        /// restaurada de uma gravacao antiga, ou login por um caminho que nao
        /// preencheu o campo — o toque no icone do proprio perfil virava um
        /// no-op silencioso: nada abria e nada era dito.
        ///
        /// O cookie `ds_user_id` acompanha toda sessao autenticada, entao ele
        /// serve de segunda fonte. Se ainda assim faltar, quem chama recebe
        /// vazio e deve AVISAR, nunca engolir.
        /// </summary>
        public string AuthenticatedUserId
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(_userId)) return _userId;
                var doCookie = GetCookieValue("ds_user_id");
                if (!string.IsNullOrWhiteSpace(doCookie)) _userId = doCookie;
                return _userId;
            }
        }

        public async Task<InstagramUserSearchResult> SearchUsersAsync(string query, int count = 30)
        {
            EnsureAuthenticated();
            query = (query ?? string.Empty).Trim().TrimStart('@');
            if (string.IsNullOrWhiteSpace(query))
                throw new ArgumentException("Informe um nome para pesquisar.", nameof(query));
            if (count < 1) count = 1;
            if (count > 50) count = 50;

            var uri = new Uri(ApiRoot,
                "api/v1/users/search/?query=" + Uri.EscapeDataString(query) +
                "&count=" + count.ToString(CultureInfo.InvariantCulture));
            var request = CreateRequest(HttpMethod.Get, uri);
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "SearchFragment:search:1:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseUserSearch((uint)response.StatusCode, body);
            }
        }

        public async Task<InstagramUserProfileResult> GetUserInfoAsync(string userId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID ausente.", nameof(userId));
            // =============================================================
            // Fase 5.75 — AQUI estava o "sigo, saio, volto, e aparece Seguir".
            //
            // O caminho ia com `entry_point=self_profile` e
            // `from_module=self_profile` FIXOS — ou seja, toda vez que o
            // aplicativo abria o perfil de outra pessoa, dizia ao Instagram que
            // aquele era o proprio perfil.
            //
            // O servidor responde de acordo: para o proprio perfil ele NAO
            // manda `friendship_status`, porque ninguem segue a si mesmo. Sem
            // esse bloco, `IsFollowing` era lido como falso e o botao voltava
            // para "Seguir" — mesmo com o follow tendo sido gravado.
            //
            // O `profile` usado agora e o valor que o proprio aplicativo iOS
            // usa (23 ocorrencias no binario, contra 1 de `self_profile`).
            // =============================================================
            var ehProprioPerfil = !string.IsNullOrWhiteSpace(_userId) &&
                                  string.Equals(userId, _userId, StringComparison.Ordinal);
            var modulo = ehProprioPerfil ? "self_profile" : "profile";
            var path = "api/v1/users/" + Uri.EscapeDataString(userId) +
                       "/info/?is_prefetch=false&entry_point=" + modulo +
                       "&from_module=" + modulo + "&is_app_start=false";
            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, path));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "ProfileMediaTabFragment:" + modulo + ":1:button::");
            InstagramUserProfileResult perfil;
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                perfil = ParseUserProfile((uint)response.StatusCode, body);
            }

            // Rede de seguranca: perfil de outra pessoa que voltou sem
            // relacionamento. Em vez de assumir "nao segue" — que era o defeito
            // — perguntamos ao endpoint que existe para isso.
            if (!ehProprioPerfil && perfil != null && perfil.IsSuccess &&
                perfil.User != null && !perfil.TemRelacionamento)
            {
                try
                {
                    var rel = await ObterRelacionamentoAsync(userId);
                    if (rel != null)
                    {
                        // Fase 5.95 — os dois estados agora sao separados: o
                        // botao precisa distinguir "Seguindo" de "Pedido feito".
                        perfil.User.IsFollowing = rel.IsFollowing;
                        perfil.User.IsOutgoingRequest = rel.IsOutgoingRequest;
                        perfil.User.IsFollowedBy = rel.IsFollowedBy;
                        perfil.TemRelacionamento = true;
                    }
                }
                catch { /* diagnostico opcional: nunca derruba o perfil */ }
            }
            return perfil;
        }

        /// <summary>
        /// Fase 5.75 — pergunta ao Instagram quem e a conta conectada e fixa o
        /// id. Ultimo recurso para quando a sessao restaurada nao trouxe o
        /// campo; devolve vazio se nem assim der.
        /// </summary>
        public async Task<string> RecuperarIdDaContaAsync()
        {
            var jaTemos = AuthenticatedUserId;
            if (!string.IsNullOrWhiteSpace(jaTemos)) return jaTemos;
            try
            {
                var uri = new Uri(ApiRoot, "api/v1/accounts/current_user/?edit=true");
                var request = CreateRequest(HttpMethod.Get, uri);
                using (request)
                using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
                {
                    var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                    UpdateDynamicHeaders(response);
                    JsonObject root;
                    if (!JsonObject.TryParse(body ?? string.Empty, out root)) return null;
                    var user = GetObject(root, "user");
                    var pk = GetScalarString(user, "pk");
                    if (!string.IsNullOrWhiteSpace(pk)) _userId = pk;
                    return _userId;
                }
            }
            catch { return null; }
        }

        /// <summary>
        /// Fase 5.75 — o estado real de relacionamento com um perfil.
        /// `users/{id}/info/` nem sempre traz `friendship_status`; este
        /// endpoint existe exatamente para responder isso, e e o mesmo que o
        /// aplicativo oficial usa.
        /// </summary>
        public async Task<InstagramFriendshipResult> ObterRelacionamentoAsync(string userId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) return null;
            var uri = new Uri(ApiRoot, "api/v1/friendships/show/" + Uri.EscapeDataString(userId) + "/");
            var request = CreateRequest(HttpMethod.Get, uri);
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                JsonObject root;
                if (!JsonObject.TryParse(body ?? string.Empty, out root)) return null;
                // A resposta vem com os campos na raiz, sem envelope.
                return new InstagramFriendshipResult
                {
                    StatusCode = (uint)response.StatusCode,
                    HasFriendshipStatus = root.ContainsKey("following"),
                    IsFollowing = GetBool(root, "following"),
                    IsOutgoingRequest = GetBool(root, "outgoing_request"),
                    IsFollowedBy = GetBool(root, "followed_by"),
                    IsPrivate = GetBool(root, "is_private")
                };
            }
        }

        /// <summary>
        /// Fase 5.92 — as publicacoes que a conta curtiu.
        ///
        /// `feed/liked/` e o mesmo endpoint que a tela "Sua atividade >
        /// Curtidas" do aplicativo oficial usa. Devolve no formato REST comum
        /// (`items`, `more_available`, `next_max_id`), entao o parser da grade
        /// do perfil serve sem alteracao.
        /// </summary>
        public async Task<InstagramUserMediaPage> ObterCurtidasAsync(string maxId = null)
        {
            EnsureAuthenticated();
            var path = "api/v1/feed/liked/";
            if (!string.IsNullOrWhiteSpace(maxId)) path += "?max_id=" + Uri.EscapeDataString(maxId);
            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, path));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "ProfileMediaTabFragment:self_profile:1:button::,YourActivityFragment:your_activity:2:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseUserMedia((uint)response.StatusCode, body);
            }
        }

        /// <summary>
        /// Fase 5.92 — as publicacoes arquivadas (visiveis so para voce).
        ///
        /// `feed/only_me_feed/` foi confirmado nos dois aplicativos oficiais
        /// (binario do iOS e APK do Android).
        /// </summary>
        public async Task<InstagramUserMediaPage> ObterArquivadasAsync(string maxId = null)
        {
            EnsureAuthenticated();
            var path = "api/v1/feed/only_me_feed/";
            if (!string.IsNullOrWhiteSpace(maxId)) path += "?max_id=" + Uri.EscapeDataString(maxId);
            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, path));
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseUserMedia((uint)response.StatusCode, body);
            }
        }

        /// <summary>
        /// Fase 5.76 — as publicacoes salvas.
        ///
        /// O botao de salvar ja gravava no servidor desde sempre, mas nao
        /// havia onde ver o resultado: o item "Salvos" do menu apontava para a
        /// tela de "indisponivel". Salvar funcionava e parecia nao funcionar.
        ///
        /// `feed/saved/all/` e o endpoint que devolve tudo que foi salvo,
        /// independente de colecao. Confirmado no binario do iOS 431, ao lado
        /// de `feed/saved/` e `feed/saved/clips/`.
        /// </summary>
        public async Task<InstagramUserMediaPage> GetSavedMediaAsync(string maxId = null)
        {
            EnsureAuthenticated();
            var path = "api/v1/feed/saved/all/?include_igtv_preview=false";
            if (!string.IsNullOrWhiteSpace(maxId)) path += "&max_id=" + Uri.EscapeDataString(maxId);
            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, path));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "ProfileMediaTabFragment:self_profile:1:button::,SavedFeedFragment:feed_saved:2:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseUserMedia((uint)response.StatusCode, body);
            }
        }

        // Fase 5.98 - a consulta da grade do perfil do aplicativo oficial.
        // O `client_doc_id` e um numero que o Instagram pode aposentar sem
        // aviso; e por isso que existe a queda para REST logo abaixo.
        private const string GradeDoPerfilDocId = "56030350814417327502004290437";
        private const string GradeDoPerfilFriendlyName = "IGProfileTimelineQuery";

        /// <summary>
        /// Fase 5.98.2 - o campo raiz da consulta, extraido do DEX do APK
        /// oficial 440.1.0.46.86: `xdt_api__v1__profile_timeline`.
        ///
        /// A leitura das Notas (Fase 5.84) ja tinha ensinado que o servidor
        /// exige `X-Root-Field-Name` nesta familia de consulta - sem ele a
        /// resposta volta sem os dados, com HTTP 200 e nenhuma mensagem de
        /// erro. Foi um dos cinco pontos que faziam as Notas nunca carregarem.
        /// </summary>
        private const string GradeDoPerfilRootField = "xdt_api__v1__profile_timeline";

        /// <summary>
        /// Liga uma vez quando o GraphQL da grade falha, e nao desliga mais
        /// nesta sessao: insistir a cada rolagem dobraria as requisicoes.
        /// </summary>
        private bool _gradeGraphIndisponivel;

        /// <summary>
        /// Perfis em que a segunda fonte ja foi consultada nesta sessao. Ver o
        /// bloco da Fase 5.100 em <see cref="GetUserMediaAsync"/>.
        /// </summary>
        private readonly HashSet<string> _perfisJaConferidos = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// A grade de publicacoes de um perfil.
        ///
        /// Fase 5.98.1 - passa a somar as duas fontes quando elas discordam.
        ///
        /// A 5.98 ja tinha descoberto que `api/v1/feed/user/` nao devolve
        /// publicacao feita em colaboracao com outra conta, e por isso passou
        /// a tentar `IGProfileTimelineQuery` primeiro. So que "tentar uma e
        /// cair para a outra" resolve o caso em que a primeira falha inteira,
        /// e NAO o caso em que ela responde com sucesso trazendo menos do que
        /// deveria - que foi o que aconteceu no perfil do relato: o cabecalho
        /// dizia "2 posts" e a grade mostrou 1.
        ///
        /// `totalEsperado` e o `media_count` que o proprio perfil declara. Com
        /// ele da para saber que falta alguma coisa, em vez de supor. Quando
        /// faltam publicacoes E nao ha proxima pagina, a outra fonte e
        /// consultada uma vez e o que ela tiver de novo entra na lista.
        ///
        /// Isso custa UMA requisicao a mais, e so em duas condicoes juntas:
        /// primeira pagina do perfil, e contagem menor que a declarada. Perfil
        /// em que as duas fontes concordam - a maioria - continua com uma
        /// requisicao so, o que importa para nao voltar a disparar o aviso de
        /// "comportamento automatizado" que a Fase 5.90 tratou.
        /// </summary>
        public async Task<InstagramUserMediaPage> GetUserMediaAsync(string userId, string maxId = null,
                                                                    int count = 24, long totalEsperado = 0)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID ausente.", nameof(userId));
            if (count < 1) count = 1;
            if (count > 50) count = 50;

            InstagramUserMediaPage pagina = null;
            var veioDoGrafo = false;
            string relatoDoGrafo = _gradeGraphIndisponivel ? "nao tentado (marcado indisponivel)" : null;

            if (!_gradeGraphIndisponivel)
            {
                try { pagina = await ObterGradeDoPerfilGraphAsync(userId, maxId, count); }
                catch (Exception erro) { pagina = null; relatoDoGrafo = "excecao: " + erro.Message; }

                if (relatoDoGrafo == null) relatoDoGrafo = ResumirTentativa(pagina);

                // Cuidado com a diferenca entre "a consulta morreu" e "esta
                // conta nao tem publicacao nenhuma". Perfil vazio responde
                // certinho, com a grade presente e zero itens - marcar o
                // GraphQL como morto ali desligaria a consulta para o resto
                // da sessao por causa de um perfil vazio qualquer.
                //
                // `TimelineFound` e o que separa os dois: ele so fica ligado
                // quando a resposta REALMENTE trouxe `profile_grid_items`.
                // Grade presente e vazia e uma resposta valida: fica com ela, e
                // a conferencia contra `media_count` mais abaixo ainda manda o
                // REST olhar se o perfil disser que ha publicacoes.
                if (pagina != null && pagina.TimelineFound) veioDoGrafo = true;
                else
                {
                    // O `client_doc_id` da consulta pode ser aposentado pelo
                    // Instagram sem aviso. Quando isso acontecer, nao adianta
                    // insistir a cada rolagem: marca e segue no REST.
                    _gradeGraphIndisponivel = true;
                    pagina = null;
                }
            }

            if (pagina == null) pagina = await ObterGradeDoPerfilRestAsync(userId, maxId, count);
            pagina.Fonte = veioDoGrafo ? "graphql" : "rest";
            pagina.TotalDeclarado = totalEsperado;
            pagina.TentativaGraph = relatoDoGrafo;

            // =============================================================
            // Fase 5.100 - a conferencia acontece UMA VEZ por perfil, por
            // sessao.
            //
            // A 5.98.1 disparava a segunda fonte sempre que viessem menos
            // publicacoes do que o contador do perfil declara. Isso partia de
            // uma premissa errada: a de que a diferenca so pode ser falha
            // nossa.
            //
            // Ela nao pode. `media_count` conta publicacoes que o perfil TEM,
            // e uma delas pode simplesmente nao estar disponivel para ser
            // buscada - apagada, arquivada, restrita, ou de uma colaboracao
            // desfeita. Nesse caso a diferenca e permanente e correta, e sem
            // este limite o cliente pediria a segunda fonte toda vez que o
            // perfil fosse aberto, para sempre, sem nunca achar nada.
            //
            // Requisicao repetida e inutil e exatamente o padrao que faz o
            // Instagram acusar "comportamento automatizado" (Fase 5.90). Uma
            // tentativa por perfil resolve o caso em que falta mesmo, e para
            // de insistir no caso em que nao falta.
            // =============================================================
            var jaConferido = _perfisJaConferidos.Contains(userId);
            var faltaAlguma = string.IsNullOrWhiteSpace(maxId)
                              && totalEsperado > 0
                              && pagina.Items.Count < totalEsperado
                              && !pagina.MoreAvailable
                              && !jaConferido;
            if (faltaAlguma) _perfisJaConferidos.Add(userId);

            if (faltaAlguma)
            {
                InstagramUserMediaPage outra = null;
                try
                {
                    if (veioDoGrafo)
                    {
                        outra = await ObterGradeDoPerfilRestAsync(userId, null, count);
                    }
                    else
                    {
                        outra = await ObterGradeDoPerfilGraphAsync(userId, null, count);
                        pagina.TentativaGraph = "conferencia -> " + ResumirTentativa(outra);
                    }
                }
                catch (Exception erro)
                {
                    outra = null;
                    if (!veioDoGrafo) pagina.TentativaGraph = "conferencia -> excecao: " + erro.Message;
                }

                if (outra != null && outra.Items.Count > 0)
                {
                    var conhecidos = new HashSet<string>();
                    foreach (var item in pagina.Items)
                        if (item != null) conhecidos.Add(item.Id ?? string.Empty);

                    var antes = pagina.Items.Count;
                    foreach (var item in outra.Items)
                    {
                        if (item == null) continue;
                        var chave = item.Id ?? string.Empty;
                        if (conhecidos.Contains(chave)) continue;
                        conhecidos.Add(chave);
                        pagina.Items.Add(item);
                    }

                    if (pagina.Items.Count > antes)
                    {
                        pagina.Fonte += "+" + (veioDoGrafo ? "rest" : "graphql");
                        // Somar duas listas embaralha a ordem. A grade do
                        // Instagram e fixada primeiro, depois da mais recente
                        // para a mais antiga - e e assim que ela tem que
                        // voltar a ficar depois da soma.
                        var ordenados = pagina.Items
                            .OrderByDescending(x => x.IsPinnedToProfile)
                            .ThenByDescending(x => x.TakenAt)
                            .ToList();
                        pagina.Items.Clear();
                        foreach (var item in ordenados) pagina.Items.Add(item);
                    }

                    // A soma so vale se a outra fonte tambem souber paginar.
                    if (!pagina.MoreAvailable && outra.MoreAvailable)
                    {
                        pagina.MoreAvailable = true;
                        pagina.NextMaxId = outra.NextMaxId;
                    }
                }
            }

            return pagina;
        }

        /// <summary>
        /// Uma linha dizendo o que a consulta GraphQL respondeu. E o que
        /// permite diagnosticar uma grade incompleta sem pedir captura de
        /// rede: HTTP, se a grade foi achada, quantos itens, e a mensagem de
        /// erro quando ha.
        /// </summary>
        private static string ResumirTentativa(InstagramUserMediaPage p)
        {
            if (p == null) return "sem resposta";
            var texto = "HTTP " + p.StatusCode + ", itens " + p.Items.Count;
            if (!p.TimelineFound) texto += ", grade nao encontrada";
            if (p.DroppedCount > 0) texto += ", descartados " + p.DroppedCount;
            if (p.RootKeys.Count > 0) texto += ", raiz [" + string.Join(" ", p.RootKeys) + "]";
            if (p.TimelineFound && p.TimelineKeys.Count > 0)
                texto += ", grade [" + string.Join(" ", p.TimelineKeys) + "]";
            if (!string.IsNullOrWhiteSpace(p.Message)) texto += ", msg: " + p.Message;
            return texto;
        }

        /// <summary>
        /// Fase 5.99 - tira a publicacao da grade do perfil sem apaga-la.
        ///
        /// `feed/profile_grid/remove/` sai do DEX do APK oficial
        /// (440.1.0.46.86), onde aparece ao lado do par `feed/profile_grid/add/`
        /// - o que confirma que a acao tem volta. E por isso que ESTA foi
        /// ligada e "Parar de compartilhar" nao: aquela nao tem par de
        /// desfazer.
        ///
        /// Usado em publicacao de colaboracao: o coautor pode escolher que ela
        /// nao apareca no proprio perfil, sem mexer no perfil de quem publicou.
        /// </summary>
        public async Task<InstagramActionResult> RemoverDaGradeDoPerfilAsync(string mediaPk)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(mediaPk))
                throw new ArgumentException("Id da midia ausente.", nameof(mediaPk));

            return await SendSignedActionAsync("feed/profile_grid/remove/", new Dictionary<string, object>
            {
                ["media_id"] = mediaPk,
                ["_uuid"] = _identity.DeviceGuid
            });
        }

        /// <summary>
        /// O caminho REST classico (`api/v1/feed/user/{id}/`).
        ///
        /// Continua existindo porque e o unico que nao depende de um
        /// `client_doc_id`, que expira. Ele NAO traz publicacao em
        /// colaboracao: devolve o que a conta publicou, e nada mais.
        /// </summary>
        public async Task<InstagramUserMediaPage> ObterGradeDoPerfilRestAsync(string userId, string maxId, int count)
        {
            EnsureAuthenticated();
            if (count < 1) count = 1;
            if (count > 50) count = 50;

            var path = "api/v1/feed/user/" + Uri.EscapeDataString(userId) + "/?count=" + count;
            if (!string.IsNullOrWhiteSpace(maxId))
                path += "&max_id=" + Uri.EscapeDataString(maxId);
            // `exclude_comment=false` traz `preview_comments`, os dois
            // comentarios que o Android mostra embaixo da legenda.
            path += "&exclude_comment=false&only_fetch_first_carousel_media=false";

            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, path));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "ProfileMediaTabFragment:profile:1:button::");

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseUserMedia((uint)response.StatusCode, body);
            }
        }

        /// <summary>
        /// Fase 5.98 - a grade do perfil pela mesma consulta do aplicativo
        /// oficial (`IGProfileTimelineQuery`).
        ///
        /// A resposta traz `profile_grid_items`, cada um envelopando uma
        /// `media` no formato "xdt": os campos sao os mesmos do REST, mas o
        /// usuario as vezes vem com `id` no lugar de `pk`, e o `id` da midia
        /// as vezes vem sem o sufixo `_{userId}`. `ParseMedia` ja normaliza
        /// os dois casos.
        /// </summary>
        public async Task<InstagramUserMediaPage> ObterGradeDoPerfilGraphAsync(string userId, string maxId, int count)
        {
            EnsureAuthenticated();
            if (count < 1) count = 1;
            if (count > 50) count = 50;

            var variaveis = Obj(
                "request_media_chunk", true,
                "skip_clips_captions_fields", false,
                "fetch_profile_grid_items", true,
                "exclude_comment", "false",
                "request_hints_chunk", false,
                "include_unseen_media_ids", false,
                // Publicacao fixada continua na grade: e a que leva o alfinete.
                "exclude_pinned_posts", false,
                "enable_carousel_media_count_in_deferred", true,
                "include_fb_mentioned_users", false,
                "include_attribution_ui_data", true,
                "include_profile_grid_rendering_option", false,
                "count", count,
                // Quantas fotos de cada carrossel ja chegam na primeira
                // resposta. O oficial pede 5 e busca o resto sob demanda;
                // aqui pedimos 12 de uma vez porque nao ha busca diferida
                // implementada - e um carrossel de 12 e mais que o comum.
                "initial_count_carousel_media", 12,
                // A variavel que faltava. Sem ela, publicacao feita em
                // colaboracao com outra conta nao aparece no perfil de quem
                // e coautor.
                "exclude_collaborative_posts", false,
                "include_is_photo_comments_composer_enabled_for_author", false,
                "include_associated_highlights", false,
                "include_attribution_ui_data_v2", true,
                "include_media_notes_fields", true,
                "include_eligible_insights_entrypoints", false,
                "include_accessibility_caption_for_carousel", true,
                "defer_maybe_non_essential_lightweight_fields", false,
                "num_previews_for_associated_highlights", 3,
                "include_videos_for_associated_highlights", false,
                "exclude_user", false,
                "defer_hints_chunk", false,
                "exclude_highlights", true,
                "include_ring_creator_fields", false,
                "include_timeline_ordered_edge", false,
                "user_id", userId,
                "exclude_besties_content", true,
                "force_compute_user_tags", false,
                "enable_profile_fm_integration", false,
                "include_is_unseen_by_viewer", false);

            if (!string.IsNullOrWhiteSpace(maxId)) variaveis["max_id"] = JsonValue.CreateStringValue(maxId);

            var corpo = new Dictionary<string, string>
            {
                ["method"] = "post",
                ["pretty"] = "false",
                ["format"] = "json",
                ["server_timestamps"] = "true",
                ["locale"] = "user",
                ["fb_api_req_friendly_name"] = GradeDoPerfilFriendlyName,
                ["fb_api_caller_class"] = "graphservice",
                ["client_doc_id"] = GradeDoPerfilDocId,
                ["variables"] = variaveis.Stringify()
            };

            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "graphql/query"));
            request.Headers.TryAppendWithoutValidation("X-FB-Friendly-Name", GradeDoPerfilFriendlyName);
            request.Headers.TryAppendWithoutValidation("X-Root-Field-Name", GradeDoPerfilRootField);
            request.Headers.TryAppendWithoutValidation("X-Client-Doc-Id", GradeDoPerfilDocId);
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "ProfileMediaTabFragment:profile:1:button::");
            request.Content = new HttpFormUrlEncodedContent(corpo);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseGradeDoPerfilGraph((uint)response.StatusCode, body);
            }
        }

        private InstagramUserMediaPage ParseGradeDoPerfilGraph(uint statusCode, string body)
        {
            var page = new InstagramUserMediaPage { StatusCode = statusCode };
            JsonObject raiz;
            if (!JsonObject.TryParse(body ?? string.Empty, out raiz))
            {
                page.Message = "Resposta da grade do perfil nao e JSON.";
                return page;
            }
            page.Message = GetString(raiz, "message");
            foreach (var par in raiz)
            {
                if (string.IsNullOrWhiteSpace(par.Key)) continue;
                if (!page.RootKeys.Contains(par.Key)) page.RootKeys.Add(par.Key);
            }

            // Erro do GraphQL vem em `errors`, com HTTP 200. Guardar a
            // mensagem e o que permite distinguir "doc_id aposentado" de
            // "conta sem publicacoes" olhando uma linha de log.
            if (raiz.ContainsKey("errors") && raiz["errors"].ValueType == JsonValueType.Array)
            {
                foreach (var erro in raiz["errors"].GetArray())
                {
                    if (erro.ValueType != JsonValueType.Object) continue;
                    var texto = GetString(erro.GetObject(), "message");
                    if (string.IsNullOrWhiteSpace(texto)) continue;
                    page.Message = string.IsNullOrWhiteSpace(page.Message) ? texto : page.Message + "; " + texto;
                    break;
                }
            }

            var timeline = AcharGradeDoPerfil(GetObject(raiz, "data") ?? raiz, 0);
            if (timeline == null) return page;

            page.TimelineFound = true;
            foreach (var par in timeline)
            {
                if (string.IsNullOrWhiteSpace(par.Key)) continue;
                if (!page.TimelineKeys.Contains(par.Key)) page.TimelineKeys.Add(par.Key);
            }
            page.MoreAvailable = GetBool(timeline, "more_available");
            page.NextMaxId = GetScalarString(timeline, "next_max_id",
                             GetScalarString(timeline, "profile_grid_items_cursor"));

            // =========================================================
            // Fase 5.98.2 - a lista tem TRES nomes, nao um.
            //
            // O DEX do APK oficial traz `profile_grid_items`,
            // `next_profile_grid_items` e `prev_profile_grid_items` lado a
            // lado. A 5.98 so procurava o primeiro; quando a resposta usava
            // um dos outros, a grade "nao era encontrada", o cliente caia no
            // REST - que nao traz publicacao em colaboracao - e a segunda
            // publicacao sumia sem deixar rastro no log.
            //
            // Os tres sao lidos e somados na ordem em que o Android os
            // apresenta: fixadas/atuais, depois as seguintes, depois as
            // anteriores. A deduplicacao por id cuida de sobreposicao.
            // =========================================================
            var jaVistos = new HashSet<string>();
            foreach (var nomeDaLista in ListasDaGradeDoPerfil)
            {
                if (!timeline.ContainsKey(nomeDaLista)) continue;
                if (timeline[nomeDaLista].ValueType != JsonValueType.Array) continue;

                foreach (var valor in timeline[nomeDaLista].GetArray())
                {
                    page.RawItemCount++;
                    if (valor.ValueType != JsonValueType.Object) continue;
                    var envelope = valor.GetObject();
                    var midia = GetObject(envelope, "media") ?? envelope;
                    var item = ParseMedia(midia);
                    if (item == null) { page.DroppedCount++; continue; }
                    if (!jaVistos.Add(item.Id ?? string.Empty)) continue;
                    page.Items.Add(item);
                }
            }

            // `pinned_profile_grid_items_ids` diz quais ficam no topo. O
            // campo `is_pinned` da propria midia nem sempre vem nesta
            // consulta - a lista de ids e a fonte confiavel aqui.
            if (timeline.ContainsKey("pinned_profile_grid_items_ids") &&
                timeline["pinned_profile_grid_items_ids"].ValueType == JsonValueType.Array)
            {
                var fixados = new HashSet<string>();
                foreach (var valor in timeline["pinned_profile_grid_items_ids"].GetArray())
                {
                    var texto = valor.ValueType == JsonValueType.String ? valor.GetString()
                              : valor.ValueType == JsonValueType.Number ? valor.GetNumber().ToString("F0", CultureInfo.InvariantCulture)
                              : null;
                    if (!string.IsNullOrWhiteSpace(texto)) fixados.Add(texto);
                }
                foreach (var item in page.Items)
                {
                    if (item == null) continue;
                    if (fixados.Contains(item.Pk ?? string.Empty) || fixados.Contains(item.Id ?? string.Empty))
                        item.IsPinnedToProfile = true;
                }
            }

            return page;
        }

        /// <summary>
        /// Os nomes que a consulta usa para a lista de publicacoes, na ordem
        /// em que devem ser lidos.
        /// </summary>
        private static readonly string[] ListasDaGradeDoPerfil =
        {
            "profile_grid_items",
            "next_profile_grid_items",
            "prev_profile_grid_items"
        };

        /// <summary>
        /// Desce na arvore ate achar o objeto que carrega uma das listas de
        /// publicacoes (ver <see cref="ListasDaGradeDoPerfil"/>).
        /// A profundidade e limitada porque uma resposta GraphQL malformada
        /// nao pode virar recursao infinita num telefone de 1 GB.
        /// </summary>
        private static JsonObject AcharGradeDoPerfil(JsonObject no, int profundidade)
        {
            if (no == null || profundidade > 6) return null;
            foreach (var nome in ListasDaGradeDoPerfil)
                if (no.ContainsKey(nome)) return no;
            foreach (var par in no)
            {
                if (par.Value == null || par.Value.ValueType != JsonValueType.Object) continue;
                var achado = AcharGradeDoPerfil(par.Value.GetObject(), profundidade + 1);
                if (achado != null) return achado;
            }
            return null;
        }

        // =====================================================================
        // Fase 5.40 — Reels de UM usuario especifico (a aba "Reels" do perfil).
        //
        // Diferente do `Reels.cs`: aquele busca a aba algoritmica geral
        // (`clips_viewer_clips_tab`), a mesma para qualquer conta. Este busca
        // so o que uma conta especifica publicou como Reel.
        //
        // `clips/user/` e o endpoint documentado por implementacoes de
        // referencia (por exemplo o wrapper HikerAPI, que mapeia
        // `GET /v1/user/clips?user_id=...` para cima dele) para essa consulta
        // — mas eu nao tenho como confirmar o formato exato da resposta sem
        // rodar de verdade, ao contrario da 5.39 (onde o log ja tinha provado
        // a causa antes de eu escrever uma linha).
        //
        // Por isso o parser abaixo grava `RootKeys` incondicionalmente, do
        // mesmo jeito que `ParseUserMedia` e `ParseTimelineResponse` ja fazem.
        // Se a chave da lista nao for `items`, ou se o envelope de cada item
        // nao for `media`, a PRIMEIRA linha de log já mostra exatamente o que
        // veio — corrige em uma iteracao, sem precisar adivinhar de novo.
        // =====================================================================
        public async Task<InstagramUserMediaPage> GetUserReelsAsync(string userId, string maxId = null, int count = 24)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID ausente.", nameof(userId));
            if (count < 1) count = 1;
            if (count > 50) count = 50;

            var data = new Dictionary<string, string>
            {
                ["target_user_id"] = userId,
                ["page_size"] = count.ToString(CultureInfo.InvariantCulture),
                ["include_feed_video"] = "true",
                ["_uuid"] = _identity.DeviceGuid
            };
            if (!string.IsNullOrWhiteSpace(maxId)) data["max_id"] = maxId;

            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/clips/user/"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "ProfileMediaTabFragment:profile:1:button::");
            request.Content = new HttpFormUrlEncodedContent(data);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseUserReels((uint)response.StatusCode, body);
            }
        }

        private InstagramUserMediaPage ParseUserReels(uint statusCode, string body)
        {
            var page = new InstagramUserMediaPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta dos Reels do perfil não é JSON.";
                return page;
            }
            page.Message = GetString(root, "message");
            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.RootKeys.Contains(pair.Key)) page.RootKeys.Add(pair.Key);
            }

            page.TimelineFound = root.ContainsKey("items");
            page.MoreAvailable = GetBool(root, "more_available");
            // Cursor de paginacao: tentamos os dois nomes mais comuns para essa
            // familia de endpoint. Qual dos dois realmente volta, `RootKeys`
            // no log denuncia se nenhum bater.
            page.NextMaxId = GetScalarString(root, "next_max_id", GetScalarString(root, "max_id"));

            if (!page.TimelineFound || root["items"].ValueType != JsonValueType.Array) return page;
            foreach (var value in root["items"].GetArray())
            {
                page.RawItemCount++;
                if (value.ValueType != JsonValueType.Object) continue;
                var wrapper = value.GetObject();
                // Envelope conhecido de outras superficies de clips (ver
                // Reels.cs): cada item costuma vir como {"media": {...}}. Cai
                // para o proprio wrapper se vier direto.
                var media = GetObject(wrapper, "media") ?? wrapper;
                var item = ParseMedia(media);
                if (item != null) page.Items.Add(item);
                else page.DroppedCount++;
            }
            return page;
        }


        // =====================================================================
        // Fase 5.49 — superficies do perfil moderno: seguidores/seguindo,
        // marcacoes e destaques. Todos usam endpoints REST da mesma familia
        // ja usada pelo restante do cliente, evitando GraphQL/doc_id expiravel.
        // =====================================================================
        public Task<InstagramSocialListPage> GetFollowersAsync(string userId, string maxId = null, int count = 24)
        {
            return GetSocialListAsync(userId, "followers", maxId, count);
        }

        public Task<InstagramSocialListPage> GetFollowingAsync(string userId, string maxId = null, int count = 24)
        {
            return GetSocialListAsync(userId, "following", maxId, count);
        }

        private async Task<InstagramSocialListPage> GetSocialListAsync(string userId, string kind, string maxId, int count)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID ausente.", nameof(userId));
            if (count < 1) count = 1;
            if (count > 50) count = 50;
            var path = "api/v1/friendships/" + Uri.EscapeDataString(userId) + "/" + kind +
                       "/?count=" + count.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(maxId)) path += "&max_id=" + Uri.EscapeDataString(maxId);
            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, path));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "FollowListFragment:profile:2:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseSocialList((uint)response.StatusCode, body);
            }
        }

        public async Task<InstagramUserMediaPage> GetUserTaggedAsync(string userId, string maxId = null, int count = 24)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID ausente.", nameof(userId));
            if (count < 1) count = 1;
            if (count > 50) count = 50;
            var path = "api/v1/usertags/" + Uri.EscapeDataString(userId) + "/feed/?count=" +
                       count.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(maxId)) path += "&max_id=" + Uri.EscapeDataString(maxId);
            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, path));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "UserTagFeedFragment:profile:2:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseUserMedia((uint)response.StatusCode, body);
            }
        }

        public async Task<InstagramProfileHighlightsResult> GetProfileHighlightsAsync(string userId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID ausente.", nameof(userId));
            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot,
                "api/v1/highlights/" + Uri.EscapeDataString(userId) + "/highlights_tray/"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "ProfileMediaTabFragment:profile:1:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseProfileHighlights((uint)response.StatusCode, body);
            }
        }

        public async Task<InstagramStoriesPage> GetHighlightMediaAsync(string highlightId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(highlightId)) throw new ArgumentException("Highlight ID ausente.", nameof(highlightId));
            var clean = highlightId.StartsWith("highlight:", StringComparison.OrdinalIgnoreCase)
                ? highlightId.Substring("highlight:".Length) : highlightId;
            var reelId = "highlight:" + clean;
            // O GET continua sendo aceito por esta familia de endpoint e e mais
            // leve no UWP legado. Se o Instagram alterar o transporte, o parser
            // deixa o HTTP e a raiz registrados no log de Stories.
            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot,
                "api/v1/feed/reels_media/?reel_ids=" + Uri.EscapeDataString(reelId)));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "HighlightsViewerFragment:profile:2:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseSingleReel((uint)response.StatusCode, body);
            }
        }

        private InstagramSocialListPage ParseSocialList(uint statusCode, string body)
        {
            var page = new InstagramSocialListPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta da lista social não é JSON.";
                return page;
            }
            page.Message = GetString(root, "message");
            page.NextMaxId = GetScalarString(root, "next_max_id", GetScalarString(root, "max_id"));
            page.MoreAvailable = GetBool(root, "more_available") || !string.IsNullOrWhiteSpace(page.NextMaxId);
            if (!root.ContainsKey("users") || root["users"].ValueType != JsonValueType.Array) return page;
            foreach (var value in root["users"].GetArray())
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var user = ParseUserSummary(value.GetObject());
                if (user != null) page.Users.Add(user);
            }
            return page;
        }

        private InstagramProfileHighlightsResult ParseProfileHighlights(uint statusCode, string body)
        {
            var result = new InstagramProfileHighlightsResult { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                result.Message = "Resposta dos destaques não é JSON.";
                return result;
            }
            result.Message = GetString(root, "message");
            JsonArray tray = null;
            if (root.ContainsKey("tray") && root["tray"].ValueType == JsonValueType.Array) tray = root["tray"].GetArray();
            else if (root.ContainsKey("highlights") && root["highlights"].ValueType == JsonValueType.Array) tray = root["highlights"].GetArray();
            if (tray == null) return result;

            foreach (var value in tray)
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var item = value.GetObject();
                var rawId = GetScalarString(item, "id", GetScalarString(item, "pk"));
                if (string.IsNullOrWhiteSpace(rawId)) continue;
                var cleanId = rawId.StartsWith("highlight:", StringComparison.OrdinalIgnoreCase)
                    ? rawId.Substring("highlight:".Length) : rawId;
                var cover = GetObject(item, "cover_media");
                var cropped = GetObject(item, "cover_media_cropped_thumbnail");
                string coverUrl = cropped == null ? null : GetString(cropped, "url");
                if (string.IsNullOrWhiteSpace(coverUrl) && cover != null)
                {
                    coverUrl = GetString(cover, "thumbnail_src");
                    var crop = GetObject(cover, "cropped_image_version");
                    if (string.IsNullOrWhiteSpace(coverUrl) && crop != null) coverUrl = GetString(crop, "url");
                    var media = GetObject(cover, "media");
                    if (string.IsNullOrWhiteSpace(coverUrl) && media != null) coverUrl = ExtractImageUrl(media);
                }
                result.Items.Add(new InstagramProfileHighlight
                {
                    Id = cleanId,
                    ReelId = "highlight:" + cleanId,
                    Title = GetString(item, "title"),
                    CoverUrl = coverUrl
                });
            }
            return result;
        }

        private InstagramUserSearchResult ParseUserSearch(uint statusCode, string body)
        {
            var result = new InstagramUserSearchResult { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                result.Message = "Resposta da pesquisa não é JSON.";
                return result;
            }
            result.Message = GetString(root, "message");
            if (!root.ContainsKey("users") || root["users"].ValueType != JsonValueType.Array) return result;
            foreach (var value in root["users"].GetArray())
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var user = ParseUserSummary(value.GetObject());
                if (user != null) result.Users.Add(user);
            }
            return result;
        }

        private InstagramUserProfileResult ParseUserProfile(uint statusCode, string body)
        {
            var result = new InstagramUserProfileResult { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                result.Message = "Resposta do perfil não é JSON.";
                return result;
            }
            result.Message = GetString(root, "message");
            var user = GetObject(root, "user");
            if (user == null) return result;
            var summary = ParseUserSummary(user);
            var friendshipBruto = GetObject(user, "friendship_status");
            result.TemRelacionamento = friendshipBruto != null;
            var friendship = friendshipBruto ?? new JsonObject();
            var hdInfo = GetObject(user, "hd_profile_pic_url_info");
            var bestProfilePic = hdInfo == null ? null : GetString(hdInfo, "url");
            if (string.IsNullOrWhiteSpace(bestProfilePic)) bestProfilePic = summary.ProfilePictureUrl;

            // Fase 5.50.1 — perfis comerciais atuais podem trazer varios links
            // em bio_links. O app Android mostra o primeiro seguido de
            // "e outros N"; mantemos ExternalUrl como destino clicavel.
            var externalUrl = GetString(user, "external_url");
            var externalUrlCount = string.IsNullOrWhiteSpace(externalUrl) ? 0 : 1;
            if (user.ContainsKey("bio_links") && user["bio_links"].ValueType == JsonValueType.Array)
            {
                var links = user["bio_links"].GetArray();
                externalUrlCount = 0;
                foreach (var linkValue in links)
                {
                    if (linkValue.ValueType != JsonValueType.Object) continue;
                    var link = linkValue.GetObject();
                    var url = GetString(link, "url");
                    if (string.IsNullOrWhiteSpace(url)) url = GetString(link, "lynx_url");
                    if (string.IsNullOrWhiteSpace(url)) continue;
                    externalUrlCount++;
                    if (string.IsNullOrWhiteSpace(externalUrl)) externalUrl = url;
                }
            }

            result.User = new InstagramUserProfile
            {
                Id = summary.Id,
                Username = summary.Username,
                FullName = summary.FullName,
                ProfilePictureUrl = bestProfilePic,
                IsPrivate = summary.IsPrivate,
                IsVerified = summary.IsVerified,
                IsFollowing = GetBool(friendship, "following") || GetBool(user, "following"),
                IsFollowedBy = GetBool(friendship, "followed_by") || GetBool(user, "followed_by"),
                IsOutgoingRequest = GetBool(friendship, "outgoing_request"),
                Biography = GetString(user, "biography"),
                ExternalUrl = externalUrl,
                ExternalUrlCount = externalUrlCount,
                PublicEmail = GetString(user, "public_email"),
                FacebookPageName = GetString(user, "page_name"),
                Category = GetScalarString(user, "category", GetString(user, "category_name")),
                MediaCount = GetLong(user, "media_count"),
                FollowerCount = GetLong(user, "follower_count"),
                FollowingCount = GetLong(user, "following_count"),
                IsBusiness = GetBool(user, "is_business"),
                HasAnonymousProfilePicture = GetBool(user, "has_anonymous_profile_picture"),
                Pronouns = GetString(user, "pronouns"),
                ThreadsUsername = GetString(user, "threads_profile_glyph_url")
            };
            return result;
        }

        private InstagramUserSummary ParseUserSummary(JsonObject user)
        {
            if (user == null) return null;
            var id = GetScalarString(user, "pk", GetScalarString(user, "id"));
            var username = GetString(user, "username");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(username)) return null;
            var friendship = GetObject(user, "friendship_status") ?? new JsonObject();
            return new InstagramUserSummary
            {
                Id = id,
                Username = username,
                FullName = GetString(user, "full_name"),
                ProfilePictureUrl = GetString(user, "profile_pic_url"),
                IsPrivate = GetBool(user, "is_private"),
                IsVerified = GetBool(user, "is_verified"),
                IsFollowing = GetBool(friendship, "following") || GetBool(user, "following"),
                IsFollowedBy = GetBool(friendship, "followed_by") || GetBool(user, "followed_by"),
                IsOutgoingRequest = GetBool(friendship, "outgoing_request")
            };
        }

        private InstagramUserMediaPage ParseUserMedia(uint statusCode, string body)
        {
            var page = new InstagramUserMediaPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta das mídias do perfil não é JSON.";
                return page;
            }
            page.Message = GetString(root, "message");
            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.RootKeys.Contains(pair.Key)) page.RootKeys.Add(pair.Key);
            }

            // =============================================================
            // Fase 5.39 — leitura direta, no formato REST (`items`,
            // `more_available`, `next_max_id`), o mesmo que Feed.cs e
            // Reels.cs ja leem. Nao precisa mais de busca recursiva: a
            // resposta REST nao vem aninhada como a GraphQL vinha.
            //
            // `TimelineFound`/`TimelineKeys` continuam existindo para nao
            // quebrar o log da Fase 5.2 — aqui "timeline" e a raiz mesmo,
            // ja que nao ha mais uma sub-arvore para achar.
            // =============================================================
            page.TimelineFound = root.ContainsKey("items");
            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.TimelineKeys.Contains(pair.Key)) page.TimelineKeys.Add(pair.Key);
            }
            page.MoreAvailable = GetBool(root, "more_available");
            page.NextMaxId = GetScalarString(root, "next_max_id");
            if (!page.TimelineFound || root["items"].ValueType != JsonValueType.Array) return page;
            foreach (var value in root["items"].GetArray())
            {
                page.RawItemCount++;
                if (value.ValueType != JsonValueType.Object) continue;
                // Fase 5.76 — `feed/saved/` envelopa cada item em `media`;
                // o perfil entrega a midia direto. Aceitamos os dois para que
                // o mesmo parser sirva as duas grades.
                var bruto = value.GetObject();
                var midia = GetObject(bruto, "media") ?? bruto;
                var item = ParseMedia(midia);
                if (item != null) page.Items.Add(item);
                else page.DroppedCount++;
            }
            return page;
        }
    }
}

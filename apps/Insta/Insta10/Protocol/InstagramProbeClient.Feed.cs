using Insta10.ProtocolProbe.Feed;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage.Streams;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    public sealed partial class InstagramProbeClient
    {
        // Fase 5.32 — o `request_id` identifica uma SESSAO DE LEITURA do feed:
        // no aplicativo oficial ele nasce a cada atualizacao (cold start ou
        // pull-to-refresh) e acompanha as paginas daquela leitura. Aqui ele era
        // `readonly`, ou seja, um so para o processo inteiro — o erro oposto ao
        // do Pigeon, e igualmente uma informacao errada saindo do cliente.
        private string _timelineRequestId = Guid.NewGuid().ToString();
        // Fase 5.74 — a superficie declarada pelo servidor na ultima pagina.
        private string _ultimaSuperficieDoFeed;

        // =================================================================
        // Ajuste 5.30.5 — `client_seen_store_media_list`.
        //
        // Ate agora este campo ia SEMPRE vazio. E como o servidor nao sabe o
        // que ja foi mostrado, ele tende a repetir o topo do feed na pagina
        // seguinte — que era metade do problema de "pagina cheia, tudo
        // repetido" visto no log. Sozinho isso nao resolvia nada, porque o
        // corpo inteiro era descartado (ver o comentario grande abaixo); com
        // o corpo agora sendo lido, este campo passa a valer.
        //
        // Guardamos os pk das publicacoes ja entregues NESTA sessao de feed.
        // O teto de 50 existe porque o campo vai na URL-encoded do corpo:
        // uma lista sem limite cresceria a cada pagina ate virar um corpo
        // absurdo numa rede movel de Lumia.
        // =================================================================
        // Fase 5.34 — guardamos o ID COMPLETO (`pk_userid`), nao o `pk`.
        //
        // A 5.30.5 cortava no `_` e mandava so o pk. A documentacao da API e
        // as duas implementacoes de referencia mostram o formato esperado:
        // `123456789_12345,987654321_54321`. Com o pk sozinho o servidor
        // provavelmente descartava a lista inteira — ou seja, o campo estava
        // la sem fazer nada desde que foi criado.
        private readonly List<string> _seenMediaIds = new List<string>();
        private const int MaximoMidiasVistas = 50;

        private string BuildSeenMediaList()
        {
            // Fase 5.36 — se a interface sabe ate onde a pessoa rolou, essa
            // resposta e mais precisa que o acumulo interno e tem prioridade.
            var provider = SeenMediaProvider;
            if (provider != null)
            {
                var vistos = provider();
                if (vistos != null)
                {
                    var lista = vistos.Where(id => !string.IsNullOrWhiteSpace(id))
                                       .Distinct()
                                       .ToList();
                    if (lista.Count > MaximoMidiasVistas)
                        lista = lista.Skip(lista.Count - MaximoMidiasVistas).ToList();
                    if (lista.Count > 0) return string.Join(",", lista);
                    // Provedor plugado mas nada visto ainda (abertura, sem
                    // rolagem): cai para o acumulo interno abaixo, melhor
                    // mandar algo do que nada.
                }
            }

            lock (_seenMediaIds)
            {
                return _seenMediaIds.Count == 0 ? string.Empty : string.Join(",", _seenMediaIds);
            }
        }

        private void NoteSeenMedia(IEnumerable<InstagramFeedItem> items)
        {
            if (items == null) return;
            lock (_seenMediaIds)
            {
                foreach (var item in items)
                {
                    if (item == null) continue;

                    // `Id` ja vem no formato `pk_userid` do ParseMedia. So
                    // caimos no `Pk` puro se o `Id` nao veio — melhor mandar
                    // algo do que nada.
                    var id = string.IsNullOrWhiteSpace(item.Id) ? item.Pk : item.Id;
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    if (_seenMediaIds.Contains(id)) continue;
                    _seenMediaIds.Add(id);
                }
                while (_seenMediaIds.Count > MaximoMidiasVistas) _seenMediaIds.RemoveAt(0);
            }
        }

        private void ResetSeenMedia()
        {
            lock (_seenMediaIds) { _seenMediaIds.Clear(); }
        }

        public InstagramSession ExportSession(string username)
        {
            if (string.IsNullOrWhiteSpace(_authorization) && string.IsNullOrWhiteSpace(GetCookieValue("sessionid")))
                return null;
            return CaptureSession(username, _userId);
        }

        /// <summary>
        /// Fase 5.50 — resolve uma mídia citada por uma notificação para o mesmo
        /// InstagramFeedItem usado pelos visualizadores existentes. Isso permite
        /// tocar em curtida/comentário/menção e abrir a publicação, em vez de
        /// cair sempre no perfil do autor.
        /// </summary>
        public async Task<InstagramFeedItem> GetMediaInfoAsync(string mediaId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(mediaId)) return null;

            var uri = new Uri(ApiRoot, "api/v1/media/" + Uri.EscapeDataString(mediaId) + "/info/");
            var request = CreateRequest(HttpMethod.Get, uri);
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "NewsfeedYouFragment:newsfeed_you:2:button::,MediaViewerFragment:media_viewer:3:button::");

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                if ((uint)response.StatusCode < 200 || (uint)response.StatusCode >= 300) return null;

                JsonObject root;
                if (!JsonObject.TryParse(body ?? string.Empty, out root)) return null;
                if (root.ContainsKey("items") && root["items"].ValueType == JsonValueType.Array)
                {
                    foreach (var value in root["items"].GetArray())
                    {
                        if (value.ValueType != JsonValueType.Object) continue;
                        var parsed = ParseMedia(value.GetObject());
                        if (parsed != null) return parsed;
                    }
                }

                var itemObj = GetObject(root, "item") ?? GetObject(root, "media");
                return itemObj == null ? null : ParseMedia(itemObj);
            }
        }

        public async Task<InstagramFeedPage> GetTimelineFeedAsync(string maxId = null, bool puxouParaAtualizar = false)
        {
            EnsureAuthenticated();

            // Cold start recomeca a leitura do feed: o que foi visto na
            // sessao anterior nao vale mais como "ja mostrado", e esta e uma
            // sessao de leitura nova (ver nota sobre `_timelineRequestId`).
            if (string.IsNullOrWhiteSpace(maxId))
            {
                ResetSeenMedia();
                _timelineRequestId = Guid.NewGuid().ToString();
            }

            var requestTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

            // =============================================================
            // Ajuste 5.30.5 — o corpo desta requisicao estava mal formado, e
            // era ESTA a causa raiz do "carrega 4 publicacoes e para".
            //
            // Ate a 5.30.4 o corpo era montado com BuildJson(...).Stringify()
            // e enviado com Content-Type "application/x-www-form-urlencoded".
            // Um documento JSON rotulado como formulario: o parser do
            // servidor quebra o corpo em `&` e `=`, e JSON usa `:` — entao
            // NENHUM par chave/valor era reconhecido. Todo o corpo virava uma
            // chave gigante sem valor e era descartado, `max_id` inclusive.
            //
            // Consequencia: TODA requisicao era um cold start. O Instagram
            // devolvia a primeira pagina de novo, com um `next_max_id` novo
            // (por isso a protecao contra max_id repetido da 5.30.2 nunca
            // pegava), e a deduplicacao do MainPage jogava tudo fora. O log
            // com 30 paginas de `itens: 4` e `novos: 1` esporadico era o
            // embaralhamento do topo entre requisicoes — nao paginacao.
            //
            // Este era o unico endpoint do projeto que montava o corpo assim.
            // Reels, Explorar, Stories, Discovery, Direct e ate o
            // SendSignedActionAsync deste mesmo arquivo sempre usaram
            // HttpFormUrlEncodedContent — e todos paginam corretamente.
            //
            // HttpFormUrlEncodedContent so aceita string, entao os campos
            // numericos viram texto. `session_level_signals` continua sendo
            // um JSON, mas agora como VALOR de um campo, que e o certo.
            // =============================================================
            var data = new Dictionary<string, string>
            {
                ["app_start_time"] = requestTimeMs,
                ["has_camera_permission"] = "1",
                ["feed_view_info"] = "[]",
                ["client_recorded_request_time_ms"] = requestTimeMs,
                ["client_seen_store_media_list"] = BuildSeenMediaList(),
                ["client_view_state_media_list"] = "[]",
                ["device_timezone_name"] = NomeDoFusoHorario(),
                ["feed_reshare_info"] = "",
                ["phone_id"] = _identity.PhoneId,
                // Fase 5.74 — o motivo agora diz a verdade.
                //
                // `reason` ia sempre "cold_start_fetch" numa carga inicial, e
                // `is_pull_to_refresh` ia fixo em "0" — inclusive quando a
                // pessoa acabara de puxar a tela para atualizar. Para o
                // servidor isso e sempre a MESMA requisicao, e ele responde com
                // o feed que ja tinha montado.
                //
                // E o que explicava "segui alguem novo e continuo vendo
                // sugestao": o Instagram nunca era avisado de que devia
                // remontar o feed, entao devolvia a versao anterior, montada
                // quando a conta ainda nao seguia ninguem.
                ["reason"] = string.IsNullOrWhiteSpace(maxId)
                    ? (puxouParaAtualizar ? "pull_to_refresh" : "cold_start_fetch")
                    : "pagination",
                ["battery_level"] = GetBatteryLevel(),
                ["timezone_offset"] = GetTimezoneOffsetSeconds(),
                ["device_id"] = _identity.DeviceGuid,
                ["include_attribution_ui_data"] = "true",
                ["push_disabled"] = "true",
                ["request_id"] = _timelineRequestId,
                ["request_build_time"] = requestTimeMs,
                ["_uuid"] = _identity.DeviceGuid,
                ["is_charging"] = GetIsCharging(),
                ["is_dark_mode"] = "1",
                ["will_sound_on"] = "1",
                ["session_id"] = _sessionId,
                ["session_level_signals"] = BuildTimelineSignals(),
                ["bloks_versioning_id"] = _profile.BloksVersioningId,
                ["is_pull_to_refresh"] = puxouParaAtualizar ? "1" : "0",

                // =========================================================
                // Fase 5.34 — controles de ENTREGA DE ANUNCIO.
                //
                // Estes cinco campos faltavam por completo. As duas
                // implementacoes de referencia mandam todos em zero:
                // InstagramApiSharp (C#/UWP, e o que rodava por tras do
                // Winsta11) manda rti_delivery_backend,
                // is_async_ads_double_request e is_async_ads_rti;
                // dilame/instagram-private-api (NodeJS) manda esses tres
                // mais is_async_ads_in_headload_enabled.
                //
                // Nao sao decoracao: e o cliente dizendo COMO quer receber
                // anuncio. Omitir todos deixava o servidor escolher o
                // padrao dele — e o padrao dele nao e conservador.
                // =========================================================
                ["is_prefetch"] = "0",
                ["rti_delivery_backend"] = "0",
                ["is_async_ads_in_headload_enabled"] = "0",
                ["is_async_ads_double_request"] = "0",
                ["is_async_ads_rti"] = "0",

                // Fase 5.34 — as duas referencias usam `seen_posts` para a
                // lista de midia ja vista, e a documentacao da API mostra o
                // formato: IDs COMPLETOS separados por virgula
                // (`123456789_12345`), nao o `pk` sozinho. A 5.30.5 mandava
                // so o pk em `client_seen_store_media_list` — provavelmente
                // descartado pelo servidor. Mandamos os dois nomes, com o
                // formato certo: `client_seen_store_media_list` para versoes
                // novas do aplicativo, `seen_posts` para o que as
                // referencias comprovadamente usavam.
                ["seen_posts"] = BuildSeenMediaList()
            };
            if (!string.IsNullOrWhiteSpace(maxId))
            {
                // =========================================================
                // Fase 5.34 — AQUI estava a causa de "so anuncio da segunda
                // pagina em diante".
                //
                // Ate agora este bloco mandava:
                //
                //     data["pagination_source"] = "feed_recs";
                //     data["organic_realtime_information"] = "[]";
                //     data["triggered_by_visible_spinner"] = "false";
                //
                // `feed_recs` e feed RECOMMENDATIONS — a superficie de
                // recomendacoes, aquilo que o aplicativo oficial mostra
                // DEPOIS do "Voce esta em dia", quando o feed organico ja
                // acabou. O cliente pedia essa superficie em toda pagina a
                // partir da segunda, e o Instagram obedecia.
                //
                // O log de @maycon68295 mostra o encaixe exato:
                //
                //   cold start (sem o campo)  -> org: 5 sug: 0 ads: 2
                //   pagina 2+ (com o campo)   -> org: 0, sempre
                //
                // A unica pagina com conteudo organico foi a unica que nao
                // pediu recomendacoes. E explica por que o
                // `end_of_feed_demarcator` da 5.31 nunca chegou: ele mora na
                // FRONTEIRA da paginacao organica, e nos pulavamos direto
                // para depois dela.
                //
                // As duas referencias mandam, na paginacao, apenas `reason`
                // e `max_id`. E o que fazemos agora.
                data["max_id"] = maxId;

                // =========================================================
                // Fase 5.74 — a superficie volta, mas so quando o SERVIDOR
                // pediu.
                //
                // A 5.34 removeu `pagination_source` porque manda-lo sempre
                // fazia a pagina 2 pular o feed organico e cair direto nas
                // recomendacoes. Aquele diagnostico estava certo — para uma
                // conta COM feed.
                //
                // Para uma conta sem seguidores o feed inteiro JA E
                // recomendacao: a captura mostra o proprio servidor
                // respondendo `pagination_source: "feed_recs"`. Ali, omitir o
                // campo na pagina 2 e trocar de superficie no meio da
                // paginacao, e a resposta vem vazia — que era exatamente o
                // "rolo ate o fim e nao carrega mais".
                //
                // Entao nao decidimos a superficie: espelhamos a que o
                // servidor declarou na pagina anterior. Feed organico nao
                // declara nada, nada e enviado, e o comportamento da 5.34
                // fica intacto.
                // =========================================================
                if (!string.IsNullOrWhiteSpace(_ultimaSuperficieDoFeed))
                {
                    data["pagination_source"] = _ultimaSuperficieDoFeed;
                    data["organic_realtime_information"] = "[]";
                    data["triggered_by_visible_spinner"] = "true";
                }
            }

            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/feed/timeline/"));
            request.Headers.TryAppendWithoutValidation("X-Ads-Opt-Out", "0");
            // Fase 5.34 — as duas referencias mandam este par junto com o
            // X-Ads-Opt-Out. O `AdvertisingId` ja existia na identidade
            // persistida do aparelho (usado no campo `adid`), so nunca tinha
            // ido no cabecalho.
            request.Headers.TryAppendWithoutValidation("X-Google-AD-ID", _identity.AdvertisingId);
            request.Headers.TryAppendWithoutValidation("X-DEVICE-ID", _identity.DeviceGuid);
            request.Headers.TryAppendWithoutValidation("X-CM-Bandwidth-KBPS", "-1.000");
            request.Headers.TryAppendWithoutValidation("X-CM-Latency", "2");
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "MainFeedFragment:feed_timeline:1:main_home::");
            request.Content = new HttpFormUrlEncodedContent(data);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                NotarPossivelRestricao((uint)response.StatusCode, body);
                var page = ParseTimelineResponse((uint)response.StatusCode, body);
                page.RequestedMaxId = maxId;
                // Guarda a superficie declarada, para a proxima pagina. Uma
                // pagina que nao declara nada limpa o campo, para nao arrastar
                // `feed_recs` para um feed que voltou a ser organico.
                _ultimaSuperficieDoFeed = page.PaginationSource;
                NoteSeenMedia(page.Items);
                return page;
            }
        }

        public Task<InstagramActionResult> SetMediaLikeAsync(InstagramFeedItem media, bool like)
        {
            if (media == null) throw new ArgumentNullException(nameof(media));
            var data = ActionData(new Dictionary<string, object>
            {
                ["inventory_source"] = "media_or_ad",
                ["media_id"] = media.Id,
                ["radio_type"] = "wifi-none",
                ["delivery_class"] = "organic",
                ["tap_source"] = "button",
                ["is_2m_enabled"] = "false",
                ["is_from_swipe"] = "false",
                ["is_carousel_bumped_post"] = "false",
                ["floating_context_items"] = "[]",
                ["media_pct_watched"] = "0",
                ["container_module"] = "feed_timeline",
                ["feed_position"] = "0"
            });
            return SendSignedActionAsync("media/" + media.Id + "/" + (like ? "like" : "unlike") + "/", data);
        }

        public Task<InstagramActionResult> SetMediaSavedAsync(InstagramFeedItem media, bool save)
        {
            if (media == null) throw new ArgumentNullException(nameof(media));
            var mediaPk = string.IsNullOrWhiteSpace(media.Pk) ? (media.Id ?? string.Empty).Split('_')[0] : media.Pk;
            var data = ActionData(new Dictionary<string, object>
            {
                ["module_name"] = "feed_timeline",
                ["radio_type"] = "wifi-none"
            });
            return SendSignedActionAsync("media/" + mediaPk + "/" + (save ? "save" : "unsave") + "/", data);
        }

        public async Task<InstagramCommentsPage> GetMediaCommentsAsync(string mediaId, string maxId = null, string minId = null)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(mediaId)) throw new ArgumentException("Media ID ausente.", nameof(mediaId));
            var uriText = "https://i.instagram.com/api/v1/media/" + Uri.EscapeDataString(mediaId) +
                          "/comments/?can_support_threading=true&permalink_enabled=false";
            if (!string.IsNullOrWhiteSpace(maxId)) uriText += "&max_id=" + Uri.EscapeDataString(maxId);
            else if (!string.IsNullOrWhiteSpace(minId)) uriText += "&min_id=" + Uri.EscapeDataString(minId);
            var request = CreateRequest(HttpMethod.Get, new Uri(uriText));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "MainFeedFragment:feed_timeline:1:main_home::,CommentThreadFragment:comments_v2_feed_timeline:2:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseCommentsResponse((uint)response.StatusCode, body);
            }
        }

        public async Task<InstagramCommentsPage> GetChildCommentsAsync(string mediaId, string commentId, string maxId = null, string minId = null)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(mediaId)) throw new ArgumentException("Media ID ausente.", nameof(mediaId));
            if (string.IsNullOrWhiteSpace(commentId)) throw new ArgumentException("Comment ID ausente.", nameof(commentId));

            // O endpoint e o mesmo usado pelo app iPhone/Android ha varias
            // geracoes da API privada. Ele devolve `child_comments` e pode
            // paginar com cursores diferentes conforme a versao do servidor.
            var uriText = "https://i.instagram.com/api/v1/media/" + Uri.EscapeDataString(mediaId) +
                          "/comments/" + Uri.EscapeDataString(commentId) + "/child_comments/";
            if (!string.IsNullOrWhiteSpace(maxId))
                uriText += "?max_id=" + Uri.EscapeDataString(maxId);
            else if (!string.IsNullOrWhiteSpace(minId))
                uriText += "?min_id=" + Uri.EscapeDataString(minId);

            var request = CreateRequest(HttpMethod.Get, new Uri(uriText));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "CommentThreadFragment:comments_v2_feed_timeline:1:button::,CommentRepliesFragment:comment_replies:2:button::");
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseChildCommentsResponse((uint)response.StatusCode, body);
            }
        }

        public Task<InstagramActionResult> SetCommentLikedAsync(string commentId, bool like)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(commentId)) throw new ArgumentException("Comment ID ausente.", nameof(commentId));
            var data = ActionData(new Dictionary<string, object>
            {
                ["radio_type"] = "wifi-none"
            });
            return SendSignedActionAsync("media/" + commentId + "/comment_" + (like ? "like" : "unlike") + "/", data);
        }

        public async Task<InstagramActionResult> PostMediaCommentAsync(string mediaId, string text, string repliedToCommentId = null)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(mediaId)) throw new ArgumentException("Media ID ausente.", nameof(mediaId));
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Comentário vazio.", nameof(text));
            var token = Guid.NewGuid().ToString();
            var values = new Dictionary<string, object>
            {
                ["delivery_class"] = "organic",
                ["feed_position"] = "0",
                ["container_module"] = "feed_timeline",
                ["media_id"] = mediaId,
                ["tap_source"] = "button",
                ["is_2m_enabled"] = "false",
                ["is_carousel_bumped_post"] = "false",
                ["is_from_swipe"] = "false",
                ["floating_context_items"] = "[]",
                ["media_pct_watched"] = "0",
                ["idempotence_token"] = token,
                ["comment_creation_key"] = token,
                ["include_e2ee_mentioned_user_list"] = "true",
                ["include_media_code"] = "true",
                ["comment_text"] = text.Trim()
            };

            // Respostas continuam sendo POST no endpoint de comentario da
            // midia; o vinculo da thread viaja no corpo. O campo e omitido em
            // comentarios de topo para nao mudar o fingerprint da requisicao.
            if (!string.IsNullOrWhiteSpace(repliedToCommentId))
                values["replied_to_comment_id"] = repliedToCommentId;

            var data = ActionData(values);
            var result = await SendSignedActionAsync("media/" + mediaId + "/comment/", data);
            return result;
        }

        private async Task<InstagramActionResult> SendSignedActionAsync(string endpoint, IDictionary<string, object> data)
        {
            EnsureAuthenticated();
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/" + endpoint));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "MainFeedFragment:feed_timeline:1:main_home::");
            request.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
            {
                ["signed_body"] = "SIGNATURE." + BuildJson(data).Stringify()
            });
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                NotarPossivelRestricao((uint)response.StatusCode, body);
                return ParseActionResponse((uint)response.StatusCode, body);
            }
        }

        private Dictionary<string, object> ActionData(Dictionary<string, object> data)
        {
            data["_uid"] = _userId ?? string.Empty;
            data["_uuid"] = _identity.DeviceGuid;
            data["_csrftoken"] = GetCookieValue("csrftoken");
            return data;
        }

        private void EnsureAuthenticated()
        {
            if (string.IsNullOrWhiteSpace(_authorization) && string.IsNullOrWhiteSpace(GetCookieValue("sessionid")))
                throw new InvalidOperationException("Nenhuma sessão autenticada foi carregada.");
        }

        private InstagramFeedPage ParseTimelineResponse(uint statusCode, string body)
        {
            var page = new InstagramFeedPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta do Feed não é JSON.";
                return page;
            }
            page.Message = GetString(root, "message");
            page.ErrorType = GetString(root, "error_type");
            page.NextMaxId = GetScalarString(root, "next_max_id", GetScalarString(root, "max_id"));
            page.PaginationSource = GetString(root, "pagination_source");
            page.MoreAvailable = GetBool(root, "more_available") || !string.IsNullOrWhiteSpace(page.NextMaxId);

            if (!root.ContainsKey("feed_items") || root["feed_items"].ValueType != JsonValueType.Array) return page;
            // Fase 5.71 — ids ja aproveitados nesta pagina. A colheita de
            // sugestoes varre estruturas aninhadas e a mesma midia pode
            // aparecer em mais de um bloco.
            var idsVistos = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in root["feed_items"].GetArray())
            {
                page.RawFeedItemCount++;
                if (value.ValueType != JsonValueType.Object) continue;
                var wrapper = value.GetObject();

                // =====================================================
                // Fase 5.31 — `end_of_feed_demarcator`.
                //
                // Este bloco e o Instagram dizendo onde o feed ORGANICO
                // termina. Tudo depois dele e preenchimento: sugestao do
                // Explorar, anuncio, perfil recomendado. E dele que sai o
                // "Voce esta em dia" do aplicativo oficial.
                //
                // Ate agora ele caia no UnitKinds junto com os outros
                // blocos e era ignorado. Era por isso que o aplicativo
                // seguia paginando dezenas de vezes atras de conteudo que
                // o servidor ja tinha avisado nao existir mais.
                // =====================================================
                if (wrapper.ContainsKey("end_of_feed_demarcator"))
                {
                    page.EndOfFeedReached = true;
                    if (!page.UnitKinds.Contains("end_of_feed_demarcator"))
                        page.UnitKinds.Add("end_of_feed_demarcator");
                    continue;
                }

                var envelope = wrapper.ContainsKey("media_or_ad") ? "media_or_ad"
                             : wrapper.ContainsKey("media") ? "media"
                             : null;
                var media = GetObject(wrapper, "media_or_ad") ?? GetObject(wrapper, "media");
                if (media == null)
                {
                    // registra QUE tipo de bloco veio no lugar da midia
                    foreach (var pair in wrapper)
                    {
                        if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                        if (!page.UnitKinds.Contains(pair.Key)) page.UnitKinds.Add(pair.Key);
                    }

                    // =================================================
                    // Fase 5.71 — as sugestoes do Explorar entram no feed.
                    //
                    // Ate aqui um bloco sem `media_or_ad`/`media` era
                    // descartado inteiro. Numa conta cujo feed organico esta
                    // vazio, TODOS os blocos sao assim (`explore_story`) — e o
                    // resultado era a tela "Nenhuma publicacao carregada" com o
                    // servidor tendo mandado conteudo.
                    //
                    // O Instagram oficial mostra essas sugestoes. Agora nos
                    // tambem: a varredura desce no bloco e aproveita cada midia
                    // que encontrar, marcada como `Sugerido` — a mesma
                    // classificacao que ja existia para sugestao vinda por
                    // `media_or_ad`. O feed organico continua vindo primeiro;
                    // isto so preenche o que sobraria vazio.
                    //
                    // A varredura e recursiva de proposito: o formato interno
                    // desses blocos muda com frequencia, e amarrar o parser a
                    // um caminho fixo (`explore_story.items[].media`) quebraria
                    // na proxima mudanca. Mesmo principio do `HarvestVideoMedia`
                    // do Reels.
                    // =================================================
                    // Fase 5.72 — o caminho EXATO, confirmado por captura real.
                    //
                    // Uma captura do feed de uma conta sem seguidores (HAR do
                    // cliente web, `xdt_api__v1__feed__timeline__connection`)
                    // mostrou a forma do bloco sem ambiguidade:
                    //
                    //   explore_story = {
                    //       media: { ...86 campos, midia completa... },
                    //       id, inventory_source: "explore_story", ad
                    //   }
                    //
                    // `media` no singular, objeto de midia COMPLETO — com
                    // `media_type`, `image_versions2`, `video_versions`,
                    // `carousel_media`, `user`. Nada de lista `medias`, que era
                    // o que o nome de campo achado no APK sugeria.
                    //
                    // Naquela captura 100% dos nos eram `explore_story` e o
                    // `pagination_source` vinha `feed_recs`: para conta sem
                    // seguidores o Instagram nao manda feed organico nenhum, so
                    // recomendacao. E o que a conta de teste recebe.
                    var blocoSugerido = GetObject(wrapper, "explore_story");
                    var midiaSugerida = blocoSugerido == null
                        ? null
                        : (GetObject(blocoSugerido, "media") ?? GetObject(blocoSugerido, "media_or_ad"));
                    if (midiaSugerida != null)
                    {
                        AdicionarSugestao(midiaSugerida, page, idsVistos);
                        continue;
                    }

                    // Rede de seguranca: bloco de outro tipo, ou `explore_story`
                    // com a midia em outro lugar depois de alguma mudanca. A
                    // varredura acha a midia sem depender do caminho.
                    ColherMidiasSugeridas(value, page, idsVistos, 0);
                    continue;
                }
                page.MediaObjectCount++;
                var item = ParseMedia(media);
                if (item != null)
                {
                    item.OrigemEnvelope = envelope;
                    ClassificarOrigem(item, media, page.EndOfFeedReached);
                    if (item.Origem == OrigemDoItem.Anuncio) page.AdCount++;
                    else if (item.Origem == OrigemDoItem.Sugerido) page.SuggestedCount++;
                    else page.OrganicCount++;
                    if (!string.IsNullOrWhiteSpace(item.Id)) idsVistos.Add(item.Id);
                    page.Items.Add(item);
                }
                else page.DroppedCount++;
            }
            return page;
        }

        // =================================================================
        // Fase 5.71 — a colheita das sugestoes.
        //
        // Desce recursivamente num bloco de feed que nao tem midia no lugar de
        // sempre e aproveita todo objeto que PARECA midia. Nao conhece o
        // formato do bloco de proposito: o `explore_story` de hoje aninha as
        // midias de um jeito, e ja mudou antes.
        //
        // Limites existem para que a varredura nunca vire um problema: um teto
        // de profundidade (resposta malformada nao vira recursao infinita) e um
        // teto de sugestoes por pagina (o feed nao vira um mural infinito de
        // conteudo que a pessoa nao segue).
        // =================================================================
        private const int MaxSugestoesPorPagina = 30;
        private const int ProfundidadeMaximaDaVarredura = 8;

        private void ColherMidiasSugeridas(
            IJsonValue node, InstagramFeedPage page, HashSet<string> vistos, int profundidade)
        {
            if (node == null || profundidade > ProfundidadeMaximaDaVarredura) return;
            if (page.SuggestedCount >= MaxSugestoesPorPagina) return;

            if (node.ValueType == JsonValueType.Array)
            {
                foreach (var filho in node.GetArray())
                    ColherMidiasSugeridas(filho, page, vistos, profundidade + 1);
                return;
            }
            if (node.ValueType != JsonValueType.Object) return;

            var obj = node.GetObject();
            if (PareceMidia(obj))
            {
                AdicionarSugestao(obj, page, vistos);
                // Nao descemos dentro de uma midia ja aproveitada: `carousel_media`
                // traria os filhos dela como se fossem publicacoes separadas.
                return;
            }

            foreach (var par in obj)
                ColherMidiasSugeridas(par.Value, page, vistos, profundidade + 1);
        }

        /// <summary>Aproveita uma midia de bloco de sugestao, sem duplicar.</summary>
        private void AdicionarSugestao(JsonObject media, InstagramFeedPage page, HashSet<string> vistos)
        {
            if (media == null || page.SuggestedCount >= MaxSugestoesPorPagina) return;
            var item = ParseMedia(media);
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || !vistos.Add(item.Id)) return;
            item.Origem = OrigemDoItem.Sugerido;
            item.OrigemEnvelope = "explore_story";
            page.MediaObjectCount++;
            page.SuggestedCount++;
            page.Items.Add(item);
        }

        /// <summary>Um objeto JSON com cara de midia publicavel.</summary>
        private static bool PareceMidia(JsonObject obj)
        {
            if (obj == null || !obj.ContainsKey("media_type")) return false;
            return obj.ContainsKey("image_versions2")
                || obj.ContainsKey("video_versions")
                || obj.ContainsKey("carousel_media");
        }

        // =================================================================
        // Fase 5.31 — classificacao da origem.
        //
        // `media_or_ad` e o envelope que o Instagram usa TANTO para post
        // organico QUANTO para anuncio, entao a chave sozinha nao decide
        // nada. Quem decide sao os marcadores dentro do objeto de midia.
        //
        // Ordem importa: anuncio ganha de sugerido, porque um anuncio pode
        // trazer os dois conjuntos de campos.
        //
        // Nada aqui e obrigatorio. Se o Instagram mudar os nomes — e ja
        // mudou cinco envelopes sem aviso, conforme a nota do Explorar —, o
        // item cai em Organico e o aplicativo se comporta como se comportava
        // antes desta fase. Nao ha caminho em que isto quebre o feed.
        //
        // `OrigemMarcadores` guarda o que foi de fato encontrado: e o campo
        // que permite calibrar isto contra a resposta real do aparelho, em
        // vez de confiar no esquema de memoria.
        // =================================================================
        private static void ClassificarOrigem(InstagramFeedItem item, JsonObject media, bool depoisDoDemarcador)
        {
            if (item == null || media == null) return;

            var marcadores = new List<string>();

            var injected = GetObject(media, "injected");
            if (injected != null) marcadores.Add("injected");

            var temAdId = !string.IsNullOrWhiteSpace(GetScalarString(media, "ad_id")) ||
                          (injected != null && !string.IsNullOrWhiteSpace(GetScalarString(injected, "ad_id")));
            if (temAdId) marcadores.Add("ad_id");

            if (GetBool(media, "is_paid_partnership")) marcadores.Add("paid_partnership");
            if (GetObject(media, "explore") != null) marcadores.Add("explore");
            if (!string.IsNullOrWhiteSpace(GetString(media, "algorithm"))) marcadores.Add("algorithm");
            if (!string.IsNullOrWhiteSpace(GetString(media, "boosted_status"))) marcadores.Add("boosted_status");

            // O rotulo que o proprio Instagram manda ("Patrocinado",
            // "Sugerido para voce"). Quando existe, e a fonte mais confiavel
            // que existe — e a mesma string que o app oficial mostra.
            var rotulo = injected == null ? null : GetString(injected, "label");
            if (!string.IsNullOrWhiteSpace(rotulo)) marcadores.Add("label=" + rotulo);

            if (depoisDoDemarcador) marcadores.Add("pos_demarcador");

            item.OrigemMarcadores = marcadores.Count == 0 ? string.Empty : string.Join("+", marcadores);

            if (temAdId ||
                (!string.IsNullOrWhiteSpace(rotulo) &&
                 rotulo.IndexOf("patrocinad", StringComparison.OrdinalIgnoreCase) >= 0) ||
                (!string.IsNullOrWhiteSpace(rotulo) &&
                 rotulo.IndexOf("sponsor", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                item.Origem = OrigemDoItem.Anuncio;
                return;
            }

            if (injected != null || marcadores.Contains("explore") ||
                marcadores.Contains("algorithm") || depoisDoDemarcador)
            {
                item.Origem = OrigemDoItem.Sugerido;
                return;
            }

            item.Origem = OrigemDoItem.Organico;
        }

        private InstagramFeedItem ParseMedia(JsonObject media)
        {
            if (media == null) return null;
            var user = GetObject(media, "user") ?? new JsonObject();
            var pk = GetScalarString(media, "pk");
            var userId = GetScalarString(user, "pk", GetScalarString(user, "id"));
            var id = GetScalarString(media, "id");
            if (string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(pk))
                id = string.IsNullOrWhiteSpace(userId) ? pk : pk + "_" + userId;

            // =========================================================
            // Fase 5.98 - normalizacao do formato "xdt" do GraphQL.
            //
            // A grade do perfil (IGProfileTimelineQuery) devolve a midia
            // com os mesmos nomes de campo do REST, com duas excecoes:
            // `pk` as vezes nao vem (so `id`), e o `id` as vezes vem sem
            // o sufixo `_{userId}` que as acoes de curtir/salvar esperam.
            //
            // Sem isto, uma publicacao vinda do GraphQL apareceria na
            // grade mas nao aceitaria curtida: o `pk` estaria vazio e a
            // requisicao de acao iria para um caminho invalido.
            // =========================================================
            if (string.IsNullOrWhiteSpace(pk) && !string.IsNullOrWhiteSpace(id))
            {
                var corte = id.IndexOf('_');
                pk = corte > 0 ? id.Substring(0, corte) : id;
            }
            if (!string.IsNullOrWhiteSpace(id) && id.IndexOf('_') < 0 && !string.IsNullOrWhiteSpace(userId))
                id = id + "_" + userId;

            var item = new InstagramFeedItem
            {
                Id = id,
                Pk = pk,
                Code = GetString(media, "code"),
                UserId = userId,
                Username = GetString(user, "username"),
                FullName = GetString(user, "full_name"),
                ProfilePictureUrl = GetString(user, "profile_pic_url"),
                IsVerified = GetBool(user, "is_verified"),
                MediaType = GetInt(media, "media_type"),
                ProductType = GetString(media, "product_type"),
                HasLiked = GetBool(media, "has_liked"),
                HasViewerSaved = GetBool(media, "has_viewer_saved"),
                LikeCount = GetLong(media, "like_count"),
                CommentCount = GetLong(media, "comment_count"),
                // play_count é o campo dos Reels; view_count vem em vídeo antigo.
                ViewCount = GetLong(media, "play_count") > 0
                    ? GetLong(media, "play_count")
                    : GetLong(media, "view_count"),
                ShareCount = GetLong(media, "share_count"),
                RepostCount = GetLong(media, "repost_count") > 0
                    ? GetLong(media, "repost_count")
                    : GetLong(media, "reshare_count"),
                SaveCount = GetLong(media, "save_count"),
                CommentsDisabled = GetBool(media, "comments_disabled"),
                IsPinnedToProfile = GetBool(media, "is_pinned") || GetBool(media, "is_pinned_to_profile"),
                VideoDuration = GetDouble(media, "video_duration"),
                Caption = GetString(GetObject(media, "caption"), "text"),
                CaptionIsEdited = GetBool(media, "caption_is_edited"),
                IsRepostedByViewer = GetBool(media, "is_reposted_by_viewer") || GetBool(media, "local_is_reposted"),
                RepostId = GetScalarString(media, "repost_id"),
                LocationName = GetString(GetObject(media, "location"), "name"),
                // `1ltaken_at` e o nome que o xdt as vezes usa; sem ele a
                // data sai como "01/01/1970" nas publicacoes do GraphQL.
                TakenAt = UnixToDate(GetLong(media, "taken_at") > 0
                    ? GetLong(media, "taken_at")
                    : GetLong(media, "1ltaken_at")),
                ImageUrl = ExtractImageUrl(media),
                VideoUrl = ExtractVideoUrl(media),
                Ratio = ExtractRatio(media)
            };

            // Nome da faixa/original sound usado no rodapé do visualizador do
            // Explorar. O envelope varia entre músicas licenciadas e áudio
            // original; lemos ambos sem tornar nenhum deles obrigatório.
            var clipsMetadata = GetObject(media, "clips_metadata");
            if (clipsMetadata != null)
            {
                var musicInfo = GetObject(clipsMetadata, "music_info");
                var musicAsset = musicInfo == null ? null : GetObject(musicInfo, "music_asset_info");
                item.AudioTitle = GetString(musicAsset, "title");
                if (string.IsNullOrWhiteSpace(item.AudioTitle))
                {
                    var original = GetObject(clipsMetadata, "original_sound_info");
                    item.AudioTitle = GetString(original, "original_audio_title");
                    if (string.IsNullOrWhiteSpace(item.AudioTitle))
                        item.AudioTitle = GetString(original, "audio_asset_id");
                }
            }

            // CTA de conteúdo patrocinado. O envelope varia entre builds;
            // tentamos os formatos conhecidos sem tornar nenhum obrigatório.
            var storyCta = GetObject(media, "story_cta");
            if (storyCta != null && storyCta.ContainsKey("links") &&
                storyCta["links"].ValueType == JsonValueType.Array)
            {
                foreach (var linkValue in storyCta["links"].GetArray())
                {
                    if (linkValue.ValueType != JsonValueType.Object) continue;
                    var link = linkValue.GetObject();
                    item.CtaText = GetString(link, "link_title");
                    if (string.IsNullOrWhiteSpace(item.CtaText))
                        item.CtaText = GetString(link, "title");
                    item.CtaUrl = GetString(link, "web_uri");
                    if (string.IsNullOrWhiteSpace(item.CtaUrl))
                        item.CtaUrl = GetString(link, "url");
                    if (!string.IsNullOrWhiteSpace(item.CtaText) || !string.IsNullOrWhiteSpace(item.CtaUrl)) break;
                }
            }
            var ctaObject = GetObject(media, "cta") ?? GetObject(media, "ad_action");
            if (ctaObject != null)
            {
                if (string.IsNullOrWhiteSpace(item.CtaText))
                    item.CtaText = GetString(ctaObject, "text");
                if (string.IsNullOrWhiteSpace(item.CtaText))
                    item.CtaText = GetString(ctaObject, "title");
                if (string.IsNullOrWhiteSpace(item.CtaText))
                    item.CtaText = GetString(ctaObject, "button_text");
                if (string.IsNullOrWhiteSpace(item.CtaUrl))
                    item.CtaUrl = GetString(ctaObject, "url");
                if (string.IsNullOrWhiteSpace(item.CtaUrl))
                    item.CtaUrl = GetString(ctaObject, "web_uri");
                if (string.IsNullOrWhiteSpace(item.CtaUrl))
                    item.CtaUrl = GetString(ctaObject, "link");
            }

            // =========================================================
            // Fase 5.98 - colaboracao, rostinhos de curtida e previa de
            // comentarios. Tudo isto ja vinha na mesma resposta e era
            // jogado fora.
            //
            // `coauthor_producers` e o que faz uma publicacao aparecer em
            // DOIS perfis. Sem ler este campo, uma foto publicada em
            // parceria mostrava so o dono - e no perfil do coautor ela
            // parecia de outra pessoa, sem explicacao nenhuma.
            //
            // `invited_coauthor_producers` NAO entra: sao convites ainda
            // nao aceitos, e o aplicativo oficial tambem nao os exibe no
            // cabecalho.
            // =========================================================
            LerCoautores(media, item);
            LerCurtidoresDeDestaque(media, item);
            LerComentariosDePrevia(media, item);

            if (media.ContainsKey("carousel_media") && media["carousel_media"].ValueType == JsonValueType.Array)
            {
                foreach (var childValue in media["carousel_media"].GetArray())
                {
                    if (childValue.ValueType != JsonValueType.Object) continue;
                    var child = childValue.GetObject();
                    item.CarouselItems.Add(new InstagramCarouselItem
                    {
                        MediaType = GetInt(child, "media_type"),
                        ImageUrl = ExtractImageUrl(child),
                        VideoUrl = ExtractVideoUrl(child),
                        Ratio = ExtractRatio(child)
                    });
                }
                item.CarouselCount = item.CarouselItems.Count;
                var first = item.CarouselItems.FirstOrDefault();
                if (first != null)
                {
                    if (string.IsNullOrWhiteSpace(item.ImageUrl)) item.ImageUrl = first.ImageUrl;
                    if (string.IsNullOrWhiteSpace(item.VideoUrl)) item.VideoUrl = first.VideoUrl;
                }
            }
            if (item.CarouselCount == 0) item.CarouselCount = 1;
            if (string.IsNullOrWhiteSpace(item.Id) || (string.IsNullOrWhiteSpace(item.ImageUrl) && string.IsNullOrWhiteSpace(item.VideoUrl)))
                return null;
            item.PrepararPontosDoCarrossel();
            return item;
        }

        // =====================================================================
        // Fase 5.98 - os tres leitores que faltavam na midia.
        //
        // Ficam separados de `ParseMedia` porque cada um percorre uma lista, e
        // o metodo principal ja e uma parede de inicializadores. Todos sao
        // defensivos do mesmo jeito que o resto do parser: campo ausente nao
        // e erro, so deixa a lista vazia - e a interface esconde o que estiver
        // vazio pelas propriedades de Visibility.
        // =====================================================================
        private static void LerCoautores(JsonObject media, InstagramFeedItem item)
        {
            if (media == null || item == null) return;
            if (!media.ContainsKey("coauthor_producers")) return;
            if (media["coauthor_producers"].ValueType != JsonValueType.Array) return;

            foreach (var value in media["coauthor_producers"].GetArray())
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var pessoa = value.GetObject();
                var nome = GetString(pessoa, "username");
                if (string.IsNullOrWhiteSpace(nome)) continue;

                // O proprio dono as vezes reaparece na lista de coautores.
                // Repetir "fulano e fulano" no cabecalho seria absurdo.
                if (string.Equals(nome, item.Username, StringComparison.OrdinalIgnoreCase)) continue;

                item.Coautores.Add(new InstagramCoautor
                {
                    UserId = GetScalarString(pessoa, "pk", GetScalarString(pessoa, "id")),
                    Username = nome,
                    FullName = GetString(pessoa, "full_name"),
                    ProfilePictureUrl = GetString(pessoa, "profile_pic_url"),
                    IsVerified = GetBool(pessoa, "is_verified")
                });
            }
        }

        private static void LerCurtidoresDeDestaque(JsonObject media, InstagramFeedItem item)
        {
            if (media == null || item == null) return;

            // Duas fontes para a mesma linha: `facepile_top_likers` traz so as
            // fotinhas, `likers` traz usuario completo. O Android usa a
            // primeira para os rostos e a segunda para o nome escrito.
            JsonArray rostos = null;
            if (media.ContainsKey("facepile_top_likers") && media["facepile_top_likers"].ValueType == JsonValueType.Array)
                rostos = media["facepile_top_likers"].GetArray();

            if (rostos != null)
            {
                foreach (var value in rostos)
                {
                    if (value.ValueType != JsonValueType.Object) continue;
                    var url = GetString(value.GetObject(), "profile_pic_url");
                    if (string.IsNullOrWhiteSpace(url)) continue;
                    item.CurtidoresDestaque.Add(url);
                    if (item.CurtidoresDestaque.Count >= 3) break;
                }
            }

            if (media.ContainsKey("likers") && media["likers"].ValueType == JsonValueType.Array)
            {
                foreach (var value in media["likers"].GetArray())
                {
                    if (value.ValueType != JsonValueType.Object) continue;
                    var pessoa = value.GetObject();
                    var nome = GetString(pessoa, "username");
                    if (string.IsNullOrWhiteSpace(nome)) continue;
                    if (string.IsNullOrWhiteSpace(item.CurtidorPrincipal)) item.CurtidorPrincipal = nome;
                    if (item.CurtidoresDestaque.Count < 3)
                    {
                        var url = GetString(pessoa, "profile_pic_url");
                        if (!string.IsNullOrWhiteSpace(url) && !item.CurtidoresDestaque.Contains(url))
                            item.CurtidoresDestaque.Add(url);
                    }
                    if (!string.IsNullOrWhiteSpace(item.CurtidorPrincipal) && item.CurtidoresDestaque.Count >= 3) break;
                }
            }
        }

        private void LerComentariosDePrevia(JsonObject media, InstagramFeedItem item)
        {
            if (media == null || item == null) return;
            if (!media.ContainsKey("preview_comments")) return;
            if (media["preview_comments"].ValueType != JsonValueType.Array) return;

            foreach (var value in media["preview_comments"].GetArray())
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var comentario = ParseComment(value.GetObject());
                if (comentario == null || string.IsNullOrWhiteSpace(comentario.Text)) continue;
                item.ComentariosPrevia.Add(comentario);
                // O Android mostra dois. Guardar mais so ocuparia memoria no
                // Lumia sem nada para desenhar.
                if (item.ComentariosPrevia.Count >= 2) break;
            }
        }

        private InstagramCommentsPage ParseCommentsResponse(uint statusCode, string body)
        {
            var page = new InstagramCommentsPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta de comentários não é JSON.";
                return page;
            }
            page.Message = GetString(root, "message");
            page.NextMaxId = GetScalarString(root, "next_max_id", GetScalarString(root, "max_id"));
            page.NextMinId = GetScalarString(root, "next_min_id", GetScalarString(root, "min_id"));
            if (root.ContainsKey("comments") && root["comments"].ValueType == JsonValueType.Array)
            {
                foreach (var value in root["comments"].GetArray())
                {
                    if (value.ValueType != JsonValueType.Object) continue;
                    var comment = ParseComment(value.GetObject());
                    if (comment != null) page.Comments.Add(comment);
                }
            }
            return page;
        }

        private InstagramCommentsPage ParseChildCommentsResponse(uint statusCode, string body)
        {
            var page = new InstagramCommentsPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta de respostas não é JSON.";
                return page;
            }

            page.Message = GetString(root, "message");
            page.NextMaxId = GetScalarString(root, "next_max_child_cursor",
                             GetScalarString(root, "next_max_id", GetScalarString(root, "max_id")));
            page.NextMinId = GetScalarString(root, "next_min_child_cursor",
                             GetScalarString(root, "next_min_id", GetScalarString(root, "min_id")));

            JsonArray array = null;
            if (root.ContainsKey("child_comments") && root["child_comments"].ValueType == JsonValueType.Array)
                array = root["child_comments"].GetArray();
            else if (root.ContainsKey("comments") && root["comments"].ValueType == JsonValueType.Array)
                array = root["comments"].GetArray();

            if (array != null)
            {
                foreach (var value in array)
                {
                    if (value.ValueType != JsonValueType.Object) continue;
                    var comment = ParseComment(value.GetObject());
                    if (comment != null) page.Comments.Add(comment);
                }
            }
            return page;
        }

        private InstagramActionResult ParseActionResponse(uint statusCode, string body)
        {
            var result = new InstagramActionResult { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                result.Message = "Resposta da ação não é JSON.";
                return result;
            }
            result.Status = GetString(root, "status");
            result.Message = GetString(root, "message");
            var commentObject = GetObject(root, "comment");
            if (commentObject != null) result.Comment = ParseComment(commentObject);
            return result;
        }

        private InstagramComment ParseComment(JsonObject obj)
        {
            if (obj == null) return null;
            var user = GetObject(obj, "user") ?? new JsonObject();
            var comment = new InstagramComment
            {
                Id = GetScalarString(obj, "pk", GetScalarString(obj, "id")),
                Text = GetString(obj, "text"),
                Username = GetString(user, "username"),
                UserId = GetScalarString(user, "pk", GetScalarString(user, "id")),
                ProfilePictureUrl = GetString(user, "profile_pic_url"),
                IsVerified = GetBool(user, "is_verified"),
                HasActiveStory = GetLong(user, "latest_reel_media") > 0,
                CreatedAt = UnixToDate(GetLong(obj, "created_at")),
                LikeCount = GetLong(obj, "comment_like_count"),
                HasLiked = GetBool(obj, "has_liked_comment"),
                ChildCommentCount = GetLong(obj, "child_comment_count"),
                IsEdited = GetBool(obj, "is_edited") || GetBool(obj, "edited"),
                HasTranslation = GetBool(obj, "has_translation"),
                TranslatedText = GetString(obj, "translated_text")
            };

            if (obj.ContainsKey("preview_child_comments") &&
                obj["preview_child_comments"].ValueType == JsonValueType.Array)
            {
                foreach (var childValue in obj["preview_child_comments"].GetArray())
                {
                    if (childValue.ValueType != JsonValueType.Object) continue;
                    var child = ParseComment(childValue.GetObject());
                    if (child != null) comment.PreviewChildComments.Add(child);
                }
            }

            // Alguns envelopes antigos nao trazem child_comment_count, mas
            // trazem o preview. Nunca deixe a UI afirmar "0 respostas" nesse
            // caso.
            if (comment.ChildCommentCount < comment.PreviewChildComments.Count)
                comment.ChildCommentCount = comment.PreviewChildComments.Count;

            return comment;
        }

        // A tela de um Lumia mostra a foto do feed com 420 px logicos. O
        // primeiro candidato de `image_versions2` e sempre o MAIOR (1080 px),
        // e era esse que vinha sendo baixado — quatro vezes mais bytes do que
        // o necessario, em rede movel, para uma imagem que sera reduzida na
        // decodificacao de qualquer jeito.
        //
        // Ajuste 5.30.2: pegamos o menor candidato que ainda seja bom o
        // bastante (>= 640 px). Menos banda, menos memoria e menos chance de a
        // decodificacao falhar no meio — que e como uma foto vira um quadrado
        // preto.
        private const int LarguraDesejadaFeed = 640;

        // height over width of the original, so the picture's frame has its shape before it arrives (0: unknown)
        private static double ExtractRatio(JsonObject media)
        {
            double w = GetInt(media, "original_width"), h = GetInt(media, "original_height");
            return w > 0 && h > 0 ? h / w : 0;
        }

        private static string ExtractImageUrl(JsonObject media)
        {
            var versions = GetObject(media, "image_versions2");
            if (versions != null && versions.ContainsKey("candidates") && versions["candidates"].ValueType == JsonValueType.Array)
            {
                string melhorUrl = null;
                var melhorLargura = int.MaxValue;
                string maiorUrl = null;
                var maiorLargura = -1;

                foreach (var candidate in versions["candidates"].GetArray())
                {
                    if (candidate.ValueType != JsonValueType.Object) continue;
                    var obj = candidate.GetObject();
                    var url = GetString(obj, "url");
                    if (string.IsNullOrWhiteSpace(url)) continue;

                    var largura = GetInt(obj, "width");

                    // Guarda o maior como rede de seguranca: se nenhum
                    // candidato declarar largura, ainda temos o que exibir.
                    if (largura > maiorLargura) { maiorLargura = largura; maiorUrl = url; }

                    if (largura >= LarguraDesejadaFeed && largura < melhorLargura)
                    {
                        melhorLargura = largura;
                        melhorUrl = url;
                    }
                }

                if (!string.IsNullOrWhiteSpace(melhorUrl)) return melhorUrl;
                if (!string.IsNullOrWhiteSpace(maiorUrl)) return maiorUrl;
            }
            return GetString(media, "display_url");
        }

        private static string ExtractVideoUrl(JsonObject media)
        {
            if (media != null && media.ContainsKey("video_versions") && media["video_versions"].ValueType == JsonValueType.Array)
            {
                foreach (var candidate in media["video_versions"].GetArray())
                {
                    if (candidate.ValueType != JsonValueType.Object) continue;
                    var url = GetString(candidate.GetObject(), "url");
                    if (!string.IsNullOrWhiteSpace(url)) return url;
                }
            }
            return GetString(media, "video_url");
        }

        private static long GetLong(JsonObject obj, string key)
        {
            if (obj == null || !obj.ContainsKey(key)) return 0;
            var value = obj[key];
            if (value.ValueType == JsonValueType.Number) return (long)value.GetNumber();
            long parsed;
            return value.ValueType == JsonValueType.String && long.TryParse(value.GetString(), out parsed) ? parsed : 0;
        }

        private static int GetInt(JsonObject obj, string key)
        {
            return (int)GetLong(obj, key);
        }

        private static double GetDouble(JsonObject obj, string key)
        {
            if (obj == null || !obj.ContainsKey(key)) return 0;
            var value = obj[key];
            if (value.ValueType == JsonValueType.Number) return value.GetNumber();
            double parsed;
            return value.ValueType == JsonValueType.String && double.TryParse(value.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
        }

        private static DateTimeOffset UnixToDate(long seconds)
        {
            try { return seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : DateTimeOffset.MinValue; }
            catch { return DateTimeOffset.MinValue; }
        }

        private static string BuildTimelineSignals()
        {
            var obj = new JsonObject();
            string[] zeroKeys =
            {
                "time_since_current_surface_session_start", "time_since_fg_session_start", "time_since_last_background",
                "num_ad_seen_current_surface_current_session", "video_play_count", "video_pause_count", "video_dwell_time_sum",
                "video_dwell_time_max", "video_view_count", "video_intentional_audio_on", "video_intentional_audio_off",
                "video_audio_on_count", "feed_to_reels_iv_entry", "num_search_clicks_current_session"
            };
            foreach (var key in zeroKeys) obj[key] = JsonValue.CreateNumberValue(0);
            obj["app_entry"] = JsonValue.CreateStringValue("normal");
            obj["last_surfaces_visited_current_session"] = new JsonArray();
            string[] inactiveKeys =
            {
                "time_since_last_ad_click", "time_since_last_ad_like", "time_since_last_organic_like", "time_since_last_like",
                "time_since_last_organic_business_profile_visit", "time_since_last_ad_imp", "time_since_last_search",
                "time_since_last_organic_engagement_event", "time_since_last_ad_profile_visit", "time_since_last_ad_cta",
                "time_since_last_ad_caption_more_click", "time_since_last_ad_comment_button", "time_since_last_ad_share",
                "time_since_last_ad_media_tap", "time_since_last_ad_gesture", "time_since_last_search_result_click",
                "time_since_last_serp_click", "time_since_last_organic_share", "time_since_last_organic_comment",
                "time_since_last_organic_caption_click", "time_since_last_organic_media_tap", "time_since_last_organic_gesture"
            };
            foreach (var key in inactiveKeys) obj[key] = JsonValue.CreateNumberValue(-1);
            return obj.Stringify();
        }
    }
}

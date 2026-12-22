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
    /// Fase 5.0 — feed vertical de Reels (`clips/home/`).
    ///
    /// A midia devolvida por clips/ tem a MESMA forma de um item de timeline, entao
    /// reaproveitamos ParseMedia e o modelo InstagramFeedItem em vez de criar um
    /// paralelo. O que muda e o envelope: aqui os itens vem em `items[].media` e a
    /// paginacao fica em `paging_info`, nao na raiz.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        public async Task<InstagramReelsPage> GetReelsFeedAsync(string maxId = null)
        {
            EnsureAuthenticated();

            // Fase 5.1: `clips/home/` devolveu HTTP 404 no aparelho — o endpoint que
            // eu havia suposto na 5.0 nao existe. Mantê-lo custava uma requisicao
            // inteira perdida antes de qualquer video comecar a carregar, que era
            // parte da lentidao percebida. `clips/discover/` responde 200 e traz a
            // midia, entao vai direto.
            return await SendReelsRequestAsync("clips/discover/", maxId, "POST clips/discover");
        }

        private async Task<InstagramReelsPage> SendReelsRequestAsync(string endpoint, string maxId, string mode)
        {
            var data = new Dictionary<string, string>
            {
                ["container_module"] = "clips_viewer_clips_tab",
                ["_uuid"] = _identity.DeviceGuid,
                ["_uid"] = _userId ?? string.Empty,
                ["_csrftoken"] = GetCookieValue("csrftoken"),
                ["device_id"] = _identity.AndroidId,
                ["seen_reels"] = "[]",
                ["is_charging"] = GetIsCharging(),
                ["battery_level"] = GetBatteryLevel(),
                ["is_dark_mode"] = "1",
                ["will_sound_on"] = "1",
                ["session_id"] = _sessionId,
                ["timezone_offset"] = GetTimezoneOffsetSeconds()
            };
            if (string.IsNullOrWhiteSpace(maxId))
            {
                data["reason"] = "cold_start";
            }
            else
            {
                data["reason"] = "pagination";
                data["max_id"] = maxId;
            }

            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/" + endpoint));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "MainFeedFragment:feed_timeline:1:main_home::,ClipsViewerFragment:clips_viewer_clips_tab:2:button::");
            request.Content = new HttpFormUrlEncodedContent(data);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                var page = ParseReelsResponse((uint)response.StatusCode, body);
                page.RequestMode = mode;
                return page;
            }
        }

        private InstagramReelsPage ParseReelsResponse(uint statusCode, string body)
        {
            var page = new InstagramReelsPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta dos Reels não é JSON.";
                return page;
            }
            page.Message = GetString(root, "message");
            page.Status = GetString(root, "status");

            var paging = GetObject(root, "paging_info");
            if (paging != null)
            {
                page.NextMaxId = GetScalarString(paging, "max_id");
                page.MoreAvailable = GetBool(paging, "more_available") ||
                                     !string.IsNullOrWhiteSpace(page.NextMaxId);
            }
            else
            {
                page.NextMaxId = GetScalarString(root, "next_max_id", GetScalarString(root, "max_id"));
                page.MoreAvailable = GetBool(root, "more_available") ||
                                     !string.IsNullOrWhiteSpace(page.NextMaxId);
            }

            // O proprio servidor diz de quantos itens de antecedencia o cliente
            // oficial comeca a pre-carregar. Melhor honrar esse numero do que
            // inventar um.
            page.PreloadDistance = GetInt(root, "preload_distance");

            // Sempre registra as chaves da raiz: foi o que resolveu o feed vazio
            // na 4.5.2 e e a unica coisa que diz em que envelope a midia veio.
            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.RootKeys.Contains(pair.Key)) page.RootKeys.Add(pair.Key);
            }

            // Fase 5.1: o log da 5.0.1 mostrou que a lista real vem em
            // `items_with_ads`. A chave `items` existe na resposta mas nao e um
            // array, por isso `bruto: 0` — e a varredura recursiva teve de salvar.
            // Agora lemos a chave certa e a varredura volta a ser so rede de
            // seguranca para quando o envelope mudar de novo.
            var listKey = root.ContainsKey("items_with_ads") &&
                          root["items_with_ads"].ValueType == JsonValueType.Array
                          ? "items_with_ads"
                          : "items";
            page.ItemsKey = listKey;

            if (!root.ContainsKey(listKey) || root[listKey].ValueType != JsonValueType.Array)
            {
                // Envelope desconhecido: em vez de desistir, varremos a resposta
                // atras de qualquer objeto de midia com video. Mesmo principio
                // de rede de seguranca por varredura, so que aplicado a video.
                HarvestVideoMedia(root, page);
                if (page.Items.Count == 0)
                    page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 700);
                return page;
            }

            foreach (var value in root[listKey].GetArray())
            {
                page.RawItemCount++;
                if (value.ValueType != JsonValueType.Object) continue;
                var wrapper = value.GetObject();

                // clips/home entrega `items[].media`; algumas respostas trazem o
                // objeto de midia direto no elemento.
                var media = GetObject(wrapper, "media") ?? wrapper;
                var item = ParseMedia(media);
                if (item == null)
                {
                    foreach (var pair in wrapper)
                    {
                        if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                        if (!page.UnitKinds.Contains(pair.Key)) page.UnitKinds.Add(pair.Key);
                    }
                    page.DroppedCount++;
                    continue;
                }

                // Um Reel sem URL de video nao tem o que reproduzir. Deixar entrar
                // so produziria uma tela preta sem explicacao.
                if (string.IsNullOrWhiteSpace(item.VideoUrl))
                {
                    page.WithoutVideoCount++;
                    continue;
                }
                page.Items.Add(item);
            }

            if (page.Items.Count == 0)
            {
                HarvestVideoMedia(root, page);
                if (page.Items.Count == 0)
                    page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 700);
            }
            return page;
        }

        /// <summary>
        /// Percorre a resposta inteira procurando objetos de midia com video, sem
        /// depender do nome do invólucro. Serve de rede de seguranca quando o
        /// Instagram reorganiza o envelope de clips/ — o que ja aconteceu varias
        /// vezes com outros endpoints deste projeto.
        /// </summary>
        private void HarvestVideoMedia(IJsonValue value, InstagramReelsPage page, int depth = 0)
        {
            if (value == null || depth > 8) return;

            if (value.ValueType == JsonValueType.Object)
            {
                var obj = value.GetObject();
                if (obj.ContainsKey("video_versions") &&
                    obj["video_versions"].ValueType == JsonValueType.Array)
                {
                    var item = ParseMedia(obj);
                    if (item != null && !string.IsNullOrWhiteSpace(item.VideoUrl))
                    {
                        var duplicate = false;
                        foreach (var existing in page.Items)
                            if (string.Equals(existing.Id, item.Id, StringComparison.Ordinal)) { duplicate = true; break; }
                        if (!duplicate)
                        {
                            page.Items.Add(item);
                            page.HarvestedCount++;
                        }
                    }
                    return; // nao descer dentro de uma midia ja aproveitada
                }
                foreach (var pair in obj) HarvestVideoMedia(pair.Value, page, depth + 1);
            }
            else if (value.ValueType == JsonValueType.Array)
            {
                foreach (var child in value.GetArray()) HarvestVideoMedia(child, page, depth + 1);
            }
        }
    }
}

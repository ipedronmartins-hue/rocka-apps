using Insta10.ProtocolProbe.Feed;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    public sealed class InstagramExplorePage
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public IList<InstagramFeedItem> Items { get; set; } = new List<InstagramFeedItem>();
        public string NextMaxId { get; set; }
        public bool MoreAvailable { get; set; }

        // A instrumentacao padrao do projeto. Cinco envelopes ja mudaram sem
        // aviso; sem estes contadores, "0 itens" nao distingue resposta vazia de
        // parser errado.
        public int RawSectionCount { get; set; }
        public int HarvestedCount { get; set; }
        public IList<string> RootKeys { get; set; } = new List<string>();
        public IList<string> LayoutTypes { get; set; } = new List<string>();
        public string RawBodyPreview { get; set; }

        public bool IsSuccess
        {
            get
            {
                return StatusCode >= 200 && StatusCode < 300 &&
                       !string.Equals(Status, "fail", StringComparison.OrdinalIgnoreCase);
            }
        }

        public string ToSafeLog()
        {
            var text = "Explorar: HTTP " + StatusCode + " | itens: " + Items.Count +
                       " | seções: " + RawSectionCount;
            if (HarvestedCount > 0) text += " | recuperados por varredura: " + HarvestedCount;
            if (MoreAvailable) text += " | próxima página disponível";
            if (LayoutTypes.Count > 0) text += " | layouts: " + string.Join(", ", LayoutTypes);
            if (RootKeys.Count > 0) text += " | raiz: " + string.Join(", ", RootKeys);
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            if (!string.IsNullOrWhiteSpace(RawBodyPreview)) text += "\nResposta: " + RawBodyPreview;
            return text;
        }
    }

    /// <summary>
    /// Fase 5.17 — aba Explorar (`discover/topical_explore/`).
    ///
    /// A resposta vem em `sectional_items`, e cada seção tem um `layout_type`
    /// diferente conforme o formato do bloco (grade, item cheio, canal). A mídia
    /// fica sob `layout_content`, ora em `medias[].media`, ora em `fill_items[]`,
    /// ora em `one_by_two_item`.
    ///
    /// Em vez de mapear cada layout — que muda sem aviso, como já aconteceu
    /// cinco vezes neste projeto — lemos os caminhos conhecidos e, se sobrar
    /// vazio, varremos a resposta atrás de qualquer objeto de mídia. Os
    /// `layout_type` encontrados vão para o log, então uma mudança de formato
    /// aparece no diagnóstico em vez de virar tela em branco.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        public async Task<InstagramExplorePage> GetExploreAsync(string maxId = null)
        {
            EnsureAuthenticated();

            var query = "?is_prefetch=false&omit_cover_media=true&use_sectional_payload=true" +
                        "&include_fixed_destinations=false&module=explore_popular" +
                        "&session_id=" + Uri.EscapeDataString(_sessionId) +
                        "&timezone_offset=" + GetTimezoneOffsetSeconds();
            if (!string.IsNullOrWhiteSpace(maxId))
                query += "&max_id=" + Uri.EscapeDataString(maxId);

            var request = CreateRequest(HttpMethod.Get,
                new Uri(ApiRoot, "api/v1/discover/topical_explore/" + query));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "MainFeedFragment:feed_timeline:1:main_home::,ExploreFragment:explore_popular:2:button::");

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseExploreResponse((uint)response.StatusCode, body);
            }
        }

        private InstagramExplorePage ParseExploreResponse(uint statusCode, string body)
        {
            var page = new InstagramExplorePage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta do Explorar não é JSON.";
                page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 500);
                return page;
            }

            page.Status = GetString(root, "status");
            page.Message = GetString(root, "message");
            page.NextMaxId = GetScalarString(root, "next_max_id", GetScalarString(root, "max_id"));
            page.MoreAvailable = GetBool(root, "more_available") ||
                                 !string.IsNullOrWhiteSpace(page.NextMaxId);

            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.RootKeys.Contains(pair.Key)) page.RootKeys.Add(pair.Key);
            }

            var conhecidos = new HashSet<string>(StringComparer.Ordinal);

            if (root.ContainsKey("sectional_items") &&
                root["sectional_items"].ValueType == JsonValueType.Array)
            {
                foreach (var value in root["sectional_items"].GetArray())
                {
                    page.RawSectionCount++;
                    if (value.ValueType != JsonValueType.Object) continue;
                    var secao = value.GetObject();

                    var layout = GetString(secao, "layout_type");
                    if (!string.IsNullOrWhiteSpace(layout) && !page.LayoutTypes.Contains(layout))
                        page.LayoutTypes.Add(layout);

                    var conteudo = GetObject(secao, "layout_content");
                    if (conteudo == null) continue;

                    AppendExploreMediaArray(conteudo, "medias", page, conhecidos);
                    AppendExploreMediaArray(conteudo, "fill_items", page, conhecidos);

                    var umPorDois = GetObject(conteudo, "one_by_two_item");
                    if (umPorDois != null)
                    {
                        var clips = GetObject(umPorDois, "clips");
                        if (clips != null) AppendExploreMediaArray(clips, "items", page, conhecidos);
                    }
                }
            }

            if (page.Items.Count == 0)
            {
                // Envelope desconhecido: mesma rede de segurança dos Reels.
                HarvestExploreMedia(root, page, conhecidos);
                if (page.Items.Count == 0)
                    page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 600);
            }
            return page;
        }

        private void AppendExploreMediaArray(JsonObject container, string key,
            InstagramExplorePage page, HashSet<string> conhecidos)
        {
            if (container == null || !container.ContainsKey(key) ||
                container[key].ValueType != JsonValueType.Array) return;

            foreach (var value in container[key].GetArray())
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var wrapper = value.GetObject();
                var media = GetObject(wrapper, "media") ?? wrapper;
                var item = ParseMedia(media);
                if (item == null || string.IsNullOrWhiteSpace(item.Id)) continue;
                ClassificarOrigem(item, media, false);
                if (!conhecidos.Add(item.Id)) continue;
                page.Items.Add(item);
            }
        }

        private void HarvestExploreMedia(IJsonValue value, InstagramExplorePage page,
            HashSet<string> conhecidos, int depth = 0)
        {
            if (value == null || depth > 8) return;

            if (value.ValueType == JsonValueType.Object)
            {
                var obj = value.GetObject();
                if (obj.ContainsKey("image_versions2"))
                {
                    var item = ParseMedia(obj);
                    if (item != null && !string.IsNullOrWhiteSpace(item.Id) && conhecidos.Add(item.Id))
                    {
                        ClassificarOrigem(item, obj, false);
                        page.Items.Add(item);
                        page.HarvestedCount++;
                    }
                    return;
                }
                foreach (var pair in obj) HarvestExploreMedia(pair.Value, page, conhecidos, depth + 1);
            }
            else if (value.ValueType == JsonValueType.Array)
            {
                foreach (var child in value.GetArray())
                    HarvestExploreMedia(child, page, conhecidos, depth + 1);
            }
        }
    }
}

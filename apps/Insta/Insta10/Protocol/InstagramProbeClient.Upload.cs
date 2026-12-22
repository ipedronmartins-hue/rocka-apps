﻿using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage.Streams;
using Windows.Web.Http;
using Windows.Web.Http.Headers;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.28/5.29 — publicar foto no feed.
    ///
    /// O QUE SAIU DAQUI, e por que (historico da 5.28, mantido de proposito)
    ///
    /// Este arquivo continha o envio de foto no Direct, tentado da Fase 5.9 ate
    /// a 5.27. Foi REMOVIDO por completo. Vale o registro do que foi eliminado
    /// por evidencia, para ninguem tentar de novo pelo mesmo caminho:
    ///
    ///   - idempotencia (tres client_context distintos, mesmo erro)
    ///   - midia inexistente (servidor confirmava o upload)
    ///   - restricao de conta ou de conversa (texto passa na MESMA conversa)
    ///   - proporcao e tamanho da imagem (1080x608 e 1440x810 falharam igual)
    ///   - espera entre upload e broadcast (5000 ms e 0 ms falharam igual)
    ///   - enderecamento (recipient_users e thread_ids)
    ///   - campos do formulario (seis combinacoes, nomes reais do APK)
    ///   - formato do corpo (formulario puro e signed_body)
    ///   - endpoint (configure_photo, photo_attachment, media_attachment_list)
    ///   - payload identico ao do texto que funciona, mesmos 10 campos
    ///
    /// O QUE ENTROU (5.28)
    ///
    /// Publicar foto no feed, que usa a segunda dupla COMPLETA:
    ///   1. POST rupload_igphoto/{upload_id}_0_{n} (bytes + params no header)
    ///   2. POST api/v1/media/configure/ (assinado) com o upload_id.
    ///
    /// O QUE MUDOU NA 5.29
    ///
    /// O media/configure/ agora aceita as opcoes da tela "Novo post":
    /// legenda, localizacao (location), marcacoes (usertags), publico
    /// (audience), comentarios desligados (disable_comments), curtidas
    /// ocultas (like_and_view_counts_disabled), texto alternativo
    /// (custom_accessibility_caption) e compartilhar no Facebook
    /// (share_to_facebook). Cada campo foi confirmado no binario oficial
    /// 440.1.0.46.86. Nenhuma opcao e enfeite: o que nao pode ser ligado ao
    /// servidor nao entrou.
    ///
    /// Entrou tambem SearchLocationsAsync, que alimenta a busca de lugares
    /// da tela de localizacao, batendo em location_search/ — o mesmo
    /// endpoint que o app oficial usa.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        /// <summary>
        /// Compatibilidade com a 5.28: publica so com legenda. Encaminha para
        /// a sobrecarga completa com opcoes vazias.
        /// </summary>
        public Task<InstagramPublishResult> PublishFeedPhotoAsync(
            IBuffer jpegBytes, int width, int height, string caption)
        {
            var opcoes = new FeedPublishOptions { Caption = caption ?? string.Empty };
            return PublishFeedPhotoAsync(jpegBytes, width, height, opcoes);
        }

        /// <summary>
        /// Publica uma foto no feed com todas as opcoes da tela "Novo post".
        /// </summary>
        public async Task<InstagramPublishResult> PublishFeedPhotoAsync(
            IBuffer jpegBytes, int width, int height, FeedPublishOptions options)
        {
            EnsureAuthenticated();
            if (jpegBytes == null || jpegBytes.Length == 0)
                throw new ArgumentException("Imagem vazia.", nameof(jpegBytes));
            if (width <= 0 || height <= 0)
                throw new ArgumentException("Dimensoes invalidas.", nameof(width));
            if (options == null) options = new FeedPublishOptions();

            var resultado = new InstagramPublishResult();

            var upload = await UploadIgPhotoAsync(jpegBytes, width, height);
            resultado.AttemptLog.Add(upload.ToLogLine());
            if (!upload.IsSuccess)
            {
                resultado.StatusCode = upload.StatusCode;
                resultado.Message = string.IsNullOrWhiteSpace(upload.Message)
                    ? "O upload da imagem falhou."
                    : upload.Message;
                return resultado;
            }

            // =================================================================
            // Fase 5.36 — atraso entre upload e publicacao.
            //
            // Ate aqui o `media/configure/` saia colado no upload, sem pausa
            // nenhuma. Ninguem sobe uma foto e publica no mesmo instante: entre
            // escolher a imagem e apertar "Compartilhar" tem a tela de filtro,
            // legenda, as vezes localizacao. Um `configure` imediato depois do
            // `upload` e uma sequencia que o aplicativo oficial nunca produz.
            //
            // 1 segundo e o valor usado pelo Winsta11 (via InstagramApiSharp)
            // para foto — `ImageConfigureMediaDelay`. Nao e um numero que eu
            // calculei; e o que uma referencia em uso ha anos considera
            // suficiente. Ver o mesmo padrao em ConfigureFeedVideoAsync, com
            // 10s (VideoConfigureMediaDelay) — video demora mais para revisar.
            // =================================================================
            await Task.Delay(TimeSpan.FromSeconds(1));

            var publicada = await ConfigureFeedMediaAsync(
                upload.UploadId, width, height, options);
            foreach (var linha in publicada.AttemptLog) resultado.AttemptLog.Add(linha);

            resultado.StatusCode = publicada.StatusCode;
            resultado.Status = publicada.Status;
            resultado.Message = publicada.Message;
            resultado.MediaId = publicada.MediaId;
            resultado.MediaCode = publicada.MediaCode;
            return resultado;
        }

        /// <summary>
        /// Busca lugares para a etiqueta de localizacao. location_search/ e
        /// o mesmo endpoint do app oficial. Latitude/longitude sao opcionais:
        /// quando presentes, o servidor prioriza lugares proximos.
        /// </summary>
        public async Task<IList<InstagramLocation>> SearchLocationsAsync(
            string query, double? lat = null, double? lng = null)
        {
            EnsureAuthenticated();
            query = (query ?? string.Empty).Trim();

            var url = "api/v1/location_search/?search_query=" + Uri.EscapeDataString(query);
            if (lat.HasValue && lng.HasValue)
            {
                url += "&latitude=" + lat.Value.ToString(CultureInfo.InvariantCulture) +
                       "&longitude=" + lng.Value.ToString(CultureInfo.InvariantCulture);
            }
            url += "&rank_token=" + Guid.NewGuid().ToString();

            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, url));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "LocationSearchFragment:location_search:1:button::");

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseLocationSearch(body);
            }
        }

        private static IList<InstagramLocation> ParseLocationSearch(string body)
        {
            var lista = new List<InstagramLocation>();
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root)) return lista;

            if (!root.ContainsKey("venues") || root["venues"].ValueType != JsonValueType.Array)
                return lista;

            foreach (var item in root["venues"].GetArray())
            {
                if (item.ValueType != JsonValueType.Object) continue;
                var v = item.GetObject();
                var local = new InstagramLocation
                {
                    Pk = GetScalarString(v, "external_id", GetScalarString(v, "pk")),
                    Name = GetString(v, "name"),
                    Address = GetString(v, "address"),
                    City = GetString(v, "city"),
                    ShortName = GetString(v, "short_name"),
                    ExternalSource = GetString(v, "external_id_source"),
                    FacebookPlacesId = GetScalarString(v, "external_id")
                };
                if (v.ContainsKey("lat") && v["lat"].ValueType == JsonValueType.Number)
                    local.Lat = v["lat"].GetNumber();
                if (v.ContainsKey("lng") && v["lng"].ValueType == JsonValueType.Number)
                    local.Lng = v["lng"].GetNumber();

                if (!string.IsNullOrWhiteSpace(local.Name)) lista.Add(local);
            }
            return lista;
        }

        /// <summary>
        /// Passo 1 — sobe os bytes para o uploader do proprio Instagram.
        /// Devolve apenas um upload_id; o media_id so nasce no configure.
        /// </summary>
        /// <summary>
        /// Sobe bytes JPEG. Quando `uploadIdExterno` vem preenchido, esta foto
        /// e a CAPA de um video ja enviado — mesmo upload_id, media_type "2".
        /// </summary>
        private async Task<IgPhotoUploadResult> UploadIgPhotoAsync(
            IBuffer jpegBytes, int width, int height,
            string uploadIdExterno = null, string mediaType = "1")
        {
            var uploadId = string.IsNullOrWhiteSpace(uploadIdExterno)
                ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)
                : uploadIdExterno;
            var entityName = uploadId + "_0_" + GenerateUploadEntitySuffix();

            var ruploadParams = new JsonObject();
            ruploadParams.SetNamedValue("media_type", JsonValue.CreateStringValue(mediaType));
            ruploadParams.SetNamedValue("upload_id", JsonValue.CreateStringValue(uploadId));
            ruploadParams.SetNamedValue("xsharing_user_ids", JsonValue.CreateStringValue("[]"));
            ruploadParams.SetNamedValue("image_compression", JsonValue.CreateStringValue(
                "{\"lib_name\":\"moz\",\"lib_version\":\"3.1.m\",\"quality\":\"80\"}"));

            var request = CreateRequest(HttpMethod.Post,
                new Uri(ApiRoot, "rupload_igphoto/" + entityName));

            request.Headers.TryAppendWithoutValidation("X-Instagram-Rupload-Params",
                ruploadParams.Stringify());
            request.Headers.TryAppendWithoutValidation("X-Entity-Name", entityName);
            request.Headers.TryAppendWithoutValidation("X-Entity-Length",
                jpegBytes.Length.ToString(CultureInfo.InvariantCulture));
            request.Headers.TryAppendWithoutValidation("X-Entity-Type", "image/jpeg");
            request.Headers.TryAppendWithoutValidation("Offset", "0");
            request.Headers.TryAppendWithoutValidation("X-FB-Photo-Waterfall-ID",
                Guid.NewGuid().ToString());

            var content = new HttpBufferContent(jpegBytes);
            content.Headers.ContentType = new HttpMediaTypeHeaderValue("application/octet-stream");
            content.Headers.TryAppendWithoutValidation("Content-Transfer-Encoding", "binary");
            request.Content = content;

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);

                var result = new IgPhotoUploadResult
                {
                    StatusCode = (uint)response.StatusCode,
                    UploadId = uploadId,
                    ByteCount = (int)jpegBytes.Length,
                    Width = width,
                    Height = height,
                    RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 500)
                };

                JsonObject root;
                if (JsonObject.TryParse(body ?? string.Empty, out root))
                {
                    result.Status = GetString(root, "status");
                    result.Message = GetString(root, "message");
                    var devolvido = GetScalarString(root, "upload_id");
                    if (!string.IsNullOrWhiteSpace(devolvido)) result.UploadId = devolvido;
                }
                else
                {
                    result.Message = "Resposta do rupload_igphoto nao e JSON.";
                }
                return result;
            }
        }

        /// <summary>
        /// Passo 2 — transforma o upload numa publicacao do feed, com as opcoes
        /// da tela "Novo post".
        ///
        /// edits.crop_original_size e extra.source_* levam as dimensoes reais.
        /// Os demais campos so entram no corpo quando o usuario os preencheu —
        /// assim uma publicacao simples continua identica a 5.28.
        /// </summary>
        private async Task<InstagramPublishResult> ConfigureFeedMediaAsync(
            string uploadId, int width, int height, FeedPublishOptions options)
        {
            var resultado = new InstagramPublishResult();

            var edits = new Dictionary<string, object>
            {
                ["crop_original_size"] = new object[] { (double)width, (double)height },
                ["crop_center"] = new object[] { 0.0, 0.0 },
                ["crop_zoom"] = 1.0
            };
            var extra = new Dictionary<string, object>
            {
                ["source_width"] = width,
                ["source_height"] = height
            };

            var data = new Dictionary<string, object>
            {
                ["upload_id"] = uploadId,
                ["caption"] = options.Caption ?? string.Empty,
                ["source_type"] = "4",
                ["edits"] = edits,
                ["extra"] = extra,
                ["timezone_offset"] = GetTimezoneOffsetSeconds(),
                ["device_id"] = _identity.AndroidId,
                ["_uid"] = _userId ?? string.Empty,
                ["_uuid"] = _identity.DeviceGuid,
                ["_csrftoken"] = GetCookieValue("csrftoken")
            };

            ApplyPublishOptions(data, options);

            var raw = await SendSignedRawAsync("media/configure/", data,
                "MediaCaptureFragment:media_capture:2:button::," +
                "FollowersShareFragment:metadata_followers_share:3:button::");

            resultado.StatusCode = raw.StatusCode;

            JsonObject root;
            if (JsonObject.TryParse(raw.Body ?? string.Empty, out root))
            {
                resultado.Status = GetString(root, "status");
                resultado.Message = GetString(root, "message");
                var media = GetObject(root, "media");
                if (media != null)
                {
                    resultado.MediaId = GetScalarString(media, "id", GetScalarString(media, "pk"));
                    resultado.MediaCode = GetString(media, "code");
                }
            }
            else
            {
                resultado.Message = "Resposta do media/configure nao e JSON.";
            }

            resultado.AttemptLog.Add("media/configure: HTTP " + resultado.StatusCode +
                " | " + (resultado.IsSuccess ? "OK" : "falhou") +
                (string.IsNullOrWhiteSpace(resultado.MediaCode)
                    ? string.Empty : " | codigo: " + resultado.MediaCode) +
                (string.IsNullOrWhiteSpace(resultado.Message)
                    ? string.Empty : " | " + resultado.Message) +
                (resultado.IsSuccess
                    ? string.Empty
                    : "\nResposta: " + Diagnostics.Redactor.SafePreview(raw.Body ?? string.Empty, 500)));

            return resultado;
        }

        /// <summary>
        /// Campos que foto e video compartilham no `configure`. Ficam num
        /// metodo so para os dois caminhos nao sairem de sincronia — foi por
        /// isso que virou metodo na 5.30, quando o video entrou.
        /// </summary>
        private static void ApplyPublishOptions(
            IDictionary<string, object> data, FeedPublishOptions options)
        {
            if (data == null || options == null) return;

            // --- Localizacao -------------------------------------------------
            if (options.Location != null && !string.IsNullOrWhiteSpace(options.Location.Name))
            {
                var loc = new Dictionary<string, object>
                {
                    ["name"] = options.Location.Name,
                    ["lat"] = options.Location.Lat,
                    ["lng"] = options.Location.Lng,
                    ["address"] = options.Location.Address ?? string.Empty
                };
                if (!string.IsNullOrWhiteSpace(options.Location.ExternalSource))
                    loc["external_source"] = options.Location.ExternalSource;
                if (!string.IsNullOrWhiteSpace(options.Location.FacebookPlacesId))
                    loc["facebook_places_id"] = options.Location.FacebookPlacesId;

                // O servidor espera location como STRING JSON, nao objeto.
                data["location"] = BuildJson(loc).Stringify();
            }

            // --- Marcar pessoas ---------------------------------------------
            if (options.UserTags != null && options.UserTags.Count > 0)
            {
                var tagsIn = new List<object>();
                foreach (var tag in options.UserTags)
                {
                    if (string.IsNullOrWhiteSpace(tag.UserId)) continue;
                    tagsIn.Add(new Dictionary<string, object>
                    {
                        ["user_id"] = tag.UserId,
                        ["position"] = new object[] { tag.X, tag.Y }
                    });
                }
                if (tagsIn.Count > 0)
                {
                    // usertags tambem vai como STRING JSON: {"in":[...]}.
                    var wrapper = new Dictionary<string, object> { ["in"] = tagsIn.ToArray() };
                    data["usertags"] = BuildJson(wrapper).Stringify();
                }
            }

            // --- Publico (close friends) ------------------------------------
            data["audience"] = options.CloseFriendsOnly ? "besties" : "default";

            // --- Interacoes -------------------------------------------------
            if (options.DisableComments) data["disable_comments"] = "1";
            if (options.HideLikeCount) data["like_and_view_counts_disabled"] = "1";

            // --- Acessibilidade ---------------------------------------------
            if (!string.IsNullOrWhiteSpace(options.AltText))
                data["custom_accessibility_caption"] = options.AltText;

            // --- Facebook ---------------------------------------------------
            if (options.ShareToFacebook) data["share_to_facebook"] = "1";

        }

        private static string GenerateUploadEntitySuffix()
        {
            var bytes = Guid.NewGuid().ToByteArray();
            var value = BitConverter.ToUInt64(bytes, 0);
            value = 1000000000UL + (value % 9000000000UL);
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private sealed class IgPhotoUploadResult
        {
            public uint StatusCode { get; set; }
            public string Status { get; set; }
            public string Message { get; set; }
            public string UploadId { get; set; }
            public int ByteCount { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public string RawBodyPreview { get; set; }

            public bool IsSuccess
            {
                get
                {
                    return StatusCode >= 200 && StatusCode < 300 &&
                           !string.IsNullOrWhiteSpace(UploadId) &&
                           !string.Equals(Status, "fail", StringComparison.OrdinalIgnoreCase);
                }
            }

            public string ToLogLine()
            {
                return "rupload_igphoto: HTTP " + StatusCode +
                       " | " + (IsSuccess ? "OK" : "falhou") +
                       " | " + (ByteCount / 1024) + " KB | " + Width + "x" + Height +
                       (string.IsNullOrWhiteSpace(Message) ? string.Empty : " | " + Message) +
                       (IsSuccess || string.IsNullOrWhiteSpace(RawBodyPreview)
                           ? string.Empty : "\nResposta: " + RawBodyPreview);
            }
        }
    }
}

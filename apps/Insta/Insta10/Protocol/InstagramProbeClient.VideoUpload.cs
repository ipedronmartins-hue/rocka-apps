using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Web.Http;
using Windows.Web.Http.Headers;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.30 — publicar VIDEO no feed.
    ///
    /// A dupla vira um trio, e a ordem importa:
    ///
    ///   1. `POST rupload_igvideo/{upload_id}_0_{n}` — os bytes do MP4.
    ///   2. `POST rupload_igphoto/{upload_id}_0_{n}` — a CAPA, com o MESMO
    ///      upload_id. Sem ela o passo 3 recusa: o Instagram monta o post a
    ///      partir do par video+capa, nao do video sozinho.
    ///   3. `POST api/v1/media/configure/?video=1` — publica.
    ///
    /// O QUE E DIFERENTE DA FOTO, e por que o codigo parece mais complicado
    ///
    /// **O passo 3 quase nunca funciona de primeira.** O servidor recebe o
    /// video e o transcodifica do lado dele, o que leva alguns segundos. Se o
    /// `configure` chega antes de terminar, ele responde 202 ou 400 com
    /// "Transcode not finished yet" — que NAO e erro, e "ainda nao". Por isso
    /// existe o laco de espera aqui: ate 10 tentativas com intervalo
    /// crescente. Sem ele, publicar video falharia na maioria das vezes e
    /// pareceria defeito de protocolo.
    ///
    /// **Os bytes nao passam pela memoria.** Um MP4 de 30 s da camera de um
    /// Lumia passa de 60 MB; ler isso para um IBuffer num aparelho de 1 GB
    /// derruba o aplicativo. Aqui o corpo da requisicao le direto do arquivo,
    /// em fluxo (HttpStreamContent).
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        // Espera pela transcodificacao do lado do servidor. Dez tentativas com
        // intervalo crescente cobre o caso comum (2-8 s) sem virar rajada.
        private const int VideoConfigureMaxAttempts = 10;

        public async Task<InstagramPublishResult> PublishFeedVideoAsync(
            StorageFile videoFile, IBuffer coverBytes,
            int width, int height, int durationMs,
            FeedPublishOptions options,
            IProgress<string> etapa = null)
        {
            EnsureAuthenticated();
            if (videoFile == null) throw new ArgumentNullException(nameof(videoFile));
            if (coverBytes == null || coverBytes.Length == 0)
                throw new ArgumentException("O video precisa de uma capa.", nameof(coverBytes));
            if (options == null) options = new FeedPublishOptions();

            var resultado = new InstagramPublishResult();
            var uploadId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                .ToString(CultureInfo.InvariantCulture);

            // --- 1. bytes do video ------------------------------------------
            if (etapa != null) etapa.Report("Enviando o video...");
            var envioVideo = await UploadIgVideoAsync(uploadId, videoFile, width, height, durationMs);
            resultado.AttemptLog.Add(envioVideo.ToLogLine());
            if (!envioVideo.IsSuccess)
            {
                resultado.StatusCode = envioVideo.StatusCode;
                resultado.Message = string.IsNullOrWhiteSpace(envioVideo.Message)
                    ? "O upload do video falhou." : envioVideo.Message;
                return resultado;
            }

            // --- 2. capa, no mesmo upload_id --------------------------------
            if (etapa != null) etapa.Report("Enviando a capa...");
            var envioCapa = await UploadIgPhotoAsync(coverBytes, width, height, uploadId, "2");
            resultado.AttemptLog.Add("capa -> " + envioCapa.ToLogLine());
            if (!envioCapa.IsSuccess)
            {
                resultado.StatusCode = envioCapa.StatusCode;
                resultado.Message = string.IsNullOrWhiteSpace(envioCapa.Message)
                    ? "O upload da capa do video falhou." : envioCapa.Message;
                return resultado;
            }

            // Fase 5.36 — mesma logica do PublishFeedPhotoAsync, com o valor de
            // video do Winsta11/InstagramApiSharp: 10s (VideoConfigureMediaDelay).
            // Video demora mais para revisar do que foto antes de publicar; o
            // primeiro `media/configure/?video=1` (dentro de ConfigureFeedVideoAsync)
            // saia imediatamente apos a capa, sem essa pausa.
            if (etapa != null) etapa.Report("Preparando publicação...");
            await Task.Delay(TimeSpan.FromSeconds(10));

            // --- 3. configure, com espera pela transcodificacao --------------
            if (etapa != null) etapa.Report("Publicando...");
            var publicada = await ConfigureFeedVideoAsync(
                uploadId, width, height, durationMs, options, etapa);
            foreach (var linha in publicada.AttemptLog) resultado.AttemptLog.Add(linha);

            resultado.StatusCode = publicada.StatusCode;
            resultado.Status = publicada.Status;
            resultado.Message = publicada.Message;
            resultado.MediaId = publicada.MediaId;
            resultado.MediaCode = publicada.MediaCode;
            return resultado;
        }

        private Task<IgPhotoUploadResult> UploadIgVideoAsync(
            string uploadId, StorageFile file, int width, int height, int durationMs)
        {
            return UploadIgVideoAsync(uploadId, file, width, height, durationMs, false);
        }

        // Rocka — voice: the same rupload_igvideo, as media type 11 with is_direct_voice, an m4a (AAC) file
        private async Task<IgPhotoUploadResult> UploadIgVideoAsync(
            string uploadId, StorageFile file, int width, int height, int durationMs, bool voice)
        {
            var basicas = await file.GetBasicPropertiesAsync();
            var tamanho = (long)basicas.Size;
            var entityName = uploadId + "_0_" + GenerateUploadEntitySuffix();

            var ruploadParams = new JsonObject();
            ruploadParams.SetNamedValue("media_type", JsonValue.CreateStringValue(voice ? "11" : "2"));
            if (voice)
            {
                ruploadParams.SetNamedValue("is_direct_voice", JsonValue.CreateStringValue("1"));
                ruploadParams.SetNamedValue("direct_v2", JsonValue.CreateStringValue("1"));
            }
            ruploadParams.SetNamedValue("upload_id", JsonValue.CreateStringValue(uploadId));
            ruploadParams.SetNamedValue("upload_media_width",
                JsonValue.CreateStringValue(width.ToString(CultureInfo.InvariantCulture)));
            ruploadParams.SetNamedValue("upload_media_height",
                JsonValue.CreateStringValue(height.ToString(CultureInfo.InvariantCulture)));
            ruploadParams.SetNamedValue("upload_media_duration_ms",
                JsonValue.CreateStringValue(durationMs.ToString(CultureInfo.InvariantCulture)));
            ruploadParams.SetNamedValue("xsharing_user_ids", JsonValue.CreateStringValue("[]"));
            ruploadParams.SetNamedValue("retry_context", JsonValue.CreateStringValue(
                "{\"num_step_auto_retry\":0,\"num_reupload\":0,\"num_step_manual_retry\":0}"));

            var request = CreateRequest(HttpMethod.Post,
                new Uri(ApiRoot, "rupload_igvideo/" + entityName));

            request.Headers.TryAppendWithoutValidation("X-Instagram-Rupload-Params",
                ruploadParams.Stringify());
            request.Headers.TryAppendWithoutValidation("X-Entity-Name", entityName);
            request.Headers.TryAppendWithoutValidation("X-Entity-Length",
                tamanho.ToString(CultureInfo.InvariantCulture));
            request.Headers.TryAppendWithoutValidation("X-Entity-Type", voice ? "audio/mp4" : "video/mp4");
            request.Headers.TryAppendWithoutValidation("Offset", "0");
            request.Headers.TryAppendWithoutValidation("X-FB-Video-Waterfall-ID",
                Guid.NewGuid().ToString());

            // Fluxo direto do arquivo: nada de IBuffer com o video inteiro.
            var stream = await file.OpenReadAsync();
            var content = new HttpStreamContent(stream);
            content.Headers.ContentType = new HttpMediaTypeHeaderValue(voice ? "audio/mp4" : "video/mp4");
            content.Headers.ContentLength = (ulong)tamanho;
            request.Content = content;

            using (request)
            using (stream)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);

                var result = new IgPhotoUploadResult
                {
                    StatusCode = (uint)response.StatusCode,
                    UploadId = uploadId,
                    ByteCount = (int)Math.Min(tamanho, int.MaxValue),
                    Width = width,
                    Height = height,
                    RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 500)
                };

                JsonObject root;
                if (JsonObject.TryParse(body ?? string.Empty, out root))
                {
                    result.Status = GetString(root, "status");
                    result.Message = GetString(root, "message");
                }
                else
                {
                    result.Message = "Resposta do rupload_igvideo nao e JSON.";
                }
                return result;
            }
        }

        /// <summary>
        /// `configure` do video. Diferente da foto em tres pontos: vai com
        /// `?video=1`, leva `length` e `clips_info`, e aceita "ainda nao" como
        /// resposta normal — que e o motivo do laco.
        /// </summary>
        private async Task<InstagramPublishResult> ConfigureFeedVideoAsync(
            string uploadId, int width, int height, int durationMs,
            FeedPublishOptions options, IProgress<string> etapa)
        {
            var resultado = new InstagramPublishResult();

            for (var tentativa = 1; tentativa <= VideoConfigureMaxAttempts; tentativa++)
            {
                var data = new Dictionary<string, object>
                {
                    ["upload_id"] = uploadId,
                    ["caption"] = options.Caption ?? string.Empty,
                    ["source_type"] = "4",
                    ["length"] = durationMs / 1000.0,
                    ["width"] = width,
                    ["height"] = height,
                    ["clips_info"] = new Dictionary<string, object>
                    {
                        ["clips_creation_entry_point"] = "feed",
                        ["audio_type"] = "original_sounds"
                    },
                    ["extra"] = new Dictionary<string, object>
                    {
                        ["source_width"] = width,
                        ["source_height"] = height
                    },
                    ["timezone_offset"] = GetTimezoneOffsetSeconds(),
                    ["device_id"] = _identity.AndroidId,
                    ["_uid"] = _userId ?? string.Empty,
                    ["_uuid"] = _identity.DeviceGuid,
                    ["_csrftoken"] = GetCookieValue("csrftoken")
                };

                ApplyPublishOptions(data, options);

                var raw = await SendSignedRawAsync("media/configure/?video=1", data,
                    "MediaCaptureFragment:media_capture:2:button::," +
                    "FollowersShareFragment:metadata_followers_share:3:button::");

                resultado.StatusCode = raw.StatusCode;
                resultado.MediaId = null;
                resultado.MediaCode = null;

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

                if (resultado.IsSuccess)
                {
                    resultado.AttemptLog.Add("media/configure?video=1: HTTP " + resultado.StatusCode +
                        " | OK na tentativa " + tentativa +
                        (string.IsNullOrWhiteSpace(resultado.MediaCode)
                            ? string.Empty : " | codigo: " + resultado.MediaCode));
                    return resultado;
                }

                // "Ainda nao terminei de transcodificar" nao e falha: e espera.
                if (!AindaTranscodificando(resultado, raw) || tentativa == VideoConfigureMaxAttempts)
                {
                    resultado.AttemptLog.Add("media/configure?video=1: HTTP " + resultado.StatusCode +
                        " | falhou na tentativa " + tentativa +
                        (string.IsNullOrWhiteSpace(resultado.Message)
                            ? string.Empty : " | " + resultado.Message) +
                        "\nResposta: " + Diagnostics.Redactor.SafePreview(raw.Body ?? string.Empty, 500));
                    return resultado;
                }

                var espera = 2000 + tentativa * 1000;
                resultado.AttemptLog.Add("media/configure?video=1: o servidor ainda esta processando o video (tentativa " +
                    tentativa + "), nova tentativa em " + (espera / 1000) + " s.");
                if (etapa != null)
                    etapa.Report("O Instagram esta processando o video (" + tentativa + "/" +
                                 VideoConfigureMaxAttempts + ")...");
                await Task.Delay(espera);
            }

            return resultado;
        }

        private static bool AindaTranscodificando(InstagramPublishResult resultado, RawResponse raw)
        {
            if (resultado.StatusCode == 202) return true;
            var texto = ((resultado.Message ?? string.Empty) + " " + (raw.Body ?? string.Empty)).ToLowerInvariant();
            return texto.Contains("transcode") || texto.Contains("not finished") || texto.Contains("media_not_found");
        }
    }
}

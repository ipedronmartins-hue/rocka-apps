using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage.Streams;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.55 — publicação de foto no Story.
    ///
    /// O envio de bytes continua no rupload_igphoto, mas a transformação do
    /// upload em Story usa media/configure_to_story/. O configure do Feed não
    /// pode ser reutilizado: ele cria uma publicação permanente e possui
    /// regras de proporção e campos diferentes.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        public async Task<InstagramPublishResult> PublishStoryPhotoAsync(
            IBuffer jpegBytes, int width, int height,
            bool closeFriendsOnly, bool disableComments)
        {
            EnsureAuthenticated();
            if (jpegBytes == null || jpegBytes.Length == 0)
                throw new ArgumentException("Imagem vazia.", nameof(jpegBytes));
            if (width <= 0 || height <= 0)
                throw new ArgumentException("Dimensões inválidas.", nameof(width));

            var result = new InstagramPublishResult();
            var upload = await UploadIgPhotoAsync(jpegBytes, width, height);
            result.AttemptLog.Add(upload.ToLogLine());
            if (!upload.IsSuccess)
            {
                result.StatusCode = upload.StatusCode;
                result.Status = upload.Status;
                result.Message = string.IsNullOrWhiteSpace(upload.Message)
                    ? "O upload da imagem do Story falhou."
                    : upload.Message;
                return result;
            }

            // O aplicativo Android separa o rupload do configure. A pequena
            // espera também dá tempo para o servidor indexar o upload antes de
            // receber o configure_to_story.
            await Task.Delay(TimeSpan.FromSeconds(1));

            var configured = await ConfigureStoryPhotoAsync(
                upload.UploadId, width, height, closeFriendsOnly, disableComments);
            foreach (var line in configured.AttemptLog) result.AttemptLog.Add(line);
            result.StatusCode = configured.StatusCode;
            result.Status = configured.Status;
            result.Message = configured.Message;
            result.MediaId = configured.MediaId;
            result.MediaCode = configured.MediaCode;
            return result;
        }

        private async Task<InstagramPublishResult> ConfigureStoryPhotoAsync(
            string uploadId, int width, int height,
            bool closeFriendsOnly, bool disableComments)
        {
            var result = new InstagramPublishResult();
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                .ToString(CultureInfo.InvariantCulture);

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

            // Estes nomes aparecem no fluxo Story do APK Android fornecido.
            // O corpo é mantido deliberadamente mínimo para facilitar o
            // diagnóstico da primeira instalação real no Lumia.
            var data = new Dictionary<string, object>
            {
                ["upload_id"] = uploadId,
                ["source_type"] = "4",
                ["configure_mode"] = "1",
                ["client_shared_at"] = now,
                ["client_timestamp"] = now,
                ["story_media_creation_date"] = now,
                ["camera_position"] = "unknown",
                ["original_media_type"] = "photo",
                ["filter_type"] = "0",
                ["edits"] = edits,
                ["extra"] = extra,
                ["audience"] = closeFriendsOnly ? "besties" : "default",
                ["disable_comments"] = disableComments ? "1" : "0",
                ["timezone_offset"] = GetTimezoneOffsetSeconds(),
                ["device_id"] = _identity.AndroidId,
                ["_uid"] = _userId ?? string.Empty,
                ["_uuid"] = _identity.DeviceGuid,
                ["_csrftoken"] = GetCookieValue("csrftoken")
            };

            var raw = await SendSignedRawAsync(
                "media/configure_to_story/", data,
                "MediaCaptureFragment:media_capture:2:button::," +
                "ReelShareFragment:reel_share:3:button::");
            result.StatusCode = raw.StatusCode;

            JsonObject root;
            if (JsonObject.TryParse(raw.Body ?? string.Empty, out root))
            {
                result.Status = GetString(root, "status");
                result.Message = GetString(root, "message");
                if (string.IsNullOrWhiteSpace(result.Message))
                    result.Message = GetString(root, "feedback_message");
                var media = GetObject(root, "media");
                if (media != null)
                {
                    result.MediaId = GetScalarString(media, "id", GetScalarString(media, "pk"));
                    result.MediaCode = GetString(media, "code");
                }
            }
            else
            {
                result.Message = "Resposta do configure_to_story não é JSON.";
            }

            result.AttemptLog.Add(
                "media/configure_to_story: HTTP " + result.StatusCode +
                " | " + (result.IsSuccess ? "OK" : "falhou") +
                " | audiência: " + (closeFriendsOnly ? "besties" : "default") +
                (string.IsNullOrWhiteSpace(result.Message) ? string.Empty : " | " + result.Message) +
                (result.IsSuccess ? string.Empty :
                    "\nResposta: " + Diagnostics.Redactor.SafePreview(raw.Body ?? string.Empty, 700)));
            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Web.Http;
using Insta10.ProtocolProbe.Direct;

namespace Insta10.ProtocolProbe.Protocol
{
    // Rocka — the conversation's other actions, as Instagram's own app sends them: react, unsend, reply quoting, video.
    public sealed partial class InstagramProbeClient
    {
        private Dictionary<string, string> DirectForm(string threadId)
        {
            var token = GenerateThreadingId();
            return new Dictionary<string, string>
            {
                ["action"] = "send_item",
                ["thread_ids"] = "[" + threadId + "]",
                ["client_context"] = token,
                ["offline_threading_id"] = token,
                ["mutation_token"] = token,
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["send_attribution"] = "direct_thread",
                ["is_shh_mode"] = "0"
            };
        }

        private async Task<InstagramDirectSendResult> PostDirectAsync(string path, Dictionary<string, string> data)
        {
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/" + path));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "DirectInboxFragment:direct_inbox:2:button::,DirectThreadFragment:direct_thread:3:button::");
            request.Content = new HttpFormUrlEncodedContent(data);
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseStoryDirectSendResult((uint)response.StatusCode, body);
            }
        }

        /// <summary>A text that answers one message (shown quoted above it, as in the app).</summary>
        public Task<InstagramDirectSendResult> SendDirectReplyAsync(string threadId, string text, string repliedItemId, string repliedClientContext)
        {
            EnsureAuthenticated();
            var data = DirectForm(threadId);
            data["text"] = text;
            data["replied_to_item_id"] = repliedItemId ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(repliedClientContext)) data["replied_to_client_context"] = repliedClientContext;
            data["replied_to_action_source"] = "swipe";
            return PostDirectAsync("direct_v2/threads/broadcast/text/", data);
        }

        /// <summary>An emoji under a message (or taken back with remove).</summary>
        public Task<InstagramDirectSendResult> ReactToDirectItemAsync(string threadId, string itemId, string emoji, bool remove)
        {
            EnsureAuthenticated();
            var data = DirectForm(threadId);
            data["item_type"] = "reaction";
            data["item_id"] = itemId;
            data["node_type"] = "item";
            data["reaction_type"] = "like";
            data["reaction_status"] = remove ? "deleted" : "created";
            data["emoji"] = emoji ?? "❤️";
            data["original_message_client_context"] = string.Empty;
            return PostDirectAsync("direct_v2/threads/broadcast/reaction/", data);
        }

        /// <summary>Takes back one of the owner's own messages, for everyone.</summary>
        public Task<InstagramDirectSendResult> UnsendDirectItemAsync(string threadId, string itemId, string clientContext = null)
        {
            EnsureAuthenticated();
            var data = new Dictionary<string, string> { ["_uuid"] = _identity.DeviceGuid, ["is_shh_mode"] = "0", ["original_message_client_context"] = clientContext ?? string.Empty };
            return PostDirectAsync("direct_v2/threads/" + Uri.EscapeDataString(threadId) + "/items/" + Uri.EscapeDataString(itemId) + "/delete/", data);
        }

        /// <summary>A voice message: the m4a through rupload_igvideo (type 11), then share_voice with its waveform (values 0..1,
        /// ten a second), tried again while Instagram is still processing the audio.</summary>
        public async Task<InstagramDirectSendResult> SendDirectVoiceAsync(string threadId, StorageFile audioFile, int durationMs, IList<double> waveform)
        {
            EnsureAuthenticated();
            var uploadId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            var up = await BeforePostAsync(UploadIgVideoAsync(uploadId, audioFile, 0, 0, durationMs, true));
            if (!up.IsSuccess) return new InstagramDirectSendResult { NotPosted = true, StatusCode = up.StatusCode, Message = string.IsNullOrWhiteSpace(up.Message) ? "O envio da nota de voz falhou." : up.Message };
            var wave = new JsonArray();
            foreach (var v in waveform ?? new List<double>()) wave.Add(JsonValue.CreateNumberValue(Math.Round(Math.Max(0, Math.Min(1, v)), 2)));
            InstagramDirectSendResult last = null;
            var form = DirectForm(threadId);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt == 0 ? 1 : 3));
                var data = new Dictionary<string, string>(form);
                data["upload_id"] = uploadId;
                data["waveform"] = wave.Stringify();
                data["waveform_sampling_frequency_hz"] = "10";
                data["content_type"] = "audio";
                last = await PostDirectAsync("direct_v2/threads/broadcast/share_voice/", data);
                if (last.IsSuccess) return last;
                string m = (last.Message ?? string.Empty).ToLowerInvariant();
                if (!(m.Contains("transcode") || m.Contains("not ready") || m.Contains("processing") || last.StatusCode == 202)) return last;
            }
            return last;
        }

        /// <summary>A video into a conversation: the file, its cover on the same upload id, then configure_video (tried again
        /// while Instagram is still transcoding).</summary>
        public async Task<InstagramDirectSendResult> SendDirectVideoAsync(string threadId, StorageFile videoFile, IBuffer coverBytes, int width, int height, int durationMs, IProgress<string> step = null)
        {
            EnsureAuthenticated();
            var uploadId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            if (step != null) step.Report("video");
            var video = await BeforePostAsync(UploadIgVideoAsync(uploadId, videoFile, width, height, durationMs));
            if (!video.IsSuccess) return new InstagramDirectSendResult { NotPosted = true, StatusCode = video.StatusCode, Message = string.IsNullOrWhiteSpace(video.Message) ? "O envio do vídeo falhou." : video.Message };
            if (step != null) step.Report("cover");
            var cover = await BeforePostAsync(UploadIgPhotoAsync(coverBytes, width, height, uploadId, "2"));
            if (!cover.IsSuccess) return new InstagramDirectSendResult { NotPosted = true, StatusCode = cover.StatusCode, Message = string.IsNullOrWhiteSpace(cover.Message) ? "O envio da capa falhou." : cover.Message };
            InstagramDirectSendResult last = null;
            var form = DirectForm(threadId);   // one token for every try: a try accepted late is never a second video
            for (int attempt = 0; attempt < 6; attempt++)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt == 0 ? 3 : 5));
                if (step != null) step.Report("configure");
                var data = new Dictionary<string, string>(form);
                data["upload_id"] = uploadId;
                data["video_result"] = string.Empty;
                data["content_type"] = "video";
                last = await PostDirectAsync("direct_v2/threads/broadcast/configure_video/", data);
                if (last.IsSuccess) return last;
                string m = (last.Message ?? string.Empty).ToLowerInvariant();
                if (!(m.Contains("transcode") || m.Contains("not ready") || m.Contains("processing") || last.StatusCode == 202)) return last;
            }
            return last;
        }
    }
}

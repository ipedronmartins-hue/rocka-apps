using Insta10.ProtocolProbe.Stories;
using Insta10.ProtocolProbe.Direct;
using Insta10.ProtocolProbe.Feed;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    public sealed partial class InstagramProbeClient
    {
        private const string StorySupportedCapabilities =
            "[{\"name\":\"SUPPORTED_SDK_VERSIONS\",\"value\":\"119.0,120.0,121.0,122.0,123.0,124.0,125.0,126.0,127.0,128.0,129.0,130.0,131.0,132.0,133.0,134.0,135.0,136.0,137.0,138.0,139.0,140.0,141.0,142.0\"}," +
            "{\"name\":\"FACE_TRACKER_VERSION\",\"value\":\"14\"}," +
            "{\"name\":\"COMPRESSION\",\"value\":\"ETC2_COMPRESSION\"}," +
            "{\"name\":\"gyroscope\",\"value\":\"gyroscope_enabled\"}]";


        public async Task<InstagramStoriesPage> GetStoriesTrayAsync()
        {
            EnsureAuthenticated();
            var form = new Dictionary<string, string>
            {
                ["supported_capabilities_new"] = StorySupportedCapabilities,
                ["reason"] = "cold_start",
                ["timezone_offset"] = GetTimezoneOffsetSeconds(),
                ["tray_session_id"] = _sessionId,
                ["request_id"] = Guid.NewGuid().ToString(),
                ["reel_tray_impressions"] = "{}",
                ["_uuid"] = _identity.DeviceGuid,
                ["_uid"] = _userId ?? string.Empty,
                ["_csrftoken"] = GetCookieValue("csrftoken")
            };
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/feed/reels_tray/"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "MainFeedFragment:feed_timeline:1:main_home::");
            request.Content = new HttpFormUrlEncodedContent(form);
            var primary = await SendStoriesTrayRequestAsync(request, "POST");

            if (primary.IsSuccess && primary.HasPayload) return primary;

            var fallbackUri = new Uri(ApiRoot,
                "api/v1/feed/reels_tray/?reason=cold_start&is_prefetch=false&timezone_offset=" +
                Uri.EscapeDataString(GetTimezoneOffsetSeconds()) +
                "&tray_session_id=" + Uri.EscapeDataString(_sessionId) +
                "&request_id=" + Uri.EscapeDataString(Guid.NewGuid().ToString()) +
                "&supported_capabilities_new=" + Uri.EscapeDataString(StorySupportedCapabilities));
            var fallbackRequest = CreateRequest(HttpMethod.Get, fallbackUri);
            fallbackRequest.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "MainFeedFragment:feed_timeline:1:main_home::");
            var fallback = await SendStoriesTrayRequestAsync(fallbackRequest, "GET fallback");
            if (fallback.IsSuccess && (fallback.HasPayload || !primary.IsSuccess)) return fallback;
            return primary;
        }

        public async Task<InstagramStoriesPage> GetUserStoriesAsync(string userId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID ausente.", nameof(userId));
            var escapedUserId = Uri.EscapeDataString(userId);
            var capabilityQuery = Uri.EscapeDataString(StorySupportedCapabilities);
            var uri = new Uri(ApiRoot, "api/v1/feed/user/" + escapedUserId +
                "/story/?supported_capabilities_new=" + capabilityQuery);
            var request = CreateRequest(HttpMethod.Get, uri);
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "MainFeedFragment:feed_timeline:1:main_home::,ReelViewerFragment:reel_viewer:2:button::");
            var primary = await SendSingleReelRequestAsync(request, "GET story");
            if (primary.IsSuccess && primary.HasPayload) return primary;

            var fallbackUri = new Uri(ApiRoot, "api/v1/feed/user/" + escapedUserId +
                "/reel_media/?supported_capabilities_new=" + capabilityQuery);
            var fallbackRequest = CreateRequest(HttpMethod.Get, fallbackUri);
            fallbackRequest.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", "MainFeedFragment:feed_timeline:1:main_home::,ReelViewerFragment:reel_viewer:2:button::");
            var fallback = await SendSingleReelRequestAsync(fallbackRequest, "GET reel_media fallback");
            if (fallback.IsSuccess && (fallback.HasPayload || !primary.IsSuccess)) return fallback;
            return primary;
        }

        // Fase 5.44 — curtida de Story. Mantemos update otimista na UI;
        // este metodo apenas confirma/reverte no servidor.
        public async Task<InstagramActionResult> SetStoryLikeAsync(InstagramStoryItem item, bool like)
        {
            EnsureAuthenticated();
            if (item == null || string.IsNullOrWhiteSpace(item.Id))
                throw new ArgumentException("Story sem media_id.", nameof(item));

            var endpoint = "story_interactions/" + (like ? "send_story_like" : "unsend_story_like") + "/";
            var form = new Dictionary<string, string>
            {
                ["media_id"] = item.Id,
                ["tray_session_id"] = _sessionId,
                ["container_module"] = "reel_feed_timeline",
                ["_uuid"] = _identity.DeviceGuid,
                ["_uid"] = _userId ?? string.Empty,
                ["_csrftoken"] = GetCookieValue("csrftoken")
            };
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/" + endpoint));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "MainFeedFragment:feed_timeline:1:main_home::,ReelViewerFragment:reel_viewer:2:button::");
            request.Content = new HttpFormUrlEncodedContent(form);
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                var primary = ParseActionResponse((uint)response.StatusCode, body);
                if (primary.IsSuccess) return primary;
            }

            // Algumas geracoes do endpoint movel ainda aceitam o envelope
            // signed_body. Fallback mantido para contas/servidores antigos.
            var signed = ActionData(new Dictionary<string, object>
            {
                ["media_id"] = item.Id,
                ["tray_session_id"] = _sessionId,
                ["container_module"] = "reel_feed_timeline"
            });
            return await SendSignedActionAsync(endpoint, signed);
        }

        // Compartilhar um Story para uma thread do Direct. Este endpoint usa
        // formulario simples, igual aos broadcasts de texto do Direct.
        public async Task<InstagramDirectSendResult> ShareStoryToThreadAsync(
            InstagramStoryItem item, string threadId)
        {
            EnsureAuthenticated();
            if (item == null || string.IsNullOrWhiteSpace(item.Id))
                throw new ArgumentException("Story sem media_id.", nameof(item));
            if (string.IsNullOrWhiteSpace(threadId))
                throw new ArgumentException("Thread ID ausente.", nameof(threadId));

            var token = GenerateThreadingId();
            var reelId = string.IsNullOrWhiteSpace(item.Pk)
                ? (item.Id.Contains("_") ? item.Id.Split('_')[0] : item.Id)
                : item.Pk;
            var data = new Dictionary<string, string>
            {
                ["action"] = "send_item",
                ["thread_ids"] = "[" + threadId + "]",
                ["is_shh_mode"] = "0",
                ["send_attribution"] = "reel_feed_timeline",
                ["client_context"] = token,
                ["mutation_token"] = token,
                ["offline_threading_id"] = token,
                ["nav_chain"] = "1qT:feed_timeline:1,ReelViewerFragment:reel_feed_timeline:4,DirectShareSheetFragment:direct_reshare_sheet:5",
                ["reel_id"] = reelId ?? string.Empty,
                ["containermodule"] = "reel_feed_timeline",
                ["story_media_id"] = item.Id,
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId
            };

            var request = CreateRequest(HttpMethod.Post,
                new Uri(ApiRoot, "api/v1/direct_v2/threads/broadcast/story_share/"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", data["nav_chain"]);
            request.Content = new HttpFormUrlEncodedContent(data);
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseStoryDirectSendResult((uint)response.StatusCode, body);
            }
        }

        // A reply to someone's story (text, or a single emoji for a quick reaction): it lands in the Direct conversation with the
        // story's owner, quoted under the story, as the official app's reply box does. reel_share endpoint, plain form.
        public async Task<InstagramDirectSendResult> ReplyToStoryAsync(InstagramStoryItem item, string ownerUserId, string text)
        {
            EnsureAuthenticated();
            if (item == null || string.IsNullOrWhiteSpace(item.Id))
                throw new ArgumentException("Story sem media_id.", nameof(item));
            if (string.IsNullOrWhiteSpace(ownerUserId))
                throw new ArgumentException("Dono do story ausente.", nameof(ownerUserId));
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Resposta vazia.", nameof(text));

            var token = GenerateThreadingId();
            var data = new Dictionary<string, string>
            {
                ["action"] = "send_item",
                ["recipient_users"] = "[[" + ownerUserId + "]]",
                ["text"] = text,
                ["media_id"] = item.Id,
                ["reel_id"] = ownerUserId,
                ["entry"] = "reel",
                ["is_shh_mode"] = "0",
                ["client_context"] = token,
                ["mutation_token"] = token,
                ["offline_threading_id"] = token,
                ["containermodule"] = "reel_feed_timeline",
                ["nav_chain"] = "1qT:feed_timeline:1,ReelViewerFragment:reel_feed_timeline:4",
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId
            };

            var request = CreateRequest(HttpMethod.Post,
                new Uri(ApiRoot, "api/v1/direct_v2/threads/broadcast/reel_share/"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", data["nav_chain"]);
            request.Content = new HttpFormUrlEncodedContent(data);
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseStoryDirectSendResult((uint)response.StatusCode, body);
            }
        }

        private InstagramDirectSendResult ParseStoryDirectSendResult(uint statusCode, string body)
        {
            var result = new InstagramDirectSendResult { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                result.Message = "Resposta do compartilhamento não é JSON.";
                return result;
            }
            result.Status = GetString(root, "status");
            result.Message = GetString(root, "message");
            var payload = GetObject(root, "payload");
            if (payload != null)
            {
                result.ItemId = GetScalarString(payload, "item_id");
                var timestamp = GetDouble(payload, "timestamp");
                if (timestamp > 0)
                    result.Timestamp = DateTimeOffset.FromUnixTimeMilliseconds((long)(timestamp / 1000));
            }
            return result;
        }

        private async Task<InstagramStoriesPage> SendStoriesTrayRequestAsync(
            HttpRequestMessage request,
            string requestMode)
        {
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                var page = ParseStoriesTray((uint)response.StatusCode, body);
                page.RequestMode = requestMode;
                return page;
            }
        }

        private async Task<InstagramStoriesPage> SendSingleReelRequestAsync(
            HttpRequestMessage request,
            string requestMode)
        {
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                var page = ParseSingleReel((uint)response.StatusCode, body);
                page.RequestMode = requestMode;
                return page;
            }
        }

        private InstagramStoriesPage ParseStoriesTray(uint statusCode, string body)
        {
            var page = new InstagramStoriesPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta de Stories não é JSON.";
                return page;
            }
            page.Message = GetString(root, "message");
            page.ErrorType = GetString(root, "error_type");
            page.Status = GetString(root, "status");
            if (!root.ContainsKey("tray") || root["tray"].ValueType != JsonValueType.Array) return page;
            page.HasPayload = true;
            foreach (var value in root["tray"].GetArray())
            {
                if (value.ValueType != JsonValueType.Object) continue;
                page.RawTrayCount++;

                // =========================================================
                // Fase 5.74 — bandeja RECOMENDADA nao e Stories seu.
                //
                // O endpoint devolve, junto com quem a pessoa segue, perfis
                // que o algoritmo sugere. Numa conta que nao segue ninguem a
                // bandeja vinha inteira de sugestao: 12 rostos de gente
                // desconhecida no topo da tela inicial, sem nada que dissesse
                // de onde vieram.
                //
                // O cliente web, na mesma conta, nao chega a PEDIR a bandeja:
                // a captura tem zero requisicoes de Stories. O oficial nao
                // mostra isso, e nos passamos a nao mostrar tambem.
                //
                // O filtro e por `is_recommended`, o campo que o proprio
                // aplicativo oficial usa para marcar essas bandejas.
                // =========================================================
                var bruto = value.GetObject();
                if (GetBool(bruto, "is_recommended"))
                {
                    page.RecommendedTrayCount++;
                    continue;
                }

                var tray = ParseStoryTray(bruto);
                if (tray == null) continue;
                page.ParsedItemCount += tray.Items.Count;
                if (tray.Items.Count > 0 || !string.IsNullOrWhiteSpace(tray.UserId))
                    page.Trays.Add(tray);
            }
            return page;
        }

        private InstagramStoriesPage ParseSingleReel(uint statusCode, string body)
        {
            var page = new InstagramStoriesPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta do Story não é JSON.";
                return page;
            }
            page.Message = GetString(root, "message");
            page.ErrorType = GetString(root, "error_type");
            page.Status = GetString(root, "status");
            var reel = GetObject(root, "reel");
            if (reel == null && root.ContainsKey("items") && root["items"].ValueType == JsonValueType.Array)
                reel = root;
            if (reel == null)
            {
                var reels = GetObject(root, "reels");
                if (reels != null)
                {
                    foreach (var pair in reels)
                    {
                        if (pair.Value.ValueType != JsonValueType.Object) continue;
                        reel = pair.Value.GetObject();
                        break;
                    }
                }
            }
            page.HasPayload = reel != null;
            var tray = ParseStoryTray(reel);
            if (tray != null)
            {
                page.RawTrayCount = 1;
                page.ParsedItemCount = tray.Items.Count;
                if (tray.Items.Count > 0 || !string.IsNullOrWhiteSpace(tray.UserId))
                    page.Trays.Add(tray);
            }
            return page;
        }

        /// <summary>
        /// Fase 5.109 - o viewer segue esta conta?
        ///
        /// `friendship_status.following` e o campo; algumas respostas trazem
        /// `following` solto no proprio usuario. Sem nenhum dos dois, devolve
        /// `true` de proposito: a duvida nao pode virar um selo de sugestao
        /// em cima de quem a pessoa ja segue.
        /// </summary>
        private static bool LerSegue(JsonObject user)
        {
            if (user == null) return true;
            var amizade = GetObject(user, "friendship_status");
            if (amizade != null && amizade.ContainsKey("following")) return GetBool(amizade, "following");
            if (user.ContainsKey("following")) return GetBool(user, "following");
            return true;
        }

        private InstagramStoryTray ParseStoryTray(JsonObject reel)
        {
            if (reel == null) return null;
            var user = GetObject(reel, "user") ?? GetObject(reel, "owner");
            if (user == null && reel.ContainsKey("items") && reel["items"].ValueType == JsonValueType.Array)
            {
                foreach (var itemValue in reel["items"].GetArray())
                {
                    if (itemValue.ValueType != JsonValueType.Object) continue;
                    user = GetObject(itemValue.GetObject(), "user");
                    if (user != null) break;
                }
            }
            if (user == null && reel.ContainsKey("reel_type") && reel.ContainsKey("id")) user = new JsonObject();
            var tray = new InstagramStoryTray
            {
                UserId = GetScalarString(user, "pk", GetScalarString(user, "id", GetScalarString(reel, "id"))),
                Username = GetString(user, "username"),
                FullName = GetString(user, "full_name"),
                ProfileImageUrl = GetString(user, "profile_pic_url"),
                IsVerified = GetBool(user, "is_verified"),
                HasUnseen = GetLong(reel, "latest_reel_media") > GetLong(reel, "seen"),
                // Fase 5.109 - `friendship_status` diz se a conta e sugestao.
                // Ausente o campo, assume que segue: nao marcar ninguem e
                // melhor do que marcar quem ja e seguido.
                ViewerSegue = LerSegue(user)
            };
            if (string.IsNullOrWhiteSpace(tray.Username)) tray.Username = "story";
            if (reel.ContainsKey("items") && reel["items"].ValueType == JsonValueType.Array)
            {
                foreach (var value in reel["items"].GetArray())
                {
                    if (value.ValueType != JsonValueType.Object) continue;
                    var item = ParseStoryItem(value.GetObject());
                    if (item != null) tray.Items.Add(item);
                }
            }
            return tray;
        }

        private InstagramStoryItem ParseStoryItem(JsonObject media)
        {
            if (media == null) return null;
            var id = GetScalarString(media, "id");
            var pk = GetScalarString(media, "pk");
            if (string.IsNullOrWhiteSpace(pk) && !string.IsNullOrWhiteSpace(id))
                pk = id.Contains("_") ? id.Split('_')[0] : id;
            var image = ExtractImageUrl(media);
            var video = ExtractVideoUrl(media);
            if (string.IsNullOrWhiteSpace(image) && string.IsNullOrWhiteSpace(video)) return null;
            var sponsored = IsStorySponsored(media);
            string ctaText;
            string ctaUrl;
            ExtractStoryCta(media, out ctaText, out ctaUrl);
            return new InstagramStoryItem
            {
                Id = id,
                Pk = pk,
                MediaType = GetInt(media, "media_type"),
                ImageUrl = image,
                VideoUrl = video,
                TakenAt = UnixToDate(GetLong(media, "taken_at")),
                ExpiringAtUnix = GetInt(media, "expiring_at"),
                HasAudio = GetBool(media, "has_audio"),
                HasLiked = GetBool(media, "has_liked") || GetBool(media, "has_viewer_liked"),
                RepliesDisabled = GetBool(media, "replies_disabled") || IsExplicitFalse(media, "can_reply"),
                CommentsDisabled = GetBool(media, "comments_disabled") ||
                                   GetBool(media, "story_comments_disabled") ||
                                   IsExplicitFalse(media, "can_comment"),
                IsSponsored = sponsored,
                AttributionText = sponsored ? "Patrocinado" : ExtractStoryAttribution(media),
                CtaText = ctaText,
                CtaUrl = ctaUrl
            };
        }


        private static bool IsExplicitFalse(JsonObject obj, string key)
        {
            if (obj == null || string.IsNullOrWhiteSpace(key) || !obj.ContainsKey(key)) return false;
            var value = obj[key];
            if (value == null) return false;
            if (value.ValueType == JsonValueType.Boolean) return !value.GetBoolean();
            if (value.ValueType == JsonValueType.Number) return Math.Abs(value.GetNumber()) < 0.5;
            if (value.ValueType == JsonValueType.String)
            {
                var text = value.GetString();
                return string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) || text == "0";
            }
            return false;
        }

        private static bool IsStorySponsored(JsonObject media)
        {
            if (media == null) return false;
            return GetBool(media, "is_ad") || GetBool(media, "is_paid_partnership") ||
                   media.ContainsKey("ad_id") || media.ContainsKey("injected") ||
                   media.ContainsKey("sponsor_tags");
        }

        private static string ExtractStoryAttribution(JsonObject media)
        {
            if (media == null) return string.Empty;
            var music = GetObject(media, "music_metadata");
            if (music == null) return string.Empty;

            var title = GetString(music, "song_name");
            var artist = GetString(music, "artist_name");
            var info = GetObject(music, "music_info");
            var asset = info == null ? null : GetObject(info, "music_asset_info");
            if (asset != null)
            {
                if (string.IsNullOrWhiteSpace(title)) title = GetString(asset, "title");
                if (string.IsNullOrWhiteSpace(title)) title = GetString(asset, "song_name");
                if (string.IsNullOrWhiteSpace(artist)) artist = GetString(asset, "display_artist");
                if (string.IsNullOrWhiteSpace(artist)) artist = GetString(asset, "artist_name");
            }
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(artist)) return string.Empty;
            if (string.IsNullOrWhiteSpace(artist)) return "♫ " + title;
            if (string.IsNullOrWhiteSpace(title)) return "♫ " + artist;
            return "♫ " + title + " · " + artist;
        }

        private static void ExtractStoryCta(JsonObject media, out string text, out string url)
        {
            text = string.Empty;
            url = string.Empty;
            if (media == null) return;
            var keys = new[] { "story_cta", "link", "link_sticker", "story_link_stickers" };
            foreach (var key in keys)
            {
                if (!media.ContainsKey(key)) continue;
                FindStoryLink(media[key], 0, ref text, ref url);
                if (!string.IsNullOrWhiteSpace(url)) break;
            }
            if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(url))
                text = "Ver detalhes";
        }

        private static void FindStoryLink(IJsonValue value, int depth, ref string text, ref string url)
        {
            if (value == null || depth > 5 || !string.IsNullOrWhiteSpace(url)) return;
            if (value.ValueType == JsonValueType.Object)
            {
                var obj = value.GetObject();
                var titleKeys = new[] { "call_to_action_title", "link_title", "title", "display_url" };
                foreach (var key in titleKeys)
                {
                    if (!string.IsNullOrWhiteSpace(text)) break;
                    var candidate = GetString(obj, key);
                    if (!string.IsNullOrWhiteSpace(candidate)) text = candidate;
                }
                var urlKeys = new[] { "web_uri", "webUri", "url", "link_url", "deeplink_uri" };
                foreach (var key in urlKeys)
                {
                    var candidate = GetString(obj, key);
                    Uri parsed;
                    if (!string.IsNullOrWhiteSpace(candidate) && Uri.TryCreate(candidate, UriKind.Absolute, out parsed) &&
                        (parsed.Scheme == "https" || parsed.Scheme == "http"))
                    {
                        url = candidate;
                        return;
                    }
                }
                foreach (var pair in obj)
                    FindStoryLink(pair.Value, depth + 1, ref text, ref url);
                return;
            }
            if (value.ValueType == JsonValueType.Array)
            {
                foreach (var child in value.GetArray())
                    FindStoryLink(child, depth + 1, ref text, ref url);
            }
        }
    }
}

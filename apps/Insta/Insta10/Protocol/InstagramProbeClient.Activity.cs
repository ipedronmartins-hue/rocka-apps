using Insta10.ProtocolProbe.Activity;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.50 — aba Notificações/Atividade completa.
    ///
    /// O endpoint continua sendo `news/inbox/`, mas o envelope variou bastante
    /// entre builds do Instagram. Por isso o parser lê todos os buckets conhecidos,
    /// preserva o texto vindo do servidor e extrai somente metadados acionáveis:
    /// perfil, mídia, solicitação para seguir e estado de relacionamento.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        public async Task<InstagramActivityPage> GetActivityInboxAsync(bool markAsSeen = false, string maxId = null)
        {
            EnsureAuthenticated();

            var query = new List<string>
            {
                "mark_as_seen=" + (markAsSeen ? "true" : "false")
            };
            if (!string.IsNullOrWhiteSpace(maxId))
                query.Add("max_id=" + Uri.EscapeDataString(maxId));

            var uri = new Uri(ApiRoot, "api/v1/news/inbox/?" + string.Join("&", query));
            var request = CreateRequest(HttpMethod.Get, uri);
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "MainFeedFragment:feed_timeline:1:main_home::,NewsfeedYouFragment:newsfeed_you:2:button::");

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseActivityResponse((uint)response.StatusCode, body);
            }
        }

        private InstagramActivityPage ParseActivityResponse(uint statusCode, string body)
        {
            var page = new InstagramActivityPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta da atividade não é JSON.";
                return page;
            }

            page.Status = GetString(root, "status");
            page.Message = GetString(root, "message");
            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.RootKeys.Contains(pair.Key)) page.RootKeys.Add(pair.Key);
            }

            // Ordem do app: prioridade/solicitações antes do restante.
            page.NewCount = AppendActivityStories(root, "priority_stories", true, page) +
                            AppendActivityStories(root, "friend_request_stories", true, page) +
                            AppendActivityStories(root, "new_stories", true, page);
            page.OldCount = AppendActivityStories(root, "old_stories", false, page);

            // Alguns builds mais recentes usam um bucket genérico `stories`.
            if (page.Items.Count == 0)
                page.OldCount += AppendActivityStories(root, "stories", false, page);

            // Sugestões podem vir fora dos stories. Só exibimos se houver dados
            // mínimos; não inventamos texto nem fazemos request extra.
            AppendSuggestedUsers(root, page);

            var counts = GetObject(root, "counts");
            if (counts != null)
            {
                var total = 0;
                foreach (var pair in counts)
                {
                    if (pair.Value == null || pair.Value.ValueType != JsonValueType.Number) continue;
                    var value = (int)pair.Value.GetNumber();
                    if (value > 0) total += value;
                    if (string.Equals(pair.Key, "requests", StringComparison.OrdinalIgnoreCase) && value > 0)
                        page.FriendRequestCount = value;
                }
                page.BadgeCount = total;
            }

            if (page.BadgeCount == 0)
            {
                var badging = GetObject(root, "badging_info") ?? GetObject(root, "unaggregated_badging_info");
                if (badging != null)
                {
                    var count = GetInt(badging, "count");
                    if (count > 0) page.BadgeCount = count;
                }
            }
            if (page.BadgeCount == 0) page.BadgeCount = page.NewCount;

            // Paginação mudou de nome algumas vezes. Guardamos o primeiro cursor
            // conhecido e simplesmente escondemos "Carregar mais" quando ele não existe.
            page.NextMaxId = GetString(root, "next_max_id");
            if (string.IsNullOrWhiteSpace(page.NextMaxId)) page.NextMaxId = GetString(root, "max_id");
            var pagination = GetObject(root, "pagination");
            if (pagination != null && string.IsNullOrWhiteSpace(page.NextMaxId))
            {
                page.NextMaxId = GetString(pagination, "next_max_id");
                if (string.IsNullOrWhiteSpace(page.NextMaxId)) page.NextMaxId = GetString(pagination, "max_id");
            }

            if (page.FriendRequestCount == 0)
            {
                var requests = 0;
                foreach (var item in page.Items)
                    if (item != null && item.IsFollowRequest) requests++;
                page.FriendRequestCount = requests;
            }

            if (page.Items.Count == 0 && page.IsSuccess)
                page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 900);

            return page;
        }

        private static string CleanActivityText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var cleaned = text.Replace("**", string.Empty);
            return cleaned.Replace("\n", " ").Trim();
        }

        private static string Lower(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToLowerInvariant();
        }

        private static bool LooksLikeFollowEvent(string rawType, string text)
        {
            var type = Lower(rawType);
            if (type.Contains("follow") || type.Contains("friendship")) return true;
            var body = Lower(text);
            return body.Contains("followed you") || body.Contains("started following") ||
                   body.Contains("começou a seguir") || body.Contains("comecou a seguir") ||
                   body.Contains("seguiu você") || body.Contains("seguiu voce");
        }

        private int AppendActivityStories(JsonObject root, string key, bool isNew, InstagramActivityPage page)
        {
            if (!root.ContainsKey(key) || root[key].ValueType != JsonValueType.Array) return 0;

            var added = 0;
            foreach (var value in root[key].GetArray())
            {
                page.RawItemCount++;
                if (value.ValueType != JsonValueType.Object) { page.DroppedCount++; continue; }
                var story = value.GetObject();
                var args = GetObject(story, "args");
                if (args == null) { page.DroppedCount++; continue; }

                var text = GetString(args, "text");
                if (string.IsNullOrWhiteSpace(text)) text = GetString(args, "rich_text");
                if (string.IsNullOrWhiteSpace(text)) text = GetString(args, "title");
                if (string.IsNullOrWhiteSpace(text)) text = GetString(story, "text");
                if (string.IsNullOrWhiteSpace(text)) { page.DroppedCount++; continue; }
                text = CleanActivityText(text);

                var rawType = GetString(story, "type");
                if (string.IsNullOrWhiteSpace(rawType)) rawType = GetString(args, "type");
                if (string.IsNullOrWhiteSpace(rawType)) rawType = GetString(story, "story_type");

                var item = new InstagramActivityItem
                {
                    Id = GetScalarString(story, "pk"),
                    Text = text,
                    IsNew = isNew,
                    ProfileId = GetScalarString(args, "profile_id"),
                    Username = GetString(args, "username"),
                    FullName = GetString(args, "full_name"),
                    ProfileImageUrl = GetString(args, "profile_image"),
                    MediaId = GetScalarString(args, "media_id"),
                    ActionUrl = GetString(args, "action_url"),
                    RawType = rawType,
                    SourceBucket = key
                };

                if (string.IsNullOrWhiteSpace(item.ProfileId))
                    item.ProfileId = GetScalarString(args, "user_id");
                if (string.IsNullOrWhiteSpace(item.ProfileImageUrl))
                    item.ProfileImageUrl = GetString(args, "profile_pic_url");
                if (string.IsNullOrWhiteSpace(item.ActionUrl))
                    item.ActionUrl = GetString(args, "destination");

                var timestamp = GetDouble(args, "timestamp");
                if (timestamp <= 0) timestamp = GetDouble(story, "timestamp");
                if (timestamp > 1000000000000d) timestamp /= 1000d; // ms -> s
                if (timestamp > 0)
                    item.Timestamp = DateTimeOffset.FromUnixTimeSeconds((long)timestamp);

                JsonObject firstMedia = null;
                if (args.ContainsKey("media") && args["media"].ValueType == JsonValueType.Array)
                {
                    foreach (var media in args["media"].GetArray())
                    {
                        if (media.ValueType != JsonValueType.Object) continue;
                        firstMedia = media.GetObject();
                        item.MediaThumbnailUrl = GetString(firstMedia, "image");
                        if (string.IsNullOrWhiteSpace(item.MediaThumbnailUrl))
                            item.MediaThumbnailUrl = GetString(firstMedia, "thumbnail_url");
                        if (string.IsNullOrWhiteSpace(item.MediaId))
                        {
                            item.MediaId = GetScalarString(firstMedia, "id");
                            if (string.IsNullOrWhiteSpace(item.MediaId))
                                item.MediaId = GetScalarString(firstMedia, "pk");
                        }
                        break;
                    }
                }

                // Em outros envelopes a miniatura é um objeto, não array.
                if (string.IsNullOrWhiteSpace(item.MediaThumbnailUrl))
                {
                    var mediaObj = GetObject(args, "media");
                    if (mediaObj != null)
                    {
                        item.MediaThumbnailUrl = GetString(mediaObj, "image");
                        if (string.IsNullOrWhiteSpace(item.MediaThumbnailUrl))
                            item.MediaThumbnailUrl = GetString(mediaObj, "thumbnail_url");
                        if (string.IsNullOrWhiteSpace(item.MediaId))
                            item.MediaId = GetScalarString(mediaObj, "id", GetScalarString(mediaObj, "pk"));
                    }
                }

                var typeLower = Lower(rawType);
                item.IsFollowRequest = string.Equals(key, "friend_request_stories", StringComparison.OrdinalIgnoreCase) ||
                                       typeLower.Contains("follow_request") || typeLower.Contains("friend_request");

                var friendship = GetObject(args, "friendship_status") ?? GetObject(story, "friendship_status");
                if (friendship != null)
                    item.IsFollowing = GetBool(friendship, "following") || GetBool(friendship, "outgoing_request");
                else
                    item.IsFollowing = GetBool(args, "following") || GetBool(story, "following");

                item.CanFollow = !item.IsFollowRequest && !string.IsNullOrWhiteSpace(item.ProfileId) &&
                                 LooksLikeFollowEvent(rawType, text);

                page.Items.Add(item);
                added++;
            }
            return added;
        }

        private void AppendSuggestedUsers(JsonObject root, InstagramActivityPage page)
        {
            JsonArray users = null;
            var keys = new[] { "suggested_users", "suggestions", "recommended_users" };
            foreach (var key in keys)
            {
                if (!root.ContainsKey(key) || root[key].ValueType != JsonValueType.Array) continue;
                users = root[key].GetArray();
                break;
            }
            if (users == null) return;

            foreach (var value in users)
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var user = value.GetObject();
                var id = GetScalarString(user, "pk", GetScalarString(user, "id"));
                if (string.IsNullOrWhiteSpace(id)) continue;
                var username = GetString(user, "username");
                var fullName = GetString(user, "full_name");
                var label = !string.IsNullOrWhiteSpace(fullName) ? fullName : username;
                page.Items.Add(new InstagramActivityItem
                {
                    Id = "suggestion_" + id,
                    ProfileId = id,
                    Username = username,
                    FullName = fullName,
                    ProfileImageUrl = GetString(user, "profile_pic_url"),
                    Text = string.IsNullOrWhiteSpace(label) ? "Sugestão para você" : label + " — sugestão para você",
                    RawType = "suggested_user",
                    SourceBucket = "suggested_users",
                    IsSuggestion = true,
                    CanFollow = true,
                    IsFollowing = GetBool(user, "following") || GetBool(user, "outgoing_request"),
                    Timestamp = DateTimeOffset.MinValue
                });
            }
        }
    }
}

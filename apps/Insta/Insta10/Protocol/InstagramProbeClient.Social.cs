using Insta10.ProtocolProbe.Discovery;
using Insta10.ProtocolProbe.Stories;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 4.5 — acoes que ja tinham botao na interface da 4.3 mas nao faziam nada:
    /// seguir/deixar de seguir, marcar Story como visto, sair de verdade e editar
    /// perfil. Todas seguem o mesmo transporte ja validado no Lumia desde a 4.2.1:
    /// POST com `signed_body` e os campos de sessao (_uid, _uuid, _csrftoken).
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        // -----------------------------------------------------------------
        // Seguir / deixar de seguir
        // -----------------------------------------------------------------
        public async Task<InstagramFriendshipResult> SetFollowAsync(string userId, bool follow)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException("User ID ausente.", nameof(userId));
            if (string.Equals(userId, _userId, StringComparison.Ordinal))
                throw new InvalidOperationException("Não é possível seguir a própria conta.");

            var data = ActionData(new Dictionary<string, object>
            {
                ["user_id"] = userId,
                ["radio_type"] = "wifi-none",
                ["device_id"] = _identity.AndroidId,
                ["nav_chain"] = "ProfileMediaTabFragment:profile:1:button::",
                ["container_module"] = "profile"
            });

            var endpoint = "friendships/" + (follow ? "create" : "destroy") + "/" +
                           Uri.EscapeDataString(userId) + "/";
            var raw = await SendSignedRawAsync(endpoint, data, "ProfileMediaTabFragment:profile:1:button::");
            return ParseFriendship(raw.StatusCode, raw.Body, follow);
        }

        /// <summary>
        /// Fase 5.7 — bloquear um usuario. Usado na barra de decisao de um pedido
        /// de contato, onde o aplicativo oficial oferece Bloquear / Excluir /
        /// Aceitar. E acao destrutiva: a interface confirma antes de chamar.
        /// </summary>
        /// <summary>
        /// Fase 5.50 — aceitar ou excluir uma solicitação para seguir diretamente
        /// pela aba Notificações. Os endpoints approve/ignore são os mesmos usados
        /// pelo fluxo de solicitações do aplicativo Android.
        /// </summary>
        public async Task<InstagramActionResultLite> RespondFollowRequestAsync(string userId, bool approve)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException("User ID ausente.", nameof(userId));

            var data = ActionData(new Dictionary<string, object>
            {
                ["user_id"] = userId,
                ["radio_type"] = "wifi-none",
                ["device_id"] = _identity.AndroidId,
                ["container_module"] = "newsfeed_you"
            });

            var endpoint = "friendships/" + (approve ? "approve" : "ignore") + "/" +
                           Uri.EscapeDataString(userId) + "/";
            var raw = await SendSignedRawAsync(endpoint, data,
                "NewsfeedYouFragment:newsfeed_you:2:button::");
            return ParseLite(raw.StatusCode, raw.Body);
        }

        public async Task<InstagramActionResultLite> BlockUserAsync(string userId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException("User ID ausente.", nameof(userId));

            var data = ActionData(new Dictionary<string, object>
            {
                ["user_id"] = userId,
                ["container_module"] = "direct_thread",
                ["surface"] = "direct_thread"
            });
            var raw = await SendSignedRawAsync(
                "friendships/block/" + Uri.EscapeDataString(userId) + "/",
                data, "DirectThreadFragment:direct_thread:3:button::");
            return ParseLite(raw.StatusCode, raw.Body);
        }

        // -----------------------------------------------------------------
        // Marcar Story como visto
        //
        // Sem esta chamada o anel colorido nunca "acinzenta" do lado do servidor:
        // o proprio dono do Story nao ve a visualizacao, e na proxima abertura do
        // aplicativo a bandeja volta marcada como nao vista. A chave de cada reel e
        // o id completo da midia (pk_userId) e o valor e "<taken_at>_<visto_em>",
        // ambos em segundos Unix.
        // -----------------------------------------------------------------
        public async Task<InstagramActionResultLite> MarkStoriesSeenAsync(IEnumerable<InstagramStoryItem> items)
        {
            EnsureAuthenticated();
            if (items == null) throw new ArgumentNullException(nameof(items));

            var reels = new JsonObject();
            var seenAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var counted = 0;
            foreach (var item in items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Id)) continue;
                var takenAt = item.TakenAt == DateTimeOffset.MinValue
                    ? seenAt
                    : item.TakenAt.ToUnixTimeSeconds();
                // o servidor recusa marcacoes "vistas antes de existirem"
                var effectiveSeen = seenAt < takenAt ? takenAt : seenAt;

                var pair = new JsonArray();
                pair.Add(JsonValue.CreateStringValue(
                    takenAt.ToString(CultureInfo.InvariantCulture) + "_" +
                    effectiveSeen.ToString(CultureInfo.InvariantCulture)));
                reels[item.Id] = pair;
                counted++;
            }

            if (counted == 0)
                return new InstagramActionResultLite { StatusCode = 0, Status = "skipped", Message = "Nenhum Story elegível." };

            var payload = new JsonObject
            {
                ["container_module"] = JsonValue.CreateStringValue("feed_timeline"),
                ["live_vods_skipped"] = new JsonObject(),
                ["nuxes_skipped"] = new JsonObject(),
                ["nuxes"] = new JsonObject(),
                ["reels"] = reels,
                ["live_vods"] = new JsonObject(),
                ["reel_media_skipped"] = new JsonObject(),
                ["_uuid"] = JsonValue.CreateStringValue(_identity.DeviceGuid),
                ["_uid"] = JsonValue.CreateStringValue(_userId ?? string.Empty),
                ["_csrftoken"] = JsonValue.CreateStringValue(GetCookieValue("csrftoken"))
            };

            var request = CreateRequest(HttpMethod.Post,
                new Uri(ApiRoot, "api/v1/media/seen/?reel=1&live_vod=0"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "MainFeedFragment:feed_timeline:1:main_home::,ReelViewerFragment:reel_feed_timeline:2:button::");
            request.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
            {
                ["signed_body"] = "SIGNATURE." + payload.Stringify()
            });

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                var result = ParseLite((uint)response.StatusCode, body);
                result.AffectedCount = counted;
                return result;
            }
        }

        // -----------------------------------------------------------------
        // Logout real
        //
        // Ate a 4.3 "Sair" apagava apenas o cofre local; a `sessionid` continuava
        // valida no servidor. Agora invalidamos a sessao antes de limpar o cofre.
        // -----------------------------------------------------------------
        public async Task<InstagramActionResultLite> LogoutAsync()
        {
            EnsureAuthenticated();
            var data = new Dictionary<string, object>
            {
                ["phone_id"] = _identity.PhoneId,
                ["_csrftoken"] = GetCookieValue("csrftoken"),
                ["guid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["_uuid"] = _identity.DeviceGuid,
                ["one_tap_app_login"] = false
            };
            var raw = await SendSignedRawAsync("accounts/logout/", data, "MainFeedFragment:feed_timeline:1:main_home::");
            return ParseLite(raw.StatusCode, raw.Body);
        }

        // -----------------------------------------------------------------
        // Editar perfil
        //
        // `accounts/edit_profile/` substitui TODOS os campos enviados. Se um campo
        // for omitido, o Instagram o apaga. Por isso lemos o estado atual em
        // `accounts/current_user/?edit=true` primeiro e so alteramos o que mudou.
        // -----------------------------------------------------------------
        public async Task<InstagramProfileEditData> GetEditableProfileAsync()
        {
            EnsureAuthenticated();
            var request = CreateRequest(HttpMethod.Get,
                new Uri(ApiRoot, "api/v1/accounts/current_user/?edit=true"));
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);

                var data = new InstagramProfileEditData { StatusCode = (uint)response.StatusCode };
                JsonObject root;
                if (!JsonObject.TryParse(body ?? string.Empty, out root))
                {
                    data.Message = "Resposta de current_user não é JSON.";
                    return data;
                }
                data.Message = GetString(root, "message");
                var user = GetObject(root, "user");
                if (user == null) return data;

                data.Loaded = true;
                data.Username = GetString(user, "username");
                data.FirstName = GetString(user, "full_name");
                data.Biography = GetString(user, "biography");
                data.ExternalUrl = GetString(user, "external_url");
                data.Email = GetString(user, "email");
                data.PhoneNumber = GetString(user, "phone_number");
                data.Gender = GetInt(user, "gender");
                if (data.Gender <= 0) data.Gender = 3; // 3 = nao informado
                return data;
            }
        }

        public async Task<InstagramActionResultLite> EditProfileAsync(InstagramProfileEditData edit)
        {
            EnsureAuthenticated();
            if (edit == null) throw new ArgumentNullException(nameof(edit));
            if (!edit.Loaded)
                throw new InvalidOperationException(
                    "Os dados atuais do perfil não foram carregados. Enviar campos parciais apagaria o restante do perfil.");
            if (string.IsNullOrWhiteSpace(edit.Username))
                throw new ArgumentException("O nome de usuário não pode ficar vazio.", nameof(edit));

            var data = new Dictionary<string, object>
            {
                ["external_url"] = edit.ExternalUrl ?? string.Empty,
                ["phone_number"] = edit.PhoneNumber ?? string.Empty,
                ["username"] = edit.Username.Trim(),
                ["first_name"] = edit.FirstName ?? string.Empty,
                ["email"] = edit.Email ?? string.Empty,
                ["biography"] = edit.Biography ?? string.Empty,
                ["gender"] = edit.Gender <= 0 ? 3 : edit.Gender,
                ["device_id"] = _identity.AndroidId,
                ["_uid"] = _userId ?? string.Empty,
                ["_uuid"] = _identity.DeviceGuid,
                ["_csrftoken"] = GetCookieValue("csrftoken")
            };
            var raw = await SendSignedRawAsync("accounts/edit_profile/", data,
                "EditProfileFragment:edit_profile:2:button::");
            return ParseLite(raw.StatusCode, raw.Body);
        }

        // -----------------------------------------------------------------
        // Infraestrutura compartilhada
        // -----------------------------------------------------------------
        private struct RawResponse
        {
            public uint StatusCode;
            public string Body;
        }

        private async Task<RawResponse> SendSignedRawAsync(string endpoint, IDictionary<string, object> data, string navChain)
        {
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/" + endpoint));
            if (!string.IsNullOrWhiteSpace(navChain))
                request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain", navChain);
            request.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
            {
                ["signed_body"] = "SIGNATURE." + BuildJson(data).Stringify()
            });

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return new RawResponse { StatusCode = (uint)response.StatusCode, Body = body };
            }
        }

        private InstagramActionResultLite ParseLite(uint statusCode, string body)
        {
            var result = new InstagramActionResultLite { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                result.Message = statusCode >= 200 && statusCode < 300
                    ? string.Empty
                    : "Resposta não é JSON.";
                return result;
            }
            result.Status = GetString(root, "status");
            result.Message = GetString(root, "message");
            result.ErrorType = GetString(root, "error_type");
            if (string.IsNullOrWhiteSpace(result.Message))
                result.Message = GetString(root, "feedback_message");
            return result;
        }

        private InstagramFriendshipResult ParseFriendship(uint statusCode, string body, bool requestedFollow)
        {
            var result = new InstagramFriendshipResult
            {
                StatusCode = statusCode,
                RequestedFollow = requestedFollow
            };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                result.Message = "Resposta da ação de seguir não é JSON.";
                return result;
            }
            result.Status = GetString(root, "status");
            result.Message = GetString(root, "message");
            if (string.IsNullOrWhiteSpace(result.Message))
                result.Message = GetString(root, "feedback_message");

            var friendship = GetObject(root, "friendship_status");
            if (friendship == null)
            {
                // Quando o servidor nao devolve friendship_status (acontece em
                // algumas respostas de destroy), assumimos o estado pedido — a
                // proxima leitura do perfil corrige se estivermos errados.
                result.HasFriendshipStatus = false;
                result.IsFollowing = requestedFollow;
                return result;
            }

            result.HasFriendshipStatus = true;
            result.IsFollowing = GetBool(friendship, "following");
            result.IsOutgoingRequest = GetBool(friendship, "outgoing_request");
            result.IsFollowedBy = GetBool(friendship, "followed_by");
            result.IsPrivate = GetBool(friendship, "is_private");
            return result;
        }
    }
}

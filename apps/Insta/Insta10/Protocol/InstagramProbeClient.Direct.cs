using Insta10.ProtocolProbe.Direct;
using System;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.5 — caixa de entrada do Direct (`direct_v2/inbox/`).
    ///
    /// Esta fase so LISTA conversas. Ler mensagens e enviar texto sao 5.6 e 5.7,
    /// separadas de proposito: o Direct tem tres formatos de resposta distintos e,
    /// nas quatro vezes anteriores em que um envelope mudou sem aviso, o que
    /// permitiu resolver rapido foi ter UM formato por vez sob investigacao.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        public async Task<InstagramDirectInbox> GetDirectInboxAsync(string cursor = null)
        {
            return await GetDirectInboxAsync("direct_v2/inbox/", cursor);
        }

        /// <summary>
        /// Fase 5.6 — caixa de pedidos de mensagem.
        ///
        /// `pending_inbox` devolve o MESMO envelope de `inbox` (um objeto `inbox`
        /// com `threads`), entao reaproveitamos o parser inteiro em vez de
        /// duplicar. A diferenca esta so no endpoint e em como a tela apresenta.
        /// </summary>
        public async Task<InstagramDirectInbox> GetDirectPendingInboxAsync(string cursor = null)
        {
            return await GetDirectInboxAsync("direct_v2/pending_inbox/", cursor);
        }

        private async Task<InstagramDirectInbox> GetDirectInboxAsync(string endpoint, string cursor)
        {
            EnsureAuthenticated();

            var query = "?visual_message_return_type=unseen&persistentBadging=true" +
                        "&limit=20&thread_message_limit=1";
            if (!string.IsNullOrWhiteSpace(cursor))
                query += "&cursor=" + Uri.EscapeDataString(cursor) + "&direction=older";

            var request = CreateRequest(HttpMethod.Get, new Uri(ApiRoot, "api/v1/" + endpoint + query));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "MainFeedFragment:feed_timeline:1:main_home::,DirectInboxFragment:direct_inbox:2:button::");

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                var page = ParseDirectInbox((uint)response.StatusCode, body);
                page.IsPending = endpoint.Contains("pending");
                return page;
            }
        }

        /// <summary>
        /// Fase 5.7 — ler uma conversa.
        ///
        /// `direct_v2/threads/{id}/` devolve um objeto `thread` com a MESMA forma
        /// dos itens do inbox, mas com o array `items` completo em vez de so a
        /// ultima mensagem. Os itens vem do mais recente para o mais antigo.
        /// </summary>
        public async Task<InstagramDirectThreadPage> GetDirectThreadAsync(string threadId, string cursor = null)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(threadId))
                throw new ArgumentException("Thread ID ausente.", nameof(threadId));

            var query = "?visual_message_return_type=unseen&limit=25";
            if (!string.IsNullOrWhiteSpace(cursor))
                query += "&cursor=" + Uri.EscapeDataString(cursor) + "&direction=older";

            var request = CreateRequest(HttpMethod.Get,
                new Uri(ApiRoot, "api/v1/direct_v2/threads/" + Uri.EscapeDataString(threadId) + "/" + query));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "DirectInboxFragment:direct_inbox:2:button::,DirectThreadFragment:direct_thread:3:button::");

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseDirectThreadPage((uint)response.StatusCode, body);
            }
        }

        private InstagramDirectThreadPage ParseDirectThreadPage(uint statusCode, string body)
        {
            var page = new InstagramDirectThreadPage { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta da conversa não é JSON.";
                return page;
            }
            page.Status = GetString(root, "status");
            page.Message = GetString(root, "message");
            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.RootKeys.Contains(pair.Key)) page.RootKeys.Add(pair.Key);
            }

            var thread = GetObject(root, "thread");
            if (thread == null)
            {
                page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 700);
                return page;
            }

            page.Thread = ParseDirectThread(thread);
            // who saw what: last_seen_at = { user_id: { item_id, timestamp } }; the other person's entry
            var vistos = GetObject(thread, "last_seen_at");
            if (vistos != null && (page.Thread == null || !page.Thread.IsGroup))   // in a group "seen" would be anyone's
                foreach (var par in vistos)
                    if (par.Key != _userId && par.Value.ValueType == JsonValueType.Object)
                        page.SeenItemId = GetScalarString(par.Value.GetObject(), "item_id");
            page.OldestCursor = GetScalarString(thread, "oldest_cursor");
            page.HasOlder = GetBool(thread, "has_older");

            if (!thread.ContainsKey("items") || thread["items"].ValueType != JsonValueType.Array)
            {
                page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 700);
                return page;
            }

            foreach (var value in thread["items"].GetArray())
            {
                page.RawItemCount++;
                if (value.ValueType != JsonValueType.Object) { page.DroppedCount++; continue; }
                var item = value.GetObject();

                var mensagem = new InstagramDirectMessage
                {
                    Id = GetScalarString(item, "item_id"),
                    UserId = GetScalarString(item, "user_id"),
                    ItemType = GetString(item, "item_type")
                };
                mensagem.IsMine = !string.IsNullOrWhiteSpace(_userId) &&
                                  string.Equals(mensagem.UserId, _userId, StringComparison.Ordinal);

                AttachMessageMedia(item, mensagem);
                AttachExtras(item, mensagem);

                var texto = GetString(item, "text");
                // Rocka — on 2026-11-13 every message of a real conversation came without a plain "text" and with a type this list does
                // not know. The words are looked for where the newer answers may carry them, and the shape of the first such item
                // (names of its fields only, never their contents) is kept for the log.
                if (string.IsNullOrWhiteSpace(texto))
                {
                    foreach (var chave in new[] { "text", "link", "reel_share", "story_share", "generic_xma", "xma_link", "message", "action_log" })
                    {
                        var dentro = GetObject(item, chave);
                        if (dentro == null) continue;
                        var achado = GetString(dentro, "text");
                        if (string.IsNullOrWhiteSpace(achado)) achado = GetString(dentro, "description");
                        if (string.IsNullOrWhiteSpace(achado)) achado = FindScalarStringRecursive(dentro, "text");
                        if (!string.IsNullOrWhiteSpace(achado)) { texto = achado; break; }
                    }
                    if (string.IsNullOrWhiteSpace(texto) && string.IsNullOrWhiteSpace(page.RawBodyPreview))
                    {
                        var nomes = new System.Collections.Generic.List<string>();
                        foreach (var par in item)
                            nomes.Add(par.Key + ":" + par.Value.ValueType.ToString().Substring(0, 1)
                                + (par.Value.ValueType == JsonValueType.Object ? "{" + string.Join(",", par.Value.GetObject().Keys) + "}" : string.Empty));
                        page.RawBodyPreview = "item sem texto: tipo=" + mensagem.ItemType + " campos=" + string.Join(" ", nomes);
                        if (page.RawBodyPreview.Length > 900) page.RawBodyPreview = page.RawBodyPreview.Substring(0, 900);
                    }
                }
                if (string.IsNullOrWhiteSpace(texto))
                {
                    // Item sem texto: descrevemos o tipo em vez de mostrar vazio,
                    // mesma regra da previa do inbox.
                    texto = DescribeItemType(mensagem.ItemType) ?? "Mensagem";
                    mensagem.IsPlaceholder = true;
                }
                mensagem.Text = texto;

                var timestamp = GetDouble(item, "timestamp");
                if (timestamp > 0)
                    // timestamp vem em microssegundos, como last_activity_at.
                    mensagem.Timestamp = DateTimeOffset.FromUnixTimeMilliseconds((long)(timestamp / 1000));

                page.Messages.Add(mensagem);
            }

            // A API entrega do mais novo para o mais antigo; a tela le de cima
            // para baixo em ordem cronologica.
            var invertidas = new System.Collections.Generic.List<InstagramDirectMessage>(page.Messages);
            invertidas.Reverse();
            page.Messages.Clear();
            foreach (var m in invertidas) page.Messages.Add(m);

            return page;
        }

        /// <summary>
        /// Fase 5.8 — enviar mensagem de texto.
        ///
        /// `direct_v2/threads/broadcast/text/` NAO usa signed_body: e formulario
        /// simples. Os campos que importam alem do texto:
        ///  - `client_context` e `offline_threading_id` sao o MESMO valor, e sao o
        ///    que torna o envio idempotente. Se a rede cair e o aplicativo repetir
        ///    a chamada com o mesmo valor, o servidor reconhece e nao duplica a
        ///    mensagem. Num Lumia trocando de Wi-Fi para dados isso acontece.
        /// </summary>
        public async Task<InstagramDirectSendResult> SendDirectTextAsync(string threadId, string text, System.Threading.CancellationToken stop = default(System.Threading.CancellationToken), Func<bool> leaving = null)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(threadId))
                throw new ArgumentException("Thread ID ausente.", nameof(threadId));
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Mensagem vazia.", nameof(text));

            var token = GenerateThreadingId();
            var data = new System.Collections.Generic.Dictionary<string, string>
            {
                ["action"] = "send_item",
                ["thread_ids"] = "[" + threadId + "]",
                ["text"] = text,
                ["client_context"] = token,
                ["offline_threading_id"] = token,
                ["mutation_token"] = token,
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["send_attribution"] = "direct_thread",
                ["is_shh_mode"] = "0"
            };

            var request = CreateRequest(HttpMethod.Post,
                new Uri(ApiRoot, "api/v1/direct_v2/threads/broadcast/text/"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "DirectInboxFragment:direct_inbox:2:button::,DirectThreadFragment:direct_thread:3:button::");
            request.Content = new HttpFormUrlEncodedContent(data);

            using (request)
            using (var response = await SendPacedAsync(_http, request, HttpCompletionOption.ResponseContentRead, stop, leaving))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);

                var result = new InstagramDirectSendResult { StatusCode = (uint)response.StatusCode };
                JsonObject root;
                if (JsonObject.TryParse(body ?? string.Empty, out root))
                {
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
                }
                else
                {
                    result.Message = "Resposta do envio não é JSON.";
                }
                return result;
            }
        }

        /// <summary>
        /// Rocka — send a reel or a post to a conversation. The same plain form as the story share: a reel goes to clip_share (clip_id),
        /// a post to media_share (media_id and its type).
        /// </summary>
        public async Task<InstagramDirectSendResult> ShareMediaToThreadAsync(Insta10.ProtocolProbe.Feed.InstagramFeedItem item, string threadId, bool reel)
        {
            EnsureAuthenticated();
            if (item == null || string.IsNullOrWhiteSpace(item.Id))
                throw new ArgumentException("Publicação sem media_id.", nameof(item));
            if (string.IsNullOrWhiteSpace(threadId))
                throw new ArgumentException("Thread ID ausente.", nameof(threadId));

            var token = GenerateThreadingId();
            string module = reel ? "clips_viewer_clips_tab" : "feed_timeline";
            string pk = !string.IsNullOrWhiteSpace(item.Pk) ? item.Pk : (item.Id.Contains("_") ? item.Id.Split('_')[0] : item.Id);
            var data = new System.Collections.Generic.Dictionary<string, string>
            {
                ["action"] = "send_item",
                ["thread_ids"] = "[" + threadId + "]",
                ["is_shh_mode"] = "0",
                ["send_attribution"] = module,
                ["client_context"] = token,
                ["mutation_token"] = token,
                ["offline_threading_id"] = token,
                ["nav_chain"] = "1qT:feed_timeline:1,DirectShareSheetFragment:direct_reshare_sheet:5",
                ["containermodule"] = module,
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId
            };
            string endpoint;
            if (reel) { data["clip_id"] = pk; endpoint = "clip_share"; }
            else { data["media_id"] = item.Id; data["media_type"] = string.IsNullOrWhiteSpace(item.VideoUrl) ? "photo" : "video"; endpoint = "media_share"; }

            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/direct_v2/threads/broadcast/" + endpoint + "/"));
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

        /// <summary>
        /// Rocka — send a photo into a conversation: the bytes go to rupload_igphoto (as for a post), then the upload id is handed to
        /// direct_v2/threads/broadcast/upload_photo/ in a plain form. (configure_photo, which earlier versions tried, is not what
        /// the conversation takes.)
        /// </summary>
        public async Task<InstagramDirectSendResult> SendDirectPhotoAsync(string threadId, Windows.Storage.Streams.IBuffer jpegBytes, int width, int height)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(threadId))
                throw new ArgumentException("Thread ID ausente.", nameof(threadId));
            if (jpegBytes == null || jpegBytes.Length == 0)
                throw new ArgumentException("Imagem vazia.", nameof(jpegBytes));

            var upload = await BeforePostAsync(UploadIgPhotoAsync(jpegBytes, width, height));
            if (!upload.IsSuccess)
                return new InstagramDirectSendResult
                {
                    NotPosted = true,
                    StatusCode = (uint)upload.StatusCode,
                    Message = string.IsNullOrWhiteSpace(upload.Message) ? "O envio da imagem falhou." : upload.Message
                };

            // upload_photo first; configure_photo (what current open-source clients use) when Instagram refuses it
            var first = await PostDirectPhotoAsync(threadId, upload.UploadId, "upload_photo");
            // only a clear refusal goes on to the other: after anything else the photo may be there already
            if (first.StatusCode < 400 || first.StatusCode >= 500 || first.StatusCode == 408) return first;
            var second = await PostDirectPhotoAsync(threadId, upload.UploadId, "configure_photo");
            if (second.IsSuccess) return second;
            if (string.IsNullOrWhiteSpace(second.Message))
                second.Message = "upload_photo " + first.StatusCode + " " + first.Message;
            return second;
        }

        /// <summary>Rocka: an error in here is of the file going up; nothing was put in the conversation.</summary>
        private static async Task<T> BeforePostAsync<T>(Task<T> work)
        {
            try { return await work; }
            catch (Exception ex) { ex.Data["notposted"] = true; throw; }
        }

        private async Task<InstagramDirectSendResult> PostDirectPhotoAsync(string threadId, string uploadId, string method)
        {
            var token = GenerateThreadingId();
            var data = new System.Collections.Generic.Dictionary<string, string>
            {
                ["action"] = "send_item",
                ["thread_ids"] = "[" + threadId + "]",
                ["is_shh_mode"] = "0",
                ["send_attribution"] = "direct_thread",
                ["client_context"] = token,
                ["mutation_token"] = token,
                ["offline_threading_id"] = token,
                ["content_type"] = "photo",
                ["allow_full_aspect_ratio"] = "true",
                ["upload_id"] = uploadId,
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId
            };

            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/direct_v2/threads/broadcast/" + method + "/"));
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

        /// <summary>
        /// Fase 5.44 — resposta de Story para um usuario sem depender de uma
        /// thread ja carregada no aparelho. recipient_users faz o servidor
        /// localizar/criar a conversa individual e entrega a mensagem como DM.
        /// </summary>
        public async Task<InstagramDirectSendResult> SendDirectTextToUserAsync(string userId, string text)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException("User ID ausente.", nameof(userId));
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Mensagem vazia.", nameof(text));

            var token = GenerateThreadingId();
            var data = new System.Collections.Generic.Dictionary<string, string>
            {
                ["action"] = "send_item",
                ["recipient_users"] = "[[" + userId + "]]",
                ["text"] = text,
                ["client_context"] = token,
                ["offline_threading_id"] = token,
                ["mutation_token"] = token,
                ["_uuid"] = _identity.DeviceGuid,
                ["device_id"] = _identity.AndroidId,
                ["send_attribution"] = "reel_feed_timeline",
                ["is_shh_mode"] = "0"
            };

            var request = CreateRequest(HttpMethod.Post,
                new Uri(ApiRoot, "api/v1/direct_v2/threads/broadcast/text/"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "MainFeedFragment:feed_timeline:1:main_home::,ReelViewerFragment:reel_viewer:2:button::");
            request.Content = new HttpFormUrlEncodedContent(data);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);

                var result = new InstagramDirectSendResult { StatusCode = (uint)response.StatusCode };
                JsonObject root;
                if (JsonObject.TryParse(body ?? string.Empty, out root))
                {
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
                }
                else
                {
                    result.Message = "Resposta do envio não é JSON.";
                }
                return result;
            }
        }

        /// <summary>
        /// Identificador de 64 bits usado como client_context / offline_threading_id.
        /// </summary>
        private static string GenerateThreadingId()
        {
            var bytes = Guid.NewGuid().ToByteArray();
            var value = BitConverter.ToInt64(bytes, 0);
            if (value < 0) value = -value;
            return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Fase 5.6.2 — decidir sobre um pedido de contato.
        /// `approve` move a conversa para a caixa principal; `decline` a remove.
        /// </summary>
        public async Task<Discovery.InstagramActionResultLite> DecidePendingThreadAsync(
            string threadId, bool approve)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(threadId))
                throw new ArgumentException("Thread ID ausente.", nameof(threadId));

            var data = new System.Collections.Generic.Dictionary<string, object>
            {
                ["_uuid"] = _identity.DeviceGuid,
                ["_uid"] = _userId ?? string.Empty,
                ["_csrftoken"] = GetCookieValue("csrftoken"),
                ["filter"] = "DEFAULT"
            };
            var endpoint = "direct_v2/threads/" + Uri.EscapeDataString(threadId) +
                           (approve ? "/approve/" : "/decline/");
            var raw = await SendSignedRawAsync(endpoint, data,
                "DirectInboxFragment:direct_inbox:2:button::,DirectPendingInboxFragment:direct_pending_inbox:3:button::");
            return ParseLite(raw.StatusCode, raw.Body);
        }

        /// <summary>
        /// Rocka — tells Instagram a conversation was read up to one of its messages, which is what takes the unread mark off it here
        /// and in every other device of the account (and shows "seen" to the other person, as Instagram's own app does).
        /// `direct_v2/threads/{thread}/items/{item}/seen/`, a plain form like the sending of a text.
        /// </summary>
        public async Task<Discovery.InstagramActionResultLite> MarkThreadSeenAsync(string threadId, string itemId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(threadId) || string.IsNullOrWhiteSpace(itemId))
                throw new ArgumentException("Thread ou item ausente.", nameof(threadId));

            var data = new System.Collections.Generic.Dictionary<string, string>
            {
                ["thread_id"] = threadId,
                ["action"] = "mark_seen",
                ["client_context"] = GenerateThreadingId(),
                ["_uuid"] = _identity.DeviceGuid,
                ["offline_threading_id"] = GenerateThreadingId()
            };
            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot,
                "api/v1/direct_v2/threads/" + Uri.EscapeDataString(threadId) + "/items/" + Uri.EscapeDataString(itemId) + "/seen/"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "DirectInboxFragment:direct_inbox:2:button::,DirectThreadFragment:direct_thread:3:button::");
            request.Content = new HttpFormUrlEncodedContent(data);
            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseLite((uint)response.StatusCode, body);
            }
        }

        /// <summary>
        /// Rocka — removes a conversation from this account's inbox ("delete chat" in Instagram's own app). The other person keeps
        /// theirs. Same shape as approve/decline above: `direct_v2/threads/{id}/hide/`.
        /// </summary>
        public async Task<Discovery.InstagramActionResultLite> HideThreadAsync(string threadId)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(threadId))
                throw new ArgumentException("Thread ID ausente.", nameof(threadId));

            var data = new System.Collections.Generic.Dictionary<string, object>
            {
                ["_uuid"] = _identity.DeviceGuid,
                ["_uid"] = _userId ?? string.Empty,
                ["_csrftoken"] = GetCookieValue("csrftoken"),
                ["use_unified_inbox"] = "true"
            };
            var raw = await SendSignedRawAsync("direct_v2/threads/" + Uri.EscapeDataString(threadId) + "/hide/", data,
                "DirectInboxFragment:direct_inbox:2:button::");
            return ParseLite(raw.StatusCode, raw.Body);
        }

        /// <summary>Rocka — silences a conversation, or lets it speak again: the account's own setting, `direct_v2/threads/{id}/mute/`.</summary>
        public async Task<Discovery.InstagramActionResultLite> MuteThreadAsync(string threadId, bool mute)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(threadId))
                throw new ArgumentException("Thread ID ausente.", nameof(threadId));

            var data = new System.Collections.Generic.Dictionary<string, object>
            {
                ["_uuid"] = _identity.DeviceGuid,
                ["_uid"] = _userId ?? string.Empty,
                ["_csrftoken"] = GetCookieValue("csrftoken")
            };
            var raw = await SendSignedRawAsync("direct_v2/threads/" + Uri.EscapeDataString(threadId) + (mute ? "/mute/" : "/unmute/"), data,
                "DirectInboxFragment:direct_inbox:2:button::");
            return ParseLite(raw.StatusCode, raw.Body);
        }

        /// <summary>
        /// Rocka — makes a group conversation with these people (their numeric ids). The new conversation comes in the answer; its
        /// ThreadId is empty when Instagram refused, and Message says why.
        /// </summary>
        public async Task<InstagramDirectSendResult> CreateGroupAsync(System.Collections.Generic.IList<string> userIds, string title)
        {
            EnsureAuthenticated();
            if (userIds == null || userIds.Count < 2) throw new ArgumentException("Um grupo precisa de pelo menos duas pessoas.", nameof(userIds));

            var people = new JsonArray();
            foreach (var id in userIds) people.Add(JsonValue.CreateStringValue(id));
            var data = new System.Collections.Generic.Dictionary<string, object>
            {
                ["_uuid"] = _identity.DeviceGuid,
                ["_uid"] = _userId ?? string.Empty,
                ["_csrftoken"] = GetCookieValue("csrftoken"),
                ["recipient_users"] = people.Stringify(),
                ["thread_title"] = title ?? string.Empty
            };
            var raw = await SendSignedRawAsync("direct_v2/create_group_thread/", data, "DirectInboxFragment:direct_inbox:2:button::");
            var lite = ParseLite(raw.StatusCode, raw.Body);
            var result = new InstagramDirectSendResult { StatusCode = raw.StatusCode, Message = lite.Message };
            JsonObject root;
            if (lite.IsSuccess && JsonObject.TryParse(raw.Body ?? string.Empty, out root)) result.ThreadId = GetScalarString(root, "thread_id");
            return result;
        }

        private InstagramDirectInbox ParseDirectInbox(uint statusCode, string body)
        {
            var page = new InstagramDirectInbox { StatusCode = statusCode };
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root))
            {
                page.Message = "Resposta do Direct não é JSON.";
                return page;
            }

            page.Status = GetString(root, "status");
            page.Message = GetString(root, "message");
            page.PendingRequests = GetInt(root, "pending_requests_total");
            page.Seq = GetScalarString(root, "seq_id");
            page.SnapshotAt = GetScalarString(root, "snapshot_at_ms");
            foreach (var pair in root)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.RootKeys.Contains(pair.Key)) page.RootKeys.Add(pair.Key);
            }

            var inbox = GetObject(root, "inbox");
            if (inbox == null)
            {
                page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 700);
                return page;
            }
            foreach (var pair in inbox)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (!page.InboxKeys.Contains(pair.Key)) page.InboxKeys.Add(pair.Key);
            }

            page.UnseenCount = GetInt(inbox, "unseen_count");
            page.HasOlder = GetBool(inbox, "has_older");
            page.OldestCursor = GetScalarString(inbox, "oldest_cursor");

            if (!inbox.ContainsKey("threads") || inbox["threads"].ValueType != JsonValueType.Array)
            {
                page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 700);
                return page;
            }

            foreach (var value in inbox["threads"].GetArray())
            {
                page.RawThreadCount++;
                if (value.ValueType != JsonValueType.Object) { page.DroppedCount++; continue; }
                var thread = ParseDirectThread(value.GetObject());
                if (thread == null) { page.DroppedCount++; continue; }
                page.Threads.Add(thread);
            }

            if (page.Threads.Count == 0 && page.RawThreadCount > 0)
                page.RawBodyPreview = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 700);

            return page;
        }

        private InstagramDirectThread ParseDirectThread(JsonObject source)
        {
            if (source == null) return null;
            var id = GetScalarString(source, "thread_id");
            if (string.IsNullOrWhiteSpace(id)) return null;

            var thread = new InstagramDirectThread
            {
                ThreadId = id,
                Title = GetString(source, "thread_title"),
                IsGroup = GetBool(source, "is_group"),
                IsMuted = GetBool(source, "muted"),
                Folder = GetInt(source, "folder")
            };

            // O avatar do titulo vem dos participantes. Em conversa de duas
            // pessoas usamos o outro participante; em grupo, o primeiro, ate
            // termos um layout de avatares empilhados.
            if (source.ContainsKey("users") && source["users"].ValueType == JsonValueType.Array)
            {
                var users = source["users"].GetArray();
                thread.ParticipantCount = (int)users.Count;
                foreach (var value in users)
                {
                    if (value.ValueType != JsonValueType.Object) continue;
                    var user = value.GetObject();
                    thread.AvatarUrl = GetString(user, "profile_pic_url");
                    thread.UserId = GetScalarString(user, "pk");
                    thread.Username = GetString(user, "username");
                    if (string.IsNullOrWhiteSpace(thread.Title))
                        thread.Title = string.IsNullOrWhiteSpace(GetString(user, "full_name"))
                            ? thread.Username
                            : GetString(user, "full_name");
                    break;
                }
            }
            if (string.IsNullOrWhiteSpace(thread.Title)) thread.Title = "Conversa";

            // `read_state` 1 significa que ha algo nao lido nesta conversa.
            thread.IsUnread = GetInt(source, "read_state") == 1;

            var lastActivity = GetDouble(source, "last_activity_at");
            if (lastActivity > 0)
                // last_activity_at vem em MICROssegundos, nao em segundos: dividir
                // por 1000 daria uma data no ano 55000.
                thread.LastActivity = DateTimeOffset.FromUnixTimeMilliseconds((long)(lastActivity / 1000));

            thread.Preview = DescribeLastItem(source);
            return thread;
        }

        /// <summary>
        /// Monta a previa da ultima mensagem. Nem todo item e texto — foto, video,
        /// audio, curtida e compartilhamento vem com `item_type` proprio e sem
        /// campo de texto, e mostrar vazio seria pior que descrever o tipo.
        /// </summary>
        private string DescribeLastItem(JsonObject thread)
        {
            JsonObject item = null;
            if (thread.ContainsKey("items") && thread["items"].ValueType == JsonValueType.Array)
            {
                var items = thread["items"].GetArray();
                if (items.Count > 0 && items[0].ValueType == JsonValueType.Object) item = items[0].GetObject();
            }
            // the inbox often leaves "items" empty and keeps the last one here
            if (item == null) item = GetObject(thread, "last_permanent_item");
            if (item == null) return string.Empty;
            return DescribeItem(item);
        }

        /// <summary>The words of an item: its text, else what a known kind says, else any title or description inside it.</summary>
        private static string DescribeItem(JsonObject item)
        {
            var text = GetString(item, "text");
            if (!string.IsNullOrWhiteSpace(text)) return text;
            var type = GetString(item, "item_type") ?? string.Empty;
            if (type == "action_log")
            {
                var d = GetString(GetObject(item, "action_log"), "description");
                if (!string.IsNullOrWhiteSpace(d)) return d;
            }
            if (type == "link")
            {
                var l = GetString(GetObject(item, "link"), "text");
                if (!string.IsNullOrWhiteSpace(l)) return l;
            }
            var known = DescribeItemType(type);
            if (known != null) return known;
            // cards (xma_*, generic_xma and kin): their title, when there is one
            foreach (var par in item)
            {
                if (par.Key.IndexOf("xma", StringComparison.OrdinalIgnoreCase) < 0) continue;
                JsonObject card = null;
                if (par.Value.ValueType == JsonValueType.Object) card = par.Value.GetObject();
                else if (par.Value.ValueType == JsonValueType.Array)
                    foreach (var v in par.Value.GetArray()) { if (v.ValueType == JsonValueType.Object) { card = v.GetObject(); break; } }
                if (card == null) continue;
                foreach (var k in new[] { "title_text", "header_title_text", "subtitle_text", "caption_body_text" })
                {
                    var t = GetString(card, k);
                    if (!string.IsNullOrWhiteSpace(t)) return t;
                }
                return "Partilhou uma publicação";
            }
            return type.Length == 0 ? "Mensagem" : "Mensagem (" + type.Replace('_', ' ') + ")";
        }

        /// <summary>
        /// Fase 5.10 — encontra a imagem de um item de conversa.
        ///
        /// A midia aparece em lugares diferentes conforme o tipo: foto comum em
        /// `media`, foto efemera em `visual_media.media`, figurinha em
        /// `animated_media.images.fixed_height`, e publicacao compartilhada em
        /// `media_share`. Reaproveitamos ParseMedia onde o formato e o mesmo do
        /// feed, em vez de reimplementar a leitura de image_versions2.
        /// </summary>
        // Rocka — reactions, the message answered and the video of a message
        private void AttachExtras(JsonObject item, InstagramDirectMessage m)
        {
            m.ClientContext = GetScalarString(item, "client_context");
            var reacoes = GetObject(item, "reactions");
            if (reacoes != null)
            {
                var lista = new System.Collections.Generic.List<string>();
                if (reacoes.ContainsKey("emojis") && reacoes["emojis"].ValueType == JsonValueType.Array)
                    foreach (var v in reacoes["emojis"].GetArray())
                    {
                        if (v.ValueType != JsonValueType.Object) continue;
                        var e = GetString(v.GetObject(), "emoji");
                        if (string.IsNullOrWhiteSpace(e)) continue;
                        lista.Add(e);
                        if (GetScalarString(v.GetObject(), "sender_id") == _userId) m.MyReaction = e;
                    }
                if (lista.Count == 0 && reacoes.ContainsKey("likes") && reacoes["likes"].ValueType == JsonValueType.Array)
                    foreach (var v in reacoes["likes"].GetArray())
                    {
                        lista.Add("❤️");
                        if (v.ValueType == JsonValueType.Object && GetScalarString(v.GetObject(), "sender_id") == _userId) m.MyReaction = "❤️";
                    }
                if (lista.Count > 0) m.Reactions = string.Join(" ", lista);
            }
            var resposta = GetObject(item, "replied_to_message");
            if (resposta != null)
            {
                var t = GetString(resposta, "text");
                if (string.IsNullOrWhiteSpace(t)) t = DescribeItemType(GetString(resposta, "item_type")) ?? "Mensagem";
                m.ReplyText = t;
                m.ReplyMine = GetScalarString(resposta, "user_id") == _userId;
            }
            var voz = GetObject(item, "voice_media");
            var vozMedia = voz == null ? null : GetObject(voz, "media") ?? voz;
            var audio = vozMedia == null ? null : GetObject(vozMedia, "audio");
            if (audio != null)
            {
                m.AudioUrl = GetString(audio, "audio_src");
                double ms;
                if (double.TryParse(GetScalarString(audio, "duration"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ms)) m.AudioMs = (int)ms;
            }
            foreach (var chave in new[] { "media", "visual_media" })
            {
                var o = GetObject(item, chave);
                if (o == null) continue;
                var interno = GetObject(o, "media") ?? o;
                if (!interno.ContainsKey("video_versions") || interno["video_versions"].ValueType != JsonValueType.Array) continue;
                foreach (var v in interno["video_versions"].GetArray())
                    if (v.ValueType == JsonValueType.Object) { m.VideoUrl = GetString(v.GetObject(), "url"); if (!string.IsNullOrWhiteSpace(m.VideoUrl)) break; }
            }
        }

        private void AttachMessageMedia(JsonObject item, InstagramDirectMessage mensagem)
        {
            if (item == null || mensagem == null) return;

            var candidatos = new[] { "media", "media_share", "clip", "story_share" };
            foreach (var chave in candidatos)
            {
                var objeto = GetObject(item, chave);
                if (objeto == null) continue;
                // clip e story_share embrulham a midia mais um nivel
                var interno = GetObject(objeto, "clip") ?? GetObject(objeto, "media") ?? objeto;
                var feedItem = ParseMedia(interno);
                if (feedItem != null && !string.IsNullOrWhiteSpace(feedItem.ImageUrl))
                {
                    mensagem.MediaUrl = feedItem.ImageUrl;
                    mensagem.MediaWidth = GetInt(interno, "original_width");
                    mensagem.MediaHeight = GetInt(interno, "original_height");
                    // Rocka — a shared post or reel can be opened: its address is made from its code
                    if (chave != "media" && !string.IsNullOrWhiteSpace(feedItem.Code))
                        mensagem.LinkUrl = "https://www.instagram.com/" + (chave == "clip" ? "reel/" : "p/") + feedItem.Code + "/";
                    if (chave == "clip" || chave == "media_share") mensagem.SharedMedia = feedItem;
                    mensagem.SharedFrom = chave == "media" ? null : feedItem.Username;
                    return;
                }
            }

            // Rocka — the newer answers carry what is shared (reels, posts, stories, links) as "xma" cards: a picture, a title and
            // the address it leads to. The field's name changes with the kind (xma_clip, xma_media_share, generic_xma...).
            foreach (var par in item)
            {
                if (par.Key.IndexOf("xma", StringComparison.OrdinalIgnoreCase) < 0) continue;
                JsonObject cartao = null;
                if (par.Value.ValueType == JsonValueType.Object) cartao = par.Value.GetObject();
                else if (par.Value.ValueType == JsonValueType.Array)
                    foreach (var v in par.Value.GetArray()) { if (v.ValueType == JsonValueType.Object) { cartao = v.GetObject(); break; } }
                if (cartao == null) continue;
                var previa = GetString(cartao, "preview_url");
                if (string.IsNullOrWhiteSpace(previa)) previa = GetString(GetObject(cartao, "preview_url_info"), "url");
                if (string.IsNullOrWhiteSpace(previa)) previa = GetString(GetObject(cartao, "preview_image"), "url");
                var destino = GetString(cartao, "target_url");
                if (string.IsNullOrWhiteSpace(destino)) destino = GetString(cartao, "cta_url");
                var titulo = GetString(cartao, "header_title_text");
                if (string.IsNullOrWhiteSpace(titulo)) titulo = GetString(cartao, "title_text");
                if (string.IsNullOrWhiteSpace(previa) && string.IsNullOrWhiteSpace(destino)) continue;
                mensagem.MediaUrl = previa;
                mensagem.LinkUrl = destino;
                mensagem.SharedFrom = titulo;
                return;
            }

            var visual = GetObject(item, "visual_media");
            if (visual != null)
            {
                var interno = GetObject(visual, "media");
                var feedItem = interno == null ? null : ParseMedia(interno);
                if (feedItem != null && !string.IsNullOrWhiteSpace(feedItem.ImageUrl))
                {
                    mensagem.MediaUrl = feedItem.ImageUrl;
                    mensagem.MediaWidth = GetInt(interno, "original_width");
                    mensagem.MediaHeight = GetInt(interno, "original_height");
                    return;
                }
            }

            var animada = GetObject(item, "animated_media");
            if (animada != null)
            {
                var imagens = GetObject(animada, "images");
                var fixa = imagens == null ? null : GetObject(imagens, "fixed_height");
                if (fixa != null)
                {
                    mensagem.MediaUrl = GetString(fixa, "url");
                    mensagem.MediaWidth = GetInt(fixa, "width");
                    mensagem.MediaHeight = GetInt(fixa, "height");
                }
            }
        }

        private static string DescribeItemType(string itemType)
        {
            switch (itemType)
            {
                case "media": return "Enviou uma foto";
                case "raven_media": return "Enviou uma foto temporária";
                case "voice_media": return "Mensagem de voz";
                case "animated_media": return "Enviou um GIF";
                case "media_share": return "Partilhou uma publicação";
                case "clip": return "Partilhou um reel";
                case "felix_share": return "Partilhou um vídeo";
                case "story_share": return "Partilhou uma história";
                case "reel_share": return "Respondeu à tua história";
                case "profile": return "Partilhou um perfil";
                case "location": return "Partilhou um local";
                case "like": return "❤";
                case "link": return "Enviou uma ligação";
                case "video_call_event": return "Chamada de vídeo";
                case "placeholder": case "expired_placeholder": return "Mensagem indisponível";
                default: return null;
            }
        }
    }
}

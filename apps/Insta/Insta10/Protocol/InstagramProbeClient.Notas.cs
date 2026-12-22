using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Insta10.ProtocolProbe.Direct;
using Insta10.ProtocolProbe.Feed;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.82 — as notas do Direct.
    ///
    /// A nota e um recado curto que fica 24 horas no topo da caixa de
    /// mensagens, sobre a foto de quem escreveu. Quem ve sao os seguidores
    /// mutuos (ou so os amigos proximos, conforme a escolha).
    ///
    /// OS TRES CAMINHOS, E POR QUE ELES DIFEREM
    ///
    ///   criar   -> `notes/create_note`  (REST)
    ///   apagar  -> `notes/delete_note/` (REST)
    ///   listar  -> GraphQL `xdt_get_inbox_tray_items`
    ///
    /// Escrever e apagar sao REST simples. LER nao tem equivalente REST: as
    /// notas chegam junto da bandeja da caixa de entrada, e essa bandeja so
    /// existe como consulta persistida do Relay.
    ///
    /// Essa separacao explica o defeito da 5.82: publicar funcionava (a nota
    /// aparecia para outras contas) e ler nunca funcionou. Sao caminhos
    /// independentes, e o errado era so o segundo. Ver a nota da Fase 5.84 em
    /// <see cref="ObterNotasAsync"/>.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        private const string NotasDocId = "26838444193647008103482058049";
        private const string NotasFriendlyName = "InboxTrayRequest";
        private const string NotasRootField = "xdt_get_inbox_tray_items";

        /// <summary>Publica a nota. Texto vazio nao e aceito pelo servidor.</summary>
        public async Task<InstagramNotaResultado> CriarNotaAsync(string texto, bool somenteAmigosProximos = false)
        {
            EnsureAuthenticated();
            var limpo = (texto ?? string.Empty).Trim();
            if (limpo.Length == 0)
                return new InstagramNotaResultado { Message = "Escreva algo antes de compartilhar." };
            // O aplicativo oficial corta em 60 caracteres.
            if (limpo.Length > 60) limpo = limpo.Substring(0, 60);

            var dados = new Dictionary<string, object>
            {
                ["note_style"] = 0,
                ["text"] = limpo,
                ["_uuid"] = _identity.DeviceGuid,
                // 0 = seguidores mutuos, 1 = amigos proximos
                ["audience"] = somenteAmigosProximos ? 1 : 0
            };
            var acao = await SendSignedActionAsync("notes/create_note", dados);
            return new InstagramNotaResultado
            {
                StatusCode = acao.StatusCode,
                Message = acao.Message,
                Texto = limpo
            };
        }

        /// <summary>Remove a nota publicada.</summary>
        public async Task<InstagramActionResult> ApagarNotaAsync(string idDaNota)
        {
            EnsureAuthenticated();
            if (string.IsNullOrWhiteSpace(idDaNota))
                throw new ArgumentException("Id da nota ausente.", nameof(idDaNota));
            var dados = new Dictionary<string, object>
            {
                ["id"] = idDaNota,
                ["_uuid"] = _identity.DeviceGuid
            };
            return await SendSignedActionAsync("notes/delete_note/", dados);
        }

        /// <summary>Avisa ao servidor que as notas foram vistas.</summary>
        public async Task MarcarNotasComoVistasAsync()
        {
            try
            {
                await SendSignedActionAsync("notes/update_notes_last_seen_timestamp/",
                    new Dictionary<string, object> { ["_uuid"] = _identity.DeviceGuid });
            }
            catch { /* cosmetico: nao vale derrubar a tela por causa disto */ }
        }

        /// <summary>
        /// As notas visiveis: a sua e as de quem voce segue de volta.
        ///
        /// Fase 5.84 — a versao anterior errava em CINCO pontos ao mesmo
        /// tempo, e por isso a leitura nunca trouxe nada:
        ///
        ///   - ia para `api/graphql`; o endereco e `/graphql/query`;
        ///   - mandava `doc_id`; o campo e `client_doc_id`;
        ///   - faltavam os cabecalhos `X-Client-Doc-Id` e `X-Root-Field-Name`;
        ///   - faltavam os campos de controle (`method`, `format`, `locale` e
        ///     os tres `enable_canonical_*`), que o servidor exige;
        ///   - e a leitura procurava o texto e o autor no item da bandeja,
        ///     quando eles moram em `note_dict`, dentro dele.
        /// </summary>
        public async Task<InstagramNotasPagina> ObterNotasAsync()
        {
            EnsureAuthenticated();
            var pagina = new InstagramNotasPagina();

            var variaveis = Obj(
                "should_fetch_friend_map_user", true,
                "should_fetch_friend_map_entrypoint", false,
                "should_fetch_comment_info", false,
                "request", Obj(
                    "include_quicksnap_pog", false,
                    "include_friend_map_pog", false,
                    "inbox_tray_item_ids_on_client", new JsonArray()),
                "is_saved_media_on_map_enabled", false,
                "is_location_likes_v2_enabled", true);

            var corpo = new Dictionary<string, string>
            {
                ["method"] = "post",
                ["pretty"] = "false",
                ["format"] = "json",
                ["server_timestamps"] = "true",
                ["locale"] = "user",
                ["fb_api_req_friendly_name"] = NotasFriendlyName,
                ["enable_canonical_naming"] = "true",
                ["enable_canonical_variable_overrides"] = "true",
                ["enable_canonical_naming_ambiguous_type_prefixing"] = "true",
                ["variables"] = variaveis.Stringify(),
                ["client_doc_id"] = NotasDocId
            };

            var request = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "graphql/query"));
            request.Headers.TryAppendWithoutValidation("X-FB-Friendly-Name", NotasFriendlyName);
            request.Headers.TryAppendWithoutValidation("X-Root-Field-Name", NotasRootField);
            request.Headers.TryAppendWithoutValidation("X-Client-Doc-Id", NotasDocId);
            request.Content = new HttpFormUrlEncodedContent(corpo);

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                pagina.StatusCode = (uint)response.StatusCode;

                JsonObject raiz;
                if (!JsonObject.TryParse(body ?? string.Empty, out raiz))
                {
                    pagina.Message = "A resposta das notas nao e JSON.";
                    pagina.RespostaCrua = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 400);
                    return pagina;
                }

                // A bandeja pode vir sob nomes diferentes de campo raiz,
                // conforme a versao da consulta. Em vez de fixar o nome,
                // procuramos o objeto que tenha `inbox_tray_items`.
                var dados = GetObject(raiz, "data");
                JsonObject bandeja = null;
                if (dados != null)
                {
                    foreach (var par in dados)
                    {
                        if (par.Value == null || par.Value.ValueType != JsonValueType.Object) continue;
                        var candidato = par.Value.GetObject();
                        if (candidato.ContainsKey("inbox_tray_items")) { bandeja = candidato; break; }
                    }
                }

                if (bandeja == null)
                {
                    pagina.Message = GetString(raiz, "message");
                    pagina.RespostaCrua = Diagnostics.Redactor.SafePreview(body ?? string.Empty, 400);
                    return pagina;
                }
                if (bandeja["inbox_tray_items"].ValueType != JsonValueType.Array) return pagina;

                foreach (var valor in bandeja["inbox_tray_items"].GetArray())
                {
                    if (valor.ValueType != JsonValueType.Object) continue;
                    pagina.Brutos++;
                    var nota = LerNota(valor.GetObject());
                    if (nota != null) pagina.Notas.Add(nota);
                }
            }
            return pagina;
        }

        /// <summary>
        /// O texto e o autor moram em `note_dict`, dentro do item da bandeja.
        /// Quando o autor nao vem ali, ele esta em `pog_info.pog_users` — as
        /// pessoas daquela posicao da bandeja.
        /// </summary>
        private InstagramNota LerNota(JsonObject item)
        {
            var dict = GetObject(item, "note_dict");
            if (dict == null) return null;

            var texto = GetString(dict, "text");
            if (string.IsNullOrWhiteSpace(texto)) return null;

            var autorId = GetScalarString(dict, "author_id");
            var autor = GetObject(dict, "author") ?? AutorNaBandeja(item, autorId) ?? new JsonObject();

            var criadoEm = GetLong(dict, "created_at");
            var nota = new InstagramNota
            {
                Id = GetScalarString(dict, "id",
                     GetScalarString(dict, "note_id",
                     GetScalarString(item, "inbox_tray_item_id"))),
                Texto = texto,
                UserId = !string.IsNullOrWhiteSpace(autorId)
                    ? autorId
                    : GetScalarString(autor, "pk", GetScalarString(autor, "id")),
                Username = GetString(autor, "username"),
                FullName = GetString(autor, "full_name"),
                ProfilePictureUrl = GetString(autor, "profile_pic_url"),
                SomenteEmoji = GetBool(dict, "is_emoji_only"),
                CriadaEm = criadoEm > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(criadoEm)
                    : (DateTimeOffset?)null
            };
            nota.EhMinha = !string.IsNullOrWhiteSpace(_userId) &&
                           string.Equals(nota.UserId, _userId, StringComparison.Ordinal);
            return nota;
        }

        private JsonObject AutorNaBandeja(JsonObject item, string autorId)
        {
            var pog = GetObject(item, "pog_info");
            if (pog == null || !pog.ContainsKey("pog_users") ||
                pog["pog_users"].ValueType != JsonValueType.Array) return null;

            JsonObject primeiro = null;
            foreach (var v in pog["pog_users"].GetArray())
            {
                if (v.ValueType != JsonValueType.Object) continue;
                var u = v.GetObject();
                if (primeiro == null) primeiro = u;
                var id = GetScalarString(u, "id", GetScalarString(u, "pk"));
                if (!string.IsNullOrWhiteSpace(autorId) &&
                    string.Equals(id, autorId, StringComparison.Ordinal)) return u;
            }
            return primeiro;
        }
    }
}

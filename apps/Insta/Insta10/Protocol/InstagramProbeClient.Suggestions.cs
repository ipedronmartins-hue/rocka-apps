using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.30 — contas sugeridas (`discover/ayml/`, "accounts you might like").
    ///
    /// POR QUE ISTO PRECISOU EXISTIR
    ///
    /// Quando a conta nao segue ninguem, `feed/timeline/` responde 200 com
    /// `feed_items` cheio e nenhuma midia dentro — sao blocos de sugestao e o
    /// marcador de fim. O aplicativo ja detectava esse caso desde a 4.5.2 e
    /// mostrava um texto mandando o usuario ir na Pesquisa. Funcionava, mas
    /// jogava o trabalho de volta pro usuario.
    ///
    /// O app oficial, no mesmo caso, mostra uma lista de perfis com botao
    /// Seguir. E o que este endpoint alimenta.
    ///
    /// A resposta traz os perfis em `users[].user` ou direto em `users[]`,
    /// dependendo da versao — o parse aceita os dois formatos, porque errar
    /// aqui significa mostrar uma tela vazia justamente para quem ainda nao
    /// tem nada no feed.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        public async Task<IList<Discovery.InstagramUserSummary>> GetSuggestedUsersAsync(int limit = 20)
        {
            EnsureAuthenticated();

            var request = CreateRequest(HttpMethod.Get,
                new Uri(ApiRoot, "api/v1/discover/ayml/?paginate=true&module=discover_people"));
            request.Headers.TryAppendWithoutValidation("X-IG-Nav-Chain",
                "DiscoverPeopleFragment:discover_people:1:button::");

            using (request)
            using (var response = await SendPacedAsync(request, HttpCompletionOption.ResponseContentRead))
            {
                var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(response);
                return ParseSuggestedUsers(body, limit);
            }
        }

        private static IList<Discovery.InstagramUserSummary> ParseSuggestedUsers(string body, int limit)
        {
            var lista = new List<Discovery.InstagramUserSummary>();
            JsonObject root;
            if (!JsonObject.TryParse(body ?? string.Empty, out root)) return lista;

            // Os perfis podem estar em `users` (formato novo) ou aninhados em
            // `new_suggested_users.suggested_users` (formato antigo).
            var arrays = new List<JsonArray>();
            if (root.ContainsKey("users") && root["users"].ValueType == JsonValueType.Array)
                arrays.Add(root["users"].GetArray());

            var aninhado = GetObject(root, "new_suggested_users");
            if (aninhado != null && aninhado.ContainsKey("suggested_users") &&
                aninhado["suggested_users"].ValueType == JsonValueType.Array)
                arrays.Add(aninhado["suggested_users"].GetArray());

            var vistos = new HashSet<string>();
            foreach (var array in arrays)
            {
                foreach (var item in array)
                {
                    if (lista.Count >= limit) return lista;
                    if (item.ValueType != JsonValueType.Object) continue;

                    var envelope = item.GetObject();
                    // `{"user":{...}}` ou o proprio perfil no primeiro nivel.
                    var perfil = GetObject(envelope, "user") ?? envelope;

                    var id = GetScalarString(perfil, "pk", GetScalarString(perfil, "id"));
                    var username = GetString(perfil, "username");
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(username)) continue;
                    if (!vistos.Add(id)) continue;

                    lista.Add(new Discovery.InstagramUserSummary
                    {
                        Id = id,
                        Username = username,
                        FullName = GetString(perfil, "full_name"),
                        ProfilePictureUrl = GetString(perfil, "profile_pic_url"),
                        IsVerified = GetBool(perfil, "is_verified"),
                        IsPrivate = GetBool(perfil, "is_private")
                    });
                }
            }
            return lista;
        }
    }
}

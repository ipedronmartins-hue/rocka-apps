using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;
using Windows.Web.Http.Headers;

namespace Agenda
{
    /// <summary>The event or the task changed at Google since it was read here: nothing was written over it.</summary>
    internal sealed class MudouLa : InvalidOperationException { public MudouLa() : base(Rocka.Lingua.T("Isto mudou na Google entretanto. Já trouxe a versão de lá: vê e tenta outra vez.", "This changed at Google meanwhile. Their version is here now: look at it and try again.")) { } }

    /// <summary>What was asked about is no longer at Google.</summary>
    internal sealed class JaNaoHa : InvalidOperationException { public JaNaoHa() : base(Rocka.Lingua.T("Isto já não está na Google.", "This is no longer at Google.")) { } }

    /// <summary>One id of ours used twice: the first try did arrive, and only its answer was lost.</summary>
    internal sealed class JaLaEsta : InvalidOperationException { public JaLaEsta() : base("409") { } }

    /// <summary>It was sent and no answer came: Google may have it or not.</summary>
    internal sealed class NaoSeSabe : InvalidOperationException { public NaoSeSabe() : base(Rocka.Lingua.T("A ligação falhou a meio: pode ter ficado na Google ou não.", "The connection failed halfway: Google may have it or not.")) { } }

    /// <summary>Google Calendar and Google Tasks, with the account all our apps share (Common\ContaGoogle.cs).</summary>
    internal static class GoogleApi
    {
        private static readonly HttpClient Http = new HttpClient();
        private static readonly HttpMethod Patch = new HttpMethod("PATCH");

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        internal static Task<JsonObject> GetAsync(string url) { return AskAsync(HttpMethod.Get, url, null, null); }
        internal static Task<JsonObject> PostAsync(string url, JsonObject body) { return AskAsync(HttpMethod.Post, url, body, null); }
        internal static Task<JsonObject> PatchAsync(string url, JsonObject body, string etag) { return AskAsync(Patch, url, body, etag); }
        internal static Task DeleteAsync(string url, string etag) { return AskAsync(HttpMethod.Delete, url, null, etag); }

        private static async Task<JsonObject> AskAsync(HttpMethod how, string url, JsonObject body, string etag)
        {
            for (int turn = 0; ; turn++)
            {
                string token = await Rocka.ContaGoogle.TokenAsync();
                if (token == null) throw new InvalidOperationException(T("A entrada na Google acabou. Entra outra vez.", "The Google sign-in ended. Sign in again."));
                using (HttpRequestMessage m = new HttpRequestMessage(how, new Uri(url)))
                using (CancellationTokenSource limit = new CancellationTokenSource(45000))
                {
                    m.Headers.Authorization = new HttpCredentialsHeaderValue("Bearer", token);
                    if (!string.IsNullOrEmpty(etag)) m.Headers.TryAppendWithoutValidation("If-Match", etag);
                    if (body != null) m.Content = new HttpStringContent(body.Stringify(), Windows.Storage.Streams.UnicodeEncoding.Utf8, "application/json");
                    HttpResponseMessage r;
                    try { r = await Http.SendRequestAsync(m).AsTask(limit.Token); }
                    catch (Exception ex)
                    {
                        // a name not found, or nobody at the other end: it never left the phone
                        bool left = how != HttpMethod.Get && ex.HResult != unchecked((int)0x80072EE7) && ex.HResult != unchecked((int)0x80072EFD);
                        if (left) throw new NaoSeSabe();
                        if (ex is OperationCanceledException) throw new TimeoutException();
                        throw;
                    }
                    using (r)
                    {
                        if (r.StatusCode == HttpStatusCode.Unauthorized && turn == 0) { Rocka.ContaGoogle.Stale(); continue; }
                        string text = r.Content == null ? string.Empty : await r.Content.ReadAsStringAsync();
                        if (r.IsSuccessStatusCode)
                        {
                            JsonObject o = null;
                            if (text.Length == 0 || !await Task.Run(() => JsonObject.TryParse(text, out o)))
                            {
                                // read as "there is nothing", it would clear the phone
                                if (how == HttpMethod.Get) throw new InvalidOperationException(T("A resposta da Google veio estragada. Tenta outra vez.", "Google's answer came damaged. Try again."));
                                o = new JsonObject();
                            }
                            return o;
                        }
                        if (r.StatusCode == HttpStatusCode.PreconditionFailed) throw new MudouLa();
                        if (r.StatusCode == HttpStatusCode.NotFound || r.StatusCode == HttpStatusCode.Gone) throw new JaNaoHa();
                        if (r.StatusCode == HttpStatusCode.Conflict) throw new JaLaEsta();
                        throw new InvalidOperationException(Why(url, text.ToLowerInvariant(), (int)r.StatusCode));
                    }
                }
            }
        }

        private static string Why(string url, string body, int code)
        {
            string api = url.Contains("tasks.googleapis") ? "Google Tasks API" : "Google Calendar API";
            if (body.Contains("accessnotconfigured") || body.Contains("has not been used") || body.Contains("service_disabled"))
                return T("Falta ativar no teu projeto, em console.cloud.google.com > APIs e serviços > Biblioteca, a", "Still to enable in your project, at console.cloud.google.com > APIs & services > Library: the") + " " + api + ".";
            if (body.Contains("insufficientpermissions") || body.Contains("access_token_scope_insufficient") || body.Contains("insufficient authentication scopes")) return T("Falta a permissão. Entra outra vez com a Google e deixa tudo marcado.", "The permission is missing. Sign in with Google again and leave everything ticked.");
            if (code == 429 || body.Contains("ratelimitexceeded") || body.Contains("quotaexceeded")) return T("A Google pede uma pausa. Tenta daqui a uns minutos.", "Google asks for a pause. Try again in a few minutes.");
            if (code == 403) return T("A Google não te deixa mudar isto.", "Google does not let you change this.");
            return T("A Google recusou o pedido (", "Google refused the request (") + code + ").";
        }

        // ---- a word that may not be there, or be of another kind ----

        internal static string S(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.String ? o[k].GetString() : string.Empty; }
        internal static bool B(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Boolean && o[k].GetBoolean(); }
        internal static double N(JsonObject o, string k, double other) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Number ? o[k].GetNumber() : other; }
        internal static JsonObject O(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Object ? o[k].GetObject() : null; }
        internal static JsonArray A(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Array ? o[k].GetArray() : new JsonArray(); }
        internal static JsonValue V(string s) { return JsonValue.CreateStringValue(s ?? string.Empty); }
        internal static JsonValue V(bool b) { return JsonValue.CreateBooleanValue(b); }
    }
}

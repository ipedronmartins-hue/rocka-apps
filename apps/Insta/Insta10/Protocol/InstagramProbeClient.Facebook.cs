using Insta10.ProtocolProbe.Feed;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.112 — entrar com a conta do Facebook.
    ///
    /// COMO ISTO FOI ENCONTRADO
    ///
    /// A primeira conclusão foi que não dava. O APK 440 não tem nenhum caminho
    /// REST de "token do Facebook → sessão"; o login por Facebook do
    /// aplicativo oficial é um fluxo Bloks
    /// (`com.bloks.www.caa.login.login_with_fb_nux`); e o `instagram.com`
    /// **removeu** o botão de Facebook da web — verificado no navegador, em
    /// desktop e em celular: a palavra "facebook" não aparece nem no texto da
    /// página de login.
    ///
    /// O que faltava era uma pergunta diferente: *o endpoint antigo ainda
    /// responde?* O Instagram costuma manter caminhos vivos para versões
    /// antigas do aplicativo mesmo depois de removê-los do build atual —
    /// ausência no APK não é ausência no servidor.
    ///
    /// Sondando com um token propositalmente inválido, `fb/facebook_signup/`
    /// respondeu **HTTP 400 com JSON próprio**:
    ///
    ///   {"message":"Você pode entrar no Instagram com seu nome de usuário
    ///    ou criar uma nova conta.","account_created":false,
    ///    "dryrun_passed":false,"error_title":"..."}
    ///
    /// Ou seja: o caminho existe, entende `fb_access_token`, entende `dryrun`,
    /// e responde na língua da requisição. Os outros seis candidatos
    /// devolveram 404 com página HTML — a diferença entre "não existe" e
    /// "existe e recusou" é exatamente o que a sonda mediu.
    ///
    /// COMO O FLUXO FUNCIONA
    ///
    ///   1. `dryrun=true`  — pergunta se esta conta do Facebook está ligada a
    ///      uma conta do Instagram, SEM criar nada. É o passo que evita o
    ///      pior resultado possível: criar uma conta nova sem querer.
    ///   2. `dryrun=false` — conclui e devolve `logged_in_user`, a mesma forma
    ///      que o login por usuário e senha devolve. Daí para frente tudo é
    ///      igual: `ParseLoginResponse` cuida do resto.
    ///
    /// A senha do Facebook nunca passa por aqui. Ela é digitada só na página
    /// HTTPS do Facebook, dentro do broker do sistema; este cliente recebe um
    /// token e o entrega ao Instagram.
    /// </summary>
    public sealed partial class InstagramProbeClient
    {
        /// <summary>
        /// Caminho confirmado por sonda. Sem `api/v1/` porque
        /// <c>SendSignedActionAsync</c> o acrescenta — o mesmo tropeço que
        /// gerou 404 no repost da Fase 5.102.
        /// </summary>
        private const string CaminhoLoginFacebook = "fb/facebook_signup/";

        /// <summary>
        /// Pergunta ao Instagram se esta conta do Facebook já está ligada a uma
        /// conta dele, sem alterar nada.
        /// </summary>
        public Task<InstagramFacebookResultado> ConferirContaDoFacebookAsync(string fbAccessToken)
        {
            return EnviarLoginDoFacebookAsync(fbAccessToken, true);
        }

        /// <summary>
        /// Conclui a entrada. Só deve ser chamado depois de a conferência ter
        /// dito que a conta existe: sem isso, o mesmo endpoint CRIA uma conta
        /// nova do Instagram a partir do Facebook, e isso seria uma conta que
        /// o usuário não pediu.
        /// </summary>
        /// <remarks>
        /// Devolve <see cref="InstagramLoginResult"/>, e nao o tipo proprio da
        /// conferencia, de proposito: assim a tela reaproveita
        /// `HandleLoginResultAsync`, que ja sabe salvar a sessao, tratar 2FA e
        /// abrir o feed. Um caminho de login novo que terminasse em codigo
        /// proprio divergiria do outro na primeira correcao.
        /// </remarks>
        public async Task<InstagramLoginResult> EntrarComFacebookAsync(string fbAccessToken)
        {
            var bruto = await EnviarLoginDoFacebookAsync(fbAccessToken, false);
            var resultado = new InstagramLoginResult
            {
                StatusCode = bruto.StatusCode,
                Username = bruto.Username,
                UserId = bruto.UserId,
                Message = bruto.Mensagem
            };

            if (bruto.Autenticado && !bruto.ContaCriada)
            {
                resultado.State = InstagramLoginState.Success;
                resultado.Session = CaptureSession(bruto.Username, bruto.UserId);
                return resultado;
            }

            resultado.State = InstagramLoginState.Failed;
            if (bruto.ContaCriada)
                resultado.Message = "O Instagram criou uma conta nova a partir do Facebook em vez de entrar na existente.";
            else if (string.IsNullOrWhiteSpace(resultado.Message))
                resultado.Message = "O Instagram não concluiu a entrada pelo Facebook.";
            return resultado;
        }

        private async Task<InstagramFacebookResultado> EnviarLoginDoFacebookAsync(string fbAccessToken, bool dryrun)
        {
            if (string.IsNullOrWhiteSpace(fbAccessToken))
                throw new ArgumentException("Token do Facebook ausente.", nameof(fbAccessToken));

            var dados = new Dictionary<string, object>
            {
                ["fb_access_token"] = fbAccessToken,
                ["dryrun"] = dryrun ? "true" : "false",
                ["device_id"] = _identity.AndroidId,
                ["waterfall_id"] = Guid.NewGuid().ToString(),
                ["adid"] = _identity.AdvertisingId,
                ["phone_id"] = _identity.PhoneId,
                ["_uuid"] = _identity.DeviceGuid
            };

            var pedido = CreateRequest(HttpMethod.Post, new Uri(ApiRoot, "api/v1/" + CaminhoLoginFacebook));
            pedido.Content = new HttpFormUrlEncodedContent(new Dictionary<string, string>
            {
                ["signed_body"] = "SIGNATURE." + BuildJson(dados).Stringify()
            });

            using (pedido)
            using (var resposta = await SendPacedAsync(pedido, HttpCompletionOption.ResponseContentRead))
            {
                var corpo = resposta.Content == null ? string.Empty : await resposta.Content.ReadAsStringAsync();
                UpdateDynamicHeaders(resposta);
                NotarPossivelRestricao((uint)resposta.StatusCode, corpo);
                return LerRespostaDoFacebook((uint)resposta.StatusCode, corpo, dryrun);
            }
        }

        private InstagramFacebookResultado LerRespostaDoFacebook(uint statusCode, string body, bool dryrun)
        {
            var resultado = new InstagramFacebookResultado { StatusCode = statusCode, FoiConferencia = dryrun };

            JsonObject raiz;
            if (!JsonObject.TryParse(body ?? string.Empty, out raiz))
            {
                // 404 devolve pagina HTML. Se um dia o caminho for aposentado,
                // e assim que vamos descobrir - e a mensagem diz isso, em vez
                // de "resposta invalida".
                resultado.Mensagem = statusCode == 404
                    ? "O Instagram não oferece mais este caminho de login pelo Facebook."
                    : "A resposta do Instagram não é JSON.";
                return resultado;
            }

            resultado.Mensagem = GetString(raiz, "message");
            var titulo = GetString(raiz, "error_title");
            if (!string.IsNullOrWhiteSpace(titulo) && string.IsNullOrWhiteSpace(resultado.Mensagem))
                resultado.Mensagem = titulo;

            resultado.ContaCriada = GetBool(raiz, "account_created");
            resultado.ConferenciaPassou = GetBool(raiz, "dryrun_passed");

            // A conta existe quando a conferencia passa, ou quando ja veio o
            // usuario autenticado.
            var usuario = GetObject(raiz, "logged_in_user");
            if (usuario != null)
            {
                resultado.Autenticado = true;
                resultado.Username = GetString(usuario, "username");
                resultado.UserId = GetScalarString(usuario, "pk", GetCookieValue("ds_user_id"));
                _userId = resultado.UserId;
            }

            // Alguns retornos pedem verificacao antes de concluir; guardamos o
            // texto para a tela mostrar em vez de engolir.
            if (raiz.ContainsKey("two_factor_required") && GetBool(raiz, "two_factor_required"))
                resultado.PrecisaDeDoisFatores = true;

            return resultado;
        }
    }
}

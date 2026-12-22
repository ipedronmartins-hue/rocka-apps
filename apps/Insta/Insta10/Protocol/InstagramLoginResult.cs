using System;

namespace Insta10.ProtocolProbe.Protocol
{
    public enum InstagramLoginState
    {
        Unknown,
        Success,
        TwoFactorRequired,
        BloksTwoFactorRequired,
        ChallengeRequired,
        BadPassword,
        InvalidUser,
        RateLimited,
        // Fase 5.61 — a conta foi suspensa pelo Instagram. Chegava aqui como
        // ChallengeRequired e o cliente abria uma tela de código que nunca
        // teria como concluir, ou como "erro sem nome". O servidor identifica
        // o caso por `/suspended/` na URL do desafio.
        AccountSuspended,
        Failed
    }

    public enum InstagramTwoFactorMethod
    {
        Sms = 1,
        BackupCode = 2,
        Authenticator = 3,
        Whatsapp = 4
    }

    public sealed class InstagramLoginResult
    {
        public InstagramLoginState State { get; set; }
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public string ErrorType { get; set; }
        public string Username { get; set; }
        public string UserId { get; set; }
        public string TwoFactorIdentifier { get; set; }
        public bool TotpEnabled { get; set; }
        public bool SmsEnabled { get; set; }
        public bool WhatsappEnabled { get; set; }
        public bool BackupCodesAvailable { get; set; }
        public string ObfuscatedPhoneNumber { get; set; }
        public string ObfuscatedEmail { get; set; }
        public string ChallengePath { get; set; }
        public TimeSpan Elapsed { get; set; }
        public InstagramSession Session { get; set; }

        // Fase 5.35 — o preparo que ja rodava antes do POST de senha
        // (launcher/sync + a busca da chave de criptografia) agora aparece
        // no log em vez de ficar invisivel.
        public bool PreLoginHandshakeDone { get; set; }

        // =================================================================
        // Fase 5.59 — de onde veio este resultado e o que ainda falta.
        //
        // `RequiresExternalFlow` marca as confirmações que NÃO podem ser
        // concluídas pelo caminho clássico da API (Bloks/CAA, revisão de
        // login e o novo `auth_platform`). Sem esta marca a interface tentava
        // o `GET api/v1/challenge/...`, levava 404 e mostrava um erro genérico
        // em vez de oferecer a página oficial.
        //
        // `UsedWebFallback` indica que a sessão foi obtida pelo login do
        // site (www.instagram.com), usado quando o endpoint móvel clássico
        // recusa a conta. `WebFallbackTried` registra a tentativa mesmo
        // quando ela não mudou o desfecho — é isso que o log precisa mostrar
        // para o próximo diagnóstico não recomeçar do zero.
        // =================================================================
        // =================================================================
        // Fase 5.62 — qual dos dois `bad_password` foi este.
        //
        // true  = o Instagram disse explicitamente que a credencial está
        //         errada (trouxe `invalid_credentials` / `error_title`).
        //         Aqui vale afirmar "senha incorreta".
        // false = veio `bad_password` pelado, que é o que o endpoint clássico
        //         responde para uma conta que ele não atende mais. Aqui NÃO
        //         se pode afirmar que a senha está errada.
        //
        // Ver o comentário em ParseLoginResponse para o critério.
        // =================================================================
        public bool CredentialsExplicitlyRejected { get; set; }

        /// <summary>
        /// Fase 5.62 — este resultado NÃO saiu do aparelho. O freio devolveu o
        /// desfecho da tentativa anterior sem tocar na rede.
        /// </summary>
        public bool BloqueadoSemTentar { get; set; }

        // =================================================================
        // Fase 5.64 — o caminho moderno.
        //
        // `UsouCaa` diz que este resultado veio do login CAA/Bloks.
        // `CaaPreflightIncompleto` marca o caso em que o CAA não chegou a
        // fazer uma pergunta ao servidor sobre a credencial — falha de rede,
        // ausência do contexto de acesso, resposta ilegível. Só nesse caso o
        // endpoint clássico é tentado depois; se o CAA chegou a receber uma
        // RESPOSTA sobre a conta, tentar de novo pelo caminho antigo seria
        // repetir o erro que a 5.61 removeu.
        // =================================================================
        public bool UsouCaa { get; set; }
        public bool CaaPreflightIncompleto { get; set; }
        /// <summary>O CAA foi tentado e nao conseguiu perguntar; este resultado veio do caminho classico.</summary>
        public bool CaaTentado { get; set; }
        public string CaaFalhaDePreparo { get; set; }

        /// <summary>
        /// Fase 5.67 — o CAA está aguardando a aprovação de dispositivo
        /// ("é você que está tentando entrar?"). Não é 2FA nem checkpoint de
        /// código: a conclusão é aprovar no outro aparelho e retomar, e a
        /// retomada dispara a ação de sucesso do CAA.
        /// </summary>
        public bool AprovacaoDeDispositivoPendente { get; set; }

        /// <summary>
        /// Fase 5.68 — o 2FA pendente é do fluxo Bloks/CAA (conta com
        /// autenticador). A conclusão é <c>CompletarCaaDoisFatoresAsync</c>, e
        /// não o endpoint clássico nem o do site.
        /// </summary>
        public bool CaaTwoFactor { get; set; }

        public bool RequiresExternalFlow { get; set; }
        public bool UsedWebFallback { get; set; }
        public bool WebFallbackTried { get; set; }
        public string WebFallbackMessage { get; set; }

        public bool IsSuccess => State == InstagramLoginState.Success;

        public string ToSafeLog()
        {
            var text = "Login: " + State + " | HTTP " + StatusCode + " | " + (int)Elapsed.TotalMilliseconds + " ms";
            if (PreLoginHandshakeDone) text += " | preparo: launcher/sync + qe/sync antes da senha";
            if (UsouCaa) text += " | caminho: CAA/Bloks";
            else if (CaaTentado) text += " | caminho: classico (CAA nao completou o preparo)";
            if (!string.IsNullOrWhiteSpace(CaaFalhaDePreparo)) text += " | CAA: " + CaaFalhaDePreparo;
            if (UsedWebFallback) text += " | caminho: login do site";
            else if (WebFallbackTried) text += " | login do site também tentado";
            if (!string.IsNullOrWhiteSpace(WebFallbackMessage)) text += " | site: " + WebFallbackMessage;
            if (!string.IsNullOrWhiteSpace(ErrorType)) text += " | tipo: " + ErrorType;
            // Fase 5.62 — o desfecho da heurística vai para o log de propósito:
            // é assim que ela pode ser conferida contra relatos reais.
            if (State == InstagramLoginState.BadPassword)
                text += CredentialsExplicitlyRejected
                    ? " | recusa: credencial (o servidor afirmou)"
                    : " | recusa: sem afirmação de credencial (provável conta não atendida pelo endpoint clássico)";
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            if (State == InstagramLoginState.TwoFactorRequired)
            {
                text += " | métodos: " +
                        (TotpEnabled ? "TOTP " : string.Empty) +
                        (SmsEnabled ? "SMS " : string.Empty) +
                        (WhatsappEnabled ? "WhatsApp " : string.Empty) +
                        (BackupCodesAvailable ? "backup" : string.Empty);
            }
            if (State == InstagramLoginState.ChallengeRequired && !string.IsNullOrWhiteSpace(ChallengePath))
                text += " | checkpoint detectado";
            if (RequiresExternalFlow) text += " | precisa da página oficial";
            if (IsSuccess)
                text += " | usuário autenticado: " + (string.IsNullOrWhiteSpace(Username) ? "sim" : Username);
            return text.Trim();
        }
    }
}

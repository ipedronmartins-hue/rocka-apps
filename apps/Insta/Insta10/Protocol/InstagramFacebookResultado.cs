namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.112 — o que `fb/facebook_signup/` respondeu.
    ///
    /// Separado de `InstagramLoginResult` por causa de dois campos que só
    /// existem neste fluxo e que decidem o passo seguinte:
    /// <see cref="ConferenciaPassou"/> (a conta do Facebook está ligada a uma
    /// do Instagram?) e <see cref="ContaCriada"/> — este último é o que se
    /// deve evitar a todo custo numa tentativa de LOGIN.
    /// </summary>
    public sealed class InstagramFacebookResultado
    {
        public uint StatusCode { get; set; }
        public string Mensagem { get; set; }

        /// <summary>Se esta chamada foi a conferência (`dryrun=true`).</summary>
        public bool FoiConferencia { get; set; }

        /// <summary>A conta do Facebook está ligada a uma conta do Instagram.</summary>
        public bool ConferenciaPassou { get; set; }

        /// <summary>
        /// O Instagram CRIOU uma conta nova. Num fluxo de login isto é um
        /// resultado indesejado, não um sucesso — e por isso é um campo, não
        /// algo escondido dentro de "deu certo".
        /// </summary>
        public bool ContaCriada { get; set; }

        public bool Autenticado { get; set; }
        public bool PrecisaDeDoisFatores { get; set; }
        public string Username { get; set; }
        public string UserId { get; set; }

        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }

        public string ToSafeLog(string acao)
        {
            var texto = (acao ?? "Facebook") + ": HTTP " + StatusCode;
            if (FoiConferencia) texto += " | conferência";
            texto += ConferenciaPassou ? " | conta ligada" : " | conta não ligada";
            if (ContaCriada) texto += " | CONTA CRIADA";
            if (Autenticado) texto += " | autenticado";
            if (PrecisaDeDoisFatores) texto += " | 2FA";
            if (!string.IsNullOrWhiteSpace(Mensagem)) texto += " | " + Mensagem;
            return texto;
        }
    }
}

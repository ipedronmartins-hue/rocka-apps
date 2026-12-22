using System;
using System.Collections.Generic;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Fase 5.28 — resultado de publicar uma foto no feed.
    ///
    /// `AttemptLog` guarda uma linha por passo (o upload e o configure), no
    /// mesmo estilo que o Direct usava: quando falha, o log diz QUAL dos dois
    /// passos falhou, em vez de só "não deu certo".
    /// </summary>
    public sealed class InstagramPublishResult
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }

        /// <summary>Identificador da mídia criada, quando a publicação passa.</summary>
        public string MediaId { get; set; }

        /// <summary>Código curto da publicação (o que aparece em instagram.com/p/CODIGO/).</summary>
        public string MediaCode { get; set; }

        public IList<string> AttemptLog { get; private set; }

        public InstagramPublishResult()
        {
            AttemptLog = new List<string>();
        }

        public bool IsSuccess
        {
            get
            {
                return StatusCode >= 200 && StatusCode < 300 &&
                       !string.Equals(Status, "fail", StringComparison.OrdinalIgnoreCase);
            }
        }

        public string ToSafeLog()
        {
            var texto = "Publicar no feed: HTTP " + StatusCode +
                        " | " + (IsSuccess ? "OK" : "falhou") +
                        (string.IsNullOrWhiteSpace(MediaCode)
                            ? string.Empty : " | código: " + MediaCode);
            foreach (var linha in AttemptLog) texto += "\n  · " + linha;
            return texto;
        }
    }
}

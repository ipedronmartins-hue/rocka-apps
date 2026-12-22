namespace Insta10.ProtocolProbe.Feed
{
    /// <summary>
    /// Fase 5.102 — o resultado de repostar ou desfazer.
    ///
    /// Existe separado de <see cref="InstagramActionResult"/> por causa de UM
    /// campo: <see cref="NoteId"/>. Repostar cria uma nota de mídia, e o id
    /// dessa nota é a única forma de desfazer o repost depois. Uma ação que só
    /// devolvesse "deu certo" deixaria o repost sem volta.
    /// </summary>
    public sealed class InstagramRepostResultado
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }

        /// <summary>Id da nota criada. Nulo ao desfazer, ou quando falha.</summary>
        public string NoteId { get; set; }

        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300; } }

        public string ToSafeLog(string acao)
        {
            var texto = (acao ?? "Repost") + ": HTTP " + StatusCode;
            if (!string.IsNullOrWhiteSpace(Status)) texto += " | " + Status;
            if (!string.IsNullOrWhiteSpace(NoteId)) texto += " | nota criada";
            if (!string.IsNullOrWhiteSpace(Message)) texto += " | " + Message;
            return texto;
        }
    }
}

namespace Insta10.ProtocolProbe.Discovery
{
    /// <summary>
    /// Resultado enxuto de uma acao que so precisa de "deu certo ou nao".
    /// Existe separado de Feed.InstagramActionResult porque aquele carrega um
    /// InstagramComment e pertence conceitualmente ao Feed.
    /// </summary>
    public sealed class InstagramActionResultLite
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public string ErrorType { get; set; }
        public int AffectedCount { get; set; }

        public bool IsSuccess
        {
            get
            {
                if (string.Equals(Status, "skipped", System.StringComparison.OrdinalIgnoreCase)) return true;
                return StatusCode >= 200 && StatusCode < 300 &&
                       (string.IsNullOrWhiteSpace(Status) || Status == "ok");
            }
        }

        public string ToSafeLog(string action)
        {
            var text = action + ": HTTP " + StatusCode + " | " + (IsSuccess ? "OK" : "falhou");
            if (AffectedCount > 0) text += " | itens: " + AffectedCount;
            if (!string.IsNullOrWhiteSpace(ErrorType)) text += " | erro: " + ErrorType;
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            return text;
        }
    }

    public sealed class InstagramFriendshipResult
    {
        public uint StatusCode { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public bool RequestedFollow { get; set; }
        public bool HasFriendshipStatus { get; set; }
        public bool IsFollowing { get; set; }
        public bool IsFollowedBy { get; set; }
        public bool IsOutgoingRequest { get; set; }
        public bool IsPrivate { get; set; }

        public bool IsSuccess
        {
            get
            {
                return StatusCode >= 200 && StatusCode < 300 &&
                       (string.IsNullOrWhiteSpace(Status) || Status == "ok");
            }
        }

        /// <summary>
        /// Texto do botao apos a acao. Conta privada responde com
        /// outgoing_request=true em vez de following=true: o pedido fica pendente.
        /// </summary>
        public string ButtonText
        {
            get
            {
                if (IsOutgoingRequest) return Insta10.ProtocolProbe.Localization.LocalizationService.Text("Solicitado");
                return IsFollowing ? "Seguindo" : "Seguir";
            }
        }

        public string ToSafeLog()
        {
            var action = RequestedFollow ? "Seguir" : "Deixar de seguir";
            var text = action + ": HTTP " + StatusCode + " | " + (IsSuccess ? "OK" : "falhou");
            if (IsSuccess) text += " | estado: " + ButtonText;
            if (!HasFriendshipStatus) text += " | sem friendship_status";
            if (!string.IsNullOrWhiteSpace(Message)) text += " | " + Message;
            return text;
        }
    }

    public sealed class InstagramProfileEditData
    {
        public uint StatusCode { get; set; }
        public string Message { get; set; }
        public bool Loaded { get; set; }

        public string Username { get; set; }
        public string FirstName { get; set; }
        public string Biography { get; set; }
        public string ExternalUrl { get; set; }
        public string Email { get; set; }
        public string PhoneNumber { get; set; }
        public int Gender { get; set; }

        public bool IsSuccess { get { return StatusCode >= 200 && StatusCode < 300 && Loaded; } }

        public string ToSafeLog()
        {
            // e-mail e telefone sao dados pessoais: nunca entram no log.
            return "Perfil editável: HTTP " + StatusCode + " | " +
                   (Loaded ? "@" + (Username ?? "conta") : "não carregado") +
                   (string.IsNullOrWhiteSpace(Message) ? string.Empty : " | " + Message);
        }
    }
}

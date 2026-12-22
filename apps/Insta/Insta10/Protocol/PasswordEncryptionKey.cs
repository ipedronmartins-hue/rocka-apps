namespace Insta10.ProtocolProbe.Protocol
{
    public sealed class PasswordEncryptionKey
    {
        public int KeyId { get; set; }
        public string PublicKeyBase64 { get; set; }

        public string ToSafeDisplayString()
        {
            return "Key ID: " + KeyId + " | chave pública recebida: " +
                   (string.IsNullOrWhiteSpace(PublicKeyBase64) ? "não" : "sim (" + PublicKeyBase64.Length + " caracteres)");
        }
    }
}

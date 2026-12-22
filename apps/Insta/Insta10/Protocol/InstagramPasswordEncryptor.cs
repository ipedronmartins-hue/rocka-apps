using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage.Streams;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>
    /// Implementa o formato #PWD_INSTAGRAM:4 usado pelo cliente Android:
    /// AES-256-GCM para a senha e RSA PKCS#1 v1.5 para a chave efêmera.
    /// A senha não é persistida por esta classe.
    /// </summary>
    public static class InstagramPasswordEncryptor
    {
        public static string Encrypt(string password, PasswordEncryptionKey encryptionKey, string timestamp = null)
        {
            if (password == null) throw new ArgumentNullException(nameof(password));
            if (encryptionKey == null) throw new ArgumentNullException(nameof(encryptionKey));
            if (encryptionKey.KeyId < 0 || encryptionKey.KeyId > 255)
                throw new InvalidOperationException("Key ID fora do intervalo de um byte.");
            if (string.IsNullOrWhiteSpace(encryptionKey.PublicKeyBase64))
                throw new InvalidOperationException("Chave pública de login ausente.");

            timestamp = string.IsNullOrWhiteSpace(timestamp)
                ? DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()
                : timestamp;

            var sessionKey = CryptographicBuffer.GenerateRandom(32);
            var nonce = CryptographicBuffer.GenerateRandom(12);
            var passwordBuffer = CryptographicBuffer.ConvertStringToBinary(password, BinaryStringEncoding.Utf8);
            var timestampBuffer = CryptographicBuffer.ConvertStringToBinary(timestamp, BinaryStringEncoding.Utf8);

            var aesProvider = SymmetricKeyAlgorithmProvider.OpenAlgorithm(SymmetricAlgorithmNames.AesGcm);
            var aesKey = aesProvider.CreateSymmetricKey(sessionKey);
            var encrypted = CryptographicEngine.EncryptAndAuthenticate(
                aesKey,
                passwordBuffer,
                nonce,
                timestampBuffer);

            var rsaProvider = AsymmetricKeyAlgorithmProvider.OpenAlgorithm(AsymmetricAlgorithmNames.RsaPkcs1);
            var publicKeyDer = DecodePublicKeyDer(encryptionKey.PublicKeyBase64);
            var publicKeyBuffer = CryptographicBuffer.CreateFromByteArray(publicKeyDer);
            var rsaKey = rsaProvider.ImportPublicKey(
                publicKeyBuffer,
                CryptographicPublicKeyBlobType.X509SubjectPublicKeyInfo);
            var encryptedSessionKey = CryptographicEngine.Encrypt(rsaKey, sessionKey, null);

            byte[] nonceBytes;
            byte[] rsaBytes;
            byte[] tagBytes;
            byte[] cipherBytes;
            CryptographicBuffer.CopyToByteArray(nonce, out nonceBytes);
            CryptographicBuffer.CopyToByteArray(encryptedSessionKey, out rsaBytes);
            CryptographicBuffer.CopyToByteArray(encrypted.AuthenticationTag, out tagBytes);
            CryptographicBuffer.CopyToByteArray(encrypted.EncryptedData, out cipherBytes);

            if (rsaBytes.Length > ushort.MaxValue)
                throw new InvalidOperationException("Chave RSA criptografada excede o formato do payload.");

            var payload = new List<byte>(2 + nonceBytes.Length + 2 + rsaBytes.Length + tagBytes.Length + cipherBytes.Length)
            {
                1,
                (byte)encryptionKey.KeyId
            };
            payload.AddRange(nonceBytes);
            payload.Add((byte)(rsaBytes.Length & 0xff));
            payload.Add((byte)((rsaBytes.Length >> 8) & 0xff));
            payload.AddRange(rsaBytes);
            payload.AddRange(tagBytes);
            payload.AddRange(cipherBytes);

            return "#PWD_INSTAGRAM:4:" + timestamp + ":" + Convert.ToBase64String(payload.ToArray());
        }

        private static byte[] DecodePublicKeyDer(string encodedHeader)
        {
            byte[] firstLayer;
            try
            {
                firstLayer = Convert.FromBase64String(RemoveWhitespace(encodedHeader));
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException("A chave pública recebida não está em Base64 válido.", ex);
            }

            // O cabeçalho do Instagram normalmente é Base64 de um PEM PKIX.
            var text = Encoding.UTF8.GetString(firstLayer, 0, firstLayer.Length);
            if (text.IndexOf("BEGIN PUBLIC KEY", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var pemBody = text
                    .Replace("-----BEGIN PUBLIC KEY-----", string.Empty)
                    .Replace("-----END PUBLIC KEY-----", string.Empty);
                return Convert.FromBase64String(RemoveWhitespace(pemBody));
            }

            // Fallback para servidores que entreguem diretamente o DER em uma camada Base64.
            return firstLayer;
        }

        private static string RemoveWhitespace(string value)
        {
            return new string((value ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());
        }
    }
}

using System;
using System.Threading.Tasks;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;

namespace Insta10.ProtocolProbe.Security
{
    public static class SecureSessionStore
    {
        private const string Prefix = "secure.";

        public static async Task SaveAsync(string key, string plainText)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Chave inválida.", nameof(key));
            var provider = new DataProtectionProvider("LOCAL=user");
            var clearBuffer = CryptographicBuffer.ConvertStringToBinary(plainText ?? string.Empty, BinaryStringEncoding.Utf8);
            var protectedBuffer = await provider.ProtectAsync(clearBuffer);
            ApplicationData.Current.LocalSettings.Values[Prefix + key] = CryptographicBuffer.EncodeToBase64String(protectedBuffer);
        }

        public static async Task<string> LoadAsync(string key)
        {
            var encoded = ApplicationData.Current.LocalSettings.Values[Prefix + key] as string;
            if (string.IsNullOrWhiteSpace(encoded)) return null;
            var provider = new DataProtectionProvider();
            var protectedBuffer = CryptographicBuffer.DecodeFromBase64String(encoded);
            var clearBuffer = await provider.UnprotectAsync(protectedBuffer);
            return CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, clearBuffer);
        }

        public static void Delete(string key)
        {
            ApplicationData.Current.LocalSettings.Values.Remove(Prefix + key);
        }
    }
}

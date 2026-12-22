using System;
using System.Threading.Tasks;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage;
using Windows.Foundation.Collections;

namespace Insta10.ProtocolProbe.Protocol
{
    public static class DeviceIdentityStore
    {
        private const string Prefix = "probe.identity.";

        public static Task<DeviceIdentity> GetOrCreateAsync()
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            var identity = new DeviceIdentity
            {
                DeviceGuid = GetOrCreate(values, "deviceGuid", NewGuid),
                PhoneId = GetOrCreate(values, "phoneId", NewGuid),
                FamilyDeviceId = GetOrCreate(values, "familyDeviceId", NewGuid),
                AdvertisingId = GetOrCreate(values, "advertisingId", NewGuid)
            };

            identity.AndroidId = GetOrCreate(values, "androidId", () => CreateAndroidId(identity.DeviceGuid));
            return Task.FromResult(identity);
        }

        public static Task ResetAsync()
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            values.Remove(Prefix + "deviceGuid");
            values.Remove(Prefix + "phoneId");
            values.Remove(Prefix + "familyDeviceId");
            values.Remove(Prefix + "advertisingId");
            values.Remove(Prefix + "androidId");
            // Fase 5.64 — a chave USDID e parte da identidade do aparelho.
            // Reiniciar a identidade sem apaga-la deixaria o Instagram vendo
            // um aparelho "novo" que assina com a chave do antigo.
            UsdidIdentity.Apagar();
            return Task.CompletedTask;
        }

        private static string GetOrCreate(IPropertySet values, string key, Func<string> factory)
        {
            var fullKey = Prefix + key;
            var existing = values[fullKey] as string;
            if (!string.IsNullOrWhiteSpace(existing)) return existing;
            var created = factory();
            values[fullKey] = created;
            return created;
        }

        private static string NewGuid() => Guid.NewGuid().ToString();

        private static string CreateAndroidId(string seed)
        {
            var provider = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Md5);
            var buffer = CryptographicBuffer.ConvertStringToBinary(seed, BinaryStringEncoding.Utf8);
            var hash = provider.HashData(buffer);
            var hex = CryptographicBuffer.EncodeToHexString(hash).ToLowerInvariant();
            return "android-" + hex.Substring(0, 16);
        }
    }
}

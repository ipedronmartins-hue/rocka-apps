using Insta10.ProtocolProbe.Protocol;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;

namespace Insta10.ProtocolProbe.Security
{
    /// <summary>
    /// Armazena a sessão em arquivo criptografado. Um arquivo é usado porque cookies e
    /// tokens podem exceder o limite prático de tamanho do LocalSettings.
    /// </summary>
    public static class InstagramSessionStore
    {
        private const string FileName = "instagram.session.v1.bin";

        public static async Task SaveAsync(InstagramSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var provider = new DataProtectionProvider("LOCAL=user");
            var clear = CryptographicBuffer.ConvertStringToBinary(session.ToJsonString(), BinaryStringEncoding.Utf8);
            var encrypted = await provider.ProtectAsync(clear);
            var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                FileName,
                CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBufferAsync(file, encrypted);
        }

        public static async Task<InstagramSession> LoadAsync()
        {
            try
            {
                var file = await ApplicationData.Current.LocalFolder.GetFileAsync(FileName);
                var encrypted = await FileIO.ReadBufferAsync(file);
                var provider = new DataProtectionProvider();
                var clear = await provider.UnprotectAsync(encrypted);
                var json = CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, clear);
                return InstagramSession.FromJsonString(json);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when ((uint)ex.HResult == 0x80070002 || (uint)ex.HResult == 0x80070490)
            {
                return null;
            }
        }

        public static async Task DeleteAsync()
        {
            try
            {
                var file = await ApplicationData.Current.LocalFolder.GetFileAsync(FileName);
                await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
            }
            catch (FileNotFoundException)
            {
            }
            catch (Exception ex) when ((uint)ex.HResult == 0x80070002 || (uint)ex.HResult == 0x80070490)
            {
            }
        }
    }
}

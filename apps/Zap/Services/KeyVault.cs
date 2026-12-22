using System;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;

namespace Zap
{
    // A chave mestra que cifra tudo o que a app guarda fica no cofre de credenciais do sistema,
    // nunca ao lado dos ficheiros cifrados.
    internal static class KeyVault
    {
        private const string Resource = "Zap.MasterKey";
        private const string UserName = "master";
        private const int NotFound = unchecked((int)0x80070490);

        /// <summary>Devolve a chave mestra de 32 bytes; cria-a na primeira vez.</summary>
        public static byte[] GetOrCreateMasterKey(out bool created)
        {
            created = false;
            PasswordVault vault = new PasswordVault();

            PasswordCredential existing = null;
            try { existing = vault.Retrieve(Resource, UserName); }
            catch (Exception ex)
            {
                // A new key is made only when the vault says there is none ("element not found"). Any other failure may be
                // passing: writing a key over the old one would leave everything unreadable, the WhatsApp link included.
                if (ex.HResult != NotFound) throw new InvalidOperationException("Nao consegui ler a chave do cofre; tenta outra vez.", ex);
            }
            if (existing != null)
            {
                existing.RetrievePassword();
                byte[] key = Convert.FromBase64String(existing.Password);
                if (key.Length != 32) throw new InvalidOperationException("A chave guardada no cofre nao esta boa; nada foi alterado.");
                return key;
            }

            byte[] fresh = new byte[32];
            CryptographicBuffer.CopyToByteArray(CryptographicBuffer.GenerateRandom(32), out fresh);
            vault.Add(new PasswordCredential(Resource, UserName, Convert.ToBase64String(fresh)));
            created = true;
            return fresh;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unison.Baileys.Crypto;

namespace Zap.Host.Storage
{
    /// <summary>
    /// Cifra tudo o que passa para o armazenamento com AES-256-GCM. O Unison original guarda as chaves
    /// da sessao e as mensagens em claro; aqui cada ficheiro e cifrado, com o nome do ficheiro como dado
    /// associado, para um ficheiro copiado para outro nome deixar de abrir. A chave mestra vem do
    /// anfitriao (no telemovel, do cofre do sistema) e nunca e guardada junto dos ficheiros.
    /// </summary>
    public sealed class EncryptedStorage : IStorage
    {
        private const string Magic = "Z1:";

        private readonly IStorage _inner;
        private readonly byte[] _key;

        public EncryptedStorage(IStorage inner, byte[] masterKey)
        {
            if (inner == null) throw new ArgumentNullException("inner");
            if (masterKey == null || masterKey.Length != 32) throw new ArgumentException("A chave mestra tem de ter 32 bytes.", "masterKey");
            _inner = inner;
            _key = masterKey;
        }

        public async Task<string> ReadTextAsync(string name)
        {
            string stored = await _inner.ReadTextAsync(name).ConfigureAwait(false);
            if (stored == null) return null;
            if (!stored.StartsWith(Magic, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Ficheiro '" + name + "' nao esta no formato cifrado.");
            }

            byte[] blob = Convert.FromBase64String(stored.Substring(Magic.Length));
            if (blob.Length < 12 + 16) throw new InvalidOperationException("Ficheiro '" + name + "' truncado.");

            byte[] nonce = new byte[12];
            byte[] body = new byte[blob.Length - 12];
            Buffer.BlockCopy(blob, 0, nonce, 0, 12);
            Buffer.BlockCopy(blob, 12, body, 0, body.Length);

            // falha (excecao) se o conteudo foi alterado ou se o ficheiro foi renomeado
            byte[] plain = CryptoUtils.AesGcmDecrypt(body, _key, nonce, Encoding.UTF8.GetBytes(name));
            return Encoding.UTF8.GetString(plain);
        }

        public Task WriteTextAsync(string name, string text)
        {
            byte[] nonce = CryptoUtils.RandomBytes(12);
            byte[] body = CryptoUtils.AesGcmEncrypt(Encoding.UTF8.GetBytes(text ?? string.Empty), _key, nonce, Encoding.UTF8.GetBytes(name));
            byte[] blob = new byte[12 + body.Length];
            Buffer.BlockCopy(nonce, 0, blob, 0, 12);
            Buffer.BlockCopy(body, 0, blob, 12, body.Length);
            return _inner.WriteTextAsync(name, Magic + Convert.ToBase64String(blob));
        }

        public Task DeleteAsync(string name)
        {
            return _inner.DeleteAsync(name);
        }

        public Task<IList<string>> ListAsync(string prefix)
        {
            return _inner.ListAsync(prefix);
        }
    }
}

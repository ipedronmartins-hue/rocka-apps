using System;
using System.Text;
using Unison.Baileys.Crypto;

namespace Zap.Host
{
    /// <summary>
    /// Poll votes travel encrypted with a key derived from the poll's messageSecret (as Baileys' decryptPollVote):
    /// key0 = HMAC(zero32, secret); key = HMAC(key0, msgId|creator|voter|"Poll Vote"|0x01); AES-GCM, aad = msgId\0voter.
    /// </summary>
    internal static class PollCrypto
    {
        private static byte[] Key(byte[] secret, string msgId, string creator, string voter)
        {
            byte[] key0 = CryptoUtils.HmacSha256(secret, new byte[32]);
            byte[] text = Encoding.UTF8.GetBytes(msgId + creator + voter + "Poll Vote");
            byte[] sign = new byte[text.Length + 1];
            Buffer.BlockCopy(text, 0, sign, 0, text.Length);
            sign[text.Length] = 1;
            return CryptoUtils.HmacSha256(sign, key0);
        }

        public static byte[] Decrypt(byte[] secret, string msgId, string creator, string voter, byte[] payload, byte[] iv)
        {
            return CryptoUtils.AesGcmDecrypt(payload, Key(secret, msgId, creator, voter), iv, Encoding.UTF8.GetBytes(msgId + "\0" + voter));
        }

        public static byte[] Encrypt(byte[] secret, string msgId, string creator, string voter, byte[] plain, byte[] iv)
        {
            return CryptoUtils.AesGcmEncrypt(plain, Key(secret, msgId, creator, voter), iv, Encoding.UTF8.GetBytes(msgId + "\0" + voter));
        }

        public static byte[] OptionHash(string name)
        {
            return CryptoUtils.Sha256(Encoding.UTF8.GetBytes(name ?? string.Empty));
        }

        /// <summary>The bare user JID, without the device part ("351...:12@s.whatsapp.net" -> "351...@s.whatsapp.net").</summary>
        public static string Bare(string jid)
        {
            if (string.IsNullOrEmpty(jid)) return jid;
            int at = jid.IndexOf('@');
            int colon = jid.IndexOf(':');
            return colon > 0 && at > colon ? jid.Substring(0, colon) + jid.Substring(at) : jid;
        }
    }
}

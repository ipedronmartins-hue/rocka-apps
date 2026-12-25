using System;
using System.IO;
#if WINDOWS_UWP
using System.Runtime.InteropServices.WindowsRuntime;
#endif
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Cofre
{
    /// <summary>The key stream ciphers of KeePass files. ChaCha20 as in RFC 8439 and Salsa20, with twenty rounds; encrypting and decrypting are the same thing.</summary>
    internal sealed class Fluxo
    {
        private readonly uint[] _s = new uint[16], _w = new uint[16]; private readonly byte[] _b = new byte[64]; private int _at = 64; private readonly bool _salsa;

        public static Fluxo ChaCha(byte[] key, byte[] nonce12)
        {
            Fluxo f = new Fluxo(false); uint[] s = f._s; s[0] = 0x61707865; s[1] = 0x3320646e; s[2] = 0x79622d32; s[3] = 0x6b206574; for (int i = 0; i < 8; i++) s[4 + i] = BitConverter.ToUInt32(key, i * 4); for (int i = 0; i < 3; i++) s[13 + i] = BitConverter.ToUInt32(nonce12, i * 4); return f;
        }
        public static Fluxo Salsa(byte[] key, byte[] nonce8)
        {
            Fluxo f = new Fluxo(true); uint[] s = f._s; s[0] = 0x61707865; s[5] = 0x3320646e; s[10] = 0x79622d32; s[15] = 0x6b206574; for (int i = 0; i < 4; i++) { s[1 + i] = BitConverter.ToUInt32(key, i * 4); s[11 + i] = BitConverter.ToUInt32(key, 16 + i * 4); } s[6] = BitConverter.ToUInt32(nonce8, 0); s[7] = BitConverter.ToUInt32(nonce8, 4); return f;
        }
        private Fluxo(bool salsa) { _salsa = salsa; }

        /// <summary>Changes the bytes where they are.</summary>
        public byte[] Passar(byte[] data) { for (int i = 0; i < data.Length; i++) { if (_at == 64) Next(); data[i] ^= _b[_at++]; } return data; }

        private static uint R(uint x, int n) { return x << n | x >> 32 - n; }
        private void Next()
        {
            uint[] w = _w; Array.Copy(_s, w, 16);
            for (int i = 0; i < 10; i++)
                if (_salsa) { S(w, 0, 4, 8, 12); S(w, 5, 9, 13, 1); S(w, 10, 14, 2, 6); S(w, 15, 3, 7, 11); S(w, 0, 1, 2, 3); S(w, 5, 6, 7, 4); S(w, 10, 11, 8, 9); S(w, 15, 12, 13, 14); }
                else { C(w, 0, 4, 8, 12); C(w, 1, 5, 9, 13); C(w, 2, 6, 10, 14); C(w, 3, 7, 11, 15); C(w, 0, 5, 10, 15); C(w, 1, 6, 11, 12); C(w, 2, 7, 8, 13); C(w, 3, 4, 9, 14); }
            for (int i = 0; i < 16; i++) { uint v = w[i] + _s[i]; _b[i * 4] = (byte)v; _b[i * 4 + 1] = (byte)(v >> 8); _b[i * 4 + 2] = (byte)(v >> 16); _b[i * 4 + 3] = (byte)(v >> 24); }
            _at = 0; if (_salsa) { if (++_s[8] == 0) _s[9]++; } else _s[12]++;
        }
        private static void C(uint[] w, int a, int b, int c, int d) { w[a] += w[b]; w[d] = R(w[d] ^ w[a], 16); w[c] += w[d]; w[b] = R(w[b] ^ w[c], 12); w[a] += w[b]; w[d] = R(w[d] ^ w[a], 8); w[c] += w[d]; w[b] = R(w[b] ^ w[c], 7); }
        private static void S(uint[] w, int a, int b, int c, int d) { w[b] ^= R(w[a] + w[d], 7); w[c] ^= R(w[b] + w[a], 9); w[d] ^= R(w[c] + w[b], 13); w[a] ^= R(w[d] + w[c], 18); }
    }

    internal static class Cifras
    {
        public static byte[] Sha256(params byte[][] parts) { using (SHA256 h = SHA256.Create()) return h.ComputeHash(Junta(parts)); }
        public static byte[] Sha512(params byte[][] parts) { using (SHA512 h = SHA512.Create()) return h.ComputeHash(Junta(parts)); }
        public static byte[] Hmac(byte[] key, params byte[][] parts) { using (HMACSHA256 h = new HMACSHA256(key)) return h.ComputeHash(Junta(parts)); }
        public static byte[] Junta(params byte[][] parts) { if (parts.Length == 1) return parts[0]; int n = 0; foreach (byte[] p in parts) n += p.Length; byte[] r = new byte[n]; n = 0; foreach (byte[] p in parts) { Buffer.BlockCopy(p, 0, r, n, p.Length); n += p.Length; } return r; }
        public static byte[] Parte(byte[] b, int from, int n) { byte[] r = new byte[n]; Buffer.BlockCopy(b, from, r, 0, n); return r; }
        /// <summary>Takes the same time whatever the difference.</summary>
        public static bool Iguais(byte[] a, byte[] b) { if (a.Length != b.Length) return false; int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0; }
        public static byte[] Acaso(int n) { byte[] b = new byte[n]; using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }

        // .NET's own AES falls over in a store app (its constructor finds nothing there), so the phone uses Windows'; the tests run the other, and both open the same files
#if WINDOWS_UWP
        private static Windows.Security.Cryptography.Core.CryptographicKey Key(string how, byte[] key) { return Windows.Security.Cryptography.Core.SymmetricKeyAlgorithmProvider.OpenAlgorithm(how).CreateSymmetricKey(key.AsBuffer()); }
        public static byte[] Aes(byte[] data, byte[] key, byte[] iv, bool encrypt)
        {
            if (!encrypt && (data.Length == 0 || data.Length % 16 != 0)) throw new CryptographicException();
            var k = Key("AES_CBC_PKCS7", key); try { return (encrypt ? Windows.Security.Cryptography.Core.CryptographicEngine.Encrypt(k, data.AsBuffer(), iv.AsBuffer()) : Windows.Security.Cryptography.Core.CryptographicEngine.Decrypt(k, data.AsBuffer(), iv.AsBuffer())).ToArray(); } catch (Exception ex) when (!(ex is OutOfMemoryException)) { throw new CryptographicException(); }
        }
        private static Func<byte[], int, byte[], byte[]> Zeros(byte[] key) { var k = Key("AES_CBC", key); return (iv, n, zero) => { var o = Windows.Security.Cryptography.Core.CryptographicEngine.Encrypt(k, zero.AsBuffer(0, n * 16), iv.AsBuffer()); byte[] last = new byte[16]; o.CopyTo((uint)(n * 16 - 16), last, 0, 16); return last; }; }
#else
        public static byte[] Aes(byte[] data, byte[] key, byte[] iv, bool encrypt)
        {
            using (Aes a = System.Security.Cryptography.Aes.Create()) { a.KeySize = 256; a.Mode = CipherMode.CBC; a.Padding = PaddingMode.PKCS7; using (ICryptoTransform t = encrypt ? a.CreateEncryptor(key, iv) : a.CreateDecryptor(key, iv)) return t.TransformFinalBlock(data, 0, data.Length); }
        }
        private static Func<byte[], int, byte[], byte[]> Zeros(byte[] key) { return (iv, n, zero) => { using (Aes a = System.Security.Cryptography.Aes.Create()) { a.Mode = CipherMode.CBC; a.Padding = PaddingMode.None; using (ICryptoTransform t = a.CreateEncryptor(key, iv)) return Parte(t.TransformFinalBlock(zero, 0, n * 16), n * 16 - 16, 16); } }; }
#endif

        /// <summary>The old way: each half of the key encrypted over and over. Zeros in CBC are just that, many turns to a call.</summary>
        public static byte[] AesKdf(byte[] key32, byte[] seed, ulong rounds, Action<double> progress, CancellationToken stop)
        {
            byte[] both = new byte[32];
            try { Parallel.For(0, 2, half =>
            {
                byte[] block = Parte(key32, half * 16, 16), zero = new byte[65536]; ulong left = rounds; var turn = Zeros(seed);
                while (left > 0) { stop.ThrowIfCancellationRequested(); int n = (int)Math.Min(left, 4096); block = turn(block, n, zero); left -= (ulong)n; if (half == 0 && progress != null) progress(1 - (double)left / rounds); }
                Buffer.BlockCopy(block, 0, both, half * 16, 16);
            }); } catch (AggregateException) { stop.ThrowIfCancellationRequested(); throw; }
            return Sha256(both);
        }
    }

    /// <summary>BLAKE2b, RFC 7693, without a key.</summary>
    internal static class Blake2b
    {
        private static readonly ulong[] IV = { 0x6a09e667f3bcc908, 0xbb67ae8584caa73b, 0x3c6ef372fe94f82b, 0xa54ff53a5f1d36f1, 0x510e527fade682d1, 0x9b05688c2b3e6c1f, 0x1f83d9abfb41bd6b, 0x5be0cd19137e2179 };
        private static readonly byte[] Sigma = { 0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15, 14,10,4,8,9,15,13,6,1,12,0,2,11,7,5,3, 11,8,12,0,5,2,15,13,10,14,3,6,7,1,9,4, 7,9,3,1,13,12,11,14,2,6,5,10,4,0,15,8, 9,0,5,7,2,4,10,15,14,1,11,12,6,8,3,13, 2,12,6,10,0,11,8,3,4,13,7,5,15,14,1,9, 12,5,1,15,14,13,4,10,0,7,6,3,9,2,8,11, 13,11,7,14,12,1,3,9,5,0,15,4,8,6,2,10, 6,15,14,9,11,3,0,8,12,2,13,7,1,4,10,5, 10,2,8,4,7,6,1,5,15,11,9,14,3,12,13,0 };
        private static ulong R(ulong x, int n) { return x >> n | x << 64 - n; }

        public static byte[] Fazer(int size, byte[] data)
        {
            ulong[] h = (ulong[])IV.Clone(), v = new ulong[16], m = new ulong[16]; h[0] ^= 0x01010000UL ^ (ulong)size; int at = 0; byte[] b = new byte[128];
            do
            {
                int n = Math.Min(128, data.Length - at); Array.Clear(b, 0, 128); Buffer.BlockCopy(data, at, b, 0, n); at += n; bool last = at == data.Length; Buffer.BlockCopy(b, 0, m, 0, 128);
                Array.Copy(h, v, 8); Array.Copy(IV, 0, v, 8, 8); v[12] ^= (ulong)at; if (last) v[14] = ~v[14];
                for (int r = 0; r < 12; r++) { int s = r % 10 * 16; G(v, 0, 4, 8, 12, m[Sigma[s]], m[Sigma[s + 1]]); G(v, 1, 5, 9, 13, m[Sigma[s + 2]], m[Sigma[s + 3]]); G(v, 2, 6, 10, 14, m[Sigma[s + 4]], m[Sigma[s + 5]]); G(v, 3, 7, 11, 15, m[Sigma[s + 6]], m[Sigma[s + 7]]); G(v, 0, 5, 10, 15, m[Sigma[s + 8]], m[Sigma[s + 9]]); G(v, 1, 6, 11, 12, m[Sigma[s + 10]], m[Sigma[s + 11]]); G(v, 2, 7, 8, 13, m[Sigma[s + 12]], m[Sigma[s + 13]]); G(v, 3, 4, 9, 14, m[Sigma[s + 14]], m[Sigma[s + 15]]); }
                for (int i = 0; i < 8; i++) h[i] ^= v[i] ^ v[i + 8];
            } while (at < data.Length);
            byte[] o = new byte[64]; Buffer.BlockCopy(h, 0, o, 0, 64); return Cifras.Parte(o, 0, size);
        }
        private static void G(ulong[] v, int a, int b, int c, int d, ulong x, ulong y) { v[a] += v[b] + x; v[d] = R(v[d] ^ v[a], 32); v[c] += v[d]; v[b] = R(v[b] ^ v[c], 24); v[a] += v[b] + y; v[d] = R(v[d] ^ v[a], 16); v[c] += v[d]; v[b] = R(v[b] ^ v[c], 63); }
    }

    /// <summary>Argon2d and Argon2id, RFC 9106. The memory is asked for in pieces of a megabyte: a phone may have it all and still not have it in one stretch.</summary>
    internal static class Argon2
    {
        private const int Piece = 1024;   // blocks of 1 KB in each piece

        public static byte[] Fazer(bool id, byte[] pass, byte[] salt, int turns, int kb, int lanes, int version, int size, byte[] secret, byte[] about, Action<double> progress, CancellationToken stop)
        {
            secret = secret ?? new byte[0]; about = about ?? new byte[0]; int type = id ? 2 : 0, seg = kb / (4 * lanes), q = seg * 4, all = q * lanes; if (seg < 2 || turns < 1) throw new ArgumentException();
            byte[] h0 = Blake2b.Fazer(64, Cifras.Junta(L(lanes), L(size), L(kb), L(turns), L(version), L(type), L(pass.Length), pass, L(salt.Length), salt, L(secret.Length), secret, L(about.Length), about));
            ulong[][] mem = new ulong[(all + Piece - 1) / Piece][]; for (int i = 0; i < mem.Length; i++) mem[i] = new ulong[Math.Min(Piece, all - i * Piece) * 128];
            for (int l = 0; l < lanes; l++) for (int i = 0; i < 2; i++) { byte[] b = Long(1024, Cifras.Junta(h0, L(i), L(l))); int at = l * q + i; Buffer.BlockCopy(b, 0, mem[at / Piece], at % Piece * 1024, 1024); }
            int steps = 0;
            for (int t = 0; t < turns; t++) for (int s = 0; s < 4; s++)
            {
                int turn = t, slice = s; stop.ThrowIfCancellationRequested();
                if (lanes == 1) Fill(mem, type, turns, turn, slice, 0, lanes, seg, q, version, stop); else try { Parallel.For(0, lanes, l => Fill(mem, type, turns, turn, slice, l, lanes, seg, q, version, stop)); } catch (AggregateException) { stop.ThrowIfCancellationRequested(); throw; }
                if (progress != null) progress(++steps / (4.0 * turns));
            }
            ulong[] x = new ulong[128]; for (int l = 0; l < lanes; l++) { int at = l * q + q - 1; ulong[] p = mem[at / Piece]; int o = at % Piece * 128; for (int i = 0; i < 128; i++) x[i] ^= p[o + i]; }
            byte[] end = new byte[1024]; Buffer.BlockCopy(x, 0, end, 0, 1024); foreach (ulong[] p in mem) Array.Clear(p, 0, p.Length); return Long(size, end);
        }
        private static byte[] L(int v) { return BitConverter.GetBytes(v); }

        private static byte[] Long(int size, byte[] data)
        {
            data = Cifras.Junta(L(size), data); if (size <= 64) return Blake2b.Fazer(size, data); byte[] o = new byte[size], v = Blake2b.Fazer(64, data); int at = 0;
            while (size - at > 64) { Buffer.BlockCopy(v, 0, o, at, 32); at += 32; v = Blake2b.Fazer(Math.Min(64, size - at), v); }
            Buffer.BlockCopy(v, 0, o, at, size - at); return o;
        }

        private static unsafe void Fill(ulong[][] mem, int type, int turns, int turn, int slice, int lane, int lanes, int seg, int q, int version, CancellationToken stop)
        {
            bool fixedOrder = type == 2 && turn == 0 && slice < 2; ulong[] inA = new ulong[128], addr = new ulong[128], zero = new ulong[128], tmp = new ulong[256];
            fixed (ulong* pin = inA, pad = addr, pz = zero, pt = tmp)
            {
                if (fixedOrder) { pin[0] = (ulong)turn; pin[1] = (ulong)lane; pin[2] = (ulong)slice; pin[3] = (ulong)(q * lanes); pin[4] = (ulong)turns; pin[5] = (ulong)type; }
                int first = turn == 0 && slice == 0 ? 2 : 0; if (fixedOrder && first == 2) { pin[6]++; Mix(pz, pin, pad, pt, false); Mix(pz, pad, pad, pt, false); }
                for (int i = first; i < seg; i++)
                {
                    if ((i & 1023) == 0) stop.ThrowIfCancellationRequested();
                    int col = slice * seg + i, cur = lane * q + col, prev = col == 0 ? cur + q - 1 : cur - 1; ulong j;
                    fixed (ulong* pp = &mem[prev / Piece][prev % Piece * 128], pc = &mem[cur / Piece][cur % Piece * 128])
                    {
                        if (fixedOrder) { if ((i & 127) == 0) { pin[6]++; Mix(pz, pin, pad, pt, false); Mix(pz, pad, pad, pt, false); } j = pad[i & 127]; } else j = pp[0];
                        int other = turn == 0 && slice == 0 ? lane : (int)((uint)(j >> 32) % (uint)lanes), area = turn == 0 ? (other == lane ? col - 1 : slice * seg - (i == 0 ? 1 : 0)) : q - seg + (other == lane ? i - 1 : i == 0 ? -1 : 0);
                        ulong x = (uint)j; x = x * x >> 32; int z = area - 1 - (int)((ulong)area * x >> 32), start = turn > 0 && slice != 3 ? (slice + 1) * seg : 0, rf = other * q + (int)(((long)start + z) % q);
                        fixed (ulong* pr = &mem[rf / Piece][rf % Piece * 128]) Mix(pp, pr, pc, pt, turn > 0 && version >= 0x13);
                    }
                }
            }
        }

        private static unsafe void Mix(ulong* a, ulong* b, ulong* to, ulong* t, bool over)
        {
            ulong* r = t, z = t + 128; for (int i = 0; i < 128; i++) r[i] = z[i] = a[i] ^ b[i];
            for (int i = 0; i < 8; i++) { ulong* p = z + i * 16; P(p, p + 1, p + 2, p + 3, p + 4, p + 5, p + 6, p + 7, p + 8, p + 9, p + 10, p + 11, p + 12, p + 13, p + 14, p + 15); }
            for (int i = 0; i < 8; i++) { ulong* p = z + i * 2; P(p, p + 1, p + 16, p + 17, p + 32, p + 33, p + 48, p + 49, p + 64, p + 65, p + 80, p + 81, p + 96, p + 97, p + 112, p + 113); }
            if (over) for (int i = 0; i < 128; i++) to[i] ^= r[i] ^ z[i]; else for (int i = 0; i < 128; i++) to[i] = r[i] ^ z[i];
        }
        private static unsafe void P(ulong* a, ulong* b, ulong* c, ulong* d, ulong* e, ulong* f, ulong* g, ulong* h, ulong* i, ulong* j, ulong* k, ulong* l, ulong* m, ulong* n, ulong* o, ulong* p) { G(a, e, i, m); G(b, f, j, n); G(c, g, k, o); G(d, h, l, p); G(a, f, k, p); G(b, g, l, m); G(c, h, i, n); G(d, e, j, o); }
        private static unsafe void G(ulong* pa, ulong* pb, ulong* pc, ulong* pd)
        {
            ulong a = *pa, b = *pb, c = *pc, d = *pd;
            a += b + 2 * ((ulong)(uint)a * (uint)b); d ^= a; d = d >> 32 | d << 32; c += d + 2 * ((ulong)(uint)c * (uint)d); b ^= c; b = b >> 24 | b << 40;
            a += b + 2 * ((ulong)(uint)a * (uint)b); d ^= a; d = d >> 16 | d << 48; c += d + 2 * ((ulong)(uint)c * (uint)d); b ^= c; b = b >> 63 | b << 1;
            *pa = a; *pb = b; *pc = c; *pd = d;
        }
    }
}

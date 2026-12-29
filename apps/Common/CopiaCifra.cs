using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Data.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage.Streams;

namespace Rocka
{
    /// <summary>Something wrong with a backup, in words for the person.</summary>
    public sealed class CopiaErro : Exception
    {
        /// <summary>The password did not open the file (or the file's first part was changed: the two cannot be told apart).</summary>
        public bool Password;
        public CopiaErro(string words) : base(words) { }
    }

    /// <summary>
    /// The encryption of a backup (docs/futuro-plano.md, phase 1), all with Windows' own functions. A random key per backup; from it one key per
    /// app; everything in blocks of 1 MB with AES-256-GCM, each with a random nonce of its own. A block also authenticates the app, the file, its
    /// place and how many there are, so none can be swapped, dropped or repeated without being noticed.
    /// </summary>
    public static class CopiaCifra
    {
        public const int Block = 1024 * 1024;
        private const int Nonce = 12, Tag = 16;
        public const int Extra = Nonce + Tag;

        public static byte[] Random(int n) { return CryptographicBuffer.GenerateRandom((uint)n).ToArray(); }

        /// <summary>The key of one app (or of the index), from the backup's own.</summary>
        public static byte[] KeyFor(byte[] master, string who)
        {
            MacAlgorithmProvider mac = MacAlgorithmProvider.OpenAlgorithm(MacAlgorithmNames.HmacSha256);
            return CryptographicEngine.Sign(mac.CreateKey(master.AsBuffer()), Encoding.UTF8.GetBytes("rocka-copia-1|" + who).AsBuffer()).ToArray();
        }

        public static byte[] FromPassword(string password, byte[] salt, int turns)
        {
            KeyDerivationAlgorithmProvider kdf = KeyDerivationAlgorithmProvider.OpenAlgorithm(KeyDerivationAlgorithmNames.Pbkdf2Sha256);
            // composed letters: the same "ã" typed on two keyboards gives the same key
            IBuffer words = CryptographicBuffer.ConvertStringToBinary(Compose(password), BinaryStringEncoding.Utf8);
            return CryptographicEngine.DeriveKeyMaterial(kdf.CreateKey(words), KeyDerivationParameters.BuildForPbkdf2(salt.AsBuffer(), (uint)turns), 32).ToArray();
        }

        private static string Compose(string s) { return (s ?? string.Empty).Normalize(NormalizationForm.FormC); }

        /// <summary>Never of nothing: Windows does not open an empty text again (an empty file is a part of no blocks).</summary>
        public static byte[] Seal(byte[] key, byte[] plain, string about)
        {
            byte[] nonce = Random(Nonce);
            EncryptedAndAuthenticatedData e = CryptographicEngine.EncryptAndAuthenticate(Key(key), plain.AsBuffer(), nonce.AsBuffer(), Encoding.UTF8.GetBytes(about).AsBuffer());
            byte[] all = new byte[Extra + plain.Length];
            nonce.CopyTo(all, 0);
            e.AuthenticationTag.ToArray().CopyTo(all, Nonce);
            e.EncryptedData.ToArray().CopyTo(all, Extra);
            return all;
        }

        /// <summary>Null when the key is not the right one or anything was changed.</summary>
        public static byte[] Open(byte[] key, byte[] sealedBytes, string about)
        {
            if (sealedBytes == null || sealedBytes.Length <= Extra) return null;
            try
            {
                IBuffer plain = CryptographicEngine.DecryptAndAuthenticate(Key(key), sealedBytes.AsBuffer(Extra, sealedBytes.Length - Extra), sealedBytes.AsBuffer(0, Nonce), sealedBytes.AsBuffer(Nonce, Tag), Encoding.UTF8.GetBytes(about).AsBuffer());
                return plain == null ? null : plain.ToArray();
            }
            catch (Exception) { return null; }
        }

        private static CryptographicKey Key(byte[] key) { return SymmetricKeyAlgorithmProvider.OpenAlgorithm(SymmetricAlgorithmNames.AesGcm).CreateSymmetricKey(key.AsBuffer()); }

        private static string About(string app, string file, long i, long count) { return "1|" + app + "|" + file + "|" + i + "|" + count; }

        public static long SealedSize(long plain) { return plain + Extra * Count(plain, Block); }
        private static long Count(long size, long block) { return (size + block - 1) / block; }

        public static void SealStream(byte[] key, Stream from, long length, Stream to, string app, string file)
        {
            long count = Count(length, Block);
            for (long i = 0; i < count; i++)
            {
                byte[] plain = Take(from, (int)Math.Min(Block, length - i * Block));
                byte[] s = Seal(key, plain, About(app, file, i, count));
                to.Write(s, 0, s.Length);
            }
        }

        /// <summary>Opens a sealed part of this length; with no place to write to it only checks it.</summary>
        public static void OpenStream(byte[] key, Stream from, long sealedLength, Stream to, string app, string file)
        {
            const int Whole = Block + Extra;
            long count = Count(sealedLength, Whole);
            for (long i = 0; i < count; i++)
            {
                byte[] plain = Open(key, Take(from, (int)Math.Min(Whole, sealedLength - i * Whole)), About(app, file, i, count));
                if (plain == null) throw Damaged();
                if (to != null) to.Write(plain, 0, plain.Length);
            }
        }

        public static CopiaErro Damaged() { return new CopiaErro(Falhas.T("O ficheiro da cópia está estragado ou incompleto. Nada foi mudado.", "The backup file is damaged or incomplete. Nothing was changed.")); }

        internal static byte[] Take(Stream s, int n)
        {
            if (n < 0) throw Damaged();
            byte[] b = new byte[n];
            for (int at = 0; at < n;)
            {
                int got = s.Read(b, at, n - at);
                if (got <= 0) throw Damaged();
                at += got;
            }
            return b;
        }
    }

    /// <summary>What closes a backup: the key made from the password, with the salt and the turns that make it again. The password cannot be had back from it.</summary>
    public sealed class CopiaFecho
    {
        public byte[] Salt, Key;
        public int Turns;
        public static CopiaFecho From(string password, int turns)
        {
            byte[] salt = CopiaCifra.Random(16);
            return new CopiaFecho { Salt = salt, Turns = turns, Key = CopiaCifra.FromPassword(password, salt, turns) };
        }
    }

    /// <summary>One backup in the Drive, as the tidying sees it.</summary>
    public sealed class CopiaLa
    {
        public string Id;
        public DateTimeOffset When;
        public bool Whole;     // no app failed
        public int Items;
    }

    /// <summary>Which backups stay. No internet: tested on the PC.</summary>
    public static class CopiaArrumar
    {
        /// <summary>
        /// The ones to throw away. Stay: the 7 newest whole ones, the newest whole one of each of the 6 months before, the 5 newest that are
        /// not whole, and always the one with the most in it: a phone that lost its things must not push out the backup that still has them.
        /// </summary>
        public static List<CopiaLa> Fora(IEnumerable<CopiaLa> all, DateTimeOffset now)
        {
            List<CopiaLa> list = all.OrderByDescending(c => c.When).ToList(), whole = list.Where(c => c.Whole).ToList();
            HashSet<CopiaLa> stay = new HashSet<CopiaLa>(whole.Take(7));
            foreach (var month in whole.Where(c => c.When > now.AddMonths(-6)).GroupBy(c => c.When.Year * 12 + c.When.Month)) stay.Add(month.First());
            foreach (CopiaLa c in list.Where(c => !c.Whole).Take(5)) stay.Add(c);
            CopiaLa most = list.OrderByDescending(c => c.Items).FirstOrDefault();   // of two with the same, the newest
            if (most != null) stay.Add(most);
            return list.Where(c => !stay.Contains(c)).ToList();
        }
    }

    /// <summary>One sealed part of the backup: what an app gave (file "dados") or one of its files.</summary>
    public sealed class CopiaParte
    {
        public string App, File;
        public long Size;      // sealed
        internal long At;
    }

    /// <summary>
    /// The backup file: "ROCKACP1", the header (salt, turns, the backup's key closed with the password's), the sealed index, and the parts in the
    /// index's order, already sealed by each app. The index authenticates the header and says every part and its size.
    /// </summary>
    public sealed class CopiaFicheiro
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("ROCKACP1");
        public const int Version = 1;
        public const int LeastTurns = 300000, MostTurns = 5000000;

        public byte[] Master;
        public JsonObject Index;
        public readonly List<CopiaParte> Parts = new List<CopiaParte>();
        private Stream _from;

        public static void Write(Stream to, string password, int turns, byte[] master, JsonObject index, IList<CopiaParte> parts, Func<CopiaParte, Stream> open)
        {
            Write(to, CopiaFecho.From(password, turns), master, index, parts, open);
        }

        public static void Write(Stream to, CopiaFecho with, byte[] master, JsonObject index, IList<CopiaParte> parts, Func<CopiaParte, Stream> open)
        {
            JsonObject head = new JsonObject();
            head["v"] = JsonValue.CreateNumberValue(Version);
            head["sal"] = JsonValue.CreateStringValue(Convert.ToBase64String(with.Salt));
            head["voltas"] = JsonValue.CreateNumberValue(with.Turns);
            head["chave"] = JsonValue.CreateStringValue(Convert.ToBase64String(CopiaCifra.Seal(with.Key, master, "chave")));
            string headText = head.Stringify();
            JsonArray list = new JsonArray();
            foreach (CopiaParte p in parts)
            {
                JsonObject o = new JsonObject();
                o["app"] = JsonValue.CreateStringValue(p.App);
                o["f"] = JsonValue.CreateStringValue(p.File);
                o["n"] = JsonValue.CreateNumberValue(p.Size);
                list.Add(o);
            }
            index["partes"] = list;
            byte[] sealedIndex = CopiaCifra.Seal(CopiaCifra.KeyFor(master, "indice"), Encoding.UTF8.GetBytes(index.Stringify()), headText);
            to.Write(Magic, 0, Magic.Length);
            WriteBlock(to, Encoding.UTF8.GetBytes(headText));
            WriteBlock(to, sealedIndex);
            byte[] buffer = new byte[81920];
            foreach (CopiaParte p in parts)
                using (Stream s = open(p))
                {
                    long done = 0;
                    for (int got; (got = s.Read(buffer, 0, buffer.Length)) > 0; done += got) to.Write(buffer, 0, got);
                    if (done != p.Size) throw new CopiaErro(Falhas.T("Uma das partes mudou a meio da cópia. Tenta outra vez.", "One of the parts changed during the backup. Try again."));
                }
            to.Flush();
        }

        /// <summary>Opens the file with the password. Nothing of the parts is read yet: see VerifyAll.</summary>
        public static CopiaFicheiro Read(Stream from, string password) { return Read(from, (salt, turns) => CopiaCifra.FromPassword(password, salt, turns)); }

        /// <summary>The same with the key at hand: what a backup made without the person is checked with.</summary>
        public static CopiaFicheiro Read(Stream from, CopiaFecho with) { return Read(from, (salt, turns) => with.Key); }

        private static CopiaFicheiro Read(Stream from, Func<byte[], int, byte[]> key)
        {
            byte[] magic = new byte[Magic.Length];
            int n = 0;
            for (int got; n < magic.Length && (got = from.Read(magic, n, magic.Length - n)) > 0;) n += got;
            if (n < magic.Length || !magic.SequenceEqual(Magic)) throw new CopiaErro(Falhas.T("Este ficheiro não é uma cópia de segurança destas apps.", "This file is not a backup of these apps."));
            string headText = Encoding.UTF8.GetString(ReadBlock(from, 4096));
            JsonObject head;
            if (!JsonObject.TryParse(headText, out head)) throw CopiaCifra.Damaged();
            if (head.GetNamedNumber("v", 0) > Version) throw new CopiaErro(Falhas.T("Esta cópia foi feita por uma versão mais nova. Atualiza primeiro esta app.", "This backup was made by a newer version. Update this app first."));
            byte[] salt, wrapped;
            double turns = head.GetNamedNumber("voltas", 0);
            try { salt = Convert.FromBase64String(head.GetNamedString("sal", string.Empty)); wrapped = Convert.FromBase64String(head.GetNamedString("chave", string.Empty)); }
            catch (FormatException) { throw CopiaCifra.Damaged(); }
            if (salt.Length != 16 || turns < LeastTurns || turns > MostTurns) throw CopiaCifra.Damaged();
            CopiaFicheiro c = new CopiaFicheiro { _from = from };
            c.Master = CopiaCifra.Open(key(salt, (int)turns), wrapped, "chave");
            if (c.Master == null || c.Master.Length != 32) throw new CopiaErro(Falhas.T("A palavra-passe não abre esta cópia.", "The password does not open this backup.")) { Password = true };
            byte[] index = CopiaCifra.Open(CopiaCifra.KeyFor(c.Master, "indice"), ReadBlock(from, 4 * 1024 * 1024), headText);
            JsonObject root;
            if (index == null || !JsonObject.TryParse(Encoding.UTF8.GetString(index), out root)) throw CopiaCifra.Damaged();
            c.Index = root;
            long at = from.Position;
            foreach (IJsonValue v in root.GetNamedArray("partes", new JsonArray()))
            {
                JsonObject o = v.GetObject();
                CopiaParte p = new CopiaParte { App = o.GetNamedString("app"), File = o.GetNamedString("f"), Size = (long)o.GetNamedNumber("n"), At = at };
                if (p.Size < 0 || (p.Size > 0 && p.Size <= CopiaCifra.Extra)) throw CopiaCifra.Damaged();
                at += p.Size;
                c.Parts.Add(p);
            }
            if (from.Length != at) throw CopiaCifra.Damaged();
            return c;
        }

        /// <summary>Checks every byte of every part. Throws at the first that is not as it was written.</summary>
        public void VerifyAll(Action<int> progress = null)
        {
            for (int i = 0; i < Parts.Count; i++)
            {
                CopiaParte p = Parts[i];
                _from.Position = p.At;
                CopiaCifra.OpenStream(CopiaCifra.KeyFor(Master, p.App), _from, p.Size, null, p.App, p.File);
                if (progress != null) progress(i + 1);
            }
        }

        /// <summary>Copies one part out, still sealed: only its app opens it.</summary>
        public void Extract(CopiaParte p, Stream to)
        {
            _from.Position = p.At;
            byte[] buffer = new byte[81920];
            for (long left = p.Size; left > 0;)
            {
                int got = _from.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (got <= 0) throw CopiaCifra.Damaged();
                to.Write(buffer, 0, got);
                left -= got;
            }
        }

        private static void WriteBlock(Stream to, byte[] b) { to.Write(BitConverter.GetBytes(b.Length), 0, 4); to.Write(b, 0, b.Length); }

        private static byte[] ReadBlock(Stream from, int most)
        {
            int n = BitConverter.ToInt32(CopiaCifra.Take(from, 4), 0);
            if (n <= 0 || n > most) throw CopiaCifra.Damaged();
            return CopiaCifra.Take(from, n);
        }
    }

    /// <summary>What restoring one list would do, or did.</summary>
    public sealed class CopiaJuncao
    {
        public readonly List<JsonObject> Add = new List<JsonObject>();
        public readonly List<JsonObject> Before = new List<JsonObject>(), After = new List<JsonObject>();   // the ones replaced, in pairs
        public int Same;
    }

    /// <summary>Joining what comes in a backup with what the phone has, and taking it back. No files, no screen: tested on the PC.</summary>
    public static class CopiaJuntar
    {
        /// <summary>
        /// What is only on the phone stays; what is only in the backup comes in; what is in both stays as the phone has it, unless
        /// "newer" says the backup's is.
        /// </summary>
        public static CopiaJuncao Plan(IEnumerable<JsonObject> mine, IEnumerable<JsonObject> theirs, Func<JsonObject, string> key, Func<JsonObject, JsonObject, bool> newer)
        {
            Dictionary<string, JsonObject> have = ByKey(mine, key);
            CopiaJuncao j = new CopiaJuncao();
            foreach (KeyValuePair<string, JsonObject> t in ByKey(theirs, key))
            {
                JsonObject m;
                if (!have.TryGetValue(t.Key, out m)) j.Add.Add(t.Value);
                else if (newer != null && newer(m, t.Value) && Canon(m) != Canon(t.Value)) { j.Before.Add(m); j.After.Add(t.Value); }
                else j.Same++;
            }
            return j;
        }

        /// <summary>
        /// Taking a restore back: what it brought goes away and what it replaced returns, but only where nobody touched it since.
        /// "Put" is to be written over, "gone" to be removed (by key).
        /// </summary>
        public static void Undo(IEnumerable<JsonObject> now, IEnumerable<JsonObject> added, IList<JsonObject> before, IList<JsonObject> after, Func<JsonObject, string> key, List<JsonObject> put, List<string> gone)
        {
            Dictionary<string, JsonObject> have = ByKey(now, key);
            JsonObject m;
            foreach (JsonObject a in added) if (have.TryGetValue(key(a), out m) && Canon(m) == Canon(a)) gone.Add(key(a));
            for (int i = 0; i < before.Count; i++) if (have.TryGetValue(key(before[i]), out m) && Canon(m) == Canon(after[i])) put.Add(before[i]);
        }

        // in the order they come; the first of two with the same key counts, and one without a key is nobody's
        private static Dictionary<string, JsonObject> ByKey(IEnumerable<JsonObject> list, Func<JsonObject, string> key)
        {
            Dictionary<string, JsonObject> d = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            foreach (JsonObject o in list)
            {
                string k = key(o);
                if (!string.IsNullOrEmpty(k) && !d.ContainsKey(k)) d[k] = o;
            }
            return d;
        }

        /// <summary>The same text for the same content, whatever the order of the names.</summary>
        public static string Canon(IJsonValue v)
        {
            if (v.ValueType == JsonValueType.Object)
            {
                JsonObject o = v.GetObject();
                return "{" + string.Join(",", o.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => JsonValue.CreateStringValue(k).Stringify() + ":" + Canon(o[k]))) + "}";
            }
            if (v.ValueType == JsonValueType.Array) return "[" + string.Join(",", v.GetArray().Select(Canon)) + "]";
            return v.Stringify();
        }
    }
}

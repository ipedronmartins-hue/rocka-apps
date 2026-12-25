using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace Cofre
{
    internal enum Porque { NaoE, Versao, Cifra, Memoria, Senha, Estragado, SoLer }
    internal sealed class Recusa : Exception { public readonly Porque Que; public Recusa(Porque q) : base(q.ToString()) { Que = q; } }

    /// <summary>
    /// A KeePass file: version 4 to read and to write, 3.1 only to read. What this app does not know (fields, icons, history, other programs' data) stays as it came,
    /// because the XML is changed where it is and never made again from a model of ours. In memory the values are plain; on disk the protected ones are again under their own key.
    /// </summary>
    internal sealed class Kdbx
    {
        private const uint Sig1 = 0x9AA2D903, Sig2 = 0xB54BFB67; private const int Most = 96 * 1048576;
        private static readonly byte[] AesId = Hex("31C1F2E6BF714350BE5805216AFC5AFF"), ChaChaId = Hex("D6038A2B8B6F4CB5A524339A31DBB59A"), KdfAes3 = Hex("C9D9F39A628A4460BF740D08C18A4FEA"), KdfAes4 = Hex("7C02BB8279A74AC0927D114A00648238"), KdfD = Hex("EF636DDF8C29444B91F7A9A403E30A0C"), KdfId = Hex("9E298B1956DB4773B23DFC3EC6F0A1E6");
        private uint _version; private List<KeyValuePair<byte, byte[]>> _head, _inner; private byte[] _made;   // the key after its long way: kept so that saving does not walk it again
        public XDocument Xml; /// <summary>3.1 is read, and so is a 4 newer than the ones known: neither is written.</summary>
        public bool SoLer { get { return _version >> 16 != 4 || (_version & 0xFFFF) > 1; } } private bool Velho { get { return _version >> 16 < 4; } }

        // ---- the key ----

        /// <summary>What the person knows and, if there is one, the file they have.</summary>
        public static byte[] Chave(string password, byte[] keyFile)
        {
            List<byte[]> p = new List<byte[]>(); if (!string.IsNullOrEmpty(password)) p.Add(Cifras.Sha256(Encoding.UTF8.GetBytes(password))); else if (keyFile == null) p.Add(Cifras.Sha256(new byte[0])); if (keyFile != null) p.Add(Ficheiro(keyFile)); return Cifras.Sha256(Cifras.Junta(p.ToArray()));
        }
        private static byte[] Ficheiro(byte[] f)
        {
            string s = f.Length < 65536 ? Encoding.UTF8.GetString(f, 0, f.Length).TrimStart('\uFEFF').Trim() : "";
            if (s.StartsWith("<", StringComparison.Ordinal))
                try
                {
                    XElement x = Ler(f).Root; XElement k = x.Name == "KeyFile" && x.Element("Key") != null ? x.Element("Key").Element("Data") : null;
                    if (k != null)
                    {
                        string v = (string)x.Element("Meta").Element("Version") ?? ""; if (!v.StartsWith("2", StringComparison.Ordinal)) return Convert.FromBase64String(k.Value.Trim());
                        byte[] d = Hex(new string(k.Value.Where(c => !char.IsWhiteSpace(c)).ToArray())); string h = (string)k.Attribute("Hash"); if (h != null && !Cifras.Iguais(Cifras.Parte(Cifras.Sha256(d), 0, 4), Hex(h))) throw new Recusa(Porque.Estragado); return d;
                    }
                }
                catch (XmlException) { } catch (FormatException) { } catch (NullReferenceException) { }
            if (f.Length == 32) return f; if (f.Length == 64 && s.Length == 64 && s.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F')) return Hex(s); return Cifras.Sha256(f);
        }
        internal static byte[] Hex(string s) { if (s.Length % 2 == 1) throw new FormatException(); byte[] b = new byte[s.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = byte.Parse(s.Substring(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture); return b; }

        // ---- opening ----

        /// <param name="memory">How many bytes the way of the key may take on this device.</param>
        public static Kdbx Abrir(byte[] file, byte[] key, long memory, Action<double> progress, CancellationToken stop) { return Abrir(file, key, null, memory, progress, stop); }

        private static Kdbx Abrir(byte[] file, byte[] key, byte[] made, long memory, Action<double> progress, CancellationToken stop)
        {
            try
            {
                using (MemoryStream s = new MemoryStream(file)) using (BinaryReader r = new BinaryReader(s))
                {
                    if (file.Length < 12 || r.ReadUInt32() != Sig1 || r.ReadUInt32() != Sig2) throw new Recusa(Porque.NaoE);
                    Kdbx k = new Kdbx { _version = r.ReadUInt32(), _head = new List<KeyValuePair<byte, byte[]>>(), _inner = new List<KeyValuePair<byte, byte[]>>() }; uint major = k._version >> 16; if (major != 4 && major != 3) throw new Recusa(Porque.Versao);
                    byte id; do { id = r.ReadByte(); byte[] v = Bytes(r, major == 4 ? r.ReadInt32() : r.ReadUInt16()); k._head.Add(new KeyValuePair<byte, byte[]>(id, v)); } while (id != 0);
                    byte[] head = Cifras.Parte(file, 0, (int)s.Position), cipher = k.Head(2), seed = k.Head(4), iv = k.Head(7); bool zip = BitConverter.ToInt32(k.Head(3), 0) == 1, cha = cipher.SequenceEqual(ChaChaId); if (!cha && !cipher.SequenceEqual(AesId)) throw new Recusa(Porque.Cifra); if (seed.Length != 32 || iv.Length != (cha ? 12 : 16)) throw new Recusa(Porque.Estragado);
                    if (major == 4 && !Cifras.Iguais(Bytes(r, 32), Cifras.Sha256(head))) throw new Recusa(Porque.Estragado);
                    k._made = made ?? k.Caminho(key, memory, progress, stop); byte[] real = Cifras.Sha256(seed, k._made), xml; Fluxo inner;
                    if (major == 4)
                    {
                        byte[] mac = Cifras.Sha512(seed, k._made, new byte[] { 1 }); if (!Cifras.Iguais(Bytes(r, 32), Cifras.Hmac(MacKey(mac, ulong.MaxValue), head))) throw new Recusa(Porque.Senha);
                        MemoryStream body = new MemoryStream(); for (ulong i = 0; ; i++) { byte[] h = Bytes(r, 32); int n = r.ReadInt32(); byte[] d = Bytes(r, n); if (!Cifras.Iguais(h, Cifras.Hmac(MacKey(mac, i), BitConverter.GetBytes(i), BitConverter.GetBytes(n), d))) throw new Recusa(Porque.Estragado); if (n == 0) break; body.Write(d, 0, n); }
                        byte[] plain = cha ? Fluxo.ChaCha(real, iv).Passar(body.ToArray()) : Cifras.Aes(body.ToArray(), real, iv, false); if (zip) plain = Abre(plain);
                        using (MemoryStream p = new MemoryStream(plain)) using (BinaryReader q = new BinaryReader(p)) { do { id = q.ReadByte(); k._inner.Add(new KeyValuePair<byte, byte[]>(id, Bytes(q, q.ReadInt32()))); } while (id != 0); xml = Cifras.Parte(plain, (int)p.Position, plain.Length - (int)p.Position); }
                        inner = Dentro(BitConverter.ToInt32(k.Inner(1), 0), k.Inner(2));
                    }
                    else
                    {
                        byte[] plain; byte[] left = Bytes(r, (int)(s.Length - s.Position)); if (left.Length == 0 || !cha && left.Length % 16 != 0) throw new Recusa(Porque.Estragado); try { plain = cha ? Fluxo.ChaCha(real, iv).Passar(left) : Cifras.Aes(left, real, iv, false); } catch (CryptographicException) { throw new Recusa(Porque.Senha); }
                        byte[] start = k.Head(9); if (plain.Length < 32 || !Cifras.Iguais(Cifras.Parte(plain, 0, 32), start)) throw new Recusa(Porque.Senha); MemoryStream body = new MemoryStream();
                        using (MemoryStream p = new MemoryStream(plain)) using (BinaryReader q = new BinaryReader(p)) { p.Position = 32; while (true) { q.ReadUInt32(); byte[] h = Bytes(q, 32), d = Bytes(q, q.ReadInt32()); if (d.Length == 0) break; if (!Cifras.Iguais(h, Cifras.Sha256(d))) throw new Recusa(Porque.Estragado); body.Write(d, 0, d.Length); } }
                        xml = zip ? Abre(body.ToArray()) : body.ToArray(); inner = Dentro(BitConverter.ToInt32(k.Head(10), 0), k.Head(8));
                    }
                    k.Xml = Ler(xml); foreach (XElement e in Guardados(k.Xml)) { byte[] b = Convert.FromBase64String(e.Value); if (inner != null) inner.Passar(b); e.Value = e.Name == "Value" ? Encoding.UTF8.GetString(b, 0, b.Length) : Convert.ToBase64String(b); }
                    if (k.Raiz == null) throw new Recusa(Porque.Estragado); return k;
                }
            }
            catch (EndOfStreamException) { throw new Recusa(Porque.Estragado); } catch (CryptographicException) { throw new Recusa(Porque.Estragado); } catch (XmlException) { throw new Recusa(Porque.Estragado); } catch (FormatException) { throw new Recusa(Porque.Estragado); } catch (InvalidDataException) { throw new Recusa(Porque.Estragado); } catch (ArgumentException) { throw new Recusa(Porque.Estragado); } catch (OutOfMemoryException) { throw new Recusa(Porque.Memoria); }
        }

        private static byte[] Bytes(BinaryReader r, int n) { if (n < 0 || n > r.BaseStream.Length - r.BaseStream.Position) throw new EndOfStreamException(); return r.ReadBytes(n); }
        private byte[] Head(byte id) { foreach (var x in _head) if (x.Key == id) return x.Value; throw new Recusa(Porque.Estragado); }
        private byte[] Inner(byte id) { foreach (var x in _inner) if (x.Key == id) return x.Value; throw new Recusa(Porque.Estragado); }
        private static byte[] MacKey(byte[] mac, ulong i) { return Cifras.Sha512(BitConverter.GetBytes(i), mac); }
        private static byte[] Abre(byte[] b) { using (GZipStream g = new GZipStream(new MemoryStream(b), CompressionMode.Decompress)) using (MemoryStream o = new MemoryStream()) { byte[] t = new byte[65536]; int n; while ((n = g.Read(t, 0, t.Length)) > 0) { o.Write(t, 0, n); if (o.Length > Most) throw new Recusa(Porque.Memoria); } return o.ToArray(); } }
        private static IEnumerable<XElement> Guardados(XDocument x) { return x.Descendants().Where(e => { XAttribute a = e.Attribute("Protected"); return a != null && string.Equals(a.Value, "True", StringComparison.OrdinalIgnoreCase); }).ToList(); }   // in the order they are written: the key stream runs through them all
        private static Fluxo Dentro(int id, byte[] key)
        {
            if (id == 0) return null; if (id == 2) return Fluxo.Salsa(Cifras.Sha256(key), Hex("E830094B97205D2A")); if (id != 3) throw new Recusa(Porque.Cifra); byte[] h = Cifras.Sha512(key); return Fluxo.ChaCha(Cifras.Parte(h, 0, 32), Cifras.Parte(h, 32, 12));
        }
        private static XDocument Ler(byte[] b) { using (XmlReader r = XmlReader.Create(new MemoryStream(b), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = false })) return XDocument.Load(r, LoadOptions.PreserveWhitespace); }

        private byte[] Caminho(byte[] key, long memory, Action<double> progress, CancellationToken stop)
        {
            if (Velho) return Cifras.AesKdf(key, Head(5), BitConverter.ToUInt64(Head(6), 0), progress, stop);
            Dictionary<string, byte[]> d = Dicionario(Head(11)); byte[] id = d["$UUID"]; if (id.SequenceEqual(KdfAes3) || id.SequenceEqual(KdfAes4)) return Cifras.AesKdf(key, d["S"], BitConverter.ToUInt64(d["R"], 0), progress, stop);
            if (!id.SequenceEqual(KdfD) && !id.SequenceEqual(KdfId)) throw new Recusa(Porque.Cifra);
            ulong m = BitConverter.ToUInt64(d["M"], 0), i = BitConverter.ToUInt64(d["I"], 0); uint p = BitConverter.ToUInt32(d["P"], 0), v = BitConverter.ToUInt32(d["V"], 0); if (p < 1 || p > 255 || i < 1 || i > int.MaxValue || m < 8192 * (ulong)p || v != 0x13 && v != 0x10) throw new Recusa(Porque.Estragado); if (m > (ulong)Math.Max(0, memory)) throw new Recusa(Porque.Memoria);
            byte[] secret, about; d.TryGetValue("K", out secret); d.TryGetValue("A", out about); return Argon2.Fazer(id.SequenceEqual(KdfId), key, d["S"], (int)i, (int)(m / 1024), (int)p, (int)v, 32, secret, about, progress, stop);
        }
        private static Dictionary<string, byte[]> Dicionario(byte[] b)
        {
            Dictionary<string, byte[]> d = new Dictionary<string, byte[]>(); using (BinaryReader r = new BinaryReader(new MemoryStream(b))) { if (r.ReadUInt16() >> 8 != 1) throw new Recusa(Porque.Versao); while (r.ReadByte() != 0) { byte[] k = Bytes(r, r.ReadInt32()); d[Encoding.UTF8.GetString(k, 0, k.Length)] = Bytes(r, r.ReadInt32()); } }
            foreach (string must in new[] { "$UUID", "S" }) if (!d.ContainsKey(must)) throw new Recusa(Porque.Estragado); foreach (string must in d.ContainsKey("R") ? new[] { "R" } : new[] { "M", "I", "P", "V" }) if (!d.ContainsKey(must)) throw new Recusa(Porque.Estragado); return d;
        }

        // ---- writing ----

        /// <summary>The whole file, and only when it opens again and says the same.</summary>
        public byte[] Gravar()
        {
            if (SoLer) throw new Recusa(Porque.SoLer); bool cha = Head(2).SequenceEqual(ChaChaId); byte[] seed = Cifras.Acaso(32), iv = Cifras.Acaso(cha ? 12 : 16), key = Cifras.Acaso(64); Troca(_head, 4, seed); Troca(_head, 7, iv); Troca(_inner, 1, BitConverter.GetBytes(3)); Troca(_inner, 2, key);
            MemoryStream h = new MemoryStream(); BinaryWriter w = new BinaryWriter(h); w.Write(Sig1); w.Write(Sig2); w.Write(_version); foreach (var x in _head) { w.Write(x.Key); w.Write(x.Value.Length); w.Write(x.Value); } w.Flush(); byte[] head = h.ToArray();
            MemoryStream p = new MemoryStream(); w = new BinaryWriter(p); foreach (var x in _inner) { w.Write(x.Key); w.Write(x.Value.Length); w.Write(x.Value); } w.Flush();
            XDocument doc = new XDocument(Xml); Fluxo f = Dentro(3, key); foreach (XElement e in Guardados(doc)) e.Value = Convert.ToBase64String(f.Passar(e.Name == "Value" ? Encoding.UTF8.GetBytes(e.Value) : Convert.FromBase64String(e.Value))); byte[] t = Escreve(doc); p.Write(t, 0, t.Length); byte[] body = p.ToArray();
            if (BitConverter.ToInt32(Head(3), 0) == 1) { MemoryStream z = new MemoryStream(); using (GZipStream g = new GZipStream(z, CompressionLevel.Optimal, true)) g.Write(body, 0, body.Length); body = z.ToArray(); }
            byte[] real = Cifras.Sha256(seed, _made), mac = Cifras.Sha512(seed, _made, new byte[] { 1 }); body = cha ? Fluxo.ChaCha(real, iv).Passar(body) : Cifras.Aes(body, real, iv, true);
            MemoryStream o = new MemoryStream(); w = new BinaryWriter(o); w.Write(head); w.Write(Cifras.Sha256(head)); w.Write(Cifras.Hmac(MacKey(mac, ulong.MaxValue), head)); ulong i = 0; int at = 0;
            while (true) { int n = Math.Min(1048576, body.Length - at); byte[] d = Cifras.Parte(body, at, n); w.Write(Cifras.Hmac(MacKey(mac, i), BitConverter.GetBytes(i), BitConverter.GetBytes(n), d)); w.Write(n); w.Write(d); if (n == 0) break; at += n; i++; }
            w.Flush(); byte[] all = o.ToArray(); Kdbx back = Abrir(all, null, _made, 0, null, CancellationToken.None); if (!Escreve(back.Xml).SequenceEqual(Escreve(Xml)) || back._inner.Count != _inner.Count || !back._inner.Zip(_inner, (a, b) => a.Key == b.Key && a.Value.SequenceEqual(b.Value)).All(x => x)) throw new Recusa(Porque.Estragado); return all;
        }
        private static void Troca(List<KeyValuePair<byte, byte[]>> l, byte id, byte[] v) { int i = l.FindIndex(x => x.Key == id); KeyValuePair<byte, byte[]> n = new KeyValuePair<byte, byte[]>(id, v); if (i >= 0) l[i] = n; else l.Insert(0, n); }
        private static byte[] Escreve(XDocument d) { MemoryStream m = new MemoryStream(); using (XmlWriter w = XmlWriter.Create(m, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, NewLineHandling = NewLineHandling.Entitize, CheckCharacters = false })) d.Save(w); return m.ToArray(); }

        /// <summary>A new one, light enough to open on a phone with 1 GB: Argon2id, 32 MB, three turns.</summary>
        public static Kdbx Novo(string name, byte[] key, string bin, int kb, Action<double> progress, CancellationToken stop)
        {
            MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m); w.Write((ushort)0x0100); Action<byte, string, byte[]> put = (t, k, v) => { w.Write(t); byte[] b = Encoding.UTF8.GetBytes(k); w.Write(b.Length); w.Write(b); w.Write(v.Length); w.Write(v); };
            put(0x42, "$UUID", KdfId); put(0x42, "S", Cifras.Acaso(32)); put(0x04, "P", BitConverter.GetBytes(2u)); put(0x05, "M", BitConverter.GetBytes((ulong)kb * 1024)); put(0x05, "I", BitConverter.GetBytes(3UL)); put(0x04, "V", BitConverter.GetBytes(0x13u)); w.Write((byte)0); w.Flush();
            Func<byte, byte[], KeyValuePair<byte, byte[]>> f = (i, v) => new KeyValuePair<byte, byte[]>(i, v); string now = Agora();
            Kdbx k = new Kdbx { _version = 0x00040000, _head = new List<KeyValuePair<byte, byte[]>> { f(2, AesId), f(3, BitConverter.GetBytes(1)), f(4, Cifras.Acaso(32)), f(7, Cifras.Acaso(16)), f(11, m.ToArray()), f(0, new byte[] { 13, 10, 13, 10 }) }, _inner = new List<KeyValuePair<byte, byte[]>> { f(1, BitConverter.GetBytes(3)), f(2, Cifras.Acaso(64)), f(0, new byte[0]) } };
            k.Xml = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), new XElement("KeePassFile", new XElement("Meta", new XElement("Generator", "Cofre"), new XElement("DatabaseName", Limpo(name)), new XElement("DatabaseNameChanged", now), new XElement("MemoryProtection", new XElement("ProtectTitle", "False"), new XElement("ProtectUserName", "False"), new XElement("ProtectPassword", "True"), new XElement("ProtectURL", "False"), new XElement("ProtectNotes", "False")), new XElement("RecycleBinEnabled", "True"), new XElement("RecycleBinUUID", Zero), new XElement("RecycleBinChanged", now), new XElement("HistoryMaxItems", "10"), new XElement("HistoryMaxSize", "6291456"), new XElement("MasterKeyChanged", now), new XElement("MasterKeyChangeRec", "-1"), new XElement("MasterKeyChangeForce", "-1")), new XElement("Root", Grupo(name, 48), new XElement("DeletedObjects"))));
            k._made = k.Caminho(key, long.MaxValue, progress, stop); return k;
        }

        /// <summary>For the draft of an entry that was being written when the app went away: only who opens this vault again can read it.</summary>
        public byte[] Selar(string text) { byte[] iv = Cifras.Acaso(16), b = Cifras.Junta(iv, Cifras.Aes(Encoding.UTF8.GetBytes(text), Cifras.Hmac(_made, Encoding.UTF8.GetBytes("draft key")), iv, true)); return Cifras.Junta(Cifras.Hmac(Cifras.Hmac(_made, Encoding.UTF8.GetBytes("draft seal")), b), b); }
        /// <summary>Null when it is not of this vault.</summary>
        public string Abrir(byte[] b) { if (b.Length < 64) return null; byte[] c = Cifras.Parte(b, 32, b.Length - 32); if (!Cifras.Iguais(Cifras.Parte(b, 0, 32), Cifras.Hmac(Cifras.Hmac(_made, Encoding.UTF8.GetBytes("draft seal")), c))) return null; byte[] t = Cifras.Aes(Cifras.Parte(c, 16, c.Length - 16), Cifras.Hmac(_made, Encoding.UTF8.GetBytes("draft key")), Cifras.Parte(c, 0, 16), false); return Encoding.UTF8.GetString(t, 0, t.Length); }
        public XElement PorId(string id) { return Raiz.DescendantsAndSelf().FirstOrDefault(x => (x.Name == "Entry" || x.Name == "Group") && Texto(x, "UUID") == id && !x.Ancestors("History").Any()); }

        // ---- what is inside ----

        private static readonly string Zero = Convert.ToBase64String(new byte[16]);
        private XElement Meta { get { XElement r = Xml.Root, m = r.Element("Meta"); if (m == null) r.AddFirst(m = new XElement("Meta")); return m; } }
        public XElement Raiz { get { XElement r = Xml.Root == null ? null : Xml.Root.Element("Root"); return r == null ? null : r.Element("Group"); } }
        public string Nome { get { return (string)Meta.Element("DatabaseName") ?? ""; } }
        internal static string Agora() { return Convert.ToBase64String(BitConverter.GetBytes((long)(DateTime.UtcNow - DateTime.MinValue).TotalSeconds)); }
        private static string Id() { return Convert.ToBase64String(Cifras.Acaso(16)); }
        /// <summary>Without the signs an XML may not carry.</summary>
        public static string Limpo(string s) { StringBuilder b = new StringBuilder(); s = s ?? ""; for (int i = 0; i < s.Length; i++) if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { b.Append(s[i]).Append(s[++i]); } else if (!char.IsSurrogate(s[i]) && (s[i] >= ' ' && s[i] < '\uFFFE' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) b.Append(s[i]); return b.ToString(); }

        private static XElement Tempos() { string n = Agora(); return new XElement("Times", new XElement("CreationTime", n), new XElement("LastModificationTime", n), new XElement("LastAccessTime", n), new XElement("ExpiryTime", n), new XElement("Expires", "False"), new XElement("UsageCount", "0"), new XElement("LocationChanged", n)); }
        private static void Marca(XElement e, params string[] which) { XElement t = e.Element("Times"); if (t == null) e.Add(t = Tempos()); foreach (string w in which) t.SetElementValue(w, Agora()); }
        private static XElement Grupo(string name, int icon) { return new XElement("Group", new XElement("UUID", Id()), new XElement("Name", Limpo(name)), new XElement("Notes"), new XElement("IconID", icon), Tempos(), new XElement("IsExpanded", "True"), new XElement("DefaultAutoTypeSequence"), new XElement("EnableAutoType", "null"), new XElement("EnableSearching", "null"), new XElement("LastTopVisibleEntry", Zero)); }

        public static string Texto(XElement e, string child) { return (string)e.Element(child) ?? ""; }
        public static IEnumerable<XElement> Campos(XElement e) { return e.Elements("String").Where(x => x.Element("Key") != null); }
        public static string Campo(XElement e, string key) { XElement x = Campos(e).FirstOrDefault(s => Texto(s, "Key") == key); return x == null ? "" : Texto(x, "Value"); }
        public static bool Escondido(XElement campo) { XElement v = campo.Element("Value"); XAttribute a = v == null ? null : v.Attribute("Protected"); return a != null && string.Equals(a.Value, "True", StringComparison.OrdinalIgnoreCase); }

        private void Por(XElement e, string key, string value)
        {
            value = Limpo(value); XElement x = Campos(e).FirstOrDefault(s => Texto(s, "Key") == key);
            if (x != null) { XElement v = x.Element("Value"); if (v == null) x.Add(v = new XElement("Value")); v.Value = value; return; }
            if (value.Length == 0 && Array.IndexOf(Certos, key) < 0) return; XElement mp = Meta.Element("MemoryProtection"); string hide = mp == null ? null : (string)mp.Element("Protect" + key); bool h = hide == null ? key == "Password" || key == "otp" : string.Equals(hide, "True", StringComparison.OrdinalIgnoreCase);
            XElement made = new XElement("String", new XElement("Key", key), h ? new XElement("Value", new XAttribute("Protected", "True"), value) : new XElement("Value", value)), last = e.Elements("String").LastOrDefault() ?? e.Element("Times"); if (last != null) last.AddAfterSelf(made); else e.AddFirst(made);
        }
        internal static readonly string[] Certos = { "Title", "UserName", "Password", "URL", "Notes" };

        /// <summary>Changes these fields; how the entry was goes into its history. Nothing happens when nothing is different.</summary>
        public bool Mudar(XElement e, IDictionary<string, string> fields)
        {
            if (SoLer) throw new Recusa(Porque.SoLer); if (fields.All(f => Campo(e, f.Key) == Limpo(f.Value))) return false;
            XElement was = new XElement(e); XElement old = was.Element("History"); if (old != null) old.Remove(); XElement h = e.Element("History"); if (h == null) e.Add(h = new XElement("History")); h.Add(was);
            int most; if (int.TryParse(Texto(Meta, "HistoryMaxItems"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out most) && most >= 0) while (h.Elements("Entry").Count() > most) h.Elements("Entry").First().Remove();
            long size; if (long.TryParse(Texto(Meta, "HistoryMaxSize"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out size) && size >= 0) while (h.HasElements && h.Elements("Entry").Sum(x => (long)x.Value.Length) > size) h.Elements("Entry").First().Remove();
            foreach (var f in fields) Por(e, f.Key, f.Value); Marca(e, "LastModificationTime", "LastAccessTime"); return true;
        }

        public XElement Nova(XElement group, IDictionary<string, string> fields)
        {
            if (SoLer) throw new Recusa(Porque.SoLer); XElement e = new XElement("Entry", new XElement("UUID", Id()), new XElement("IconID", "0"), new XElement("ForegroundColor"), new XElement("BackgroundColor"), new XElement("OverrideURL"), new XElement("Tags"), Tempos()); foreach (string k in Certos) { string v; Por(e, k, fields.TryGetValue(k, out v) ? v : ""); } foreach (var f in fields.Where(f => Array.IndexOf(Certos, f.Key) < 0)) Por(e, f.Key, f.Value);
            e.Add(new XElement("AutoType", new XElement("Enabled", "True"), new XElement("DataTransferObfuscation", "0")), new XElement("History")); XElement at = group.Elements("Entry").LastOrDefault(), sub = group.Elements("Group").FirstOrDefault(); if (at != null) at.AddAfterSelf(e); else if (sub != null) sub.AddBeforeSelf(e); else group.Add(e); return e;
        }

        public XElement NovoGrupo(XElement group, string name) { if (SoLer) throw new Recusa(Porque.SoLer); XElement g = Grupo(name, 48); group.Add(g); return g; }
        public void Chamar(XElement group, string name) { if (SoLer) throw new Recusa(Porque.SoLer); group.SetElementValue("Name", Limpo(name)); Marca(group, "LastModificationTime"); }

        private XElement Lixo() { string id = Texto(Meta, "RecycleBinUUID"); return id.Length == 0 || id == Zero ? null : Raiz.DescendantsAndSelf("Group").FirstOrDefault(g => Texto(g, "UUID") == id); }
        public bool NoLixo(XElement e) { XElement b = Lixo(); return b != null && e.AncestorsAndSelf("Group").Contains(b); }
        /// <summary>Whether deleting it still lets it be brought back.</summary>
        public bool Recupera(XElement e) { return !string.Equals(Texto(Meta, "RecycleBinEnabled"), "False", StringComparison.OrdinalIgnoreCase) && !NoLixo(e); }
        /// <summary>When it was last changed, for the person to read; null when it does not say.</summary>
        public static string Quando(XElement e) { string t = e.Element("Times") == null ? "" : Texto(e.Element("Times"), "LastModificationTime"); DateTime d; try { if (DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d)) return d.ToLocalTime().ToString("g"); byte[] b = Convert.FromBase64String(t); return b.Length == 8 ? DateTime.SpecifyKind(DateTime.MinValue.AddSeconds(BitConverter.ToInt64(b, 0)), DateTimeKind.Utc).ToLocalTime().ToString("g") : null; } catch (FormatException) { return null; } catch (ArgumentException) { return null; } }
        public bool EOLixo(XElement g) { return Lixo() == g; }

        /// <summary>To the bin; from the bin, or when the vault has none, for good. True when it can still be brought back.</summary>
        public bool Apagar(XElement e, string binName)
        {
            if (SoLer) throw new Recusa(Porque.SoLer); if (e == Raiz) throw new InvalidOperationException(); bool has = !string.Equals(Texto(Meta, "RecycleBinEnabled"), "False", StringComparison.OrdinalIgnoreCase); XElement bin = Lixo();
            if (has && !NoLixo(e))
            {
                if (bin == null) { bin = Grupo(binName, 43); bin.SetElementValue("EnableAutoType", "false"); bin.SetElementValue("EnableSearching", "false"); Raiz.Add(bin); Meta.SetElementValue("RecycleBinUUID", Texto(bin, "UUID")); Meta.SetElementValue("RecycleBinChanged", Agora()); Meta.SetElementValue("RecycleBinEnabled", "True"); }
                if (bin.AncestorsAndSelf("Group").Contains(e)) throw new InvalidOperationException(); Mover(e, bin); return true;
            }
            XElement gone = Xml.Root.Element("Root").Element("DeletedObjects"); if (gone == null) Xml.Root.Element("Root").Add(gone = new XElement("DeletedObjects")); foreach (XElement x in e.DescendantsAndSelf().Where(x => (x.Name == "Entry" || x.Name == "Group") && !x.Ancestors("History").Any())) gone.Add(new XElement("DeletedObject", new XElement("UUID", Texto(x, "UUID")), new XElement("DeletionTime", Agora()))); e.Remove(); return false;
        }

        public void Mover(XElement e, XElement to)
        {
            if (SoLer) throw new Recusa(Porque.SoLer); if (to.AncestorsAndSelf().Contains(e)) throw new InvalidOperationException(); XElement from = e.Parent; if (from == to) return; string was = Texto(from, "UUID"); e.Remove(); if (e.Element("PreviousParentGroup") != null || (_version & 0xFFFF) >= 1) e.SetElementValue("PreviousParentGroup", was);
            XElement sub = to.Elements("Group").FirstOrDefault(); if (e.Name == "Entry" && sub != null) sub.AddBeforeSelf(e); else to.Add(e); Marca(e, "LocationChanged");
        }

        /// <summary>The files kept with an entry, with their names.</summary>
        public List<KeyValuePair<string, byte[]>> Anexos(XElement e)
        {
            List<KeyValuePair<string, byte[]>> all = new List<KeyValuePair<string, byte[]>>(); List<byte[]> have = _inner.Where(x => x.Key == 3).Select(x => x.Value).ToList();
            foreach (XElement b in e.Elements("Binary"))
            {
                XElement v = b.Element("Value"); string r = v == null ? null : (string)v.Attribute("Ref"); int i; byte[] d = null; if (r == null) { if (v != null) try { d = Convert.FromBase64String(v.Value); } catch (FormatException) { } }
                else if (!Velho) { if (int.TryParse(r, out i) && i >= 0 && i < have.Count && have[i].Length > 0) d = Cifras.Parte(have[i], 1, have[i].Length - 1); }
                else { XElement x = Meta.Elements("Binaries").Elements("Binary").FirstOrDefault(y => (string)y.Attribute("ID") == r); if (x != null) try { d = Convert.FromBase64String(x.Value); if (string.Equals((string)x.Attribute("Compressed"), "True", StringComparison.OrdinalIgnoreCase)) d = Abre(d); } catch (FormatException) { d = null; } catch (InvalidDataException) { d = null; } }
                if (d != null) all.Add(new KeyValuePair<string, byte[]>(Texto(b, "Key"), d));
            }
            return all;
        }

        /// <summary>The field as it is meant: "{REF:P@I:…}" is the password of another entry.</summary>
        public string Valor(XElement e, string key, int deep = 0)
        {
            string s = Campo(e, key); if (deep > 3 || s.IndexOf("{REF:", StringComparison.OrdinalIgnoreCase) < 0) return s;
            return System.Text.RegularExpressions.Regex.Replace(s, @"\{REF:([TUPAN])@I:([0-9A-F]{32})\}", m => { string id = Convert.ToBase64String(Hex(m.Groups[2].Value)); XElement x = Raiz.Descendants("Entry").FirstOrDefault(y => Texto(y, "UUID") == id && !y.Ancestors("History").Any()); int k = "TUPAN".IndexOf(char.ToUpperInvariant(m.Groups[1].Value[0])); return x == null ? m.Value : Valor(x, Certos[k], deep + 1); }, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        public IEnumerable<XElement> Procurar(string words)
        {
            string[] w = Simples(words).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); XElement bin = Lixo(); if (w.Length == 0) return new XElement[0];
            return Raiz.DescendantsAndSelf("Group").Where(g => bin == null || !g.AncestorsAndSelf("Group").Contains(bin)).Elements("Entry").Where(e => { string t = Simples(string.Join(" ", new[] { "Title", "UserName", "URL", "Notes" }.Select(k => Campo(e, k))) + " " + Texto(e, "Tags")); return w.All(x => t.Contains(x)); });
        }
        internal static string Simples(string s) { StringBuilder b = new StringBuilder(); foreach (char c in (s ?? "").ToLowerInvariant()) { int i = "áàâãäéèêëíìîïóòôõöúùûüçñ".IndexOf(c); b.Append(i < 0 ? c : "aaaaaeeeeiiiiooooouuuucn"[i]); } return b.ToString(); }
    }

    /// <summary>The six digits, when the entry has them: "otp" as KeePassXC writes it, or KeePass' own fields.</summary>
    internal sealed class Codigo
    {
        private byte[] _key; private string _hash = "SHA1"; private int _digits = 6; public int Cada = 30;

        public static Codigo De(Func<string, string> field)
        {
            try
            {
                string s = field("otp"); Codigo c = new Codigo(); string p;
                if (s.StartsWith("otpauth://totp", StringComparison.OrdinalIgnoreCase))
                {
                    Dictionary<string, string> q = new Uri(s).Query.TrimStart('?').Split('&').Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2).GroupBy(x => x[0].ToLowerInvariant()).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
                    c._key = Base32(q["secret"]); if (q.TryGetValue("digits", out p)) c._digits = int.Parse(p); if (q.TryGetValue("period", out p)) c.Cada = int.Parse(p); if (q.TryGetValue("algorithm", out p)) c._hash = p.ToUpperInvariant().Replace("-", "").Replace("HMAC", "");
                }
                else if (field("TimeOtp-Secret-Base32").Length > 0) { c._key = Base32(field("TimeOtp-Secret-Base32")); if ((p = field("TimeOtp-Length")).Length > 0) c._digits = int.Parse(p); if ((p = field("TimeOtp-Period")).Length > 0) c.Cada = int.Parse(p); if ((p = field("TimeOtp-Algorithm")).Length > 0) c._hash = p.ToUpperInvariant().Replace("-", "").Replace("HMAC", ""); }
                else if (field("TOTP Seed").Length > 0) { c._key = Base32(field("TOTP Seed")); string[] t = field("TOTP Settings").Split(';'); if (t.Length > 1) { c.Cada = int.Parse(t[0]); c._digits = int.Parse(t[1]); } }
                else return null;
                return c._key.Length == 0 || c._digits < 6 || c._digits > 8 || c.Cada < 5 || c.Cada > 600 || c._hash != "SHA1" && c._hash != "SHA256" && c._hash != "SHA512" ? null : c;
            }
            catch (FormatException) { return null; } catch (KeyNotFoundException) { return null; } catch (OverflowException) { return null; }
        }
        public string Agora(long unix)
        {
            byte[] t = BitConverter.GetBytes(unix / Cada); Array.Reverse(t); byte[] h; using (HMAC m = _hash == "SHA1" ? new HMACSHA1(_key) : _hash == "SHA256" ? (HMAC)new HMACSHA256(_key) : new HMACSHA512(_key)) h = m.ComputeHash(t);
            int o = h[h.Length - 1] & 15; long v = (h[o] & 127) << 24 | h[o + 1] << 16 | h[o + 2] << 8 | h[o + 3]; long mod = 1; for (int i = 0; i < _digits; i++) mod *= 10; return (v % mod).ToString().PadLeft(_digits, '0');
        }
        private static byte[] Base32(string s) { List<byte> o = new List<byte>(); int v = 0, n = 0; foreach (char c in s.ToUpperInvariant()) { if (c == ' ' || c == '-' || c == '=') continue; int i = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c); if (i < 0) throw new FormatException(); v = (v << 5 | i) & 0xFFFFF; n += 5; if (n >= 8) { n -= 8; o.Add((byte)(v >> n)); } } return o.ToArray(); }
    }

    internal static class Gerador
    {
        public const string Pequenas = "abcdefghijkmnopqrstuvwxyz", Grandes = "ABCDEFGHJKLMNPQRSTUVWXYZ", Numeros = "23456789", Sinais = "!#$%&*+-=?@_.,:;";   // without the ones that look alike
        /// <summary>At least one of each kind asked for, and every sign as likely as any other.</summary>
        public static string Fazer(int size, params string[] kinds)
        {
            string all = string.Concat(kinds); char[] c = new char[size]; for (int i = 0; i < size; i++) c[i] = Um(i < kinds.Length ? kinds[i] : all); for (int i = size - 1; i > 0; i--) { int j = Ate(i + 1); char t = c[i]; c[i] = c[j]; c[j] = t; } return new string(c);
        }
        private static char Um(string s) { return s[Ate(s.Length)]; }
        private static int Ate(int n) { while (true) { int b = Cifras.Acaso(1)[0]; if (b < 256 / n * n) return b % n; } }
    }
}

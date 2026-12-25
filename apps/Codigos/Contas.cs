using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Windows.Data.Json;

namespace Codigos
{
    /// <summary>Something said to the person as it is.</summary>
    public sealed class Aviso : Exception
    {
        public Aviso(string pt, string en) : base(Textos.T(pt, en)) { }
    }

    /// <summary>One two-step account: what is needed to work out its code. The secret never goes to a log.</summary>
    public sealed class Conta
    {
        public string Id = Guid.NewGuid().ToString("N"), Servico = string.Empty, Nome = string.Empty, Algoritmo = "SHA1";
        public byte[] Segredo;
        public int Digitos = 6, Periodo = 30;

        public string Titulo { get { return Servico.Length > 0 ? Servico : Nome; } }
        /// <summary>Two with this in common are the same account.</summary>
        public string Marca { get { return Base32.Escrever(Segredo) + "|" + Algoritmo + "|" + Digitos + "|" + Periodo; } }

        /// <summary>Checks what came from outside; says what is wrong with it.</summary>
        public Conta Certa()
        {
            if (Segredo == null || Segredo.Length == 0) throw new Aviso("Esta conta não traz a chave.", "This account has no key.");
            if (Segredo.Length > 1024) throw new Aviso("Esta chave é grande demais.", "This key is too long.");
            Algoritmo = (Algoritmo ?? string.Empty).ToUpperInvariant().Replace("-", string.Empty).Replace("HMAC", string.Empty);
            if (Algoritmo.Length == 0) Algoritmo = "SHA1";
            if (Algoritmo != "SHA1" && Algoritmo != "SHA256" && Algoritmo != "SHA512") throw new Aviso("Esta conta usa um cálculo que a app não conhece (" + Corta(Algoritmo, 12) + ").", "This account uses a calculation the app does not know (" + Corta(Algoritmo, 12) + ").");
            if (Digitos < 6 || Digitos > 8) throw new Aviso("Os códigos têm de ter entre 6 e 8 algarismos.", "Codes must have 6 to 8 digits.");
            if (Periodo < 1 || Periodo > 300) throw new Aviso("O tempo de cada código não é válido.", "The time each code lasts is not valid.");
            Servico = Corta(Limpa(Servico), 100); Nome = Corta(Limpa(Nome), 200);
            // "GitHub:ana" with the service said apart: the name alone is enough
            if (Servico.Length > 0 && Nome.StartsWith(Servico + ":", StringComparison.OrdinalIgnoreCase)) Nome = Nome.Substring(Servico.Length + 1).Trim();
            return this;
        }

        internal static string Limpa(string s) { return new string((s ?? string.Empty).Where(c => !char.IsControl(c) && !(c >= '\u202A' && c <= '\u202E') && !(c >= '\u2066' && c <= '\u2069') && c != '\u200E' && c != '\u200F').ToArray()).Trim(); }
        internal static string Corta(string s, int most) { return s.Length <= most ? s : s.Substring(0, most); }

        public string Codigo(long unix)
        {
            long step = unix / Periodo;
            byte[] c = new byte[8];
            for (int i = 7; i >= 0; i--) { c[i] = (byte)step; step >>= 8; }
            byte[] h;
            using (HMAC mac = Algoritmo == "SHA512" ? new HMACSHA512(Segredo) : Algoritmo == "SHA256" ? new HMACSHA256(Segredo) : (HMAC)new HMACSHA1(Segredo)) h = mac.ComputeHash(c);
            int at = h[h.Length - 1] & 15;
            int n = (h[at] & 127) << 24 | h[at + 1] << 16 | h[at + 2] << 8 | h[at + 3];
            int mod = 1; for (int i = 0; i < Digitos; i++) mod *= 10;
            return (n % mod).ToString(CultureInfo.InvariantCulture).PadLeft(Digitos, '0');
        }

        /// <summary>Seconds this code still has.</summary>
        public int Resta(long unix) { return Periodo - (int)(unix % Periodo); }

        /// <summary>The address other apps read, to take this account elsewhere.</summary>
        public string Endereco()
        {
            string label = (Servico.Length > 0 ? Uri.EscapeDataString(Servico) + ":" : string.Empty) + Uri.EscapeDataString(Nome.Length > 0 ? Nome : Servico);
            return "otpauth://totp/" + label + "?secret=" + Base32.Escrever(Segredo) + (Servico.Length > 0 ? "&issuer=" + Uri.EscapeDataString(Servico) : string.Empty) + "&algorithm=" + Algoritmo + "&digits=" + Digitos + "&period=" + Periodo;
        }

        public JsonObject Json()
        {
            JsonObject o = new JsonObject();
            o["i"] = JsonValue.CreateStringValue(Id); o["e"] = JsonValue.CreateStringValue(Servico); o["n"] = JsonValue.CreateStringValue(Nome); o["s"] = JsonValue.CreateStringValue(Base32.Escrever(Segredo));
            o["a"] = JsonValue.CreateStringValue(Algoritmo); o["d"] = JsonValue.CreateNumberValue(Digitos); o["p"] = JsonValue.CreateNumberValue(Periodo);
            return o;
        }
        public static Conta De(JsonObject o)
        {
            return new Conta { Id = o.GetNamedString("i"), Servico = o.GetNamedString("e"), Nome = o.GetNamedString("n"), Segredo = Base32.Ler(o.GetNamedString("s")), Algoritmo = o.GetNamedString("a"), Digitos = (int)o.GetNamedNumber("d"), Periodo = (int)o.GetNamedNumber("p") }.Certa();
        }
    }

    public static class Base32
    {
        private const string Letras = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        /// <summary>As people type it: small letters, spaces, dashes and the '=' at the end all pass. Anything else is a mistake, and says so.</summary>
        public static byte[] Ler(string text)
        {
            List<byte> to = new List<byte>();
            int bits = 0, have = 0, letters = 0;
            foreach (char c in (text ?? string.Empty).TrimEnd('=', ' ', '\r', '\n', '\t'))
            {
                if (c == ' ' || c == '-' || c == '\u00A0' || c == '\r' || c == '\n' || c == '\t') continue;
                int v = Letras.IndexOf(c >= 'a' && c <= 'z' ? (char)(c - 32) : c);
                if (v < 0) throw new Aviso("A chave só tem letras de A a Z e algarismos de 2 a 7. Há nela um \"" + (char.IsControl(c) ? '?' : c) + "\".", "The key only has letters A to Z and digits 2 to 7. There is a \"" + (char.IsControl(c) ? '?' : c) + "\" in it.");
                bits = (bits << 5 | v) & 0xFFFF; have += 5; letters++;
                if (have >= 8) { have -= 8; to.Add((byte)(bits >> have)); }
            }
            // one, three or six letters over the last eight cannot be: a letter is missing
            int over = letters % 8;
            if (letters == 0 || over == 1 || over == 3 || over == 6) throw new Aviso("A chave está incompleta: falta pelo menos uma letra.", "The key is incomplete: at least one letter is missing.");
            return to.ToArray();
        }

        public static string Escrever(byte[] data)
        {
            StringBuilder b = new StringBuilder();
            int bits = 0, have = 0;
            foreach (byte x in data)
            {
                bits = (bits << 8 | x) & 0xFFFF; have += 8;
                while (have >= 5) { have -= 5; b.Append(Letras[bits >> have & 31]); }
            }
            if (have > 0) b.Append(Letras[bits << (5 - have) & 31]);
            return b.ToString();
        }
    }

    /// <summary>What an address or a file brought.</summary>
    public sealed class Trazidas
    {
        public readonly List<Conta> Contas = new List<Conta>();
        /// <summary>Why some could not come, one line each.</summary>
        public readonly List<string> Fora = new List<string>();
        /// <summary>One of several QR codes that go together (Google Authenticator): which one, of how many, of what lot.</summary>
        public int Parte = 1, Partes = 1;
        public long Lote;
    }

    /// <summary>Reads accounts from what the other apps write.</summary>
    public static class Trazer
    {
        public static bool Serve(string text) { return Comeca(text, "otpauth://") || Comeca(text, "otpauth-migration://"); }
        private static bool Comeca(string s, string start) { return (s ?? string.Empty).TrimStart().StartsWith(start, StringComparison.OrdinalIgnoreCase); }

        public static Trazidas Ler(string text)
        {
            text = (text ?? string.Empty).Trim('\uFEFF', ' ', '\r', '\n', '\t');
            if (text.StartsWith("{")) return Aegis(text);
            Trazidas all = new Trazidas();
            int read = 0;
            foreach (string line in text.Split('\n').Select(l => l.Trim()).Where(Serve))
            {
                read++;
                if (Comeca(line, "otpauth-migration://"))
                {
                    Trazidas t = Google(line);
                    all.Contas.AddRange(t.Contas); all.Fora.AddRange(t.Fora); all.Parte = t.Parte; all.Partes = t.Partes; all.Lote = t.Lote;
                }
                else Um(all, () => Endereco(line), string.Empty);
            }
            if (read == 0) throw new Aviso("Não encontrei aqui contas de dois passos.", "I found no two-step accounts here.");
            return all;
        }

        private static void Um(Trazidas all, Func<Conta> make, string name)
        {
            try { all.Contas.Add(make()); }
            catch (Aviso a) { all.Fora.Add((name.Length > 0 ? name + ": " : string.Empty) + a.Message); }
        }

        private static Aviso Contador() { return new Aviso("esta conta usa um contador em vez da hora, e a app não faz esse tipo.", "this account uses a counter instead of the time, and the app does not do that kind."); }

        public static Conta Endereco(string address)
        {
            string rest = address.Trim().Substring("otpauth://".Length);
            int q = rest.IndexOf('?');
            string path = q < 0 ? rest : rest.Substring(0, q);
            int slash = path.IndexOf('/');
            string kind = (slash < 0 ? path : path.Substring(0, slash)).ToLowerInvariant(), label = Uri.UnescapeDataString(slash < 0 ? string.Empty : path.Substring(slash + 1));
            if (kind == "hotp") throw Contador();
            if (kind != "totp") throw new Aviso("a app não conhece este tipo de conta (" + Conta.Corta(Conta.Limpa(kind), 12) + ").", "the app does not know this kind of account (" + Conta.Corta(Conta.Limpa(kind), 12) + ").");
            Dictionary<string, string> p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string pair in (q < 0 ? string.Empty : rest.Substring(q + 1)).Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0) p[pair.Substring(0, eq)] = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
            }
            Func<string, string> get = k => { string v; return p.TryGetValue(k, out v) ? v : string.Empty; };
            Conta c = new Conta { Servico = get("issuer"), Nome = label, Segredo = Base32.Ler(get("secret")), Algoritmo = get("algorithm"), Digitos = Numero(get("digits"), 6), Periodo = Numero(get("period"), 30) };
            if (get("encoder").Length > 0) throw new Aviso("os códigos da Steam são de outro tipo, e a app não os faz.", "Steam codes are of another kind, and the app does not make them.");
            int colon = label.IndexOf(':');
            if (c.Servico.Trim().Length == 0 && colon > 0) { c.Servico = label.Substring(0, colon); c.Nome = label.Substring(colon + 1); }
            return c.Certa();
        }

        private static int Numero(string s, int other) { int n; return s.Length == 0 ? other : int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : -1; }

        // ---- Google Authenticator's "transfer accounts" ----

        private static Trazidas Google(string address)
        {
            Trazidas t = new Trazidas();
            byte[] all;
            try
            {
                int at = address.IndexOf("data=", StringComparison.Ordinal);
                string data = address.Substring(at + 5).Split('&')[0];
                all = Convert.FromBase64String(Uri.UnescapeDataString(data).Replace(' ', '+'));
            }
            catch (Exception) { throw new Aviso("Este código da Google está incompleto.", "This Google code is incomplete."); }
            Campos top = new Campos(all, 0, all.Length);
            while (top.Segue())
            {
                if (top.Numero == 3) t.Partes = (int)Math.Max(1, Math.Min(100, top.Valor));
                else if (top.Numero == 4) t.Parte = (int)Math.Max(0, Math.Min(99, top.Valor)) + 1;
                else if (top.Numero == 5) t.Lote = top.Valor;
                else if (top.Numero == 1 && top.Tipo == 2)
                {
                    Conta c = new Conta(); long algorithm = 1, digits = 1, type = 2;
                    Campos f = new Campos(all, top.De, top.De + top.Tamanho);
                    while (f.Segue())
                    {
                        if (f.Numero == 1 && f.Tipo == 2) c.Segredo = all.Skip(f.De).Take(f.Tamanho).ToArray();
                        else if (f.Numero == 2 && f.Tipo == 2) c.Nome = Encoding.UTF8.GetString(all, f.De, f.Tamanho);
                        else if (f.Numero == 3 && f.Tipo == 2) c.Servico = Encoding.UTF8.GetString(all, f.De, f.Tamanho);
                        else if (f.Numero == 4) algorithm = f.Valor;
                        else if (f.Numero == 5) digits = f.Valor;
                        else if (f.Numero == 6) type = f.Valor;
                    }
                    c.Algoritmo = algorithm <= 1 ? "SHA1" : algorithm == 2 ? "SHA256" : algorithm == 3 ? "SHA512" : "MD5"; c.Digitos = digits == 2 ? 8 : 6;
                    int colon = c.Nome.IndexOf(':');
                    if (c.Servico.Length == 0 && colon > 0) { c.Servico = c.Nome.Substring(0, colon); c.Nome = c.Nome.Substring(colon + 1); }
                    Um(t, () => { if (type == 1) throw Contador(); return c.Certa(); }, Conta.Corta(Conta.Limpa(c.Titulo), 60));
                }
            }
            return t;
        }

        /// <summary>The fields of a protocol buffer, one after the other. Whatever does not add up is a damaged code.</summary>
        private sealed class Campos
        {
            private readonly byte[] _b; private int _at; private readonly int _end;
            public int Numero, Tipo, De, Tamanho; public long Valor;
            public Campos(byte[] b, int from, int end) { _b = b; _at = from; _end = end; }
            private static Aviso Mau() { return new Aviso("Este código da Google está estragado.", "This Google code is damaged."); }
            private long Var()
            {
                ulong v = 0;
                for (int shift = 0; shift < 64; shift += 7)
                {
                    if (_at >= _end) throw Mau();
                    byte x = _b[_at++]; v |= (ulong)(x & 127) << shift;
                    if (x < 128) return (long)v;
                }
                throw Mau();
            }
            public bool Segue()
            {
                if (_at >= _end) return false;
                long key = Var(); Numero = (int)(key >> 3 & 0xFFFF); Tipo = (int)(key & 7); Valor = 0;
                if (Tipo == 0) Valor = Var();
                else if (Tipo == 2) { long n = Var(); if (n < 0 || n > _end - _at) throw Mau(); De = _at; Tamanho = (int)n; _at += (int)n; }
                else if (Tipo == 1 || Tipo == 5) { int n = Tipo == 1 ? 8 : 4; if (_end - _at < n) throw Mau(); _at += n; }
                else throw Mau();
                return true;
            }
        }

        // ---- Aegis, without its password ----

        private static Trazidas Aegis(string text)
        {
            JsonObject root;
            if (!JsonObject.TryParse(text, out root)) throw new Aviso("Este ficheiro está estragado.", "This file is damaged.");
            IJsonValue db;
            if (!root.TryGetValue("db", out db)) throw new Aviso("Não conheço este ficheiro.", "I do not know this file.");
            if (db.ValueType == JsonValueType.String) throw new Aviso("Este ficheiro do Aegis está fechado com palavra-passe. No Aegis, exporta outra vez sem cifrar, traz as contas e apaga logo o ficheiro.", "This Aegis file is closed with a password. In Aegis, export again without encryption, bring the accounts and delete the file at once.");
            Trazidas t = new Trazidas();
            IJsonValue entries;
            if (db.ValueType != JsonValueType.Object || !db.GetObject().TryGetValue("entries", out entries) || entries.ValueType != JsonValueType.Array) throw new Aviso("Este ficheiro está estragado.", "This file is damaged.");
            foreach (IJsonValue v in entries.GetArray())
            {
                if (v.ValueType != JsonValueType.Object) continue;
                JsonObject o = v.GetObject(); IJsonValue iv;
                JsonObject info = o.TryGetValue("info", out iv) && iv.ValueType == JsonValueType.Object ? iv.GetObject() : new JsonObject();
                Conta c = new Conta { Servico = Txt(o, "issuer"), Nome = Txt(o, "name"), Algoritmo = Txt(info, "algo"), Digitos = Num(info, "digits", 6), Periodo = Num(info, "period", 30) };
                string type = Txt(o, "type");
                Um(t, () =>
                {
                    if (type == "hotp") throw Contador();
                    if (type != "totp") throw new Aviso("a app não faz este tipo de código.", "the app does not make this kind of code.");
                    c.Segredo = Base32.Ler(Txt(info, "secret")); return c.Certa();
                }, Conta.Corta(Conta.Limpa(c.Titulo), 60));
            }
            return t;
        }
        private static string Txt(JsonObject o, string k) { IJsonValue v; return o.TryGetValue(k, out v) && v.ValueType == JsonValueType.String ? v.GetString() : string.Empty; }
        private static int Num(JsonObject o, string k, int other) { IJsonValue v; return !o.TryGetValue(k, out v) ? other : v.ValueType == JsonValueType.Number && v.GetNumber() >= 0 && v.GetNumber() < 1000 ? (int)v.GetNumber() : -1; }
    }
}

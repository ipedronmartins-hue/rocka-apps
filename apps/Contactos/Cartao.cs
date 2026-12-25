using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Contactos
{
    public enum Onde { Outro, Casa, Trabalho, Movel, Fax, FaxCasa, Pager }

    public sealed class Valor
    {
        public Onde Onde;
        public string Texto = string.Empty;
    }

    public sealed class Morada
    {
        public Onde Onde;
        public string Rua = string.Empty, Cidade = string.Empty, Regiao = string.Empty, Codigo = string.Empty, Pais = string.Empty;
        public bool Vazia { get { return (Rua + Cidade + Regiao + Codigo + Pais).Trim().Length == 0; } }
        public string Junta { get { return string.Join("|", Rua, Cidade, Regiao, Codigo, Pais); } }
    }

    /// <summary>One person, as a card (.vcf) and the phone's address book both know them. No Windows types here: tested on the PC (tests\Contactos.Tests).</summary>
    public sealed class Cartao
    {
        public string Uid = string.Empty, Nome = string.Empty, Meio = string.Empty, Apelido = string.Empty, Antes = string.Empty, Depois = string.Empty;
        public string Alcunha = string.Empty, Empresa = string.Empty, Seccao = string.Empty, Cargo = string.Empty, Nota = string.Empty;
        public int Ano, Mes, Dia;   // birthday; Ano 0 when the card does not say it
        public List<Valor> Telefones = new List<Valor>(), Correios = new List<Valor>();
        public List<Morada> Moradas = new List<Morada>();
        public List<string> Sites = new List<string>();
        public byte[] Foto;
        public bool FotoFora;   // it had one that was too big

        public string Completo { get { return string.Join(" ", new[] { Antes, Nome, Meio, Apelido, Depois }.Where(s => s.Length > 0)); } }

        /// <summary>To tell whether something changed: everything but the picture, in an order of its own (the system may give the numbers back in another).</summary>
        public string Resumo()
        {
            StringBuilder b = new StringBuilder();
            foreach (string s in new[] { Antes, Nome, Meio, Apelido, Depois, Alcunha, Empresa, Seccao, Cargo, Nota.Replace("\r", string.Empty), Ano + "-" + Mes + "-" + Dia }) b.Append(s.Trim()).Append('\u0001');
            foreach (string s in Telefones.Select(v => "t" + v.Onde + v.Texto).Concat(Correios.Select(v => "c" + v.Onde + v.Texto)).Concat(Moradas.Select(m => "m" + m.Onde + m.Junta)).Concat(Sites.Select(s => "s" + s)).OrderBy(s => s, StringComparer.Ordinal)) b.Append(s).Append('\u0001');
            return Marca(Encoding.UTF8.GetBytes(b.ToString()));
        }

        public string ResumoFoto() { return Foto == null || Foto.Length == 0 ? string.Empty : Marca(Foto); }

        // FNV-1a, 64 bits: only to compare with itself, never for safety
        internal static string Marca(byte[] data)
        {
            ulong h = 14695981039346656037UL;
            unchecked { foreach (byte x in data) { h ^= x; h *= 1099511628211UL; } }
            return h.ToString("x16");
        }
    }

    public sealed class Leitura
    {
        public List<Cartao> Cartoes = new List<Cartao>();
        /// <summary>Cards that begin and do not end, or with nothing in them.</summary>
        public int Estragados;
        /// <summary>Pictures too big, or past what the phone can hold at once.</summary>
        public int FotosFora;
    }

    /// <summary>
    /// Cards in a file: vCard 2.1 (what Android writes), 3.0 (iPhone, Google) and 4.0. The file is read as bytes, one char each, and only
    /// each value is turned into text: a folded line may cut a letter in two, and each card may say its own encoding.
    /// </summary>
    public static class Vcard
    {
        private const int FotoMaior = 4 * 1024 * 1024, LinhaMaior = FotoMaior / 3 * 4 + 100 * 1024;
        private static readonly Encoding Um = Encoding.GetEncoding("iso-8859-1");
        private static readonly Encoding Certo = new UTF8Encoding(false, true);

        public static Leitura Ler(byte[] file) { return Ler(new MemoryStream(file), 60 * 1024 * 1024); }

        /// <summary>Card by card: a file with photographs may be bigger than what the phone gives an app. mostPhotos: how many bytes of them to keep.</summary>
        public static Leitura Ler(Stream file, long mostPhotos)
        {
            int one = file.ReadByte(), two = file.ReadByte(), three = file.ReadByte();
            if ((one == 0xFF && two == 0xFE) || (one == 0xFE && two == 0xFF))
            {
                file.Position = 2;
                using (StreamReader r = new StreamReader(file, one == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode, false)) file = new MemoryStream(Encoding.UTF8.GetBytes(r.ReadToEnd()));
            }
            else if (one != 0xEF || two != 0xBB || three != 0xBF) file.Position = 0;

            Leitura all = new Leitura();
            List<string> card = null;
            int inside = 0; long photos = 0;
            foreach (string line in Linhas(file))
            {
                string bare = line.Trim();
                if (bare.Equals("BEGIN:VCARD", StringComparison.OrdinalIgnoreCase))
                {
                    // a card within a card (2.1's AGENT) is skipped; any other beginning means the one before was cut
                    if (card != null && card.Count > 0 && card[card.Count - 1].StartsWith("AGENT", StringComparison.OrdinalIgnoreCase)) { inside++; continue; }
                    if (card != null) all.Estragados++;
                    card = new List<string>(); inside = 0;
                }
                else if (bare.Equals("END:VCARD", StringComparison.OrdinalIgnoreCase))
                {
                    if (inside > 0) { inside--; continue; }
                    if (card == null) continue;
                    Cartao c = null;
                    try { c = Um1(card); } catch (Exception) { }   // one bad card does not take the others with it
                    if (c == null) all.Estragados++;
                    else
                    {
                        if (c.Foto != null && photos + c.Foto.Length > mostPhotos) { c.Foto = null; c.FotoFora = true; }
                        if (c.Foto != null) photos += c.Foto.Length;
                        if (c.FotoFora) all.FotosFora++;
                        all.Cartoes.Add(c);
                    }
                    card = null;
                }
                else if (card != null && inside == 0 && bare.Length > 0) card.Add(line);
            }
            if (card != null) all.Estragados++;
            return all;
        }

        // whole lines, the folded ones joined
        private static IEnumerable<string> Linhas(Stream file)
        {
            StringBuilder now = null;
            bool soft = false;   // the last line ended in "=" and its value is quoted-printable: it goes on in the next
            foreach (string raw in Cruas(file))
            {
                bool more = now != null && now.Length > LinhaMaior;   // nothing real is this long: the rest is let go, and the picture counted as too big
                if (soft) { if (!more) now.Append(raw); }
                else if (now != null && raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t')) { if (!more) now.Append(raw, 1, raw.Length - 1); }
                else { if (now != null) yield return now.ToString(); now = new StringBuilder(raw); }
                soft = false;
                if (raw.EndsWith("=", StringComparison.Ordinal) && now.Length > 0 && now[now.Length - 1] == '=' && Quoted(now)) { now.Length--; soft = true; }
            }
            if (now != null) yield return now.ToString();
        }

        // as they are in the file, ended by CR LF, LF or CR
        private static IEnumerable<string> Cruas(Stream file)
        {
            byte[] block = new byte[64 * 1024];
            StringBuilder line = new StringBuilder();
            bool cr = false;
            int n;
            while ((n = file.Read(block, 0, block.Length)) > 0)
            {
                int from = 0;
                for (int i = 0; i < n; i++)
                {
                    if (block[i] != 10 && block[i] != 13) { cr = false; continue; }
                    if (block[i] == 10 && cr) { cr = false; from = i + 1; continue; }
                    cr = block[i] == 13;
                    if (line.Length <= LinhaMaior) line.Append(Um.GetString(block, from, i - from));
                    from = i + 1;
                    yield return line.ToString();
                    line.Clear();
                }
                if (line.Length <= LinhaMaior) line.Append(Um.GetString(block, from, n - from));
            }
            if (line.Length > 0) yield return line.ToString();
        }

        private static bool Quoted(StringBuilder line)
        {
            string head = line.ToString(0, Math.Min(line.Length, 200));
            int colon = head.IndexOf(':');
            return colon > 0 && head.IndexOf("QUOTED-PRINTABLE", 0, colon, StringComparison.OrdinalIgnoreCase) > 0;
        }

        private sealed class Campo
        {
            public string Grupo = string.Empty, Nome, Cru;
            public List<string> Tipos = new List<string>();   // TYPE=a,b and 2.1's bare words, in capitals
            public string Cifra = string.Empty;

            public bool Tem(string t) { return Tipos.Contains(t); }

            public string Texto()
            {
                if (Cifra == "QUOTED-PRINTABLE" || Cifra == "Q") return Letra(Solta(Cru));
                if (Cifra == "BASE64" || Cifra == "B") { try { return Letra(Convert.FromBase64String(Cru.Trim())); } catch (FormatException) { return string.Empty; } }
                return Letra(Um.GetBytes(Cru));
            }

            private string Letra(byte[] b)
            {
                try { return Certo.GetString(b); }
                catch (ArgumentException) { return Um.GetString(b); }   // not UTF-8: an old phone's letters
            }

            private static byte[] Solta(string s)
            {
                List<byte> b = new List<byte>(s.Length);
                for (int i = 0; i < s.Length; i++)
                {
                    int a, c;
                    if (s[i] == '=' && i + 2 < s.Length && (a = Hex(s[i + 1])) >= 0 && (c = Hex(s[i + 2])) >= 0) { b.Add((byte)(a * 16 + c)); i += 2; }
                    else b.Add((byte)s[i]);
                }
                return b.ToArray();
            }

            private static int Hex(char c) { return c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1; }
        }

        private static Campo Abrir(string line)
        {
            int colon = -1; bool quotes = false;
            for (int i = 0; i < line.Length && colon < 0; i++) { if (line[i] == '"') quotes = !quotes; else if (line[i] == ':' && !quotes) colon = i; }
            if (colon <= 0) return null;
            string[] head = Cortar(line.Substring(0, colon), ';');
            Campo f = new Campo { Nome = head[0].Trim().ToUpperInvariant(), Cru = line.Substring(colon + 1) };
            int dot = f.Nome.IndexOf('.');
            if (dot >= 0) { f.Grupo = f.Nome.Substring(0, dot); f.Nome = f.Nome.Substring(dot + 1); }
            foreach (string p in head.Skip(1))
            {
                int eq = p.IndexOf('=');
                string name = eq < 0 ? string.Empty : p.Substring(0, eq).Trim().ToUpperInvariant(), value = (eq < 0 ? p : p.Substring(eq + 1)).Trim().Trim('"').ToUpperInvariant();
                if (name == "ENCODING") f.Cifra = value;
                else if (name == "TYPE") f.Tipos.AddRange(value.Split(','));
                else if (name.Length == 0)
                {
                    if (value == "QUOTED-PRINTABLE" || value == "BASE64") f.Cifra = value; else f.Tipos.Add(value);
                }
            }
            return f;
        }

        private static string[] Cortar(string s, char by)
        {
            List<string> parts = new List<string>(); bool quotes = false; int from = 0;
            for (int i = 0; i < s.Length; i++) { if (s[i] == '"') quotes = !quotes; else if (s[i] == by && !quotes) { parts.Add(s.Substring(from, i - from)); from = i + 1; } }
            parts.Add(s.Substring(from));
            return parts.ToArray();
        }

        // "a;b\;c" in its parts, with the marks taken off
        private static List<string> Partes(string s, char by = ';')
        {
            List<string> parts = new List<string>(); StringBuilder b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    if (n == 'n' || n == 'N') b.Append('\n'); else if (n == ';' || n == ',' || n == '\\' || n == ':') b.Append(n); else b.Append('\\').Append(n);
                }
                else if (s[i] == by && by != '\0') { parts.Add(b.ToString().Trim()); b.Clear(); }
                else b.Append(s[i]);
            }
            parts.Add(b.ToString().Trim());
            return parts;
        }

        private static string Liso(string s) { return Partes(s, '\0')[0]; }
        private static string Parte(List<string> p, int i) { return i < p.Count ? p[i] : string.Empty; }

        private static Cartao Um1(List<string> lines)
        {
            List<Campo> fields = lines.Select(Abrir).Where(f => f != null).ToList();
            Cartao c = new Cartao();
            string shown = string.Empty;
            bool omitYear = false;
            foreach (Campo f in fields)
            {
                if (f.Nome == "PHOTO") { if (c.Foto == null) c.Foto = Fotografia(f); if (c.Foto == null && f.Cru.Length > FotoMaior / 3 * 4) c.FotoFora = true; continue; }
                string t = f.Texto().Replace("\r\n", "\n");
                if (t.Trim().Length == 0) continue;
                switch (f.Nome)
                {
                    case "UID": c.Uid = Liso(t); break;
                    case "FN": if (shown.Length == 0) shown = Liso(t); break;
                    case "N":
                        List<string> n = Partes(t);
                        c.Apelido = Parte(n, 0); c.Nome = Parte(n, 1); c.Meio = Parte(n, 2); c.Antes = Parte(n, 3); c.Depois = Parte(n, 4);
                        break;
                    case "NICKNAME": c.Alcunha = Liso(t); break;
                    case "ORG": List<string> o = Partes(t); c.Empresa = Parte(o, 0); c.Seccao = Parte(o, 1); break;
                    case "TITLE": c.Cargo = Liso(t); break;
                    case "NOTE": c.Nota = (c.Nota.Length > 0 ? c.Nota + "\n" : string.Empty) + Liso(t); break;
                    case "URL": Junta(c.Sites, Liso(t)); break;
                    case "BDAY": omitYear = lines.Any(l => l.StartsWith("BDAY", StringComparison.OrdinalIgnoreCase) && l.IndexOf("OMIT-YEAR", StringComparison.OrdinalIgnoreCase) > 0); Anos(c, Liso(t)); if (omitYear) c.Ano = 0; break;
                    case "TEL":
                        string number = Liso(t);
                        if (number.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)) { number = number.Substring(4); int semi = number.IndexOf(';'); if (semi > 0) number = number.Substring(0, semi); }
                        if (number.Any(char.IsDigit) && !c.Telefones.Any(v => v.Texto == number)) c.Telefones.Add(new Valor { Texto = number, Onde = Sitio(f, true) });
                        break;
                    case "EMAIL":
                        string mail = Liso(t);
                        if (mail.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) mail = mail.Substring(7);
                        if (!c.Correios.Any(v => v.Texto.Equals(mail, StringComparison.OrdinalIgnoreCase))) c.Correios.Add(new Valor { Texto = mail, Onde = Sitio(f, false) });
                        break;
                    case "ADR":
                        List<string> a = Partes(t);
                        Morada m = new Morada { Onde = Sitio(f, false), Rua = string.Join("\n", new[] { Parte(a, 2), Parte(a, 1), Parte(a, 0) }.Where(x => x.Length > 0)), Cidade = Parte(a, 3), Regiao = Parte(a, 4), Codigo = Parte(a, 5), Pais = Parte(a, 6) };
                        if (!m.Vazia && !c.Moradas.Any(x => x.Junta == m.Junta)) c.Moradas.Add(m);
                        break;
                    case "X-ANDROID-CUSTOM":   // Android's own: the nickname goes here in a 2.1 card
                        List<string> x1 = Partes(t);
                        if (Parte(x1, 0) == "vnd.android.cursor.item/nickname" && c.Alcunha.Length == 0) c.Alcunha = Parte(x1, 1);
                        break;
                }
            }
            if (c.Nome.Length + c.Apelido.Length + c.Meio.Length == 0) { c.Nome = shown; c.Antes = c.Depois = string.Empty; }
            // nobody's name: the company, or the number or address itself, so that the card can be found
            if (c.Nome.Length + c.Apelido.Length + c.Meio.Length == 0) c.Nome = c.Alcunha.Length > 0 ? c.Alcunha : c.Empresa.Length > 0 ? c.Empresa : c.Telefones.Count > 0 ? c.Telefones[0].Texto : c.Correios.Count > 0 ? c.Correios[0].Texto : string.Empty;
            return c.Nome.Length + c.Apelido.Length + c.Meio.Length == 0 ? null : c;
        }

        private static void Junta(List<string> list, string s) { if (s.Length > 0 && !list.Contains(s)) list.Add(s); }

        private static Onde Sitio(Campo f, bool phone)
        {
            bool fax = f.Tem("FAX"), work = f.Tem("WORK"), home = f.Tem("HOME");
            if (phone && fax) return home ? Onde.FaxCasa : Onde.Fax;
            if (phone && f.Tem("PAGER")) return Onde.Pager;
            if (phone && (f.Tem("CELL") || f.Tem("IPHONE"))) return Onde.Movel;
            return work ? Onde.Trabalho : home ? Onde.Casa : Onde.Outro;
        }

        // 1980-05-03, 19800503, --0503, --05-03, with or without the hour
        private static void Anos(Cartao c, string s)
        {
            int t = s.IndexOf('T'); if (t > 0) s = s.Substring(0, t);
            string d = new string(s.Where(char.IsDigit).ToArray());
            int y = 0, m, day;
            if (d.Length == 8) { y = int.Parse(d.Substring(0, 4)); d = d.Substring(4); }
            else if (d.Length != 4 || !s.StartsWith("--", StringComparison.Ordinal)) return;
            m = int.Parse(d.Substring(0, 2)); day = int.Parse(d.Substring(2, 2));
            if (y == 1604) y = 0;   // the iPhone's way of not saying the year
            if (y != 0 && y < 1700) return;
            if (m < 1 || m > 12 || day < 1 || day > DateTime.DaysInMonth(y == 0 ? 2000 : y, m)) return;
            c.Ano = y; c.Mes = m; c.Dia = day;
        }

        private static byte[] Fotografia(Campo f)
        {
            string s = f.Cru;
            if (s.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase)) { int comma = s.IndexOf(','); if (comma < 0) return null; s = s.Substring(comma + 1).Replace("%2B", "+").Replace("%2F", "/").Replace("%3D", "="); }
            else if (f.Cifra != "B" && f.Cifra != "BASE64") return null;   // an address: nothing is fetched
            if (s.Length > FotoMaior / 3 * 4) return null;
            try
            {
                byte[] b = Convert.FromBase64String(s.Replace(" ", string.Empty).Replace("\t", string.Empty));
                bool picture = b.Length > 8 && ((b[0] == 0xFF && b[1] == 0xD8) || (b[0] == 0x89 && b[1] == 0x50) || (b[0] == 0x47 && b[1] == 0x49) || (b[0] == 0x42 && b[1] == 0x4D));
                return picture ? b : null;
            }
            catch (FormatException) { return null; }
        }

        // ---- the other way: 3.0, which Android, the iPhone, Google and Outlook all read ----

        public static void Escrever(Cartao c, Stream to)
        {
            StringBuilder b = new StringBuilder();
            Action<string, string> line = (head, value) => { if (value.Length > 0) Dobrar(b, head + ":" + value); };
            line("BEGIN", "VCARD"); line("VERSION", "3.0");
            line("N", string.Join(";", new[] { c.Apelido, c.Nome, c.Meio, c.Antes, c.Depois }.Select(Marcar)));
            line("FN", Marcar(c.Completo));
            line("UID", Marcar(c.Uid)); line("NICKNAME", Marcar(c.Alcunha));
            if (c.Empresa.Length + c.Seccao.Length > 0) line("ORG", Marcar(c.Empresa) + (c.Seccao.Length > 0 ? ";" + Marcar(c.Seccao) : string.Empty));
            line("TITLE", Marcar(c.Cargo));
            foreach (Valor v in c.Telefones) line("TEL" + Tipo(v.Onde), Marcar(v.Texto));
            foreach (Valor v in c.Correios) line("EMAIL;TYPE=INTERNET" + Tipo(v.Onde).Replace(";TYPE=", ","), Marcar(v.Texto));
            foreach (Morada m in c.Moradas) line("ADR" + Tipo(m.Onde), string.Join(";", new[] { string.Empty, string.Empty, m.Rua, m.Cidade, m.Regiao, m.Codigo, m.Pais }.Select(Marcar)));
            foreach (string s in c.Sites) line("URL", Marcar(s));
            if (c.Dia > 0) line("BDAY", c.Ano > 0 ? c.Ano.ToString("0000") + "-" + c.Mes.ToString("00") + "-" + c.Dia.ToString("00") : "--" + c.Mes.ToString("00") + "-" + c.Dia.ToString("00"));
            line("NOTE", Marcar(c.Nota));
            if (c.Foto != null && c.Foto.Length > 0) line("PHOTO;ENCODING=b;TYPE=" + (c.Foto[0] == 0x89 ? "PNG" : c.Foto[0] == 0x47 ? "GIF" : "JPEG"), Convert.ToBase64String(c.Foto));
            line("END", "VCARD");
            byte[] all = Encoding.UTF8.GetBytes(b.ToString());
            to.Write(all, 0, all.Length);
        }

        private static string Marcar(string s) { return s.Replace("\\", "\\\\").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\\n").Replace(";", "\\;").Replace(",", "\\,"); }

        private static string Tipo(Onde o)
        {
            return o == Onde.Movel ? ";TYPE=CELL" : o == Onde.Casa ? ";TYPE=HOME" : o == Onde.Trabalho ? ";TYPE=WORK" : o == Onde.Fax ? ";TYPE=WORK,FAX" : o == Onde.FaxCasa ? ";TYPE=HOME,FAX" : o == Onde.Pager ? ";TYPE=PAGER" : string.Empty;
        }

        // 75 bytes a line at most, never in the middle of a letter
        private static void Dobrar(StringBuilder b, string s)
        {
            int used = 0;
            for (int i = 0; i < s.Length; i++)
            {
                bool pair = char.IsHighSurrogate(s[i]) && i + 1 < s.Length;
                int size = pair ? 4 : s[i] < 0x80 ? 1 : s[i] < 0x800 ? 2 : 3;
                if (used + size > 75) { b.Append("\r\n "); used = 1; }
                b.Append(s[i]); if (pair) b.Append(s[++i]);
                used += size;
            }
            b.Append("\r\n");
        }
    }
}

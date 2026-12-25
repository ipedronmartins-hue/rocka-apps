using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace Documentos
{
    internal enum Tipo { Titulo, Texto, Ponto, Linha, Imagem }
    internal sealed class Pedaco { public string Texto; public bool Forte, Deitado; }

    /// <summary>One piece of a document, from top to bottom.</summary>
    internal sealed class Bloco
    {
        public Tipo Tipo; public int Nivel; public List<Pedaco> Pedacos = new List<Pedaco>(); public string[] Celulas; public string Imagem; internal int Letras;
        public string Texto { get { return Celulas != null ? string.Join("\t", Celulas) : string.Concat(Pedacos.Select(p => p.Texto)); } }
    }

    internal sealed class Tabela { public string Nome; public List<string[]> Linhas = new List<string[]>(); public bool Cortada; public int Colunas; internal int Ultima; }

    /// <summary>What was read: a text (Blocos) or sheets of cells (Tabelas).</summary>
    internal sealed class Lido { public List<Bloco> Blocos; public List<Tabela> Tabelas; public bool Cortado; }

    /// <summary>The file is not what its name says, or it is locked.</summary>
    internal sealed class NaoDaException : Exception { public readonly string Porque; public NaoDaException(string why, Exception from = null) : base(why, from) { Porque = why; } }

    /// <summary>Reads Word, Excel and PowerPoint files (the new kinds, which are packed XML), plain text and CSV. Only to be read: how the page looked is not kept.</summary>
    internal static class Leitura
    {
        public const int MaisBlocos = 20000, MaisLinhas = 5000, MaisColunas = 60; private const long MaisPeca = 40L << 20; private const int MaisTexto = 8 << 20, MaisCelula = 32000, MaisParagrafo = 200000;

        public static Lido Abrir(Stream s, string name)
        {
            string kind = Path.GetExtension(name ?? string.Empty).ToLowerInvariant();
            try
            {
                if (kind == ".docx" || kind == ".xlsx" || kind == ".pptx" || kind == ".docm" || kind == ".xlsm" || kind == ".pptm")
                {
                    byte[] head = new byte[4]; int n = s.Read(head, 0, 4); s.Position = 0;
                    if (n == 4 && head[0] == 0xD0 && head[1] == 0xCF) throw new NaoDaException("senha");   // a locked one is wrapped in the old kind
                    using (ZipArchive z = new ZipArchive(s, ZipArchiveMode.Read, true)) return kind.StartsWith(".doc", StringComparison.Ordinal) ? Word(z) : kind.StartsWith(".xls", StringComparison.Ordinal) ? Excel(z) : Slides(z);
                }
                bool cut; string text = Texto(s, out cut); Lido o = kind == ".csv" || kind == ".tsv" ? Csv(text) : Simples(text); o.Cortado |= cut; return o;
            }
            catch (InvalidDataException ex) { throw new NaoDaException("estragado", ex); }
            catch (XmlException ex) { throw new NaoDaException("estragado", ex); }
        }

        // ---- plain text ----

        private static Lido Simples(string text)
        {
            Lido o = new Lido { Blocos = new List<Bloco>() };
            foreach (string l in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (o.Blocos.Count >= MaisBlocos) { o.Cortado = true; break; }
                // a line with no end would be one enormous piece
                for (int at = 0; at == 0 || at < l.Length;) { int n = Math.Min(4000, l.Length - at); if (at + n < l.Length && char.IsHighSurrogate(l[at + n - 1])) n--; Bloco b = new Bloco { Tipo = Tipo.Texto }; b.Pedacos.Add(new Pedaco { Texto = l.Substring(at, n) }); o.Blocos.Add(b); at += Math.Max(1, n); if (o.Blocos.Count >= MaisBlocos) break; }
            }
            return o;
        }

        // of a huge file only the beginning is read: more than this is never shown anyway
        private static string Texto(Stream s, out bool cut)
        {
            byte[] b = new byte[MaisTexto]; int all = 0, got; while (all < b.Length && (got = s.Read(b, all, b.Length - all)) > 0) all += got;
            cut = all == b.Length && s.ReadByte() >= 0; bool wide = all >= 2 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF);
            if (cut && !wide) { int end = Array.LastIndexOf(b, (byte)'\n'); if (end > 0) all = end; }   // not in the middle of a letter
            if (all < b.Length) Array.Resize(ref b, all);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(b); } catch (ArgumentException) { }
            // older files of Windows in Portuguese
            const string High = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008dŽ\u008f\u0090‘’“”•–—˜™š›œ\u009džŸ"; char[] c = new char[b.Length];
            for (int i = 0; i < b.Length; i++) c[i] = b[i] >= 0x80 && b[i] < 0xA0 ? High[b[i] - 0x80] : (char)b[i];
            return new string(c);
        }

        private static Lido Csv(string text)
        {
            // what parts the cells: whichever there is most of in the first lines, outside quotes
            int semi = 0, comma = 0, tab = 0, lines = 0; bool quoted = false;
            foreach (char c in text) { if (c == '"') quoted = !quoted; else if (!quoted) { if (c == ';') semi++; else if (c == ',') comma++; else if (c == '\t') tab++; else if (c == '\n' && ++lines >= 20) break; } }
            char part = tab > 0 && tab >= semi && tab >= comma ? '\t' : semi > 0 && semi * 2 >= comma ? ';' : ',';
            Tabela t = new Tabela { Nome = string.Empty }; List<string> row = new List<string>(); StringBuilder cell = new StringBuilder(); quoted = false;
            Action endCell = () => { if (row.Count < MaisColunas) row.Add(cell.ToString()); else t.Cortada = true; cell.Clear(); }; Action<char> put = c => { if (cell.Length < MaisCelula) cell.Append(c); else t.Cortada = true; };   // a quote that is never closed takes the rest of the file
           
            Action endRow = () => { endCell(); if (row.Count > 1 || row[0].Length > 0) t.Linhas.Add(row.ToArray()); row.Clear(); };
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted) { if (c != '"') put(c); else if (i + 1 < text.Length && text[i + 1] == '"') { put('"'); i++; } else quoted = false; }
                else if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == part) endCell();
                else if (c == '\n') { endRow(); if (t.Linhas.Count >= MaisLinhas) { t.Cortada |= i + 1 < text.Length; break; } }
                else if (c != '\r') put(c);
            }
            if (cell.Length > 0 || row.Count > 0) endRow();
            return Folhas(t);
        }

        private static Lido Folhas(params Tabela[] all) { foreach (Tabela t in all) t.Colunas = t.Linhas.Count == 0 ? 0 : t.Linhas.Max(r => r.Length); return new Lido { Tabelas = all.ToList(), Cortado = all.Any(t => t.Cortada) }; }

        // ---- the packed kinds ----

        private static XmlReader Xml(ZipArchive z, string name)
        {
            ZipArchiveEntry e = z.GetEntry(name); if (e == null) return null;
            return XmlReader.Create(new Medido(e.Open(), MaisPeca), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, IgnoreProcessingInstructions = true, CloseInput = true });
        }

        // a small file can unpack into a huge one: past the limit it stops
        private sealed class Medido : Stream
        {
            private readonly Stream _s; private long _left; public Medido(Stream s, long most) { _s = s; _left = most; }
            public override int Read(byte[] b, int o, int n) { int r = _s.Read(b, o, n); if ((_left -= r) < 0) throw new NaoDaException("grande"); return r; }
            protected override void Dispose(bool d) { if (d) _s.Dispose(); base.Dispose(d); }
            public override bool CanRead { get { return true; } } public override bool CanSeek { get { return false; } } public override bool CanWrite { get { return false; } } public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } } public override void Flush() { } public override long Seek(long o, SeekOrigin w) { throw new NotSupportedException(); } public override void SetLength(long v) { throw new NotSupportedException(); } public override void Write(byte[] b, int o, int n) { throw new NotSupportedException(); }
        }

        private static string At(XmlReader r, string name) { for (bool ok = r.MoveToFirstAttribute(); ok; ok = r.MoveToNextAttribute()) if (r.LocalName == name) { string v = r.Value; r.MoveToElement(); return v; } r.MoveToElement(); return null; }
        private static string Rid(XmlReader r, string name) { for (bool ok = r.MoveToFirstAttribute(); ok; ok = r.MoveToNextAttribute()) if (r.LocalName == name && r.Prefix.Length > 0) { string v = r.Value; r.MoveToElement(); return v; } r.MoveToElement(); return null; }

        private static Dictionary<string, string> Ligacoes(ZipArchive z, string part)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(); int cut = part.LastIndexOf('/'); string dir = part.Substring(0, cut + 1);
            using (XmlReader r = Xml(z, dir + "_rels/" + part.Substring(cut + 1) + ".rels"))
                while (r != null && r.Read())
                {
                    if (r.NodeType != XmlNodeType.Element || r.LocalName != "Relationship" || At(r, "TargetMode") == "External") continue;
                    string id = At(r, "Id"), to = At(r, "Target"); if (id == null || to == null) continue;
                    if (to.StartsWith("/", StringComparison.Ordinal)) to = to.Substring(1); else { to = dir + to; }
                    List<string> way = new List<string>(); foreach (string s in to.Split('/')) if (s == ".." && way.Count > 0) way.RemoveAt(way.Count - 1); else if (s != "." && s != "..") way.Add(s);
                    d[id] = string.Join("/", way);
                }
            return d;
        }

        /// <summary>A picture of the document, by the name its piece carries; null when it is not there or too big.</summary>
        public static byte[] Imagem(Stream s, string name)
        {
            using (ZipArchive z = new ZipArchive(s, ZipArchiveMode.Read, true))
            {
                ZipArchiveEntry e = z.GetEntry(name); if (e == null || e.Length > 20 << 20) return null;
                using (Stream from = new Medido(e.Open(), 20 << 20)) using (MemoryStream to = new MemoryStream()) { from.CopyTo(to); return to.ToArray(); }
            }
        }

        // Word and PowerPoint write alike: paragraphs (p) with runs (r) of text (t), tables (tbl) of rows (tr) and cells (tc), pictures (blip)
        private static bool Corpo(XmlReader r, List<Bloco> to, Dictionary<string, string> links, HashSet<string> heads, bool slide)
        {
            Stack<Bloco> outer = new Stack<Bloco>();   // a box of text stands inside a paragraph
            Bloco p = null; List<string> row = null; StringBuilder cell = null; bool bold = false, italic = false, first = true; int skip = -1, depth = 0; bool cut = false;
            while (r.Read())
            {
                if (skip >= 0) { if (r.Depth > skip || (r.Depth == skip && r.NodeType != XmlNodeType.EndElement)) continue; skip = -1; continue; }
                string n = r.LocalName;
                if (r.NodeType == XmlNodeType.Element)
                {
                    bool empty = r.IsEmptyElement;
                    switch (n)
                    {
                        // taken out by somebody, codes of a field, and the second copy that is there for older programs
                        case "del": case "moveFrom": case "instrText": case "delText": case "tabs": case "Fallback": if (!empty) skip = r.Depth; break;
                        case "tbl": if (!empty) depth++; break;
                        case "tr": if (depth == 1 && !empty) row = new List<string>(); break;
                        case "tc": if (depth == 1 && row != null) { if (empty) row.Add(string.Empty); else cell = new StringBuilder(); } break;
                        case "p": bold = italic = false; if (cell == null && !empty) { outer.Push(p); p = new Bloco { Tipo = Tipo.Texto }; } else if (cell != null && cell.Length > 0) cell.Append('\n'); break;
                        case "pStyle": if (p != null) { string s = At(r, "val") ?? string.Empty; int level = Titulo(s, heads); if (level > 0) { p.Tipo = Tipo.Titulo; p.Nivel = level; } } break;
                        case "ph": if (slide) { string kind = At(r, "type"); first = kind == "title" || kind == "ctrTitle"; } break;
                        case "sp": if (slide) first = false; break;
                        case "numPr": case "buChar": case "buAutoNum": if (p != null && p.Tipo != Tipo.Titulo) p.Tipo = Tipo.Ponto; break;
                        case "ilvl": if (p != null && p.Tipo == Tipo.Ponto) { int l; int.TryParse(At(r, "val"), out l); p.Nivel = Math.Max(0, Math.Min(5, l)); } break;
                        case "r": bold = italic = false; break;
                        case "rPr": if (slide) { bold = Sim(At(r, "b"), false); italic = Sim(At(r, "i"), false); } break;
                        case "b": if (!slide) bold = Sim(At(r, "val"), true); break;
                        case "i": if (!slide) italic = Sim(At(r, "val"), true); break;
                        case "tab": if (r.Depth > 0 && !slide) Junta(p, cell, "\t", bold, italic); break;
                        case "br": case "cr": Junta(p, cell, "\n", bold, italic); break;
                        case "noBreakHyphen": Junta(p, cell, "\u2011", bold, italic); break;
                        case "blip":
                            string id = Rid(r, "embed"), file; if (id != null && links.TryGetValue(id, out file) && to.Count < MaisBlocos) to.Add(new Bloco { Tipo = Tipo.Imagem, Imagem = file });
                            break;
                        case "t": if (!empty) { string s = Dentro(r); Junta(p, cell, s, bold, italic); } break;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement)
                {
                    if (n == "p" && cell == null && p != null)
                    {
                        if (slide && first) { p.Tipo = Tipo.Titulo; p.Nivel = 2; }
                        cut |= p.Letras > MaisParagrafo; Parte(p, to);
                        p = outer.Pop();
                    }
                    else if (n == "tc" && depth == 1 && cell != null) { row.Add(cell.ToString().Trim()); cell = null; }
                    else if (n == "tr" && depth == 1 && row != null) { if (row.Any(c => c.Length > 0)) to.Add(new Bloco { Tipo = Tipo.Linha, Celulas = row.ToArray() }); row = null; }
                    else if (n == "tbl") depth--;
                    if (to.Count >= MaisBlocos) return true;
                }
            }
            return cut;
        }

        // an enormous paragraph goes in pieces the screen can hold
        private static void Parte(Bloco p, List<Bloco> to)
        {
            if (p.Texto.Trim().Length == 0) return; if (p.Letras <= 4000) { to.Add(p); return; }
            Bloco b = null; int left = 0;
            foreach (Pedaco x in p.Pedacos)
                for (int at = 0; at < x.Texto.Length && to.Count < MaisBlocos;)
                {
                    if (left <= 1) { to.Add(b = new Bloco { Tipo = b == null ? p.Tipo : Tipo.Texto, Nivel = p.Nivel }); left = 4000; }
                    int n = Math.Min(left, x.Texto.Length - at); if (at + n < x.Texto.Length && char.IsHighSurrogate(x.Texto[at + n - 1])) n--;
                    b.Pedacos.Add(new Pedaco { Texto = x.Texto.Substring(at, n), Forte = x.Forte, Deitado = x.Deitado }); at += n; left -= n;
                }
        }

        // the text of an element, leaving the reader on its end
        private static string Dentro(XmlReader r) { StringBuilder s = new StringBuilder(); int d = r.Depth; while (r.Read() && r.Depth > d) if (r.NodeType == XmlNodeType.Text || r.NodeType == XmlNodeType.CDATA || r.NodeType == XmlNodeType.SignificantWhitespace || r.NodeType == XmlNodeType.Whitespace) s.Append(r.Value); return s.ToString(); }
        private static bool Sim(string v, bool without) { return v == null ? without : v != "0" && v != "false" && v != "off"; }

        private static void Junta(Bloco p, StringBuilder cell, string text, bool bold, bool italic)
        {
            if (cell != null) { if (cell.Length < MaisCelula) cell.Append(text); return; }
            if (p == null || (p.Letras += text.Length) > MaisParagrafo) return;
            Pedaco last = p.Pedacos.Count > 0 ? p.Pedacos[p.Pedacos.Count - 1] : null;
            if (last != null && last.Forte == bold && last.Deitado == italic) last.Texto += text; else p.Pedacos.Add(new Pedaco { Texto = text, Forte = bold, Deitado = italic });
        }

        private static int Titulo(string style, HashSet<string> heads)
        {
            string s = style.ToLowerInvariant(); foreach (string h in heads) if (h.StartsWith(s + "=", StringComparison.Ordinal)) s = h.Substring(s.Length + 1);
            if (s == "title" || s == "ttulo" || s == "título") return 1;
            foreach (string w in new[] { "heading", "ttulo", "título" }) if (s.StartsWith(w, StringComparison.Ordinal)) { int l; return int.TryParse(s.Substring(w.Length).Trim(), out l) && l >= 1 && l <= 9 ? Math.Min(l, 4) : 0; }
            return 0;
        }

        private static Lido Word(ZipArchive z)
        {
            HashSet<string> heads = new HashSet<string>(); string id = null;   // "id=real name": in other languages the id is a number or a word of that language
            using (XmlReader r = Xml(z, "word/styles.xml"))
                while (r != null && r.Read()) if (r.NodeType == XmlNodeType.Element) { if (r.LocalName == "style") id = At(r, "styleId"); else if (r.LocalName == "name" && id != null) { heads.Add(id.ToLowerInvariant() + "=" + (At(r, "val") ?? string.Empty).ToLowerInvariant()); id = null; } }
            Lido o = new Lido { Blocos = new List<Bloco>() }; Dictionary<string, string> links = Ligacoes(z, "word/document.xml");
            using (XmlReader r = Xml(z, "word/document.xml")) { if (r == null) throw new NaoDaException("estragado"); o.Cortado = Corpo(r, o.Blocos, links, heads, false); }
            return o;
        }

        private static Lido Slides(ZipArchive z)
        {
            Lido o = new Lido { Blocos = new List<Bloco>() }; Dictionary<string, string> links = Ligacoes(z, "ppt/presentation.xml"); List<string> slides = new List<string>();
            using (XmlReader r = Xml(z, "ppt/presentation.xml")) { if (r == null) throw new NaoDaException("estragado"); while (r.Read()) if (r.NodeType == XmlNodeType.Element && r.LocalName == "sldId") { string id = Rid(r, "id"), s; if (id != null && links.TryGetValue(id, out s)) slides.Add(s); } }
            for (int i = 0; i < slides.Count && !o.Cortado; i++)
            {
                Bloco head = new Bloco { Tipo = Tipo.Titulo, Nivel = 9 }; head.Pedacos.Add(new Pedaco { Texto = (i + 1).ToString(CultureInfo.InvariantCulture) }); o.Blocos.Add(head);   // the number of the slide
                using (XmlReader r = Xml(z, slides[i])) if (r != null) o.Cortado = Corpo(r, o.Blocos, Ligacoes(z, slides[i]), new HashSet<string>(), true);
            }
            return o;
        }

        // ---- Excel ----

        private static Lido Excel(ZipArchive z)
        {
            Dictionary<string, string> links = Ligacoes(z, "xl/workbook.xml"); List<KeyValuePair<string, string>> sheets = new List<KeyValuePair<string, string>>(); bool old = false;
            using (XmlReader r = Xml(z, "xl/workbook.xml"))
            {
                if (r == null) throw new NaoDaException("estragado");
                while (r.Read())
                {
                    if (r.NodeType != XmlNodeType.Element) continue;
                    if (r.LocalName == "workbookPr") old = Sim(At(r, "date1904"), false);
                    else if (r.LocalName == "sheet") { string id = Rid(r, "id"), file, state = At(r, "state"); if (id != null && links.TryGetValue(id, out file) && state != "hidden" && state != "veryHidden") sheets.Add(new KeyValuePair<string, string>(At(r, "name") ?? string.Empty, file)); }
                }
            }
            List<string> words = new List<string>(); long letters = 0;
            using (XmlReader r = Xml(z, "xl/sharedStrings.xml"))
            {
                StringBuilder s = null;
                while (r != null && r.Read())
                {
                    if (r.NodeType == XmlNodeType.Element) { if (r.LocalName == "si") { if (r.IsEmptyElement) words.Add(string.Empty); else s = new StringBuilder(); } else if (r.LocalName == "rPh" && !r.IsEmptyElement) Salta(r); else if (r.LocalName == "t" && s != null && !r.IsEmptyElement) s.Append(Dentro(r)); }
                    else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "si" && s != null) { if ((letters += s.Length) > 30000000) throw new NaoDaException("grande"); words.Add(s.ToString()); s = null; }
                }
            }
            // how each kind of cell shows its number: "d" a day, "h" an hour, "dh" both, "%" a percentage
            Dictionary<int, string> own = new Dictionary<int, string>(); List<string> looks = new List<string>(); bool xfs = false;
            using (XmlReader r = Xml(z, "xl/styles.xml"))
                while (r != null && r.Read())
                {
                    if (r.LocalName == "cellXfs") xfs = r.NodeType == XmlNodeType.Element && !r.IsEmptyElement;
                    else if (r.NodeType == XmlNodeType.Element && r.LocalName == "numFmt") { int id; if (int.TryParse(At(r, "numFmtId"), out id)) own[id] = Aspeto(At(r, "formatCode") ?? string.Empty); }
                    else if (r.NodeType == XmlNodeType.Element && r.LocalName == "xf" && xfs) { int id; int.TryParse(At(r, "numFmtId"), out id); string look; looks.Add(own.TryGetValue(id, out look) ? look : id >= 14 && id <= 17 ? "d" : id == 22 ? "dh" : (id >= 18 && id <= 21) || (id >= 45 && id <= 47) ? "h" : id == 9 || id == 10 ? "%" : string.Empty); }
                }
            List<Tabela> all = new List<Tabela>(); foreach (var s in sheets) all.Add(Folha(z, s.Key, s.Value, words, looks, old));
            return Folhas(all.ToArray());
        }

        private static void Salta(XmlReader r) { int d = r.Depth; while (r.Read() && r.Depth > d) { } }

        private static string Aspeto(string code)
        {
            StringBuilder s = new StringBuilder(); bool quoted = false, box = false;
            for (int i = 0; i < code.Length; i++) { char c = code[i]; if (c == '"') quoted = !quoted; else if (quoted) continue; else if (c == '\\' || c == '_' || c == '*') i++; else if (c == '[') { box = true; if (i + 1 < code.Length && "hms".IndexOf(char.ToLowerInvariant(code[i + 1])) >= 0) s.Append('h'); } else if (c == ']') box = false; else if (c == ';') break; else if (!box) s.Append(char.ToLowerInvariant(c)); }
            string f = s.ToString(); bool day = f.IndexOf('d') >= 0 || f.IndexOf('y') >= 0 || f.IndexOf("mmm", StringComparison.Ordinal) >= 0, hour = f.IndexOf('h') >= 0 || f.IndexOf('s') >= 0;
            if (f == "general") return string.Empty;
            return f.IndexOf('%') >= 0 ? "%" : (day ? "d" : string.Empty) + (hour ? "h" : string.Empty);
        }

        private static Tabela Folha(ZipArchive z, string name, string file, List<string> words, List<string> looks, bool old)
        {
            Tabela t = new Tabela { Nome = name }; List<string> row = null; int number = 0, col = 0; string kind = null, value = null, look = string.Empty; bool any = false;
            using (XmlReader r = Xml(z, file))
                while (r != null && r.Read())
                {
                    if (r.NodeType == XmlNodeType.Element)
                    {
                        if (r.LocalName == "row") { int n; number = int.TryParse(At(r, "r"), out n) && n > number ? n : number + 1; row = new List<string>(); col = 0; any = false; }
                        else if (r.LocalName == "c" && row != null)
                        {
                            string at = At(r, "r"); int c = 0; if (at != null) { foreach (char k in at) { if (k < 'A' || k > 'Z') break; c = c * 26 + k - 'A' + 1; if (c > 20000) break; } if (c > 0) col = c - 1; }
                            kind = At(r, "t") ?? "n"; value = null; int s; look = int.TryParse(At(r, "s"), out s) && s >= 0 && s < looks.Count ? looks[s] : string.Empty;
                            if (r.IsEmptyElement) col++;
                        }
                        else if ((r.LocalName == "v" || r.LocalName == "t") && row != null && !r.IsEmptyElement) value += Dentro(r);
                        else if (r.LocalName == "rPh" && !r.IsEmptyElement) Salta(r);
                    }
                    else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "c" && row != null)
                    {
                        if (value != null) { if (col >= MaisColunas) t.Cortada = true; else { while (row.Count <= col) row.Add(string.Empty); row[col] = Valor(kind, value, look, words, old); any |= row[col].Length > 0; } }
                        col++;
                    }
                    else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "row" && row != null)
                    {
                        if (any)
                        {
                            // empty lines in the middle are kept, up to three in a row
                            int gap = Math.Min(3, number - t.Ultima - 1); if (t.Linhas.Count == 0) gap = 0; for (int i = 0; i < gap; i++) t.Linhas.Add(new string[0]);
                            t.Linhas.Add(row.ToArray()); t.Ultima = number;
                            if (t.Linhas.Count >= MaisLinhas) { t.Cortada = true; break; }
                        }
                        row = null;
                    }
                }
            return t;
        }

        private static string Valor(string kind, string v, string look, List<string> words, bool old)
        {
            if (kind == "s") { int i; return int.TryParse(v, out i) && i >= 0 && i < words.Count ? words[i] : string.Empty; }
            if (kind == "b") return v == "1" ? "✓" : "✗";
            double d; if (kind != "n" || !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return v;
            if (look == "%") return (d * 100).ToString("0.##", Rocka.Lingua.Culture) + "%";
            if (look.Length > 0 && d >= 0 && d < 2958465)
            {
                if (look == "h") { TimeSpan h = TimeSpan.FromMinutes(Math.Round(d * 1440)); return ((int)h.TotalHours).ToString("00", CultureInfo.InvariantCulture) + ":" + h.Minutes.ToString("00", CultureInfo.InvariantCulture); }
                // Excel counts a 29 February 1900 that never was
                DateTime day = old ? new DateTime(1904, 1, 1).AddDays(d) : new DateTime(1899, 12, d < 60 ? 31 : 30).AddDays(d); day = day.AddTicks(TimeSpan.TicksPerSecond / 2);
                return day.ToString("d", Rocka.Lingua.Culture) + (look == "dh" ? " " + day.ToString("HH:mm", CultureInfo.InvariantCulture) : string.Empty);
            }
            return Math.Abs(d) >= 1e15 || (d != 0 && Math.Abs(d) < 1e-6) ? d.ToString("G6", Rocka.Lingua.Culture) : d.ToString("0.##########", Rocka.Lingua.Culture);
        }
    }
}

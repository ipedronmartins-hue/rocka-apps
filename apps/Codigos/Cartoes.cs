using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Windows.Data.Json;
using ZXing;
using ZXing.Common;

namespace Codigos
{
    /// <summary>A shop's card: its name and the code the till reads.</summary>
    public sealed class Cartao
    {
        public string Id = Guid.NewGuid().ToString("N"), Nome = string.Empty, Codigo = string.Empty, Nota = string.Empty;
        /// <summary>What is written on the card, when it is not the same as what the code says.</summary>
        public string Numero = string.Empty;
        /// <summary>ZXing's name of the format; empty: only the number.</summary>
        public string Formato = string.Empty;
        public uint Cor = 0xFF5D5A58;
        public string Escrito { get { return Numero.Length > 0 ? Numero : Codigo.Replace(Desenho.Fnc1.ToString(), string.Empty); } }
        public string Marca { get { return Nome.Trim().ToLowerInvariant() + "|" + Codigo + "|" + Formato; } }

        public JsonObject Json()
        {
            JsonObject o = new JsonObject();
            o["i"] = JsonValue.CreateStringValue(Id); o["n"] = JsonValue.CreateStringValue(Nome); o["c"] = JsonValue.CreateStringValue(Codigo); o["f"] = JsonValue.CreateStringValue(Formato);
            o["m"] = JsonValue.CreateStringValue(Numero); o["t"] = JsonValue.CreateStringValue(Nota); o["k"] = JsonValue.CreateNumberValue(Cor);
            return o;
        }
        public static Cartao De(JsonObject o)
        {
            return new Cartao { Id = o.GetNamedString("i"), Nome = o.GetNamedString("n"), Codigo = o.GetNamedString("c"), Formato = o.GetNamedString("f"), Numero = o.GetNamedString("m"), Nota = o.GetNamedString("t"), Cor = (uint)o.GetNamedNumber("k") };
        }
    }

    /// <summary>Draws and reads codes with ZXing.Net.</summary>
    public static class Desenho
    {
        /// <summary>The formats a card may have, and what people call them.</summary>
        public static readonly KeyValuePair<string, string>[] Formatos =
        {
            new KeyValuePair<string, string>("EAN_13", "EAN-13"), new KeyValuePair<string, string>("CODE_128", "Code 128"), new KeyValuePair<string, string>("QR_CODE", "QR"),
            new KeyValuePair<string, string>("EAN_8", "EAN-8"), new KeyValuePair<string, string>("UPC_A", "UPC-A"), new KeyValuePair<string, string>("UPC_E", "UPC-E"), new KeyValuePair<string, string>("CODE_39", "Code 39"),
            new KeyValuePair<string, string>("CODE_93", "Code 93"), new KeyValuePair<string, string>("ITF", "ITF"), new KeyValuePair<string, string>("CODABAR", "Codabar"), new KeyValuePair<string, string>("PDF_417", "PDF417"),
            new KeyValuePair<string, string>("AZTEC", "Aztec"), new KeyValuePair<string, string>("DATA_MATRIX", "Data Matrix"),
        };
        public static string Chama(string format) { return Formatos.Where(f => f.Key == format).Select(f => f.Value).FirstOrDefault() ?? string.Empty; }
        public static bool Barras(string format) { return format != "QR_CODE" && format != "AZTEC" && format != "DATA_MATRIX" && format != "PDF_417"; }

        /// <summary>The mark that starts, and parts, the codes of the GS1 kind: tills tell them from the plain ones by it.</summary>
        public const char Fnc1 = '\u00F1';
        // a Codabar begins and ends with a letter from A to D, and some shops look at which
        private static string Miolo(string s) { return s.Length > 2 && "ABCD".IndexOf(s[0]) >= 0 && "ABCD".IndexOf(s[s.Length - 1]) >= 0 ? s.Substring(1, s.Length - 2) : s; }

        /// <summary>Draws it, reads the drawing, and says whether the same came back.</summary>
        public static bool Confere(string text, string format)
        {
            int w, h; bool[,] d = Fazer(text, format); bool bars = Barras(format);
            byte[] p = Pontos(d, 3, bars ? 90 / d.GetLength(0) + 1 : 3, 11, out w, out h);
            Lido l = Ler(p, w, w, h, true);
            if (l == null) return false;
            if (l.Formato == "UPC_A" && format == "EAN_13") return "0" + l.Texto == text;
            return l.Formato == format && (format == "CODABAR" ? Miolo(l.Texto) == Miolo(text) && (Miolo(text) == text || l.Texto == text) : l.Texto == text);
        }

        private static bool Digitos(string s) { return s.Length > 0 && s.All(c => c >= '0' && c <= '9'); }

        /// <summary>Why this text cannot be a code of this format; null when it can.</summary>
        public static string Problema(string text, string format)
        {
            if (string.IsNullOrEmpty(text)) return Textos.T("Falta o número.", "The number is missing.");
            int size = format == "EAN_13" ? 13 : format == "EAN_8" ? 8 : format == "UPC_A" ? 12 : format == "UPC_E" ? 8 : 0;
            if (size > 0)
            {
                if (!Digitos(text) || text.Length != size) return string.Format(Textos.T("Um {0} tem {1} algarismos.", "A {0} has {1} digits."), Chama(format), size);
                if (format == "UPC_E" && text[0] > '1') return Textos.T("Um UPC-E começa por 0 ou 1.", "A UPC-E starts with 0 or 1.");
                if (!Bate(format == "UPC_E" ? Cheio(text) : text)) return Textos.T("O último algarismo não bate com os outros: há um número trocado.", "The last digit does not match the others: a digit is wrong.");
            }
            else if (format == "ITF" && (!Digitos(text) || text.Length % 2 != 0 || text.Length < 6)) return Textos.T("Um ITF tem um número par de algarismos, pelo menos 6.", "An ITF has an even number of digits, at least 6.");
            // small letters would need the "extended" kinds, which a till reads as something else
            else if ((format == "CODE_39" || format == "CODE_93") && text.Any(c => "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%".IndexOf(c) < 0)) return Textos.T("Este formato só leva maiúsculas, algarismos e - . $ / + %.", "This format only takes capitals, digits and - . $ / + %.");
            else if (format == "CODE_128" && text.Any(c => (c > 126 || c < 32) && c != Fnc1)) return Textos.T("Este formato não leva acentos.", "This format takes no accents.");
            else if (format == "CODABAR" && Miolo(text).Any(c => "0123456789-$:/.+".IndexOf(c) < 0)) return Textos.T("Este formato só leva algarismos e - $ : / . +.", "This format only takes digits and - $ : / . +.");
            else if ((format == "CODE_128" || format == "CODE_39" || format == "CODE_93" || format == "CODABAR" || format == "ITF") && text.Length > 48) return Textos.T("É comprido demais para um código de barras.", "It is too long for a barcode.");
            else if (Encoding.UTF8.GetByteCount(text) > 1200) return Textos.T("É comprido demais.", "It is too long.");
            return null;
        }

        /// <summary>The last digit of the EAN and UPC families.</summary>
        public static bool Bate(string digits)
        {
            int sum = 0;
            for (int i = digits.Length - 2, w = 3; i >= 0; i--, w = 4 - w) sum += (digits[i] - '0') * w;
            return (10 - sum % 10) % 10 == digits[digits.Length - 1] - '0';
        }

        // a UPC-E is a UPC-A with zeros taken out: the check digit is of the long one
        private static string Cheio(string e)
        {
            char l = e[6];
            string m = e.Substring(1, 6), body = l <= '2' ? m.Substring(0, 2) + l + "0000" + m.Substring(2, 3) : l == '3' ? m.Substring(0, 3) + "00000" + m.Substring(3, 2) : l == '4' ? m.Substring(0, 4) + "00000" + m[4] : m.Substring(0, 5) + "0000" + l;
            return e[0] + body + e[7];
        }

        /// <summary>The code, one square (or one bar) per point, without the white around it.</summary>
        public static bool[,] Fazer(string text, string format)
        {
            string wrong = Problema(text, format);
            BarcodeFormat f;
            if (wrong == null && !Enum.TryParse(format, out f)) wrong = Textos.T("Não conheço este formato.", "I do not know this format.");
            if (wrong != null) throw new Aviso(wrong, wrong);
            f = (BarcodeFormat)Enum.Parse(typeof(BarcodeFormat), format);
            Dictionary<EncodeHintType, object> hints = new Dictionary<EncodeHintType, object> { { EncodeHintType.MARGIN, 0 } };
            if (!Barras(format) && text.Any(c => c > 126)) hints[EncodeHintType.CHARACTER_SET] = "UTF-8";
            BitMatrix m;
            try { m = new MultiFormatWriter().encode(text, f, 1, 1, hints); }
            catch (Exception) { throw new Aviso("Não consigo fazer este código. Confirma o número e o formato.", "I cannot make this code. Check the number and the format."); }
            int x0 = m.Width, y0 = m.Height, x1 = -1, y1 = -1;
            for (int y = 0; y < m.Height; y++) for (int x = 0; x < m.Width; x++) if (m[x, y]) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (x1 < 0) throw new Aviso("Não consigo fazer este código.", "I cannot make this code.");
            bool[,] dots = new bool[y1 - y0 + 1, x1 - x0 + 1];
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) dots[y - y0, x - x0] = m[x, y];
            return dots;
        }

        /// <summary>The dots at so many points each, with white around: grey, one byte per point.</summary>
        public static byte[] Pontos(bool[,] dots, int each, int tall, int margin, out int width, out int height)
        {
            int rows = dots.GetLength(0), cols = dots.GetLength(1);
            width = (cols + 2 * margin) * each; height = rows * tall + 2 * margin * each;
            byte[] p = new byte[width * height];
            for (int i = 0; i < p.Length; i++) p[i] = 255;
            for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) if (dots[r, c])
                for (int y = 0; y < tall; y++) { int at = (margin * each + r * tall + y) * width + (margin + c) * each; for (int x = 0; x < each; x++) p[at + x] = 0; }
            return p;
        }

        /// <summary>Reads a picture given as its light, one byte per point. Null when there is no code in it.</summary>
        public static Lido Ler(byte[] light, int stride, int width, int height, bool harder)
        {
            Dictionary<DecodeHintType, object> hints = new Dictionary<DecodeHintType, object>
            {
                { DecodeHintType.ASSUME_GS1, true }, { DecodeHintType.RETURN_CODABAR_START_END, true },
                { DecodeHintType.POSSIBLE_FORMATS, Formatos.Select(f => (BarcodeFormat)Enum.Parse(typeof(BarcodeFormat), f.Key)).ToList() },
            };
            if (harder) hints[DecodeHintType.TRY_HARDER] = true;
            try
            {
                Result r = new MultiFormatReader().decode(new BinaryBitmap(new HybridBinarizer(new PlanarYUVLuminanceSource(light, stride, height, 0, 0, width, height, false))), hints);
                return r == null || string.IsNullOrEmpty(r.Text) ? null : new Lido { Texto = r.BarcodeFormat == BarcodeFormat.CODE_128 && r.Text.StartsWith("]C1") ? Fnc1 + r.Text.Substring(3).Replace('\u001D', Fnc1) : r.Text, Formato = r.BarcodeFormat.ToString() };
            }
            catch (Exception) { return null; }   // a picture that is not a code can upset the reader
        }

        /// <summary>These carry a check of their own; the others count only when the same comes twice.</summary>
        public static bool Seguro(string format) { return !Barras(format) || format == "EAN_13" || format == "EAN_8" || format == "UPC_A" || format == "CODE_128" || format == "CODE_93"; }

        // ---- cards from Catima ----

        /// <summary>The cards in Catima's list. Columns are found by name: what this app does not use is left behind.</summary>
        public static List<Cartao> Catima(string csv, out int left)
        {
            List<List<string>> rows = Linhas(csv);
            int head = rows.FindIndex(r => r.Contains("store") && r.Contains("cardid"));
            if (head < 0) throw new Aviso("Não encontrei cartões do Catima neste ficheiro.", "I found no Catima cards in this file.");
            List<string> names = rows[head];
            List<Cartao> all = new List<Cartao>(); left = 0;
            foreach (List<string> r in rows.Skip(head + 1).TakeWhile(r => r.Count == names.Count))
            {
                Func<string, string> get = k => { int i = names.IndexOf(k); return i < 0 ? string.Empty : r[i].Trim(); };
                string number = get("cardid"), code = get("barcodeid"), format = get("barcodetype");
                Cartao c = new Cartao { Nome = Conta.Corta(Conta.Limpa(get("store")), 100), Codigo = code.Length > 0 ? code : number, Formato = format, Nota = Conta.Corta(get("note"), 1000) };
                if (c.Codigo != number) c.Numero = number;
                int color; if (int.TryParse(get("headercolor"), out color)) c.Cor = (uint)color | 0xFF000000;
                if (c.Nome.Length == 0 || c.Codigo.Length == 0) { left++; continue; }
                if (format.Length > 0 && (Chama(format).Length == 0 || Problema(c.Codigo, format) != null)) { c.Formato = string.Empty; left++; }   // the number is still worth having
                all.Add(c);
            }
            return all;
        }

        /// <summary>Rows of a CSV, with quotes, doubled quotes and line breaks inside them.</summary>
        public static List<List<string>> Linhas(string s)
        {
            List<List<string>> rows = new List<List<string>>(); List<string> row = new List<string>(); StringBuilder b = new StringBuilder(); bool quoted = false;
            s = (s ?? string.Empty).TrimStart('\uFEFF').Replace("\r\n", "\n") + "\n";
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (quoted) { if (c != '"') b.Append(c); else if (i + 1 < s.Length && s[i + 1] == '"') { b.Append('"'); i++; } else quoted = false; }
                else if (c == '"') quoted = true;
                else if (c == ',') { row.Add(b.ToString()); b.Clear(); }
                else if (c == '\n') { row.Add(b.ToString()); b.Clear(); rows.Add(row); row = new List<string>(); }
                else b.Append(c);
            }
            return rows;
        }
    }

    public enum Tipo { Texto, Ligacao, Conta, Wifi, Contacto, Artigo }

    /// <summary>What a code said, and what kind of thing it is. Nothing is opened by itself.</summary>
    public sealed class Lido
    {
        public string Texto, Formato;

        public Tipo Tipo
        {
            get
            {
                string s = Texto.Trim();
                if (Trazer.Serve(s)) return Codigos.Tipo.Conta;
                if (Endereco() != null) return Codigos.Tipo.Ligacao;
                if (s.StartsWith("WIFI:", StringComparison.OrdinalIgnoreCase)) return Codigos.Tipo.Wifi;
                if (s.StartsWith("BEGIN:VCARD", StringComparison.OrdinalIgnoreCase)) return Codigos.Tipo.Contacto;
                return Formato == "EAN_13" || Formato == "EAN_8" || Formato == "UPC_A" || Formato == "UPC_E" ? Codigos.Tipo.Artigo : Codigos.Tipo.Texto;
            }
        }

        /// <summary>The web address, only when the whole text is one.</summary>
        public Uri Endereco()
        {
            Uri u; string s = Texto.Trim();
            if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = "http://" + s;
            return s.IndexOfAny(new[] { ' ', '\n', '\r', '\t' }) < 0 && Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host.Length > 0 ? u : null;
        }

        /// <summary>The network's name, its password and whether it has one: "\;" is a ";" in the text.</summary>
        public Dictionary<string, string> Rede()
        {
            Dictionary<string, string> f = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            StringBuilder b = new StringBuilder(); string key = null; string s = Texto.Trim().Substring(5) + ";";
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length) b.Append(s[++i]);
                else if (s[i] == ':' && key == null) { key = b.ToString(); b.Clear(); }
                else if (s[i] == ';') { if (key != null) f[key] = b.ToString(); key = null; b.Clear(); }
                else b.Append(s[i]);
            }
            return f;
        }
    }
}

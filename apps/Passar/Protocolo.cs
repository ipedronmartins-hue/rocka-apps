using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Cryptography;

namespace Passar
{
    /// <summary>Another device on the same network, as it tells of itself (LocalSend protocol 2).</summary>
    public sealed class Aparelho
    {
        public string Nome { get; set; }
        public string Modelo { get; set; }
        public string Tipo { get; set; }
        /// <summary>Over HTTPS the SHA-256 of its certificate, checked at every connection; over HTTP only a name for not seeing itself.</summary>
        public string Impressao { get; set; }
        public string Endereco { get; set; }
        public int Porta { get; set; }
        public bool Cifra { get; set; }

        public string Base { get { return (Cifra ? "https://" : "http://") + Endereco + ":" + Porta + Json.Raiz; } }
        public string Letra { get { return Tipo == "mobile" ? "\uE8EA" : Tipo == "web" ? "\uE774" : "\uE977"; } }
        public string Nota { get { return (string.IsNullOrEmpty(Modelo) ? string.Empty : Modelo + " · ") + Endereco; } }

        /// <summary>From what it says and the address it said it from. Null when it makes no sense.</summary>
        public static Aparelho Ler(JsonObject o, string ip)
        {
            string name = Json.Texto(o, "alias", 60), tipo = Json.Texto(o, "deviceType", 20);
            if (name.Length == 0) return null;
            double port = Json.Numero(o, "port", Json.PortaNormal);
            return new Aparelho
            {
                Nome = name, Modelo = Json.Texto(o, "deviceModel", 60), Tipo = tipo, Impressao = Json.Texto(o, "fingerprint", 128), Endereco = ip,
                Porta = port >= 1 && port <= 65535 ? (int)port : 0, Cifra = Json.Texto(o, "protocol", 10) == "https"
            };
        }
    }

    /// <summary>This phone, as the others see it.</summary>
    public sealed class Eu
    {
        public string Nome, Modelo, Tipo = "mobile", Impressao;
        public int Porta = Json.PortaNormal;

        public JsonObject Info(bool? announce = null, bool download = false)
        {
            JsonObject o = new JsonObject();
            o["alias"] = JsonValue.CreateStringValue(Nome); o["version"] = JsonValue.CreateStringValue("2.0");
            o["deviceModel"] = JsonValue.CreateStringValue(Modelo ?? string.Empty); o["deviceType"] = JsonValue.CreateStringValue(Tipo);
            o["fingerprint"] = JsonValue.CreateStringValue(Impressao); o["port"] = JsonValue.CreateNumberValue(Porta);
            o["protocol"] = JsonValue.CreateStringValue("http"); o["download"] = JsonValue.CreateBooleanValue(download);
            if (announce.HasValue) { o["announce"] = JsonValue.CreateBooleanValue(announce.Value); o["announcement"] = JsonValue.CreateBooleanValue(announce.Value); }
            return o;
        }
    }

    /// <summary>One file offered by the other side, or by this one.</summary>
    public sealed class Item
    {
        public string Id, Nome, Tipo, Soma;
        public long Tamanho;

        public JsonObject Dizer()
        {
            JsonObject o = new JsonObject();
            o["id"] = JsonValue.CreateStringValue(Id); o["fileName"] = JsonValue.CreateStringValue(Nome); o["size"] = JsonValue.CreateNumberValue(Tamanho);
            o["fileType"] = JsonValue.CreateStringValue(string.IsNullOrEmpty(Tipo) ? "application/octet-stream" : Tipo);
            return o;
        }

        /// <summary>The files of a request. Null when one of them makes no sense: nothing of it is taken.</summary>
        public static List<Item> Ler(JsonObject files)
        {
            if (files == null || files.Count == 0 || files.Count > 2000) return null;
            List<Item> all = new List<Item>();
            foreach (KeyValuePair<string, IJsonValue> f in files)
            {
                if (f.Value.ValueType != JsonValueType.Object) return null;
                JsonObject o = f.Value.GetObject();
                double size = Json.Numero(o, "size", -1);
                if (!(size >= 0 && size <= 1e15)) return null;
                all.Add(new Item { Id = f.Key, Nome = Nomes.Limpar(Json.Texto(o, "fileName", 1000)), Tamanho = (long)size, Tipo = Json.Texto(o, "fileType", 100), Soma = Json.Texto(o, "sha256", 64).ToLowerInvariant() });
            }
            return all.OrderBy(i => i.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();   // JsonObject does not keep the order they came in
        }
    }

    public static class Json
    {
        public const int PortaNormal = 53317;
        public const string Raiz = "/api/localsend/v2/";

        // whatever came, never an exception: these words come from anybody on the network
        public static string Texto(JsonObject o, string key, int most)
        {
            IJsonValue v;
            if (o == null || !o.TryGetValue(key, out v) || v.ValueType != JsonValueType.String) return string.Empty;
            StringBuilder b = new StringBuilder();
            foreach (char c in v.GetString()) { if (b.Length >= most) break; if (!char.IsControl(c) && !Nomes.Vira(c)) b.Append(c); }
            return b.ToString().Trim();
        }
        public static double Numero(JsonObject o, string key, double other) { IJsonValue v; return o != null && o.TryGetValue(key, out v) && v.ValueType == JsonValueType.Number ? v.GetNumber() : other; }
        public static bool Sim(JsonObject o, string key) { IJsonValue v; return o != null && o.TryGetValue(key, out v) && v.ValueType == JsonValueType.Boolean && v.GetBoolean(); }
        public static JsonObject Objeto(JsonObject o, string key) { IJsonValue v; return o != null && o.TryGetValue(key, out v) && v.ValueType == JsonValueType.Object ? v.GetObject() : null; }
        public static JsonObject Ler(string text) { JsonObject o; return JsonObject.TryParse(text ?? string.Empty, out o) ? o : null; }

        /// <summary>A name nobody can guess, for a session or a file.</summary>
        public static string Novo(int bytes = 16) { return CryptographicBuffer.EncodeToHexString(CryptographicBuffer.GenerateRandom((uint)bytes)); }
        /// <summary>A code of six figures.</summary>
        public static string Codigo() { return (CryptographicBuffer.GenerateRandomNumber() % 1000000).ToString("000000"); }

        public static string Quanto(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1048576.0).ToString("0.0") + " MB";
            return (bytes / 1073741824.0).ToString("0.00") + " GB";
        }
    }

    public static class Nomes
    {
        private static readonly HashSet<string> Seus = new HashSet<string>(new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }, StringComparer.OrdinalIgnoreCase);

        /// <summary>The marks that turn the direction of the text: with one, "exe.jpg" can be read where "gpj.exe" is written.</summary>
        public static bool Vira(char c) { return c == '\u200E' || c == '\u200F' || (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069'); }

        /// <summary>A name that can only be a file in the folder it is written to: no folders, no marks, nothing Windows keeps for itself.</summary>
        public static string Limpar(string name)
        {
            name = name ?? string.Empty;
            int cut = name.LastIndexOfAny(new[] { '/', '\\' });
            if (cut >= 0) name = name.Substring(cut + 1);
            StringBuilder b = new StringBuilder();
            foreach (char c in name) if (!char.IsControl(c) && !Vira(c)) b.Append("<>:\"|?*".IndexOf(c) >= 0 ? '_' : c);
            name = b.ToString().Trim().TrimEnd('.', ' ');
            if (name.Length == 0) return "ficheiro";
            int dot = name.LastIndexOf('.');
            string ext = dot > 0 && name.Length - dot <= 16 ? name.Substring(dot) : string.Empty, stem = name.Substring(0, name.Length - ext.Length);
            if (stem.Length > 100) { stem = stem.Substring(0, char.IsHighSurrogate(stem[99]) ? 99 : 100).TrimEnd('.', ' '); }
            if (Seus.Contains(stem.Split('.')[0].Trim())) stem = "_" + stem;
            return stem + ext;
        }
    }

    /// <summary>What was asked over HTTP: the first line and the headers, and then the body, by its length or in chunks.</summary>
    public sealed class Pergunta
    {
        public string Metodo, Caminho;
        public Dictionary<string, string> Campos = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, string> Cabecas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The length said, or -1 when it comes in chunks.</summary>
        public long Tamanho;

        private readonly Stream _s;
        private readonly byte[] _b = new byte[16384];
        private int _at, _end;
        private long _left;
        private bool _over, _first = true;

        private Pergunta(Stream s) { _s = s; }

        public string Cabeca(string name) { string v; return Cabecas.TryGetValue(name, out v) ? v : string.Empty; }
        public string Campo(string name) { string v; return Campos.TryGetValue(name, out v) ? v : string.Empty; }

        /// <summary>Null when it is not HTTP, or more than sixteen thousand letters of it.</summary>
        public static async Task<Pergunta> LerAsync(Stream s)
        {
            Pergunta q = new Pergunta(s);
            int total = 0;
            string first = await q.LineAsync();
            string[] p = first == null ? new string[0] : first.Split(' ');
            if (p.Length != 3 || !p[2].StartsWith("HTTP/1.", StringComparison.Ordinal) || !p[1].StartsWith("/", StringComparison.Ordinal)) return null;
            q.Metodo = p[0];
            int ask = p[1].IndexOf('?');
            q.Caminho = ask < 0 ? p[1] : p[1].Substring(0, ask);
            if (ask >= 0)
                foreach (string f in p[1].Substring(ask + 1).Split('&'))
                {
                    int eq = f.IndexOf('=');
                    if (eq <= 0) continue;
                    try { q.Campos[Uri.UnescapeDataString(f.Substring(0, eq))] = Uri.UnescapeDataString(f.Substring(eq + 1).Replace('+', ' ')); } catch (FormatException) { }
                }
            for (; ; )
            {
                string line = await q.LineAsync();
                if (line == null) return null;
                if (line.Length == 0) break;
                if ((total += line.Length) > 16384) return null;
                int colon = line.IndexOf(':');
                if (colon <= 0) return null;
                q.Cabecas[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
            }
            if (q.Cabeca("Transfer-Encoding").IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0) q.Tamanho = -1;
            else if (q.Cabeca("Content-Length").Length > 0) { long n; if (!long.TryParse(q.Cabeca("Content-Length"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n)) return null; q.Tamanho = q._left = n; }
            return q;
        }

        private async Task<bool> MoreAsync() { _at = 0; _end = await _s.ReadAsync(_b, 0, _b.Length); return _end > 0; }

        private async Task<string> LineAsync()
        {
            StringBuilder b = new StringBuilder();
            for (; ; )
            {
                if (_at >= _end && !await MoreAsync()) return null;
                char c = (char)_b[_at++];
                if (c == '\n') return b.ToString().TrimEnd('\r');
                if (b.Length >= 8192) return null;
                b.Append(c);
            }
        }

        /// <summary>The next piece of the body; zero at its end. A body that stops halfway is an error.</summary>
        public async Task<int> CorpoAsync(byte[] into)
        {
            if (Tamanho < 0 && _left == 0 && !_over)
            {
                if (!_first && await LineAsync() != string.Empty) throw new IOException("chunk");
                _first = false;
                string line = await LineAsync(); long n;
                if (line == null || !long.TryParse(line.Split(';')[0].Trim(), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out n) || n < 0) throw new IOException("chunk");
                _left = n;
                if (n == 0) { _over = true; while (!string.IsNullOrEmpty(await LineAsync())) { } }
            }
            if (_left == 0) return 0;
            int want = (int)Math.Min(into.Length, _left), got;
            if (_at < _end) { got = Math.Min(want, _end - _at); Buffer.BlockCopy(_b, _at, into, 0, got); _at += got; }
            else { got = await _s.ReadAsync(into, 0, want); if (got <= 0) throw new EndOfStreamException(); }
            _left -= got;
            return got;
        }

        /// <summary>The whole body as text. Null when it is larger than allowed.</summary>
        public async Task<string> TextoAsync(int most)
        {
            if (Tamanho > most) return null;
            MemoryStream all = new MemoryStream(); byte[] b = new byte[8192]; int n;
            while ((n = await CorpoAsync(b)) > 0) { if (all.Length + n > most) return null; all.Write(b, 0, n); }
            return Encoding.UTF8.GetString(all.ToArray(), 0, (int)all.Length);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Networking.Sockets;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage;

namespace Passar
{
    public enum Estado { Espera, Corre, Feito, Falhou }

    /// <summary>One file on its way, in or out.</summary>
    public sealed class Passagem
    {
        public Item Item;
        public string Token;
        public long Feito;
        public Estado Estado;
        public StorageFile Ficheiro;
        public string Porque;
    }

    /// <summary>Files on their way together, from one device or to one.</summary>
    public sealed class Sessao
    {
        public string Id;
        public Aparelho Com;
        public List<Passagem> Todas = new List<Passagem>();
        public readonly CancellationTokenSource Parar = new CancellationTokenSource();
        public volatile bool Fim;
        internal long Ultima = Environment.TickCount;
        public long Total { get { return Todas.Sum(p => p.Item.Tamanho); } }
        public long Feito { get { return Todas.Sum(p => p.Estado == Estado.Falhou ? 0 : Interlocked.Read(ref p.Feito)); } }
    }

    /// <summary>
    /// The door of this phone while the app is open: answers who looks for it, takes the files the person accepted, and shows a small page
    /// to a browser. Plain HTTP: Windows Mobile gives an app no way to serve HTTPS. Nothing is written before the person says yes, and the
    /// files only go where Criar puts them.
    /// </summary>
    public sealed class Servidor : IDisposable
    {
        public Eu Eu;
        /// <summary>Asks the person. Gives back the ids of the files wanted, or null for no. The token says that the other side gave up.</summary>
        public Func<Aparelho, List<Item>, CancellationToken, Task<ICollection<string>>> Perguntar;
        /// <summary>A new file with this name, or one like it when the name is taken.</summary>
        public Func<string, Task<StorageFile>> Criar;
        /// <summary>The free bytes where the files go.</summary>
        public Func<Task<ulong>> Livre;
        /// <summary>The code asked before the question, or empty for none.</summary>
        public string Pin = string.Empty;
        public event Action<Aparelho> Visto;
        /// <summary>Something moved: at most ten times a second, and always at the end.</summary>
        public event Action<Sessao> Mudou;
        /// <summary>The person said yes, and yet nothing will come: the code that was answered.</summary>
        public event Action<int> Caiu;
        /// <summary>Only at this address (the tests); null is every one.</summary>
        public string Onde;
        public int EsperaMs = 45000, PerguntaMs = 120000;

        private StreamSocketListener _door;
        private volatile bool _closed;
        private int _open;
        private readonly object _lock = new object();
        private Sessao _now;
        private CancellationTokenSource _asking;
        private string _askingIp;
        private readonly Dictionary<string, int> _wrong = new Dictionary<string, int>();

        public async Task AbrirAsync()
        {
            _door = new StreamSocketListener();
            _door.Control.NoDelay = true;
            _door.ConnectionReceived += (s, e) => { var go = OneAsync(e.Socket); };
            if (Onde == null) await _door.BindServiceNameAsync(Eu.Porta.ToString()); else await _door.BindEndpointAsync(new Windows.Networking.HostName(Onde), Eu.Porta.ToString());
        }

        public void Dispose()
        {
            _closed = true;
            StreamSocketListener d = _door; _door = null;
            if (d != null) d.Dispose();
            Cancelar();
            lock (_lock) if (_asking != null) try { _asking.Cancel(); } catch (ObjectDisposedException) { }
            Nada();
        }

        /// <summary>The person stops what is coming in.</summary>
        public void Cancelar() { Sessao s; lock (_lock) s = _now; if (s != null) End(s); }

        private void End(Sessao s)
        {
            lock (_lock) { if (s.Fim) return; s.Fim = true; if (_now == s) _now = null; }
            foreach (Passagem p in s.Todas) if (p.Estado == Estado.Espera) p.Estado = Estado.Falhou;
            s.Parar.Cancel();
            Mudou?.Invoke(s);
        }

        // ---- what this phone offers to a browser ----

        private List<Passagem> _shared;
        private string _code = string.Empty;
        private readonly Dictionary<string, string> _readers = new Dictionary<string, string>();   // session -> address

        /// <summary>Lets a browser that knows the code fetch these. Gives back the code.</summary>
        public string Oferecer(List<Passagem> files) { lock (_lock) { _shared = files; _code = Json.Codigo(); _readers.Clear(); foreach (string k in _wrong.Keys.Where(k => k[0] == 'd').ToList()) _wrong.Remove(k); return _code; } }
        public void Nada() { lock (_lock) { _shared = null; _code = string.Empty; _readers.Clear(); } }

        // ---- one connection, one question ----

        private async Task OneAsync(StreamSocket socket)
        {
            if (_closed || Interlocked.Increment(ref _open) > 24) { if (!_closed) Interlocked.Decrement(ref _open); socket.Dispose(); return; }
            try
            {
                using (socket)
                using (Stream input = socket.InputStream.AsStreamForRead(0))
                using (Stream output = socket.OutputStream.AsStreamForWrite(0))
                {
                    string ip = socket.Information.RemoteAddress.CanonicalName;
                    if (ip.StartsWith("::ffff:", StringComparison.OrdinalIgnoreCase)) ip = ip.Substring(7);
                    if (ip.Contains(":")) return;   // only the home network's own addresses: with IPv6 one device has as many as it likes
                    Pergunta q = await Within(Pergunta.LerAsync(input), 15000);
                    if (q == null) { await SayAsync(output, 400, null); return; }
                    await AnswerAsync(q, ip, output);
                    await output.FlushAsync();
                }
            }
            catch (Exception) { }   // gone halfway: whoever asked knows it
            finally { Interlocked.Decrement(ref _open); }
        }

        // the socket is let go by the "using" above: that ends the read left behind
        private static async Task<T> Within<T>(Task<T> work, int ms, CancellationToken stop = default(CancellationToken))
        {
            if (work.IsCompleted) return await work;
            using (CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                Task done = await Task.WhenAny(work, Task.Delay(ms, end.Token));
                end.Cancel();
                if (done == work) return await work;
            }
            var late = work.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            stop.ThrowIfCancellationRequested();
            throw new TimeoutException();
        }

        private static readonly Dictionary<int, string> Words = new Dictionary<int, string> { { 200, "OK" }, { 204, "No Content" }, { 400, "Bad Request" }, { 401, "Unauthorized" }, { 403, "Forbidden" }, { 404, "Not Found" }, { 409, "Conflict" }, { 413, "Payload Too Large" }, { 422, "Unprocessable Entity" }, { 429, "Too Many Requests" }, { 500, "Internal Server Error" }, { 507, "Insufficient Storage" } };

        private static async Task HeadAsync(Stream o, int code, string type, long length, string more = "")
        {
            string h = "HTTP/1.1 " + code + " " + Words[code] + "\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\n" + (type == null ? string.Empty : "Content-Type: " + type + "\r\n") + more + "Content-Length: " + length + "\r\n\r\n";
            byte[] b = Encoding.UTF8.GetBytes(h);
            await o.WriteAsync(b, 0, b.Length);
        }

        private static async Task SayAsync(Stream o, int code, JsonObject what)
        {
            if (what == null && code >= 400) { what = new JsonObject(); what["message"] = JsonValue.CreateStringValue(Words[code]); }
            byte[] b = what == null ? new byte[0] : Encoding.UTF8.GetBytes(what.Stringify());
            await HeadAsync(o, code, what == null ? null : "application/json; charset=utf-8", b.Length);
            if (b.Length > 0) await o.WriteAsync(b, 0, b.Length);
            await o.FlushAsync();
        }

        // An answer sent with words of the other side still unread is lost: closing the door throws both away. So a refusal hears them first,
        // up to a point.
        private static async Task NoAsync(Pergunta q, Stream o, int code)
        {
            try { byte[] b = new byte[65536]; int n, all = 0, from = Environment.TickCount; while (all < 4 * 1024 * 1024 && unchecked(Environment.TickCount - from) < 4000 && (n = await Within(q.CorpoAsync(b), 2000)) > 0) all += n; } catch (Exception) { }
            await SayAsync(o, code, null);
        }

        private async Task AnswerAsync(Pergunta q, string ip, Stream o)
        {
            // a page of another site, open in a browser of this network, must not speak to this phone: it would come with its own name
            string host = q.Cabeca("Host"), from = q.Cabeca("Origin");
            string bare = host.StartsWith("[", StringComparison.Ordinal) ? host : host.Split(':')[0];
            if (host.Length > 0 && !bare.All(c => char.IsDigit(c) || c == '.') && !host.StartsWith("[", StringComparison.Ordinal)) { await NoAsync(q, o, 403); return; }
            if (from.Length > 0 && !string.Equals(from, "http://" + host, StringComparison.OrdinalIgnoreCase)) { await NoAsync(q, o, 403); return; }

            if (q.Metodo == "GET" && q.Caminho == "/")
            {
                byte[] page = Encoding.UTF8.GetBytes(Pagina.Html);
                await HeadAsync(o, 200, "text/html; charset=utf-8", page.Length, "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'\r\n");
                await o.WriteAsync(page, 0, page.Length);
                return;
            }
            if (!q.Caminho.StartsWith(Json.Raiz, StringComparison.Ordinal)) { await NoAsync(q, o, 404); return; }
            string what = q.Metodo + " " + q.Caminho.Substring(Json.Raiz.Length);
            if (what == "GET info") await SayAsync(o, 200, Eu.Info());
            else if (what == "POST register") await RegisterAsync(q, ip, o);
            else if (what == "POST prepare-upload") await PrepareAsync(q, ip, o);
            else if (what == "POST upload") await UploadAsync(q, ip, o);
            else if (what == "POST cancel") await CancelAsync(q, ip, o);
            else if (what == "POST prepare-download") await OfferAsync(q, ip, o);
            else if (what == "GET download") await GiveAsync(q, ip, o);
            else await NoAsync(q, o, 404);
        }

        private async Task RegisterAsync(Pergunta q, string ip, Stream o)
        {
            JsonObject b = Json.Ler(await Within(q.TextoAsync(16384), 15000));
            Aparelho a = b == null ? null : Aparelho.Ler(b, ip);
            if (a == null) { await SayAsync(o, 400, null); return; }
            if (a.Porta > 0 && a.Impressao != Eu.Impressao) Visto?.Invoke(a);
            await SayAsync(o, 200, Eu.Info());
        }

        // five wrong ones and that address has to wait for the app to be opened again; twenty, and everybody does.
        // "kind": the code to send here (r) and the one to fetch (d) are counted apart, or knowing one would help to guess the other
        private int Wrong(string kind, string ip, string said, string code)
        {
            if (string.IsNullOrEmpty(code)) return 0;
            lock (_lock)
            {
                int n, all; string mine = kind + ip, any = kind + "*"; _wrong.TryGetValue(mine, out n); _wrong.TryGetValue(any, out all);
                if (n >= 5 || all >= 20) return 429;
                if (said == code) { _wrong.Remove(mine); return 0; }
                if (said.Length > 0) { _wrong[mine] = n + 1; _wrong[any] = all + 1; }
                return 401;
            }
        }

        private async Task PrepareAsync(Pergunta q, string ip, Stream o)
        {
            int no = Wrong("r", ip, q.Campo("pin"), Pin);
            if (no == 0) lock (_lock) if (_closed || _now != null || _asking != null) no = 409;   // before reading a long list for nothing
            if (no != 0) { await NoAsync(q, o, no); return; }
            JsonObject b = Json.Ler(await Within(q.TextoAsync(2 * 1024 * 1024), 30000));
            Aparelho who = b == null ? null : Aparelho.Ler(Json.Objeto(b, "info"), ip);
            List<Item> files = b == null ? null : Item.Ler(Json.Objeto(b, "files"));
            if (who == null || files == null) { await SayAsync(o, 400, null); return; }
            using (CancellationTokenSource ask = new CancellationTokenSource(PerguntaMs))
            {
                lock (_lock) { no = _closed || _now != null || _asking != null ? 409 : 0; if (no == 0) { _asking = ask; _askingIp = ip; } }
                if (no != 0) { await SayAsync(o, no, null); return; }
                Sessao s = null;
                try
                {
                    ICollection<string> yes = null;
                    try { yes = await Perguntar(who, files, ask.Token); } catch (OperationCanceledException) { }
                    if (yes == null || yes.Count == 0 || ask.IsCancellationRequested) no = 403;
                    else s = new Sessao { Id = Json.Novo(), Com = who, Todas = files.Where(f => yes.Contains(f.Id)).Select(f => new Passagem { Item = f, Token = Json.Novo() }).ToList() };
                    if (s != null && (ulong)s.Total + 20 * 1024 * 1024 > await Livre()) no = 507;
                    lock (_lock) { if (_closed) return; if (no == 0) _now = s; }
                }
                finally { lock (_lock) { _asking = null; _askingIp = null; } }
                if (no == 507) Caiu?.Invoke(no);
                if (no != 0) { await SayAsync(o, no, null); return; }   // free again before it is said
                JsonObject tokens = new JsonObject(), said = new JsonObject();
                foreach (Passagem p in s.Todas) tokens[p.Item.Id] = JsonValue.CreateStringValue(p.Token);
                said["sessionId"] = JsonValue.CreateStringValue(s.Id); said["files"] = tokens;
                s.Ultima = Environment.TickCount;
                var watch = WatchAsync(s);
                Mudou?.Invoke(s);
                try { await SayAsync(o, 200, said); } catch (Exception) { End(s); throw; }
            }
        }

        // whoever was sending and went away does not hold the door for ever
        private async Task WatchAsync(Sessao s)
        {
            while (!s.Fim)
            {
                try { await Task.Delay(Math.Min(1000, EsperaMs), s.Parar.Token); } catch (OperationCanceledException) { return; }
                if (!s.Todas.Any(p => p.Estado == Estado.Corre) && unchecked(Environment.TickCount - (int)s.Ultima) > EsperaMs) End(s);
            }
        }

        private async Task CancelAsync(Pergunta q, string ip, Stream o)
        {
            Sessao s = null; string id = q.Campo("sessionId");
            lock (_lock)
            {
                if (_now != null && _now.Id == id && _now.Com.Endereco == ip) s = _now;
                if (_asking != null && _askingIp == ip) try { _asking.Cancel(); } catch (ObjectDisposedException) { }
            }
            if (s != null) End(s);
            await SayAsync(o, 200, null);
        }

        private async Task UploadAsync(Pergunta q, string ip, Stream o)
        {
            string id = q.Campo("fileId"), token = q.Campo("token"), session = q.Campo("sessionId");
            if (id.Length == 0 || token.Length == 0 || session.Length == 0) { await NoAsync(q, o, 400); return; }
            Sessao s; Passagem p = null;
            lock (_lock)
            {
                s = _now;
                if (s != null && s.Id == session && s.Com.Endereco == ip) p = s.Todas.FirstOrDefault(x => x.Item.Id == id && x.Token == token);
                if (p != null && (p.Estado == Estado.Corre || p.Estado == Estado.Feito)) p = null;   // each token opens once
                if (p != null) { p.Estado = Estado.Corre; Interlocked.Exchange(ref p.Feito, 0); p.Porque = null; }
            }
            if (p == null) { await NoAsync(q, o, 403); return; }
            int code = 500; StorageFile file = null;
            try
            {
                if (q.Tamanho >= 0 && q.Tamanho != p.Item.Tamanho) { code = 400; throw new IOException("size"); }
                if (q.Cabeca("Expect").Equals("100-continue", StringComparison.OrdinalIgnoreCase)) { byte[] go = Encoding.UTF8.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); await o.WriteAsync(go, 0, go.Length); await o.FlushAsync(); }
                file = await Criar(p.Item.Nome);
                CryptographicHash sum = p.Item.Soma.Length == 64 ? HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha256).CreateHash() : null;
                using (Stream to = await file.OpenStreamForWriteAsync())
                {
                    byte[] b = new byte[65536]; int n, told = Environment.TickCount;
                    while ((n = await Within(q.CorpoAsync(b), EsperaMs, s.Parar.Token)) > 0)
                    {
                        if (Interlocked.Add(ref p.Feito, n) > p.Item.Tamanho) { code = 400; throw new IOException("size"); }
                        if (sum != null) sum.Append(CryptographicBuffer.CreateFromByteArray(n == b.Length ? b : b.Take(n).ToArray()));
                        await to.WriteAsync(b, 0, n);
                        s.Parar.Token.ThrowIfCancellationRequested();
                        s.Ultima = Environment.TickCount;
                        if (unchecked(Environment.TickCount - told) > 100) { told = Environment.TickCount; Mudou?.Invoke(s); }
                    }
                    if (Interlocked.Read(ref p.Feito) != p.Item.Tamanho) { code = 400; throw new IOException("size"); }
                    await to.FlushAsync();
                }
                if (sum != null && CryptographicBuffer.EncodeToHexString(sum.GetValueAndReset()) != p.Item.Soma) { code = 422; throw new IOException("sha256"); }
                p.Ficheiro = file;
                bool kept;
                lock (_lock) { kept = !s.Fim; p.Estado = kept ? Estado.Feito : Estado.Falhou; }
                if (!kept) throw new OperationCanceledException();
                code = 200;
            }
            catch (Exception ex)
            {
                p.Ficheiro = null;
                p.Porque = code == 422 ? "sha256" : (ex.HResult & 0xFFFF) == 0x70 ? "cheio" : ex.Message;
                p.Estado = Estado.Falhou;
                if (file != null) try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
            }
            s.Ultima = Environment.TickCount;
            bool all;
            lock (_lock) all = s.Todas.All(x => x.Estado == Estado.Feito);
            if (all) End(s); else Mudou?.Invoke(s);
            if (code == 200) await SayAsync(o, 200, null); else await NoAsync(q, o, code);
        }

        // ---- files that a browser comes to fetch ----

        private async Task OfferAsync(Pergunta q, string ip, Stream o)
        {
            List<Passagem> files; string code;
            lock (_lock) { files = _shared; code = _code; }
            if (files == null) { await SayAsync(o, 403, null); return; }
            int no = Wrong("d", ip, q.Campo("pin"), code);
            if (no != 0) { await SayAsync(o, no, null); return; }
            string id = Json.Novo();
            lock (_lock) { if (_shared != files) no = 403; else { if (_readers.Count > 50) _readers.Clear(); _readers[id] = ip; } }
            if (no != 0) { await SayAsync(o, no, null); return; }
            JsonObject all = new JsonObject(), said = new JsonObject();
            foreach (Passagem p in files) all[p.Item.Id] = p.Item.Dizer();
            said["info"] = Eu.Info(null, true); said["sessionId"] = JsonValue.CreateStringValue(id); said["files"] = all;
            await SayAsync(o, 200, said);
        }

        private async Task GiveAsync(Pergunta q, string ip, Stream o)
        {
            Passagem p = null; string who;
            lock (_lock) if (_shared != null && _readers.TryGetValue(q.Campo("sessionId"), out who) && who == ip) p = _shared.FirstOrDefault(x => x.Item.Id == q.Campo("fileId"));
            if (p == null) { await SayAsync(o, 403, null); return; }
            using (Stream from = await p.Ficheiro.OpenStreamForReadAsync())
            {
                await HeadAsync(o, 200, "application/octet-stream", from.Length, "Content-Disposition: attachment; filename*=UTF-8''" + Uri.EscapeDataString(p.Item.Nome) + "\r\n");
                byte[] b = new byte[65536]; int n;
                while ((n = await from.ReadAsync(b, 0, b.Length)) > 0) { if (_closed) return; await Within(Write(o, b, n), EsperaMs); }
            }
        }
        private static async Task<bool> Write(Stream o, byte[] b, int n) { await o.WriteAsync(b, 0, n); return true; }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Certificates;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Web.Http;
using Windows.Web.Http.Filters;
using Windows.Web.Http.Headers;

namespace Passar
{
    /// <summary>The other side said no, and how (the number of the protocol).</summary>
    public sealed class RecusaException : Exception { public readonly int Codigo; public RecusaException(int code) : base(code.ToString()) { Codigo = code; } }

    /// <summary>
    /// Speaks to another device. Its certificate is made by itself, so it is not the usual chain that is checked but its fingerprint: the one
    /// the device announced. Another one in its place is refused before anything is sent.
    /// </summary>
    public sealed class Fala : IDisposable
    {
        private readonly HttpBaseProtocolFilter _filter = new HttpBaseProtocolFilter();
        private readonly HttpClient _http;
        private readonly string _wanted;
        /// <summary>The fingerprint of the certificate that answered.</summary>
        public string Impressao { get; private set; }

        public Fala(string fingerprint)
        {
            _wanted = fingerprint;
            _filter.AllowUI = false; _filter.AllowAutoRedirect = false; _filter.UseProxy = false;
            _filter.CacheControl.ReadBehavior = HttpCacheReadBehavior.MostRecent; _filter.CacheControl.WriteBehavior = HttpCacheWriteBehavior.NoCache;
            _filter.CookieUsageBehavior = HttpCookieUsageBehavior.NoCookies;
            foreach (ChainValidationResult r in new[] { ChainValidationResult.Untrusted, ChainValidationResult.InvalidName, ChainValidationResult.Expired, ChainValidationResult.IncompleteChain, ChainValidationResult.WrongUsage, ChainValidationResult.RevocationInformationMissing, ChainValidationResult.RevocationFailure }) try { _filter.IgnorableServerCertificateErrors.Add(r); } catch (Exception) { }
            _filter.ServerCustomValidationRequested += (s, e) =>
            {
                try
                {
                    string is_ = CryptographicBuffer.EncodeToHexString(CryptographicBuffer.CreateFromByteArray(e.ServerCertificate.GetHashValue("SHA256")));
                    Impressao = is_;
                    if (_wanted != null && !string.Equals(is_, _wanted, StringComparison.OrdinalIgnoreCase)) e.Reject();
                }
                catch (Exception) { e.Reject(); }
            };
            _http = new HttpClient(_filter);
        }

        public void Dispose() { _http.Dispose(); _filter.Dispose(); }

        private static HttpStringContent Body(JsonObject o) { return new HttpStringContent(o.Stringify(), UnicodeEncoding.Utf8, "application/json"); }

        /// <summary>Tells it that this phone is here. Gives back what it says of itself.</summary>
        public async Task<Aparelho> ApresentarAsync(string address, int port, bool cipher, Eu me, CancellationToken stop)
        {
            Aparelho a = new Aparelho { Endereco = address, Porta = port, Cifra = cipher };
            using (HttpResponseMessage r = await _http.PostAsync(new Uri(a.Base + "register"), Body(me.Info())).AsTask(stop))
            {
                if (!r.IsSuccessStatusCode) return null;
                Aparelho b = Aparelho.Ler(Json.Ler(await r.Content.ReadAsStringAsync()), address);
                if (b == null) return null;
                b.Porta = port; b.Cifra = cipher;
                if (cipher) { if (string.IsNullOrEmpty(Impressao)) return null; b.Impressao = Impressao; }
                return b;
            }
        }

        /// <summary>Offers the files and sends those it wants, one after the other. "moved" is told at most ten times a second and at the end.</summary>
        public async Task EnviarAsync(Sessao s, Eu me, string pin, Action moved)
        {
            JsonObject ask = new JsonObject(), files = new JsonObject();
            foreach (Passagem p in s.Todas) files[p.Item.Id] = p.Item.Dizer();
            ask["info"] = me.Info(); ask["files"] = files;
            JsonObject tokens;
            CancellationToken stop = s.Parar.Token;
            try
            {
                using (HttpResponseMessage r = await _http.PostAsync(new Uri(s.Com.Base + "prepare-upload" + (string.IsNullOrEmpty(pin) ? string.Empty : "?pin=" + Uri.EscapeDataString(pin))), Body(ask)).AsTask(stop))
                {
                    if (s.Com.Cifra && string.IsNullOrEmpty(Impressao)) throw new System.IO.IOException("certificate");   // nobody checked it: no file goes
                    int code = (int)r.StatusCode;
                    if (code == 204) { foreach (Passagem p in s.Todas) p.Estado = Estado.Feito; s.Fim = true; moved(); return; }
                    if (code != 200) throw new RecusaException(code);
                    JsonObject said = Json.Ler(await r.Content.ReadAsStringAsync());
                    s.Id = Json.Texto(said, "sessionId", 200); tokens = Json.Objeto(said, "files");
                    if (tokens == null || s.Id.Length == 0) throw new RecusaException(500);
                }
            }
            catch (OperationCanceledException) { await StopAsync(s); throw; }
            foreach (Passagem p in s.Todas) { p.Token = Json.Texto(tokens, p.Item.Id, 200); if (p.Token.Length == 0) { p.Estado = Estado.Falhou; p.Porque = "403"; } }
            int broken = 0;
            foreach (Passagem p in s.Todas.Where(x => x.Estado == Estado.Espera))
            {
                p.Estado = Estado.Corre; moved();
                try
                {
                    using (IRandomAccessStreamWithContentType from = await p.Ficheiro.OpenReadAsync())
                    {
                        if ((long)from.Size != p.Item.Tamanho) throw new RecusaException(400);   // changed since it was offered
                        HttpStreamContent body = new HttpStreamContent(from);
                        body.Headers.ContentType = new HttpMediaTypeHeaderValue("application/octet-stream");
                        body.Headers.ContentLength = from.Size;
                        int told = Environment.TickCount;
                        Progress<HttpProgress> going = new Progress<HttpProgress>(h =>
                        {
                            if (p.Estado != Estado.Corre) return;
                            Interlocked.Exchange(ref p.Feito, Math.Min(p.Item.Tamanho, (long)h.BytesSent));
                            if (unchecked(Environment.TickCount - told) > 100) { told = Environment.TickCount; moved(); }
                        });
                        Uri to = new Uri(s.Com.Base + "upload?sessionId=" + Uri.EscapeDataString(s.Id) + "&fileId=" + Uri.EscapeDataString(p.Item.Id) + "&token=" + Uri.EscapeDataString(p.Token));
                        using (HttpResponseMessage r = await _http.PostAsync(to, body).AsTask(stop, going)) if (!r.IsSuccessStatusCode) throw new RecusaException((int)r.StatusCode);
                    }
                    Interlocked.Exchange(ref p.Feito, p.Item.Tamanho);
                    p.Estado = Estado.Feito; broken = 0;
                }
                catch (OperationCanceledException) { p.Estado = Estado.Falhou; await StopAsync(s); throw; }
                catch (Exception ex)
                {
                    p.Estado = Estado.Falhou; p.Porque = ex.Message;
                    // the session is over there, or nobody answers: the rest would fail one by one
                    if ((ex as RecusaException)?.Codigo == 403 || (!(ex is RecusaException) && ++broken >= 2)) { foreach (Passagem x in s.Todas) if (x.Estado == Estado.Espera) { x.Estado = Estado.Falhou; x.Porque = p.Porque; } break; }
                }
                moved();
            }
            s.Fim = true; moved();
        }

        private async Task StopAsync(Sessao s)
        {
            s.Fim = true;
            try { using (CancellationTokenSource soon = new CancellationTokenSource(2000)) using (await _http.PostAsync(new Uri(s.Com.Base + "cancel?sessionId=" + Uri.EscapeDataString(s.Id ?? string.Empty)), null).AsTask(soon.Token)) { } } catch (Exception) { }
        }
    }
}

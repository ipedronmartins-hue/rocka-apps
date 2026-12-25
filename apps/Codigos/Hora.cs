using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Windows.Security.Credentials;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Codigos
{
    public static class Textos { public static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); } }

    /// <summary>The right time: the codes depend on it, and a phone's clock can be minutes away. Kept only in memory, against a clock nobody can change.</summary>
    internal static class Hora
    {
        private static Stopwatch _since;
        private static double _then;
        /// <summary>How far the phone's clock is, in seconds; null when it could not be seen.</summary>
        public static double? Desvio;

        private static double Phone { get { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0; } }
        public static double Agora { get { return _since == null ? Phone : _then + _since.Elapsed.TotalSeconds; } }
        /// <summary>It was asked, and there was no answer.</summary>
        public static bool SemResposta;
        private static int _era;
        public static void Esquecer() { _era++; _since = null; Desvio = null; SemResposta = false; }   // while the app sleeps the count may stop

        public static async Task VerAsync()
        {
            int era = _era; SemResposta = false;
            try
            {
                HttpBaseProtocolFilter f = new HttpBaseProtocolFilter { AllowUI = false };
                f.CacheControl.ReadBehavior = HttpCacheReadBehavior.NoCache; f.CacheControl.WriteBehavior = HttpCacheWriteBehavior.NoCache;
                using (HttpClient c = new HttpClient(f))
                using (HttpRequestMessage q = new HttpRequestMessage(HttpMethod.Head, new Uri("https://www.google.com/generate_204")))
                {
                    Stopwatch way = Stopwatch.StartNew();
                    using (System.Threading.CancellationTokenSource stop = new System.Threading.CancellationTokenSource(10000))
                    using (HttpResponseMessage r = await c.SendRequestAsync(q).AsTask(stop.Token))
                    {
                        if (r.Headers.Date == null || way.ElapsedMilliseconds > 5000) { if (era == _era) SemResposta = true; return; }
                        if (era != _era) return;   // the app slept meanwhile
                        double real = r.Headers.Date.Value.ToUnixTimeSeconds() + 0.5 + way.Elapsed.TotalSeconds / 2, off = Phone - real;
                        Desvio = off;
                        // the answer only says whole seconds: a phone this close is the better of the two
                        if (Math.Abs(off) < 2) { _since = null; return; }
                        _then = real; _since = Stopwatch.StartNew();
                    }
                }
            }
            catch (Exception) { if (era == _era) SemResposta = true; }   // no network, or a clock so wrong that nothing safe opens: Desvio stays unknown
        }
    }

    /// <summary>The keys in Windows' vault.</summary>
    internal static class Chaves
    {
        private const string Resource = "Rocka.Codigos";
        private const int NotFound = unchecked((int)0x80070490);

        public static byte[] Ler(string name)
        {
            try { PasswordCredential c = new PasswordVault().Retrieve(Resource, name); c.RetrievePassword(); return Convert.FromBase64String(c.Password); }
            catch (Exception ex) when (ex.HResult == NotFound) { return null; }
            catch (Exception) { throw new Aviso("O cofre do telemóvel não respondeu.", "The phone's vault did not answer."); }
        }
        public static void Guardar(string name, byte[] key) { new PasswordVault().Add(new PasswordCredential(Resource, name, Convert.ToBase64String(key))); }
    }
}

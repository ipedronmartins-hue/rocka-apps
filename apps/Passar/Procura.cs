using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking;
using Windows.Networking.Connectivity;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace Passar
{
    /// <summary>Who is near: says "I am here" to the network and hears the others say it. A network that does not carry that is asked address by address.</summary>
    public sealed class Procura : IDisposable
    {
        private static readonly HostName Group = new HostName("224.0.0.167");
        public Eu Eu;
        public event Action<Aparelho> Visto;
        private DatagramSocket _s;
        private readonly CancellationTokenSource _end = new CancellationTokenSource();
        private int _answering;

        public async Task AbrirAsync()
        {
            DatagramSocket s = new DatagramSocket();
            s.Control.MulticastOnly = true;   // another app may listen on the same port
            s.MessageReceived += Heard;
            await s.BindServiceNameAsync(Json.PortaNormal.ToString());
            s.JoinMulticastGroup(Group);
            _s = s;
        }

        public void Dispose() { _end.Cancel(); DatagramSocket s = _s; _s = null; if (s != null) s.Dispose(); }

        private void Heard(DatagramSocket from, DatagramSocketMessageReceivedEventArgs e)
        {
            try
            {
                string text, ip = e.RemoteAddress.CanonicalName;
                using (DataReader r = e.GetDataReader())
                {
                    if (r.UnconsumedBufferLength > 8192) return;
                    byte[] b = new byte[r.UnconsumedBufferLength]; r.ReadBytes(b); text = Encoding.UTF8.GetString(b, 0, b.Length);
                }
                Windows.Data.Json.JsonObject o = Json.Ler(text);
                Aparelho a = o == null ? null : Aparelho.Ler(o, ip);
                if (a == null || a.Porta == 0 || a.Impressao == Eu.Impressao) return;
                Visto?.Invoke(a);
                if (Json.Sim(o, "announce") || Json.Sim(o, "announcement")) { var go = AnswerAsync(a); }
            }
            catch (Exception) { }
        }

        private async Task AnswerAsync(Aparelho a)
        {
            if (Interlocked.Increment(ref _answering) > 8) { Interlocked.Decrement(ref _answering); return; }
            try
            {
                using (CancellationTokenSource soon = CancellationTokenSource.CreateLinkedTokenSource(_end.Token))
                using (Fala f = new Fala(a.Cifra ? a.Impressao : null)) { soon.CancelAfter(4000); if (await f.ApresentarAsync(a.Endereco, a.Porta, a.Cifra, Eu, soon.Token) != null) return; }
            }
            catch (Exception) { }
            finally { Interlocked.Decrement(ref _answering); }
            await ShoutAsync(false);
        }

        private async Task ShoutAsync(bool announce)
        {
            DatagramSocket s = _s;
            if (s == null) return;
            try
            {
                byte[] b = Encoding.UTF8.GetBytes(Eu.Info(announce).Stringify());
                using (IOutputStream o = await s.GetOutputStreamAsync(Group, Json.PortaNormal.ToString())) await o.WriteAsync(b.AsBuffer());
            }
            catch (Exception) { }
        }

        /// <summary>Three times: these messages get lost.</summary>
        public async Task AnunciarAsync()
        {
            foreach (int wait in new[] { 0, 400, 1500 }) { if (wait > 0) await Task.Delay(wait); if (_end.IsCancellationRequested) return; await ShoutAsync(true); }
        }

        /// <summary>The addresses of this phone on networks where the others may be: Wi-Fi and cable, never the operator's.</summary>
        public static List<string> Meus()
        {
            List<string> all = new List<string>();
            try
            {
                foreach (HostName h in NetworkInformation.GetHostNames())
                {
                    if (h.Type != HostNameType.Ipv4 || h.IPInformation == null || h.IPInformation.NetworkAdapter == null) continue;
                    uint kind = h.IPInformation.NetworkAdapter.IanaInterfaceType;
                    if ((kind == 71 || kind == 6) && !h.CanonicalName.StartsWith("169.254.", StringComparison.Ordinal) && !all.Contains(h.CanonicalName)) all.Add(h.CanonicalName);
                }
            }
            catch (Exception) { }
            return all;
        }

        /// <summary>Asks the 254 addresses beside each of ours: first who opens the door, then who it is.</summary>
        public async Task VarrerAsync()
        {
            foreach (string mine in Meus().Take(2))
            {
                string root = mine.Substring(0, mine.LastIndexOf('.') + 1);
                Queue<string> left = new Queue<string>(Enumerable.Range(1, 254).Select(i => root + i).Where(x => x != mine));
                await Task.WhenAll(Enumerable.Range(0, 24).Select(async n =>
                {
                    for (; ; )
                    {
                        string ip;
                        lock (left) { if (left.Count == 0 || _end.IsCancellationRequested) return; ip = left.Dequeue(); }
                        if (await OpenAsync(ip)) { Aparelho a = await QuemAsync(ip, Json.PortaNormal, Eu, _end.Token); if (a != null && a.Impressao != Eu.Impressao) Visto?.Invoke(a); }
                    }
                }));
            }
        }

        private async Task<bool> OpenAsync(string ip)
        {
            using (StreamSocket s = new StreamSocket())
            using (CancellationTokenSource soon = CancellationTokenSource.CreateLinkedTokenSource(_end.Token))
            {
                soon.CancelAfter(900);
                try { await s.ConnectAsync(new HostName(ip), Json.PortaNormal.ToString()).AsTask(soon.Token); return true; } catch (Exception) { return false; }
            }
        }

        /// <summary>Who answers at this address, over HTTPS or without it. Null when nobody does.</summary>
        public static async Task<Aparelho> QuemAsync(string ip, int port, Eu me, CancellationToken stop)
        {
            foreach (bool cipher in new[] { true, false })
                try
                {
                    using (CancellationTokenSource soon = CancellationTokenSource.CreateLinkedTokenSource(stop))
                    using (Fala f = new Fala(null)) { soon.CancelAfter(4000); Aparelho a = await f.ApresentarAsync(ip, port, cipher, me, soon.Token); if (a != null) return a; }
                }
                catch (Exception) { }
            return null;
        }
    }
}

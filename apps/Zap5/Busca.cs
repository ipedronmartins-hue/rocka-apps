using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    /// <summary>
    /// The conversations' part of the one search (docs/pesquisa-resposta-video.md). They are encrypted, one file each: every round looks for
    /// a second and a half, from the newest conversation on, and says where it stopped. One line per conversation. Never connects.
    /// </summary>
    internal static class Busca
    {
        private const int Round = 1500;
        // the order of one search is kept from round to round: a message arriving in the middle would move the conversations about
        private static string _key;
        private static List<ZapChat> _order;

        public static async Task<Procura.Volta> LookAsync(string[] words, int from)
        {
            Procura.Volta r = new Procura.Volta();
#if DEBUG
            await Task.Delay(600);
            string[][] demo = { new[] { "Marta", "O comboio chega às nove, esperas por mim?" }, new[] { "Família", "Já comprei os bilhetes do comboio" }, new[] { "Inês", "Sábado há festa em casa" } };
            foreach (string[] d in demo) if (Achar.Tem(d[0] + " " + d[1], words)) r.Achados.Add(new Achado { Titulo = d[0], Diz = d[1], Quando = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeSeconds(), Abre = Link("1@s.whatsapp.net", words) });
            r.Segue = from == 0 ? 1 : 0; if (from > 0) r.Achados.Clear();
            return r;
#else
            Stopwatch clock = Stopwatch.StartNew();
            await AppCore.StartAsync();
            ZapClient client = AppCore.Client;
            if (client == null || !client.IsPaired) return r;   // no account here: nothing to look in
            ChatStore store = client.Chats;
            string key = string.Join(" ", words);
            if (from == 0 || _key != key || _order == null) { _order = store.GetChats(true).OrderByDescending(c => c.LastTimestamp).ToList(); _key = key; }
            List<ZapChat> order = _order;
            int i = Math.Max(0, from);
            for (; i < order.Count && r.Achados.Count < Achar.Most; i++)
            {
                if (i > from && clock.ElapsedMilliseconds > Round) break;   // at least one each round, or it would never end
                ZapChat c = order[i];
                string name = store.DisplayName(c.Jid);
                int hits = 0;
                ZapMessage last = null;
                foreach (ZapMessage m in store.Peek(c.Jid)) if (!m.Deleted && Achar.Tem(Words(m), words)) { hits++; last = m; }
                if (last == null && !Achar.Tem(name, words)) continue;
                string says = last == null ? string.Empty : Achar.Excerto(Words(last), words);
                if (hits > 1) says += " (" + string.Format(Rocka.Lingua.T("{0} mensagens", "{0} messages"), hits) + ")";
                r.Achados.Add(new Achado { Titulo = name, Diz = says, Quando = last != null ? last.Timestamp : c.LastTimestamp, Abre = Link(c.Jid, last == null ? null : words) });
            }
            r.Segue = i < order.Count ? i : 0;
            if (r.Segue == 0) { _order = null; _key = null; }
            Notify.Note("pesquisa: " + (i - from) + " conversas em " + clock.ElapsedMilliseconds + " ms");   // how long, never what
            return r;
#endif
        }

        private static string Link(string jid, string[] words) { return "rocka-zap:?chat=" + Uri.EscapeDataString(jid) + (words == null ? string.Empty : "&procurar=" + Uri.EscapeDataString(string.Join(" ", words))); }

        /// <summary>Everything written in a message: its text, the caption and the name of a file.</summary>
        internal static string Words(ZapMessage m) { return m.Media == null ? m.Text ?? string.Empty : ((m.Text ?? string.Empty) + " " + (m.Media.Caption != m.Text ? m.Media.Caption : string.Empty) + " " + m.Media.FileName).Trim(); }
    }
}

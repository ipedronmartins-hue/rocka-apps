using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    // Mosaico dinamico: conversas por ler no ecra inicial. No 8.1 so se atualiza com a app aberta (ou ao sair dela):
    // sem segundo plano, o mosaico mostra o estado da ultima vez que a app esteve a correr.
    internal static class TileService
    {
        private static readonly object Gate = new object();
        private static bool _scheduled;

        public static void Attach(ZapClient client)
        {
            client.Chats.Changed += delegate { Schedule(client); };
            client.PairedChanged += delegate { Schedule(client); };
            Schedule(client);
        }

        // no maximo uma atualizacao a cada poucos segundos
        private static void Schedule(ZapClient client)
        {
            lock (Gate)
            {
                if (_scheduled) return;
                _scheduled = true;
            }

            Task.Run(async delegate
            {
                await Task.Delay(4000).ConfigureAwait(false);
                lock (Gate) { _scheduled = false; }
                UpdateNow(client);
            });
        }

        /// <summary>An app with its own tile drawing (Zap5's Tile) sets this: the tile and badge are left to it; the lock-screen summary stays here.</summary>
        public static Action<ZapClient> Draw;

        public static void UpdateNow(ZapClient client)
        {
            try
            {
                TileUpdater tile = TileUpdateManager.CreateTileUpdaterForApplication();
                BadgeUpdater badge = BadgeUpdateManager.CreateBadgeUpdaterForApplication();

                if (client == null || !client.IsPaired)
                {
                    tile.Clear();
                    badge.Clear();
                    return;
                }

                ChatStore store = client.Chats;
                IList<ZapChat> unread = store.GetChats().Where(c => c.Unread > 0).ToList();
                int total = unread.Sum(c => c.Unread);

                // um mosaico a rodar por cada conversa por ler (ate 4), com o numero total em primeiro, no estilo do Windows Phone
                if (Draw != null) Draw(client);
                else
                {
                tile.EnableNotificationQueue(true);
                tile.Clear();

                if (unread.Count == 0)
                {
                    List<string> names = new List<string>();
                    foreach (ZapChat c in store.GetChats().Take(4)) names.Add(store.DisplayName(c.Jid));
                    string idle = "<tile><visual version=\"2\">"
                        + "<binding template=\"TileWide310x150Text01\" fallback=\"TileWideText01\">" + Texts("tudo lido", names, 4) + "</binding>"
                        + "<binding template=\"TileSquare150x150Text01\" fallback=\"TileSquareText01\">" + Texts("tudo lido", names, 3) + "</binding>"
                        + "</visual></tile>";
                    Push(tile, idle, "tudo-lido");
                }
                else
                {
                    List<string> lines = new List<string>();
                    foreach (ZapChat c in unread.Take(4)) lines.Add(store.DisplayName(c.Jid));
                    string count = total > 99 ? "99+" : total.ToString();
                    string first = "<tile><visual version=\"2\">"
                        + "<binding template=\"TileWide310x150BlockAndText01\" fallback=\"TileWideBlockAndText01\">"
                        + Line(1, lines.Count > 0 ? lines[0] : string.Empty) + Line(2, lines.Count > 1 ? lines[1] : string.Empty)
                        + Line(3, lines.Count > 2 ? lines[2] : string.Empty) + Line(4, lines.Count > 3 ? lines[3] : string.Empty)
                        + Line(5, count) + Line(6, total == 1 ? "nova" : "novas") + "</binding>"
                        + "<binding template=\"TileSquare150x150Block\" fallback=\"TileSquareBlock\">"
                        + Line(1, count) + Line(2, total == 1 ? "mensagem nova" : "mensagens novas") + "</binding>"
                        + "</visual></tile>";
                    Push(tile, first, "total");

                    int n = 0;
                    foreach (ZapChat c in unread.Take(4))
                    {
                        string name = store.DisplayName(c.Jid);
                        string text = Trim(c.LastText, 90);
                        List<string> wrapped = Wrap(text, 31, 4);
                        string frame = "<tile><visual version=\"2\">"
                            + "<binding template=\"TileWide310x150Text01\" fallback=\"TileWideText01\">" + Texts(name, wrapped, 4) + "</binding>"
                            + "<binding template=\"TileSquare150x150Text04\" fallback=\"TileSquareText04\">" + Line(1, Trim(name + ": " + text, 78)) + "</binding>"
                            + "</visual></tile>";
                        Push(tile, frame, "c" + (n++));
                    }
                }
                }

                // for the lock screen app: who wrote and what (full), and the same without the text (the default there)
                Rocka.Resumo resumo = new Rocka.Resumo { App = "zap", Title = "WhatsApp", Count = total };
                foreach (ZapChat c in unread.Take(4))
                {
                    string name = store.DisplayName(c.Jid);
                    resumo.Lines.Add(name + ": " + Trim(c.LastText, 80));
                    resumo.Chats.Add(c.Jid); resumo.Names.Add(name);   // the lock answers there (rocka.zap)
                    resumo.Private.Add(c.Unread == 1 ? string.Format(Rocka.Lingua.T("1 mensagem de {0}", "1 message from {0}"), name) : string.Format(Rocka.Lingua.T("{0} mensagens de {1}", "{0} messages from {1}"), c.Unread, name));
                }
                System.Threading.Tasks.Task shared = resumo.WriteAsync();

                if (Draw != null) { }
                else if (total > 0)
                {
                    XmlDocument badgeXml = BadgeUpdateManager.GetTemplateContent(BadgeTemplateType.BadgeNumber);
                    ((XmlElement)badgeXml.GetElementsByTagName("badge").Item(0)).SetAttribute("value", Math.Min(total, 99).ToString());
                    badge.Update(new BadgeNotification(badgeXml));
                }
                else
                {
                    badge.Clear();
                }
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("mosaico nao atualizado", ex);
            }
        }

        private static void Push(TileUpdater tile, string xml, string tag)
        {
            XmlDocument doc = new XmlDocument();
            doc.LoadXml(xml);
            TileNotification n = new TileNotification(doc);
            n.Tag = tag;
            n.ExpirationTime = DateTimeOffset.Now.AddHours(12);
            tile.Update(n);
        }

        private static string Line(int id, string text)
        {
            return "<text id=\"" + id + "\">" + Esc(text) + "</text>";
        }

        private static string Texts(string header, List<string> lines, int maxLines)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(Line(1, header));
            for (int i = 0; i < maxLines; i++) sb.Append(Line(i + 2, i < lines.Count ? lines[i] : string.Empty));
            return sb.ToString();
        }

        private static string Esc(string s)
        {
            return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        private static List<string> Wrap(string text, int width, int maxLines)
        {
            List<string> lines = new List<string>();
            string[] words = (text ?? string.Empty).Split(' ');
            string cur = string.Empty;
            foreach (string w in words)
            {
                if (w.Length == 0) continue;
                if (cur.Length == 0) cur = w;
                else if (cur.Length + 1 + w.Length <= width) cur += " " + w;
                else
                {
                    lines.Add(cur);
                    cur = w;
                    if (lines.Count == maxLines) return lines;
                }
            }
            if (cur.Length > 0 && lines.Count < maxLines) lines.Add(cur);
            return lines;
        }

        private static string Trim(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            text = text.Replace('\n', ' ').Replace('\r', ' ');
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }
    }
}

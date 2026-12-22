using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Tempo
{
    // Mosaico dinamico no estilo do Windows Phone: o numero grande e desenhado pelo proprio sistema (Segoe UI Light), sobre a cor
    // do mosaico, com a cidade e o tempo em texto. Tres mosaicos em rotacao: hoje, amanha e o dia seguinte.
    internal static class TileService
    {
        public static Task UpdateAsync(string city, List<Day> days, Dictionary<int, string> types)
        {
            try
            {
                if (days.Count == 0) return Task.FromResult(0);

                TileUpdater updater = TileUpdateManager.CreateTileUpdaterForApplication();
                updater.EnableNotificationQueue(true);
                updater.Clear();

                System.Globalization.CultureInfo pt = new System.Globalization.CultureInfo("pt-PT");
                int count = Math.Min(3, days.Count);
                for (int i = 0; i < count; i++)
                {
                    Day d = days[i];
                    string label = i == 0 ? "hoje" : (i == 1 ? "amanhã" : d.Date.ToString("dddd", pt));
                    string desc = Describe(types, d.Type);

                    XmlDocument xml = new XmlDocument();
                    xml.LoadXml(Build(city, label, desc, d));
                    TileNotification n = new TileNotification(xml);
                    n.Tag = "dia" + i;
                    n.ExpirationTime = DateTimeOffset.Now.AddHours(10);
                    updater.Update(n);
                }
            }
            catch (Exception)
            {
                // o mosaico e um extra: nunca deve estragar a app
            }
            return Task.FromResult(0);
        }

        // largo: quatro linhas a esquerda e o numero grande a direita; quadrado: o numero grande e o nome do dia
        private static string Build(string city, string label, string desc, Day d)
        {
            string max = Short(d.Max);
            string rain = "chuva " + Math.Round(d.RainProb).ToString("0") + "%";
            string range = "máx " + max + "  mín " + Short(d.Min);

            StringBuilder sb = new StringBuilder();
            sb.Append("<tile><visual version=\"2\">");
            sb.Append("<binding template=\"TileWide310x150BlockAndText01\" fallback=\"TileWideBlockAndText01\">");
            sb.Append("<text id=\"1\">").Append(Esc(city)).Append("</text>");
            sb.Append("<text id=\"2\">").Append(Esc(Cut(desc, 26))).Append("</text>");
            sb.Append("<text id=\"3\">").Append(Esc(range)).Append("</text>");
            sb.Append("<text id=\"4\">").Append(Esc(rain)).Append("</text>");
            sb.Append("<text id=\"5\">").Append(Esc(max)).Append("</text>");
            sb.Append("<text id=\"6\">").Append(Esc(label)).Append("</text>");
            sb.Append("</binding>");
            sb.Append("<binding template=\"TileSquare150x150Block\" fallback=\"TileSquareBlock\">");
            sb.Append("<text id=\"1\">").Append(Esc(max)).Append("</text>");
            sb.Append("<text id=\"2\">").Append(Esc(label + " · " + city)).Append("</text>");
            sb.Append("</binding>");
            sb.Append("</visual></tile>");
            return sb.ToString();
        }

        private static string Cut(string s, int max)
        {
            if (s == null) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";
        }

        private static string Esc(string s)
        {
            return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        public static string Short(double t)
        {
            return Math.Round(t).ToString("0") + "°";
        }

        public static string Describe(Dictionary<int, string> types, int id)
        {
            string text;
            return types != null && types.TryGetValue(id, out text) ? text : string.Empty;
        }
    }
}

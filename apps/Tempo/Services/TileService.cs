using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Tempo
{
    /// <summary>
    /// The live tile follows the day by itself: when the forecast comes, the tiles of the next two days are handed to the system, one for each
    /// hour, and it changes them on time. Nothing runs in the background and no network is used.
    /// </summary>
    internal static class TileService
    {
        private static readonly object One = new object();

        public static void Update(string place, Weather w, Func<bool> still)
        {
            lock (One) if (still()) Write(place, w);
        }

        private static void Write(string place, Weather w)
        {
            try
            {
                TileUpdater updater = TileUpdateManager.CreateTileUpdaterForApplication();
                updater.EnableNotificationQueue(false);
                foreach (ScheduledTileNotification old in updater.GetScheduledTileNotifications()) updater.RemoveFromSchedule(old);
                for (int i = 0; i < Math.Min(48, w.Hours.Count - 4); i++)
                {
                    XmlDocument xml = new XmlDocument();
                    xml.LoadXml(Build(place, w, i));
                    DateTimeOffset at = DateTimeOffset.Now.Add(w.Hours[i].At - w.Now), until = at.AddHours(1.2);
                    if (i == 0 || at < DateTimeOffset.Now.AddSeconds(30)) updater.Update(new TileNotification(xml) { ExpirationTime = until });
                    else updater.AddToSchedule(new ScheduledTileNotification(xml, at) { ExpirationTime = until });
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("mosaico", ex, null); }   // the tile is an extra: it never stops the app
        }

        private static string Build(string place, Weather w, int i)
        {
            Hour h = w.Hours[i];
            Day d = w.Days.FirstOrDefault(x => x.Date == h.At.Date) ?? w.Days[0];
            string temp = Esc(Clima.Short(h.Temp)), words = Esc(Clima.Words(h.Code)), range = Esc(Clima.Short(d.Max) + " / " + Clima.Short(d.Min));
            StringBuilder next = new StringBuilder("<group>");
            for (int k = i + 1; k <= i + 4 && k < w.Hours.Count; k++)
                next.Append("<subgroup hint-weight=\"1\"><text hint-align=\"center\" hint-style=\"captionSubtle\">").Append(w.Hours[k].At.ToString("HH")).Append("h</text><text hint-align=\"center\">").Append(Esc(Clima.Short(w.Hours[k].Temp)))
                    .Append("</text><text hint-align=\"center\" hint-style=\"captionSubtle\">").Append(Math.Round(w.Hours[k].Rain)).Append("%</text></subgroup>");
            next.Append("</group>");
            return "<tile><visual branding=\"none\">"
                + "<binding template=\"TileSmall\" hint-textStacking=\"center\"><text hint-align=\"center\" hint-style=\"subtitle\">" + temp + "</text></binding>"
                + "<binding template=\"TileMedium\"><text hint-style=\"caption\">" + Esc(place) + "</text><text hint-style=\"titleNumeral\">" + temp + "</text><text hint-style=\"caption\" hint-wrap=\"true\" hint-maxLines=\"2\">" + words + "</text><text hint-style=\"captionSubtle\">" + range + "</text></binding>"
                + "<binding template=\"TileWide\"><text hint-style=\"body\">" + Esc(place) + " · " + temp + " · " + words + "</text>" + next + "</binding>"
                + "</visual></tile>";
        }

        private static string Esc(string s) { return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }
    }
}

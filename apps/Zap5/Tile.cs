using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    // The Start tile: the unread count as a badge, and the last unread conversations (name + line) turning as frames.
    // "Private tile" (settings) keeps only the count. Called after the list is rebuilt and after each background run.
    internal static class Tile
    {
        private static string _last;

        public static bool Private
        {
            get { object v = ApplicationData.Current.LocalSettings.Values["tilePrivate"]; return v is bool && (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["tilePrivate"] = value; _last = null; }
        }

        private static readonly object Gate = new object();

        public static void Update(ZapClient client)
        {
            lock (Gate)   // the screen and the receiving thread can both ask at once
            try
            {
                if (client == null || !client.IsPaired) return;
                List<ZapChat> chats = client.Chats.GetChats().Where(c => c.Unread > 0).OrderByDescending(c => c.LastTimestamp).ToList();
                int total = chats.Sum(c => c.Unread);
                List<string[]> lines = Private ? new List<string[]>() : chats.Take(4).Select(c => new[] { client.Chats.DisplayName(c.Jid), Clean(c.LastText), c.Unread.ToString() }).ToList();
                // frames expire after 12 hours: the same content is drawn again every 6 hours, so a long-lived process never leaves the tile empty
                string key = total + "|" + (DateTime.UtcNow.Ticks / TimeSpan.FromHours(6).Ticks) + "|" + string.Join("|", lines.Select(l => l[0] + l[1] + l[2]));
                if (key == _last) return;   // nothing changed: the tile is not redrawn (it flickers on the phone)

                BadgeUpdater badge = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
                if (total == 0) badge.Clear();
                else
                {
                    XmlDocument b = new XmlDocument();
                    b.LoadXml("<badge value=\"" + Math.Min(total, 99) + "\"/>");
                    badge.Update(new BadgeNotification(b));
                }

                TileUpdater t = TileUpdateManager.CreateTileUpdaterForApplication();
                t.EnableNotificationQueue(true);
                t.Clear();
                foreach (string[] l in lines)
                {
                    XmlDocument doc = new XmlDocument();
                    doc.LoadXml(Frame(l[0], l[1], l[2]));
                    t.Update(new TileNotification(doc) { ExpirationTime = DateTimeOffset.Now.AddHours(12) });
                }
                _last = key;   // only once drawn: a failure is tried again next time
            }
            catch (Exception) { }
        }

        public static void Clear()
        {
            try { BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear(); TileUpdateManager.CreateTileUpdaterForApplication().Clear(); _last = null; }
            catch (Exception) { }
        }

        // a message line made safe for the tile: no control characters or lone surrogates (invalid XML), a sticker said in words
        private static string Clean(string s)
        {
            s = (s ?? string.Empty).Replace('\n', ' ');
            if (s.Trim() == "[sticker]") return Rocka.Lang.L("autocolante");
            System.Text.StringBuilder b = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { b.Append(c).Append(s[++i]); continue; }
                if (char.IsSurrogate(c) || (c < 0x20 && c != '\t')) continue;
                b.Append(c);
            }
            return b.Length > 120 ? b.ToString(0, 120) + "…" : b.ToString();
        }

        private static string E(string s) { return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"); }

        private static string Frame(string name, string line, string count)
        {
            string n = E(name), m = E(line), c = count == "1" ? string.Empty : E(" · " + count);
            return "<tile><visual branding=\"nameAndLogo\">"
                + "<binding template=\"TileMedium\"><text hint-style=\"body\">" + n + "</text><text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"3\">" + m + "</text></binding>"
                + "<binding template=\"TileWide\"><text hint-style=\"subtitle\">" + n + c + "</text><text hint-style=\"bodySubtle\" hint-wrap=\"true\" hint-maxLines=\"3\">" + m + "</text></binding>"
                + "<binding template=\"TileLarge\"><text hint-style=\"subtitle\">" + n + c + "</text><text hint-style=\"bodySubtle\" hint-wrap=\"true\" hint-maxLines=\"8\">" + m + "</text></binding>"
                + "</visual></tile>";
        }
    }
}

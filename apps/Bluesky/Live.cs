using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace Bluesky
{
    // Toasts and the tile, kept alive every 15 minutes (the system's shortest period) by a task in the app's own process.
    internal static class Live
    {
        private const string TaskName = "BlueskyRefresh";

        public static bool On
        {
            get { object v; return !ApplicationData.Current.LocalSettings.Values.TryGetValue("alerts", out v) || !(v is bool) || (bool)v; }
            set { ApplicationData.Current.LocalSettings.Values["alerts"] = value; }
        }

        public static async Task RegisterAsync()
        {
            try
            {
                BackgroundAccessStatus status = await BackgroundExecutionManager.RequestAccessAsync();
                if (status == BackgroundAccessStatus.DeniedByUser || status == BackgroundAccessStatus.DeniedBySystemPolicy) return;
                Windows.ApplicationModel.PackageVersion pv = Windows.ApplicationModel.Package.Current.Id.Version;
                string version = pv.Major + "." + pv.Minor + "." + pv.Build + "." + pv.Revision;
                object stored;
                if (!ApplicationData.Current.LocalSettings.Values.TryGetValue("bgVersion", out stored) || (stored as string) != version)
                {
                    foreach (var r in BackgroundTaskRegistration.AllTasks.Where(t => t.Value.Name == TaskName).ToList()) r.Value.Unregister(true);
                    ApplicationData.Current.LocalSettings.Values["bgVersion"] = version;
                }
                if (BackgroundTaskRegistration.AllTasks.Any(t => t.Value.Name == TaskName)) return;
                BackgroundTaskBuilder b = new BackgroundTaskBuilder { Name = TaskName };
                b.SetTrigger(new TimeTrigger(15, false));
                b.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                b.Register();
            }
            catch (Exception) { }
        }

        public static async Task RunAsync(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral deferral = task.GetDeferral();
            try
            {
                if (!Bsky.RestoreSession()) return;
                List<Notif> list = await Bsky.NotificationsAsync();
                DateTimeOffset last = Last();
                List<Notif> fresh = list.Where(n => n.When > last).OrderBy(n => n.When).ToList();
                if (list.Count > 0) ApplicationData.Current.LocalSettings.Values["lastNotifAt"] = list.Max(n => n.When).ToString("o", CultureInfo.InvariantCulture);
                // the first run only marks where things stand: it does not announce old notifications
                if (last != DateTimeOffset.MinValue && On) foreach (Notif n in fresh.Skip(Math.Max(0, fresh.Count - 3))) Toast(n);
                PostPage home = await Bsky.TimelineAsync(null);
                Tile(home.Posts, last == DateTimeOffset.MinValue ? 0 : fresh.Count);
            }
            catch (Exception) { }
            finally { deferral.Complete(); }
        }

        private static DateTimeOffset Last()
        {
            object v;
            DateTimeOffset d;
            return ApplicationData.Current.LocalSettings.Values.TryGetValue("lastNotifAt", out v) && DateTimeOffset.TryParse(v as string, CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTimeOffset.MinValue;
        }

        public static void MarkSeen(List<Notif> list)
        {
            if (list.Count > 0) ApplicationData.Current.LocalSettings.Values["lastNotifAt"] = list.Max(n => n.When).ToString("o", CultureInfo.InvariantCulture);
            try { BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear(); } catch (Exception) { }
        }

        private static string E(string s)
        {
            return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        private static void Toast(Notif n)
        {
            try
            {
                XmlDocument x = new XmlDocument();
                string face = string.IsNullOrEmpty(n.AvatarUrl) ? string.Empty : "<image placement=\"appLogoOverride\" hint-crop=\"circle\" src=\"" + E(n.AvatarUrl) + "\"/>";
                x.LoadXml("<toast launch=\"tab:notifs\"><visual><binding template=\"ToastGeneric\">" + face + "<text>" + E(n.Line) + "</text><text>" + E(string.IsNullOrEmpty(n.Text) ? "Bluesky" : n.Text) + "</text><text placement=\"attribution\">Bluesky</text></binding></visual></toast>");
                ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(x) { Tag = "n" + (n.When.ToUnixTimeSeconds() % 100000000), Group = "bluesky" });
            }
            catch (Exception) { }
        }

        public static void Tile(List<Post> posts, int newNotifications)
        {
            try
            {
                TileUpdater t = TileUpdateManager.CreateTileUpdaterForApplication();
                t.EnableNotificationQueue(true);
                t.Clear();
                foreach (Post p in posts.Where(x => !string.IsNullOrEmpty(x.Text) && string.IsNullOrEmpty(x.Reason)).Take(4))
                {
                    string xml = "<tile><visual branding=\"name\">"
                        + "<binding template=\"TileMedium\"><text hint-style=\"captionSubtle\">" + E(p.Name) + "</text><text hint-style=\"caption\" hint-wrap=\"true\" hint-maxLines=\"4\">" + E(p.Text) + "</text></binding>"
                        + "<binding template=\"TileWide\"><text hint-style=\"subtitle\">" + E(p.Name) + "</text><text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"3\">" + E(p.Text) + "</text></binding>"
                        + "<binding template=\"TileLarge\"><text hint-style=\"title\">" + E(p.Name) + "</text><text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"8\">" + E(p.Text) + "</text></binding>"
                        + "</visual></tile>";
                    XmlDocument doc = new XmlDocument();
                    doc.LoadXml(xml);
                    t.Update(new TileNotification(doc) { ExpirationTime = DateTimeOffset.Now.AddHours(3) });
                }
                BadgeUpdater b = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
                if (newNotifications > 0)
                {
                    XmlDocument bx = BadgeUpdateManager.GetTemplateContent(BadgeTemplateType.BadgeNumber);
                    ((XmlElement)bx.GetElementsByTagName("badge").Item(0)).SetAttribute("value", Math.Min(newNotifications, 99).ToString());
                    b.Update(new BadgeNotification(bx));
                }
                else b.Clear();
            }
            catch (Exception) { }
        }
    }
}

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
                await ShareAsync(list, home.Posts);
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

        /// <summary>Out of the account: nothing of it stays on the tile, in the notices or in the Cortana.</summary>
        public static void Forget()
        {
            foreach (string k in new[] { SeenKey, "lastNotifAt" }) ApplicationData.Current.LocalSettings.Values.Remove(k);
            try
            {
                Windows.UI.Notifications.TileUpdateManager.CreateTileUpdaterForApplication().Clear();
                Windows.UI.Notifications.BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear();
                Windows.UI.Notifications.ToastNotificationManager.History.Clear();
            }
            catch (Exception) { }
            Task forget = Rocka.Formatos.ForgetAsync("bluesky");
        }

        private const string SeenKey = "seenNotifAt";

        /// <summary>For the Cortana: the notifications not looked at yet, and the newest posts of the home (null: that part stays as it was).</summary>
        public static async Task ShareAsync(List<Notif> notifs, IEnumerable<Post> posts)
        {
            try
            {
                if (!Bsky.LoggedIn) return;   // signed out while this was on its way
                // the posts first: the summary may wait for the lock screen
                if (posts != null)
                    await Rocka.SocialPost.WriteAsync("bluesky", posts.Take(40).Select(p => new Rocka.SocialPost
                    {
                        Who = p.Name, Handle = "@" + p.Handle, Face = p.AvatarUrl, Text = p.Text, Image = p.ImageUrl, Link = "rocka-bluesky:?post=" + Uri.EscapeDataString(p.Uri ?? string.Empty), Time = p.When.ToUnixTimeSeconds()
                    }).ToList());
                if (notifs != null && Bsky.LoggedIn)
                {
                    var settings = ApplicationData.Current.LocalSettings.Values;
                    object v;
                    DateTimeOffset seen;
                    if (!settings.TryGetValue(SeenKey, out v) || !DateTimeOffset.TryParse(v as string, CultureInfo.InvariantCulture, DateTimeStyles.None, out seen))
                    {
                        // the first time: only what comes from now on is new
                        seen = notifs.Count > 0 ? notifs.Max(n => n.When) : DateTimeOffset.UtcNow;
                        settings[SeenKey] = seen.ToString("o", CultureInfo.InvariantCulture);
                    }
                    List<Notif> waiting = notifs.Where(n => n.When > seen).OrderByDescending(n => n.When).ToList();
                    Rocka.Resumo r = new Rocka.Resumo { App = "bluesky", Title = "Bluesky", Count = waiting.Count };
                    foreach (Notif n in waiting.Take(5)) { r.Lines.Add(string.IsNullOrEmpty(n.Text) ? n.Line : n.Line + ": " + n.Text); r.Private.Add(n.Line); }
                    await r.WriteAsync();
                }
                if (!Bsky.LoggedIn) await Rocka.Formatos.ForgetAsync("bluesky");   // signed out while it was being written
            }
            catch (Exception) { }
        }

        public static void MarkSeen(List<Notif> list)
        {
            ApplicationData.Current.LocalSettings.Values[SeenKey] = (list.Count > 0 ? list.Max(n => n.When) : DateTimeOffset.UtcNow).ToString("o", CultureInfo.InvariantCulture);
            Task share = ShareAsync(list, null);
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

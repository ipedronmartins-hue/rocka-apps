using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace Mastodon
{
    // Toasts and the tile, kept alive every 15 minutes (the system's shortest period) by a task in the app's own process.
    internal static class Live
    {
        private const string TaskName = "MastodonRefresh";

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
                if (!Api.Load()) return;
                List<Toot> home = await Api.TimelineAsync("home", null);
                string last = Last();
                List<Notif> fresh = await Api.NotificationsAsync(null, last.Length > 0 ? last : null);
                if (fresh.Count > 0) ApplicationData.Current.LocalSettings.Values["lastNotif"] = fresh.Max(n => long.Parse(n.Id)).ToString();
                // the first run only marks where things stand: it does not announce old notifications
                if (last.Length > 0 && On) foreach (Notif n in fresh.OrderBy(n => long.Parse(n.Id)).Skip(Math.Max(0, fresh.Count - 3))) Toast(n);
                Tile(home, fresh.Count);
                await ShareAsync(await Api.NotificationsAsync(null, null), home);
            }
            catch (Exception) { }
            finally { deferral.Complete(); }
        }

        /// <summary>Out of the account: nothing of it stays on the tile, in the notices or in the Cortana.</summary>
        public static void Forget()
        {
            foreach (string k in new[] { SeenKey, "lastNotif" }) ApplicationData.Current.LocalSettings.Values.Remove(k);
            try
            {
                Windows.UI.Notifications.TileUpdateManager.CreateTileUpdaterForApplication().Clear();
                Windows.UI.Notifications.BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear();
                Windows.UI.Notifications.ToastNotificationManager.History.Clear();
            }
            catch (Exception) { }
            Task forget = Rocka.Formatos.ForgetAsync("mastodon");
        }

        private const string SeenKey = "seenNotif";

        /// <summary>The notifications were looked at: they no longer wait in the Cortana.</summary>
        public static Task SeenAsync(List<Notif> list)
        {
            if (list.Count > 0) ApplicationData.Current.LocalSettings.Values[SeenKey] = list.Max(n => long.Parse(n.Id)).ToString();
            return ShareAsync(list, null);
        }

        /// <summary>For the Cortana: the notifications not looked at yet, and the newest posts of the home (null: that part stays as it was).</summary>
        public static async Task ShareAsync(List<Notif> notifs, IEnumerable<Toot> posts)
        {
            try
            {
                if (!Api.SignedIn) return;   // signed out while this was on its way
                // the posts first: the summary may wait for the lock screen
                if (posts != null)
                    await Rocka.SocialPost.WriteAsync("mastodon", posts.Take(40).Select(t => new Rocka.SocialPost
                    {
                        Who = t.Name, Handle = "@" + t.Acct, Face = t.AvatarUrl, Text = string.IsNullOrEmpty(t.Spoiler) ? t.Text : t.Spoiler, Image = t.ImageUrl, Link = "rocka-mastodon:?post=" + t.Id, Time = t.Created.ToUnixTimeSeconds()
                    }).ToList());
                if (notifs != null && Api.SignedIn)
                {
                    var settings = ApplicationData.Current.LocalSettings.Values;
                    object v;
                    long seen;
                    if (!settings.TryGetValue(SeenKey, out v) || !long.TryParse(v as string, out seen))
                    {
                        // the first time: only what comes from now on is new
                        seen = notifs.Count > 0 ? notifs.Max(n => long.Parse(n.Id)) : 0;
                        settings[SeenKey] = seen.ToString();
                    }
                    List<Notif> waiting = notifs.Where(n => long.Parse(n.Id) > seen).OrderByDescending(n => long.Parse(n.Id)).ToList();
                    Rocka.Resumo r = new Rocka.Resumo { App = "mastodon", Title = "Mastodon", Count = waiting.Count };
                    foreach (Notif n in waiting.Take(5)) { r.Lines.Add(string.IsNullOrEmpty(n.Preview) ? n.Line : n.Line + ": " + n.Preview); r.Private.Add(n.Line); }
                    await r.WriteAsync();
                }
                if (!Api.SignedIn) await Rocka.Formatos.ForgetAsync("mastodon");   // signed out while it was being written
            }
            catch (Exception) { }
        }

        private static string Last()
        {
            object v;
            return ApplicationData.Current.LocalSettings.Values.TryGetValue("lastNotif", out v) ? v as string ?? string.Empty : string.Empty;
        }

        private static string E(string s)
        {
            return (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        private static void Toast(Notif n)
        {
            try
            {
                string body = n.Line + (string.IsNullOrEmpty(n.Preview) ? string.Empty : "\n" + (n.Preview.Length > 120 ? n.Preview.Substring(0, 120) : n.Preview));
                XmlDocument x = new XmlDocument();
                string face = string.IsNullOrEmpty(n.AvatarUrl) ? string.Empty : "<image placement=\"appLogoOverride\" hint-crop=\"circle\" src=\"" + E(n.AvatarUrl) + "\"/>";
                x.LoadXml("<toast launch=\"tab:notifs\"><visual><binding template=\"ToastGeneric\">" + face + "<text>" + E(n.Line) + "</text><text>" + E(string.IsNullOrEmpty(n.Preview) ? "@" + n.Acct : n.Preview) + "</text><text placement=\"attribution\">Mastodon</text></binding></visual></toast>");
                ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(x) { Tag = "n" + n.Id, Group = "mastodon" });
            }
            catch (Exception) { }
        }

        public static void Tile(List<Toot> home, int newNotifications)
        {
            try
            {
                TileUpdater t = TileUpdateManager.CreateTileUpdaterForApplication();
                t.EnableNotificationQueue(true);
                t.Clear();
                foreach (Toot toot in home.Where(x => string.IsNullOrEmpty(x.BoostedBy) && x.Text.Length > 0).Take(4))
                {
                    string xml = "<tile><visual branding=\"name\">"
                        + "<binding template=\"TileMedium\"><text hint-style=\"captionSubtle\">" + E(toot.Name) + "</text><text hint-style=\"caption\" hint-wrap=\"true\" hint-maxLines=\"4\">" + E(toot.Text) + "</text></binding>"
                        + "<binding template=\"TileWide\"><text hint-style=\"subtitle\">" + E(toot.Name) + "</text><text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"3\">" + E(toot.Text) + "</text><text hint-style=\"captionSubtle\">" + E(Palette.Ago(toot.Created)) + "</text></binding>"
                        + "<binding template=\"TileLarge\"><text hint-style=\"title\">" + E(toot.Name) + "</text><text hint-style=\"body\" hint-wrap=\"true\" hint-maxLines=\"8\">" + E(toot.Text) + "</text><text hint-style=\"captionSubtle\">" + E(Palette.Ago(toot.Created)) + "</text></binding>"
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

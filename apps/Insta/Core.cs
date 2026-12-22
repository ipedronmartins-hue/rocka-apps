using System;
using System.Threading.Tasks;
using Insta10.ProtocolProbe.Protocol;
using Insta10.ProtocolProbe.Security;

namespace Insta
{
    // the one Instagram client of the app: restored from the saved session at start, replaced on login, dropped on logout
    internal static class Core
    {
        public static InstagramProbeClient Client;
        public static DeviceIdentity Identity;
        public static string Username;
        private static bool _ready;

        public static async Task EnsureIdentityAsync()
        {
            if (Identity == null) Identity = await DeviceIdentityStore.GetOrCreateAsync();
            if (Client == null) Client = new InstagramProbeClient(InstagramCompatibilityProfile.Current, Identity);
        }

        // true when a saved session was restored and the app can open on the feed
        public static async Task<bool> RestoreAsync()
        {
            if (_ready) return true;
            await EnsureIdentityAsync();
            InstagramSession session;
            try { session = await InstagramSessionStore.LoadAsync(); }
            catch (Exception) { return false; }
            if (session == null) return false;
            ApplyIdentity(session);
            Client.RestoreSession(session);
            Username = session.Username;
            _ready = true;
            return true;
        }

        // the session was made by one declared device; talk as that device again
        private static void ApplyIdentity(InstagramSession session)
        {
            if (string.IsNullOrWhiteSpace(session.DeviceGuid) || string.IsNullOrWhiteSpace(session.AndroidId)) return;
            bool changed = !string.Equals(Identity.DeviceGuid, session.DeviceGuid, StringComparison.Ordinal) ||
                           !string.Equals(Identity.AndroidId, session.AndroidId, StringComparison.Ordinal);
            if (!changed) return;
            Identity.DeviceGuid = session.DeviceGuid;
            Identity.AndroidId = session.AndroidId;
            if (!string.IsNullOrWhiteSpace(session.PhoneId)) Identity.PhoneId = session.PhoneId;
            if (!string.IsNullOrWhiteSpace(session.FamilyDeviceId)) Identity.FamilyDeviceId = session.FamilyDeviceId;
            Client.Dispose();
            Client = new InstagramProbeClient(InstagramCompatibilityProfile.Current, Identity);
        }

        public static async Task SignedInAsync(InstagramLoginResult result)
        {
            await InstagramSessionStore.SaveAsync(result.Session);
            Username = result.Username;
            _ready = true;
            try { await Client.ProbeLauncherAsync(); } catch (Exception) { }
        }

        public static async Task SignOutAsync()
        {
            try { await InstagramSessionStore.DeleteAsync(); } catch (Exception) { }
            if (Client != null) Client.Dispose();
            Client = null;
            Username = null;
            _ready = false;
            await EnsureIdentityAsync();
        }
    }
}

using System;

namespace Insta10.ProtocolProbe.Protocol
{
    /// <summary>What the live connection says of itself: the same phone, version and session as every other request.</summary>
    public sealed partial class InstagramProbeClient
    {
        internal Gram.Mqttot.Keys LiveKeys()
        {
            long user;
            string id = AuthenticatedUserId, auth = _authorization;
            if (!long.TryParse(id, out user)) return null;
            if (string.IsNullOrWhiteSpace(auth))
            {
                string session = GetCookieValue("sessionid");
                if (string.IsNullOrWhiteSpace(session)) return null;
                auth = BuildBearerFromWebSession(id, Uri.UnescapeDataString(session));
            }
            return new Gram.Mqttot.Keys
            {
                UserId = user, Agent = _profile.UserAgent, Device = _identity.PhoneId, Authorization = auth,
                AppVersion = _profile.AppVersion, Capabilities = "3brTv10=", Language = _profile.Locale == null ? "en-US" : _profile.Locale.Replace('_', '-')
            };
        }
    }
}

using System;
using System.Threading.Tasks;
using Insta10.ProtocolProbe.Protocol;
using Insta10.ProtocolProbe.Security;

namespace Gram
{
    // The one Instagram client of the app, which is the Insta10 engine (apps/Insta/Insta10, MIT): one declared device, made once and
    // kept, so that Instagram always sees the same phone. Restored from the saved session at start, replaced on sign-in, dropped on sign-out.
    internal static class Core
    {
        public static InstagramProbeClient Client;
        public static DeviceIdentity Identity;
        public static string Username, UserId;
        public static bool Ready;

        public static async Task EnsureIdentityAsync()
        {
            if (Identity == null) Identity = await DeviceIdentityStore.GetOrCreateAsync();
            if (Client == null) Client = new InstagramProbeClient(InstagramCompatibilityProfile.Current, Identity);
        }

        /// <summary>True when a saved session was restored and the app can open on the feed.</summary>
        private static InstagramProbeClient _interactiveClient;

        /// <summary>
        /// Everything this app asks after signing in is the answer to a touch, so it asks at the engine's interactive pace (0.25-0.43 s between
        /// requests, where the default 0.9-1.5 s is meant for work nobody is waiting for). The sign-in itself keeps the careful pace.
        /// </summary>
        public static void GoInteractive()
        {
            if (Client == null || ReferenceEquals(_interactiveClient, Client)) return;
            Client.BeginInteractive();
            _interactiveClient = Client;
        }

        /// <param name="interactive">False in a background look: the session only, not the live connection the app keeps open.</param>
        public static async Task<bool> RestoreAsync(bool interactive = true)
        {
            if (Ready) { if (interactive) GoInteractive(); return true; }
            await EnsureIdentityAsync();
            InstagramSession session;
            try { session = await InstagramSessionStore.LoadAsync(); }
            catch (Exception ex) { Ui.Trace("sessao guardada ilegivel: " + ex.GetType().Name + " " + ex.Message); return false; }
            Ui.Trace("sessao guardada: " + (session == null ? "nenhuma" : "encontrada"));
            return RestoreWith(session, interactive);
        }

        /// <summary>Gram Direct: the session Gram handed over (its device settings were taken in before the engine was made).</summary>
        public static bool RestoreWith(InstagramSession session, bool interactive = true)
        {
            if (session == null || Client == null) return false;
            ApplyIdentity(session);
            Client.RestoreSession(session);
            Username = session.Username;
            UserId = session.UserId;
            Ready = true;
            GoInteractive();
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

        /// <summary>Why the session of versions 1.0.x could not be taken over, for the sign-in page to say; null when there is nothing to say.</summary>
        public static string AdoptNote;

        /// <summary>
        /// Versions 1.0.x signed in as the website and kept that session's cookies. The engine can take such a session over
        /// (its AdoptWebSession: one request that asks Instagram who the session belongs to), so the person does not sign in again.
        /// Tried once: if Instagram refuses it, asking again at every start would only look like an attack.
        /// </summary>
        public static async Task<bool> AdoptOldSessionAsync()
        {
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            object stored;
            if (!settings.TryGetValue("jar", out stored) || string.IsNullOrEmpty(stored as string)) return false;
            if (settings.ContainsKey("jarRefused")) { AdoptNote = "A sessão antiga não foi aceite pelo Instagram para esta versão. É preciso entrar uma vez."; return false; }

            var cookies = new System.Collections.Generic.Dictionary<string, string>();
            foreach (string pair in ((string)stored).Split('\n'))
            {
                int at = pair.IndexOf('=');
                if (at > 0) cookies[pair.Substring(0, at)] = pair.Substring(at + 1);
            }
            string sessionId, userId, mid;
            if (!cookies.TryGetValue("sessionid", out sessionId) || !cookies.TryGetValue("ds_user_id", out userId)) return false;
            cookies.TryGetValue("mid", out mid);
            object me;
            string username = settings.TryGetValue("me", out me) ? me as string : null;

            await EnsureIdentityAsync();
            InstagramSession session = new InstagramSession { Username = username, UserId = userId, Mid = mid };
            foreach (var c in cookies)
                session.Cookies.Add(new InstagramSessionCookie { Name = c.Key, Value = c.Value, Domain = ".instagram.com", Path = "/", Secure = true });
            Client.RestoreSession(session);

            InstagramLoginResult result;
            Ui.Trace("a adotar a sessao antiga");
            try { result = await Client.RetryKeptWebSessionAsync(); }
            catch (Exception ex) { AdoptNote = "Não consegui confirmar a sessão guardada (" + Rocka.Falhas.Say(ex) + "). Abre a app outra vez com rede."; return false; }

            if (result.IsSuccess && result.Session != null)
            {
                if (string.IsNullOrWhiteSpace(result.Username)) result.Username = username;
                if (string.IsNullOrWhiteSpace(result.Session.Username)) result.Session.Username = result.Username;
                await SignedInAsync(result);
                settings.Remove("jar");
                return true;
            }
            string said = result.Message ?? string.Empty;
            Ui.Trace("sessao antiga recusada: " + (said.Length > 200 ? said.Substring(0, 200) : said));
            Ig.LastLog += "adotar sessao: " + said + "\n";
            // an answer from Instagram is final; no answer at all (no network) is tried again next time
            if (said.IndexOf("HTTP ", StringComparison.Ordinal) >= 0) settings["jarRefused"] = true;
            Client.ClearCookies();
            AdoptNote = "A sessão que tinhas não foi aceite pelo Instagram para esta versão, que fala como a app de telemóvel. É preciso entrar uma vez. (" + (said.Length > 160 ? said.Substring(0, 160) : said) + ")";
            return false;
        }

        public static async Task SignedInAsync(InstagramLoginResult result)
        {
            Ui.Trace("a guardar a sessao");
            try { await InstagramSessionStore.SaveAsync(result.Session); }
            catch (Exception ex) { Ui.Trace("NAO guardou a sessao: " + ex.GetType().Name + " " + ex.Message + " 0x" + ex.HResult.ToString("X8")); throw; }
            Ui.Trace("sessao guardada");
            Username = result.Username;
            UserId = !string.IsNullOrWhiteSpace(result.UserId) ? result.UserId : (result.Session != null ? result.Session.UserId : null);
            Ready = true;
            Rocka.Passos.Session("gram", "gram.entrar", true);
            GoInteractive();
            System.Threading.Tasks.Task share = SharedSession.ExportAsync();
            Ui.Trace("a pedir o launcher");
            try { await Client.ProbeLauncherAsync(); } catch (Exception ex) { Ui.Trace("launcher: " + ex.GetType().Name + " " + ex.Message); }
            Ui.Trace("pronto");
        }

        /// <summary>Instagram said the saved session is not valid: it is deleted here, so the next start does not repeat the refused request.</summary>
        public static async Task ForgetSavedSessionAsync()
        {
            Ui.Trace("sessao recusada pelo Instagram: apagada");
            Ready = false;   // first: nothing may connect again with this session
            AoVivo.Forget();
            try { await InstagramSessionStore.DeleteAsync(); } catch (Exception) { }
            await SharedSession.DeleteAsync();
            Rocka.Passos.Session("gram", "gram.entrar", false);
            Ready = false;
            Username = null;
            UserId = null;
            try { if (Client != null) Client.ClearCookies(); } catch (Exception) { }
        }

        public static async Task SignOutAsync()
        {
            bool was = Ready;
            Ready = false;
            AoVivo.Forget();
            try { if (Client != null && was) await Client.LogoutAsync(); } catch (Exception) { }
            try { await InstagramSessionStore.DeleteAsync(); } catch (Exception) { }
            await SharedSession.DeleteAsync();
            if (Client != null) Client.Dispose();
            Client = null;
            Username = null;
            UserId = null;
            Ready = false;
            await Rocka.Passos.MarkAsync("gram", "gram.entrar", false);
            await EnsureIdentityAsync();
        }
    }
}

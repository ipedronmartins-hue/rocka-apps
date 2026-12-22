using System;
using System.Threading.Tasks;
using Insta10.ProtocolProbe.Protocol;
using Windows.Data.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;

namespace Gram
{
    /// <summary>
    /// Gram and Gram Direct are one phone to Instagram: Gram hands over its session and its whole declared device (every
    /// "probe.*" setting: device ids, the USDID signing key, the locale) through the publisher folder, encrypted for this user.
    /// Only Gram writes it; Direct only reads it, so Direct can never sign in, sign out or invent a device of its own.
    /// </summary>
    internal static class SharedSession
    {
        private const string FileName = "gram.partilha.bin";
        private const string ImportedKey = "partilha.importada";

        /// <summary>Set by Gram Direct: it reads the shared copy and never writes or deletes it.</summary>
        public static bool IsDirect;

        /// <summary>Gram: its session ended (refused or signed out), so Direct must not keep talking with it.</summary>
        public static async Task DeleteAsync()
        {
            if (IsDirect) return;
            try
            {
                StorageFile file = await Folder().TryGetItemAsync(FileName) as StorageFile;
                if (file != null) await file.DeleteAsync();
            }
            catch (Exception) { }
        }

        private static StorageFolder Folder() { return ApplicationData.Current.GetPublisherCacheFolder("resumos"); }

        /// <summary>Gram: the current session (cookies as they are now) and the device, for Direct.</summary>
        private static readonly System.Threading.SemaphoreSlim _one = new System.Threading.SemaphoreSlim(1, 1);

        public static async Task ExportAsync()
        {
            if (IsDirect) return;
            await _one.WaitAsync();   // one export at a time: they share the temporary file
            try
            {
                if (!Core.Ready || Core.Client == null || string.IsNullOrEmpty(Core.Username)) return;
                InstagramSession session = Core.Client.ExportSession(Core.Username);
                if (session == null) return;
                JsonObject settings = new JsonObject();
                foreach (var kv in ApplicationData.Current.LocalSettings.Values)
                {
                    if (!kv.Key.StartsWith("probe.", StringComparison.Ordinal) || kv.Value == null) continue;
                    JsonObject v = new JsonObject();
                    if (kv.Value is string) { v["t"] = JsonValue.CreateStringValue("s"); v["v"] = JsonValue.CreateStringValue((string)kv.Value); }
                    else if (kv.Value is bool) { v["t"] = JsonValue.CreateStringValue("b"); v["v"] = JsonValue.CreateBooleanValue((bool)kv.Value); }
                    else if (kv.Value is int) { v["t"] = JsonValue.CreateStringValue("i"); v["v"] = JsonValue.CreateNumberValue((int)kv.Value); }
                    else if (kv.Value is long) { v["t"] = JsonValue.CreateStringValue("l"); v["v"] = JsonValue.CreateNumberValue((long)kv.Value); }
                    else if (kv.Value is double) { v["t"] = JsonValue.CreateStringValue("d"); v["v"] = JsonValue.CreateNumberValue((double)kv.Value); }
                    else continue;
                    settings[kv.Key] = v;
                }
                JsonObject all = new JsonObject();
                all["saved"] = JsonValue.CreateNumberValue(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                all["session"] = JsonValue.CreateStringValue(session.ToJsonString());
                all["settings"] = settings;
                var clear = CryptographicBuffer.ConvertStringToBinary(all.Stringify(), BinaryStringEncoding.Utf8);
                var locked = await new DataProtectionProvider("LOCAL=user").ProtectAsync(clear);
                StorageFolder f = Folder();
                StorageFile tmp = await f.CreateFileAsync(FileName + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBufferAsync(tmp, locked);
                await tmp.RenameAsync(FileName, NameCollisionOption.ReplaceExisting);
            }
            catch (Exception ex) { Ui.Trace("partilha: falhou a gravar " + ex.GetType().Name); }
            finally { _one.Release(); }
        }

        /// <summary>
        /// Direct: takes Gram's device and session when Gram's copy is newer than the one taken last. Must run before the engine
        /// reads its identity. Returns the session, or null when Gram has none to give (or this phone refuses to open it).
        /// </summary>
        public static async Task<InstagramSession> ImportAsync()
        {
            try
            {
                StorageFile file = await Folder().TryGetItemAsync(FileName) as StorageFile;
                if (file == null) return null;
                var locked = await FileIO.ReadBufferAsync(file);
                var clear = await new DataProtectionProvider().UnprotectAsync(locked);
                JsonObject all = JsonObject.Parse(CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, clear));
                // without Gram's whole device the engine would quietly make a new one: then Direct does not start at all
                JsonObject given = all.GetNamedObject("settings", new JsonObject());
                foreach (string must in new[] { "probe.usdid.id", "probe.usdid.kid", "probe.usdid.key", "probe.identity.deviceGuid", "probe.identity.androidId", "probe.identity.advertisingId" })
                    if (!given.ContainsKey(must)) { Ui.Trace("partilha: falta " + must + ", nao arranco"); return null; }
                var values = ApplicationData.Current.LocalSettings.Values;
                double saved = all.GetNamedNumber("saved", 0);
                object was;
                bool newer = !values.TryGetValue(ImportedKey, out was) || !(was is double) || (double)was < saved;
                if (newer)
                {
                    foreach (var kv in all.GetNamedObject("settings", new JsonObject()))
                    {
                        JsonObject v = kv.Value.GetObject();
                        switch (v.GetNamedString("t", string.Empty))
                        {
                            case "s": values[kv.Key] = v.GetNamedString("v", string.Empty); break;
                            case "b": values[kv.Key] = v.GetNamedBoolean("v", false); break;
                            case "i": values[kv.Key] = (int)v.GetNamedNumber("v", 0); break;
                            case "l": values[kv.Key] = (long)v.GetNamedNumber("v", 0); break;
                            case "d": values[kv.Key] = v.GetNamedNumber("v", 0); break;
                        }
                    }
                    values[ImportedKey] = saved;
                    Ui.Trace("partilha: aparelho e sessao do Gram importados");
                }
                return InstagramSession.FromJsonString(all.GetNamedString("session", string.Empty));
            }
            catch (Exception ex)
            {
                Ui.Trace("partilha: nao abriu " + ex.GetType().Name + " " + ex.Message);
                return null;
            }
        }
    }
}

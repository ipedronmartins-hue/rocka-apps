using System;
using System.Collections.Generic;
using Windows.Data.Json;

namespace Insta10.ProtocolProbe.Protocol
{
    public sealed class InstagramSessionCookie
    {
        public string Name { get; set; }
        public string Value { get; set; }
        public string Domain { get; set; }
        public string Path { get; set; }
        public bool Secure { get; set; }
        public bool HttpOnly { get; set; }
        public DateTimeOffset? Expires { get; set; }

        public JsonObject ToJson()
        {
            var obj = new JsonObject();
            obj["name"] = JsonValue.CreateStringValue(Name ?? string.Empty);
            obj["value"] = JsonValue.CreateStringValue(Value ?? string.Empty);
            obj["domain"] = JsonValue.CreateStringValue(Domain ?? string.Empty);
            obj["path"] = JsonValue.CreateStringValue(Path ?? "/");
            obj["secure"] = JsonValue.CreateBooleanValue(Secure);
            obj["httpOnly"] = JsonValue.CreateBooleanValue(HttpOnly);
            if (Expires.HasValue)
                obj["expires"] = JsonValue.CreateStringValue(Expires.Value.ToString("o"));
            return obj;
        }

        public static InstagramSessionCookie FromJson(JsonObject obj)
        {
            DateTimeOffset expires;
            var expiresText = GetString(obj, "expires");
            return new InstagramSessionCookie
            {
                Name = GetString(obj, "name"),
                Value = GetString(obj, "value"),
                Domain = GetString(obj, "domain"),
                Path = GetString(obj, "path", "/"),
                Secure = GetBool(obj, "secure"),
                HttpOnly = GetBool(obj, "httpOnly"),
                Expires = DateTimeOffset.TryParse(expiresText, out expires) ? expires : (DateTimeOffset?)null
            };
        }

        private static string GetString(JsonObject obj, string key, string fallback = "")
        {
            return obj != null && obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.String
                ? obj[key].GetString()
                : fallback;
        }

        private static bool GetBool(JsonObject obj, string key)
        {
            return obj != null && obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.Boolean && obj[key].GetBoolean();
        }
    }

    public sealed class InstagramSession
    {
        public string Username { get; set; }
        public string UserId { get; set; }
        public string Authorization { get; set; }
        public string Mid { get; set; }
        public string WwwClaim { get; set; }
        public string IgURur { get; set; }
        public string AppVersion { get; set; }
        public string DeviceGuid { get; set; }
        public string PhoneId { get; set; }
        public string FamilyDeviceId { get; set; }
        public string AndroidId { get; set; }
        // Fase 5.61 — o locale/pais com que ESTA sessao nasceu. Nao e usado
        // para decidir nada: quem vale e sempre o valor resolvido pelo
        // DeviceLocale na abertura. Serve para o diagnostico conseguir mostrar
        // quando mudou, se algum relato apontar para ai.
        public string Locale { get; set; }
        public string Country { get; set; }
        public DateTimeOffset SavedAt { get; set; }
        public IList<InstagramSessionCookie> Cookies { get; set; } = new List<InstagramSessionCookie>();

        public string ToJsonString()
        {
            var obj = new JsonObject();
            Put(obj, "username", Username);
            Put(obj, "userId", UserId);
            Put(obj, "authorization", Authorization);
            Put(obj, "mid", Mid);
            Put(obj, "wwwClaim", WwwClaim);
            Put(obj, "igURur", IgURur);
            Put(obj, "appVersion", AppVersion);
            Put(obj, "deviceGuid", DeviceGuid);
            Put(obj, "phoneId", PhoneId);
            Put(obj, "familyDeviceId", FamilyDeviceId);
            Put(obj, "androidId", AndroidId);
            Put(obj, "locale", Locale);
            Put(obj, "country", Country);
            Put(obj, "savedAt", SavedAt.ToString("o"));
            var cookies = new JsonArray();
            foreach (var cookie in Cookies)
                cookies.Add(cookie.ToJson());
            obj["cookies"] = cookies;
            return obj.Stringify();
        }

        public static InstagramSession FromJsonString(string json)
        {
            JsonObject obj;
            if (string.IsNullOrWhiteSpace(json) || !JsonObject.TryParse(json, out obj)) return null;
            DateTimeOffset savedAt;
            var session = new InstagramSession
            {
                Username = Get(obj, "username"),
                UserId = Get(obj, "userId"),
                Authorization = Get(obj, "authorization"),
                Mid = Get(obj, "mid"),
                WwwClaim = Get(obj, "wwwClaim"),
                IgURur = Get(obj, "igURur"),
                AppVersion = Get(obj, "appVersion"),
                DeviceGuid = Get(obj, "deviceGuid"),
                PhoneId = Get(obj, "phoneId"),
                FamilyDeviceId = Get(obj, "familyDeviceId"),
                AndroidId = Get(obj, "androidId"),
                Locale = Get(obj, "locale"),
                Country = Get(obj, "country"),
                SavedAt = DateTimeOffset.TryParse(Get(obj, "savedAt"), out savedAt) ? savedAt : DateTimeOffset.MinValue
            };
            if (obj.ContainsKey("cookies") && obj["cookies"].ValueType == JsonValueType.Array)
            {
                foreach (var item in obj["cookies"].GetArray())
                {
                    if (item.ValueType == JsonValueType.Object)
                        session.Cookies.Add(InstagramSessionCookie.FromJson(item.GetObject()));
                }
            }
            return session;
        }

        private static void Put(JsonObject obj, string key, string value)
        {
            obj[key] = JsonValue.CreateStringValue(value ?? string.Empty);
        }

        private static string Get(JsonObject obj, string key)
        {
            return obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.String ? obj[key].GetString() : string.Empty;
        }
    }
}

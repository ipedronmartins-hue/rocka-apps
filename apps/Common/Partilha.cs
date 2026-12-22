using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace Rocka
{
    /// <summary>
    /// One post as the "Social" app shows it: which app, who, when, what, and a small picture. Read-only: no like, no reply.
    /// Each app leaves its newest posts in the shared "resumos" folder (social-app.json); Social reads them all and mixes them by time.
    /// </summary>
    public sealed class SocialPost
    {
        public string App;      // "x", "gram", "reddit", "zap"
        public string Who;      // the author's name
        public string Handle;   // @x, u/reddit, the subreddit, or the chat's name
        public string Face;     // avatar URL (may be empty)
        public string Text;
        public string Image;    // a picture URL (may be empty)
        public string Link;     // where a tap goes (an https link), may be empty
        public long Time;       // unix seconds

        private const string Folder = "resumos";

        private static StorageFolder Shared()
        {
            try { return ApplicationData.Current.GetPublisherCacheFolder(Folder); }
            catch (Exception) { return null; }
        }

        private static string Cut(string s, int max) { s = s ?? string.Empty; return s.Length > max ? s.Substring(0, max) + "…" : s; }

        /// <summary>The app's newest posts (at most 60), in place of what it left before.</summary>
        public static async Task WriteAsync(string app, IEnumerable<SocialPost> posts)
        {
            StorageFolder f = Shared();
            if (f == null || string.IsNullOrEmpty(app)) return;
            try
            {
                JsonArray a = new JsonArray();
                foreach (SocialPost p in posts)
                {
                    if (p == null || a.Count >= 60) continue;
                    JsonObject o = new JsonObject();
                    o["who"] = JsonValue.CreateStringValue(Cut(p.Who, 80));
                    o["handle"] = JsonValue.CreateStringValue(Cut(p.Handle, 80));
                    o["face"] = JsonValue.CreateStringValue(p.Face ?? string.Empty);
                    o["text"] = JsonValue.CreateStringValue(Cut(p.Text, 600));
                    o["image"] = JsonValue.CreateStringValue(p.Image ?? string.Empty);
                    o["link"] = JsonValue.CreateStringValue(p.Link ?? string.Empty);
                    o["time"] = JsonValue.CreateNumberValue(p.Time);
                    a.Add(o);
                }
                JsonObject root = new JsonObject();
                root["v"] = JsonValue.CreateNumberValue(Formatos.Social);   // the format version (docs/ecossistema.md, data rules)
                root["app"] = JsonValue.CreateStringValue(app);
                root["posts"] = a;
                StorageFile tmp = await f.CreateFileAsync("social-" + app + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, root.Stringify());
                await tmp.RenameAsync("social-" + app + ".json", NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
        }

        /// <summary>Everything every app left, newest first.</summary>
        public static async Task<List<SocialPost>> ReadAllAsync()
        {
            List<SocialPost> list = new List<SocialPost>();
            StorageFolder f = Shared();
            if (f == null) return list;
            foreach (StorageFile file in await f.GetFilesAsync())
            {
                if (!file.Name.StartsWith("social-", StringComparison.Ordinal) || !file.Name.EndsWith(".json", StringComparison.Ordinal)) continue;
                try
                {
                    JsonObject root;
                    if (!JsonObject.TryParse(await FileIO.ReadTextAsync(file), out root)) continue;
                    if (!Formatos.Readable(root, Formatos.Social)) continue;   // written by a newer app: left alone, never misread
                    string app = root.GetNamedString("app", string.Empty);
                    foreach (IJsonValue v in root.GetNamedArray("posts", new JsonArray()))
                    {
                        if (v.ValueType != JsonValueType.Object) continue;
                        JsonObject o = v.GetObject();
                        list.Add(new SocialPost
                        {
                            App = app,
                            Who = o.GetNamedString("who", string.Empty),
                            Handle = o.GetNamedString("handle", string.Empty),
                            Face = o.GetNamedString("face", string.Empty),
                            Text = o.GetNamedString("text", string.Empty),
                            Image = o.GetNamedString("image", string.Empty),
                            Link = o.GetNamedString("link", string.Empty),
                            Time = (long)o.GetNamedNumber("time", 0)
                        });
                    }
                }
                catch (Exception) { }
            }
            list.Sort((a, b) => b.Time.CompareTo(a.Time));
            return list;
        }
    }
}

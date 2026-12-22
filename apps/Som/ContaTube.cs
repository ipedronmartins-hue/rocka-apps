using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Som
{
    /// <summary>
    /// The person's own YouTube: their playlists and the music they liked, through the official YouTube Data API, with the Google account all our
    /// apps share (Common\\ContaGoogle.cs). Each list costs one unit of the project's 10 000 a day.
    /// </summary>
    internal static class ContaTube
    {
        private static readonly HttpClient Http = new HttpClient();

        private static async Task<JsonObject> GetAsync(string path, bool again = false)
        {
            string token = await Rocka.ContaGoogle.TokenAsync();
            if (token == null) throw new InvalidOperationException(Rocka.Lang.L("A entrada na Google acabou. Entra outra vez."));
            using (HttpRequestMessage ask = new HttpRequestMessage(HttpMethod.Get, new Uri("https://www.googleapis.com/youtube/v3/" + path)))
            {
                ask.Headers.Authorization = new Windows.Web.Http.Headers.HttpCredentialsHeaderValue("Bearer", token);
                using (HttpResponseMessage r = await Rocka.Prazo.Within(Http.SendRequestAsync(ask), 30))
                {
                    if (r.StatusCode == HttpStatusCode.Unauthorized && !again) { Rocka.ContaGoogle.Stale(); return await GetAsync(path, true); }
                    JsonObject o;
                    if (!JsonObject.TryParse(await r.Content.ReadAsStringAsync(), out o)) o = new JsonObject();
                    if (r.IsSuccessStatusCode) return o;
                    string why = (o.ContainsKey("error") && o["error"].ValueType == JsonValueType.Object ? o["error"].GetObject().GetNamedString("message", string.Empty) : string.Empty).ToLowerInvariant();
                    if (why.Contains("quota")) throw new InvalidOperationException(Rocka.Lang.L("O limite diário do teu projeto Google acabou. Volta amanhã."));
                    if (why.Contains("has not been used") || why.Contains("disabled")) throw new InvalidOperationException(Rocka.Lang.L("Falta ativar a YouTube Data API v3 no teu projeto Google."));
                    throw new InvalidOperationException(Rocka.Lang.L("A Google recusou o pedido.") + " (" + (int)r.StatusCode + ")");
                }
            }
        }

        private static JsonObject O(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Object ? o[k].GetObject() : null; }
        private static string S(JsonObject o, string k) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.String ? o[k].GetString() : string.Empty; }

        private static IEnumerable<JsonObject> Items(JsonObject root)
        {
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray())) if (v.ValueType == JsonValueType.Object) yield return v.GetObject();
        }

        private static Track Song(string id, JsonObject sn, string artist)
        {
            // "Name - Topic" is how YouTube calls an artist's own channel of songs
            if (artist.EndsWith(" - Topic", StringComparison.Ordinal)) artist = artist.Substring(0, artist.Length - 8);
            return new Track { Kind = Kind.YouTube, Id = id, Title = S(sn, "title"), Artist = artist, Cover = "https://i.ytimg.com/vi/" + id + "/mqdefault.jpg" };
        }

        /// <summary>The liked videos that are music, newest first (the last 50 likes are looked at).</summary>
        public static async Task<List<Track>> LikedAsync()
        {
            List<Track> list = new List<Track>();
            foreach (JsonObject v in Items(await GetAsync("videos?part=snippet&myRating=like&maxResults=50")))
            {
                JsonObject sn = O(v, "snippet");
                string id = S(v, "id");
                if (id.Length > 0 && S(sn, "categoryId") == "10") list.Add(Song(id, sn, S(sn, "channelTitle")));
            }
            return list;
        }

        /// <summary>The account's playlists: id and name.</summary>
        public static async Task<List<KeyValuePair<string, string>>> ListsAsync()
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            foreach (JsonObject v in Items(await GetAsync("playlists?part=snippet&mine=true&maxResults=50")))
            {
                string id = S(v, "id"), name = S(O(v, "snippet"), "title");
                if (id.Length > 0 && name.Length > 0) list.Add(new KeyValuePair<string, string>(id, name));
            }
            return list;
        }

        /// <summary>A playlist's songs, 200 at most.</summary>
        public static async Task<List<Track>> SongsAsync(string playlist)
        {
            List<Track> list = new List<Track>();
            string page = string.Empty;
            for (int i = 0; i < 4; i++)
            {
                JsonObject root = await GetAsync("playlistItems?part=snippet&maxResults=50&playlistId=" + Uri.EscapeDataString(playlist) + (page.Length > 0 ? "&pageToken=" + Uri.EscapeDataString(page) : string.Empty));
                foreach (JsonObject v in Items(root))
                {
                    JsonObject sn = O(v, "snippet");
                    string id = S(O(sn, "resourceId"), "videoId"), owner = S(sn, "videoOwnerChannelTitle");
                    if (id.Length > 0 && owner.Length > 0) list.Add(Song(id, sn, owner));   // no owner: the video was removed or is private
                }
                page = S(root, "nextPageToken");
                if (page.Length == 0) break;
            }
            return list;
        }
    }
}

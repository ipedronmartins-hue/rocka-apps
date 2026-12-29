using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Tubo
{
    public sealed class Playlist
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Meta { get; set; }
    }

    public sealed class Comment
    {
        public string Who;
        public string Text;
        public string Meta;
    }

    public sealed class CommentPage
    {
        public List<Comment> Comments = new List<Comment>();
        public string Next = string.Empty;
    }

    /// <summary>The account's playlists and a video's comments, both from Google's official API.</summary>
    internal static partial class Api
    {
        /// <summary>The playlists of the account, fifty at most. One unit.</summary>
        public static async Task<List<Playlist>> PlaylistsAsync()
        {
            var list = new List<Playlist>();
#if DEBUG
            list.Add(new Playlist { Id = "demo1", Name = "Para o fim de semana", Meta = "12 vídeos" });
            list.Add(new Playlist { Id = "demo2", Name = "Reparações", Meta = "4 vídeos" });
            return await Task.FromResult(list);
#else
            JsonObject root = await GetAsync("playlists?part=snippet,contentDetails&mine=true&maxResults=50");
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
            {
                JsonObject o = v.GetObject(), count = Obj(o, "contentDetails");
                double n = count != null ? count.GetNamedNumber("itemCount", 0) : 0;
                list.Add(new Playlist { Id = Str(o, "id"), Name = System.Net.WebUtility.HtmlDecode(Str(Obj(o, "snippet"), "title")), Meta = n + " " + Rocka.Lang.L(n == 1 ? "vídeo" : "vídeos") });
            }
            return list;
#endif
        }

        /// <summary>The first fifty videos of a playlist, in its order; removed and private ones are left out. One unit.</summary>
        public static async Task<List<Video>> PlaylistVideosAsync(string id)
        {
#if DEBUG
            return await Task.FromResult(Demo());
#else
            JsonObject root = await GetAsync("playlistItems?part=snippet&maxResults=50&playlistId=" + Uri.EscapeDataString(id), account: true);
            var list = new List<Video>();
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
            {
                JsonObject s = Obj(v.GetObject(), "snippet");
                string video = Str(Obj(s, "resourceId"), "videoId"), owner = Str(s, "videoOwnerChannelTitle");
                if (video.Length == 0 || owner.Length == 0) continue;
                Video item = FromSnippet(video, s);
                item.Channel = owner;   // the snippet's own channel is whoever made the list
                item.ChannelId = Str(s, "videoOwnerChannelId");
                item.When = default(DateTimeOffset);   // and its date is when the video was put in it
                list.Add(item);
            }
            return list;
#endif
        }

        /// <summary>
        /// Shorts: the newest of the followed channels, from their public feeds (no key, no quota). With few of those, a search
        /// fills the list: a hundred units with the official API, none without.
        /// </summary>
        public static async Task<List<Video>> ShortsAsync()
        {
#if DEBUG
            return await Task.FromResult(Demo());
#else
            var all = new List<Video>();
            var six = new System.Threading.SemaphoreSlim(6);
            var asks = Channels.Keys.Where(c => c.StartsWith("UC", StringComparison.Ordinal)).Take(60).Select(async c =>
            {
                await six.WaitAsync();
                try { return await Rocka.YouTubeWeb.ChannelFeedAsync(c, true); }
                catch (Exception) { return new List<Rocka.YtItem>(); }
                finally { six.Release(); }
            }).ToList();
            foreach (List<Rocka.YtItem> got in await Task.WhenAll(asks)) all.AddRange(got.Take(5).Select(Of));
            all = all.OrderByDescending(v => v.When).Take(60).ToList();
            if (all.Count >= 6) return all;
            List<Video> more;
            try
            {
                if (await OfficialAsync())
                {
                    more = new List<Video>();
                    JsonObject root = await GetAsync("search?part=snippet&type=video&videoDuration=short&maxResults=30&q=%23shorts&regionCode=" + Rocka.YouTubeWeb.Region);
                    foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
                    {
                        JsonObject o = v.GetObject();
                        Video item = FromSnippet(Str(Obj(o, "id"), "videoId"), Obj(o, "snippet"));
                        if (!string.IsNullOrEmpty(item.Id)) more.Add(item);
                    }
                }
                else more = (await WebAsync(() => Rocka.YouTubeWeb.SearchAsync("#shorts"))).Where(v => Brief(v.Length)).ToList();
            }
            catch (Exception) when (all.Count > 0) { return all; }
            all.AddRange(more.Where(v => all.All(x => x.Id != v.Id)));
            return all;
#endif
        }

        // "0:45" or "2:10": three minutes at most, as a Short
        private static bool Brief(string length)
        {
            string[] p = (length ?? string.Empty).Split(':');
            int m;
            return p.Length == 2 && int.TryParse(p[0], out m) && m < 3;
        }

        /// <summary>Twenty comments, the most relevant first. One unit.</summary>
        public static async Task<CommentPage> CommentsAsync(string videoId, string page)
        {
            var result = new CommentPage();
#if DEBUG
            result.Comments.Add(new Comment { Who = "@ana", Text = "Muito bom, obrigado!", Meta = "12 gostos" });
            result.Comments.Add(new Comment { Who = "@rui", Text = "O minuto 3 é o melhor.\nVolto a ver.", Meta = "2 gostos · 1 resposta" });
            return await Task.FromResult(result);
#else
            string ask = "commentThreads?part=snippet&maxResults=20&order=relevance&textFormat=plainText&videoId=" + Uri.EscapeDataString(videoId)
                + (string.IsNullOrEmpty(page) ? string.Empty : "&pageToken=" + Uri.EscapeDataString(page));
            JsonObject root = await GetAsync(ask);
            result.Next = Str(root, "nextPageToken");
            foreach (IJsonValue v in root.GetNamedArray("items", new JsonArray()))
            {
                JsonObject thread = Obj(v.GetObject(), "snippet"), c = Obj(Obj(thread, "topLevelComment"), "snippet");
                if (c == null) continue;
                double likes = c.GetNamedNumber("likeCount", 0), replies = thread.GetNamedNumber("totalReplyCount", 0);
                var meta = new List<string>();
                if (likes > 0) meta.Add(Count((long)likes) + " " + Rocka.Lang.L(likes == 1 ? "gosto" : "gostos"));
                if (replies > 0) meta.Add(replies + " " + Rocka.Lang.L(replies == 1 ? "resposta" : "respostas"));
                result.Comments.Add(new Comment { Who = Str(c, "authorDisplayName"), Text = Str(c, "textDisplay"), Meta = string.Join(" · ", meta) });
            }
            return result;
#endif
        }
    }
}

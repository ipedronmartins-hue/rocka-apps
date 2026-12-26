using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Insta10.ProtocolProbe.Direct;
using Insta10.ProtocolProbe.Discovery;
using Insta10.ProtocolProbe.Feed;
using Insta10.ProtocolProbe.Stories;

namespace Gram
{
    /// <summary>What a list page is asked to show.</summary>
    public sealed class ListArgs
    {
        public string Kind, UserId, Title;
    }

    // one line of a list of people, of activity or of message requests
    public sealed class Row
    {
        private ImageSource _face, _thumb;

        public string Title { get; set; }
        public string Sub { get; set; }
        public string When { get; set; }
        public string FaceUrl { get; set; }
        public string ThumbUrl { get; set; }
        /// <summary>True when the line is a request that can be accepted or refused.</summary>
        public bool Actions { get; set; }
        /// <summary>The User or the Thread the line stands for.</summary>
        public object Tag { get; set; }

        public ImageSource Face { get { return _face ?? (_face = Ui.Image(FaceUrl, 48)); } }
        public ImageSource Thumb { get { return _thumb ?? (_thumb = Ui.Image(ThumbUrl, 56)); } }
        public Visibility ThumbVisibility { get { return string.IsNullOrEmpty(ThumbUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility SubVisibility { get { return string.IsNullOrEmpty(Sub) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ActionsVisibility { get { return Actions ? Visibility.Visible : Visibility.Collapsed; } }
    }

    // The parts of the Insta10 engine that versions up to 2.0.9 left unused: activity, lists of people, saved and liked posts, reels,
    // highlights, message requests, follow requests and blocking. Nothing here talks to Instagram on its own; it all goes through the engine.
    internal static partial class Ig
    {
        public const string Activity = "activity", Followers = "followers", Following = "following", Suggested = "suggested", Pending = "pending";
        public const string Saved = "saved", Liked = "liked", Archived = "archived", Tagged = "tagged", UserReels = "userreels", Reels = "reels";

        public static bool IsGrid(string kind)
        {
            return kind == Saved || kind == Liked || kind == Archived || kind == Tagged || kind == UserReels || kind == Reels;
        }

        private static Row RowOf(User u)
        {
            return new Row { Title = u.Username, Sub = u.FullName, FaceUrl = u.Pic, Tag = u };
        }

        /// <summary>A page of lines for the kinds that are lists: activity, followers, following, suggestions and message requests.</summary>
        // Instagram writes the people in an activity line as {name|colour|bold|link|...}: only the name is kept. The usual phrases
        // come in English whatever the account's language, so the common ones are said in Portuguese.
        private static readonly string[][] ActivityWords =
        {
            new[] { " started following you.", " começou a seguir-te." },
            new[] { " liked your post.", " gostou da tua publicação." },
            new[] { " liked your photo.", " gostou da tua foto." },
            new[] { " liked your video.", " gostou do teu vídeo." },
            new[] { " liked your reel.", " gostou do teu reel." },
            new[] { " liked your story.", " gostou da tua história." },
            new[] { " liked your comment:", " gostou do teu comentário:" },
            new[] { " commented:", " comentou:" },
            new[] { " mentioned you in a comment:", " mencionou-te num comentário:" },
            new[] { " mentioned you in their story.", " mencionou-te na história." },
            new[] { " tagged you in a post.", " identificou-te numa publicação." },
            new[] { " requested to follow you.", " pediu para te seguir." },
            new[] { " and others", " e outros" },
            new[] { "Suggested thread for you by", "Sugestão do Threads, de" }
        };

        private static string CleanActivity(string text, out string firstName)
        {
            firstName = null;
            if (string.IsNullOrEmpty(text)) return text;
            string first = null;
            string clean = System.Text.RegularExpressions.Regex.Replace(text, @"\{([^|{}]+)\|[^{}]*\}", m =>
            {
                string name = m.Groups[1].Value;
                if (first == null) first = name;
                return name;
            });
            firstName = first;
            foreach (string[] w in ActivityWords) clean = clean.Replace(w[0], w[1]);
            return clean;
        }

        public static async Task<Page<Row>> RowsAsync(string kind, string userId, string next)
        {
            Page<Row> result = new Page<Row>();
            if (kind == Activity)
            {
                var page = await Off(() => Client.GetActivityInboxAsync(next == null, next));
                Check("atividade", page.StatusCode, page.IsSuccess, page.Message);
                foreach (var i in page.Items)
                {
                    if (i == null || i.IsSuggestion || (string.IsNullOrWhiteSpace(i.Text) && string.IsNullOrWhiteSpace(i.Username))) continue;
                    User who = string.IsNullOrWhiteSpace(i.ProfileId) && string.IsNullOrWhiteSpace(i.Username) ? null
                        : new User { Pk = i.ProfileId, Username = i.Username, FullName = i.FullName, Pic = i.ProfileImageUrl };
                    string firstName;
                    string text = CleanActivity(i.Text, out firstName);
                    result.Items.Add(new Row
                    {
                        Title = !string.IsNullOrWhiteSpace(i.Username) ? i.Username : (firstName ?? "Instagram"),
                        Sub = text,
                        When = Ui.Ago(i.Timestamp.ToUnixTimeSeconds()),
                        FaceUrl = i.ProfileImageUrl,
                        ThumbUrl = i.MediaThumbnailUrl,
                        Actions = i.IsFollowRequest && who != null && !string.IsNullOrWhiteSpace(who.Pk),
                        Tag = who
                    });
                }
                result.Next = string.IsNullOrWhiteSpace(page.NextMaxId) || page.NextMaxId == next ? null : page.NextMaxId;
                return result;
            }
            if (kind == Followers || kind == Following)
            {
                InstagramSocialListPage page = kind == Followers ? await Off(() => Client.GetFollowersAsync(userId, next)) : await Off(() => Client.GetFollowingAsync(userId, next));
                Check(kind == Followers ? "seguidores" : "a seguir", page.StatusCode, page.IsSuccess, page.Message);
                foreach (User u in page.Users.Select(UserOf)) if (u != null && !string.IsNullOrWhiteSpace(u.Username)) result.Items.Add(RowOf(u));
                result.Next = page.MoreAvailable && !string.IsNullOrWhiteSpace(page.NextMaxId) && page.NextMaxId != next ? page.NextMaxId : null;
                return result;
            }
            if (kind == Suggested)
            {
                IList<InstagramUserSummary> users = await Off(() => Client.GetSuggestedUsersAsync());
                Log("sugestões", 200, null);
                if (users != null) foreach (User u in users.Select(UserOf)) if (u != null && !string.IsNullOrWhiteSpace(u.Username)) result.Items.Add(RowOf(u));
                return result;
            }
            if (kind == Pending)
            {
                InstagramDirectInbox inbox = await Off(() => Client.GetDirectPendingInboxAsync(next));
                Check("pedidos de mensagem", inbox.StatusCode, inbox.IsSuccess, inbox.Message);
                foreach (InstagramDirectThread t in inbox.Threads)
                {
                    if (t == null || string.IsNullOrWhiteSpace(t.ThreadId)) continue;
                    string title = !string.IsNullOrWhiteSpace(t.Title) ? t.Title : (t.Username ?? "conversa");
                    result.Items.Add(new Row
                    {
                        Title = title,
                        Sub = t.Preview,
                        When = Ui.Ago(t.LastActivity.ToUnixTimeSeconds()),
                        FaceUrl = t.AvatarUrl,
                        Actions = true,
                        Tag = new Thread { Id = t.ThreadId, UserId = t.UserId, Title = title, Pic = t.AvatarUrl, Preview = t.Preview ?? string.Empty }
                    });
                }
                return result;
            }
            throw new IgException("Lista desconhecida: " + kind);
        }

        /// <summary>A page of posts for the kinds that are grids: saved, liked, archived, tagged, a person's reels and the reels feed.</summary>
        public static async Task<Page<Post>> GridAsync(string kind, string userId, string next)
        {
#if DEBUG
            if (Fake) { List<Post> clips = PostsOf(FakeItems()).Concat(PostsOf(FakeItems())).ToList(); foreach (Post p in clips) p.Slides[0].VideoUrl = "https://example.invalid/v.mp4"; return new Page<Post> { Items = clips, Next = null }; }
#endif
            if (kind == Reels)
            {
                InstagramReelsPage reels = await Off(() => Client.GetReelsFeedAsync(next));
                Check("reels", reels.StatusCode, reels.IsSuccess, reels.Message);
                return new Page<Post> { Items = PostsOf(reels.Items), Next = reels.MoreAvailable && reels.NextMaxId != next ? reels.NextMaxId : null };
            }
            InstagramUserMediaPage page;
            string what;
            switch (kind)
            {
                case Saved: page = await Off(() => Client.GetSavedMediaAsync(next)); what = "guardados"; break;
                case Liked: page = await Off(() => Client.ObterCurtidasAsync(next)); what = "gostos"; break;
                case Archived: page = await Off(() => Client.ObterArquivadasAsync(next)); what = "arquivo"; break;
                case Tagged: page = await Off(() => Client.GetUserTaggedAsync(userId, next)); what = "identificado"; break;
                case UserReels: page = await Off(() => Client.GetUserReelsAsync(userId, next)); what = "reels do perfil"; break;
                default: throw new IgException("Grelha desconhecida: " + kind);
            }
            Check(what, page.StatusCode, page.IsSuccess, page.Message);
            return new Page<Post> { Items = PostsOf(page.Items), Next = page.MoreAvailable && !string.IsNullOrWhiteSpace(page.NextMaxId) && page.NextMaxId != next ? page.NextMaxId : null };
        }

        /// <summary>The highlights of a profile, as stories that open in the story page.</summary>
        public static async Task<List<Story>> HighlightsAsync(string userId)
        {
            InstagramProfileHighlightsResult r = await Off(() => Client.GetProfileHighlightsAsync(userId));
            Check("destaques", r.StatusCode, r.IsSuccess, r.Message);
            List<Story> list = new List<Story>();
            foreach (InstagramProfileHighlight h in r.Items)
            {
                string id = !string.IsNullOrWhiteSpace(h.Id) ? h.Id : h.ReelId;
                if (string.IsNullOrWhiteSpace(id)) continue;
                list.Add(new Story { Id = id, HighlightId = id, Seen = true, User = new User { Username = h.DisplayTitle, Pic = h.CoverUrl } });
            }
            return list;
        }

        internal static async Task<IList<InstagramStoryItem>> HighlightItemsAsync(Story story)
        {
            InstagramStoriesPage page = await Off(() => Client.GetHighlightMediaAsync(story.HighlightId));
            Check("destaque " + story.Name, page.StatusCode, page.IsSuccess, page.Message);
            InstagramStoryTray got = page.Trays.FirstOrDefault();
            return got != null ? got.Items : null;
        }

        public static async Task DecidePendingAsync(string threadId, bool approve)
        {
            InstagramActionResultLite r = await Off(() => Client.DecidePendingThreadAsync(threadId, approve));
            Check(approve ? "aceitar pedido de mensagem" : "recusar pedido de mensagem", r.StatusCode, r.IsSuccess, r.Message);
        }

        /// <summary>
        /// Marks a conversation as read up to its newest message. A failure is only written in the trace: the conversation is on screen
        /// all the same, and the mark comes off the next time it works.
        /// </summary>
        public static async Task MarkReadAsync(string threadId, string newestItemId)
        {
#if DEBUG
            if (Ig.Fake) return;
#endif
            if (string.IsNullOrWhiteSpace(threadId) || string.IsNullOrWhiteSpace(newestItemId)) return;
            try
            {
                InstagramActionResultLite r = await Off(() => Client.MarkThreadSeenAsync(threadId, newestItemId));
                Log("marcar como lida", r.StatusCode, r.IsSuccess ? null : r.Message);
            }
            catch (Exception ex) { Ui.Trace("marcar como lida falhou: " + ex.GetType().Name + " " + ex.Message); }
        }

        /// <summary>Removes a conversation from the inbox of this account; the other person keeps theirs.</summary>
        public static async Task DeleteThreadAsync(string threadId)
        {
            InstagramActionResultLite r = await Off(() => Client.HideThreadAsync(threadId));
            Check("apagar conversa", r.StatusCode, r.IsSuccess, r.Message);
        }

        /// <summary>Silences a conversation (or not), on the account: the same on every device.</summary>
        public static async Task MuteThreadAsync(string threadId, bool mute)
        {
#if DEBUG
            if (!Ig.Fake)
#endif
            {
                InstagramActionResultLite r = await Off(() => Client.MuteThreadAsync(threadId, mute));
                Check(mute ? "silenciar conversa" : "voltar a avisar", r.StatusCode, r.IsSuccess, r.Message);
            }
            lock (_mutes) _mutes[threadId] = new KeyValuePair<DateTime, bool>(DateTime.UtcNow, mute);
            List<Thread> last = LastInbox;
            foreach (Thread t in last.Where(t => t.Id == threadId)) t.Muted = mute;
            Tell(last);   // the lock screen follows at once, not at the next look
            Action<string, bool> told = MuteChanged;
            if (told != null) told(threadId, mute);
        }

        /// <summary>The page with the conversations (one, the newest made): it draws its row, the tile and the number again.</summary>
        public static Action<string, bool> MuteChanged;

        // an inbox asked for before a change and answered after it still says the old thing
        private static readonly Dictionary<string, KeyValuePair<DateTime, bool>> _mutes = new Dictionary<string, KeyValuePair<DateTime, bool>>();
        private static void KeepMutes(List<Thread> list, DateTime asked)
        {
            KeyValuePair<DateTime, bool> m;
            lock (_mutes) foreach (Thread t in list) if (_mutes.TryGetValue(t.Id, out m) && m.Key > asked) t.Muted = m.Value;
        }

        /// <summary>A conversation opened and seen is no longer news.</summary>
        public static void Read(string threadId)
        {
            foreach (Thread t in LastInbox.Where(t => t.Id == threadId)) t.Unread = false;
        }

        /// <summary>The conversations as they were last read: a page that only has an id asks here whether it is silenced.</summary>
        public static List<Thread> LastInbox = new List<Thread>();

        /// <summary>
        /// The summary the lock screen, the Hub and Aura read: who wrote (and the start of what, which the lock hides by default). Written by
        /// Shutter and Ping alike, over the same file. A silenced conversation is not in it, nor in its count.
        /// </summary>
        public static void Tell(IList<Thread> threads)
        {
            List<Thread> loud = threads.Where(t => t.Unread && !t.Muted).ToList();
            Rocka.Resumo r = new Rocka.Resumo { App = "gram", Title = "Instagram", Count = loud.Count };
            foreach (Thread t in loud.Take(3))
            {
                r.Lines.Add(t.Title + ": " + (t.Preview ?? string.Empty));
                r.Chats.Add(t.Id); r.Names.Add(t.Title);   // the lock answers there (rocka.gram)
                r.Private.Add(string.Format(Rocka.Lingua.T("mensagem de {0}", "message from {0}"), t.Title));
            }
            Task w = r.WriteAsync();
        }

        /// <summary>A new group with these people; returns its conversation.</summary>
        public static async Task<string> CreateGroupAsync(IList<User> people, string title)
        {
            List<string> ids = people.Select(u => u.Pk).ToList();
            InstagramDirectSendResult r = await Off(() => Client.CreateGroupAsync(ids, title));
            Check("criar grupo", r.StatusCode, !string.IsNullOrEmpty(r.ThreadId), r.Message);
            return r.ThreadId;
        }

        public static async Task RespondFollowRequestAsync(string userId, bool approve)
        {
            InstagramActionResultLite r = await Off(() => Client.RespondFollowRequestAsync(userId, approve));
            Check(approve ? "aceitar seguidor" : "recusar seguidor", r.StatusCode, r.IsSuccess, r.Message);
        }

        public static async Task BlockAsync(string userId)
        {
            InstagramActionResultLite r = await Off(() => Client.BlockUserAsync(userId));
            Check("bloquear", r.StatusCode, r.IsSuccess, r.Message);
        }

        /// <summary>Publishes a photo or a video of the phone, to the profile or as a story. Returns the address of the post, when Instagram gives one.</summary>
        /// <summary>A photo from the gallery into a conversation.</summary>
        public static async Task SendPhotoAsync(string threadId, Windows.Storage.StorageFile file)
        {
            Insta10.ProtocolProbe.Imaging.ImagePreparer.PreparedImage p = await Insta10.ProtocolProbe.Imaging.ImagePreparer.PrepareAsync(file, false);
            await Deliver("enviar foto", () => Client.SendDirectPhotoAsync(threadId, p.Bytes, p.Width, p.Height));
        }

        /// <summary>A reel or post into a conversation. Returns "partilhado" when Instagram took it as the reel or post itself, and
        /// "ligação" when it took only the address as a text message (which Instagram shows as a preview of the same reel or post).</summary>
        public static async Task<string> ShareToThreadAsync(Post p, string threadId)
        {
            InstagramFeedItem raw = p.Raw as InstagramFeedItem;
            if (raw != null)
            {
                try
                {
                    InstagramDirectSendResult r = await Off(() => Client.ShareMediaToThreadAsync(raw, threadId, p.First.IsVideo));
                    if (Doubt(r)) throw Unknown("partilhar", r.StatusCode, r.Message);   // the link on top of it could be a second message
                    if (r.IsSuccess) return "partilhado";
                    LastLog += "   > partilha de media recusada: " + r.StatusCode + " " + r.Message + "\n";
                }
                catch (IgException ex) when (ex.Unsure) { throw; }
                catch (Exception ex) when (Doubt(ex)) { throw Unknown("partilhar", 0, ex.GetType().Name); }
                catch (Exception ex) { LastLog += "   > partilha de media falhou: " + ex.GetType().Name + " " + ex.Message + "\n"; }
            }
            await Deliver("enviar ligação", () => Client.SendDirectTextAsync(threadId, p.Link));
            return "ligação";
        }

        // ---- stories: reply, react, like, send to a conversation ----

        private static InstagramStoryItem StoryOf(Slide s)
        {
            InstagramStoryItem raw = s == null ? null : s.Raw as InstagramStoryItem;
            if (raw == null) throw new IgException("Esta story não dá para responder nem partilhar.");
            return raw;
        }

        /// <summary>A text reply (or one emoji, a quick reaction) to a story: it goes to the Direct conversation with its owner.</summary>
        public static async Task ReplyStoryAsync(Slide s, string ownerId, string text)
        {
            InstagramStoryItem raw = StoryOf(s);
            await Deliver("responder à story", () => Client.ReplyToStoryAsync(raw, ownerId, text));
        }

        public static async Task LikeStoryAsync(Slide s, bool like)
        {
            InstagramStoryItem raw = StoryOf(s);
            InstagramActionResult r = await Off(() => Client.SetStoryLikeAsync(raw, like));
            Check(like ? "gostar da story" : "tirar gosto da story", r.StatusCode, r.IsSuccess, r.Message);
            raw.HasLiked = like;
        }

        public static async Task ShareStoryAsync(Slide s, string threadId)
        {
            InstagramStoryItem raw = StoryOf(s);
            InstagramDirectSendResult r = await Off(() => Client.ShareStoryToThreadAsync(raw, threadId));
            Check("enviar a story", r.StatusCode, r.IsSuccess, r.Message);
        }

        /// <summary>The story's own address on instagram.com (opens it in the browser or the official app).</summary>
        public static string StoryLink(Slide s, string username)
        {
            InstagramStoryItem raw = s == null ? null : s.Raw as InstagramStoryItem;
            string pk = raw == null ? null : (!string.IsNullOrEmpty(raw.Pk) ? raw.Pk : (raw.Id ?? string.Empty).Split('_')[0]);
            return "https://www.instagram.com/stories/" + username + "/" + (string.IsNullOrEmpty(pk) ? string.Empty : pk + "/");
        }

        public static async Task<string> PublishAsync(Windows.Storage.StorageFile file, bool video, bool story, string caption, bool closeFriends, IProgress<string> step)
        {
            Insta10.ProtocolProbe.Protocol.InstagramPublishResult r;
            if (video)
            {
                if (story) throw new IgException("Vídeo em story ainda não é possível nesta app.");
                Insta10.ProtocolProbe.Imaging.VideoPreparer.PreparedVideo v;
                try { v = await Insta10.ProtocolProbe.Imaging.VideoPreparer.PrepareAsync(file); }
                catch (Insta10.ProtocolProbe.Imaging.VideoPreparer.VideoRejection ex) { throw new IgException(Friendly.Pt(Rocka.Falhas.Say(ex))); }
                Ui.Trace("publicar: video " + v.Describe());
                if (step != null) step.Report("A enviar o vídeo...");
                r = await Off(() => Client.PublishFeedVideoAsync(v.File, v.CoverBytes, v.Width, v.Height, v.DurationMs, new Insta10.ProtocolProbe.Protocol.FeedPublishOptions { Caption = caption ?? string.Empty }, step));
            }
            else
            {
                Insta10.ProtocolProbe.Imaging.ImagePreparer.PreparedImage p = await Insta10.ProtocolProbe.Imaging.ImagePreparer.PrepareAsync(file, true);
                Ui.Trace("publicar: foto " + p.Describe());
                if (!story && p.AspectRatioOutOfRange)
                    throw new IgException("O Instagram só aceita no perfil fotos entre o formato 4:5 (ao alto) e 1,91:1 (ao baixo). Recorta a foto na app Fotos e escolhe-a de novo.");
                if (step != null) step.Report("A enviar a foto...");
                r = story ? await Off(() => Client.PublishStoryPhotoAsync(p.Bytes, p.Width, p.Height, closeFriends, false))
                          : await Off(() => Client.PublishFeedPhotoAsync(p.Bytes, p.Width, p.Height, caption ?? string.Empty));
            }
            foreach (string line in r.AttemptLog) Ui.Trace("publicar: " + line);
            Check(story ? "publicar story" : "publicar", r.StatusCode, r.IsSuccess, r.Message);
            return string.IsNullOrWhiteSpace(r.MediaCode) ? null : "https://www.instagram.com/p/" + r.MediaCode + "/";
        }
    }
}

namespace Gram
{
    // "send to": the recent conversations in a menu; the reel or post goes to the one chosen, or its address is copied
    internal static class ShareSheet
    {
        public static async void Show(Post post, Windows.UI.Xaml.FrameworkElement at, Action<string> say)
        {
            if (post == null || at == null) return;
            System.Collections.Generic.List<Thread> threads = new System.Collections.Generic.List<Thread>();
            try { say("a carregar conversas..."); threads = await Ig.InboxAsync(); say(null); }
            catch (Exception ex) { say("Não consegui carregar as conversas (" + Friendly.Pt(Rocka.Falhas.Say(ex)) + "): só dá para copiar ou partilhar a ligação."); }
            Windows.UI.Xaml.Controls.MenuFlyout menu = new Windows.UI.Xaml.Controls.MenuFlyout();
            Windows.UI.Xaml.Controls.MenuFlyoutItem copy = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "copiar ligação" };
            copy.Click += (s, a) =>
            {
                Windows.ApplicationModel.DataTransfer.DataPackage package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(post.Link);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                say("Ligação copiada.");
            };
            menu.Items.Add(copy);
            Windows.UI.Xaml.Controls.MenuFlyoutItem system = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "partilhar noutra app..." };
            system.Click += (s, a) => Rocka.Share.Link("Instagram", post.Link);
            menu.Items.Add(system);
            int n = 0;
            foreach (Thread t in threads)
            {
                if (n++ >= 12) break;
                Thread target = t;
                Windows.UI.Xaml.Controls.MenuFlyoutItem item = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "enviar a " + target.Title };
                item.Click += (s, a) => Send(post, target, say);
                menu.Items.Add(item);
            }
            try { menu.ShowAt(at); } catch (Exception) { }   // the page may have gone while the inbox loaded
        }

        private static async void Send(Post post, Thread target, Action<string> say)
        {
            try
            {
                say("a enviar a " + target.Title + "...");
                string how = await Ig.ShareToThreadAsync(post, target.Id);
                say(how == "partilhado" ? "Enviado a " + target.Title + "." : "Enviado a " + target.Title + " (a ligação, que o Instagram mostra como pré-visualização).");
            }
            catch (IgException ex)
            {
                if (ex.NeedsLogin) { App.ToLogin(); return; }
                say("Não enviou. " + Rocka.Falhas.Say(ex));
            }
            catch (Exception ex) { say("Não enviou: " + Friendly.Pt(Rocka.Falhas.Say(ex))); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Xis
{
    /// <summary>One of X's lists of people, or a community: a name with posts of its own.</summary>
    public sealed class Group
    {
        public string Id, Picture, About;
        public string Name { get; set; }
        public bool Community, Private;
        public bool? Member;     // null: X did not say
        public long Members;

        public string Line
        {
            get
            {
                string n = Members == 1 ? Rocka.Lang.L("1 pessoa") : string.Format(Rocka.Lang.L("{0} pessoas"), Members == 0 ? "0" : XApi.Count(Members));
                return Private ? n + " · " + Rocka.Lang.L("privada") : n;
            }
        }
        public ImageSource Photo { get { Uri u; return !string.IsNullOrEmpty(Picture) && Uri.TryCreate(Picture, UriKind.Absolute, out u) ? new BitmapImage(u) { DecodePixelWidth = 112, DecodePixelType = DecodePixelType.Logical } : null; } }
    }

    /// <summary>An account kept on the phone besides the one in use. Nothing of its session is ever shown or logged.</summary>
    public sealed class OtherAccount
    {
        public string Key, Handle;
        public string Label { get { return Handle.Length > 0 ? "@" + Handle : Rocka.Lang.L("conta sem nome"); } }
    }

    internal static partial class XApi
    {
        // ---- lists ----

        /// <summary>The owner's lists: their own and the ones they follow, not what X suggests.</summary>
        public static async Task<List<Group>> ListsAsync()
        {
#if DEBUG
            if (Fake) return ReadLists(JsonObject.Parse("{\"data\":{\"viewer\":{\"t\":{\"instructions\":[{\"entries\":[{\"entryId\":\"list-to-follow-module-1\",\"content\":{\"items\":[" + FakeList("9", "Sugestão", 5, "Public") + "]}},{\"entryId\":\"owned-subscribed-list-module-2\",\"content\":{\"items\":[" + FakeList("1", "Fotografia", 48, "Public") + "," + FakeList("2", "Família", 7, "Private") + "," + FakeList("3", "Jornais e notícias de todo o lado", 1240, "Public") + "]}}]}]}}}}"));
#endif
            return ReadLists(await GraphAsync("ListsManagementPageTimeline", Vars("count", 100), false));
        }

        private static List<Group> ReadLists(JsonObject root)
        {
            List<Group> found = new List<Group>();
            JsonArray instructions = FindInstructions(Obj(root, "data"));
            if (instructions == null) return found;
            foreach (IJsonValue i in instructions)
            {
                JsonArray entries = i.ValueType == JsonValueType.Object ? Arr(i.GetObject(), "entries") : null;
                if (entries == null) continue;
                foreach (IJsonValue e in entries)
                    if (e.ValueType == JsonValueType.Object && !Str(e.GetObject(), "entryId").StartsWith("list-to-follow", StringComparison.Ordinal))
                        Collect(e, 0, o =>
                        {
                            string id = Str(o, "id_str");
                            if (id.Length == 0 || !o.ContainsKey("member_count") || !o.ContainsKey("mode") || found.Any(g => g.Id == id)) return;
                            found.Add(new Group { Id = id, Name = System.Net.WebUtility.HtmlDecode(Str(o, "name")), About = Str(o, "description"), Members = Num(o, "member_count"), Private = Str(o, "mode") == "Private", Member = o.ContainsKey("is_member") ? (bool?)Bool(o, "is_member") : null, Picture = BannerOf(o) });
                        });
            }
            return found;
        }

        /// <summary>The owner's own lists, each saying whether this person is in it.</summary>
        public static async Task<List<Group>> ListsWithAsync(string personId)
        {
#if DEBUG
            if (Fake) { List<Group> some = await ListsAsync(); some[0].Member = true; return some; }
#endif
            string me = await MeAsync();
            if (string.IsNullOrEmpty(me)) throw new XException(Rocka.Lang.L("Diz primeiro quem és, em \"eu\", mudar o meu @."));
            return ReadLists(await GraphAsync("ListOwnerships", Vars("userId", me, "isListMemberTargetUserId", personId, "count", 100), false));
        }

        public static async Task PutInListAsync(Group list, string personId, bool on)
        {
#if DEBUG
            if (Fake) return;
#endif
            Done(await GraphAsync(on ? "ListAddMember" : "ListRemoveMember", Vars("listId", list.Id, "userId", personId), true));
        }

        public static async Task CreateListAsync(string name, bool hidden)
        {
#if DEBUG
            if (Fake) return;
#endif
            Done(await GraphAsync("CreateList", Vars("isPrivate", hidden, "name", name, "description", string.Empty), true));
        }

        // X can answer well and still say no inside: with nothing done, its reason is the failure
        private static void Done(JsonObject r)
        {
            JsonObject data = Obj(r, "data");
            if (data != null && data.Values.Any(v => v.ValueType != JsonValueType.Null)) return;
            string why = FirstError(r);
            throw new XException(why.Length > 0 ? why : Rocka.Lang.L("O X não confirmou."));
        }

        // the owner's number, by which X asks for what is theirs: from the session, or from the name they gave
        private static async Task<string> MeAsync()
        {
            if (!string.IsNullOrEmpty(MyId)) return MyId;
            if (MyHandle.Length == 0) return null;
            try { return (await ProfileAsync(MyHandle)).Id; }
            catch (XException ex) { if (ex.NeedsLogin || ex.Offline) throw; return null; }
        }

        public static async Task<TweetPage<Tweet>> GroupPostsAsync(Group g, string cursor)
        {
#if DEBUG
            if (Fake) return FakePage("grupo");
#endif
            return ParseTimeline(g.Community
                ? await GraphAsync("CommunityTweetsTimeline", Vars("communityId", g.Id, "count", 20, "cursor", cursor, "displayLocation", "Community", "rankingMode", "Recency", "withCommunity", true), false)
                : await GraphAsync("ListLatestTweetsTimeline", Vars("listId", g.Id, "count", 20, "cursor", cursor), false));
        }

        // ---- communities ----

        /// <summary>The communities the owner is in. X asks for their number, which it does not always tell: then what its communities page brings.</summary>
        public static async Task<List<Group>> CommunitiesAsync()
        {
#if DEBUG
            if (Fake) return ReadCommunities(JsonObject.Parse("{\"data\":{\"c\":[" + FakeCommunity("1", "Windows Phone", 12400, true) + "," + FakeCommunity("2", "Astrofotografia", 830, true) + "]}}"));
#endif
            string me = await MeAsync();
            if (!string.IsNullOrEmpty(me))
                try
                {
                    List<Group> mine = ReadCommunities(await GraphAsync("CommunitiesMembershipsTimeline", Vars("userId", me, "withCommunity", true), false));
                    foreach (Group g in mine) if (g.Member == null) g.Member = true;
                    if (mine.Count > 0) return mine;
                }
                catch (XException ex) { if (ex.NeedsLogin || ex.Offline) throw; }
            return ReadCommunities(await GraphAsync("CommunitiesMainPageTimeline", Vars("count", 40, "withCommunity", true), false)).Where(g => g.Member != false).ToList();
        }

        public static async Task<List<Group>> FindCommunitiesAsync(string words)
        {
#if DEBUG
            if (Fake) return ReadCommunities(JsonObject.Parse("{\"data\":{\"c\":[" + FakeCommunity("3", "Lumia", 2100, false) + "]}}"));
#endif
            return ReadCommunities(await GraphAsync("CommunitiesSearchQuery", Vars("query", words), false, false));
        }

        /// <summary>Fills in what a community's own page says: whether the owner is in it, above all.</summary>
        public static async Task AskCommunityAsync(Group g)
        {
#if DEBUG
            if (Fake) return;
#endif
            Group full = ReadCommunities(await GraphAsync("CommunityQuery", Vars("communityId", g.Id), false)).FirstOrDefault(x => x.Id == g.Id);
            if (full == null) return;
            if (full.Member != null) g.Member = full.Member;
            if (full.Members > 0) g.Members = full.Members;
        }

        public static async Task JoinAsync(Group g, bool on)
        {
#if DEBUG
            if (Fake) { g.Member = on; return; }
#endif
            JsonObject r = await GraphAsync(on ? "JoinCommunity" : "LeaveCommunity", Vars("communityId", g.Id), true);
            Done(r);
            g.Member = on;
        }

        private static List<Group> ReadCommunities(JsonObject root)
        {
            List<Group> found = new List<Group>();
            Collect(Obj(root, "data"), 0, o =>
            {
                string id = Str(o, "rest_id"), name = Str(o, "name");
                if (id.Length == 0 || name.Length == 0 || Str(o, "__typename") != "Community" && !o.ContainsKey("member_count")) return;
                Group g = found.FirstOrDefault(x => x.Id == id);
                if (g == null) found.Add(g = new Group { Id = id, Community = true, Name = System.Net.WebUtility.HtmlDecode(name) });
                // the same community comes more than once, not always whole
                if (g.Members == 0) g.Members = Num(o, "member_count");
                if (string.IsNullOrEmpty(g.Picture)) g.Picture = BannerOf(o);
                if (string.IsNullOrEmpty(g.About)) g.About = Str(o, "description");
                string role = Str(o, "role");
                if (role.Length > 0) g.Member = role != "NonMember";
                else if (o.ContainsKey("is_member") && o.GetNamedValue("is_member").ValueType == JsonValueType.Boolean) g.Member = Bool(o, "is_member");
            });
            return found;
        }

        private static string BannerOf(JsonObject o)
        {
            foreach (string k in new[] { "custom_banner_media", "default_banner_media" })
            {
                string url = Str(Path(o, k, "media_info"), "original_img_url");
                if (url.Length > 0) return url.StartsWith("http", StringComparison.Ordinal) && !url.Contains("?") ? url + "?name=small" : url;
            }
            return null;
        }

        // every object inside, wherever X puts it this month
        private static void Collect(IJsonValue v, int depth, Action<JsonObject> each)
        {
            if (v == null || depth > 24) return;
            if (v.ValueType == JsonValueType.Array) { foreach (IJsonValue x in v.GetArray()) Collect(x, depth + 1, each); return; }
            if (v.ValueType != JsonValueType.Object) return;
            JsonObject o = v.GetObject();
            each(o);
            foreach (KeyValuePair<string, IJsonValue> kv in o) Collect(kv.Value, depth + 1, each);
        }

        // ---- a poll of one's own ----

        /// <summary>Made on its own first; the post then carries its address.</summary>
        public static async Task<string> CreatePollAsync(IList<string> answers, int minutes)
        {
            JsonObject card = Vars("twitter:card", "poll" + answers.Count + "choice_text_only", "twitter:api:api:endpoint", "1", "twitter:long:duration_minutes", minutes);
            for (int i = 0; i < answers.Count; i++) card["twitter:string:choice" + (i + 1) + "_label"] = JsonValue.CreateStringValue(answers[i]);
            JsonObject r = await FormAsync("https://caps.x.com/v2/cards/create.json", new Dictionary<string, string> { { "card_data", card.Stringify() } }, "sondagem");
            string uri = Str(r, "card_uri");
            if (uri.Length == 0) throw new XException(Rocka.Lang.L("O X não aceitou a sondagem."));
            return uri;
        }

        // ---- more than one account ----

        // The one in use is where it always was; the others wait in the vault, each as one entry: "key|handle" and its two values.
        private const string Others = "Rocka.X.outras";
        private static int _session = 1;   // grows when the account changes: an answer asked by the last one is let go

        public static List<OtherAccount> OtherAccounts()
        {
            List<OtherAccount> list = new List<OtherAccount>();
#if DEBUG
            if (Fake) { list.Add(new OtherAccount { Key = "f", Handle = "anateste" }); return list; }
#endif
            try
            {
                foreach (PasswordCredential c in new PasswordVault().FindAllByResource(Others))
                {
                    string[] p = c.UserName.Split('|');
                    list.Add(new OtherAccount { Key = c.UserName, Handle = p.Length > 1 ? p[1] : string.Empty });
                }
            }
            catch (Exception) { }   // none: the vault says so with an error
            return list;
        }

        // the one in use goes to wait with the others, with the values as X last renewed them. False when it could not be kept
        private static bool Stash()
        {
            PasswordCredential a = Stored("auth_token"), c = Stored("ct0");
            if (a == null || c == null) return true;   // nothing that would sign in again
            try
            {
                PasswordVault vault = new PasswordVault();
                string key = Guid.NewGuid().ToString("N") + "|" + MyHandle;
                vault.Add(new PasswordCredential(Others, key, a.Password + "|" + (Cookie("ct0") ?? c.Password)));
                // the same session kept before: once is enough. By the session itself, as the name is typed and may be wrong
                foreach (OtherAccount old in OtherAccounts())
                    if (old.Key != key) { string[] p = Values(old); if (p != null && p[0] == a.Password) Forget(old); }
                return true;
            }
            catch (Exception ex) { Log("contas: não ficou guardada " + ex.HResult.ToString("X")); return false; }
        }

        private static string[] Values(OtherAccount a)
        {
            try { PasswordCredential c = new PasswordVault().Retrieve(Others, a.Key); c.RetrievePassword(); string[] p = c.Password.Split('|'); return p.Length == 2 ? p : null; }
            catch (Exception) { return null; }
        }

        /// <summary>A sign-in; the account in use, if there is one, is kept (it may only have been one refusal). must: not without keeping it.</summary>
        public static void AddSession(string authToken, string ct0, bool must)
        {
            PasswordCredential now = Stored("auth_token");
            if (now != null && now.Password != authToken.Trim() && !Stash() && must) throw new XException(Rocka.Lang.L("Não consegui guardar a conta atual, por isso não a troquei."));
            if (must) Compose.DropDraft();
            SaveSession(authToken, ct0);
        }

        public static void SwitchTo(OtherAccount to)
        {
#if DEBUG
            if (Fake) return;
#endif
            string[] p = Values(to);
            if (p == null) throw new XException(Rocka.Lang.L("Essa conta já não está guardada. Junta-a outra vez."));
            if (!Stash()) throw new XException(Rocka.Lang.L("Não consegui guardar a conta atual, por isso não a troquei."));
            Compose.DropDraft();
            SaveSession(p[0], p[1]);
            if (to.Handle.Length > 0) SetMyHandle(to.Handle);
            Forget(to);   // last: a cut in the middle leaves it twice, never lost
            Log("conta trocada");
        }

        public static void Forget(OtherAccount a)
        {
            try { PasswordVault v = new PasswordVault(); v.Remove(v.Retrieve(Others, a.Key)); } catch (Exception) { }
        }

#if DEBUG
        private static string FakeList(string id, string name, int n, string mode) { return "{\"item\":{\"itemContent\":{\"list\":{\"id_str\":\"" + id + "\",\"name\":\"" + name + "\",\"member_count\":" + n + ",\"mode\":\"" + mode + "\",\"default_banner_media\":{\"media_info\":{\"original_img_url\":\"" + FakePicture(id[0]) + "\"}}}}}}"; }
        private static string FakeCommunity(string id, string name, int n, bool member) { return "{\"__typename\":\"Community\",\"rest_id\":\"" + id + "\",\"name\":\"" + name + "\",\"member_count\":" + n + ",\"role\":\"" + (member ? "Member" : "NonMember") + "\",\"default_banner_media\":{\"media_info\":{\"original_img_url\":\"" + FakePicture(id[0]) + "\"}}}"; }
#endif
    }
}

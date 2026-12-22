#if DEBUG
using System;
using System.Collections.Generic;

namespace Reddit
{
    // on the PC, with no account: invented posts, so the pages can be seen and photographed. Never in a Release build
    internal static class Fakes
    {
        private static RPost P(int n, string sub, string who, string title, string body, long score, long comments, double hours, int pic, int likes = 0)
        {
            return new RPost
            {
                Id = "demo" + n, Name = "t3_demo" + n, Sub = sub, Author = who, Title = title, SelfText = body, Score = score, Comments = comments, Likes = likes,
                Created = DateTimeOffset.UtcNow.AddHours(-hours), IsSelf = pic == 0, Domain = pic == 0 ? "self." + sub : "i.redd.it", Permalink = "/r/" + sub + "/comments/demo" + n,
                ImageUrl = pic == 0 ? null : "ms-appdata:///local/demo/" + pic + ".jpg", ImageRatio = pic == 0 ? 0 : 0.66, Url = string.Empty
            };
        }

        public static RPage<RPost> Posts(string sub)
        {
            var list = new List<RPost>
            {
                P(1, "windowsphone", "tile_fan", "Ten years later, this is still my daily phone", null, 1240, 186, 3, 1, 1),
                P(2, "hiking", "slowpath", "Three hours up, ten minutes looking. I would do it again", null, 5320, 244, 5, 2),
                P(3, "AskReddit", "early_bird", "What small habit made your days better?", "Mine is leaving the phone in another room until breakfast is over. It took a week to stop missing it, and now mornings feel twice as long.", 8800, 3100, 7, 0),
                P(4, "photography", "northlight", "Fog over the valley, first light", null, 2210, 97, 9, 3),
                P(5, "books", "margin_notes", "Which book did you finish and immediately start again?", "I just did it for the first time.", 640, 412, 11, 0)
            };
            if (!string.IsNullOrEmpty(sub)) foreach (RPost p in list) p.Sub = sub;
            return new RPage<RPost> { Items = list };
        }

        private static RComment C(int depth, string who, string body, long score, double hours, bool op = false, int likes = 0)
        {
            return new RComment { Name = "t1_" + who + depth, Author = who, Body = body, Score = score, Depth = depth, Created = DateTimeOffset.UtcNow.AddHours(-hours), IsOp = op, Likes = likes };
        }

        public static Tuple<RPost, List<RComment>> Post(string id)
        {
            RPost post = Posts(null).Items.Find(p => p.Id == id) ?? Posts(null).Items[2];
            return Tuple.Create(post, new List<RComment>
            {
                C(0, "kettle_on", "Walking to the shop instead of driving. Fifteen minutes each way, and I know my neighbours now.", 2100, 6, false, 1),
                C(1, "early_bird", "The neighbours part is underrated.", 840, 5.5, true),
                C(2, "kettle_on", "One of them lends me a ladder. Life changing.", 512, 5),
                C(0, "paperclip", "Writing down three things before bed. Not goals, just what happened.", 1500, 5),
                C(1, "margin_notes", "I started this in January and reading it back is the best part.", 330, 4),
                C(0, "northlight", "Going outside before looking at any screen.", 960, 3)
            });
        }

        public static List<RSub> Subs()
        {
            var list = new List<RSub>();
            foreach (var s in new[] { Tuple.Create("AskReddit", 47000000L), Tuple.Create("books", 25000000L), Tuple.Create("hiking", 3400000L), Tuple.Create("photography", 5100000L), Tuple.Create("windowsphone", 58000L) })
                list.Add(new RSub { Name = s.Item1, Title = s.Item1, Subscribers = s.Item2, Subscribed = true });
            return list;
        }

        public static List<RMsg> Inbox()
        {
            return new List<RMsg>
            {
                new RMsg { Name = "t1_a", Author = "slowpath", Subject = "comment reply", Body = "Go in September, there is nobody on the trail.", Created = DateTimeOffset.UtcNow.AddMinutes(-24), New = true },
                new RMsg { Name = "t1_b", Author = "tile_fan", Subject = "post reply", Body = "Which battery did you use for the replacement?", Created = DateTimeOffset.UtcNow.AddHours(-6) }
            };
        }
    }
}
#endif

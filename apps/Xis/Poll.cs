using System;
using System.Collections.Generic;
using System.Linq;

namespace Xis
{
    // A post's poll: up to four answers, the votes of each and when it closes. X shows the votes only after one's own, or when it is over.
    public sealed class Poll
    {
        public sealed class Choice { public string Label; public long Votes; }

        public string CardUri, CardName;     // what a vote is sent with
        public List<Choice> Choices = new List<Choice>();
        public int Mine;                     // 1 to 4; 0: not voted
        public bool Final;
        public DateTimeOffset Ends;
        public bool Voting;                  // a vote on its way: no second touch

        public bool Over { get { return Final || Ends.Year > 2000 && Ends <= DateTimeOffset.UtcNow; } }
        public long Total { get { return Choices.Sum(c => c.Votes); } }
        public int Percent(Choice c) { long all = Total; return all <= 0 ? 0 : (int)Math.Round(100.0 * c.Votes / all); }

        public string Foot
        {
            get
            {
                long all = Total;
                string votes = all == 1 ? Rocka.Lang.L("1 voto") : string.Format(Rocka.Lang.L("{0} votos"), all == 0 ? "0" : XApi.Count(all));
                if (Over) return votes + " · " + Rocka.Lang.L("votação terminada");
                if (Ends.Year <= 2000) return votes;
                TimeSpan d = Ends - DateTimeOffset.UtcNow;
                string left = d.TotalHours < 1 ? Math.Max(1, (int)d.TotalMinutes) + " min" : d.TotalDays < 1 ? (int)d.TotalHours + " h" : (int)d.TotalDays + " d";
                return votes + " · " + string.Format(Rocka.Lang.L("faltam {0}"), left);
            }
        }
    }
}

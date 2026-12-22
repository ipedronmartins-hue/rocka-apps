using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Cortana
{
    /// <summary>
    /// The Cortana as the brain of the set (docs/ecossistema.md 2.4, phase 4): it answers from what every app leaves in the shared
    /// folder, with no account or server of its own. "O que tenho por ler?" reads the apps' summaries; "mensagens do Pedro" finds the
    /// person across networks and what they wrote last. The answers are short sentences, to be read and to be spoken.
    /// </summary>
    internal static class Brain
    {
        internal static string NetName(string app)
        {
            switch (app) { case "zap": return "WhatsApp"; case "gram": return "Instagram"; case "x": return "X"; case "reddit": return "Reddit"; case "tubo": return "YouTube"; case "bluesky": return "Bluesky"; case "mastodon": return "Mastodon"; case "gmail": return "Gmail"; default: return app; }
        }

        public static async Task<string> UnreadAsync()
        {
            List<Rocka.Resumo> all;
            try { all = await Rocka.Resumo.ReadAllAsync(); } catch (Exception) { all = new List<Rocka.Resumo>(); }
            var waiting = all.Where(r => r.App != "cortana" && r.Count > 0).OrderByDescending(r => r.Count).ToList();
            if (waiting.Count == 0) return L.T("Não tens nada por ler. Está tudo em dia.", "Nothing unread. You're all caught up.");

            List<string> parts = waiting.Select(r => r.Count + " " + L.T("no", "on") + " " + NetName(r.App)).ToList();
            int total = waiting.Sum(r => r.Count);
            string head = total == 1 ? L.T("Tens 1 mensagem por ler: ", "You have 1 unread message: ") : L.T("Tens " + total + " por ler: ", "You have " + total + " unread: ");
            string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + L.T(" e ", " and ") + parts[parts.Count - 1];

            // who wrote, from the lines the apps left ("Ana: até já"): names only, never the words, unless there is just one
            var lines = waiting.SelectMany(r => r.Lines).Where(l => !string.IsNullOrWhiteSpace(l)).Take(3).ToList();
            string who = string.Empty;
            if (lines.Count == 1) who = " " + L.T("A última: ", "The last one: ") + lines[0] + ".";
            else if (lines.Count > 1)
            {
                var names = lines.Select(l => { int c = l.IndexOf(':'); return c > 0 ? l.Substring(0, c).Trim() : null; }).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
                if (names.Count > 0) who = " " + L.T("As últimas de ", "The latest from ") + string.Join(", ", names) + ".";
            }
            return head + list + "." + who;
        }

        /// <summary>What one person said last, and the person (to open their page), found across networks.</summary>
        public static async Task<Tuple<string, Human>> FromPersonAsync(string name)
        {
            string want = Voice.Plain(name ?? string.Empty).Trim();
            if (want.Length < 2) return Tuple.Create(L.T("De quem?", "From whom?"), (Human)null);
            List<Human> people;
            try { people = await People.JoinAsync(); } catch (Exception) { people = new List<Human>(); }
            Human found = people.FirstOrDefault(p => Voice.Plain(p.Name).Equals(want))
                ?? people.FirstOrDefault(p => Voice.Plain(p.Name).StartsWith(want + " ", StringComparison.Ordinal))
                ?? people.FirstOrDefault(p => Voice.Plain(p.Name).Contains(want));
            if (found == null) return Tuple.Create(L.T("Não encontrei “" + name + "” nas tuas pessoas.", "I couldn't find “" + name + "” among your people."), (Human)null);

            // the summaries keep "who: what" for the unread; that is the freshest thing this person said
            string first = Voice.Plain(found.Name.Split(' ')[0]);
            string said = null;
            try
            {
                foreach (Rocka.Resumo r in await Rocka.Resumo.ReadAllAsync())
                    foreach (string l in r.Lines)
                    {
                        int c = l.IndexOf(':');
                        if (c > 0 && Voice.Plain(l.Substring(0, c)).Contains(first)) { said = l.Substring(c + 1).Trim(); break; }
                    }
            }
            catch (Exception) { }
            string answer = said != null
                ? found.Name + L.T(" escreveu: ", " wrote: ") + said
                : L.T("Não há mensagens novas de ", "No new messages from ") + found.Name + L.T(". Abro a página dela.", ". Here is their page.");
            return Tuple.Create(answer, found);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rocka;

namespace Noticias
{
    /// <summary>What fetches the clubs and the news, for the page and for the home, that asks without opening the app. No interface in it.</summary>
    internal static class Renovar
    {
        internal sealed class Vindo { public Dictionary<string, List<Jogo>> Jogos; public Dictionary<string, List<Noticia>> Noticias; public bool Veio; }

        internal static async Task<Vindo> ClubesAsync(List<Clube> clubs)
        {
            Pais country = Pais.Now;
            Task<List<Jogo>>[] games = clubs.Select(c => Jogos.ClubAsync(c, Arquivo.UnpackGames(Arquivo.Kept("clube.j." + Safe(c.Name))))).ToArray();
            Task<List<Noticia>[]> news = Clubes.NewsAsync(clubs, 6);
            await Task.WhenAll(games.Cast<Task>().Concat(new Task[] { news }));
            if (country != Pais.Now) return new Vindo { Jogos = new Dictionary<string, List<Jogo>>(), Noticias = new Dictionary<string, List<Noticia>>() };   // asked for another country meanwhile: not kept
            Dictionary<string, List<Jogo>> g = new Dictionary<string, List<Jogo>>();
            Dictionary<string, List<Noticia>> n = new Dictionary<string, List<Noticia>>();
            bool came = false;
            for (int i = 0; i < clubs.Count; i++)
            {
                string key = Safe(clubs[i].Name);
                List<Jogo> gi = games[i].Result;
                List<Noticia> ni = news.Result[i];
                // what did not come keeps what was there: a missing answer is not "no matches"
                if (gi == null) gi = Arquivo.UnpackGames(Arquivo.Kept("clube.j." + key)); else { came |= gi.Count > 0 || clubs[i].Espn.Length > 0 || clubs[i].Calendars.Count > 0; Arquivo.Keep("clube.j." + key, Arquivo.PackGames(gi)); }
                if (ni.Count == 0) ni = Feeds.Unpack(Arquivo.Kept("clube.n." + key)); else { came = true; Arquivo.Keep("clube.n." + key, Feeds.Pack(ni)); }
                g[clubs[i].Name] = gi;
                n[clubs[i].Name] = ni;
            }
            if (came) Arquivo.Keep("clube", "1");
            return new Vindo { Jogos = g, Noticias = n, Veio = came };
        }

        /// <summary>The summary for the lock screen, the home and the Cortana, and the tile.</summary>
        internal static async Task PartilharAsync(List<Clube> clubs, Vindo r)
        {
            Tuple<List<string>, List<Noticia>> d = Dizer(clubs, r); await Arquivo.ShareAsync(d.Item1, d.Item2); await Arquivo.TileAsync(d.Item1, d.Item2);
        }
        private static Tuple<List<string>, List<Noticia>> Dizer(List<Clube> clubs, Vindo r) { return Tuple.Create(Arquivo.ClubLines(clubs, r.Jogos, DateTime.Now), clubs.SelectMany(c => r.Noticias[c.Name].Take(2)).OrderByDescending(x => x.Date).ToList()); }

        /// <summary>Asked by the home: null when nothing came, and then what was there stays with its own hour. The tile and the lock come after the answer.</summary>
        internal static async Task<Func<Task>> TudoAsync()
        {
            List<Clube> clubs = Clubes.All(); Pais country = Pais.Now; Tuple<List<string>, List<Noticia>> d;
            if (clubs.Count > 0) { Vindo r = await ClubesAsync(clubs); if (!r.Veio || country != Pais.Now) return null; d = Dizer(clubs, r); }
            else { List<Noticia> list = await Feeds.ReadAsync(country.News, 40); if (list.Count == 0 || country != Pais.Now) return null; Arquivo.Keep("noticias", Feeds.Pack(list)); d = Tuple.Create(new List<string>(), list); }
            await Arquivo.ShareAsync(d.Item1, d.Item2, false); return async () => { await Resumo.PokeLockAsync(); await Arquivo.TileAsync(d.Item1, d.Item2); };
        }

        internal static string Safe(string name) { return new string((name ?? string.Empty).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); }
    }
}

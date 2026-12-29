using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Rocka;
using Windows.Data.Json;
using Windows.Storage;

namespace Codigos
{
    /// <summary>What goes in Aura's backup: the accounts and the cards. The phone's stays when both have the same one.</summary>
    internal static class MinhaCopia
    {
        private static Cofre _safe;
        private static readonly object One = new object();
        public static Cofre Novo() { return new Cofre(Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "cofre"), Chaves.Ler, Chaves.Guardar); }
        /// <summary>The one of this process, for the page and for the service.</summary>
        public static Cofre Cofre { get { lock (One) return _safe ?? (_safe = Novo()); } }
        /// <summary>The page, when there is one: the lists changed under it.</summary>
        public static Action Mudou;

        /// <summary>With the PIN on: the person said, with the PIN, that the codes go in the backup.</summary>
        public static bool Entra
        {
            get { return ApplicationData.Current.LocalSettings.Values.ContainsKey("na-copia"); }
            set { if (value) ApplicationData.Current.LocalSettings.Values["na-copia"] = true; else ApplicationData.Current.LocalSettings.Values.Remove("na-copia"); }
        }

        public static CopiaApp Make()
        {
            return new CopiaApp
            {
                Name = "codigos", Secret = true,
                Closed = () => ApplicationData.Current.LocalSettings.Values.ContainsKey("fecho") && !Entra ? Textos.T("estão fechados com o PIN. Para os levar, abre os Códigos e escolhe \"entrar na cópia da Aura\" no menu.", "they are locked with the PIN. To take them, open Codes and choose \"join Aura's backup\" in the menu.") : null,
                Sections = new List<CopiaSeccao>
                {
                    new CopiaSeccao { Name = "contas", Key = o => { try { return Conta.De(o).Marca; } catch (Exception) { return null; } }, Read = async () => (await SafeAsync()).Contas.Select(c => c.Json()).ToList(),
                        Change = (put, gone) => ChangeAsync((a, k) => Put(a, put.Select(Conta.De), gone, c => c.Marca)) },
                    new CopiaSeccao { Name = "cartoes", Key = o => { try { return Cartao.De(o).Marca; } catch (Exception) { return null; } }, Read = async () => (await SafeAsync()).Cartoes.Select(c => c.Json()).ToList(),
                        Change = (put, gone) => ChangeAsync((a, k) => Put(k, put.Select(Cartao.De), gone, c => c.Marca)) }
                }
            };
        }

        private static void Put<T>(List<T> mine, IEnumerable<T> put, List<string> gone, Func<T, string> mark)
        {
            mine.RemoveAll(x => gone.Contains(mark(x)));
            foreach (T x in put) { int at = mine.FindIndex(y => mark(y) == mark(x)); if (at >= 0) mine[at] = x; else mine.Add(x); }
        }

        // a safe that does not open is an error, never "nothing to keep"
        private static async Task<Cofre> SafeAsync()
        {
            Cofre s = Cofre;
            await Task.Run(() => { lock (One) if (!_opened || s.Problema != null) { s.Abrir(); _opened = true; } });
            if (s.Problema != null) throw new CopiaErro(s.Problema);
#if DEBUG
            // tools/prova_copia.py: invented accounts go in through here, and what is there is written for it to compare
            string at = Path.Combine(ApplicationData.Current.LocalFolder.Path, "prova-contas.json");
            if (File.Exists(at)) { List<Conta> a; List<Cartao> k; Cofre.De(JsonObject.Parse(File.ReadAllText(at)), out a, out k); File.Delete(at); s.Guardar(a, k); Provar(s); }
#endif
            return s;
        }
        private static bool _opened;

#if DEBUG
        private static void Provar(Cofre s) { string to = Path.Combine(ApplicationData.Current.LocalFolder.Path, "prova-saida.json"); if (File.Exists(to)) File.WriteAllText(to, Cofre.Json(s.Contas, s.Cartoes).Stringify()); }
#endif

        private static async Task ChangeAsync(Action<List<Conta>, List<Cartao>> change)
        {
            Cofre s = await SafeAsync();
            await Task.Run(() => s.Mudar(change));
#if DEBUG
            Provar(s);
#endif
            Action m = Mudou; if (m != null) m();
        }
    }
}

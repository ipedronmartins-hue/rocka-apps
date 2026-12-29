using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Contactos
{
    /// <summary>Someone this app wrote before, as the phone has them now, and what was kept about that writing.</summary>
    public sealed class Guardado
    {
        public string Id;              // the RemoteId in the phone's list
        public Cartao Agora;           // null: taken away in People since
        public bool TemFoto;
        public string DoCartao;        // Resumo of the last card copied to them; null when nothing was kept
        public string DaFoto;          // of the last picture this app gave them
        public HashSet<string> Pecas;  // marks of every value the cards ever brought; null when nothing was kept
        public HashSet<string> Ultimas; // and of those of the last card
    }

    public enum Passo { Novo, Mudar, Igual, Repetido, NoutraConta, Apagado }

    public sealed class Linha
    {
        public Cartao Cartao;
        public Passo Passo;
        public Guardado Alvo;
        public Cartao Falta;           // for Mudar: only what is to be added or set
        public bool PoeFoto;
        public bool SoNome, SoNumero;  // only that says it is the same person: the owner decides
        public bool Fora;              // there with the same name and number in another account
    }

    public sealed class Escolhas { public bool Fotos = true, Nomes, Numeros, Outros, Apagados, SemContacto = true; }

    /// <summary>
    /// What copying a file would do, before doing it. A copy only adds: nothing is ever taken from a person already in the phone, and what
    /// was changed or taken away in People stays so, because a value already brought once is not brought again.
    /// </summary>
    public static class Plano
    {
        /// <summary>912 345 678, 00351912345678 and +351 912345678 are the same.</summary>
        public static string Numero(string s)
        {
            string d = new string(s.Where(ch => ch >= '0' && ch <= '9').ToArray());
            return d.Length > 9 ? d.Substring(d.Length - 9) : d;
        }

        public static string Nome(string s) { return string.Join(" ", s.ToLowerInvariant().Split(new[] { ' ', '\t', '\r', '\n', '\u00A0' }, StringSplitOptions.RemoveEmptyEntries)); }

        // ---- values as marks: the first letter says what it is. Only marks are kept on disk, no names nor numbers ----

        private static string M(char kind, string s) { return kind + Cartao.Marca(Encoding.UTF8.GetBytes(s)); }
        private static string MNome(Cartao c) { return M('n', Nome(c.Completo)); }
        private static string MExato(Cartao c) { return M('N', string.Join("\u0001", c.Antes, c.Nome, c.Meio, c.Apelido, c.Depois)); }
        private static string MTel(string s) { return M('t', Numero(s)); }
        private static string MMail(string s) { return M('c', s.Trim().ToLowerInvariant()); }
        private static string MMorada(Morada m) { return M('m', Nome(m.Junta.Replace('|', ' '))); }
        private static string MSite(string s) { string u = s.Trim().ToLowerInvariant(); int i = u.IndexOf("://", StringComparison.Ordinal); return M('s', (i > 0 ? u.Substring(i + 3) : u).TrimEnd('/')); }
        private static string MEmpresa(Cartao c) { return M('e', Nome(c.Empresa) + "\u0001" + Nome(c.Seccao) + "\u0001" + Nome(c.Cargo)); }
        private static string MAnos(Cartao c) { return M('b', c.Ano + "-" + c.Mes + "-" + c.Dia); }
        private static string MNota(string s) { return M('o', Nome(s)); }
        private static string MAlcunha(string s) { return M('a', Nome(s)); }
        private static bool TemEmpresa(Cartao c) { return (c.Empresa + c.Seccao + c.Cargo).Trim().Length > 0; }

        public static IEnumerable<string> Pecas(Cartao c)
        {
            yield return MNome(c); yield return MExato(c);
            foreach (Valor v in c.Telefones) yield return MTel(v.Texto);
            foreach (Valor v in c.Correios) yield return MMail(v.Texto);
            foreach (Morada m in c.Moradas) yield return MMorada(m);
            foreach (string s in c.Sites) yield return MSite(s);
            if (TemEmpresa(c)) yield return MEmpresa(c);
            if (c.Dia > 0) yield return MAnos(c);
            if (c.Nota.Length > 0) yield return MNota(c.Nota);
            if (c.Alcunha.Length > 0) yield return MAlcunha(c.Alcunha);
        }

        // what may tell who someone is: short numbers (112, 1820) are many people's
        private static IEnumerable<string> Chaves(Cartao c)
        {
            return c.Telefones.Where(t => Numero(t.Texto).Length >= 7).Select(t => MTel(t.Texto)).Concat(c.Correios.Select(m => MMail(m.Texto))).Distinct();
        }

        private static IEnumerable<string> Pares(Cartao c) { string n = MNome(c); return Chaves(c).Select(k => n + k); }

        // as they are now, and as the cards had them: a new name or number given in People does not hide who they are
        private static IEnumerable<string> Pares(Guardado g)
        {
            IEnumerable<string> now = g.Agora == null ? new string[0] : Pares(g.Agora);
            if (g.Pecas == null) return now;
            List<string> names = g.Pecas.Where(p => p[0] == 'n').ToList(), keys = g.Pecas.Where(p => p[0] == 't' || p[0] == 'c').ToList();
            if (g.Agora != null) { names.Add(MNome(g.Agora)); keys.AddRange(Chaves(g.Agora)); }
            return names.SelectMany(n => keys.Select(k => n + k)).Concat(now).Distinct();
        }

        // the name they have, and those the cards gave them
        private static IEnumerable<string> Nomes(Guardado g)
        {
            IEnumerable<string> names = g.Pecas == null ? new string[0] : g.Pecas.Where(p => p[0] == 'n');
            return (g.Agora == null ? names : names.Concat(new[] { MNome(g.Agora) })).Distinct();
        }

        // two cards of one file with the same name and a number in common are one person, unless they say otherwise
        private static bool Mesmo(Cartao a, Cartao b)
        {
            return (a.Uid.Length == 0 || b.Uid.Length == 0 || a.Uid == b.Uid) && (a.Dia == 0 || b.Dia == 0 || MAnos(a) == MAnos(b)) && (!TemEmpresa(a) || !TemEmpresa(b) || MEmpresa(a) == MEmpresa(b));
        }

        private static void Unir(Cartao a, Cartao b)
        {
            string note = a.Nota.Length > 0 && b.Nota.Length > 0 && !a.Nota.Contains(b.Nota) ? a.Nota + "\n" + b.Nota : null;
            Cartao d = Faltar(a, b, null, null, false);
            if (d != null) Somar(a, d);
            if (note != null) a.Nota = note;
            if (a.Foto == null) a.Foto = b.Foto;
            if (a.Uid.Length == 0) a.Uid = b.Uid;
        }

        /// <summary>Puts in a person what Faltar said.</summary>
        public static void Somar(Cartao c, Cartao d)
        {
            if (d.Completo.Length > 0) { c.Antes = d.Antes; c.Nome = d.Nome; c.Meio = d.Meio; c.Apelido = d.Apelido; c.Depois = d.Depois; }
            if (d.Alcunha.Length > 0) c.Alcunha = d.Alcunha;
            if (d.Nota.Length > 0) c.Nota = d.Nota;
            if (TemEmpresa(d)) { c.Empresa = d.Empresa; c.Seccao = d.Seccao; c.Cargo = d.Cargo; }
            if (d.Dia > 0) { c.Dia = d.Dia; c.Mes = d.Mes; c.Ano = d.Ano; }
            c.Telefones.AddRange(d.Telefones); c.Correios.AddRange(d.Correios); c.Moradas.AddRange(d.Moradas); c.Sites.AddRange(d.Sites);
        }

        private static int Campos(Cartao c) { return new[] { c.Antes, c.Nome, c.Meio, c.Apelido, c.Depois }.Count(s => s.Length > 0); }

        private static Dictionary<string, List<T>> Indice<T>(IEnumerable<T> all, Func<T, IEnumerable<string>> keys)
        {
            Dictionary<string, List<T>> d = new Dictionary<string, List<T>>(StringComparer.Ordinal);
            foreach (T x in all) foreach (string k in keys(x)) { List<T> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<T>(); l.Add(x); }
            return d;
        }

        private static List<T> Ver<T>(Dictionary<string, List<T>> d, string k) { List<T> l; return d.TryGetValue(k, out l) ? l : new List<T>(); }

        /// <summary>Those the phone already has in another list, with the same name and the same numbers and addresses.</summary>
        public static HashSet<Cartao> NoutroLado(List<Cartao> cards, List<Cartao> others)
        {
            var index = Indice(others, Pares);
            return new HashSet<Cartao>(cards.Where(c => { List<string> p = Pares(c).ToList(); return p.Count > 0 && p.All(k => Ver(index, k).Count > 0); }));
        }

        public static List<Linha> Fazer(List<Cartao> cards, List<Guardado> own, List<Cartao> others)
        {
            List<Linha> plan = new List<Linha>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            var inFile = new Dictionary<string, Cartao>(StringComparer.Ordinal);
            foreach (Cartao c in cards)
            {
                // the same person twice in the file (from the SIM and from the account): one, with what both say
                Cartao first = null;
                foreach (string k in Pares(c)) if (inFile.TryGetValue(k, out first)) break;
                bool twice = first != null && Mesmo(first, c);
                if (twice) Unir(first, c);
                foreach (string k in Pares(c)) if (!inFile.ContainsKey(k)) inFile[k] = twice ? first : c;
                plan.Add(new Linha { Cartao = c, Passo = twice ? Passo.Repetido : Passo.Novo });
            }
            foreach (Linha l in plan) if (l.Passo == Passo.Novo && !seen.Add(l.Cartao.Resumo())) l.Passo = Passo.Repetido;
            List<Linha> open = plan.Where(l => l.Passo == Passo.Novo).ToList();
            HashSet<Guardado> taken = new HashSet<Guardado>();
            Action<Linha, Guardado> join = (l, g) => { if (g != null) { l.Alvo = g; taken.Add(g); } };

            List<Guardado> live = own.Where(g => g.Agora != null).ToList();
            // sure ones, first among those in the phone and then among those taken away in People
            foreach (List<Guardado> side in new[] { live, own.Where(g => g.Agora == null).ToList() })
            {
                foreach (Func<Guardado, IEnumerable<string>> byThem in new Func<Guardado, IEnumerable<string>>[] { g => new[] { g.Id }, g => new[] { g.DoCartao ?? string.Empty }, g => new[] { g.Agora == null ? string.Empty : g.Agora.Resumo() }, Pares })
                {
                    var index = Indice(side, byThem);
                    index.Remove(string.Empty);
                    foreach (Linha l in open.Where(l => l.Alvo == null))
                    {
                        IEnumerable<string> keys = byThem == (Func<Guardado, IEnumerable<string>>)Pares ? Pares(l.Cartao) : l.Cartao.Uid.Length > 0 ? new[] { Id(l.Cartao), l.Cartao.Resumo() } : new[] { l.Cartao.Resumo() };
                        join(l, keys.SelectMany(k => Ver(index, k)).FirstOrDefault(g => !taken.Contains(g)));
                    }
                }
            }
            // a number in common and another name; the same name and another number: only when nobody else on either side has it, and to be asked
            var ownKey = Indice(live, g => Chaves(g.Agora));
            var fileKey = Indice(open, l => Chaves(l.Cartao));
            foreach (Linha l in open.Where(l => l.Alvo == null))
            {
                List<Guardado> who = Chaves(l.Cartao).SelectMany(k => Ver(ownKey, k)).Distinct().ToList();
                if (who.Count != 1 || taken.Contains(who[0]) || Chaves(l.Cartao).Any(k => Ver(fileKey, k).Count > 1)) continue;
                join(l, who[0]); l.SoNumero = true;
            }
            var ownName = Indice(live, Nomes);
            var goneName = Indice(own.Where(g => g.Agora == null), Nomes);
            var fileName = Indice(open, l => new[] { MNome(l.Cartao) });
            foreach (Linha l in open.Where(l => l.Alvo == null))
            {
                List<Guardado> who = Ver(ownName, MNome(l.Cartao));
                if (who.Count == 0 && !Chaves(l.Cartao).Any()) who = Ver(goneName, MNome(l.Cartao));
                if (who.Count != 1 || taken.Contains(who[0]) || Ver(fileName, MNome(l.Cartao)).Count > 1) continue;
                join(l, who[0]); l.SoNome = Chaves(l.Cartao).Any();   // a card with only the name has nothing to be wrong about
            }

            var elsewhere = Indice(others, Pares);
            foreach (Linha l in open)
            {
                List<string> pairs = Pares(l.Cartao).ToList();
                l.Fora = pairs.Count > 0 && pairs.All(k => Ver(elsewhere, k).Count > 0);
                if (l.Alvo == null) { l.Passo = l.Fora ? Passo.NoutraConta : Passo.Novo; continue; }
                if (l.Alvo.Agora == null) { l.Passo = Passo.Apagado; continue; }
                l.Falta = Faltar(l.Alvo.Agora, l.Cartao, l.Alvo.Pecas, l.Alvo.Ultimas, l.SoNumero);
                // a picture only where there is none, and not one that was taken away in People
                l.PoeFoto = l.Cartao.Foto != null && !l.Alvo.TemFoto && l.Alvo.DaFoto != l.Cartao.ResumoFoto();
                l.Passo = l.Falta != null || l.PoeFoto ? Passo.Mudar : Passo.Igual;
            }
            return plan;
        }

        /// <summary>The plan with what the owner chose. Those left out for having no number nor address are not in it.</summary>
        public static List<Linha> Escolher(List<Linha> plan, Escolhas e)
        {
            List<Linha> all = new List<Linha>();
            foreach (Linha l in plan)
            {
                Linha n = l;
                if ((l.SoNome && !e.Nomes) || (l.SoNumero && !e.Numeros)) n = new Linha { Cartao = l.Cartao, Fora = l.Fora, Passo = l.Fora ? Passo.NoutraConta : Passo.Novo };
                if (n.Passo == Passo.NoutraConta && e.Outros) n = new Linha { Cartao = l.Cartao, Passo = Passo.Novo };
                if (n.Passo == Passo.Apagado && e.Apagados) n = new Linha { Cartao = l.Cartao, Alvo = l.Alvo, Passo = Passo.Novo };
                if (n.Passo == Passo.Mudar && n.Falta == null && !e.Fotos) n = new Linha { Cartao = l.Cartao, Alvo = l.Alvo, Passo = Passo.Igual };
                if (n.Passo == Passo.Novo && !e.SemContacto && Mudo(n.Cartao)) continue;
                all.Add(n);
            }
            return all;
        }

        public static bool Mudo(Cartao c) { return c.Telefones.Count == 0 && c.Correios.Count == 0; }

        /// <summary>How the phone's list knows the person of a card with a UID.</summary>
        public static string Id(Cartao c) { return "u:" + (c.Uid.Length > 60 || c.Uid.Any(char.IsControl) ? Cartao.Marca(Encoding.UTF8.GetBytes(c.Uid)) : c.Uid); }

        /// <summary>
        /// What a card has that is new for this person: values they do not have and no card brought before. A name, a birthday, a job or a
        /// note already there only gives way when it is the one an earlier card brought. Null when there is nothing.
        /// </summary>
        public static Cartao Faltar(Cartao has, Cartao card, HashSet<string> before, HashSet<string> last, bool rename)
        {
            HashSet<string> known = before ?? new HashSet<string>(), now = new HashSet<string>(Pecas(has));
            Func<string, bool> fresh = m => !known.Contains(m) && !now.Contains(m);
            // against the last card only: a birthday put right on the other phone goes back to what it was
            HashSet<string> latest = last ?? known;
            Func<bool, string, string, bool> set = (empty, theirs, ours) => !latest.Contains(ours) && !now.Contains(ours) && (empty || known.Contains(theirs));
            // "João Lopes" all in the first name does not undo João + Lopes
            bool poorer = MNome(card) == MNome(has) && Campos(card) < Campos(has);
            Cartao d = new Cartao();
            bool any = false;
            if (!poorer && (rename ? MExato(card) != MExato(has) : set(false, MExato(has), MExato(card)))) { any = true; d.Antes = card.Antes; d.Nome = card.Nome; d.Meio = card.Meio; d.Apelido = card.Apelido; d.Depois = card.Depois; }
            if (card.Alcunha.Length > 0 && set(has.Alcunha.Length == 0, MAlcunha(has.Alcunha), MAlcunha(card.Alcunha))) { any = true; d.Alcunha = card.Alcunha; }
            if (TemEmpresa(card) && set(!TemEmpresa(has), MEmpresa(has), MEmpresa(card))) { any = true; d.Empresa = card.Empresa; d.Seccao = card.Seccao; d.Cargo = card.Cargo; }
            if (card.Dia > 0 && set(has.Dia == 0, MAnos(has), MAnos(card))) { any = true; d.Ano = card.Ano; d.Mes = card.Mes; d.Dia = card.Dia; }
            if (card.Nota.Length > 0 && set(has.Nota.Length == 0, MNota(has.Nota), MNota(card.Nota))) { any = true; d.Nota = card.Nota; }
            foreach (Valor v in card.Telefones) if (fresh(MTel(v.Texto))) { now.Add(MTel(v.Texto)); d.Telefones.Add(v); any = true; }
            foreach (Valor v in card.Correios) if (fresh(MMail(v.Texto))) { now.Add(MMail(v.Texto)); d.Correios.Add(v); any = true; }
            foreach (Morada m in card.Moradas) if (fresh(MMorada(m))) { now.Add(MMorada(m)); d.Moradas.Add(m); any = true; }
            foreach (string s in card.Sites) if (fresh(MSite(s))) { now.Add(MSite(s)); d.Sites.Add(s); any = true; }
            return any ? d : null;
        }
    }
}

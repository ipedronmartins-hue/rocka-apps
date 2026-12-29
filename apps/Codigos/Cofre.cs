using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Rocka;
using Windows.Data.Json;

namespace Codigos
{
    /// <summary>
    /// The accounts and the cards, in one sealed file. Its key is in Windows' vault under a name of its own, written at the start of the file. A key is only made
    /// when there is no file at all: anything else that does not open stops the app from writing, so that nothing is lost over a passing fault.
    /// </summary>
    public sealed class Cofre
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("RKCOFRE1");
        private readonly string _now, _before, _new;
        private readonly Func<string, byte[]> _key;
        private readonly Action<string, byte[]> _keep;
        private byte[] _id, _k;
        private readonly object _one = new object();

        public List<Conta> Contas = new List<Conta>();
        public List<Cartao> Cartoes = new List<Cartao>();
        /// <summary>Why it cannot be used; null when all is well.</summary>
        public string Problema;
        /// <summary>What was opened is the one before the last change.</summary>
        public bool Antigo;
        /// <summary>The vault or the disk did not answer: the file may be perfectly good, and nothing may take its place.</summary>
        public bool Passageiro;
        private sealed class Surdo : Exception { public Surdo(string why) : base(why) { } }
        private static string Marca() { return "." + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"); }

        /// <param name="key">The key of this name; null when there is none. Throws when it could not look.</param>
        public Cofre(string folder, Func<string, byte[]> key, Action<string, byte[]> keep)
        {
            Directory.CreateDirectory(folder);
            _now = Path.Combine(folder, "cofre.bin"); _before = Path.Combine(folder, "cofre.antes"); _new = Path.Combine(folder, "cofre.novo");
            _key = key; _keep = keep;
        }

        public void Abrir()
        {
            lock (_one)
            {
                Problema = null; Antigo = Passageiro = false;
                string[] there = new[] { _now, _new, _before }.Where(File.Exists).ToArray();
                if (there.Length == 0) return;   // the first time
                string why = null;
                foreach (string f in there)
                {
                    try
                    {
                        byte[] all; try { all = File.ReadAllBytes(f); } catch (Exception) { throw new Surdo(Textos.T("Não consegui ler o ficheiro.", "I could not read the file.")); }
                        Ler(all); Antigo = f == _before && there.Length > 1;
                        // it stopped between two moves: the newest takes its place now, before anything else is written over it
                        if (f == _new) try { if (File.Exists(_now)) File.Move(_now, _now + Marca()); File.Move(_new, _now); } catch (Exception) { }
                        return;
                    }
                    catch (Surdo ex) { why = ex.Message; Passageiro = true; break; }   // never an older one because of a passing fault
                    catch (Exception ex) { why = why ?? (ex is Aviso ? ex.Message : Textos.T("Não consegui ler o ficheiro.", "I could not read the file.")); }
                }
                _id = _k = null;
                Problema = why + " " + Textos.T("Não mudei nada. Fecha a app e abre outra vez; se continuar, podes repor uma cópia.", "I changed nothing. Close the app and open it again; if it goes on, you can restore a copy.");
            }
        }

        private void Ler(byte[] all)
        {
            if (all.Length < Magic.Length + 16 + CopiaCifra.Extra || !all.Take(Magic.Length).SequenceEqual(Magic)) throw new Aviso("O ficheiro das contas está estragado.", "The accounts file is damaged.");
            byte[] id = all.Skip(Magic.Length).Take(16).ToArray();
            byte[] k; try { k = _key(Nome(id)); } catch (Exception ex) { throw new Surdo(ex.Message); }
            if (k == null || k.Length != 32) throw new Aviso("A chave das contas não está no cofre do telemóvel.", "The key of the accounts is not in the phone's vault.");
            byte[] plain = CopiaCifra.Open(k, all.Skip(Magic.Length + 16).ToArray(), Nome(id));
            JsonObject o;
            if (plain == null || !JsonObject.TryParse(Encoding.UTF8.GetString(plain), out o)) throw new Aviso("O ficheiro das contas está estragado.", "The accounts file is damaged.");
            List<Conta> a; List<Cartao> c; De(o, out a, out c);
            Contas = a; Cartoes = c; _id = id; _k = k;
        }

        private static string Nome(byte[] id) { return "cofre-" + string.Concat(id.Select(b => b.ToString("x2"))); }

        public static JsonObject Json(IEnumerable<Conta> accounts, IEnumerable<Cartao> cards)
        {
            JsonObject o = new JsonObject(); JsonArray a = new JsonArray(), c = new JsonArray();
            foreach (Conta x in accounts) a.Add(x.Json());
            foreach (Cartao x in cards) c.Add(x.Json());
            o["v"] = JsonValue.CreateNumberValue(1); o["contas"] = a; o["cartoes"] = c;
            return o;
        }
        public static void De(JsonObject o, out List<Conta> accounts, out List<Cartao> cards)
        {
            if (o.GetNamedNumber("v", 0) != 1) throw new Aviso("Isto foi feito por uma versão mais nova desta app. Atualiza-a primeiro.", "This was made by a newer version of this app. Update it first.");
            accounts = o.GetNamedArray("contas").Select(v => Conta.De(v.GetObject())).ToList();
            cards = o.GetNamedArray("cartoes").Select(v => Cartao.De(v.GetObject())).ToList();
        }

        /// <summary>Changes the lists as they are at this moment, and writes them: the page and the backup's service may both be at it.</summary>
        public void Mudar(Action<List<Conta>, List<Cartao>> change)
        {
            lock (_one) { List<Conta> a = Contas.ToList(); List<Cartao> c = Cartoes.ToList(); change(a, c); Guardar(a, c); }
        }

        // a card renamed here and brought back by a copy under its old name would have the same id: deleting one would delete the two
        private static void Unicos(List<Conta> accounts, List<Cartao> cards)
        {
            HashSet<string> seen = new HashSet<string>();
            foreach (Conta x in accounts) if (string.IsNullOrEmpty(x.Id) || !seen.Add(x.Id)) seen.Add(x.Id = Guid.NewGuid().ToString("N"));
            seen.Clear();
            foreach (Cartao x in cards) if (string.IsNullOrEmpty(x.Id) || !seen.Add(x.Id)) seen.Add(x.Id = Guid.NewGuid().ToString("N"));
        }

        /// <summary>Writes both lists. They only become the lists of the app once they are on the disk and open again.</summary>
        public void Guardar(List<Conta> accounts, List<Cartao> cards)
        {
            lock (_one)
            {
                if (Problema != null) throw new Aviso(Problema, Problema);
                if (_k == null)
                {
                    byte[] id = CopiaCifra.Random(16), k = CopiaCifra.Random(32);
                    _keep(Nome(id), k);
                    byte[] back = _key(Nome(id));
                    if (back == null || !back.SequenceEqual(k)) throw new Aviso("O cofre do telemóvel não guardou a chave. Nada foi guardado.", "The phone's vault did not keep the key. Nothing was saved.");
                    _id = id; _k = k;
                }
                Unicos(accounts, cards);
                byte[] plain = Encoding.UTF8.GetBytes(Json(accounts, cards).Stringify());
                byte[] all = Magic.Concat(_id).Concat(CopiaCifra.Seal(_k, plain, Nome(_id))).ToArray();
                using (FileStream f = new FileStream(_new, FileMode.Create, FileAccess.Write)) { f.Write(all, 0, all.Length); f.Flush(true); }
                byte[] read = CopiaCifra.Open(_k, File.ReadAllBytes(_new).Skip(Magic.Length + 16).ToArray(), Nome(_id));
                if (read == null || !read.SequenceEqual(plain)) throw new Aviso("O telemóvel não guardou bem. Fica como estava.", "The phone did not save it well. It stays as it was.");
                // whatever stops between these lines leaves at least one whole file, and Abrir looks at the three
                if (File.Exists(_now)) { if (!Antigo && File.Exists(_before)) File.Delete(_before); if (Antigo) File.Move(_now, _now + Marca()); else File.Move(_now, _before); }
                File.Move(_new, _now);
                Antigo = false; Contas = accounts; Cartoes = cards;
            }
        }

        /// <summary>Starts again with these, when what is there does not open. The files are renamed, never deleted, and come back to their names if the new one cannot be written.</summary>
        public void Recomecar(List<Conta> accounts, List<Cartao> cards)
        {
            lock (_one)
            {
                if (Problema == null || Passageiro) throw new Aviso("O cofre do telemóvel não respondeu. Fecha a app e tenta outra vez.", "The phone's vault did not answer. Close the app and try again.");
                string stamp = Marca(), was = Problema; List<string> moved = new List<string>();
                try
                {
                    foreach (string f in new[] { _now, _new, _before }.Where(File.Exists)) { File.Move(f, f + stamp); moved.Add(f); }
                    Problema = null; _id = _k = null;
                    Guardar(accounts, cards);
                }
                catch (Exception)
                {
                    foreach (string f in moved) try { if (File.Exists(f)) File.Delete(f); File.Move(f + stamp, f); } catch (Exception) { }
                    Problema = was; throw;
                }
            }
        }

        // ---- the copy, closed with a password ----

        public static byte[] Copia(string password, IEnumerable<Conta> accounts, IEnumerable<Cartao> cards)
        {
            JsonObject index = new JsonObject();
            index["codigos"] = Json(accounts, cards);
            MemoryStream to = new MemoryStream();
            CopiaFicheiro.Write(to, password, CopiaFicheiro.LeastTurns, CopiaCifra.Random(32), index, new List<CopiaParte>(), null);
            byte[] all = to.ToArray();
            List<Conta> a; List<Cartao> c; Repor(all, password, out a, out c);   // opens it again, as whoever needs it will
            return all;
        }

        public static void Repor(byte[] file, string password, out List<Conta> accounts, out List<Cartao> cards)
        {
            CopiaFicheiro f = CopiaFicheiro.Read(new MemoryStream(file), password); IJsonValue v;
            if (!f.Index.TryGetValue("codigos", out v)) throw new Aviso("Esta cópia é de outra app.", "This copy is of another app.");
            De(v.GetObject(), out accounts, out cards);
        }

        /// <summary>What is already here stays as it is; the rest is added. Returns how many are new.</summary>
        public static int Juntar<T>(List<T> mine, IEnumerable<T> theirs, Func<T, string> mark)
        {
            HashSet<string> seen = new HashSet<string>(mine.Select(mark)); int n = 0;
            foreach (T x in theirs) if (seen.Add(mark(x))) { mine.Add(x); n++; }
            return n;
        }
    }
}

#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Cofre
{
    /// <summary>An invented vault for the pictures, and the app's own road tried from end to end.</summary>
    internal static class Provas
    {
        public static async Task<StorageFile> FazerAsync()
        {
            StorageFile f = await ApplicationData.Current.LocalFolder.CreateFileAsync("Pessoal.kdbx", CreationCollisionOption.ReplaceExisting); Kdbx k = Kdbx.Novo("Pessoal", Kdbx.Chave("prova", null), "Lixo", 1024, null, CancellationToken.None);
            XElement a = k.NovoGrupo(k.Raiz, "Compras"), b = k.NovoGrupo(k.Raiz, "Trabalho"); Action<XElement, string, string, string> put = (g, t, u, s) => k.Nova(g, new Dictionary<string, string> { { "Title", t }, { "UserName", u }, { "Password", "Inventada-123" }, { "URL", s }, { "Notes", t == "Biblioteca" ? "Cartão 000 111\nRenovar em março" : "" }, { "otp", t == "Biblioteca" ? "otpauth://totp/x?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ" : "" } });
            put(k.Raiz, "Biblioteca", "rita@exemplo.pt", "https://biblioteca.exemplo.pt"); put(k.Raiz, "Clube de xadrez", "rita", "xadrez.exemplo.pt"); put(k.Raiz, "Wi-Fi de casa", "", ""); put(a, "Livraria", "rita@exemplo.pt", "livros.exemplo.pt"); put(b, "Portal", "r.silva", "portal.exemplo.pt"); k.Mudar(k.Raiz.Elements("Entry").First(), new Dictionary<string, string> { { "Password", "Inventada-456" } }); await FileIO.WriteBytesAsync(f, k.Gravar()); return f;
        }

        /// <summary>With a file real.txt the app makes, changes, breaks and restores a vault through the same code as the screens.</summary>
        public static async Task<bool> RealAsync()
        {
            string at = ApplicationData.Current.LocalFolder.Path, ask = Path.Combine(at, "real.txt"); if (!File.Exists(ask)) return false; File.Delete(ask); StringBuilder o = new StringBuilder(); IProgress<double> none = new Progress<double>();
            Func<string, Func<Task<object>>, Task> run = async (n, f) => { var w = System.Diagnostics.Stopwatch.StartNew(); try { o.Append(n + ": " + await f()); } catch (Exception ex) { o.Append(n + " ERRO " + ex); } o.Append(" (" + w.ElapsedMilliseconds + " ms)\n"); };
            StorageFile v = await ApplicationData.Current.LocalFolder.CreateFileAsync("real.kdbx", CreationCollisionOption.ReplaceExisting); string t = "real" + DateTime.UtcNow.Ticks, id = null;
            await run("criar 32 MB", async () => { await Sessao.CriarAsync(v, t, "Real", "uma frase", none, CancellationToken.None); return Sessao.K.Nome; });
            await run("nova", async () => { bool ok = await Sessao.MudarAsync(k => { id = Kdbx.Texto(k.Nova(k.Raiz, new Dictionary<string, string> { { "Title", "Um" }, { "Password", "segredo" } }), "UUID"); return true; }); return ok; });
            await run("mudar", async () => await Sessao.MudarAsync(k => k.Mudar(k.PorId(id), new Dictionary<string, string> { { "Password", "outro" } })));
            await run("rascunho", async () => { Sessao.Rascunho(Sessao.Draft, new[] { "a", "ção", "", "", "", "", "\n" }); await Task.Yield(); return string.Join("|", Sessao.Rascunho()).Replace("\n", "N"); }); Sessao.Rascunho(Sessao.Draft, null);
            await run("abrir", async () => { Sessao.Fechar(); await Sessao.AbrirAsync(v, t, "uma frase", null, none, CancellationToken.None); XElement x = Sessao.K.PorId(id); return Kdbx.Campo(x, "Password") + " h" + x.Descendants("Entry").Count(); });
            await run("senha errada", async () => { try { await Sessao.AbrirAsync(v, t, "errada", null, none, CancellationToken.None); return "abriu"; } catch (Recusa r) { return r.Que; } });
            await run("estragado e reposto", async () => { byte[] all = await Sessao.LerAsync(v); await FileIO.WriteBytesAsync(v, all.Take(all.Length / 2).ToArray()); string s; try { await Sessao.AbrirAsync(v, t, "uma frase", null, none, CancellationToken.None); s = "abriu"; } catch (Recusa r) { s = r.Que.ToString(); } List<string> c = Sessao.Copias(t); await Sessao.ReporAsync(v, t, c[0]); await Sessao.AbrirAsync(v, t, "uma frase", null, none, CancellationToken.None); return s + ", " + c.Count + " copias, " + Kdbx.Campo(Sessao.K.PorId(id), "Password") + ", a meio " + Sessao.AMeio(t); });
            await run("repor a mais antiga", async () => { for (int i = 0; i < 6; i++) { int n = i; await Sessao.MudarAsync(k => k.Mudar(k.PorId(id), new Dictionary<string, string> { { "Password", "v" + n } })); } string old = Sessao.Copias(t).Last(x => Path.GetFileName(x)[0] == 'g'); await Sessao.ReporAsync(v, t, old); bool kept = File.Exists(old); await Sessao.AbrirAsync(v, t, "uma frase", null, none, CancellationToken.None); return Kdbx.Campo(Sessao.K.PorId(id), "Password") + ", a copia ficou " + kept; });
            await run("fechar a meio de gravar", async () => { Task<bool> save = Sessao.MudarAsync(k => k.Mudar(k.PorId(id), new Dictionary<string, string> { { "Password", "a meio" } })); Sessao.Fechar(); await Sessao.AbrirAsync(v, t, "uma frase", null, none, CancellationToken.None); return await save + " " + Kdbx.Campo(Sessao.K.PorId(id), "Password") + " e outra " + await Sessao.MudarAsync(k => k.Mudar(k.PorId(id), new Dictionary<string, string> { { "Password", "depois" } })); });
            await run("duas seguidas", async () => { Task<bool> one = Sessao.MudarAsync(k => k.Mudar(k.PorId(id), new Dictionary<string, string> { { "Password", "um" } })), two = Sessao.MudarAsync(k => k.Mudar(k.PorId(id), new Dictionary<string, string> { { "UserName", "dois" } })); bool a = await one, b = await two; await Sessao.AbrirAsync(v, t, "uma frase", null, none, CancellationToken.None); XElement x = Sessao.K.PorId(id); return a + " " + b + " " + Kdbx.Campo(x, "Password") + " " + Kdbx.Campo(x, "UserName"); });
            await run("copias iguais", async () => { int n = Sessao.Copias(t).Count; for (int i = 0; i < 3; i++) await Sessao.ReporAsync(v, t, Sessao.Copias(t)[0]); return n + " -> " + Sessao.Copias(t).Count; });
            await run("criar por cima", async () => { try { await Sessao.CriarAsync(v, t, "x", "outra frase", none, CancellationToken.None); return "ESCREVEU"; } catch (IOException) { return "recusou"; } });
            string from = Path.Combine(at, "defora"); if (Directory.Exists(from)) foreach (string f in Directory.GetFiles(from)) await run(Path.GetFileName(f), async () => { byte[] b = File.ReadAllBytes(f); return await Task.Run(() => { Kdbx k = Kdbx.Abrir(b, Kdbx.Chave("Pálavra 1", null), Sessao.Memoria, null, CancellationToken.None); string s = string.Join("|", k.Raiz.Elements("Entry").Select(x => Kdbx.Campo(x, "Password") + ":" + k.Anexos(x).Count)); string w; try { Kdbx.Abrir(b, Kdbx.Chave("x", null), Sessao.Memoria, null, CancellationToken.None); w = "abriu"; } catch (Recusa r) { w = r.Que.ToString(); } if (!k.SoLer) s += " grava " + k.Gravar().Length; return (object)(s + " errada: " + w); }); });
            await run("codigo", () => Task.FromResult<object>(string.Join(" ", new[] { "SHA1", "SHA256", "SHA512" }.Select(h => Codigo.De(x => x == "otp" ? "otpauth://totp/x?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&digits=8&algorithm=" + h : "").Agora(59)))));
            await run("memoria", () => Task.FromResult<object>(Sessao.Memoria / 1048576 + " MB")); Sessao.Fechar(); File.WriteAllText(Path.Combine(at, "real-out.txt"), o.ToString()); return true;
        }
    }
}
#endif

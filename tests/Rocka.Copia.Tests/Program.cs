using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Windows.Data.Json;
using Rocka;

// The backup's file and joining, on the PC, with Windows' own encryption (apps\Common\CopiaCifra.cs is the very file the apps use).
// Run: python tests\Rocka.Copia.Tests\run.py
namespace Rocka
{
    // the only thing the code takes from Falhas.cs
    internal static class Falhas { public static string T(string pt, string en) { return pt; } }
}

internal static class Program
{
    private static int _ok, _bad;

    private static void Check(string what, bool good)
    {
        if (good) _ok++; else { _bad++; Console.WriteLine("FALHOU: " + what); }
    }

    // null when it went well, else "senha", "copia" or the name of an exception nobody should see
    private static string Try(Action act)
    {
        try { act(); return null; }
        catch (CopiaErro ex) { return ex.Password ? "senha" : "copia"; }
        catch (Exception ex) { return ex.GetType().Name + " " + ex.Message; }
    }

    private const string Pass = "três gatos à janela";
    private static readonly byte[] Master = CopiaCifra.Random(32);
    private static readonly Dictionary<string, byte[]> Plain = new Dictionary<string, byte[]>();

    private static byte[] SealPart(string app, string file, byte[] plain)
    {
        MemoryStream to = new MemoryStream();
        CopiaCifra.SealStream(CopiaCifra.KeyFor(Master, app), new MemoryStream(plain), plain.Length, to, app, file);
        Check("tamanho cifrado previsto de " + file, to.Length == CopiaCifra.SealedSize(plain.Length));
        return to.ToArray();
    }

    private static byte[] Make(IList<Tuple<string, string, byte[]>> parts)
    {
        MemoryStream to = new MemoryStream();
        JsonObject index = new JsonObject();
        index["quando"] = JsonValue.CreateStringValue("2026-12-22");
        CopiaFicheiro.Write(to, Pass, CopiaFicheiro.LeastTurns, Master, index, parts.Select(p => new CopiaParte { App = p.Item1, File = p.Item2, Size = p.Item3.Length }).ToList(),
            p => new MemoryStream(parts.First(x => x.Item1 == p.App && x.Item2 == p.File).Item3));
        return to.ToArray();
    }

    private static string OpenAll(byte[] file, string pass = Pass)
    {
        return Try(() => CopiaFicheiro.Read(new MemoryStream(file), pass).VerifyAll());
    }

    private static JsonObject O(string json) { return JsonObject.Parse(json); }

    private static int Main()
    {
        Vectors();
        Files();
        Joining();
        Console.WriteLine(_ok + " ok, " + _bad + " falhas");
        return _bad == 0 ? 0 : 1;
    }

    private static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

    private static void Vectors()
    {
        // PBKDF2-HMAC-SHA256, checked against .NET's own
        byte[] salt = Encoding.ASCII.GetBytes("0123456789abcdef");
        using (var kdf = new System.Security.Cryptography.Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(Pass), salt, 1000, System.Security.Cryptography.HashAlgorithmName.SHA256))
            Check("pbkdf2 igual ao do .NET", Hex(kdf.GetBytes(32)) == Hex(CopiaCifra.FromPassword(Pass, salt, 1000)));
        using (var mac = new System.Security.Cryptography.HMACSHA256(Master))
            Check("chave de app igual ao HMAC do .NET", Hex(mac.ComputeHash(Encoding.UTF8.GetBytes("rocka-copia-1|notas"))) == Hex(CopiaCifra.KeyFor(Master, "notas")));
        Check("chaves diferentes por app", Hex(CopiaCifra.KeyFor(Master, "notas")) != Hex(CopiaCifra.KeyFor(Master, "metro")));
        Check("letra composta e decomposta dão a mesma chave", Hex(CopiaCifra.FromPassword("ma\u00e7\u00e3", salt, 1000)) == Hex(CopiaCifra.FromPassword("mac\u0327a\u0303", salt, 1000)));
        byte[] one = CopiaCifra.Seal(Master, new byte[5], "x"), two = CopiaCifra.Seal(Master, new byte[5], "x");
        Check("nunca o mesmo número duas vezes", Hex(one.Take(12).ToArray()) != Hex(two.Take(12).ToArray()));
        Check("outro contexto não abre", CopiaCifra.Open(Master, one, "y") == null);
    }

    private static void Files()
    {
        Random r = new Random(7);
        Func<int, byte[]> bytes = n => { byte[] b = new byte[n]; r.NextBytes(b); return b; };
        byte[] small = Encoding.UTF8.GetBytes("{\"v\":1,\"notas\":[\"olá\"]}"), photo = bytes(2 * CopiaCifra.Block + 777), exact = bytes(CopiaCifra.Block);
        var parts = new List<Tuple<string, string, byte[]>>
        {
            Tuple.Create("notas", "dados", SealPart("notas", "dados", small)),
            Tuple.Create("notas", "a.jpg", SealPart("notas", "a.jpg", photo)),
            Tuple.Create("notas", "vazio", SealPart("notas", "vazio", new byte[0])),
            Tuple.Create("metro", "dados", SealPart("metro", "dados", exact)),
        };
        byte[] file = Make(parts);
        Check("abre e verifica", OpenAll(file) == null);
        // round trip: what comes out is what went in
        CopiaFicheiro c = CopiaFicheiro.Read(new MemoryStream(file), Pass);
        Check("índice volta", c.Index.GetNamedString("quando") == "2026-12-22" && c.Parts.Count == 4);
        byte[][] want = { small, photo, new byte[0], exact };
        for (int i = 0; i < 4; i++)
        {
            MemoryStream s = new MemoryStream(), plain = new MemoryStream();
            c.Extract(c.Parts[i], s);
            s.Position = 0;
            CopiaCifra.OpenStream(CopiaCifra.KeyFor(c.Master, c.Parts[i].App), s, s.Length, plain, c.Parts[i].App, c.Parts[i].File);
            Check("ida e volta de " + c.Parts[i].File, plain.ToArray().SequenceEqual(want[i]));
        }
        Check("palavra-passe errada", OpenAll(file, "outra") == "senha");
        Check("palavra-passe vazia", OpenAll(file, " ") == "senha");
        Check("não é uma cópia", OpenAll(Encoding.ASCII.GetBytes("isto é um texto qualquer")) == "copia");
        Check("ficheiro vazio", OpenAll(new byte[0]) == "copia");
        // cut short, at many places, and made longer
        foreach (int keep in new[] { 5, 8, 11, 60, 300, file.Length / 2, file.Length - 1 }) Check("cortado em " + keep, OpenAll(file.Take(keep).ToArray()) != null && !OpenAll(file.Take(keep).ToArray()).Contains(" "));
        Check("com bytes a mais", OpenAll(file.Concat(new byte[] { 0 }).ToArray()) == "copia");
        // one byte changed in every zone: magic, lengths, header, index, each part's number, tag and text
        int head = BitConverter.ToInt32(file, 8), index = BitConverter.ToInt32(file, 12 + head), first = 16 + head + index;
        var spots = new List<int> { 0, 7, 8, 12, 12 + head / 2, 11 + head, 12 + head, 16 + head, 16 + head + 13, first - 1 };
        long at = first;
        foreach (var p in parts) { if (p.Item3.Length == 0) continue; spots.Add((int)at); spots.Add((int)at + 14); if (p.Item3.Length > 40) spots.Add((int)at + 40); spots.Add((int)at + p.Item3.Length - 1); at += p.Item3.Length; }
        foreach (int spot in spots)
        {
            byte[] bad = (byte[])file.Clone();
            bad[spot] ^= 1;
            string got = OpenAll(bad);
            Check("byte trocado em " + spot + ": " + (got ?? "passou"), got == "copia" || got == "senha");
        }
        // blocks and parts moved about, by someone who can write a file but has no key
        int whole = CopiaCifra.Block + CopiaCifra.Extra;
        byte[] ph = parts[1].Item3, swapped = ph.Skip(whole).Take(whole).Concat(ph.Take(whole)).Concat(ph.Skip(2 * whole)).ToArray(), twice = ph.Take(whole).Concat(ph.Take(whole)).Concat(ph.Skip(2 * whole)).ToArray();
        Func<byte[], string, string, string, string> open = (s, keyOf, app, name) => Try(() => CopiaCifra.OpenStream(CopiaCifra.KeyFor(Master, keyOf), new MemoryStream(s), s.Length, null, app, name));
        Check("parte certa abre", open(ph, "notas", "notas", "a.jpg") == null);
        Check("blocos trocados", open(swapped, "notas", "notas", "a.jpg") == "copia");
        Check("bloco repetido", open(twice, "notas", "notas", "a.jpg") == "copia");
        Check("último bloco tirado", open(ph.Take(2 * whole).ToArray(), "notas", "notas", "a.jpg") == "copia");
        Check("parte com outro nome", open(ph, "notas", "notas", "b.jpg") == "copia");
        Check("chave de outra app", open(ph, "metro", "notas", "a.jpg") == "copia");
        Check("parte de outra app", open(ph, "notas", "metro", "a.jpg") == "copia");
        // a file cannot ask for hours of work, nor for less than what we take as safe
        string headText = Encoding.UTF8.GetString(file, 12, head);
        foreach (string turns in new[] { "4000000000", "1000", "-5" })
        {
            byte[] h = Encoding.UTF8.GetBytes(headText.Replace("300000", turns));
            Check("voltas " + turns, OpenAll(file.Take(8).Concat(BitConverter.GetBytes(h.Length)).Concat(h).Concat(file.Skip(12 + head)).ToArray()) == "copia");
        }
        byte[] newer = Encoding.UTF8.GetBytes(headText.Replace("\"v\":1", "\"v\":2"));
        Check("formato mais novo recusado", newer.Length == head && OpenAll(file.Take(12).Concat(newer).Concat(file.Skip(12 + head)).ToArray()) == "copia");
        // a part that changed size while the file was written
        Check("parte que mudou a meio", Try(() => CopiaFicheiro.Write(new MemoryStream(), Pass, CopiaFicheiro.LeastTurns, Master, new JsonObject(), new[] { new CopiaParte { App = "a", File = "b", Size = 99 } }, p => new MemoryStream(new byte[98]))) == "copia");
    }

    private static void Joining()
    {
        Func<JsonObject, string> id = o => o.GetNamedString("id", "");
        Func<JsonObject, JsonObject, bool> newer = (m, t) => t.GetNamedNumber("u", 0) > m.GetNamedNumber("u", 0);
        List<JsonObject> mine = new List<JsonObject> { O("{\"id\":\"a\",\"u\":1,\"t\":\"velha\"}"), O("{\"id\":\"b\",\"u\":9}"), O("{\"id\":\"so-ca\",\"u\":1}") };
        List<JsonObject> theirs = new List<JsonObject> { O("{\"id\":\"a\",\"u\":5,\"t\":\"nova\"}"), O("{\"id\":\"b\",\"u\":2}"), O("{\"id\":\"c\",\"u\":1}"), O("{\"id\":\"c\",\"u\":7}"), O("{\"u\":1}") };
        CopiaJuncao j = CopiaJuntar.Plan(mine, theirs, id, newer);
        Check("só entra o que falta, uma vez", j.Add.Count == 1 && id(j.Add[0]) == "c" && j.Add[0].GetNamedNumber("u") == 1);
        Check("a mais nova ganha", j.After.Count == 1 && j.After[0].GetNamedString("t") == "nova" && j.Before[0].GetNamedString("t") == "velha");
        Check("a do telemóvel fica", j.Same == 1);
        Check("sem data fica a do telemóvel", CopiaJuntar.Plan(mine, theirs, id, null).After.Count == 0);
        Func<List<JsonObject>, CopiaJuncao, List<JsonObject>> apply = (have, p) => have.Where(m => !p.After.Any(a => id(a) == id(m))).Concat(p.After).Concat(p.Add).ToList();
        List<JsonObject> after = apply(mine, j);
        CopiaJuncao again = CopiaJuntar.Plan(after, theirs, id, newer);
        Check("repor duas vezes não muda nada", again.Add.Count == 0 && again.After.Count == 0);
        // undo: gone what came, back what was replaced; what was written meanwhile stays
        List<JsonObject> put = new List<JsonObject>(); List<string> gone = new List<string>();
        CopiaJuntar.Undo(after.Concat(new[] { O("{\"id\":\"escrita-depois\",\"u\":10}") }), j.Add, j.Before, j.After, id, put, gone);
        Check("desfazer", gone.SequenceEqual(new[] { "c" }) && put.Count == 1 && put[0].GetNamedString("t") == "velha");
        List<JsonObject> touched = after.Select(o => id(o) == "c" ? O("{\"id\":\"c\",\"u\":20,\"t\":\"mexida\"}") : id(o) == "a" ? O("{\"id\":\"a\",\"u\":21}") : o).ToList();
        put.Clear(); gone.Clear();
        CopiaJuntar.Undo(touched, j.Add, j.Before, j.After, id, put, gone);
        Check("desfazer não toca no que foi mexido", gone.Count == 0 && put.Count == 0);
        put.Clear(); gone.Clear();
        CopiaJuntar.Undo(new List<JsonObject>(), j.Add, j.Before, j.After, id, put, gone);
        Check("desfazer não ressuscita o apagado", gone.Count == 0 && put.Count == 0);
        Check("a ordem dos nomes não conta", CopiaJuntar.Canon(O("{\"b\":[1,{\"y\":2,\"x\":\"é\"}],\"a\":null}")) == CopiaJuntar.Canon(O("{\"a\":null,\"b\":[1,{\"x\":\"é\",\"y\":2}]}")));
        // ---- the one that makes itself: a key kept, and the same file as with the password ----
        CopiaFecho with = CopiaFecho.From("quatro palavras à sorte", CopiaFicheiro.LeastTurns);
        JsonObject ix = new JsonObject(); ix["feita"] = JsonValue.CreateStringValue("hoje");
        System.IO.MemoryStream one = new System.IO.MemoryStream(), two = new System.IO.MemoryStream();
        CopiaFicheiro.Write(one, with, CopiaCifra.Random(32), ix, new List<CopiaParte>(), null); ix = new JsonObject(); ix["feita"] = JsonValue.CreateStringValue("hoje");
        CopiaFicheiro.Write(two, with, CopiaCifra.Random(32), ix, new List<CopiaParte>(), null);
        Check("abre com a palavra-passe", CopiaFicheiro.Read(new System.IO.MemoryStream(one.ToArray()), "quatro palavras à sorte").Index.GetNamedString("feita") == "hoje");
        Check("e com a chave guardada", CopiaFicheiro.Read(new System.IO.MemoryStream(two.ToArray()), with).Index.GetNamedString("feita") == "hoje");
        Check("duas seguidas não são iguais", !one.ToArray().SequenceEqual(two.ToArray()));
        bool shut = false; try { CopiaFicheiro.Read(new System.IO.MemoryStream(one.ToArray()), "outra palavra qualquer"); } catch (CopiaErro ex) { shut = ex.Password; }
        Check("com outra não abre", shut);
        // ---- which stay in the Drive ----
        DateTimeOffset now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        Func<int, bool, int, CopiaLa> la = (days, whole, items) => new CopiaLa { Id = days.ToString(), When = now.AddDays(-days), Whole = whole, Items = items };
        List<CopiaLa> year = Enumerable.Range(0, 300).Select(d => la(d, true, 100)).ToList();
        List<CopiaLa> stay = year.Except(CopiaArrumar.Fora(year, now)).ToList();
        Check("7 dias e uma por mês", stay.Count >= 12 && stay.Count <= 14 && Enumerable.Range(0, 7).All(d => stay.Any(c => c.Id == d.ToString())) && stay.Select(c => c.When.Month).Distinct().Count() >= 6);
        List<CopiaLa> some = Enumerable.Range(0, 30).Select(d => la(d, true, 3)).Concat(new[] { la(200, true, 900) }).ToList();
        Check("a que tem mais nunca sai", CopiaArrumar.Fora(some, now).All(c => c.Items == 3));
        List<CopiaLa> half = Enumerable.Range(0, 20).Select(d => la(d, false, 5)).Concat(new[] { la(40, true, 5) }).ToList();
        Check("as incompletas não empurram a inteira", !CopiaArrumar.Fora(half, now).Any(c => c.Whole) && CopiaArrumar.Fora(half, now).Count == 15);
        Check("poucas ficam todas", CopiaArrumar.Fora(year.Take(5), now).Count == 0 && CopiaArrumar.Fora(new CopiaLa[0], now).Count == 0);
        Check("conteúdo diferente conta", CopiaJuntar.Canon(O("{\"a\":1}")) != CopiaJuntar.Canon(O("{\"a\":\"1\"}")));
    }
}

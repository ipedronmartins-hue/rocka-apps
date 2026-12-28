using System;
using Navegador;
static class Program
{
    static int ok, bad; static void Is(string a, string b, string what) { if (a == b) ok++; else { bad++; Console.WriteLine("MAL " + what + ": " + a + " <> " + b); } }
    static int Main()
    {
        const string S = "https://www.reddit.com/";
        Is(Rotas.DaLigacao("rocka-reddit:?post=1abc2d"), S + "comments/1abc2d/", "post"); Is(Rotas.DaLigacao("rocka-reddit:?a=1&sub=windowsphone"), S + "r/windowsphone/", "sub");
        foreach (string s in new[] { null, "", "rocka-reddit:", "rocka-reddit:?", "rocka-reddit:?post=", "rocka-reddit:?post=a/../b", "rocka-reddit:?post", "rocka-reddit:?sub=a%2Fb", "rocka-reddit:?url=https://a.pt" }) Is(Rotas.DaLigacao(s), "", s);
        Is(Rotas.Publicar(null, null, null), S + "submit", "nothing"); Is(Rotas.Publicar("T & U", "https://a.pt/x?y=1", "x"), S + "submit?type=LINK&url=https%3A%2F%2Fa.pt%2Fx%3Fy%3D1&title=T%20%26%20U", "link");
        Is(Rotas.Publicar("", null, " https://a.pt/ "), S + "submit?type=LINK&url=https%3A%2F%2Fa.pt%2F", "text that is a link"); Is(Rotas.Publicar(null, "javascript:alert(1)", "vê https://a.pt"), S + "submit?type=TEXT&text=v%C3%AA%20https%3A%2F%2Fa.pt", "words");
        Is(Rotas.Publicar(new string('a', 299) + "\U0001F600", null, null), S + "submit?title=" + new string('a', 299), "emoji cut");
        string cyr = Rotas.Publicar(null, null, new string('ж', 1500)); Is((cyr.Length < 4100 && cyr.EndsWith("%D0%B6")).ToString(), "True", "long Cyrillic " + cyr.Length); Is(Rotas.Publicar(null, null, "a\uD83D b"), S + "submit?type=TEXT&text=a%20b", "half emoji");
        Console.WriteLine(bad == 0 ? "ok " + ok : "falhas " + bad); return bad;
    }
}

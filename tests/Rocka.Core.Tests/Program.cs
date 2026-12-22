using System;
using System.Text;
using Rocka.Core;

// Plain console test runner (no framework): exit code 0 = all passed.
internal static class Program
{
    private static int _failed;

    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + name);
        if (!ok) _failed++;
    }

    private static int Main()
    {
        // RFC 2047
        Check("encoded-word base64", Mime.DecodeWords("=?UTF-8?B?Sm/Do28gU2lsdmE=?=") == "João Silva");
        Check("encoded-word Q", Mime.DecodeWords("=?UTF-8?Q?Aten=C3=A7=C3=A3o?=") == "Atenção");
        Check("plain text untouched", Mime.DecodeWords("Hello") == "Hello");

        // From header
        Check("display name", Mime.DisplayFrom("\"Maria\" <maria@example.com>") == "Maria");
        Check("address only", Mime.DisplayFrom("<a@b.pt>").Contains("a@b.pt"));

        // bodies
        byte[] qp = Encoding.ASCII.GetBytes("Aten=C3=A7=C3=A3o");
        Check("quoted-printable utf-8", Mime.DecodeBody(qp, "quoted-printable", "utf-8", false) == "Atenção");
        byte[] b64 = Encoding.ASCII.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes("Olá")));
        Check("base64 utf-8", Mime.DecodeBody(b64, "base64", "utf-8", false) == "Olá");

        Console.WriteLine(_failed == 0 ? "ALL PASSED" : _failed + " FAILED");
        return _failed == 0 ? 0 : 1;
    }
}

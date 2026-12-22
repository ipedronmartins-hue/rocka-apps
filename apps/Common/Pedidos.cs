using System;
using System.Collections.Generic;
using Windows.ApplicationModel.Activation;

namespace Rocka
{
    /// <summary>
    /// The rocka-&lt;app&gt;: addresses every app answers (docs/ecossistema.md, 2.3 a), read the same way and checked the same way. Any app or
    /// web page can call them, so: "escrever" only fills in (it never sends without a touch), a file is only a bare name inside the
    /// shared folder, and the verbs that act are taken only from an app of this publisher.
    /// </summary>
    public sealed class Pedido
    {
        /// <summary>abrir, escrever or pessoa (empty when the address carries none of them).</summary>
        public string Verbo = string.Empty;
        public readonly Dictionary<string, string> Valores = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Called by one of our own apps (same publisher), not by a page or another maker's app.</summary>
        public bool DeConfianca;

        private const string OurPublisherId = "_dq4cmwdyh1fdt";

        public string this[string key] { get { string v; return Valores.TryGetValue(key, out v) ? v : null; } }

        public static Pedido Ler(ProtocolActivatedEventArgs args)
        {
            Pedido p = new Pedido();
            if (args == null || args.Uri == null) return p;
            try
            {
                string caller = args.CallerPackageFamilyName ?? string.Empty;
                p.DeConfianca = caller.EndsWith(OurPublisherId, StringComparison.Ordinal);
            }
            catch (Exception) { p.DeConfianca = false; }
            foreach (string part in (args.Uri.Query ?? string.Empty).TrimStart('?').Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string key = Uri.UnescapeDataString(eq < 0 ? part : part.Substring(0, eq));
                string value = eq < 0 ? string.Empty : Uri.UnescapeDataString(part.Substring(eq + 1));
                if (key == "abrir" || key == "escrever" || key == "pessoa") { if (p.Verbo.Length == 0) p.Verbo = key; }
                p.Valores[key] = value.Length > 4000 ? value.Substring(0, 4000) : value;
            }
            // the older form rocka-x:?status=..., rocka-zap:?chat=... is an "abrir"
            if (p.Verbo.Length == 0 && p.Valores.Count > 0) p.Verbo = "abrir";
            return p;
        }

        /// <summary>A file named in the address, only when it is a bare name of the shared folder (no path, no way out of it).</summary>
        public string FicheiroSeguro(string key)
        {
            string name = this[key];
            if (string.IsNullOrEmpty(name) || name.Length > 120) return null;
            if (name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0 || name.Contains("..") || name.IndexOf(':') >= 0) return null;
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) if (name.IndexOf(c) >= 0) return null;
            return name;
        }
    }
}

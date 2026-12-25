using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Documentos
{
    /// <summary>A PDF made of photographs of sheets (JPEG, three colours). It goes straight to the file: only one sheet at a time is in memory.</summary>
    internal static class Pdf
    {
        public sealed class Pagina { public int L, A; public Func<byte[]> Jpeg; }

        public static void Escrever(Stream to, string title, IList<Pagina> pages)
        {
            if (pages.Count == 0) throw new ArgumentException("pages");
            List<long> at = new List<long>(); long pos = 0;
            Action<byte[]> raw = b => { to.Write(b, 0, b.Length); pos += b.Length; };
            Action<string> put = s => raw(Encoding.UTF8.GetBytes(s));
            Action<string> obj = s => { at.Add(pos); put(at.Count + " 0 obj\n" + s + "\nendobj\n"); };
            put("%PDF-1.4\n%\u00e2\u00e3\n");
            obj("<< /Type /Catalog /Pages 2 0 R >>");
            obj("<< /Type /Pages /Count " + pages.Count + " /Kids [" + string.Join(" ", pages.Select((x, i) => (4 + i * 3) + " 0 R")) + "] >>");
            obj("<< /Title <FEFF" + string.Concat(Encoding.BigEndianUnicode.GetBytes(title ?? string.Empty).Select(b => b.ToString("X2"))) + "> /Producer (Documentos) >>");
            foreach (Pagina p in pages)
            {
                int n = at.Count + 1; double w, h; Tamanho(p.L, p.A, out w, out h); string size = Num(w) + " " + Num(h); byte[] jpg = p.Jpeg();
                obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + size + "] /Resources << /XObject << /I " + (n + 1) + " 0 R >> >> /Contents " + (n + 2) + " 0 R >>");
                at.Add(pos);
                put((n + 1) + " 0 obj\n<< /Type /XObject /Subtype /Image /Width " + p.L + " /Height " + p.A + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + jpg.Length + " >>\nstream\n"); raw(jpg); put("\nendstream\nendobj\n");
                string draw = "q " + Num(w) + " 0 0 " + Num(h) + " 0 0 cm /I Do Q";
                obj("<< /Length " + draw.Length + " >>\nstream\n" + draw + "\nendstream");
            }
            long xref = pos;
            put("xref\n0 " + (at.Count + 1) + "\n0000000000 65535 f \n");
            foreach (long a in at) put(a.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            put("trailer\n<< /Size " + (at.Count + 1) + " /Root 1 0 R /Info 3 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
        }

        /// <summary>In points: an A4 when it has that shape, and otherwise what fits in one.</summary>
        public static void Tamanho(int l, int a, out double w, out double h)
        {
            bool tall = a >= l; double shape = tall ? (double)a / l : (double)l / a;
            if (Math.Abs(shape - 1.41421) < .02) { w = tall ? 595 : 842; h = tall ? 842 : 595; return; }
            double k = Math.Min((tall ? 595.0 : 842) / l, (tall ? 842.0 : 595) / a); w = l * k; h = a * k;
        }

        private static string Num(double d) { return d.ToString("0.##", CultureInfo.InvariantCulture); }
    }
}

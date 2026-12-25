using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace Transportes
{
    /// <summary>One stop in a list, of whatever network.</summary>
    public sealed class Sitio
    {
        internal string Rede, Id; internal double Lat, Lon, Longe = -1;
        public string Nome { get; internal set; } public string Linhas { get; internal set; }
        public string Onde { get { Rede r = Redes.De(Rede); string s = r == null ? "" : r.Nome; return Longe < 0 ? s : s + " · " + (Longe < 1000 ? Math.Max(10, Math.Round(Longe / 10) * 10) + " m" : (Longe / 1000).ToString("0.0", Rocka.Lingua.Culture) + " km"); } }
        public override string ToString() { return Nome + ", " + Onde + ", " + Linhas; }
        internal bool Mesmo(Sitio o) { return o != null && o.Rede == Rede && o.Id == Id; }

        internal static string Juntar(IEnumerable<string> lines, IEnumerable<string> to) { return Horario.Juntar(lines, to); }
        internal static IEnumerable<string> Ordem(IEnumerable<string> s) { return Horario.Ordem(s); }

        internal static Sitio De(Rede r, Horario h, Paragem p) { return new Sitio { Rede = r.Id, Id = p.Id, Nome = p.Nome, Lat = p.Lat, Lon = p.Lon, Linhas = h.Resumo(p, DateTime.Today) }; }
    }

    /// <summary>One departure on the board.</summary>
    public sealed class Quadro
    {
        internal Partida P;
        public string Linha { get { return P.Linha.Nome; } } public string Destino { get { return P.Destino; } } public string Quando { get; internal set; } public string Nota { get; internal set; }
        public Brush Cor { get { return Tinta(P.Linha.Cor, Color.FromArgb(255, 85, 85, 85)); } }
        public Brush Letra { get { Color c = ((SolidColorBrush)Cor).Color; return new SolidColorBrush(.299 * c.R + .587 * c.G + .114 * c.B > 160 ? Colors.Black : Colors.White); } }   // the operator's own pair is not always readable
        internal static Brush Tinta(string hex, Color other) { uint v; return new SolidColorBrush(hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) ? Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v) : other); }
        public double Forca { get { return P.Suprimida ? .5 : 1; } }
        public override string ToString() { return Linha + " " + Destino + ", " + Quando + ", " + Nota; }
    }

    /// <summary>One stop of a trip or of a line.</summary>
    public sealed class Parada
    {
        internal string Id; internal bool Aqui; public string Nome { get; internal set; } public string Hora { get; internal set; }
        public Windows.UI.Text.FontWeight Peso { get { return Aqui ? Windows.UI.Text.FontWeights.Bold : Windows.UI.Text.FontWeights.Normal; } }
        internal static string Escrever(int seconds) { return (seconds / 3600 % 24).ToString("00") + ":" + (seconds / 60 % 60).ToString("00"); }
        public override string ToString() { return Nome + " " + Hora; }
    }

    public sealed class LinhaLista
    {
        internal int Numero; internal Linha L; internal Horario H; public string Nome { get { return L.Nome; } } public string Longo { get { return L.Longo; } } public Brush Cor { get { return new Quadro { P = new Partida { Linha = L } }.Cor; } } public Brush Letra { get { return new Quadro { P = new Partida { Linha = L } }.Letra; } }
        public override string ToString() { return Nome + " " + Longo; }
    }

    public sealed class RedeLista
    {
        internal Rede R; public string Nome { get { return R.Nome; } } public string Onde { get { return R.Onde; } } public string Estado { get; internal set; } public override string ToString() { return Nome + ", " + Onde + ", " + Estado; }
    }

    /// <summary>The stops of every day, one to a line.</summary>
    internal static class Guardadas
    {
        private static List<Sitio> _all; private static string File { get { return Path.Combine(ApplicationData.Current.LocalFolder.Path, Redes.Demo ? "provas.txt" : "guardadas.txt"); } }
        public static List<Sitio> Todas
        {
            get
            {
                if (_all != null) return _all; _all = new List<Sitio>(); string f = System.IO.File.Exists(File) ? File : File + ".novo";
                try { if (System.IO.File.Exists(f)) foreach (string l in System.IO.File.ReadAllLines(f)) { string[] p = l.Split('\t'); double a, b; if (p.Length >= 6 && Redes.De(p[0]) != null && double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out a) && double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out b)) _all.Add(new Sitio { Rede = p[0], Id = p[1], Nome = p[2], Lat = a, Lon = b, Linhas = p[5] }); } } catch (Exception ex) { _all = null; Rocka.Falhas.Write("transportes", ex, "kept"); return new List<Sitio>(); }
                return _all;
            }
        }
        public static bool Tem(Sitio s) { return Todas.Any(x => x.Mesmo(s)); }
        /// <summary>False when it could not be written; then nothing changes.</summary>
        public static bool Mudar(Sitio s)
        {
            List<Sitio> was = Todas, next = was.Any(x => x.Mesmo(s)) ? was.Where(x => !x.Mesmo(s)).ToList() : was.Concat(new[] { new Sitio { Rede = s.Rede, Id = s.Id, Nome = s.Nome, Lat = s.Lat, Lon = s.Lon, Linhas = s.Linhas ?? "" } }).ToList(); if (_all == null) return false;   // the old ones could not be read: not to be written over
            try { System.IO.File.WriteAllLines(File + ".novo", next.Select(x => string.Join("\t", new[] { x.Rede, x.Id, x.Nome, x.Lat.ToString("R", CultureInfo.InvariantCulture), x.Lon.ToString("R", CultureInfo.InvariantCulture), x.Linhas }.Select(t => t.Replace('\t', ' ').Replace('\n', ' '))))); if (System.IO.File.Exists(File)) System.IO.File.Delete(File); System.IO.File.Move(File + ".novo", File); _all = next; return true; }
            catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, "keep"); return false; }
        }
    }
}

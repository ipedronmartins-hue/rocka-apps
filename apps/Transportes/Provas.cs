#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Transportes
{
    /// <summary>Invented lines for the pictures, made by the same road as the real ones.</summary>
    internal static class Provas
    {
        /// <summary>With a file real.txt that names networks, the app fetches them by its own road and writes how it went.</summary>
        public static async Task RealAsync()
        {
            string at = Windows.Storage.ApplicationData.Current.LocalFolder.Path, ask = Path.Combine(at, "real.txt"); if (!File.Exists(ask)) return; string[] nets = File.ReadAllLines(ask); File.Delete(ask); StringBuilder o = new StringBuilder();
            foreach (string n in nets)
            {
                Rede r = Redes.De(n); var w = System.Diagnostics.Stopwatch.StartNew(); double last = -1; if (r == null) continue;
                try
                {
                    Versao v = await Redes.ProcurarAsync(r, CancellationToken.None); o.Append(n + " " + v.Bytes + " " + v.Marca); await Redes.BuscarAsync(r, v, new Progress<double>(x => last = x), CancellationToken.None);
                    Paragem p = r.Horario.Paragens.OrderByDescending(x => x.Quantas).First(); List<Partida> l = r.Horario.Proximas(p, DateTime.UtcNow, StopPage.Zone, 5); o.Append(" | " + w.ElapsedMilliseconds + " ms, " + last + ", " + r.Horario.Ate.ToString("yyyy-MM-dd") + ", " + p.Nome + ": " + string.Join(" ", l.Select(x => x.Linha.Nome + "@" + x.Hora.ToString("HH:mm"))));
                    if (r.Otp != null) { l = await Online.PartidasAsync(r, p.Id, 5); o.Append(" | online " + string.Join(" ", l.Select(x => x.Linha.Nome + "@" + x.Hora.ToString("HH:mm") + (x.AoVivo ? "*" : "")))); o.Append(" | percurso " + (await Online.ViagemAsync(l[0].ViagemId)).Count); }
                }
                catch (Exception ex) { o.Append(" ERRO " + ex); }
                o.Append("\n");
            }
            try { o.Append("nome " + (await Online.NomeAsync("trindade")).Count + " perto " + (await Online.PertoAsync(41.152, -8.609, 800)).Count); } catch (Exception ex) { o.Append("ERRO " + ex); }
            File.WriteAllText(Path.Combine(at, "real-out.txt"), o.ToString());
        }

        private static bool _made;
        public static Task FazerAsync()
        {
            if (_made) return Task.CompletedTask; _made = true; return Task.Run(() =>
            {
                Make("stcp", "3", new[] { "304,Aliados - Santa Luzia,187EC2,Santa Luzia", "201,Aliados - Viso,FCD116,Viso", "600,Aliados - Maia,00AC00,Maia (Barca)" }, new[] { "Trindade", "Av. dos Aliados", "Praça da República", "Marquês", "Santa Luzia" }, 0, 9);
                Make("metro", "1", new[] { "A,Senhor de Matosinhos - Estádio do Dragão,199FDA,Senhor de Matosinhos", "D,Vila d'Este - Hospital São João,F7C600,Hospital São João" }, new[] { "Trindade", "Bolhão", "Lapa", "Marquês" }, .0004, 6);
                Make("UT2", "3", new[] { "8001,Gondomar (Souto) - Porto (Bolhão),fbb03a,Gondomar (Souto)" }, new[] { "Bolhão", "São Roque", "Rio Tinto (Estação)", "Fânzeres", "Souto" }, .002, 20);
                File.WriteAllText(Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "provas.txt"), "stcp\tstcp0\tTrindade\t41.1523\t-8.6093\t201, 304, 600 · Santa Luzia, Viso\nUT2\tUT24\tSouto\t41.15\t-8.55\t8001 · Porto (Bolhão)\n");
            });
        }
        private static void Make(string net, string type, string[] lines, string[] stops, double off, int every)
        {
            StringBuilder r = new StringBuilder("route_id,route_short_name,route_long_name,route_type,route_color"), s = new StringBuilder("stop_id,stop_name,stop_lat,stop_lon"), t = new StringBuilder("route_id,service_id,trip_id,trip_headsign,direction_id"), h = new StringBuilder("trip_id,departure_time,stop_id,stop_sequence"), c = new StringBuilder("service_id,monday,tuesday,wednesday,thursday,friday,saturday,sunday,start_date,end_date\nT,1,1,1,1,1,1,1," + DateTime.Today.AddDays(-2).ToString("yyyyMMdd") + "," + DateTime.Today.AddDays(40).ToString("yyyyMMdd"));
            for (int i = 0; i < stops.Length; i++) s.Append("\n" + net + i + "," + stops[i] + "," + (41.1523 + off + i * .0035).ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + (-8.6093 + i * .001).ToString(System.Globalization.CultureInfo.InvariantCulture));
            for (int l = 0; l < lines.Length; l++) { string[] p = lines[l].Split(','); r.Append("\n" + l + "," + p[0] + "," + p[1] + "," + type + "," + p[2]); for (int m = l * 4, k = 0; m < 1440; m += every + l * 5, k++) { string id = l + "_" + k; t.Append("\n" + l + ",T," + id + "," + p[3] + ",0"); for (int i = 0; i < stops.Length; i++) { int at = m + i * 4; h.Append("\n" + id + "," + at / 60 + ":" + (at % 60).ToString("00") + ":00," + net + i + "," + i); } } }
            MemoryStream b = new MemoryStream(); using (ZipArchive z = new ZipArchive(b, ZipArchiveMode.Create, true)) foreach (var f in new Dictionary<string, StringBuilder> { { "routes.txt", r }, { "stops.txt", s }, { "trips.txt", t }, { "stop_times.txt", h }, { "calendar.txt", c } }) using (StreamWriter w = new StreamWriter(z.CreateEntry(f.Key).Open())) w.Write(f.Value.ToString());
            b.Position = 0; Horario.Converter(b, Path.Combine(Redes.Folder, net + "-1.dat"), net, DateTime.Today, null, CancellationToken.None);
        }
        public static void AoVivo(List<Partida> all) { if (all == null) return; foreach (Partida p in all.Where((x, i) => i % 2 == 0).Take(3)) { p.Prevista = p.Hora; p.Hora = p.Hora.AddMinutes(p == all[0] ? 0 : 3); p.AoVivo = true; } }
    }
}
#endif

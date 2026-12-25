using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace Transportes
{
    /// <summary>One network: where its operator publishes the timetable, and the number Porto Digital knows it by (null when it does not).</summary>
    internal sealed class Rede
    {
        public string Id, Nome, Onde, Otp; public bool AoVivo; public Horario Horario;
        public bool Boa { get { return Horario != null && Horario.Serve(DateTime.Today); } }
        private static object Kept(string k) { object v; return ApplicationData.Current.LocalSettings.Values.TryGetValue(k, out v) ? v : null; }
        public string Marca { get { return Kept("marca:" + Id) as string ?? ""; } set { ApplicationData.Current.LocalSettings.Values["marca:" + Id] = value; } }
        /// <summary>Each version has its own file: who is still reading the old one goes on reading it, and a phone that stops half way loses nothing. The old ones go away at the next start.</summary>
        public string Novo { get { return Path.Combine(Redes.Folder, Id + "-" + DateTime.UtcNow.Ticks.ToString("D20") + ".dat"); } }
        public string[] Files { get { return Directory.GetFiles(Redes.Folder, Id + "-*.dat").OrderByDescending(f => f, StringComparer.Ordinal).ToArray(); } }
        public int Falta { get { return Horario == null ? int.MaxValue : (int)(Horario.Ate - DateTime.Today).TotalDays; } }
        public bool Nova;   // the operator has another one than the kept
    }

    internal sealed class Versao { public Uri Uri; public string Marca; public long Bytes; }

    internal static class Redes
    {
        private const string Portal = "https://opendata.porto.digital/api/3/action/package_show?id=horarios-paragens-e-rotas-stcp", Metro = "https://www.metrodoporto.pt/pages/337", Cp = "https://publico.cp.pt/gtfs/gtfs.zip", Hub = "https://go.tmlmobilidade.pt/hub/api/v1/53JAZ/plans";
        internal static string Folder { get { string p = Path.Combine(ApplicationData.Current.LocalFolder.Path, Demo ? "provas" : "horarios"); Directory.CreateDirectory(p); return p; } }
#if DEBUG
        internal static bool Demo { get { return Rocka.Ui.Retratos.On; } }
#else
        internal const bool Demo = false;
#endif
        public static readonly Rede[] Todas =
        {
            new Rede { Id = "stcp", Nome = "STCP", Onde = "Porto", Otp = "2", AoVivo = true }, new Rede { Id = "metro", Nome = "Metro do Porto", Onde = "Porto", Otp = "1" }, new Rede { Id = "cp", Nome = "CP", Onde = "Portugal", Otp = "3" },
            new Rede { Id = "UT2", Nome = "UNIR", Onde = "Gondomar, Valongo, Paredes, Santo Tirso" }, new Rede { Id = "UT1", Nome = "UNIR", Onde = "Maia, Matosinhos, Trofa" }, new Rede { Id = "UT3", Nome = "UNIR", Onde = "Póvoa de Varzim, Vila do Conde" },
            new Rede { Id = "UT4", Nome = "UNIR", Onde = "Gaia, Espinho" }, new Rede { Id = "UT5", Nome = "UNIR", Onde = "Feira, São João da Madeira, Arouca, Oliveira de Azeméis, Vale de Cambra" },
        };
        private static Task _opening;

        // never what the phone keeps from last time: the address of the CP is always the same
        private static HttpClient Fresh() { HttpBaseProtocolFilter f = new HttpBaseProtocolFilter(); f.CacheControl.ReadBehavior = HttpCacheReadBehavior.MostRecent; f.CacheControl.WriteBehavior = HttpCacheWriteBehavior.NoCache; return new HttpClient(f); }

        public static Rede De(string id) { return Todas.FirstOrDefault(r => r.Id == id); }

        /// <summary>The kept timetables, read once. A file left half made by a phone that stopped is thrown away.</summary>
        public static Task AbrirAsync()
        {
            return _opening ?? (_opening = Task.Run(() =>
            {
                string at = Folder; HashSet<string> keep = new HashSet<string>();
                foreach (Rede r in Todas) foreach (string f in r.Files) if ((r.Horario = Horario.Abrir(f)) != null) { keep.Add(f); break; }
                foreach (string f in Directory.GetFiles(at)) if (!keep.Contains(f)) try { File.Delete(f); } catch (Exception) { }
            }));
        }

        /// <summary>The one in force now: the portals give each version its own address, so it is asked for and never written here.</summary>
        public static async Task<Versao> ProcurarAsync(Rede r, CancellationToken stop)
        {
            Versao v = new Versao();
            using (HttpClient h = Fresh())
            {
                if (r.Id == "stcp")
                {
                    DateTime best = DateTime.MinValue; JsonObject o = JsonObject.Parse(await h.GetStringAsync(new Uri(Portal)).AsTask(stop));
                    foreach (IJsonValue x in o.GetNamedObject("result").GetNamedArray("resources")) { JsonObject e = x.GetObject(); string name = Text(e, "name"), url = Text(e, "url"); Match m = Regex.Match(name, "(\\d{2})-(\\d{2})-(\\d{4})"); DateTime d; if (m.Success && url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && Horario.Dia(m.Groups[3].Value + m.Groups[2].Value + m.Groups[1].Value, out d) && d > best && d <= DateTime.Today) { best = d; v.Uri = new Uri(url); } }
                }
                else if (r.Id == "metro") { Match m = Regex.Match(await h.GetStringAsync(new Uri(Metro)).AsTask(stop), "href=\"([^\"]*(?:transit|gtfs)[^\"]*\\.zip)\"", RegexOptions.IgnoreCase); if (m.Success) v.Uri = new Uri(new Uri(Metro), m.Groups[1].Value); }
                else if (r.Id == "cp") v.Uri = new Uri(Cp);
                else
                {
                    JsonValue all = JsonValue.Parse(await h.GetStringAsync(new Uri(Hub)).AsTask(stop)); JsonArray a = all.ValueType == JsonValueType.Array ? all.GetArray() : all.GetObject().GetNamedArray("data"); double from = 0, today = double.Parse(DateTime.Today.ToString("yyyyMMdd"));
                    foreach (IJsonValue x in a) { JsonObject e = x.GetObject(); double s = e.GetNamedNumber("active_from", 0); if (Text(e, "agency_code") == r.Id && s <= today && e.GetNamedNumber("active_until", 0) >= today && s > from) { from = s; v.Uri = new Uri(Text(e, "operation_gtfs_normalized_url")); } }
                }
                if (v.Uri == null || v.Uri.Scheme != "https") return null;
                using (HttpRequestMessage q = new HttpRequestMessage(HttpMethod.Head, v.Uri)) using (HttpResponseMessage a = await h.SendRequestAsync(q).AsTask(stop))
                {
                    a.EnsureSuccessStatusCode(); v.Bytes = (long)(a.Content.Headers.ContentLength ?? 0); DateTimeOffset? when = a.Content.Headers.LastModified; v.Marca = v.Uri.AbsolutePath + (when.HasValue ? "|" + when.Value.UtcDateTime.ToString("yyyyMMddHHmm") : "");
                }
            }
            return v;
        }
        private static string Text(JsonObject o, string k) { IJsonValue v; return o.TryGetValue(k, out v) && v.ValueType == JsonValueType.String ? v.GetString() : ""; }

        /// <summary>Fetches, turns into ours and only then takes the place of the old one. Progress goes from 0 to 1.</summary>
        public static async Task BuscarAsync(Rede r, Versao v, IProgress<double> progress, CancellationToken stop)
        {
            await AbrirAsync(); string zip = Path.Combine(Folder, r.Id + ".zip"), made = Path.Combine(Folder, r.Id + ".novo");
            try
            {
                using (HttpClient h = Fresh()) using (HttpResponseMessage a = await h.GetAsync(v.Uri, HttpCompletionOption.ResponseHeadersRead).AsTask(stop))
                {
                    a.EnsureSuccessStatusCode(); using (Stream s = (await a.Content.ReadAsInputStreamAsync().AsTask(stop)).AsStreamForRead()) using (FileStream f = new FileStream(zip, FileMode.Create, FileAccess.Write))
                    {
                        byte[] b = new byte[65536]; long got = 0; int k;
                        while ((k = await Quick(s.ReadAsync(b, 0, b.Length, stop), stop)) > 0) { f.Write(b, 0, k); got += k; if (got > 80000000) throw new InvalidDataException("too large"); if (v.Bytes > 0) progress.Report(.5 * Math.Min(1, (double)got / v.Bytes)); }
                        if (v.Bytes > 0 && got < v.Bytes) throw new IOException("cut short");
                    }
                }
                Horario h2 = await Task.Run(() => { using (FileStream f = File.OpenRead(zip)) Horario.Converter(f, made, r.Id, DateTime.Today, x => progress.Report(.5 + .5 * x), stop); Horario t = Horario.Abrir(made); if (t == null || !t.Serve(DateTime.Today)) return t; string to = r.Novo; File.Move(made, to); return Horario.Abrir(to); }, stop);
                if (h2 == null) throw new InvalidDataException("not whole"); if (h2.Ate < DateTime.Today) throw new Acabou(h2.Ate); if (h2.De > DateTime.Today) throw new AindaNao(h2.De);
                r.Horario = h2; r.Marca = v.Marca; r.Nova = false;
            }
            finally { foreach (string f in new[] { zip, made }) try { File.Delete(f); } catch (Exception) { } }
        }
        // a connection that says nothing for half a minute is dead
        private static async Task<int> Quick(Task<int> read, CancellationToken stop) { if (await Task.WhenAny(read, Task.Delay(30000, stop)) != read) { stop.ThrowIfCancellationRequested(); throw new TimeoutException(); } return await read; }

        /// <summary>False when the files could not go; then it stays as it was.</summary>
        public static bool Tirar(Rede r) { try { foreach (string f in r.Files.Reverse()) File.Delete(f); } catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, "remove"); return false; } r.Horario = null; r.Marca = ""; r.Nova = false; return true; }
    }

    /// <summary>What the operator publishes is for later.</summary>
    internal sealed class AindaNao : Exception { public readonly DateTime Dia; public AindaNao(DateTime d) : base("not yet") { Dia = d; } }

    /// <summary>What the operator publishes is already out of date.</summary>
    internal sealed class Acabou : Exception { public readonly DateTime Dia; public Acabou(DateTime d) : base("out of date") { Dia = d; } }
}

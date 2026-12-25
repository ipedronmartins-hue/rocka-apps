using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace Transportes
{
    internal sealed class Linha { public string Nome = "", Longo = "", Cor = "", Texto = ""; public int Tipo; }
    internal sealed class Paragem { public string Id = "", Codigo = "", Nome = ""; public double Lat, Lon; public int Desde, Quantas; }
    /// <summary>One time a vehicle leaves a stop.</summary>
    internal sealed class Partida { public DateTime Hora, Prevista; public Linha Linha; public string Destino = ""; public int Viagem = -1; public Horario Origem; public string ViagemId; public bool AoVivo, Suprimida; }
    internal sealed class Passo { public int Paragem; public int Segundos; }

    /// <summary>
    /// The timetable of one network, made from the open file the operator publishes (GTFS) and kept in a small one of our own. Nothing here touches
    /// the screen, the phone or the internet. The small file holds everything but the departures in its first part, read whole; the departures come
    /// after, together by stop, and only those of the stop asked for are read.
    /// </summary>
    internal sealed class Horario
    {
        private const int Magic = 0x32544B52, Limit = 4000000;   // "RKT2"
        public string Rede = ""; public DateTime Feito, De, Ate;   // the first and the last day it is good for
        public List<Linha> Linhas = new List<Linha>(); public List<Paragem> Paragens = new List<Paragem>(); public List<string> Destinos = new List<string>();
        private readonly List<byte[]> _days = new List<byte[]>(); private int[] _tLine, _tService, _tHead; private byte[] _tWay; private string _file; private long _data; private int _count;

        public bool Serve(DateTime day) { return day.Date >= De && day.Date <= Ate; }
        public int Viagens { get { return _tLine.Length; } } public int Partidas { get { return _count; } }

        // ---- from the operator's file ----

        public static Horario Converter(Stream zip, string file, string net, DateTime today, Action<double> progress, CancellationToken stop)
        {
            Horario h = new Horario { Rede = net, Feito = today }; using (ZipArchive z = new ZipArchive(zip, ZipArchiveMode.Read))
            {
                Dictionary<string, int> lines = new Dictionary<string, int>(), stops = new Dictionary<string, int>(), trips = new Dictionary<string, int>(), services = new Dictionary<string, int>(), heads = new Dictionary<string, int>();
                Each(z, "routes.txt", true, stop, r => { string id = r["route_id"]; if (lines.ContainsKey(id)) return; int t; int.TryParse(r["route_type"], out t); lines[id] = h.Linhas.Count; string s = r["route_short_name"], l = r["route_long_name"].Trim(' ', '-'); h.Linhas.Add(new Linha { Nome = s.Length > 0 ? s : l, Longo = l == s ? "" : Bonito(l), Cor = Cor(r["route_color"]), Texto = Cor(r["route_text_color"]), Tipo = t }); });
                Each(z, "stops.txt", true, stop, r => { string id = r["stop_id"], way = r["location_type"]; double a, b; if (stops.ContainsKey(id) || way.Length > 0 && way != "0" || !Num(r["stop_lat"], out a) || !Num(r["stop_lon"], out b)) return; stops[id] = h.Paragens.Count; h.Paragens.Add(new Paragem { Id = id, Codigo = r["stop_code"], Nome = Bonito(r["stop_name"]), Lat = a, Lon = b }); });
                h.Days(z, services, today, stop);
                List<int> tl = new List<int>(), ts = new List<int>(), th = new List<int>(); List<byte> tw = new List<byte>();
                Each(z, "trips.txt", true, stop, r =>
                {
                    int l, s; string id = r["trip_id"]; if (trips.ContainsKey(id) || !lines.TryGetValue(r["route_id"], out l) || !services.TryGetValue(r["service_id"], out s)) return;
                    string head = Bonito(r["trip_headsign"]); int k; if (!heads.TryGetValue(head, out k)) { heads[head] = k = h.Destinos.Count; h.Destinos.Add(head); }
                    trips[id] = tl.Count; tl.Add(l); ts.Add(s); th.Add(k); tw.Add((byte)(r["direction_id"] == "1" ? 1 : 0));
                });
                bool often = false; Each(z, "frequencies.txt", false, stop, r => often = true); if (often) throw new InvalidDataException("frequencies");   // no network here uses them; better to say so than to show few trips

                // the departures, in plain arrays (each becomes one number: the hour, its place in the trip, the trip, and whether nobody gets in): 660 thousand of them are 8 MB
                int n = 0, size = 65536; int[] trip = new int[size], when = new int[size]; ushort[] where = new ushort[size], order = new ushort[size]; if (h.Paragens.Count > 65535) throw new InvalidDataException("stops");
                int[] lastSeq = new int[tl.Count], lastAt = new int[tl.Count]; for (int i = 0; i < lastSeq.Length; i++) lastSeq[i] = -1;
                string wasTrip = null; int nowTrip = -1; ZipArchiveEntry e = z.GetEntry("stop_times.txt"); if (e == null) throw new InvalidDataException("stop_times.txt"); long all = Math.Max(1, e.Length);
                using (Folha f = new Folha(e.Open()))
                {
                    int cTrip = f.Coluna("trip_id"), cDep = f.Coluna("departure_time"), cArr = f.Coluna("arrival_time"), cStop = f.Coluna("stop_id"), cSeq = f.Coluna("stop_sequence"), cPick = f.Coluna("pickup_type"), tick = 0; if (cTrip < 0 || cStop < 0 || cDep < 0) throw new InvalidDataException("stop_times.txt");
                    while (f.Seguinte())
                    {
                        if ((++tick & 8191) == 0) { stop.ThrowIfCancellationRequested(); if (progress != null) progress((double)f.Lidos / all); }
                        if (wasTrip == null || !f.Igual(cTrip, wasTrip)) { wasTrip = f.Texto(cTrip); if (!trips.TryGetValue(wasTrip, out nowTrip)) nowTrip = -1; }
                        int p, t = f.Hora(cDep); if (t < 0) t = f.Hora(cArr); if (nowTrip < 0 || t < 0 || !stops.TryGetValue(f.Texto(cStop), out p)) continue;   // a stop without its hour is left out, never guessed
                        if (n == size) { if (n >= Limit) throw new InvalidDataException("too many"); size *= 2; Array.Resize(ref trip, size); Array.Resize(ref when, size); Array.Resize(ref where, size); Array.Resize(ref order, size); }
                        int seq = f.Inteiro(cSeq); if (seq >= lastSeq[nowTrip]) { lastSeq[nowTrip] = seq; lastAt[nowTrip] = n; }
                        trip[n] = nowTrip; where[n] = (ushort)p; order[n] = (ushort)Math.Min(seq, 4095); when[n] = t | (f.Inteiro(cPick) == 1 ? 1 << 30 : 0); n++;
                    }
                }
                if (n == 0) throw new InvalidDataException("empty");
                for (int i = 0; i < lastAt.Length; i++) if (lastSeq[i] >= 0) when[lastAt[i]] |= 1 << 30;   // nobody gets in at the last stop

                // only the stops something calls at, and the departures in order of stop and hour
                int[] many = new int[h.Paragens.Count + 1]; for (int i = 0; i < n; i++) many[where[i] + 1]++; for (int i = 1; i < many.Length; i++) many[i] += many[i - 1];
                long[] keys = new long[n]; int[] at = (int[])many.Clone(); for (int i = 0; i < n; i++) keys[at[where[i]]++] = ((long)(when[i] & 0x3FFFFFFF) << 44) | ((long)order[i] << 32) | (uint)(trip[i] << 1 | (when[i] >> 30 & 1)); trip = when = null; where = order = null;
                List<Paragem> used = new List<Paragem>(); for (int i = 0; i < h.Paragens.Count; i++) { int from = many[i], c = many[i + 1] - from; if (c == 0) continue; stop.ThrowIfCancellationRequested(); Array.Sort(keys, from, c); h.Paragens[i].Desde = from; h.Paragens[i].Quantas = c; used.Add(h.Paragens[i]); }
                h.Paragens = used; h._tLine = tl.ToArray(); h._tService = ts.ToArray(); h._tHead = th.ToArray(); h._tWay = tw.ToArray(); h._count = n; h.Trim();
                h.Write(file, keys);
            }
            return h;
        }

        // the week and its exceptions become one bit a day for each service; the days are counted from De
        private void Days(ZipArchive z, Dictionary<string, int> services, DateTime today, CancellationToken stop)
        {
            List<Tuple<string, string, DateTime, DateTime>> weeks = new List<Tuple<string, string, DateTime, DateTime>>(); List<Tuple<string, DateTime, bool>> days = new List<Tuple<string, DateTime, bool>>(); DateTime a = DateTime.MaxValue, b = DateTime.MinValue, x, y;
            Each(z, "calendar.txt", false, stop, r => { if (!Dia(r["start_date"], out x) || !Dia(r["end_date"], out y) || y < x) return; weeks.Add(Tuple.Create(r["service_id"], r["sunday"] + r["monday"] + r["tuesday"] + r["wednesday"] + r["thursday"] + r["friday"] + r["saturday"], x, y)); if (x < a) a = x; if (y > b) b = y; });
            Each(z, "calendar_dates.txt", false, stop, r => { if (!Dia(r["date"], out x)) return; bool on = r["exception_type"] == "1"; days.Add(Tuple.Create(r["service_id"], x, on)); if (on) { if (x < a) a = x; if (x > b) b = x; } });
            if (b < a) throw new InvalidDataException("calendar");
            DateTime from = DateTime.MinValue, to = DateTime.MaxValue; Each(z, "feed_info.txt", false, stop, r => { if (Dia(r["feed_start_date"], out x)) from = x; if (Dia(r["feed_end_date"], out y)) to = y; });   // the operator knows better than its calendar until when it is good
            if (a < from) a = from; if (b > to) b = to; if (a < today.AddDays(-7)) a = today.Date.AddDays(-7); if (b > a.AddDays(800)) b = a.AddDays(800); De = a; Ate = b; int size = b < a ? 0 : (int)(b - a).TotalDays + 1;   // the past is no use to anybody
            Func<string, byte[]> of = id => { int k; if (!services.TryGetValue(id, out k)) { services[id] = k = _days.Count; _days.Add(new byte[size / 8 + 1]); } return _days[k]; };
            foreach (var w in weeks) { byte[] d = of(w.Item1); if (w.Item2.Length != 7) continue; for (DateTime t = w.Item3 < a ? a : w.Item3; t <= w.Item4 && t <= b; t = t.AddDays(1)) if (w.Item2[(int)t.DayOfWeek] == '1') { int i = (int)(t - a).TotalDays; d[i >> 3] |= (byte)(1 << (i & 7)); } }
            foreach (var e in days) { byte[] d = of(e.Item1); if (e.Item2 < a || e.Item2 > b) continue; int i = (int)(e.Item2 - a).TotalDays; if (e.Item3) d[i >> 3] |= (byte)(1 << (i & 7)); else d[i >> 3] &= (byte)~(1 << (i & 7)); }
        }

        // a calendar that says years but has no service at its end is only good until its last day with trips
        private void Trim() { DateTime last = De.AddDays(-1); foreach (int s in new HashSet<int>(_tService)) for (int i = (int)(Ate - De).TotalDays; i >= 0; i--) if (On(s, i)) { DateTime d = De.AddDays(i); if (d > last) last = d; break; } if (last < Ate) Ate = last; }
        private bool On(int service, int day) { byte[] d = _days[service]; return day >= 0 && day >> 3 < d.Length && (d[day >> 3] >> (day & 7) & 1) == 1; }

        private static void Each(ZipArchive z, string name, bool must, CancellationToken stop, Action<Folha> row)
        {
            ZipArchiveEntry e = z.GetEntry(name); if (e == null) { if (must) throw new InvalidDataException(name); return; }
            using (Folha f = new Folha(e.Open())) while (f.Seguinte()) { stop.ThrowIfCancellationRequested(); row(f); }
        }

        internal static bool Dia(string s, out DateTime d) { return DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d); }
        private static bool Num(string s, out double v) { return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v); }
        internal static string Cor(string s) { s = (s ?? "").Trim().TrimStart('#').ToUpperInvariant(); return s.Length == 6 && s.All(c => c >= '0' && c <= '9' || c >= 'A' && c <= 'F') ? s : ""; }

        /// <summary>"AV. ALIADOS" as "Av. Aliados"; what is already written with small letters stays as it is.</summary>
        public static string Bonito(string s)
        {
            s = (s ?? "").Trim(); if (s.Length < 4 || s.Any(char.IsLower) || !s.Any(char.IsLetter)) return s; char[] c = s.ToLowerInvariant().ToCharArray(); bool first = true;
            for (int i = 0; i < c.Length; i++) { if (char.IsLetter(c[i])) { if (first) { int e = i; while (e < c.Length && char.IsLetter(c[e])) e++; string w = new string(c, i, e - i); bool roman = w.Length > 1 && w.All(k => k == 'i' || k == 'v' || k == 'x'); if (roman) for (int j = i; j < e; j++) c[j] = char.ToUpperInvariant(c[j]); else if (i == 0 || !(w == "de" || w == "da" || w == "do" || w == "das" || w == "dos" || w == "e")) c[i] = char.ToUpperInvariant(c[i]); } first = false; } else first = c[i] != '\'' && c[i] != 'º' && c[i] != 'ª'; }
            return new string(c);
        }

        // ---- the small file ----

        private void Write(string file, long[] keys)
        {
            using (FileStream s = new FileStream(file, FileMode.Create, FileAccess.Write)) using (BinaryWriter w = new BinaryWriter(s, Encoding.UTF8))
            {
                w.Write(Magic); w.Write(0L); w.Write(Rede); w.Write(Feito.Ticks); w.Write(De.Ticks); w.Write(Ate.Ticks);
                w.Write(Linhas.Count); foreach (Linha l in Linhas) { w.Write(l.Nome); w.Write(l.Longo); w.Write(l.Cor); w.Write(l.Texto); w.Write(l.Tipo); }
                w.Write(Paragens.Count); foreach (Paragem p in Paragens) { w.Write(p.Id); w.Write(p.Codigo); w.Write(p.Nome); w.Write(p.Lat); w.Write(p.Lon); w.Write(p.Desde); w.Write(p.Quantas); }
                w.Write(Destinos.Count); foreach (string d in Destinos) w.Write(d);
                w.Write(_days.Count); foreach (byte[] d in _days) { w.Write(d.Length); w.Write(d); }
                w.Write(_tLine.Length); for (int i = 0; i < _tLine.Length; i++) { w.Write(_tLine[i]); w.Write(_tService[i]); w.Write(_tHead[i]); w.Write(_tWay[i]); }
                w.Write(keys.Length); w.Flush(); long data = s.Position; foreach (long k in keys) w.Write(k); w.Flush(); s.Position = 4; w.Write(data);   // last, so that a file cut short is known for what it is
            }
            _file = file; _data = 0;
        }

        /// <summary>Null when the file is not one of ours, or not whole.</summary>
        public static Horario Abrir(string file)
        {
            try
            {
                using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536)) using (BinaryReader r = new BinaryReader(s, Encoding.UTF8))
                {
                    if (s.Length < 40 || r.ReadInt32() != Magic) return null; long data = r.ReadInt64(); if (data <= 0 || data > s.Length) return null;
                    Horario h = new Horario { _file = file, _data = data, Rede = r.ReadString(), Feito = new DateTime(r.ReadInt64()), De = new DateTime(r.ReadInt64()), Ate = new DateTime(r.ReadInt64()) };
                    for (int n = Many(r); n > 0; n--) h.Linhas.Add(new Linha { Nome = r.ReadString(), Longo = r.ReadString(), Cor = r.ReadString(), Texto = r.ReadString(), Tipo = r.ReadInt32() });
                    for (int n = Many(r); n > 0; n--) h.Paragens.Add(new Paragem { Id = r.ReadString(), Codigo = r.ReadString(), Nome = r.ReadString(), Lat = r.ReadDouble(), Lon = r.ReadDouble(), Desde = r.ReadInt32(), Quantas = r.ReadInt32() });
                    for (int n = Many(r); n > 0; n--) h.Destinos.Add(r.ReadString()); for (int n = Many(r); n > 0; n--) h._days.Add(r.ReadBytes(Many(r)));
                    int t = Many(r); h._tLine = new int[t]; h._tService = new int[t]; h._tHead = new int[t]; h._tWay = new byte[t]; for (int i = 0; i < t; i++) { h._tLine[i] = r.ReadInt32(); h._tService[i] = r.ReadInt32(); h._tHead[i] = r.ReadInt32(); h._tWay[i] = r.ReadByte(); }
                    h._count = Many(r); return s.Length == data + 8L * h._count ? h : null;
                }
            }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } catch (ArgumentException) { return null; } catch (FormatException) { return null; } catch (InvalidDataException) { return null; }
        }
        private static int Many(BinaryReader r) { int n = r.ReadInt32(); if (n < 0 || n > Limit * 2) throw new InvalidDataException(); return n; }

        private long[] Keys(int from, int count)
        {
            if (_data == 0) { Horario h = Abrir(_file); if (h == null) return new long[0]; _data = h._data; }
            byte[] b = new byte[count * 8]; int got = 0; using (FileStream s = File.OpenRead(_file)) { s.Position = _data + 8L * from; int k; while (got < b.Length && (k = s.Read(b, got, b.Length - got)) > 0) got += k; }
            long[] a = new long[got / 8]; Buffer.BlockCopy(b, 0, a, 0, a.Length * 8); return a;
        }

        // ---- the questions ----

        /// <summary>The next ones to leave. A day of service starts twelve hours before its noon, so that the days the clock changes count right, and goes on past midnight: 25:10 belongs to the day before.</summary>
        public List<Partida> Proximas(Paragem p, DateTime utc, TimeZoneInfo zone, int max)
        {
            List<Partida> all = new List<Partida>(); long[] keys = Keys(p.Desde, p.Quantas); DateTime today = TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.Utc, zone).Date;
            for (int d = -1; d <= 1; d++)
            {
                DateTime day = today.AddDays(d); int bit = (int)(day - De).TotalDays; if (day < De || day > Ate) continue;
                DateTime zero = TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(day.AddHours(12), DateTimeKind.Unspecified), zone, TimeZoneInfo.Utc).AddHours(-12); int from = (int)Math.Max(0, (utc - zero).TotalSeconds - 30), got = 0;
                int lo = 0, hi = keys.Length; while (lo < hi) { int m = (lo + hi) / 2; if ((int)(keys[m] >> 44) < from) lo = m + 1; else hi = m; }
                for (; lo < keys.Length && got < max; lo++) { if ((keys[lo] & 1) == 1) continue; int trip = (int)((uint)keys[lo] >> 1); if (!On(_tService[trip], bit)) continue; got++; all.Add(new Partida { Hora = zero.AddSeconds((int)(keys[lo] >> 44)), Linha = Linhas[_tLine[trip]], Destino = Destinos[_tHead[trip]], Viagem = trip, Origem = this }); }
            }
            return all.OrderBy(x => x.Hora).Take(max).ToList();
        }

        /// <summary>The lines that call at a stop in the next days, and where most of them go.</summary>
        public string Resumo(Paragem p, DateTime day)
        {
            int bit = (int)(day.Date - De).TotalDays; Dictionary<int, bool> on = new Dictionary<int, bool>(); List<string> lines = new List<string>(), to = new List<string>();
            foreach (long k in Keys(p.Desde, p.Quantas)) { if ((k & 1) == 1) continue; int t = (int)((uint)k >> 1), s = _tService[t]; bool soon; if (!on.TryGetValue(s, out soon)) { for (int d = Math.Max(0, bit); d < bit + 7 && !soon; d++) soon = On(s, d); on[s] = soon; } if (soon) { lines.Add(Linhas[_tLine[t]].Nome); to.Add(Destinos[_tHead[t]]); } }
            return Juntar(lines, to);
        }
        /// <summary>"202, 304 · Aliados, Santa Luzia"</summary>
        public static string Juntar(IEnumerable<string> lines, IEnumerable<string> to) { string a = string.Join(", ", Ordem(lines.Where(x => x.Length > 0).Distinct()).Take(8)), b = string.Join(", ", to.Where(x => x.Length > 0).GroupBy(x => x).OrderByDescending(x => x.Count()).Select(x => x.Key).Take(3)); return a.Length > 0 && b.Length > 0 ? a + " · " + b : a + b; }
        public static IEnumerable<string> Ordem(IEnumerable<string> s) { return s.OrderBy(x => { int i = 0; while (i < x.Length && x[i] >= '0' && x[i] <= '9') i++; return i == 0 || i > 8 ? int.MaxValue : int.Parse(x.Substring(0, i)); }).ThenBy(x => x, StringComparer.Ordinal); }

        /// <summary>All the stops of one trip, in the order it calls at them.</summary>
        public List<Passo> Percurso(int trip) { return Percursos(new[] { trip })[0]; }

        private List<Passo>[] Percursos(int[] trips)
        {
            Dictionary<int, int> want = new Dictionary<int, int>(); for (int i = 0; i < trips.Length; i++) want[trips[i]] = i; List<Passo>[] all = trips.Select(t => new List<Passo>()).ToArray(); if (_data == 0) Keys(0, 0); byte[] b = new byte[65536]; int stop = 0, at = 0;
            using (FileStream s = File.OpenRead(_file))
            {
                s.Position = _data; int have = 0, k; while ((k = s.Read(b, have, b.Length - have)) > 0) { have += k; int use = have / 8 * 8; for (int i = 0; i < use; i += 8, at++) { int w; if (!want.TryGetValue((int)(BitConverter.ToUInt32(b, i) >> 1), out w)) continue; while (stop < Paragens.Count - 1 && at >= Paragens[stop].Desde + Paragens[stop].Quantas) stop++; all[w].Add(new Passo { Paragem = stop, Segundos = BitConverter.ToInt32(b, i + 4) }); } have -= use; if (have > 0) Buffer.BlockCopy(b, use, b, 0, have); }
            }
            return all.Select(l => { l.Sort((x, y) => x.Segundos.CompareTo(y.Segundos)); foreach (Passo x in l) x.Segundos >>= 12; return l; }).ToArray();
        }

        /// <summary>The ways of a line, as pairs of its destination and its stops: for each direction and destination that still runs, its longest trip.</summary>
        public List<KeyValuePair<string, List<Passo>>> Sentidos(int line, DateTime day)
        {
            int bit = (int)(day.Date - De).TotalDays; var by = new Dictionary<int, List<int>>(); for (int t = 0; t < _tLine.Length; t++) if (_tLine[t] == line) { bool soon = false; for (int d = Math.Max(0, bit); d < bit + 8 && !soon; d++) soon = On(_tService[t], d); if (!soon) continue; int k = _tHead[t] * 2 + _tWay[t]; List<int> l; if (!by.TryGetValue(k, out l)) by[k] = l = new List<int>(); l.Add(t); }
            List<int> all = by.Values.SelectMany(l => l).ToList(); List<Passo>[] ways = all.Count == 0 ? new List<Passo>[0] : Percursos(all.ToArray()); var res = new List<KeyValuePair<string, List<Passo>>>(); int at = 0;
            foreach (var g in by) { List<Passo> best = null; foreach (int t in g.Value) { List<Passo> w = ways[at++]; if (best == null || w.Count > best.Count || w.Count == best.Count && w.Count > 0 && Math.Abs(w[0].Segundos - 43200) < Math.Abs(best[0].Segundos - 43200)) best = w; } if (best != null && best.Count > 1) res.Add(new KeyValuePair<string, List<Passo>>(Destinos[g.Key / 2], best)); }
            return res.OrderByDescending(x => x.Value.Count).Take(12).ToList();
        }

        public static double Metros(double a, double b, double c, double d) { double x = (d - b) * Math.PI / 180 * Math.Cos((a + c) * Math.PI / 360), y = (c - a) * Math.PI / 180; return Math.Sqrt(x * x + y * y) * 6371000; }

        /// <summary>Without accents, signs or capitals, to look for a name.</summary>
        public static string Simples(string s)
        {
            StringBuilder b = new StringBuilder(); foreach (char c in (s ?? "").ToLowerInvariant()) { int i = "áàâãäéèêëíìîïóòôõöúùûüçñ".IndexOf(c); char k = i < 0 ? c : "aaaaaeeeeiiiiooooouuuucn"[i]; if (char.IsLetterOrDigit(k)) b.Append(k); else if (b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' '); }
            return b.ToString().Trim();
        }
        public static bool Tem(string name, string[] words) { string s = " " + Simples(name); return words.All(w => s.Contains(" " + w)); }
        public static string[] Palavras(string s) { return Simples(s).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }
    }

    /// <summary>One of the text tables of the operator's file, read row by row without keeping any.</summary>
    internal sealed class Folha : IDisposable
    {
        private readonly Stream _s; private byte[] _b = new byte[65536]; private int _at, _have; private bool _end; private readonly Dictionary<string, int> _names = new Dictionary<string, int>(); private int[] _from = new int[32], _to = new int[32]; private bool[] _quoted = new bool[32]; private int _n;
        public long Lidos;

        public Folha(Stream s) { _s = s; if (Seguinte()) for (int i = 0; i < _n; i++) { string t = Texto(i).Trim().TrimStart('\uFEFF'); if (!_names.ContainsKey(t)) _names[t] = i; } }
        public void Dispose() { _s.Dispose(); }
        public int Coluna(string name) { int i; return _names.TryGetValue(name, out i) ? i : -1; }
        public string this[string name] { get { return Texto(Coluna(name)).Trim(); } }

        private bool More()
        {
            if (_end) return false; if (_at > 0) { Buffer.BlockCopy(_b, _at, _b, 0, _have - _at); for (int i = 0; i <= _n && i < _from.Length; i++) { _from[i] -= _at; _to[i] -= _at; } _have -= _at; _at = 0; }
            if (_have == _b.Length) { if (_b.Length > 4000000) throw new InvalidDataException("row"); Array.Resize(ref _b, _b.Length * 2); } int k = _s.Read(_b, _have, _b.Length - _have); if (k <= 0) { _end = true; return false; } _have += k; Lidos += k; return true;
        }

        public bool Seguinte()
        {
            while (true)
            {
                _n = 0; int i = _at; bool inside = false, any = false; _from[0] = i; _quoted[0] = false;
                while (true)
                {
                    if (i >= _have) { int was = _at; bool more = More(); i -= was - _at; if (more) continue; if (!any) return false; Close(i); _at = i; return true; }
                    byte c = _b[i]; if (c == '"') { inside = !inside; _quoted[_n] = true; any = true; }
                    else if (!inside && c == ',') { Close(i); if (_n == _from.Length) { Array.Resize(ref _from, _n * 2); Array.Resize(ref _to, _n * 2); Array.Resize(ref _quoted, _n * 2); } _from[_n] = i + 1; _quoted[_n] = false; any = true; }
                    else if (!inside && c == '\n') { if (!any) { _at = i + 1; break; } Close(i > _from[_n] && _b[i - 1] == '\r' ? i - 1 : i); _at = i + 1; return true; }
                    else if (c != '\r') any = true;
                    i++;
                }
            }
        }
        private void Close(int end) { _to[_n] = end; _n++; }

        public string Texto(int i)
        {
            if (i < 0 || i >= _n) return ""; string s = Encoding.UTF8.GetString(_b, _from[i], _to[i] - _from[i]); if (!_quoted[i]) return s;
            s = s.Trim(); if (s.Length > 1 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2); return s.Replace("\"\"", "\"");
        }
        public bool Igual(int i, string s) { if (i < 0 || i >= _n || _quoted[i] || _to[i] - _from[i] != s.Length) return false; for (int k = 0, a = _from[i]; k < s.Length; k++) if (_b[a + k] != s[k]) return false; return true; }
        public int Inteiro(int i) { if (i < 0 || i >= _n) return 0; int v = 0; for (int a = _from[i]; a < _to[i]; a++) if (_b[a] >= '0' && _b[a] <= '9' && v < 100000000) v = v * 10 + _b[a] - '0'; return v; }
        /// <summary>"25:10:00" in seconds; -1 when there is none.</summary>
        public int Hora(int i)
        {
            if (i < 0 || i >= _n) return -1; int v = 0, part = 0, digits = 0, total = 0;
            for (int a = _from[i]; a <= _to[i]; a++) { byte c = a < _to[i] ? _b[a] : (byte)':'; if (c >= '0' && c <= '9') { v = v * 10 + c - '0'; if (++digits > 3) return -1; } else if (c == ':') { if (digits == 0 || part > 2 || part > 0 && v > 59) return -1; total += v * (part == 0 ? 3600 : part == 1 ? 60 : 1); v = digits = 0; part++; } else if (c != ' ' && c != '"') return -1; }
            return part >= 2 && total < 360000 ? total : -1;
        }
    }
}

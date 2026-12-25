using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Web.Http;

namespace Transportes
{
    /// <summary>Porto Digital's open server: STCP as it really runs, Metro and CP by timetable. It promises nothing, so nobody waits long for it. Numbers and names only go out as they are, never the log.</summary>
    internal static class Online
    {
        private static readonly Uri Server = new Uri("https://otp.portodigital.pt/otp/routers/default/index/graphql"); private static HttpClient _http;
        internal static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private static async Task<JsonObject> AskAsync(string query, JsonObject values, int seconds)
        {
            if (_http == null) _http = new HttpClient(); JsonObject q = new JsonObject(); q["query"] = JsonValue.CreateStringValue(query); q["variables"] = values;
            using (CancellationTokenSource stop = new CancellationTokenSource(seconds * 1000)) using (HttpStringContent c = new HttpStringContent(q.Stringify(), Windows.Storage.Streams.UnicodeEncoding.Utf8, "application/json")) using (HttpResponseMessage a = await _http.PostAsync(Server, c).AsTask(stop.Token)) { a.EnsureSuccessStatusCode(); return JsonObject.Parse(await a.Content.ReadAsStringAsync().AsTask(stop.Token)).GetNamedObject("data"); }
        }
        private static string S(JsonObject o, string k) { IJsonValue v; return o.TryGetValue(k, out v) && v.ValueType == JsonValueType.String ? v.GetString() : ""; }
        private static double N(JsonObject o, string k) { IJsonValue v; return o.TryGetValue(k, out v) && v.ValueType == JsonValueType.Number ? v.GetNumber() : 0; }
        private static JsonObject O(IJsonValue v) { return v != null && v.ValueType == JsonValueType.Object ? v.GetObject() : new JsonObject(); }
        private static JsonObject O(JsonObject o, string k) { IJsonValue v; return o.TryGetValue(k, out v) ? O(v) : new JsonObject(); }
        private static IEnumerable<JsonObject> L(JsonObject o, string k) { IJsonValue v; return o.TryGetValue(k, out v) && v.ValueType == JsonValueType.Array ? v.GetArray().Select(O).ToList() : new List<JsonObject>(); }

        public static async Task<List<Partida>> PartidasAsync(Rede r, string stop, int max)
        {
            JsonObject v = new JsonObject(); v["i"] = JsonValue.CreateStringValue(r.Otp + ":" + stop); v["n"] = JsonValue.CreateNumberValue(max + 8);
            JsonObject d = O(await AskAsync("query($i:String!,$n:Int){stop(id:$i){name stoptimesWithoutPatterns(numberOfDepartures:$n,omitNonPickups:true){serviceDay scheduledDeparture realtimeDeparture realtime realtimeState headsign trip{gtfsId route{shortName longName color textColor type}}}}}", v, 8), "stop"); string name = Horario.Simples(S(d, "name")); List<Partida> all = new List<Partida>();
            foreach (JsonObject x in L(d, "stoptimesWithoutPatterns"))
            {
                JsonObject trip = O(x, "trip"), route = O(trip, "route"); IJsonValue f; bool live = x.TryGetValue("realtime", out f) && f.ValueType == JsonValueType.Boolean && f.GetBoolean(); string to = Horario.Bonito(S(x, "headsign")); if (Horario.Simples(to) == name) continue;   // it ends here: nobody gets in
                double day = N(x, "serviceDay"); all.Add(new Partida { Hora = Epoch.AddSeconds(day + N(x, live ? "realtimeDeparture" : "scheduledDeparture")), Prevista = Epoch.AddSeconds(day + N(x, "scheduledDeparture")), AoVivo = live, Suprimida = S(x, "realtimeState") == "CANCELED", Destino = to, ViagemId = S(trip, "gtfsId"), Linha = new Linha { Nome = S(route, "shortName"), Longo = Horario.Bonito(S(route, "longName")), Cor = Horario.Cor(S(route, "color")), Texto = Horario.Cor(S(route, "textColor")) } });
            }
            return all.OrderBy(p => p.Hora).Take(max).ToList();
        }

        /// <summary>The stops around a place; it only gets the place to about a hundred metres.</summary>
        public static async Task<List<Sitio>> PertoAsync(double lat, double lon, int metres)
        {
            JsonObject v = new JsonObject(); v["a"] = JsonValue.CreateNumberValue(Math.Round(lat, 3)); v["b"] = JsonValue.CreateNumberValue(Math.Round(lon, 3)); v["r"] = JsonValue.CreateNumberValue(metres + 100);
            JsonObject d = O(await AskAsync("query($a:Float!,$b:Float!,$r:Int!){stopsByRadius(lat:$a,lon:$b,radius:$r,first:60){edges{node{stop{gtfsId name lat lon routes{shortName} patterns{headsign}}}}}}", v, 10), "stopsByRadius"); return Sitios(L(d, "edges").Select(e => O(O(e, "node"), "stop")));
        }
        public static async Task<List<Sitio>> NomeAsync(string name) { JsonObject v = new JsonObject(); v["n"] = JsonValue.CreateStringValue(name); return Sitios(L(await AskAsync("query($n:String){stops(name:$n){gtfsId name lat lon routes{shortName} patterns{headsign}}}", v, 10), "stops").Take(60)); }

        private static List<Sitio> Sitios(IEnumerable<JsonObject> all)
        {
            List<Sitio> res = new List<Sitio>();
            foreach (JsonObject s in all) { string id = S(s, "gtfsId"); int c = id.IndexOf(':'); Rede r = c < 0 ? null : Redes.Todas.FirstOrDefault(x => x.Otp == id.Substring(0, c)); if (r == null) continue; res.Add(new Sitio { Rede = r.Id, Id = id.Substring(c + 1), Nome = Horario.Bonito(S(s, "name")), Lat = N(s, "lat"), Lon = N(s, "lon"), Linhas = Sitio.Juntar(L(s, "routes").Select(x => S(x, "shortName")), L(s, "patterns").Select(x => Horario.Bonito(S(x, "headsign")))) }); }
            return res.Where(x => x.Linhas.Length > 0).ToList();
        }

        public static async Task<List<Parada>> ViagemAsync(string trip)
        {
            JsonObject v = new JsonObject(); v["i"] = JsonValue.CreateStringValue(trip); JsonObject d = O(await AskAsync("query($i:String!){trip(id:$i){stoptimes{scheduledDeparture stop{gtfsId name}}}}", v, 10), "trip");
            return L(d, "stoptimes").Select(x => { JsonObject s = O(x, "stop"); string id = S(s, "gtfsId"); return new Parada { Id = id.Substring(id.IndexOf(':') + 1), Nome = Horario.Bonito(S(s, "name")), Hora = Parada.Escrever((int)N(x, "scheduledDeparture")) }; }).ToList();
        }
    }
}

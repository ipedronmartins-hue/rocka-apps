using System;
using System.Collections.Generic;
using System.Globalization;
using Windows.Data.Json;
using Windows.Devices.Geolocation;

namespace Mapas
{
    // one manoeuvre of a route: where it happens, what to do, and on which street
    public sealed class Step
    {
        public BasicGeoposition At;
        public string Type, Modifier, Street;
        public double Distance;   // metres of this step, from its manoeuvre to the next one
        public int Exit;          // roundabouts
        public int Index;         // of its point in the line

        public string Glyph
        {
            get
            {
                if (Type == "arrive") return "";
                if (Type == "roundabout" || Type == "rotary") return "";
                switch (Modifier)
                {
                    case "left": case "sharp left": return "";
                    case "right": case "sharp right": return "";
                    case "slight left": return "";
                    case "slight right": return "";
                    case "uturn": return "";
                    default: return "";
                }
            }
        }

        // in plain Portuguese; L() gives the other languages
        public string Text
        {
            get
            {
                string on = string.IsNullOrEmpty(Street) ? string.Empty : Geo.Part(" para ") + Street;
                switch (Type)
                {
                    case "depart": return Rocka.Lang.L("Segue") + (string.IsNullOrEmpty(Street) ? string.Empty : Geo.Part(" por ") + Street);
                    case "arrive": return Rocka.Lang.L("Chegaste ao destino");
                    case "roundabout": case "rotary": return Geo.Part("Na rotunda, sai na ") + (Rocka.Lang.English ? Math.Max(1, Exit).ToString() : Ordinal(Exit) + " saída") + on;   // "take exit 2"
                }
                switch (Modifier)
                {
                    case "left": return Rocka.Lang.L("Vira à esquerda") + on;
                    case "right": return Rocka.Lang.L("Vira à direita") + on;
                    case "sharp left": return Rocka.Lang.L("Vira bem à esquerda") + on;
                    case "sharp right": return Rocka.Lang.L("Vira bem à direita") + on;
                    case "slight left": return Rocka.Lang.L("Mantém-te à esquerda") + on;
                    case "slight right": return Rocka.Lang.L("Mantém-te à direita") + on;
                    case "uturn": return Rocka.Lang.L("Faz inversão de marcha") + on;
                    default: return Rocka.Lang.L("Continua em frente") + on;
                }
            }
        }

        private static string Ordinal(int n)
        {
            if (n < 1) n = 1;
            return n + "ª";
        }
    }

    public sealed class Route
    {
        public List<BasicGeoposition> Points = new List<BasicGeoposition>();
        public List<Step> Steps = new List<Step>();
        public double Distance, Duration;
        public bool Kept;   // drawn another day: the phone may be anywhere along it

        /// <summary>The first manoeuvre still ahead of a point.</summary>
        public int StepFrom(BasicGeoposition here)
        {
            int near = 1;
            double best = double.MaxValue;
            for (int i = 1; i < Points.Count; i++)
            {
                double d = Geo.ToSegment(here, Points[i - 1], Points[i]);
                if (d < best) { best = d; near = i; }
            }
            int step = Steps.FindIndex(s => s.Type != "depart" && s.Index >= near);
            return step < 0 ? Steps.Count - 1 : step;
        }

        // a BRouter GeoJSON answer: one LineString and its "voicehints" [point index, command, roundabout exit, metres to the next, angle]
        public static Route ParseBRouter(JsonObject root)
        {
            JsonArray features = root.GetNamedArray("features", new JsonArray());
            if (features.Count == 0) return null;
            JsonObject f = features[0].GetObject();
            JsonObject props = f.GetNamedObject("properties", new JsonObject());
            Route r = new Route
            {
                Distance = Num(props.GetNamedValue("track-length", JsonValue.CreateStringValue("0"))),
                Duration = Num(props.GetNamedValue("total-time", JsonValue.CreateStringValue("0")))
            };
            foreach (IJsonValue v in f.GetNamedObject("geometry").GetNamedArray("coordinates"))
            {
                JsonArray pair = v.GetArray();
                r.Points.Add(new BasicGeoposition { Longitude = pair[0].GetNumber(), Latitude = pair[1].GetNumber() });
            }
            if (r.Points.Count < 2) return r;
            r.Steps.Add(new Step { At = r.Points[0], Type = "depart" });
            if (props.ContainsKey("voicehints"))
                foreach (IJsonValue hv in props.GetNamedArray("voicehints"))
                {
                    JsonArray h = hv.GetArray();
                    if (h.Count < 3) continue;
                    int at = (int)h[0].GetNumber(), cmd = (int)h[1].GetNumber(), exit = (int)h[2].GetNumber();
                    if (at < 0 || at >= r.Points.Count) continue;
                    Step s = new Step { At = r.Points[at], Index = at, Type = "turn", Exit = exit, Distance = h.Count > 3 ? h[3].GetNumber() : 0 };
                    switch (cmd)
                    {
                        case 2: s.Modifier = "left"; break;
                        case 3: case 8: s.Modifier = "slight left"; break;
                        case 4: s.Modifier = "sharp left"; break;
                        case 5: s.Modifier = "right"; break;
                        case 6: case 9: s.Modifier = "slight right"; break;
                        case 7: s.Modifier = "sharp right"; break;
                        case 10: case 11: case 12: s.Modifier = "uturn"; break;
                        case 14: case 15: s.Type = "roundabout"; break;
                        default: s.Modifier = "straight"; break;
                    }
                    r.Steps.Add(s);
                }
            r.Steps.Add(new Step { At = r.Points[r.Points.Count - 1], Index = r.Points.Count - 1, Type = "arrive" });
            // each step's distance: from its manoeuvre to the next one, along the line
            for (int i = 0; i + 1 < r.Steps.Count; i++)
                if (r.Steps[i].Distance <= 0) r.Steps[i].Distance = Geo.Metres(r.Steps[i].At, r.Steps[i + 1].At);
            return r;
        }

        private static double Num(IJsonValue v)
        {
            double d;
            if (v.ValueType == JsonValueType.Number) return v.GetNumber();
            return double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        public static Route Parse(JsonObject route)
        {
            Route r = new Route { Distance = route.GetNamedNumber("distance", 0), Duration = route.GetNamedNumber("duration", 0) };
            foreach (IJsonValue v in route.GetNamedObject("geometry").GetNamedArray("coordinates"))
            {
                JsonArray pair = v.GetArray();
                r.Points.Add(new BasicGeoposition { Longitude = pair[0].GetNumber(), Latitude = pair[1].GetNumber() });
            }
            foreach (IJsonValue leg in route.GetNamedArray("legs", new JsonArray()))
                foreach (IJsonValue sv in leg.GetObject().GetNamedArray("steps", new JsonArray()))
                {
                    JsonObject s = sv.GetObject();
                    JsonObject m = s.GetNamedObject("maneuver");
                    JsonArray loc = m.GetNamedArray("location");
                    r.Steps.Add(new Step
                    {
                        At = new BasicGeoposition { Longitude = loc[0].GetNumber(), Latitude = loc[1].GetNumber() },
                        Type = m.GetNamedString("type", string.Empty),
                        Modifier = m.GetNamedString("modifier", string.Empty),
                        Exit = (int)m.GetNamedNumber("exit", 0),
                        Street = s.GetNamedString("name", string.Empty),
                        Distance = s.GetNamedNumber("distance", 0)
                    });
                }
            return r;
        }
    }

    internal static class Geo
    {
        /// <summary>A piece of a sentence, with its spaces at the ends: the lists of words hold it without them.</summary>
        public static string Part(string text)
        {
            string words = text.Trim();
            return text.Replace(words, Rocka.Lang.L(words));
        }

        public const double Earth = 6371000;

        public static double Metres(BasicGeoposition a, BasicGeoposition b)
        {
            double la1 = a.Latitude * Math.PI / 180, la2 = b.Latitude * Math.PI / 180;
            double dla = la2 - la1, dlo = (b.Longitude - a.Longitude) * Math.PI / 180;
            double h = Math.Sin(dla / 2) * Math.Sin(dla / 2) + Math.Cos(la1) * Math.Cos(la2) * Math.Sin(dlo / 2) * Math.Sin(dlo / 2);
            return 2 * Earth * Math.Asin(Math.Min(1, Math.Sqrt(h)));
        }

        // shortest distance from p to the segment a-b, on a flat local plane (fine at street scale)
        public static double ToSegment(BasicGeoposition p, BasicGeoposition a, BasicGeoposition b)
        {
            double k = Math.Cos(p.Latitude * Math.PI / 180);
            double ax = (a.Longitude - p.Longitude) * k, ay = a.Latitude - p.Latitude;
            double bx = (b.Longitude - p.Longitude) * k, by = b.Latitude - p.Latitude;
            double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
            double t = len == 0 ? 0 : Math.Max(0, Math.Min(1, -(ax * dx + ay * dy) / len));
            double x = ax + t * dx, y = ay + t * dy;
            return Math.Sqrt(x * x + y * y) * Math.PI / 180 * Earth;
        }

        public static double ToLine(BasicGeoposition p, List<BasicGeoposition> line)
        {
            double best = double.MaxValue;
            for (int i = 1; i < line.Count; i++) best = Math.Min(best, ToSegment(p, line[i - 1], line[i]));
            return best;
        }

        // a ring of points around a centre, for the accuracy circle
        public static List<BasicGeoposition> Circle(BasicGeoposition c, double radius)
        {
            List<BasicGeoposition> ring = new List<BasicGeoposition>();
            double dLat = radius / Earth * 180 / Math.PI, dLon = dLat / Math.Max(0.01, Math.Cos(c.Latitude * Math.PI / 180));
            for (int i = 0; i < 36; i++)
            {
                double a = i * Math.PI / 18;
                ring.Add(new BasicGeoposition { Latitude = c.Latitude + dLat * Math.Sin(a), Longitude = c.Longitude + dLon * Math.Cos(a) });
            }
            return ring;
        }

        public static string Distance(double metres)
        {
            CultureInfo pt = Rocka.Lingua.Culture;
            return metres < 950 ? (Math.Round(metres / 10) * 10) + " m" : (metres / 1000).ToString(metres < 20000 ? "0.0" : "0", pt) + " km";
        }

        public static string Duration(double seconds)
        {
            int minutes = (int)Math.Round(seconds / 60);
            if (minutes < 1) return Rocka.Lang.L("menos de 1 min");
            return minutes < 60 ? minutes + " min" : (minutes / 60) + " h " + (minutes % 60).ToString("00") + " min";
        }
    }
}

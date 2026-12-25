using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Devices.Geolocation;
using Windows.Storage;

namespace Mapas
{
    public sealed class Place
    {
        public string Name { get; set; }
        public string Where { get; set; }
        public double Lat, Lon;
        public string Far { get; set; }   // distance from where the phone is, for the saved list
    }

    public sealed class TrackPoint
    {
        public double Lat, Lon, Alt;
        public long Ticks;
        public BasicGeoposition Pos { get { return new BasicGeoposition { Latitude = Lat, Longitude = Lon }; } }
    }

    public sealed class Track
    {
        public string File;
        public long Start;
        public double Metres, Seconds;
        public List<TrackPoint> Points = new List<TrackPoint>();
        public string Name { get { return new DateTime(Start, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy · HH:mm"); } }
        public string Where { get { return Geo.Distance(Metres) + " · " + Geo.Duration(Seconds) + (Seconds > 0 ? " · " + (Metres / Seconds * 3.6).ToString("0.0") + " km/h" : string.Empty); } }
    }

    // a way drawn before, kept to be followed with no network
    public sealed class Way
    {
        public string File, Mode;
        public Place To;
        public double Distance, Duration;
        public DateTime When;
        public string Name { get { return To.Name; } }
        public string Where { get { return MainPage.ModeName(Mode) + ": " + Geo.Distance(Distance) + " · " + Geo.Duration(Duration); } }
        public string Far { get { return When.ToLocalTime().ToString("d MMM · HH:mm", Rocka.Lang.Dates); } }
    }

    // saved places (places.json) and recorded tracks (tracks\*.json), in LocalFolder; one write at a time, whole files
    internal static class Store
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly System.Threading.SemaphoreSlim Gate = new System.Threading.SemaphoreSlim(1, 1);
        public static readonly List<Place> Places = new List<Place>();
        private static Task _load;

        // one reading for everyone; one that failed is not kept, so the next to ask tries again. It throws: a list that could not be read is not empty
        public static Task LoadAsync()
        {
            if (_load == null || _load.IsFaulted) _load = LoadCore();
            return _load;
        }

        /// <summary>The file changed under us (a backup put back).</summary>
        public static Task ReadPlacesAgainAsync() { _load = null; return LoadAsync(); }

        private static async Task LoadCore()
        {
            List<Place> read = await Rocka.Guarda.ListAsync("places.json", o => new Place { Name = o.GetNamedString("n", string.Empty), Where = o.GetNamedString("w", string.Empty), Lat = o.GetNamedNumber("a", 0), Lon = o.GetNamedNumber("o", 0) });
            Places.Clear();
            Places.AddRange(read);
        }

        private static async Task WriteAsync(StorageFolder folder, string name, string text)
        {
            await Gate.WaitAsync();
            try
            {
                StorageFile tmp = await folder.CreateFileAsync(name + ".tmp", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(tmp, text);
                StorageFile old = await folder.TryGetItemAsync(name) as StorageFile;
                if (old != null) await tmp.MoveAndReplaceAsync(old);
                else await tmp.RenameAsync(name, NameCollisionOption.ReplaceExisting);
            }
            finally { Gate.Release(); }
        }

        public static async Task SavePlacesAsync()
        {
            await LoadAsync();
            JsonArray a = new JsonArray();
            foreach (Place p in Places)
            {
                JsonObject o = new JsonObject();
                o["n"] = JsonValue.CreateStringValue(p.Name ?? string.Empty);
                o["w"] = JsonValue.CreateStringValue(p.Where ?? string.Empty);
                o["a"] = JsonValue.CreateNumberValue(p.Lat);
                o["o"] = JsonValue.CreateNumberValue(p.Lon);
                a.Add(o);
            }
            try { await Rocka.Guarda.WriteAsync("places.json", a.Stringify()); }
            catch (Exception) { _load = null; throw; }   // not kept: the list goes back to what the file has
        }

        public static bool IsSaved(Place p) { return p != null && Places.Any(x => Math.Abs(x.Lat - p.Lat) < 1e-5 && Math.Abs(x.Lon - p.Lon) < 1e-5); }

        // ---- places found before: for the search box, and when there is no network ----

        public static List<Place> Recent;

        public static async Task LoadRecentAsync()
        {
            if (Recent != null) return;
            List<Place> read;
            try { read = await Rocka.Guarda.ListAsync("recentes.json", o => new Place { Name = o.GetNamedString("n", string.Empty), Where = o.GetNamedString("w", string.Empty), Lat = o.GetNamedNumber("a", 0), Lon = o.GetNamedNumber("o", 0) }); }
            catch (Exception) { read = new List<Place>(); }
            Recent = Recent ?? read;
        }

        public static async Task AddRecentAsync(Place p)
        {
            await LoadRecentAsync();
            Recent.RemoveAll(x => Math.Abs(x.Lat - p.Lat) < 1e-5 && Math.Abs(x.Lon - p.Lon) < 1e-5);
            Recent.Insert(0, p);
            if (Recent.Count > 30) Recent.RemoveRange(30, Recent.Count - 30);
            JsonArray a = new JsonArray();
            foreach (Place r in Recent) a.Add(PlaceJson(r));
            try { await Rocka.Guarda.WriteAsync("recentes.json", a.Stringify()); } catch (Exception) { }   // only a convenience
        }

        private static JsonObject PlaceJson(Place p)
        {
            JsonObject o = new JsonObject();
            o["n"] = JsonValue.CreateStringValue(p.Name ?? string.Empty);
            o["w"] = JsonValue.CreateStringValue(p.Where ?? string.Empty);
            o["a"] = JsonValue.CreateNumberValue(p.Lat);
            o["o"] = JsonValue.CreateNumberValue(p.Lon);
            return o;
        }

        /// <summary>Saved and recent places with those words in the name or address; all of them when there are none.</summary>
        public static async Task<List<Place>> KnownAsync(string words)
        {
            try { await LoadAsync(); } catch (Exception) { }
            await LoadRecentAsync();
            CompareInfo ci = Inv.CompareInfo;
            string[] parts = (words ?? string.Empty).Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            return Places.Concat(Recent.Where(r => !IsSaved(r)))
                .Where(p => parts.All(w => ci.IndexOf(p.Name + " " + p.Where, w, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)).Take(20).ToList();
        }

        // ---- the last ways drawn, as BRouter answered them: they guide with no network ----

        private const int WaysKept = 20;

        private static async Task<StorageFolder> WaysAsync() { return await ApplicationData.Current.LocalFolder.CreateFolderAsync("caminhos", CreationCollisionOption.OpenIfExists); }

        public static async Task SaveWayAsync(Place to, string mode, Route r, string answer)
        {
            JsonObject o = PlaceJson(to);
            o["m"] = JsonValue.CreateStringValue(mode);
            o["d"] = JsonValue.CreateNumberValue(r.Distance);
            o["t"] = JsonValue.CreateNumberValue(r.Duration);
            o["q"] = JsonValue.CreateStringValue(DateTime.UtcNow.Ticks.ToString(Inv));
            o["g"] = JsonValue.CreateStringValue(answer);
            StorageFolder dir = await WaysAsync();
            // one for each place, manner and corner it starts from: drawn again from there, it takes the older one's place
            string name = (to.Lat.ToString("0.0000", Inv) + "_" + to.Lon.ToString("0.0000", Inv) + "_" + mode + "_" + r.Points[0].Latitude.ToString("0.00", Inv) + "_" + r.Points[0].Longitude.ToString("0.00", Inv)) + ".json";
            await WriteAsync(dir, name, o.Stringify());
            List<Way> all = await WaysListAsync();
            foreach (Way old in all.Skip(WaysKept)) await DeleteWayAsync(old);
        }

        public static async Task<List<Way>> WaysListAsync()
        {
            List<Way> list = new List<Way>();
            foreach (StorageFile f in await (await WaysAsync()).GetFilesAsync())
            {
                if (!f.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    JsonObject o = JsonObject.Parse(await FileIO.ReadTextAsync(f));
                    list.Add(new Way
                    {
                        File = f.Name, Mode = o.GetNamedString("m", "car"), Distance = o.GetNamedNumber("d", 0), Duration = o.GetNamedNumber("t", 0),
                        When = new DateTime(long.Parse(o.GetNamedString("q", "0"), Inv), DateTimeKind.Utc),
                        To = new Place { Name = o.GetNamedString("n", string.Empty), Where = o.GetNamedString("w", string.Empty), Lat = o.GetNamedNumber("a", 0), Lon = o.GetNamedNumber("o", 0) }
                    });
                }
                catch (Exception) { }   // damaged: it can be drawn again
            }
            return list.OrderByDescending(w => w.When).ToList();
        }

        /// <summary>The way itself; null when it cannot be read.</summary>
        public static async Task<Route> OpenWayAsync(Way w)
        {
            StorageFile f = await (await WaysAsync()).TryGetItemAsync(w.File) as StorageFile;
            if (f == null) return null;
            string text = await FileIO.ReadTextAsync(f);
            return await Task.Run(() =>
            {
                try
                {
                    Route r = Route.ParseBRouter(JsonObject.Parse(JsonObject.Parse(text).GetNamedString("g")));
                    if (r == null || r.Points.Count < 2) return null;
                    r.Kept = true;
                    return r;
                }
                catch (Exception) { return null; }
            });
        }

        public static async Task DeleteWayAsync(Way w)
        {
            StorageFile f = await (await WaysAsync()).TryGetItemAsync(w.File) as StorageFile;
            if (f != null) await f.DeleteAsync();
        }

        // ---- tracks ----

        private static async Task<StorageFolder> TracksAsync() { return await ApplicationData.Current.LocalFolder.CreateFolderAsync("tracks", CreationCollisionOption.OpenIfExists); }

        public static async Task SaveTrackAsync(Track t)
        {
            JsonObject o = new JsonObject();
            o["s"] = JsonValue.CreateNumberValue(t.Start);
            o["m"] = JsonValue.CreateNumberValue(t.Metres);
            o["d"] = JsonValue.CreateNumberValue(t.Seconds);
            StringBuilder pts = new StringBuilder();
            foreach (TrackPoint p in t.Points) pts.Append(p.Lat.ToString("0.000000", Inv)).Append(',').Append(p.Lon.ToString("0.000000", Inv)).Append(',').Append(p.Alt.ToString("0", Inv)).Append(',').Append(p.Ticks).Append(';');
            o["p"] = JsonValue.CreateStringValue(pts.ToString());
            t.File = t.File ?? (t.Start + ".json");
            await WriteAsync(await TracksAsync(), t.File, o.Stringify());
        }

        public static async Task<List<Track>> TracksListAsync()
        {
            List<Track> list = new List<Track>();
            foreach (StorageFile f in await (await TracksAsync()).GetFilesAsync())
            {
                if (!f.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                Track t = await ReadTrackAsync(f);
                if (t != null) list.Add(t);
            }
            return list.OrderByDescending(t => t.Start).ToList();
        }

        private static async Task<Track> ReadTrackAsync(StorageFile f)
        {
            try
            {
                JsonObject o = JsonObject.Parse(await FileIO.ReadTextAsync(f));
                Track t = new Track { File = f.Name, Start = (long)o.GetNamedNumber("s", 0), Metres = o.GetNamedNumber("m", 0), Seconds = o.GetNamedNumber("d", 0) };
                foreach (string part in o.GetNamedString("p", string.Empty).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] v = part.Split(',');
                    if (v.Length < 4) continue;
                    t.Points.Add(new TrackPoint { Lat = double.Parse(v[0], Inv), Lon = double.Parse(v[1], Inv), Alt = double.Parse(v[2], Inv), Ticks = long.Parse(v[3], Inv) });
                }
                return t;
            }
            catch (Exception) { return null; }
        }

        public static async Task DeleteTrackAsync(Track t)
        {
            StorageFile f = await (await TracksAsync()).TryGetItemAsync(t.File) as StorageFile;
            if (f != null) await f.DeleteAsync();
        }

        /// <summary>The track as GPX in the phone's Downloads; the file's name.</summary>
        public static async Task<string> ExportGpxAsync(Track t)
        {
            StringBuilder g = new StringBuilder();
            g.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<gpx version=\"1.1\" creator=\"Mapas\" xmlns=\"http://www.topografix.com/GPX/1/1\">\n<trk><name>")
             .Append(t.Name).Append("</name><trkseg>\n");
            foreach (TrackPoint p in t.Points)
                g.Append("<trkpt lat=\"").Append(p.Lat.ToString("0.000000", Inv)).Append("\" lon=\"").Append(p.Lon.ToString("0.000000", Inv)).Append("\"><ele>")
                 .Append(p.Alt.ToString("0", Inv)).Append("</ele><time>").Append(new DateTime(p.Ticks, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", Inv)).Append("</time></trkpt>\n");
            g.Append("</trkseg></trk>\n</gpx>\n");
            StorageFile f = await Windows.Storage.DownloadsFolder.CreateFileAsync("percurso_" + new DateTime(t.Start, DateTimeKind.Utc).ToLocalTime().ToString("yyyyMMdd_HHmm") + ".gpx", CreationCollisionOption.GenerateUniqueName);
            await FileIO.WriteTextAsync(f, g.ToString());
            return f.Name;
        }
    }
}

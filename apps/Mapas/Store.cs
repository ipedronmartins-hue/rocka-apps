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

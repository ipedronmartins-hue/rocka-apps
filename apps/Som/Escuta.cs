using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Som
{
    /// <summary>What was heard and where each episode stopped, kept on this phone only ("continuar a ouvir" and "recentes").</summary>
    internal static class Escuta
    {
        public sealed class Heard { public Track Track; public double At, Length; public long When; public bool Done; }

        private const string FileName = "escuta.json";
        private const int Most = 150;
        private static List<Heard> _all;
        private static readonly SemaphoreSlim Loading = new SemaphoreSlim(1, 1), Writing = new SemaphoreSlim(1, 1);
        private static int _version, _written;

        private static async Task<List<Heard>> AllAsync()
        {
            if (_all != null) return _all;
            await Loading.WaitAsync();
            try
            {
                if (_all == null)
                    _all = await Rocka.Guarda.ListAsync(FileName, o => new Heard { Track = Track.FromJson(o), At = o.GetNamedNumber("at", 0), Length = o.GetNamedNumber("len", 0), When = (long)o.GetNamedNumber("w", 0), Done = o.GetNamedBoolean("done", false) });
                return _all;
            }
            finally { Loading.Release(); }
        }

        private static bool Same(Track a, Track b) { return a.Kind == b.Kind && a.Id == b.Id; }

        /// <summary>Writes down that this plays, and where it is. Never throws: hearing matters more than the list.</summary>
        public static async Task NoteAsync(Track t, double at, double length, bool done, bool keep)
        {
            try
            {
                List<Heard> all = await AllAsync();
                lock (all)
                {
                    Heard h = all.FirstOrDefault(x => Same(x.Track, t));
                    if (h == null) h = new Heard();
                    else all.Remove(h);
                    h.Track = t; h.At = done ? 0 : at; h.Done = done; h.When = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    if (length > 0) h.Length = length;
                    all.Insert(0, h);
                    if (all.Count > Most) all.RemoveRange(Most, all.Count - Most);
                    _version++;
                }
                if (keep) await KeepAsync();
            }
            catch (Exception ex) { Rocka.Falhas.Write("escuta", ex, null); }
        }

        /// <summary>Puts the list in its file, when something changed since the last time.</summary>
        public static async Task KeepAsync()
        {
            List<Heard> all = _all;
            if (all == null) return;
            await Writing.WaitAsync();
            try
            {
                int version;
                JsonArray a = new JsonArray();
                lock (all)
                {
                    version = _version;
                    if (version == _written) return;
                    foreach (Heard h in all)
                    {
                        JsonObject o = h.Track.ToJson();
                        o["at"] = JsonValue.CreateNumberValue(Math.Round(h.At)); o["len"] = JsonValue.CreateNumberValue(Math.Round(h.Length));
                        o["w"] = JsonValue.CreateNumberValue(h.When); o["done"] = JsonValue.CreateBooleanValue(h.Done);
                        a.Add(o);
                    }
                }
                await Rocka.Guarda.WriteAsync(FileName, a.Stringify());
                _written = version;
            }
            finally { Writing.Release(); }
        }

        /// <summary>The second where this episode stopped; 0 when new, finished, or almost at its end.</summary>
        public static async Task<double> StoppedAtAsync(Track t)
        {
            try
            {
                List<Heard> all = await AllAsync();
                lock (all)
                {
                    Heard h = all.FirstOrDefault(x => Same(x.Track, t));
                    return h == null || h.Done || h.Length > 0 && h.At > h.Length - 20 ? 0 : h.At;
                }
            }
            catch (Exception) { return 0; }
        }

        public static async Task<List<Heard>> ListAsync()
        {
            List<Heard> all = await AllAsync();
            lock (all) return all.ToList();
        }

        public static async Task RemoveAsync(Track t)
        {
            List<Heard> all = await AllAsync();
            lock (all) { all.RemoveAll(x => Same(x.Track, t)); _version++; }
            await KeepAsync();
        }
    }
}

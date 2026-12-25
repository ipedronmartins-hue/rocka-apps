using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.AccessCache;

namespace Documentos
{
    /// <summary>One document opened before, with the place where it was left.</summary>
    public sealed class Recente
    {
        internal string Chave, Nome; internal int Onde, De; internal DateTime Quando;
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        internal string Tipo { get { return Path.GetExtension(Nome).TrimStart('.').ToUpperInvariant(); } }
        public string Titulo { get { return Path.GetFileNameWithoutExtension(Nome); } }
        public string Letra { get { return Tipo.Length > 4 ? Tipo.Substring(0, 4) : Tipo; } }
        public string Nota { get { string day = Quando.Date == DateTime.Today ? T("hoje", "today") : Quando.Date == DateTime.Today.AddDays(-1) ? T("ontem", "yesterday") : Quando.ToString("d"); return De > 1 && Tipo == "PDF" ? day + " · " + T("página ", "page ") + (Onde + 1) + T(" de ", " of ") + De : day; } }
        public Windows.UI.Xaml.Media.Brush Pincel { get { return new Windows.UI.Xaml.Media.SolidColorBrush(Tipo == "PDF" ? Windows.UI.Color.FromArgb(255, 0xA4, 0x26, 0x2C) : Tipo.StartsWith("DOC") ? Windows.UI.Color.FromArgb(255, 0x2B, 0x57, 0x9A) : Tipo.StartsWith("XLS") || Tipo.EndsWith("SV") ? Windows.UI.Color.FromArgb(255, 0x10, 0x7C, 0x41) : Tipo.StartsWith("PPT") ? Windows.UI.Color.FromArgb(255, 0xC4, 0x3E, 0x1C) : Windows.UI.Color.FromArgb(255, 0x5D, 0x5A, 0x58)); } }
        public override string ToString() { return Titulo + ", " + Letra + ", " + Nota; }   // for the narrator
    }

    /// <summary>The last documents. Only the way to them is kept, never a copy.</summary>
    internal static class Recentes
    {
        private const int Most = 40; private static List<Recente> _all;
        private static string File { get { return Path.Combine(ApplicationData.Current.LocalFolder.Path, "recentes.json"); } }

        public static List<Recente> Todos
        {
            get
            {
                if (_all != null) return _all;
                _all = new List<Recente>();
                try
                {
                    string from = System.IO.File.Exists(File) ? File : File + ".tmp";   // it stopped between the two
                    if (System.IO.File.Exists(from)) foreach (IJsonValue v in JsonArray.Parse(System.IO.File.ReadAllText(from))) { JsonObject o = v.GetObject(); _all.Add(new Recente { Chave = o.GetNamedString("k"), Nome = o.GetNamedString("n"), Onde = (int)o.GetNamedNumber("p", 0), De = (int)o.GetNamedNumber("c", 0), Quando = new DateTime((long)o.GetNamedNumber("t", 0) * 10000000L, DateTimeKind.Local) }); }
                }
                catch (Exception) { }   // a broken list is an empty one
                return _all;
            }
        }

        public static void Guardar()
        {
            try
            {
                JsonArray a = new JsonArray();
                foreach (Recente r in Todos) { JsonObject o = new JsonObject(); o["k"] = JsonValue.CreateStringValue(r.Chave); o["n"] = JsonValue.CreateStringValue(r.Nome); o["p"] = JsonValue.CreateNumberValue(r.Onde); o["c"] = JsonValue.CreateNumberValue(r.De); o["t"] = JsonValue.CreateNumberValue(r.Quando.Ticks / 10000000L); a.Add(o); }
                string tmp = File + ".tmp"; System.IO.File.WriteAllText(tmp, a.Stringify()); if (System.IO.File.Exists(File)) System.IO.File.Delete(File); System.IO.File.Move(tmp, File);
            }
            catch (Exception) { }
        }

        /// <summary>This document goes to the top; the place where it was left comes with it.</summary>
        public static async Task<Recente> JuntarAsync(StorageFile f)
        {
            Recente r = null;
            foreach (Recente x in Todos.Where(x => x.Nome == f.Name).ToList())
                try { StorageFile old = await StorageApplicationPermissions.FutureAccessList.GetFileAsync(x.Chave, AccessCacheOptions.FastLocationsOnly | AccessCacheOptions.SuppressAccessTimeUpdate); if (old.IsEqual(f)) { r = x; break; } } catch (Exception) { }
            if (r == null)
            {
                r = new Recente { Nome = f.Name };
                try { r.Chave = StorageApplicationPermissions.FutureAccessList.Add(f); } catch (Exception) { r.Chave = null; return r; }   // some apps lend a file only for now: it is shown, and not listed
            }
            Todos.Remove(r); r.Quando = DateTime.Now; Todos.Insert(0, r);
            while (Todos.Count > Most) Tirar(Todos[Todos.Count - 1]);
            Guardar(); return r;
        }

        public static void Tirar(Recente r) { Todos.Remove(r); try { StorageApplicationPermissions.FutureAccessList.Remove(r.Chave); } catch (Exception) { } Guardar(); }
        public static async Task<StorageFile> AbrirAsync(Recente r) { return await StorageApplicationPermissions.FutureAccessList.GetFileAsync(r.Chave); }
    }
}

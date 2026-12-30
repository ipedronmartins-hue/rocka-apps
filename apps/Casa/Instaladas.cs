using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Core;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;

namespace Casa
{
    /// <summary>
    /// Every other app on the phone, Windows' own included, so that the home is a whole start and not only the one of our set. The phone gives the list
    /// only to an app that has packageQuery; when it does not, the home stays with what it knows. Those that come with Windows are drawn with our icons.
    /// </summary>
    internal static class Instaladas
    {
        // the package's name, the icon, and the end of the app's id where one package has two (the mail and the calendar)
        private static readonly string[][] Vestir =
        {
            new[] { "microsoft.windowscommunicationsapps", "correio", "mail" }, new[] { "microsoft.windowscommunicationsapps", "calendario", "calendar" }, new[] { "microsoft.microsoftedge", "edge" }, new[] { "microsoft.windowsstore", "lojaw" },
            new[] { "microsoft.windows.photos", "fotosw" }, new[] { "microsoft.windowscamera", "camaraw" }, new[] { "microsoft.zunemusic", "musicaw" }, new[] { "microsoft.zunevideo", "filmes" }, new[] { "microsoft.windowsmaps", "mapasw" }, new[] { "microsoft.bingweather", "tempow" },
            new[] { "microsoft.bingnews", "noticiasw" }, new[] { "microsoft.microsoftskydrive", "nuvemw" }, new[] { "microsoft.office.onenote", "caderno" }, new[] { "microsoft.office.word", "word" }, new[] { "microsoft.office.excel", "excel" }, new[] { "microsoft.office.powerpoint", "diapositivos" },
            new[] { "microsoft.windowssoundrecorder", "gravador" }, new[] { "microsoft.microsoftwallet", "carteira" }, new[] { "microsoft.wallet", "carteira" }, new[] { "microsoft.xboxapp", "jogos" }, new[] { "microsoft.translator10beta", "tradutor" }, new[] { "microsoft.mspodcast", "podcasts" },
            new[] { "microsoft.getstarted", "dicas" }, new[] { "microsoft.windows.fileexplorer", "pasta" }, new[] { "c5e2524a-ea46-4f67-841f-6a9465d9d515", "pasta" }, new[] { "microsoft.blockandfilter", "filtro" }, new[] { "windows.contactsupport", "ajuda" }, new[] { "contactsupport", "ajuda" }, new[] { "microsoft.desktopappinstaller", "instalador" },
            new[] { "rocka.hub", "hub" }, new[] { "rocka.loja", "loja" }, new[] { "rocka.social", "social" }, new[] { "rocka.camara", "camara" }, new[] { "rocka.galeria", "galeria" }, new[] { "rocka.trinco", "trinco" }, new[] { "rocka.bloqueio", "trinco" }
        };
        // these are in the list already, by an address of their own
        private static readonly HashSet<string> Ja = new HashSet<string> { "microsoft.commsphone", "microsoft.messaging", "microsoft.people", "microsoft.windowsalarms", "microsoft.windowscalculator", "windows.immersivecontrolpanel", "microsoft.windows.systemsettings", "2a4e62d8-8809-4787-89f8-69d0f01654fb", "rocka.casa" };
        // pieces of Windows that other apps open and nobody opens by hand: the phone hands them over with the rest, and they do not start. Its own Cortana too: Aura took her place
        private static readonly HashSet<string> Pecas = new HashSet<string> { "microsoft.aad.brokerplugin", "microsoft.accountscontrol", "microsoft.bioenrollment", "microsoft.cloudexperiencehost", "microsoft.devicesflow", "microsoft.lockapp", "microsoft.windows.assignedaccesslockapp", "microsoft.printdialog", "microsoft.tonepicker",
            "microsoft.storepurchaseapp", "windows.purchasedialog", "microsoft.xboxidentityprovider", "microsoft.windows.contentdeliverymanager", "microsoft.windows.cortana", "microsoft.nearbynumbers", "microsoft.wallet", "906beeda-b7e6-4ddc-ba8d-ad5031223ef9", "1527c705-839a-4832-9118-54d4bd6a0c89", "e2a4f912-2574-4a75-9bb0-0d023378592b" };
        private static bool Peca(string name, string family) { Guid g; return Pecas.Contains(name) || family.EndsWith("_cw5n1h2txyewy", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(name, out g) && !Vestir.Any(x => x[0] == name); }

        /// <summary>The places, among the package's apps, of the ones whose own file says they stay out of the list of apps. None when that file is not given or counts other apps than the phone did.</summary>
        private static async Task<HashSet<int>> ForaAsync(Package p, List<string> names)
        {
            int count = names.Count;             HashSet<int> l = new HashSet<int>();
            try
            {
                StorageFile f = await p.InstalledLocation.GetFileAsync("AppxManifest.xml"); System.Xml.Linq.XDocument x; using (Stream s = await f.OpenStreamForReadAsync()) x = await Task.Run(() => System.Xml.Linq.XDocument.Load(s));
                List<System.Xml.Linq.XElement> apps = x.Descendants().Where(e => e.Name.LocalName == "Application").ToList(); if (apps.Count != count) return l;
                for (int i = 0; i < apps.Count; i++)
                {
                    // the order is the file's as far as is known: a name written there that is not the one the phone gave says it is not, and then nothing is hidden
                    string said = apps[i].Elements().Where(e => e.Name.LocalName == "VisualElements").SelectMany(e => e.Attributes()).Where(a => a.Name.LocalName == "DisplayName").Select(a => a.Value).FirstOrDefault();
                    if (count > 1 && said != null && !said.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) && said != names[i]) return new HashSet<int>();
                    if (apps[i].Elements().Where(e => e.Name.LocalName == "VisualElements").SelectMany(e => e.Attributes()).Any(a => a.Name.LocalName == "AppListEntry" && a.Value == "none")) l.Add(i);
                }
            }
            catch (Exception) { }
            return l;
        }

        internal static List<Coisa> Todas = new List<Coisa>();
        private static readonly Dictionary<string, AppListEntry> Entradas = new Dictionary<string, AppListEntry>();
        private static DateTimeOffset _at;

        private static Task<bool> _reading;

        // the list of the last time, so that the home and every app are there at once: the phone takes seconds to tell
        private static string Ficheiro { get { return Path.Combine(ApplicationData.Current.LocalFolder.Path, "apps.txt"); } }
        internal static void Lembradas()
        {
            try { if (Todas.Count == 0 && File.Exists(Ficheiro)) Todas = File.ReadAllLines(Ficheiro).Select(x => x.Split('\t')).Where(p => p.Length == 4 && p[0].StartsWith("@", StringComparison.Ordinal) && p[0].IndexOf('!') > 1).Select(p => new Coisa { Chave = p[0], Nome = p[1], Outras = p[2], Desenho = p[3].Length > 0 ? p[3] : null, Endereco = string.Empty }).ToList(); }
            catch (Exception) { }
        }
        private static void Guardar()
        {
            try { File.WriteAllLines(Ficheiro, Todas.Select(c => string.Join("\t", new[] { c.Chave, c.Nome, c.Outras, c.Desenho ?? string.Empty }.Select(x => x.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '))))); } catch (Exception) { }
        }

        /// <summary>True when the list changed. Asked at most every ten minutes, for it takes a while on a phone; who asks meanwhile waits for the same answer.</summary>
        internal static Task<bool> LerAsync()
        {
            if (App.Simples) return Task.FromResult(false);
            if (_reading != null) return _reading;
            if (_at != default(DateTimeOffset) && DateTimeOffset.UtcNow - _at < TimeSpan.FromMinutes(10)) return Task.FromResult(false);
            Task<bool> t = TudoAsync(); if (!t.IsCompleted) _reading = t; return t;
        }
        private static async Task<bool> TudoAsync()
        {
            try
            {
                await Task.Yield();   // so that _reading is set before anything ends
                Dictionary<string, AppListEntry> found = new Dictionary<string, AppListEntry>(); List<Coisa> l = await DeAsync(null, found);
                bool changed = !l.Select(c => c.Chave + c.Nome).OrderBy(x => x).SequenceEqual(Todas.Select(c => c.Chave + c.Nome).OrderBy(x => x));
                foreach (KeyValuePair<string, AppListEntry> e in found) Entradas[e.Key] = e.Value;
                if (changed) { Todas = l; Guardar(); } _at = DateTimeOffset.UtcNow; return changed;
            }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "packages"); return false; }
            finally { _reading = null; }
        }

        /// <summary>One app by its key, without waiting for the whole phone: what a tile on Windows' start screen stands for.</summary>
        internal static async Task<Coisa> AcharAsync(string key)
        {
            try { Dictionary<string, AppListEntry> found = new Dictionary<string, AppListEntry>(); Coisa c = (await DeAsync(key.Substring(1, key.IndexOf('!') - 1), found)).FirstOrDefault(x => x.Chave == key); if (c != null) Entradas[key] = found[key]; return c; }
            catch (Exception ex) { Rocka.Falhas.Write("casa", ex, "package"); return null; }
        }

        // the apps of one package, or of all
        private static async Task<List<Coisa>> DeAsync(string only, Dictionary<string, AppListEntry> found)
        {
            List<Coisa> l = new List<Coisa>();
            List<Package> all = await Task.Run(() => { var pm = new Windows.Management.Deployment.PackageManager(); return (only == null ? pm.FindPackagesForUser(string.Empty) : pm.FindPackagesForUser(string.Empty, only)).Where(p => { try { return !p.IsFramework && !p.IsResourcePackage; } catch (Exception) { return false; } }).ToList(); });
            HashSet<string> ours = new HashSet<string>(Coisas.Nossas.Where(c => c.Familia != null).Select(c => c.Familia), StringComparer.OrdinalIgnoreCase);
            foreach (Package p in all)
            {
                try
                {
                    string family = p.Id.FamilyName, name = p.Id.Name.ToLowerInvariant(); if (ours.Contains(family) || Ja.Contains(name) || Peca(name, family)) continue;
                    IReadOnlyList<AppListEntry> entries = await p.GetAppListEntriesAsync(); if (entries.Count == 0) continue; HashSet<int> hidden = await ForaAsync(p, entries.Select(e => e.DisplayInfo.DisplayName).ToList()); HashSet<string> titles = new HashSet<string>();
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (hidden.Contains(i)) continue; AppListEntry e = entries[i]; string title = e.DisplayInfo.DisplayName; if (string.IsNullOrWhiteSpace(title) || title.StartsWith("ms-resource:", StringComparison.Ordinal) || !titles.Add(title) && name == "microsoft.microsoftedge") continue;   // Edge comes three times: itself and two pieces with its name
                        // the id of the app inside the package is not given on this Windows: its place in the package is enough to find it again
                        string key = "@" + family + "!" + i; if (found.ContainsKey(key)) continue; found[key] = e;
                        string[] w = Vestir.FirstOrDefault(x => x[0] == name && (x.Length < 3 || entries.Count < 2 || (x[2] == "mail") == (i == Correio(entries))));
                        l.Add(new Coisa { Chave = key, Nome = Nome(title), Outras = title + " " + name.Replace('.', ' '), Desenho = w != null ? w[1] : null, Endereco = string.Empty });
                    }
                }
                catch (Exception) { }   // one package that cannot be read does not hide the others
            }
            return l;
        }

        // of the two apps of the mail's package, the calendar is the one that says so in its name
        private static int Correio(IReadOnlyList<AppListEntry> e) { for (int i = 0; i < e.Count; i++) { string n = Nucleo.Simples(e[i].DisplayInfo.DisplayName); if (!n.Contains("calend") && !n.Contains("kalend")) return i; } return 0; }
        private static string Nome(string title) { return Coisas.Nossas.Any(c => Nucleo.Simples(c.Nome) == Nucleo.Simples(title)) ? title + " (Windows)" : title; }

        internal static async Task<bool> AbrirAsync(string key) { AppListEntry e; if (!Entradas.TryGetValue(key, out e)) { await AcharAsync(key); if (!Entradas.TryGetValue(key, out e)) return false; } return await e.LaunchAsync(); }

        internal static bool Faltou;   // one did not come: who draws makes its icons again after the next reading
        /// <summary>The app's own logo, for the ones we did not draw. Filled when it comes.</summary>
        internal static async void Logo(string key, BitmapImage into)
        {
            _logos++; await Task.Yield(); await Vez.WaitAsync(); try { AppListEntry e; if (!Entradas.ContainsKey(key) && !App.Simples) await LerAsync(); if (!Entradas.TryGetValue(key, out e)) { Coisas.Esquecer(key); Faltou = true; return; } using (IRandomAccessStreamWithContentType s = await e.DisplayInfo.GetLogo(new Windows.Foundation.Size(150, 150)).OpenReadAsync()) using (IRandomAccessStream t = await JustoAsync(s)) await into.SetSourceAsync(t ?? s); }
            catch (Exception) { Coisas.Esquecer(key); Faltou = true; }
            finally { Vez.Release(); _logos--; }
        }
        // one at a time: each is a whole picture in memory while it is trimmed
        private static readonly System.Threading.SemaphoreSlim Vez = new System.Threading.SemaphoreSlim(1); private static int _logos;
        /// <summary>Logos still on their way.</summary>
        internal static bool Esperam { get { return _logos > 0; } }

        /// <summary>Only what is drawn: many logos are a small sign in the middle of an empty square, and came out tiny beside the others. Null when it is full already.</summary>
        private static async Task<IRandomAccessStream> JustoAsync(IRandomAccessStream s)
        {
            InMemoryRandomAccessStream to = null;
            try
            {
                BitmapDecoder d = await BitmapDecoder.CreateAsync(s); uint w = d.PixelWidth, h = d.PixelHeight; if (w < 8 || h < 8 || w > 640 || h > 640) { s.Seek(0); return null; }
                byte[] px = (await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
                int[] b = Nucleo.Desenhado(px, (int)w, (int)h); if (b == null) { s.Seek(0); return null; }
                byte[] cut = new byte[b[2] * b[3] * 4]; for (int y = 0; y < b[3]; y++) Array.Copy(px, ((b[1] + y) * (int)w + b[0]) * 4, cut, y * b[2] * 4, b[2] * 4);
                to = new InMemoryRandomAccessStream(); BitmapEncoder n = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, to); n.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)b[2], (uint)b[3], 96, 96, cut); await n.FlushAsync(); to.Seek(0); return to;
            }
            catch (Exception) { if (to != null) to.Dispose(); s.Seek(0); return null; }
        }

        /// <summary>The address of that logo as a file, which a tile on Windows' start screen needs.</summary>
        internal static async Task<Uri> LogoFicheiroAsync(string key)
        {
            AppListEntry e = Entradas[key]; string name = "t" + Nucleo.Marca(0, new[] { key }).ToString("x") + ".png";
            StorageFolder dir = await ApplicationData.Current.LocalFolder.CreateFolderAsync("mosaicos", CreationCollisionOption.OpenIfExists); StorageFile f = await dir.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
            using (IRandomAccessStreamWithContentType s = await e.DisplayInfo.GetLogo(new Windows.Foundation.Size(150, 150)).OpenReadAsync()) using (Stream from = s.AsStreamForRead()) using (Stream to = await f.OpenStreamForWriteAsync()) await from.CopyToAsync(to);
            return new Uri("ms-appdata:///local/mosaicos/" + name);
        }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.UI.Xaml;
using Windows.Web.Http;

namespace Loja
{
    /// <summary>One app of the set: the newest package there is, and the version on this phone.</summary>
    public sealed class Entry : INotifyPropertyChanged
    {
        public string Id { get; set; }            // the package's identity, "Rocka.Notas"
        public string Name { get; set; }
        public string Description { get; set; }
        public string Version { get; set; }
        public string Url { get; set; }
        public string File { get; set; }
        public string Sha { get; set; }           // what GitHub says the file's SHA-256 is; empty when it does not say
        public ulong Size { get; set; }
        public string Installed { get; set; }

        public string Published { get; set; }     // the day the package went up, already in words
        internal Ficha Page { get; set; }

        private double _progress; private string _note = string.Empty; private bool _busy, _waiting, _queued;
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(params string[] names) { var h = PropertyChanged; if (h != null) foreach (string n in names) h(this, new PropertyChangedEventArgs(n)); }

        public double Progress { get { return _progress; } set { _progress = value; Changed("Progress", "Line", "Action"); } }
        public string Note { get { return _note; } set { _note = value; Changed("Note", "NoteVisibility"); } }
        /// <summary>Being downloaded.</summary>
        public bool Busy { get { return _busy; } set { _busy = value; Refresh(); } }
        /// <summary>Handed to the system's installer, which does not say when it is done: the version on the phone does.</summary>
        public bool Waiting { get { return _waiting; } set { _waiting = value; Refresh(); } }
        public bool Queued { get { return _queued; } set { _queued = value; Refresh(); } }

        public bool Here { get { return !string.IsNullOrEmpty(Installed); } }
        public bool Outdated { get { return Here && Versions.Newer(Version, Installed); } }
        private bool Self { get { return Id == "Rocka.Loja"; } }
        public bool CanAct { get { return !_busy && !_queued && !(Self && Here && !Outdated); } }
        public Visibility BarVisibility { get { return _busy ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NoteVisibility { get { return string.IsNullOrEmpty(_note) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility NewVisibility { get { return Outdated ? Visibility.Visible : Visibility.Collapsed; } }
        public Uri Icon { get { return new Uri(Page == null ? "ms-appx:///Assets/StoreLogo.png" : "ms-appx:///Assets/apps/" + Page.File + ".png"); } }
        public string Megabytes { get { return Size > 0 ? (Size / 1048576.0).ToString(Size < 10485760 ? "0.0" : "0") + " MB" : string.Empty; } }
        /// <summary>What the button does now.</summary>
        public string Action
        {
            get
            {
                return _busy ? (int)_progress + "%" : Rocka.Lang.L(_queued ? "à espera" : _waiting && Outdated ? "atualizar" : !Here ? "instalar" : Outdated ? "atualizar" : Self ? "instalada" : "abrir");
            }
        }
        /// <summary>The small line under the name.</summary>
        public string Line
        {
            get
            {
                return _busy ? Rocka.Lang.L("a descarregar") : _waiting ? Rocka.Lang.L("a instalar") : _queued ? Rocka.Lang.L("à espera")
                    : Outdated ? Installed + " \u2192 " + Version : Here ? Rocka.Lang.L("instalada") : Megabytes;
            }
        }
        public void Refresh() { Changed("Installed", "Action", "Line", "CanAct", "BarVisibility", "NewVisibility", "Here", "Outdated"); }
    }

    internal static class Versions
    {
        private static int[] Parts(string v)
        {
            int[] p = new int[4]; string[] s = (v ?? string.Empty).Split('.');
            for (int i = 0; i < 4 && i < s.Length; i++) int.TryParse(s[i], out p[i]);
            return p;
        }

        public static int Compare(string a, string b)
        {
            int[] x = Parts(a), y = Parts(b);
            for (int i = 0; i < 4; i++) if (x[i] != y[i]) return x[i] < y[i] ? -1 : 1;
            return 0;
        }

        /// <summary>The last of the four numbers only tells two builds of the same version apart: that is no reason to install again.</summary>
        public static bool Newer(string there, string here)
        {
            int[] x = Parts(there), y = Parts(here); x[3] = y[3] = 0;
            return Compare(string.Join(".", x), string.Join(".", y)) > 0;
        }
    }

    /// <summary>
    /// The shelf is the releases page of the project's public repository: no account, no key and no list kept by hand. A package published there
    /// ("Notas_1.0.23.0_ARM.appx") shows up here by itself, and the newest of each app counts, whatever release it is in.
    /// </summary>
    internal static class Store
    {
        private const string Releases = "https://api.github.com/repos/ipedronmartins-hue/rocka-apps/releases?per_page=20";
        private const string From = "https://github.com/ipedronmartins-hue/rocka-apps/releases/download/";
        private const string CopyName = "versoes.json", Ours = "CN=Rocka";
        private static readonly Regex Package_ = new Regex(@"^([A-Za-z0-9]+)_(\d+\.\d+\.\d+\.\d+)_ARM\.appx$");

        // what no longer works is not offered: Reddit closed the access the app before 5 read from
        private static bool Dead(string name, string version) { return name == "Reddit" && Versions.Compare(version, "5.0.0.0") < 0; }

        /// <summary>Why the last list came from the copy kept on the phone; null when it came from GitHub.</summary>
        public static string OldCopy { get; private set; }

        /// <summary>The list the pages show; the pages of the apps find theirs here.</summary>
        public static List<Entry> Now = new List<Entry>();

        /// <summary>The list kept from the last time, to have something on the screen at once; null when there is none.</summary>
        public static async Task<List<Entry>> KeptAsync()
        {
            try
            {
                string old = await FileIO.ReadTextAsync(await ApplicationData.Current.LocalFolder.GetFileAsync(CopyName));
                List<Entry> kept = await Task.Run(() => Parse(old));
                await ReadInstalledAsync(kept);
                return Sorted(kept);
            }
            catch (Exception) { return null; }
        }

        public static async Task<List<Entry>> LoadAsync()
        {
            OldCopy = null; string text;
            try
            {
                var filter = new Windows.Web.Http.Filters.HttpBaseProtocolFilter();
                filter.CacheControl.ReadBehavior = Windows.Web.Http.Filters.HttpCacheReadBehavior.MostRecent;
                using (HttpClient client = new HttpClient(filter))
                {
                    client.DefaultRequestHeaders.Append("User-Agent", "Loja-W10M");
                    client.DefaultRequestHeaders.Append("Accept", "application/vnd.github+json");
                    text = await Rocka.Prazo.Within(client.GetStringAsync(new Uri(Releases)), 30);
                }
                List<Entry> fresh = await Task.Run(() => Parse(text));
                try { await FileIO.WriteTextAsync(await ApplicationData.Current.LocalFolder.CreateFileAsync(CopyName, CreationCollisionOption.ReplaceExisting), text); } catch (Exception) { }
                await ReadInstalledAsync(fresh);
                return Sorted(fresh);
            }
            catch (Exception ex)
            {
                List<Entry> kept = await KeptAsync();
                if (kept == null) throw new InvalidOperationException(Rocka.Lang.L("Não consegui ler a lista no GitHub: ") + Rocka.Falhas.Say(ex));
                OldCopy = Rocka.Falhas.Say(ex);
                return kept;
            }
        }

        private static List<Entry> Parse(string text)
        {
            var best = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (IJsonValue rv in JsonArray.Parse(text))
            {
                JsonObject release = rv.GetObject();
                if (release.GetNamedBoolean("draft", false) || release.GetNamedBoolean("prerelease", false)) continue;
                foreach (IJsonValue av in release.GetNamedArray("assets", new JsonArray()))
                {
                    JsonObject a = av.GetObject();
                    string file = a.GetNamedString("name", string.Empty), url = a.GetNamedString("browser_download_url", string.Empty);
                    Match m = Package_.Match(file);
                    if (!m.Success || !url.StartsWith(From, StringComparison.Ordinal)) continue;
                    string name = m.Groups[1].Value, version = m.Groups[2].Value;
                    Entry had;
                    if (Dead(name, version) || (best.TryGetValue(name, out had) && Versions.Compare(version, had.Version) <= 0)) continue;
                    Ficha page = Array.Find(Catalogo.All, x => x.File == name);
                    DateTimeOffset day; string when = DateTimeOffset.TryParse(a.GetNamedString("created_at", string.Empty), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day) ? day.ToLocalTime().ToString("d MMMM yyyy", Rocka.Lang.Dates) : string.Empty;
                    IJsonValue digest; string sha = a.TryGetValue("digest", out digest) && digest.ValueType == JsonValueType.String ? digest.GetString() : string.Empty;
                    best[name] = new Entry
                    {
                        Page = page, Id = page == null ? "Rocka." + name : page.Id, Name = Rocka.Nomes.De(page == null ? name : page.Name, Rocka.Lingua.Pt ? "pt" : Rocka.Lingua.Code), Description = page == null ? string.Empty : Rocka.Lang.L(page.Short), Published = when,
                        Version = version, Url = url, File = file, Size = (ulong)a.GetNamedNumber("size", 0),
                        Sha = sha.StartsWith("sha256:", StringComparison.Ordinal) ? sha.Substring(7) : string.Empty
                    };
                }
            }
            return new List<Entry>(best.Values);
        }

        private static List<Entry> Sorted(List<Entry> list)
        {
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        /// <summary>Asks Windows which of our apps are here, and in what version. When it does not say, the list has no versions of the phone.</summary>
        public static async Task ReadInstalledAsync(IEnumerable<Entry> list)
        {
            var here = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                await Task.Run(() =>
                {
                    foreach (Package p in new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty))
                        try { if (p.Id.Publisher == Ours) { PackageVersion v = p.Id.Version; here[p.Id.Name] = v.Major + "." + v.Minor + "." + v.Build + "." + v.Revision; } } catch (Exception) { }
                });
            }
            catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "instaladas"); return; }
            foreach (Entry e in list)
            {
                string v; string now = here.TryGetValue(e.Id, out v) ? v : null;
                if (now == e.Installed) continue;
                e.Installed = now;
                if (!e.Outdated && !e.Busy) { e.Note = string.Empty; e.Waiting = false; }
                e.Refresh();
            }
        }

        // a connection that stops half way gives up in 30 seconds, instead of leaving the bar where it was for ever
        private static async Task<int> ReadAsync(Stream input, byte[] buffer)
        {
            using (var limit = new System.Threading.CancellationTokenSource())
            {
                Task<int> read = input.ReadAsync(buffer, 0, buffer.Length);
                if (await Task.WhenAny(read, Task.Delay(30000, limit.Token)) != read) throw new TimeoutException();
                limit.Cancel();
                return await read;
            }
        }

        /// <summary>The packages of the times before: by now installed, or given up. Only files this app made, one by one.</summary>
        public static async Task CleanAsync()
        {
            // the access key of the first versions, which read a private repository: no longer needed
            try { var vault = new Windows.Security.Credentials.PasswordVault(); foreach (var c in vault.FindAllByResource("Loja.GitHub")) vault.Remove(c); } catch (Exception) { }
            StorageItemAccessList mine = StorageApplicationPermissions.FutureAccessList;
            var tokens = new List<string>(); foreach (AccessListEntry t in mine.Entries) tokens.Add(t.Token);
            foreach (string t in tokens)
            {
                if (t == FolderToken) continue;
                try
                {
                    StorageFile f = await mine.GetFileAsync(t);
                    if (DateTimeOffset.Now - f.DateCreated < TimeSpan.FromHours(1)) continue;   // the installer may still be reading it
                    await f.DeleteAsync(StorageDeleteOption.PermanentDelete);
                }
                catch (FileNotFoundException) { }
                catch (Exception) { continue; }
                try { mine.Remove(t); } catch (Exception) { }
            }
        }

        private const string FolderToken = "transferencias";

        // The system only lets an app write by itself in a folder of its own inside Downloads, and from there the phone's installer refuses
        // some packages ("access is denied"). The Downloads folder itself has to be shown by the person, once.
        private static async Task<StorageFolder> FolderAsync()
        {
            try { if (StorageApplicationPermissions.FutureAccessList.ContainsItem(FolderToken)) return await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(FolderToken); }
            catch (Exception) { }
            return null;
        }

        private static async Task AskFolderAsync()
        {
            try
            {
                if (await FolderAsync() != null) return;
                await new Windows.UI.Popups.MessageDialog(Rocka.Lang.L("No ecrã seguinte escolhe a pasta Transferências (Downloads) do telemóvel e confirma. É só desta vez: sem isso, o Windows recusa instalar algumas apps."), Rocka.Lang.L("Pasta das instalações")).ShowAsync();
                var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads };
                picker.FileTypeFilter.Add("*");
                StorageFolder folder = await picker.PickSingleFolderAsync();
                if (folder == null) return;   // the old way, and asked again next time
                string leaf = (folder.Path ?? string.Empty).TrimEnd('\\');
                if (!leaf.EndsWith("\\Downloads", StringComparison.OrdinalIgnoreCase))
                {
                    await new Windows.UI.Popups.MessageDialog(Rocka.Lang.L("Essa não é a pasta Transferências. Volto a perguntar na próxima instalação.")).ShowAsync();
                    return;
                }
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(FolderToken, folder);
            }
            catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "pasta"); }
        }

        private static async Task<StorageFile> NewFileAsync(string name)
        {
            StorageFolder folder = await FolderAsync();
            if (folder != null)
                try { return await folder.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName); }
                catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "pasta"); }
            return await DownloadsFolder.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName);
        }

        /// <summary>Downloads the package, checks it is the one that was published, and hands it to the system's installer.</summary>
        private static async Task<bool> FetchAsync(Entry e)
        {
            e.Busy = true; e.Progress = 0; e.Note = string.Empty;
            StorageFile file = null; bool handed = false;
            try
            {
                file = await NewFileAsync(e.File);
                StorageApplicationPermissions.FutureAccessList.Add(file);
                CryptographicHash hash = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha256).CreateHash();
                // no second copy in the system's own cache: some packages take more than 100 MB
                var filter = new Windows.Web.Http.Filters.HttpBaseProtocolFilter();
                filter.CacheControl.WriteBehavior = Windows.Web.Http.Filters.HttpCacheWriteBehavior.NoCache;
                using (HttpClient client = new HttpClient(filter))
                using (HttpResponseMessage response = await Rocka.Prazo.Within(client.GetAsync(new Uri(e.Url), HttpCompletionOption.ResponseHeadersRead), 30))
                {
                    response.EnsureSuccessStatusCode();
                    using (Stream input = (await response.Content.ReadAsInputStreamAsync()).AsStreamForRead())
                    using (Stream output = await file.OpenStreamForWriteAsync())
                    {
                        byte[] buffer = new byte[65536]; ulong done = 0; int read, tick = 0;
                        while ((read = await ReadAsync(input, buffer)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, read);
                            byte[] piece = buffer; if (read < buffer.Length) { piece = new byte[read]; Array.Copy(buffer, piece, read); }
                            hash.Append(CryptographicBuffer.CreateFromByteArray(piece));
                            done += (ulong)read;
                            if (e.Size > 0 && (++tick % 8) == 0) e.Progress = 100.0 * done / e.Size;
                        }
                        await output.FlushAsync();
                        if (e.Size > 0 && done != e.Size) throw new InvalidOperationException(Rocka.Lang.L("a descarga ficou a meio. Tenta outra vez."));
                    }
                }
                if (e.Sha.Length > 0 && !string.Equals(CryptographicBuffer.EncodeToHexString(hash.GetValueAndReset()), e.Sha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Rocka.Lang.L("o ficheiro chegou estragado. Tenta outra vez."));
                e.Progress = 100;
#if !DEBUG   // on the PC the packages are for another processor: there the file is only fetched and checked
                handed = await Windows.System.Launcher.LaunchFileAsync(file);
#endif
                e.Note = Rocka.Lang.L(handed ? "Confirma no ecrã do sistema. Se cancelaste, toca outra vez no botão." : "O sistema não abriu o instalador. Tenta outra vez.");
            }
            catch (Exception ex) { e.Note = Rocka.Lang.L("Não deu: ") + (ex is InvalidOperationException ? ex.Message : Rocka.Falhas.Say(ex)); }
            if (!handed && file != null) try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
            e.Waiting = handed;
            e.Busy = false;
            return handed;
        }

        private static bool _running, _stop;
        /// <summary>One at a time: the phone's installer takes one package at a time.</summary>
        public static bool Running { get { return _running; } }
        public static void Stop() { _stop = true; }

        private static string VersionHere(Entry e)
        {
            try { foreach (Package p in new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty, e.Id, Ours)) { PackageVersion v = p.Id.Version; return v.Major + "." + v.Minor + "." + v.Build + "." + v.Revision; } } catch (Exception) { }
            return null;
        }

        /// <summary>
        /// Downloads and installs, one after the other: the next starts when the one before is on the phone and this app is on the screen again.
        /// Two downloads that fail in a row, or an installation nobody confirmed in three minutes, ends the row.
        /// </summary>
        public static async Task RunAsync(List<Entry> list)
        {
            if (_running) return;
            _running = true; _stop = false; int failed = 0;
#if !DEBUG
            await AskFolderAsync();
#endif
            // this app goes last: to update it, the system closes it
            Entry self = list.Find(x => x.Id == "Rocka.Loja");
            if (self != null) { list.Remove(self); list.Add(self); }
            try
            {
                foreach (Entry e in list) e.Queued = true;
                for (int i = 0; i < list.Count && !_stop; i++)
                {
                    Entry e = list[i]; e.Queued = false;
                    bool last = i == list.Count - 1;
                    if (!await FetchAsync(e)) { if (last || ++failed == 2) break; continue; }   // twice in a row is the connection, not the file
                    failed = 0;
                    for (int t = 0; t < 90 && !_stop; t++)
                    {
                        await Task.Delay(2000);
                        string v = await Task.Run(() => VersionHere(e));
                        if (v != null && Versions.Compare(v, e.Version) >= 0) { e.Installed = v; e.Waiting = false; e.Note = string.Empty; e.Refresh(); break; }
                    }
                    if (e.Waiting) break;
                    for (int t = 0; !last && t < 300 && !_stop && !Window.Current.Visible; t++) await Task.Delay(1000);
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "fila"); }
            foreach (Entry e in list) e.Queued = false;
            _running = false;
        }

        public static async Task<bool> OpenAsync(Entry e)
        {
            try
            {
                foreach (Package p in new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty, e.Id, Ours))
                {
                    var entries = await p.GetAppListEntriesAsync();
                    if (entries.Count > 0) return await entries[0].LaunchAsync();
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "abrir"); }
            return false;
        }

        /// <summary>The button of an app, wherever it is: installs, updates or opens.</summary>
        public static async Task ActAsync(Entry e, bool again = false)
        {
            if (e == null || !e.CanAct && !again) return;
            if (e.Here && !e.Outdated && !again) { if (!await OpenAsync(e)) e.Note = Rocka.Lang.L("Não abriu. Abre-a na lista de apps."); return; }
            foreach (Entry o in Now) if (o != e && (o.Busy || o.Queued)) { e.Note = Rocka.Lang.L("Espera que a outra app acabe."); return; }
            if (_running) { _stop = true; for (int t = 0; t < 20 && _running; t++) await Task.Delay(200); if (_running) return; }   // it was only waiting for a confirmation
            await RunAsync(new List<Entry> { e });
        }
    }
}

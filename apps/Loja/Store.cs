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

        private double _progress; private string _note = string.Empty; private bool _busy;
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(params string[] names) { var h = PropertyChanged; if (h != null) foreach (string n in names) h(this, new PropertyChangedEventArgs(n)); }

        public double Progress { get { return _progress; } set { _progress = value; Changed("Progress"); } }
        public string Note { get { return _note; } set { _note = value; Changed("Note", "NoteVisibility"); } }
        public bool Busy { get { return _busy; } set { _busy = value; Changed("Busy", "BarVisibility", "CanAct"); } }
        public bool CanAct { get { return !_busy; } }
        public Visibility BarVisibility { get { return _busy ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NoteVisibility { get { return string.IsNullOrEmpty(_note) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility StateVisibility { get { return string.IsNullOrEmpty(Installed) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Meta { get { return Rocka.Lang.L("versão ") + Version + (Size > 0 ? " · " + (Size / 1048576.0).ToString("0.0") + " MB" : string.Empty); } }
        public bool Outdated { get { return !string.IsNullOrEmpty(Installed) && Versions.Newer(Version, Installed); } }
        public string Action { get { return Rocka.Lang.L(string.IsNullOrEmpty(Installed) ? "instalar" : (Outdated ? "atualizar" : "reinstalar")); } }
        public string State { get { return string.IsNullOrEmpty(Installed) ? string.Empty : Outdated ? Rocka.Lang.L("há versão nova; tens a ") + Installed : Rocka.Lang.L("instalada"); } }
        public void Refresh() { Changed("Installed", "Action", "State", "StateVisibility", "Meta"); }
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

        // the name in the file, the identity where it is another, the name to show where it is another, and what the app is
        private static readonly string[][] Known =
        {
            new[] { "Agenda", "", "", "o calendário do telemóvel" },
            new[] { "Aura", "Cortana", "", "o teu dia: tempo, notícias, agenda, lembretes e pesquisa em todas as apps" },
            new[] { "Bloqueio", "", "", "tempo, agenda e mensagens na imagem do ecrã de bloqueio" },
            new[] { "Bluesky", "", "", "a rede Bluesky" },
            new[] { "Clipe", "", "", "editor de vídeo" },
            new[] { "Codigos", "", "Códigos", "códigos de dois passos, cartões de loja e QR" },
            new[] { "Cofre", "", "", "palavras-passe, no formato do KeePass" },
            new[] { "Contactos", "", "", "traz os contactos de um Android para as Pessoas" },
            new[] { "CostaNeon", "", "Costa Neon", "jogo" },
            new[] { "Documentos", "", "", "lê PDF e Office, e digitaliza papel para PDF" },
            new[] { "Ferramentas", "", "", "lanterna, bússola, nível, conversões e números bloqueados" },
            new[] { "Flock", "Xis", "", "X (Twitter)" },
            new[] { "Fotos", "", "", "as fotografias do telemóvel" },
            new[] { "Fundos", "", "", "imagens para o início e o bloqueio" },
            new[] { "Loja", "", "", "esta app: instala e atualiza as outras" },
            new[] { "Mapas", "", "", "OpenStreetMap, com percursos por voz" },
            new[] { "Marginal", "", "", "jogo" },
            new[] { "Mastodon", "", "", "a rede Mastodon" },
            new[] { "Metro", "Navegador", "", "navegador, com o motor Chromium do Venetium" },
            new[] { "Notas", "", "", "notas e lembretes" },
            new[] { "Noticias", "", "Notícias", "notícias e jogos, para ler na app" },
            new[] { "Nuvem", "", "", "envia ficheiros para o teu Google Drive" },
            new[] { "Passar", "", "", "ficheiros entre o telemóvel, o PC e outros telemóveis, por Wi-Fi" },
            new[] { "Ping", "GramDirect", "", "as mensagens do Instagram; instala primeiro o Shutter" },
            new[] { "Pista95", "Pista", "Pista 95", "jogo" },
            new[] { "Reddit", "", "", "o site completo do Reddit, com fundo escuro" },
            new[] { "Relay", "Zap5", "", "WhatsApp, ligado ao teu telemóvel principal" },
            new[] { "Short", "Tubo", "", "YouTube" },
            new[] { "Shutter", "Gram", "", "Instagram" },
            new[] { "Stream", "Som", "", "rádio, a música do telemóvel e a do YouTube" },
            new[] { "Tempo", "", "", "previsão do tempo" },
            new[] { "Transportes", "", "", "transportes públicos do Grande Porto" }
        };

        // what no longer works is not offered: Reddit closed the access the app before 5 read from
        private static bool Dead(string name, string version) { return name == "Reddit" && Versions.Compare(version, "5.0.0.0") < 0; }

        /// <summary>Why the last list came from the copy kept on the phone; null when it came from GitHub.</summary>
        public static string OldCopy { get; private set; }

        public static async Task<List<Entry>> LoadAsync()
        {
            OldCopy = null; string text;
            StorageFolder local = ApplicationData.Current.LocalFolder;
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
                try { await FileIO.WriteTextAsync(await local.CreateFileAsync(CopyName, CreationCollisionOption.ReplaceExisting), text); } catch (Exception) { }
                await ReadInstalledAsync(fresh);
                return Sorted(fresh);
            }
            catch (Exception ex)
            {
                List<Entry> kept;
                try { string old = await FileIO.ReadTextAsync(await local.GetFileAsync(CopyName)); kept = await Task.Run(() => Parse(old)); }
                catch (Exception) { throw new InvalidOperationException(Rocka.Lang.L("Não consegui ler a lista no GitHub: ") + Rocka.Falhas.Say(ex)); }
                OldCopy = Rocka.Falhas.Say(ex);
                await ReadInstalledAsync(kept);
                return Sorted(kept);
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
                    string[] k = Array.Find(Known, x => x[0] == name) ?? new[] { name, "", "", "" };
                    IJsonValue digest; string sha = a.TryGetValue("digest", out digest) && digest.ValueType == JsonValueType.String ? digest.GetString() : string.Empty;
                    best[name] = new Entry
                    {
                        Id = "Rocka." + (k[1].Length > 0 ? k[1] : name), Name = k[2].Length > 0 ? k[2] : name, Description = Rocka.Lang.L(k[3]),
                        Version = version, Url = url, File = file, Size = (ulong)a.GetNamedNumber("size", 0),
                        Sha = sha.StartsWith("sha256:", StringComparison.Ordinal) ? sha.Substring(7) : string.Empty
                    };
                }
            }
            return new List<Entry>(best.Values);
        }

        // first what has a new version, then what is not here yet, then the rest
        private static List<Entry> Sorted(List<Entry> list)
        {
            Func<Entry, int> rank = e => e.Outdated ? 0 : string.IsNullOrEmpty(e.Installed) ? 1 : 2;
            list.Sort((a, b) => rank(a) != rank(b) ? rank(a).CompareTo(rank(b)) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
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
                if (!e.Outdated && !e.Busy) e.Note = string.Empty;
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

        /// <summary>Downloads the package, checks it is the one that was published, and hands it to the system's installer.</summary>
        public static async Task InstallAsync(Entry e)
        {
            e.Busy = true; e.Progress = 0; e.Note = Rocka.Lang.L("a descarregar...");
            StorageFile file = null; bool handed = false;
            try
            {
                // in Downloads: from other folders the phone's installer answers "access is denied"
                file = await DownloadsFolder.CreateFileAsync(e.File, CreationCollisionOption.GenerateUniqueName);
                StorageApplicationPermissions.FutureAccessList.Add(file);
                CryptographicHash hash = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha256).CreateHash();
                using (HttpClient client = new HttpClient())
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
                            if (e.Size > 0 && (++tick % 8) == 0) { e.Progress = 100.0 * done / e.Size; e.Note = Rocka.Lang.L("a descarregar...") + " " + (done / 1048576) + " / " + (e.Size / 1048576) + " MB"; }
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
                e.Note = Rocka.Lang.L(handed ? "Confirma a instalação no ecrã do sistema. Só fica marcada aqui quando acabar." : "O sistema não abriu o instalador. Tenta outra vez.");
            }
            catch (Exception ex) { e.Note = Rocka.Lang.L("Não deu: ") + (ex is InvalidOperationException ? ex.Message : Rocka.Falhas.Say(ex)); }
            if (!handed && file != null) try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
            e.Busy = false;
        }
    }
}

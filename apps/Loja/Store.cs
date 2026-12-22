using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.Web.Http;

namespace Loja
{
    /// <summary>One package of the catalogue: an app of the set, or something to install before them (the certificate, the framework).</summary>
    public sealed class Entry : INotifyPropertyChanged
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Version { get; set; }
        public string Url { get; set; }
        public ulong Size { get; set; }
        public bool Base { get; set; }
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
        public string Meta
        {
            get
            {
                string size = Size > 0 ? " · " + (Size / 1048576.0).ToString("0.0") + " MB" : string.Empty;
                return "versão " + Version + size + (Base ? " · instala primeiro" : string.Empty);
            }
        }
        public bool Outdated { get { return !string.IsNullOrEmpty(Installed) && Installed != Version; } }
        public string Action { get { return string.IsNullOrEmpty(Installed) ? "instalar" : (Outdated ? "atualizar" : "reinstalar"); } }
        public string State { get { return string.IsNullOrEmpty(Installed) ? string.Empty : (Outdated ? "instalada " + Installed + " · há versão nova" : "instalada"); } }
        public void Refresh() { Changed("Installed", "Action", "State", "Meta"); }
    }

    internal static class Store
    {
        // where the catalogue lives: set from the app (the address of catalog.json in the repository)
        public const string DefaultCatalog = "";

        private static ApplicationDataContainer Settings { get { return ApplicationData.Current.LocalSettings; } }

        public static string CatalogUrl
        {
            get { object v; return Settings.Values.TryGetValue("catalog", out v) && v is string && ((string)v).Length > 0 ? (string)v : DefaultCatalog; }
            set { Settings.Values["catalog"] = value ?? string.Empty; }
        }

        // ---- private repository: "owner/name" and a read-only access key kept in the phone's vault, never in the package ----

        public static string Repo
        {
            get { object v; return Settings.Values.TryGetValue("repo", out v) ? (v as string) ?? string.Empty : string.Empty; }
            set { Settings.Values["repo"] = value ?? string.Empty; }
        }

        private const string VaultResource = "Loja.GitHub";

        public static string Token
        {
            get
            {
                try
                {
                    var vault = new Windows.Security.Credentials.PasswordVault();
                    var c = vault.Retrieve(VaultResource, "token");
                    c.RetrievePassword();
                    return c.Password;
                }
                catch (Exception) { return string.Empty; }
            }
            set
            {
                var vault = new Windows.Security.Credentials.PasswordVault();
                try { vault.Remove(vault.Retrieve(VaultResource, "token")); } catch (Exception) { }
                if (!string.IsNullOrEmpty(value)) vault.Add(new Windows.Security.Credentials.PasswordCredential(VaultResource, "token", value));
            }
        }

        private static bool Private { get { return Repo.Length > 0 && Token.Length > 0; } }

        private static HttpClient Api(bool follow)
        {
            var filter = new Windows.Web.Http.Filters.HttpBaseProtocolFilter { AllowAutoRedirect = follow };
            filter.CacheControl.ReadBehavior = Windows.Web.Http.Filters.HttpCacheReadBehavior.MostRecent;
            HttpClient client = new HttpClient(filter);
            client.DefaultRequestHeaders.Append("User-Agent", "Loja-W10M");
            client.DefaultRequestHeaders.Append("Authorization", "Bearer " + Token);
            client.DefaultRequestHeaders.Append("X-GitHub-Api-Version", "2022-11-28");
            return client;
        }

        // file name -> API address of that file in the release "pacotes"
        private static Dictionary<string, string> _assets;

        private static async Task<Dictionary<string, string>> AssetsAsync()
        {
            if (_assets != null) return _assets;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (HttpClient client = Api(true))
            {
                client.DefaultRequestHeaders.Append("Accept", "application/vnd.github+json");
                string json = await Rocka.Prazo.Within(client.GetStringAsync(new Uri("https://api.github.com/repos/" + Repo + "/releases/tags/pacotes")), 25);
                foreach (IJsonValue v in JsonObject.Parse(json).GetNamedArray("assets", new JsonArray()))
                {
                    JsonObject a = v.GetObject();
                    map[a.GetNamedString("name", string.Empty)] = a.GetNamedString("url", string.Empty);
                }
            }
            return _assets = map;
        }

        // a release file of a private repository: the API answers with a short-lived address elsewhere, fetched without the key
        private static async Task<HttpResponseMessage> OpenPrivateAsync(string fileName)
        {
            Dictionary<string, string> assets = await AssetsAsync();
            string api;
            if (!assets.TryGetValue(fileName, out api)) throw new InvalidOperationException("O pacote " + fileName + " não está no repositório.");
            using (HttpClient client = Api(false))
            {
                client.DefaultRequestHeaders.Append("Accept", "application/octet-stream");
                HttpResponseMessage first = await Rocka.Prazo.Within(client.GetAsync(new Uri(api), HttpCompletionOption.ResponseHeadersRead), 30);
                Uri next = first.Headers.Location;
                if (next == null) return first;
                first.Dispose();
                HttpClient plain = new HttpClient();
                return await Rocka.Prazo.Within(plain.GetAsync(next, HttpCompletionOption.ResponseHeadersRead), 30);
            }
        }

        public static string InstalledVersion(string id) { object v; return Settings.Values.TryGetValue("v:" + id, out v) ? v as string : null; }
        public static void SetInstalled(string id, string version) { Settings.Values["v:" + id] = version; }

        /// <summary>The catalogue as the server gives it; the last good copy is kept for when there is no network.</summary>
        public static async Task<List<Entry>> LoadAsync()
        {
            string url = CatalogUrl;
            if (url.Length == 0 && !Private) throw new InvalidOperationException("Ainda não está definido o repositório.");
            string from = Private ? "repo:" + Repo : url;
            string text;
            OldCopy = null;
            try
            {
                _assets = null;
                if (Private)
                {
                    using (HttpClient client = Api(true))
                    {
                        client.DefaultRequestHeaders.Append("Accept", "application/vnd.github.raw");
                        text = await Rocka.Prazo.Within(client.GetStringAsync(new Uri("https://api.github.com/repos/" + Repo + "/contents/catalog.json")), 25);
                    }
                }
                else
                using (HttpClient client = new HttpClient())
                {
                    client.DefaultRequestHeaders.Append("Cache-Control", "no-cache");
                    text = await Rocka.Prazo.Within(client.GetStringAsync(new Uri(url)), 25);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    if ((Settings.Values["copyFrom"] as string) != from) throw new InvalidOperationException();   // the list of another repository is not this one's
                    List<Entry> kept = Parse(await FileIO.ReadTextAsync(await ApplicationData.Current.LocalFolder.GetFileAsync(CopyName)));
                    OldCopy = Rocka.Falhas.Say(ex);
                    return kept;
                }
                catch (Exception) { throw new InvalidOperationException("Não consegui ler o catálogo: " + Rocka.Falhas.Say(ex)); }
            }
            List<Entry> list = Parse(text);
            // in a file, not in the settings: those take 8 KB for each value and the catalogue is bigger
            try
            {
                Settings.Values.Remove("catalogCopy");
                await FileIO.WriteTextAsync(await ApplicationData.Current.LocalFolder.CreateFileAsync(CopyName, CreationCollisionOption.ReplaceExisting), text);
                Settings.Values["copyFrom"] = from;
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>Why the last list came from the copy kept on the phone; null when it came from the server.</summary>
        public static string OldCopy { get; private set; }

        private const string CopyName = "catalogo.json";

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

        private static List<Entry> Parse(string text)
        {
            List<Entry> list = new List<Entry>();
            JsonObject root = JsonObject.Parse(text);
            foreach (IJsonValue v in root.GetNamedArray("apps", new JsonArray()))
            {
                JsonObject o = v.GetObject();
                Entry e = new Entry
                {
                    Id = o.GetNamedString("id", string.Empty),
                    Name = o.GetNamedString("name", string.Empty),
                    Description = o.GetNamedString("description", string.Empty),
                    Version = o.GetNamedString("version", string.Empty),
                    Url = o.GetNamedString("url", string.Empty),
                    Size = (ulong)o.GetNamedNumber("size", 0),
                    Base = o.GetNamedBoolean("base", false)
                };
                if (e.Id.Length == 0 || e.Url.Length == 0) continue;
                e.Installed = InstalledVersion(e.Id);
                list.Add(e);
            }
            list.Sort((a, b) => a.Base != b.Base ? (a.Base ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        /// <summary>Downloads the package to the folder of the app and hands it to the system installer, as if it had been touched in the file list.</summary>
        public static async Task InstallAsync(Entry e)
        {
            StorageFolder folder = await ApplicationData.Current.LocalCacheFolder.CreateFolderAsync("pacotes", CreationCollisionOption.OpenIfExists);
            string name = Path.GetFileName(new Uri(e.Url).AbsolutePath);
            if (string.IsNullOrEmpty(name)) name = e.Id + ".appx";
            e.Busy = true;
            e.Progress = 0;
            try
            {
                StorageFile file = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                e.Note = "A descarregar...";
                using (HttpClient client = new HttpClient())
                using (HttpResponseMessage response = Private ? await OpenPrivateAsync(name) : await Rocka.Prazo.Within(client.GetAsync(new Uri(e.Url), HttpCompletionOption.ResponseHeadersRead), 30))
                {
                    response.EnsureSuccessStatusCode();
                    ulong total = response.Content.Headers.ContentLength ?? e.Size;
                    using (Stream input = (await response.Content.ReadAsInputStreamAsync()).AsStreamForRead())
                    using (Stream output = await file.OpenStreamForWriteAsync())
                    {
                        byte[] buffer = new byte[65536];
                        ulong done = 0; int read; int tick = 0;
                        while ((read = await ReadAsync(input, buffer)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, read);
                            done += (ulong)read;
                            if (total > 0 && (++tick % 8) == 0) { e.Progress = 100.0 * done / total; e.Note = "A descarregar... " + (done / 1048576) + " de " + (total / 1048576) + " MB"; }
                        }
                        await output.FlushAsync();
                    }
                }
                e.Progress = 100;
                e.Note = "A abrir o instalador...";
                if (await Windows.System.Launcher.LaunchFileAsync(file))
                {
                    // the system asks for the last touch; whether it was given is not something the app can see
                    e.Installed = e.Version;
                    SetInstalled(e.Id, e.Version);
                    e.Refresh();
                    e.Note = "Confirma a instalação no ecrã do sistema.";
                }
                else e.Note = "O sistema não abriu o instalador. Tenta outra vez.";
            }
            catch (Exception ex) { e.Note = "Falhou: " + Rocka.Falhas.Say(ex); }
            e.Busy = false;
        }
    }
}

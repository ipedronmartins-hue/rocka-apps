using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.Web.Http;

namespace Navegador
{
    /// <summary>Folders and files of the favourites; the question before a download, its cross and its folder; a video of the page.</summary>
    public sealed partial class MainPage
    {
        // ---- favourites: folders, and the file other browsers read ----

        private string _folder = string.Empty;   // the folder on show; nothing: the main list

        private void OpenFolder(string name)
        {
            _folder = name;
            if (ListFilter.Text.Length > 0) ListFilter.Text = string.Empty;   // fills the list by itself
            FillList();
        }

        private void ListMore_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout m = new MenuFlyout();
            Item(m.Items, "nova pasta", async () =>
            {
                string name = await AskNameAsync("nova pasta", string.Empty);
                if (name == null) return;
                if (!Library.AddFolder(name)) ShowNotice(Rocka.Lang.L("Já há uma pasta com esse nome."));
                OpenFolder(string.Empty);
            });
            Item(m.Items, "guardar os favoritos num ficheiro", SaveFavoritesFile);
            Item(m.Items, "trazer favoritos de um ficheiro", BringFavorites);
            if (Library.Favorites.Count > 0) Item(m.Items, "limpar tudo", () => ListClear_Click(null, null));
            m.ShowAt((FrameworkElement)sender);
        }

        private static void Item(IList<MenuFlyoutItemBase> to, string text, Action act, bool translate = true)
        {
            MenuFlyoutItem i = new MenuFlyoutItem { Text = translate ? Rocka.Lang.L(text) : text };
            i.Click += (s, a) => act();
            to.Add(i);
        }

        /// <summary>A name written by the person, or null.</summary>
        private static async Task<string> AskNameAsync(string title, string now)
        {
            TextBox box = new TextBox { Text = now, MaxLength = 60 };
            box.SelectAll();
            ContentDialog d = new ContentDialog { Title = Rocka.Lang.L(title), Content = box, PrimaryButtonText = Rocka.Lang.L("guardar"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return null;
            string name = box.Text.Trim();
            return name.Length == 0 ? null : name;
        }

        private void FolderMenu(FrameworkElement at, Entry x)
        {
            MenuFlyout m = new MenuFlyout();
            Item(m.Items, "mudar o nome", async () =>
            {
                string name = await AskNameAsync("mudar o nome", x.Title);
                if (name == null) return;
                if (!Library.RenameFolder(x, name)) ShowNotice(Rocka.Lang.L("Já há uma pasta com esse nome."));
                FillList();
            });
            MoveItems(m, x);
            Item(m.Items, "apagar", async () =>
            {
                ContentDialog d = new ContentDialog { Title = Rocka.Lang.L("Apagar a pasta?"), Content = new TextBlock { Text = Rocka.Lang.L("Os favoritos que estão lá dentro voltam para a lista principal."), TextWrapping = TextWrapping.Wrap }, PrimaryButtonText = Rocka.Lang.L("apagar"), SecondaryButtonText = Rocka.Lang.L("cancelar") };
                if (await d.ShowAsync() != ContentDialogResult.Primary) return;
                Library.RemoveFolder(x);
                FillList();
            });
            m.ShowAt(at);
        }

        private void MoveItems(MenuFlyout m, Entry x)
        {
            Item(m.Items, "mover para cima", () => { if (Library.Move(x, -1)) FillList(); });
            Item(m.Items, "mover para baixo", () => { if (Library.Move(x, 1)) FillList(); });
        }

        // for a page's row, in the menu of EntryMenu
        private void FavoriteItems(MenuFlyout m, Entry x)
        {
            MenuFlyoutSubItem to = new MenuFlyoutSubItem { Text = Rocka.Lang.L("pôr na pasta") };
            Action<string> put = name => { x.Folder = name; Library.SaveFavorites(); FillList(); };
            if (Library.In(x).Length > 0) Item(to.Items, "fora das pastas", () => put(string.Empty));
            foreach (string f in Library.Folders) { string name = f; if (name != Library.In(x)) Item(to.Items, name, () => put(name), false); }
            Item(to.Items, "nova pasta", async () =>
            {
                string name = await AskNameAsync("nova pasta", string.Empty);
                if (name == null) return;
                Library.AddFolder(name);   // one with that name already serves as well
                put(name);
            });
            m.Items.Add(to);
            Item(m.Items, "mudar o nome", async () =>
            {
                string name = await AskNameAsync("mudar o nome", x.Shown);
                if (name == null) return;
                x.Title = name;
                Library.SaveFavorites();
                FillList();
            });
            if (ListFilter.Text.Trim().Length == 0) MoveItems(m, x);   // among the results of a search there is no up or down
        }

        private async void SaveFavoritesFile()
        {
            try
            {
                if (Library.Failed(Library.Favorites)) { ShowNotice(Rocka.Lang.L("Não consegui ler esta lista agora. Ficou como estava; tenta outra vez.")); return; }
                if (Library.Favorites.Count == 0) { ShowNotice(Rocka.Lang.L("Sem favoritos. Toca na estrela da barra para guardar a página aberta.")); return; }
                FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = "Metro bookmarks " + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                p.FileTypeChoices.Add("HTML", new List<string> { ".html" });
                StorageFile f = await p.PickSaveFileAsync();
                if (f == null) return;
                await FileIO.WriteTextAsync(f, Library.FavoritesFile());
                ShowNotice(Rocka.Lang.L("Favoritos guardados em") + " " + f.Name);
            }
            catch (Exception ex) { Log.Write("favoritos: " + ex.Message); ShowNotice(Rocka.Lang.L("Os favoritos não foram guardados:") + " " + Rocka.Falhas.Say(ex)); }
        }

        private async void BringFavorites()
        {
            try
            {
                FileOpenPicker p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                p.FileTypeFilter.Add(".html");
                p.FileTypeFilter.Add(".htm");
                StorageFile f = await p.PickSingleFileAsync();
                if (f == null) return;
                if ((await f.GetBasicPropertiesAsync()).Size > 20 * 1024 * 1024) { ShowNotice(Rocka.Lang.L("Este ficheiro não tem favoritos.")); return; }
                byte[] raw = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await FileIO.ReadBufferAsync(f));
                int[] n = Library.Bring(System.Text.Encoding.UTF8.GetString(raw, 0, raw.Length));
                OpenFolder(string.Empty);
                Refresh();
                ShowNotice(n[1] == 0 ? Rocka.Lang.L("Este ficheiro não tem favoritos.") : Rocka.Lang.L("Favoritos novos:") + " " + n[0] + " / " + n[1]);
            }
            catch (Exception ex) { Log.Write("favoritos: " + ex.Message); ShowNotice(Rocka.Lang.L("Este ficheiro não foi lido:") + " " + Rocka.Falhas.Say(ex)); }
        }

        // ---- the question before a download ----

        private const string Partial = ".crdownload";

        private sealed class Wanted { public string Path, Name, Host; public long Size; public bool Done; public DateTime Since = DateTime.UtcNow; }

        private readonly List<Wanted> _wanted = new List<Wanted>();   // waiting for an answer, the first on show
        private readonly Dictionary<string, int> _refused = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // paths, without the ending of an unfinished file, and which asking it was
        private readonly List<int> _awaiting = new List<int>();   // refused, and the engine has not yet said that it stopped
        private int _asks;
        private readonly Dictionary<string, CancellationTokenSource> _own = new Dictionary<string, CancellationTokenSource>(StringComparer.OrdinalIgnoreCase);   // those this app fetches itself
        private DateTime _brokenOff;   // the last "stopped" nobody asked for
        private DateTime _askedByPerson;   // "guardar a imagem" already was the answer

        private bool Asking(string path) { return _wanted.Any(w => string.Equals(w.Path, path, StringComparison.OrdinalIgnoreCase)); }

        // the engine starts writing at once and has no way to be asked first: the file waits in the app's own folder, out of sight
        private bool AskFirst(string path, string url)
        {
            if (Browser.IsSite || !Browser.AskDownloads) return false;
            if ((DateTime.UtcNow - _askedByPerson).TotalSeconds < 15) { _askedByPerson = DateTime.MinValue; return false; }
            _wanted.Add(new Wanted { Path = path, Name = Path.GetFileName(path), Host = IsWeb(url) ? Browser.Host(url) : _current == null ? string.Empty : _current.Host });
            ShowAsk();
            return true;
        }

        private void ShowAsk()
        {
            Notice.VerticalAlignment = _wanted.Count > 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom;   // never one over the other
            ApplicationData.Current.LocalSettings.Values["wanted"] = string.Join("\n", _wanted.Where(x => x.Done).Take(20).Select(x => x.Name));
            AskBar.Visibility = _wanted.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_wanted.Count == 0) return;
            Wanted w = _wanted[0];
            AskName.Text = w.Name;
            AskDetail.Text = w.Host + (w.Size > 0 ? " · " + Bytes(w.Size) : string.Empty) + (_wanted.Count > 1 ? " · +" + (_wanted.Count - 1) : string.Empty);
            AskFolder.Content = Rocka.Lang.L("guardar em:") + " " + FolderName;
        }

        private void AskSize(string path, long size)
        {
            Wanted w = _wanted.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
            if (w == null) return;
            w.Size = size;
            ShowAsk();
        }

        private void AskYes_Click(object sender, RoutedEventArgs e)
        {
            if (_wanted.Count == 0) return;
            Wanted w = _wanted[0];
            _wanted.RemoveAt(0);
            ShowAsk();
            if (w.Done) SaveDownload(w.Path);
            else if (Broken(w)) ShowNotice(Rocka.Lang.L("A transferência parou a meio. Tenta outra vez."));   // it broke off while the question was up
            else ShowNotice(Rocka.Lang.L("A transferir") + " " + w.Name);
        }

        private bool Broken(Wanted w)
        {
            if (!File.Exists(w.Path + Partial)) return !File.Exists(w.Path);
            int still;
            return _brokenOff > w.Since && _still.TryGetValue(w.Path + Partial, out still) && still >= 2;
        }

        /// <summary>Those that finished and had no answer when the app was closed: asked again.</summary>
        private void AskAgain()
        {
            string kept = ApplicationData.Current.LocalSettings.Values["wanted"] as string;
            if (string.IsNullOrEmpty(kept) || Browser.IsSite) return;
            foreach (string name in kept.Split('\n'))
            {
                string path = Path.Combine(Staging, name);
                if (name.Length > 0 && File.Exists(path) && !Asking(path)) _wanted.Add(new Wanted { Path = path, Name = name, Host = string.Empty, Size = Size(path), Done = true });
            }
            ShowAsk();
        }

        private void AskNo_Click(object sender, RoutedEventArgs e) { AskNo(); }

        private void AskNo()
        {
            if (_wanted.Count == 0) return;
            Wanted w = _wanted[0];
            _wanted.RemoveAt(0);
            ShowAsk();
            if (w.Done) Discard(w.Path); else StopDownload(w.Path);
        }

        // true when the finished file is not to be saved now
        private bool HoldFinished(string path)
        {
            if (_refused.Remove(path)) { Discard(path); return true; }   // it was over before the cross reached it
            Wanted w = _wanted.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
            if (w == null) return false;
            w.Done = true;
            ShowAsk();   // remembered from here on
            return true;
        }

        private static void Discard(string path)
        {
            var ignore = Task.Run(async () =>
            {
                for (int i = 0; i < 10; i++)
                {
                    try { File.Delete(path); return; }
                    catch (Exception ex) { if (i == 9) Log.Write("transferencia: " + ex.Message); }
                    await Task.Delay(500);
                }
            });
        }

        // ---- the cross ----

        [StructLayout(LayoutKind.Sequential)]
        private struct Overlapped { public IntPtr Internal, InternalHigh; public uint Offset, OffsetHigh; public IntPtr Event; }

        [DllImport("api-ms-win-core-file-l1-1-0.dll", SetLastError = true)]
        private static extern bool LockFileEx(Microsoft.Win32.SafeHandles.SafeFileHandle file, uint flags, uint reserved, uint low, uint high, ref Overlapped at);

        private void GoingStop_Click(object sender, RoutedEventArgs e)
        {
            Incoming x = (sender as FrameworkElement)?.DataContext as Incoming;
            if (x != null) StopDownload(PathOf(x.File));
        }

        private void GoingBarStop_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e) { e.Handled = true; }   // the bar under it opens the list

        private void GoingBarStop_Click(object sender, RoutedEventArgs e) { if (_going.Count > 0) StopDownload(PathOf(_going[0].File)); }

        private static string PathOf(string unfinished) { return unfinished.EndsWith(Partial, StringComparison.OrdinalIgnoreCase) ? unfinished.Substring(0, unfinished.Length - Partial.Length) : unfinished; }

        /// <summary>
        /// The engine cannot be told to stop a download, but it gives one up when its file refuses the next piece: the unfinished file is
        /// locked until it lets go of it. Its "download: stopped" line is then not news (DownloadLine).
        /// </summary>
        private void StopDownload(string path)
        {
            if (_going.Count > 0) { Incoming x = _going.FirstOrDefault(i => string.Equals(PathOf(i.File), path, StringComparison.OrdinalIgnoreCase)); if (x != null) _going.Remove(x); ShowGoing(); }
            CancellationTokenSource own;
            if (_own.TryGetValue(path, out own)) { own.Cancel(); ShowNotice(Rocka.Lang.L("Transferência cancelada.")); return; }
            if (_refused.ContainsKey(path)) return;
            int mine = ++_asks;
            _refused[path] = mine;
            ShowNotice(Rocka.Lang.L("Transferência cancelada."));
            Refuse(path, mine);
        }

        // here on the page's own thread, so that nothing else changes the lists meanwhile; it ends when the unfinished file is gone, whatever
        // that takes, and the path stays refused until its name is used again
        private async void Refuse(string path, int mine)
        {
            string file = path + Partial;
            int still;
            _still.TryGetValue(file, out still);
            bool dead = still >= 5;   // broken off before: nothing will be said about it any more
            if (!dead) _awaiting.Add(mine);
            DateTime since = DateTime.UtcNow;
            while (!_stopped && File.Exists(file) && Mine(path, mine))
            {
                try
                {
                    using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        Overlapped at = new Overlapped();
                        if (!LockFileEx(f.SafeFileHandle, 3, 0, uint.MaxValue, 0x7FFFFFFF, ref at)) Log.Write("transferencia: bloquear " + Marshal.GetLastWin32Error());   // at once, for nobody else
                        for (int i = 0; i < 6 && File.Exists(file) && Mine(path, mine); i++) await Task.Delay(500);
                    }
                    // deleted by the app itself only once the engine let go of it (one line, one download), or after a minute without a byte
                    if (!Mine(path, mine)) break;
                    if (dead || !_awaiting.Contains(mine) || (DateTime.UtcNow - since).TotalSeconds > 60) File.Delete(file);
                }
                catch (Exception ex) { Log.Write("transferencia: " + ex.Message); await Task.Delay(1000); }   // in use: once more
            }
            await Task.Delay(8000);   // its "stopped" line may still be on the way
            _awaiting.Remove(mine);
        }

        private bool Mine(string path, int ask) { int now; return _refused.TryGetValue(path, out now) && now == ask; }

        // ---- where the files go ----

        private const string FolderToken = "downloads", FolderInside = "Metro Browser Downloads";

        private static string FolderName
        {
            get { return ApplicationData.Current.LocalSettings.Values["downfolder"] as string ?? Rocka.Lang.L("Transferências") + " \\ " + Windows.ApplicationModel.Package.Current.DisplayName; }
        }

        /// <summary>The folder the person chose, or null: then the phone puts the file in Transferências, inside a folder it names after the package.</summary>
        private static async Task<StorageFolder> ChosenFolderAsync()
        {
            if (Browser.IsSite || !StorageApplicationPermissions.FutureAccessList.ContainsItem(FolderToken)) return null;
            try { return await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(FolderToken); }
            catch (Exception ex) { Log.Write("transferencia: pasta " + ex.Message); return null; }   // the memory card is out: the file still has to be kept somewhere
        }

        private async void PickFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FolderPicker p = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                p.FileTypeFilter.Add("*");
                StorageFolder f = await p.PickSingleFolderAsync();
                if (f == null) return;
                // the phone's own Transferências, or a whole memory: a folder of ours there, not files all over it
                if (f.Name.Equals("Downloads", StringComparison.OrdinalIgnoreCase) || (f.Path ?? string.Empty).Length <= 3) f = await f.CreateFolderAsync(FolderInside, CreationCollisionOption.OpenIfExists);
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(FolderToken, f);
                ApplicationData.Current.LocalSettings.Values["downfolder"] = f.Name;
            }
            catch (Exception ex) { Log.Write("transferencia: pasta " + ex.Message); ShowNotice(Rocka.Lang.L("Esta pasta não dá. Escolhe outra.")); }
            FolderButton.Content = FolderName;
            ShowAsk();
        }

        private void AskSwitch_Toggled(object sender, RoutedEventArgs e) { if (!_settingUp) Browser.AskDownloads = AskSwitch.IsOn; }
        private void KeepSwitch_Toggled(object sender, RoutedEventArgs e) { if (!_settingUp) { Browser.KeepTabs = KeepSwitch.IsOn; ShowNotice(Rocka.Lang.L("Fica ativo quando abrires a app de novo.")); } }

        // ---- a video of the page ----

        private async void Video_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            if (_current == null || _current.IsBlank) { ShowNotice(Rocka.Lang.L("Abre primeiro uma página.")); return; }
            string page = _current.Url;
            JsonObject o = await AskAsync(Make("videos"), 5000);
            if (o == null) { ShowNotice(Rocka.Lang.L("A página não respondeu. Espera que acabe de carregar e tenta outra vez.")); return; }
            List<string> all = new List<string>();
            IJsonValue list;
            if (o.TryGetValue("v", out list) && list.ValueType == JsonValueType.Array)
                foreach (IJsonValue v in list.GetArray()) if (v.ValueType == JsonValueType.String && IsWeb(v.GetString())) all.Add(v.GetString());
            if (all.Count == 0)
            {
                ShowNotice(Rocka.Lang.L(Number(o, "n") > 0 ? "Este vídeo vem aos pedaços, não como ficheiro, e não dá para guardar." : "Não encontrei nenhum vídeo nesta página. Põe-no a tocar e tenta outra vez."));
                return;
            }
            string title = Text(o, "title");
            if (all.Count == 1) { SaveVideo(all[0], title, page); return; }
            HoldItems.Children.Clear();
            HoldTitle.Text = Rocka.Lang.L("Que vídeo queres guardar?");
            HoldAddress.Visibility = Visibility.Collapsed;
            foreach (string u in all.Take(8)) { string url = u; HoldRow("\uE714", Path.GetFileName(new Uri(url).AbsolutePath), () => SaveVideo(url, title, page)); }
            HoldShade.Visibility = Visibility.Visible;
        }

        // fetched by the app: the engine would only open it and play it
        private async void SaveVideo(string url, string title, string page)
        {
            Uri u, from;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return;
            string kind = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
            if (Array.IndexOf(new[] { ".mp4", ".m4v", ".webm", ".mov", ".mkv", ".3gp" }, kind) < 0) kind = ".mp4";
            string name = FileName(title);
            if (name.Length < 2) name = "video " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
            string path = Path.Combine(Staging, name + kind);
            for (int i = 2; File.Exists(path) || File.Exists(path + Partial); i++) path = Path.Combine(Staging, name + " (" + i + ")" + kind);
            CancellationTokenSource stop = new CancellationTokenSource();
            _own[path] = stop;
            ShowNotice(Rocka.Lang.L("A transferir") + " " + Path.GetFileName(path));
            bool done = false;
            try
            {
                Directory.CreateDirectory(Staging);
                using (HttpRequestMessage ask = new HttpRequestMessage(HttpMethod.Get, u))
                {
                    if (Uri.TryCreate(page, UriKind.Absolute, out from) && IsWeb(page) && !(from.Scheme == "https" && u.Scheme == "http")) ask.Headers.Referer = new Uri(from.Scheme + "://" + from.Authority + "/");
                    using (HttpResponseMessage r = await Web.SendRequestAsync(ask, HttpCompletionOption.ResponseHeadersRead).AsTask(stop.Token))
                    {
                        r.EnsureSuccessStatusCode();
                        string type = r.Content.Headers.ContentType == null ? string.Empty : r.Content.Headers.ContentType.MediaType ?? string.Empty;
                        if (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || type.IndexOf("mpegurl", StringComparison.OrdinalIgnoreCase) >= 0) { ShowNotice(Rocka.Lang.L("O site não deixou guardar este vídeo.")); return; }
                        long whole = (long)(r.Content.Headers.ContentLength ?? 0);
                        if (whole > 0) _totals[Path.GetFileName(path)] = whole;
                        string to = path;
                        Stream body = WindowsRuntimeStreamExtensions.AsStreamForRead(await r.Content.ReadAsInputStreamAsync().AsTask(stop.Token));
                        long came = await Task.Run(async () =>
                        {
                            long n = 0;
                            using (body)
                            using (FileStream f = new FileStream(to + Partial, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                            {
                                byte[] part = new byte[131072];
                                while (true)
                                {
                                    Task<int> next = body.ReadAsync(part, 0, part.Length, stop.Token);
                                    if (await Task.WhenAny(next, Task.Delay(45000, stop.Token)) != next) { stop.Token.ThrowIfCancellationRequested(); throw new TimeoutException(); }
                                    int got = await next;
                                    if (got <= 0) break;
                                    f.Write(part, 0, got);
                                    n += got;
                                }
                            }
                            return n;
                        });
                        if (came == 0 || (whole > 0 && came < whole)) { ShowNotice(Rocka.Lang.L("A transferência parou a meio. Tenta outra vez.")); return; }
                        File.Move(path + Partial, path);
                        done = true;
                        SaveDownload(path);
                    }
                }
            }
            catch (Exception ex)
            {
                if (stop.IsCancellationRequested) return;
                Log.Write("video: " + ex.Message);
                ShowNotice(Rocka.Lang.L("O vídeo não foi guardado:") + " " + Rocka.Falhas.Say(ex));
            }
            finally
            {
                _own.Remove(path);
                if (!done && File.Exists(path + Partial)) Discard(path + Partial);
            }
        }
    }
}

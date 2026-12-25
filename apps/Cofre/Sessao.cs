using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Cofre
{
    /// <summary>The vault that is open, and everything that touches its file. There is only one at a time.</summary>
    internal static class Sessao
    {
        public static Kdbx K; public static StorageFile F; public static string Token; public static Func<bool> Volta;
        private static byte[] _seen; private static Frame _frame; private static DateTime _left = DateTime.MaxValue; private static StorageFile _came;  private static bool _busy, _lockAfter; private static ContentDialog _dialog; public static bool SemCopia;
        private static readonly TimeSpan Away = TimeSpan.FromMinutes(2); private const string Mark = "RockaCofre";
        private static ApplicationDataContainer S { get { return ApplicationData.Current.LocalSettings; } }
        internal static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
#if DEBUG
        internal static bool Demo { get { return Rocka.Ui.Retratos.On; } }
#else
        internal const bool Demo = false;
#endif

        // ---- going away and coming back ----

        public static void Vigiar(Frame frame)
        {
            _frame = frame; Window.Current.VisibilityChanged += (s, e) =>
            {
                if (!e.Visible) { _left = DateTime.UtcNow; return; }
                Limpar(false); if (K != null && DateTime.UtcNow - _left > Away) Trancar(); _left = DateTime.MaxValue;
            };
            Window.Current.Activated += (s, e) => { if (e.WindowActivationState != Windows.UI.Core.CoreWindowActivationState.Deactivated) Limpar(false); };
        }
        /// <summary>Forgets the vault. The pages that showed it go with it.</summary>
        public static void Fechar() { K = null; F = null; Token = null; _seen = null; Volta = null; Ecra(true); }
        /// <summary>In the middle of a save it waits for its end, with nothing of the vault in sight meanwhile.</summary>
        public static void Trancar()
        {
            if (_dialog != null) try { _dialog.Hide(); } catch (Exception) { }
            if (_busy) { _lockAfter = true; _frame.Opacity = 0; _frame.IsHitTestVisible = false; Page p = _frame.Content as Page; if (p != null && p.BottomAppBar != null) p.BottomAppBar.Visibility = Visibility.Collapsed; return; }
            _lockAfter = false; _frame.Opacity = 1; _frame.IsHitTestVisible = true; Fechar(); _frame.Navigate(typeof(MainPage)); _frame.BackStack.Clear();
        }
        /// <summary>A dialog that goes away when the vault is locked.</summary>
        public static async Task<ContentDialogResult> MostrarAsync(ContentDialog d) { _dialog = d; try { return await d.ShowAsync(); } finally { if (_dialog == d) _dialog = null; } }
        /// <summary>A vault touched in the files app. One already open is closed only if the person says so.</summary>
        public static async void Chegou(StorageFile f)
        {
            if (f == null) return; _came = f;
            try
            {
                if (K == null) { MainPage p = _frame.Content as MainPage; if (p != null) p.Trazido(); return; }
                if (F != null && F.IsEqual(f)) { _came = null; return; }
                MessageDialog d = new MessageDialog(T("Fechar este cofre e abrir ", "Lock this vault and open ") + f.Name + "?"); d.Commands.Add(new UICommand(T("abrir", "open"), null, 1)); d.Commands.Add(new UICommand(T("ficar neste", "stay here"), null, 0)); d.CancelCommandIndex = 1; IUICommand c = await d.ShowAsync();
                if (c == null || c.Id == null || (int)c.Id != 1) { _came = null; return; } _came = f; Trancar();
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "arrived"); }
        }
        public static StorageFile Trazido() { StorageFile f = _came; _came = null; return f; }
        private static void Ecra(bool can) { if (!Demo) try { Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsScreenCaptureEnabled = can; } catch (Exception) { } }

        // ---- the clipboard: what this app puts there carries a mark, so that only that is ever cleared, even by a later start ----

        private static DispatcherTimer _clear; private static DateTime _since;
        public static bool Copiar(string s, bool secret)
        {
            try { DataPackage d = new DataPackage(); d.SetText(s); if (secret) { d.SetData(Mark, "1"); _since = DateTime.UtcNow; S.Values["copiado"] = _since.Ticks; } Clipboard.SetContent(d); Clipboard.Flush(); } catch (Exception) { return false; }
            if (secret) { if (_clear == null) { _clear = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; _clear.Tick += (a, b) => Limpar(false); } _clear.Start(); } return true;
        }
        public static void Limpar(bool now)
        {
            object t; if (!S.Values.TryGetValue("copiado", out t) || !(t is long)) return; if (!now && DateTime.UtcNow.Ticks - (long)t < TimeSpan.FromSeconds(30).Ticks) { if (_clear != null) _clear.Start(); return; }
            try { if (Clipboard.GetContent().Contains(Mark)) Clipboard.Clear(); S.Values.Remove("copiado"); if (_clear != null) _clear.Stop(); } catch (Exception) { }   // not in front yet: the next time
        }

        // ---- opening ----

        /// <summary>What the way of the key may take here, leaving some for the rest of the app.</summary>
        public static long Memoria { get { try { return (long)((MemoryManager.AppMemoryUsageLimit - Math.Min(MemoryManager.AppMemoryUsageLimit, MemoryManager.AppMemoryUsage)) * .75); } catch (Exception) { return 96L << 20; } } }
        public static async Task<byte[]> LerAsync(StorageFile f) { IBuffer b = await FileIO.ReadBufferAsync(f); return b.Length == 0 ? new byte[0] : b.ToArray(); }

        public static async Task AbrirAsync(StorageFile f, string token, string password, byte[] keyFile, IProgress<double> progress, CancellationToken stop)
        {
            while (_busy) await Task.Delay(100, stop); byte[] all = await LerAsync(f); if (all.Length > 64 << 20) throw new Recusa(Porque.Memoria); long mem = Memoria; Kdbx k = await Task.Run(() => Kdbx.Abrir(all, Kdbx.Chave(password, keyFile), mem, progress.Report, stop), stop); stop.ThrowIfCancellationRequested(); Entrou(k, f, token, all);
            if (!k.SoLer) Primeira(token, all);
        }
        public static async Task CriarAsync(StorageFile f, string token, string name, string password, IProgress<double> progress, CancellationToken stop)
        {
            if ((await LerAsync(f)).Length > 0) throw new IOException("not empty"); byte[] all = null; Kdbx k = await Task.Run(() => { Kdbx n = Kdbx.Novo(name, Kdbx.Chave(password, null), T("Lixo", "Recycle Bin"), Demo ? 1024 : 32768, progress.Report, stop); all = n.Gravar(); return n; }, stop); stop.ThrowIfCancellationRequested(); if ((await LerAsync(f)).Length > 0) throw new IOException("not empty"); await EscreverAsync(f, token, all); Entrou(k, f, token, all); Primeira(token, all);
        }
        // a phone with no room left still opens the vault
        private static void Primeira(string token, byte[] all) { try { Guardar(token, all, true); SemCopia = false; } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "first copy"); SemCopia = true; } }
        private static void Entrou(Kdbx k, StorageFile f, string token, byte[] all) { K = k; F = f; Token = token; _seen = Cifras.Sha256(all); Ecra(false); }

        // ---- the copies of before, sealed as the vault itself ----

        private static string Nome(string token) { return S.Values["copias|" + token] as string ?? string.Concat(Cifras.Sha256(Encoding.UTF8.GetBytes(token)).Take(8).Select(b => b.ToString("x2"))); }
        private static string Pasta(string token) { string p = Path.Combine(ApplicationData.Current.LocalFolder.Path, "copias", Nome(token)); Directory.CreateDirectory(p); return p; }
        /// <summary>The newest first. The names start with "a" for how it was when it was opened and "g" for how it was before a save.</summary>
        public static List<string> Copias(string token) { return Directory.GetFiles(Pasta(token), "*.kdbx").OrderByDescending(f => Path.GetFileName(f).Substring(1), StringComparer.Ordinal).ToList(); }
        private static void Guardar(string token, byte[] all, bool opened, string keep = null)
        {
            if (Copias(token).Any(x => new FileInfo(x).Length == all.Length && File.ReadAllBytes(x).SequenceEqual(all))) return;   // it has it already: nothing older is pushed out for it
            string f = Path.Combine(Pasta(token), (opened ? "a" : "g") + DateTime.UtcNow.Ticks.ToString("D20") + ".kdbx"); File.WriteAllBytes(f + ".novo", all); File.Move(f + ".novo", f);
            foreach (string kind in new[] { "a", "g" }) foreach (string old in Copias(token).Where(x => Path.GetFileName(x).StartsWith(kind, StringComparison.Ordinal)).Skip(5)) if (old != keep) try { File.Delete(old); } catch (Exception) { }
        }
        public static DateTime Quando(string copy) { long t; return long.TryParse(Path.GetFileNameWithoutExtension(copy).Substring(1), out t) ? new DateTime(t, DateTimeKind.Utc).ToLocalTime() : DateTime.MinValue; }
        /// <summary>A save that did not get to its end.</summary>
        public static bool AMeio(string token) { return S.Values["a-meio"] as string == token; }
        public static async Task ReporAsync(StorageFile f, string token, string copy)
        {
            while (_busy) await Task.Delay(100); _busy = true;
            try { byte[] back = File.ReadAllBytes(copy), was = await LerAsync(f); if (was.Length > 0) Guardar(token, was, false, copy); await EscreverAsync(f, token, back); } finally { _busy = false; }
        }

        // ---- saving ----

        private sealed class Outro : Exception { }
        private static async Task EscreverAsync(StorageFile f, string token, byte[] all)
        {
            S.Values["a-meio"] = token; using (StorageStreamTransaction t = await f.OpenTransactedWriteAsync()) { t.Stream.Size = 0; await t.Stream.WriteAsync(all.AsBuffer()); await t.Stream.FlushAsync(); await t.CommitAsync(); }
            if (!(await LerAsync(f)).SequenceEqual(all)) throw new IOException("read back different"); S.Values.Remove("a-meio");
        }

        /// <summary>
        /// Makes a change and puts it in the file. The new file is opened again before it is written, the old one is kept, and a file somebody else changed meanwhile is not written over.
        /// When it cannot be saved the person chooses; false when the change was undone. The vault may be locked meanwhile: the save goes on to its end with what it started with.
        /// </summary>
        public static async Task<bool> MudarAsync(Func<Kdbx, bool> change)
        {
            Kdbx k = K; if (k == null) return false; while (_busy) await Task.Delay(100); if (K != k) return false; _busy = true; StorageFile file = F; string token = Token; byte[] seen = _seen; XDocument was = null;
            try
            {
                was = new XDocument(k.Xml);
                if (!change(k)) return true; byte[] all = null;
                for (int tries = 1; ; tries++)
                {
                    string why; bool copy = tries > 1;
                    try
                    {
                        if (all == null) all = await Task.Run(() => k.Gravar()); byte[] now = await LerAsync(file); bool there = now.SequenceEqual(all);   // a try before may have got there without being able to say so
                        if (!there) { if (!Cifras.Iguais(Cifras.Sha256(now), seen)) throw new Outro(); Guardar(token, now, false); await EscreverAsync(file, token, all); } else S.Values.Remove("a-meio");
                        if (K == k) _seen = Cifras.Sha256(all); return true;
                    }
                    catch (Outro) { copy = true; why = T("O ficheiro mudou desde que o abriste, talvez noutro programa. Não escrevi por cima. Para continuares, fecha o cofre e abre-o outra vez.", "The file changed since you opened it, perhaps in another program. I did not write over it. To go on, lock the vault and open it again."); }
                    catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "save"); why = T("Não consegui confirmar que a alteração ficou no ficheiro.", "I could not make sure the change is in the file."); }
                    MessageDialog d = new MessageDialog(why); d.Commands.Add(copy ? new UICommand(T("guardar uma cópia", "save a copy"), null, 2) : new UICommand(T("tentar outra vez", "try again"), null, 1)); d.Commands.Add(new UICommand(T("desfazer", "undo"), null, 0)); d.CancelCommandIndex = uint.MaxValue;
                    IUICommand c = await d.ShowAsync(); int id = c == null || c.Id == null ? 0 : (int)c.Id; if (id == 1 || id == 2 && !await CopiaAsync(k, file)) continue; k.Xml = was; return false;
                }
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "change"); if (was != null) k.Xml = was; await MainPage.SayAsync(T("Não consegui fazer essa alteração. Está tudo como estava.", "I could not make that change. All is as it was.")); return false; }
            finally { _busy = false; if (_lockAfter) Trancar(); }
        }

        /// <summary>The vault as it is now, to a file the person chooses.</summary>
        public static async Task<bool> CopiaAsync(Kdbx k, StorageFile from)
        {
            try
            {
                byte[] all = k.SoLer ? await LerAsync(from) : await Task.Run(() => k.Gravar()); FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = Path.GetFileNameWithoutExtension(from.Name) + " " + DateTime.Now.ToString("yyyy-MM-dd HHmm") }; p.FileTypeChoices.Add("KeePass", new List<string> { ".kdbx" });
                StorageFile f = await p.PickSaveFileAsync(); if (f == null) return false; await FileIO.WriteBytesAsync(f, all); if (!(await LerAsync(f)).SequenceEqual(all)) throw new IOException("read back different"); await MainPage.SayAsync(T("A cópia ficou em ", "The copy is in ") + f.Name + "."); return true;
            }
            catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "copy"); await MainPage.SayAsync(T("Não consegui guardar a cópia.", "I could not save the copy.")); return false; }
        }

        // ---- the draft of an entry left half written ----

        /// <summary>Where the draft of the open vault goes: one for each vault.</summary>
        public static string Draft { get { return Token == null ? null : Path.Combine(ApplicationData.Current.LocalFolder.Path, "rascunho-" + Nome(Token) + ".bin"); } }
        public static void Rascunho(string at, string[] parts) { if (at == null) return; try { if (parts == null) File.Delete(at); else if (K != null) File.WriteAllBytes(at, K.Selar(string.Join("\n", parts.Select(p => Convert.ToBase64String(Encoding.UTF8.GetBytes(p ?? "")))))); } catch (Exception ex) { Rocka.Falhas.Write("cofre", ex, "draft"); } }
        public static string[] Rascunho() { try { string s = File.Exists(Draft) ? K.Abrir(File.ReadAllBytes(Draft)) : null; return s == null ? null : s.Split('\n').Select(p => { byte[] b = Convert.FromBase64String(p); return Encoding.UTF8.GetString(b, 0, b.Length); }).ToArray(); } catch (Exception) { return null; } }

        // ---- the files it knows ----

        public static List<KeyValuePair<string, string>> Conhecidos() { return StorageApplicationPermissions.FutureAccessList.Entries.Where(e => e.Metadata.StartsWith("cofre|", StringComparison.Ordinal)).Select(e => new KeyValuePair<string, string>(e.Token, e.Metadata.Substring(6))).ToList(); }
        private static async Task<bool> MesmoAsync(string name) { MessageDialog d = new MessageDialog(T("Já conheço um cofre com o nome ", "I already know a vault named ") + name + T(", que não encontro. É este, que mudou de sítio?", ", which I cannot find. Is it this one, moved?")); d.Commands.Add(new UICommand(T("é o mesmo", "the same"), null, 1)); d.Commands.Add(new UICommand(T("é outro", "another"), null, 0)); d.CancelCommandIndex = 1; IUICommand c = await d.ShowAsync(); return c != null && c.Id != null && (int)c.Id == 1; }
        public static async Task<string> LembrarAsync(StorageFile f, bool made)
        {
            string lost = null; foreach (var x in Conhecidos()) try { if ((await BuscarAsync(x.Key)).IsEqual(f)) return x.Key; } catch (Exception) { if (string.Equals(x.Value, f.Name, StringComparison.OrdinalIgnoreCase)) lost = x.Key; }
            string t = StorageApplicationPermissions.FutureAccessList.Add(f, "cofre|" + f.Name); if (lost != null && !made && await MesmoAsync(f.Name)) { S.Values["copias|" + t] = Nome(lost); Esquecer(lost, false); } return t;   // the same vault, moved: its copies go along
        }
        public static Task<StorageFile> BuscarAsync(string token) { return StorageApplicationPermissions.FutureAccessList.GetFileAsync(token).AsTask(); }
        public static void Esquecer(string token, bool copies) { if (copies) { try { Directory.Delete(Pasta(token), true); } catch (Exception) { } try { File.Delete(Path.Combine(ApplicationData.Current.LocalFolder.Path, "rascunho-" + Nome(token) + ".bin")); } catch (Exception) { } } S.Values.Remove("copias|" + token); StorageApplicationPermissions.FutureAccessList.Remove(token); string k = Chave(token); if (k != null) try { StorageApplicationPermissions.FutureAccessList.Remove(k); } catch (Exception) { } S.Values.Remove("chave|" + token); if (Ultimo == token) Ultimo = null; }
        public static string Chave(string token) { return S.Values["chave|" + token] as string; }
        public static void Chave(string token, StorageFile f) { string old = Chave(token); if (old != null) try { StorageApplicationPermissions.FutureAccessList.Remove(old); } catch (Exception) { } if (f == null) S.Values.Remove("chave|" + token); else S.Values["chave|" + token] = StorageApplicationPermissions.FutureAccessList.Add(f, "chave|" + f.Name); }
        public static string Ultimo { get { return S.Values["ultimo"] as string; } set { S.Values["ultimo"] = value; } }
    }
}

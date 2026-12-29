using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.Web.Http;

namespace Navegador
{
    /// <summary>
    /// What happens inside the page: the menu of a held link or picture, selecting text, finding words, the page as a PDF.
    ///
    /// The engine's C interface has none of it and cannot be asked to run a script, but it loads whatever its search template gives. The
    /// template is page.js as a javascript: address with "%s" for the order, so sending the engine an order "to search" runs page.js in the
    /// open page; the page answers through prompt(), which comes here as a dialog and is taken before anybody sees it. Real searches are
    /// made into addresses by Browser.Resolve and never use the template. Every order carries a new random name, and an answer is only
    /// data: addresses are checked before use. tests/Metro.Page/run.js runs page.js in a Chromium on the PC.
    /// </summary>
    public sealed partial class MainPage
    {
        private const string AnswerMark = "metro:";

        private sealed class Asked { public readonly TaskCompletionSource<JsonObject> Done = new TaskCompletionSource<JsonObject>(); public readonly StringBuilder Text = new StringBuilder(); public int Next; }

        private readonly Dictionary<string, Asked> _asked = new Dictionary<string, Asked>();

        private bool _pageReady, _greeted;

        // a page has answered on this phone, now or another day. Until one has, the app gives no order the person did not ask for
        private static bool PageAnswers { get { return ApplicationData.Current.LocalSettings.Values["page"] is bool; } set { ApplicationData.Current.LocalSettings.Values["page"] = true; } }

        // once each time the app opens, until the first answer
        private async void Greet()
        {
            if (_greeted || PageAnswers) return;
            _greeted = true;
            JsonObject o = await AskAsync(Make("hello"), 5000);
            Log.Write("pagina: " + (o != null ? "responde" : "nao responde"));
        }

        private void SetUpPage()
        {
            try
            {
                string js = File.ReadAllText(Path.Combine(Package.Current.InstalledLocation.Path, "page.js")).Trim();
                int at = js.LastIndexOf("%s", StringComparison.Ordinal);
                Engine.venetium_w10m_set_search_url(Engine.U8("javascript:" + Escape(js.Substring(0, at)) + "%s" + Escape(js.Substring(at + 2))));
                _pageReady = true;
            }
            catch (Exception ex) { Log.Write("pagina: " + ex.Message); }
        }

        private static string Escape(string s)
        {
            StringBuilder b = new StringBuilder(s.Length * 2);
            foreach (byte c in Encoding.UTF8.GetBytes(s))
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) b.Append((char)c); else b.Append('%').Append(c.ToString("X2"));
            return b.ToString();
        }

        private void Order(Tab tab, JsonObject o)
        {
            if (!_pageReady || !_started || _stopped || tab == null || tab.IsBlank) return;
            string arg = Convert.ToBase64String(Encoding.UTF8.GetBytes(o.Stringify())).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            Engine.venetium_w10m_tab_navigate(tab.Id, Engine.U8(arg));
        }

        private static JsonObject Make(string what, params object[] pairs)
        {
            JsonObject o = new JsonObject();
            o["c"] = JsonValue.CreateStringValue(what);
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                o[(string)pairs[i]] = pairs[i + 1] is string ? JsonValue.CreateStringValue((string)pairs[i + 1]) : JsonValue.CreateNumberValue(Convert.ToDouble(pairs[i + 1]));
            return o;
        }

        // null when the page does not answer (still loading, busy, or gone)
        private async Task<JsonObject> AskAsync(JsonObject o, int ms = 3000)
        {
            if (!_pageReady || !_started || _stopped || _current == null || _current.IsBlank) return null;
            string id = Guid.NewGuid().ToString("N");
            o["id"] = JsonValue.CreateStringValue(id);
            Asked a = new Asked();
            lock (_asked) _asked[id] = a;
            Order(_current, o);
            await Task.WhenAny(a.Done.Task, Task.Delay(ms));
            lock (_asked) _asked.Remove(id);
            if (a.Done.Task.IsCompleted) { if (!PageAnswers) PageAnswers = true; return a.Done.Task.Result; }
            Log.Write("pagina: sem resposta a " + o.GetNamedString("c"));
            return null;
        }

        /// <summary>On the engine's thread. True when the dialog was one of our answers.</summary>
        private bool TakeAnswer(int id, int kind, string message, string text)
        {
            if (kind != 2 || message == null || !message.StartsWith(AnswerMark, StringComparison.Ordinal)) return false;
            string[] p = message.Substring(AnswerMark.Length).Split(':');
            int part, parts;
            Asked a = null;
            if (p.Length == 3 && int.TryParse(p[1], out part) && int.TryParse(p[2], out parts))
            {
                lock (_asked)
                    if (_asked.TryGetValue(p[0], out a))
                    {
                        if (part != a.Next || a.Text.Length > 4000000) a = null;
                        else
                        {
                            a.Next++;
                            a.Text.Append(text);
                            if (part == parts - 1)
                            {
                                JsonObject o;
                                a.Done.TrySetResult(JsonObject.TryParse(a.Text.ToString(), out o) ? o : null);
                            }
                        }
                    }
            }
            // an answer nobody waits for any more is refused: the page stops sending
            Engine.venetium_w10m_dialog_reply(id, a != null ? 1 : 0, Engine.U8(string.Empty));
            return true;
        }

        private static string Text(JsonObject o, string name)
        {
            IJsonValue v;
            return o != null && o.TryGetValue(name, out v) && v.ValueType == JsonValueType.String ? v.GetString() : string.Empty;
        }

        private static int Number(JsonObject o, string name)
        {
            IJsonValue v;
            return o != null && o.TryGetValue(name, out v) && v.ValueType == JsonValueType.Number ? (int)v.GetNumber() : 0;
        }

        private static double Real(JsonObject o, string name)
        {
            IJsonValue v;
            return o.TryGetValue(name, out v) && v.ValueType == JsonValueType.Number ? v.GetNumber() : 0;
        }

        // ---- a finger held ----

        private DispatcherTimer _hold;
        private uint _holdId;
        private Point2 _holdAt;

        private void HoldStart(uint id, int x, int y)
        {
            HoldStop();
            if (_fingers.Count != 1) return;   // two fingers pinch
            if (_hold == null)
            {
                _hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                _hold.Tick += (s, e) => { _hold.Stop(); Held(); };
            }
            _holdId = id;
            _holdAt = new Point2 { X = x, Y = y };
            _hold.Start();
        }

        private void HoldMove(int x, int y)
        {
            if (_hold != null && _hold.IsEnabled && Math.Abs(x - _holdAt.X) + Math.Abs(y - _holdAt.Y) > 12 * _raw) _hold.Stop();
        }

        private void HoldStop() { if (_hold != null) _hold.Stop(); }

        private async void Held()
        {
            Tab tab = _current;
            uint finger = _holdId;
            JsonObject o = await AskAsync(Make("hit", "x", _holdAt.X, "y", _holdAt.Y), 1500);
            if (o == null || tab != _current || Number(o, "f") == 1) return;
            string link = Text(o, "a"), picture = Text(o, "i"), selected = Text(o, "s");
            if (link.Length == 0 && picture.Length == 0 && selected.Trim().Length == 0) return;
            Point2 now;   // the finger went on to scroll while the page answered
            if (_fingers.TryGetValue(finger, out now) && Math.Abs(now.X - _holdAt.X) + Math.Abs(now.Y - _holdAt.Y) > 12 * _raw) return;
            // the finger is still down: the page is told it went away, or lifting it would open the link
            Point2 at;
            if (_fingers.TryGetValue(finger, out at))
            {
                Engine.venetium_w10m_input_touch((int)finger, 3, at.X, at.Y, System.Diagnostics.Stopwatch.GetTimestamp());
                _fingers.Remove(finger);
            }
            if (link.Length > 0 || picture.Length > 0) ShowHold(link, Text(o, "t"), picture);
            else ShowSelection(selected);
        }

        private static bool IsWeb(string u) { return u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase); }

        private void ShowHold(string link, string words, string picture)
        {
            HoldItems.Children.Clear();
            HoldTitle.Text = words.Length > 0 ? words : link.Length > 0 ? Short(link) : picture.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? Rocka.Lang.L("imagem") : Short(picture);
            HoldAddress.Text = link.Length > 0 && words.Length > 0 ? Short(link) : string.Empty;
            HoldAddress.Visibility = HoldAddress.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (IsWeb(link))
            {
                if (!Browser.IsSite) HoldRow("\uE8A7", "abrir num separador novo", () => OpenTab(link, false));   // a site's own app has no list of tabs to find it in
                HoldRow("\uE8AD", "abrir e ver já", () => OpenTab(link, true));
            }
            if (link.Length > 0) HoldRow("\uE71B", "copiar a ligação", () => CopyText(link, "Ligação copiada."));
            if (words.Length > 0) HoldRow("\uE8C8", "copiar o texto", () => CopyText(words, "Texto copiado."));
            if (IsWeb(link)) HoldRow("\uE72D", "partilhar a ligação", () => { _shareLink = link; _shareTitle = words.Length > 0 ? words : link; DataTransferManager.ShowShareUI(); });
            if (picture.Length > 0)
            {
                HoldRow("\uE74E", "guardar a imagem", () => SavePicture(picture));
                if (IsWeb(picture))
                {
                    HoldRow("\uE8B9", "abrir a imagem num separador", () => OpenTab(picture, Browser.IsSite));
                    HoldRow("\uE8C8", "copiar o endereço da imagem", () => CopyText(picture, "Endereço copiado."));
                }
            }
            if (Browser.IsSite) HoldRow("\uE72C", "atualizar a página", () => { if (_started && _current != null) Engine.venetium_w10m_tab_reload(_current.Id); });   // it has no bar with that button
            HoldShade.Visibility = Visibility.Visible;
        }

        private void HoldRow(string glyph, string text, Action act)
        {
            StackPanel line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock { Text = glyph, Style = (Style)Application.Current.Resources["MenuGlyph"] });
            line.Children.Add(new TextBlock { Text = Rocka.Lang.L(text), Style = (Style)Application.Current.Resources["MenuText"] });
            Button b = new Button { Content = line, Style = (Style)Application.Current.Resources["MenuButton"] };
            b.Click += (s, e) => { HoldShade.Visibility = Visibility.Collapsed; act(); };
            HoldItems.Children.Add(b);
        }

        private void HoldShade_Tapped(object sender, TappedRoutedEventArgs e) { HoldShade.Visibility = Visibility.Collapsed; }

        private void OpenTab(string url, bool show)
        {
            if (!_started || _stopped) { ShowNotice(Rocka.Lang.L(StoppedText)); return; }
            int id = Engine.venetium_w10m_tab_create(Engine.U8(url), show ? 1 : 0);
            if (id <= 0) return;
            Tab t = FindOrAdd(id);
            if (show) Select(t); else ShowNotice(Rocka.Lang.L("Aberto num separador novo.") + " " + Rocka.Lang.L("Toca para o ver."), () => { if (_tabs.Contains(t)) ShowTab(t); });
        }

        // ---- pictures ----

        private static HttpClient _http;

        internal static HttpClient Web
        {
            get
            {
                if (_http == null)
                {
                    _http = new HttpClient();
                    _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/150.0.0.0 Mobile Safari/537.36");
                }
                return _http;
            }
        }

        private const ulong MostPicture = 30 * 1024 * 1024;

        private static async Task<IBuffer> GetPictureAsync(string url, string page, int seconds = 40)
        {
            if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = url.IndexOf(',');
                if (comma < 0) return null;
                string data = Uri.UnescapeDataString(url.Substring(comma + 1));
                byte[] raw = url.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(data) : Encoding.UTF8.GetBytes(data);
                return System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(raw);
            }
            Uri u, from;
            if (!IsWeb(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return null;
            using (HttpRequestMessage ask = new HttpRequestMessage(HttpMethod.Get, u))
            {
                // only the site's name, as a browser sends it: many sites refuse their pictures to nobody in particular
                if (Uri.TryCreate(page, UriKind.Absolute, out from) && IsWeb(page) && !(from.Scheme == "https" && u.Scheme == "http")) ask.Headers.Referer = new Uri(from.Scheme + "://" + from.Authority + "/");
                using (System.Threading.CancellationTokenSource stop = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(seconds)))
                using (HttpResponseMessage r = await Web.SendRequestAsync(ask, HttpCompletionOption.ResponseHeadersRead).AsTask(stop.Token))
                {
                    r.EnsureSuccessStatusCode();
                    if ((r.Content.Headers.ContentLength ?? 0) > MostPicture) return null;
                    using (Stream from2 = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(await r.Content.ReadAsInputStreamAsync().AsTask(stop.Token)))
                    using (MemoryStream all = new MemoryStream())
                    {
                        byte[] part = new byte[65536];
                        for (int n; (n = await from2.ReadAsync(part, 0, part.Length, stop.Token)) > 0;)
                        {
                            all.Write(part, 0, n);
                            if ((ulong)all.Length > MostPicture) return null;   // no picture is that big: the phone's memory first
                        }
                        return System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(all.ToArray());
                    }
                }
            }
        }

        // the kind is read from the picture itself: addresses and servers often say another
        private static string KindOf(byte[] b)
        {
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) return ".jpg";
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 'P') return ".png";
            if (b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return ".gif";
            if (b.Length > 12 && b[0] == 'R' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B') return ".webp";
            if (b.Length > 12 && b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p') return b[8] == 'a' && b[9] == 'v' ? ".avif" : ".heic";
            string start = Encoding.UTF8.GetString(b, 0, Math.Min(b.Length, 400)).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
            return start.IndexOf("<svg", StringComparison.OrdinalIgnoreCase) >= 0 ? ".svg" : null;
        }

        private async void SavePicture(string url)
        {
            if (url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase))
            {
                _askedByPerson = DateTime.UtcNow;
                Order(_current, Make("save", "u", url, "name", "imagem"));   // only the page can reach it: it goes to Transferências
                return;
            }
            ShowNotice(Rocka.Lang.L("A guardar a imagem..."));
            try
            {
                IBuffer data = await GetPictureAsync(url, _current == null ? string.Empty : _current.Url);
                byte[] bytes = data == null ? new byte[0] : System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(data);
                string kind = KindOf(bytes);
                if (kind == null) { ShowNotice(Rocka.Lang.L("O site não deixou guardar esta imagem.")); return; }
                Uri u;
                string name = IsWeb(url) && Uri.TryCreate(url, UriKind.Absolute, out u) ? Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(u.AbsolutePath)) : string.Empty;
                name = FileName(name);
                if (name.Length < 2) name = "imagem " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
                StorageFolder dir = await KnownFolders.PicturesLibrary.CreateFolderAsync("Metro", CreationCollisionOption.OpenIfExists);
                StorageFile f = await dir.CreateFileAsync(name + kind, CreationCollisionOption.GenerateUniqueName);
                try { await FileIO.WriteBytesAsync(f, bytes); }
                catch (Exception) { try { await f.DeleteAsync(); } catch (Exception) { } throw; }
                ShowNotice(Rocka.Lang.L("Imagem guardada em Imagens, na pasta Metro.") + " " + Rocka.Lang.L("Toca para abrir."), async () => { try { await Windows.System.Launcher.LaunchFileAsync(f); } catch (Exception) { } });
            }
            catch (Exception ex)
            {
                Log.Write("imagem: " + ex.Message);
                ShowNotice(Rocka.Lang.L("A imagem não foi guardada:") + " " + Rocka.Falhas.Say(ex));
            }
        }

        internal static string FileName(string s)
        {
            string clean = new string((s ?? string.Empty).Select(c => c < 32 || "\\/:*?\"<>|".IndexOf(c) >= 0 ? ' ' : c).ToArray()).Trim(' ', '.');
            return clean.Length > 80 ? clean.Substring(0, 80).Trim() : clean;
        }

        // ---- selected text ----

        private string _selected = string.Empty;

        // a line on the screen; the whole of a long page would hold the app up
        private static string Short(string s) { s = s.Length > 300 ? s.Substring(0, 300) : s; return s.Trim().Replace("\n", " "); }

        private void ShowSelection(string text)
        {
            FindClose();
            _selected = text;
            SelectedText.Text = Short(text);
            SelectBar.Visibility = Visibility.Visible;
        }

        private async void Select_Click(object sender, RoutedEventArgs e)
        {
            string op = (string)((FrameworkElement)sender).Tag;
            JsonObject o = await AskAsync(Make("select", "op", op));
            string s = Text(o, "s");
            if (s.Length > 0) ShowSelection(s);
        }

        private void SelectCopy_Click(object sender, RoutedEventArgs e) { string s = _selected; SelectClose(); CopyText(s, "Texto copiado."); }

        private void SelectSearch_Click(object sender, RoutedEventArgs e)
        {
            string s = _selected.Trim();
            SelectClose();
            if (s.Length > 0) OpenTab(Browser.SearchFor(s.Length > 300 ? s.Substring(0, 300) : s), true);
        }

        private void SelectClose_Click(object sender, RoutedEventArgs e) { SelectClose(); }

        private void SelectClose()
        {
            if (SelectBar.Visibility != Visibility.Visible) return;
            SelectBar.Visibility = Visibility.Collapsed;
            Order(_current, Make("select", "op", "none"));
        }

        // ---- words in the page ----

        private int _findAt;

        private void Find_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            if (_current == null || _current.IsBlank) { ShowNotice(Rocka.Lang.L("Abre primeiro uma página.")); return; }
            SelectClose();
            FindCount.Text = string.Empty;
            FindBar.Visibility = Visibility.Visible;
            FindBox.Focus(FocusState.Programmatic);
            FindBox.SelectAll();
        }

        private int _findTurn;

        private async Task FindAsync(int n, bool fresh = false)
        {
            string q = FindBox.Text.Trim();
            int turn = ++_findTurn;
            if (q.Length == 0) { FindCount.Text = string.Empty; Order(_current, Make("find", "q", string.Empty)); return; }
            JsonObject o = await AskAsync(Make("find", "q", q, "n", n, "f", fresh ? 1 : 0));
            if (turn != _findTurn || FindBar.Visibility != Visibility.Visible) return;
            if (o == null || Text(o, "e").Length > 0) { FindCount.Text = "?"; return; }
            _findAt = Number(o, "n");
            int all = Number(o, "c");
            FindCount.Text = all == 0 ? "0" : (_findAt + 1) + "/" + all + (all >= 1000 ? "+" : string.Empty);
        }

        private async void FindBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string q = FindBox.Text;
            await Task.Delay(350);   // the whole word, not each letter
            if (q == FindBox.Text && FindBar.Visibility == Visibility.Visible) await FindAsync(0, true);
        }

        private async void FindBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            FindBox.IsEnabled = false;   // the keyboard goes down, as with the address
            FindBox.IsEnabled = true;
            await FindAsync(_findAt + 1);
        }

        private async void FindNext_Click(object sender, RoutedEventArgs e) { await FindAsync(_findAt + 1); }
        private async void FindBack_Click(object sender, RoutedEventArgs e) { await FindAsync(_findAt - 1); }
        private void FindClose_Click(object sender, RoutedEventArgs e) { FindClose(); }

        private void FindClose()
        {
            if (FindBar.Visibility != Visibility.Visible) return;
            FindBar.Visibility = Visibility.Collapsed;
            _findTurn++;
            Order(_current, Make("find", "q", string.Empty));
        }

        // another page or tab in front: what was held, selected or looked for was in the one before
        private void ClosePageBars()
        {
            HoldStop();
            _findTurn++;
            HoldShade.Visibility = SelectBar.Visibility = FindBar.Visibility = Visibility.Collapsed;
        }

        // ---- sound ----

        // the phone keeps an app with sound going when the screen goes off; a site the person did not choose for that is paused
        private void PauseUnwanted()
        {
            if (!PageAnswers) return;
            foreach (Tab t in _tabs)
                if (!t.IsBlank && !t.Unloaded && !Browser.KeepsSound(t.Host)) Order(t, Make("pause"));
        }

        // ---- the page as a PDF ----

        private bool _printing;

        // a run says only what is different from the text it is in
        private static Piece Read(JsonObject o, Piece of)
        {
            Func<string, bool, bool> flag = (k, or) => o.ContainsKey(k) ? Number(o, k) > 0 : or;
            Piece p = new Piece
            {
                Kind = Text(o, "k"), Text = Text(o, "t"), Size = o.ContainsKey("s") ? Real(o, "s") : of == null ? 0 : of.Size, Wide = Real(o, "w"),
                Bold = flag("b", of != null && of.Bold), Italic = flag("i", of != null && of.Italic), Under = flag("u", of != null && of.Under), GoesOn = flag("n", false),
                Ink = o.ContainsKey("c") ? Text(o, "c") : of == null ? string.Empty : of.Ink, Behind = Text(o, "g"), Side = Text(o, "a"), Mark = Text(o, "m")
            };
            IJsonValue v;
            if (o.TryGetValue("d", out v) && v.ValueType == JsonValueType.Array) p.Cells = v.GetArray().Where(x => x.ValueType == JsonValueType.String).Select(x => x.GetString()).ToList();
            if (of == null && o.TryGetValue("r", out v) && v.ValueType == JsonValueType.Array) p.Runs = v.GetArray().Where(x => x.ValueType == JsonValueType.Object).Select(x => Read(x.GetObject(), p)).ToList();
            return p;
        }

        private async void Pdf_Click(object sender, RoutedEventArgs e)
        {
            MenuShade.Visibility = Visibility.Collapsed;
            if (_current == null || _current.IsBlank) { ShowNotice(Rocka.Lang.L("Abre primeiro uma página.")); return; }
            if (_printing) return;
            _printing = true;
            string path = null;
            try
            {
                ShowNotice(Rocka.Lang.L("A preparar o PDF..."));
                string page = _current.Url;
                JsonObject o = await AskAsync(Make("pieces"), 20000);
                List<Piece> all = new List<Piece>();
                IJsonValue list;
                if (o != null && o.TryGetValue("p", out list) && list.ValueType == JsonValueType.Array)
                    foreach (IJsonValue v in list.GetArray())
                        if (v.ValueType == JsonValueType.Object) all.Add(Read(v.GetObject(), null));
                if (o == null) { ShowNotice(Rocka.Lang.L("A página não respondeu. Espera que acabe de carregar e tenta outra vez.")); return; }
                if (all.Count == 0) { ShowNotice(Rocka.Lang.L("Esta página não tem texto para guardar.")); return; }
                string title = Text(o, "title");
                if (title.Length == 0) title = Browser.Host(page);
                Paper paper = new Paper(PrintHost, u => GetPictureAsync(u, page, 10), Text(o, "g"));
                byte[] pdf = await paper.MakeAsync(title, page, all, n => ShowNotice(Rocka.Lang.L("A preparar o PDF...") + " " + n));
                Directory.CreateDirectory(Staging);
                string name = FileName(title);
                if (name.Length == 0) name = "pagina";
                path = Path.Combine(Staging, name + ".pdf");
                for (int i = 2; File.Exists(path); i++) path = Path.Combine(Staging, name + " (" + i + ").pdf");
                string to = path;
                await Task.Run(() => File.WriteAllBytes(to, pdf));
                SaveDownload(path);   // on to Transferências, with the notice that opens it
            }
            catch (Exception ex)
            {
                Log.Write("pdf: " + ex);
                ShowNotice(Rocka.Lang.L("O PDF não foi guardado:") + " " + Rocka.Falhas.Say(ex));
            }
            finally { _printing = false; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Web.Http;
using Windows.Web.Http.Filters;
using Windows.Web.Http.Headers;

namespace Nuvem
{
    /// <summary>One file or folder in the Drive, as the list shows it.</summary>
    public sealed class Ficheiro
    {
        /// <summary>Id is the thing itself; Target what it opens (another file, when it is a shortcut).</summary>
        public string Id, Target, Type, Link = string.Empty, Next;
        /// <summary>What Google says this person may do with it.</summary>
        public bool CanBin = true, CanAdd = true, Mine = true;
        public long Size;
        public DateTimeOffset When;
        public string Name { get; set; }

        private const string Google = "application/vnd.google-apps.";
        public bool Folder { get { return Type == Google + "folder"; } }
        /// <summary>The last row, that brings the next ones.</summary>
        public bool More { get { return Next != null; } }
        /// <summary>Made in Google's own editors: it has no bytes of its own.</summary>
        public bool Online { get { return !Folder && Type != null && Type.StartsWith(Google, StringComparison.Ordinal); } }
        /// <summary>Of those, the ones Google hands over as a PDF.</summary>
        public bool AsPdf { get { return Type == Google + "document" || Type == Google + "spreadsheet" || Type == Google + "presentation" || Type == Google + "drawing"; } }
        public string FileName { get { return AsPdf ? Name + ".pdf" : Name; } }

        public string Glyph
        {
            get
            {
                if (More) return "\uE70D";
                if (Folder) return "\uE8B7";
                if (Type == Google + "spreadsheet") return "\uE8A9";
                if (Type == Google + "presentation") return "\uE786";
                string t = Type ?? string.Empty;
                return t.StartsWith("image/", StringComparison.Ordinal) ? "\uEB9F" : t.StartsWith("video/", StringComparison.Ordinal) ? "\uE714"
                    : t.StartsWith("audio/", StringComparison.Ordinal) ? "\uE8D6" : t == "application/pdf" ? "\uEA90" : "\uE8A5";
            }
        }

        public string Meta { get { return More ? string.Empty : (Folder ? Rocka.Lingua.T("pasta", "folder") : Online ? Kind : SizeOf(Size)) + (Mine ? string.Empty : " · " + Rocka.Lingua.T("de outra pessoa", "someone else's")) + " · " + When.ToLocalTime().ToString("d MMM yyyy, HH:mm", Rocka.Lingua.Culture); } }

        private string Kind { get { return Type == Google + "document" ? "Docs" : Type == Google + "spreadsheet" ? "Sheets" : Type == Google + "presentation" ? "Slides" : "Google"; } }

        public static string SizeOf(long n)
        {
            return n < 1024 ? n + " B" : n < 1024 * 1024 ? (n / 1024.0).ToString("0") + " KB" : n < 1024L * 1024 * 1024 ? (n / 1048576.0).ToString("0.0") + " MB" : (n / 1073741824.0).ToString("0.00") + " GB";
        }
    }

    public enum Onde { Recentes, Pasta, Partilhados, Procura }

    /// <summary>Where in the Drive the list is; what came stays with it, so going back is at once.</summary>
    internal sealed class Lugar
    {
        public Onde Kind;
        public string Id, Name, Words;
        public bool CanAdd = true;
        public List<Ficheiro> List;
        public double At;   // how far down it was
    }

    /// <summary>
    /// The person's Google Drive, through its official API (v3) and the account all our apps share: the whole of it with the permission "drive";
    /// with the one from before, "drive.file", only what our own apps put there. What other apps share here goes in a folder named "Lumia".
    /// </summary>
    internal static class Drive
    {
        private const string Root = "https://www.googleapis.com/drive/v3/", FolderName = "Lumia", FolderType = "application/vnd.google-apps.folder";
        private const uint Piece = 4 * 256 * 1024;   // pieces must be whole multiples of 256 KB
        // a piece taken is answered with 308, which here means "go on", not "go elsewhere"
        private static readonly HttpClient Http = new HttpClient(new HttpBaseProtocolFilter { AllowAutoRedirect = false });
        private static readonly HttpClient Get = new HttpClient();   // reading may be sent elsewhere for the bytes

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        private static async Task<HttpResponseMessage> SendAsync(HttpClient http, Func<HttpRequestMessage> make, HttpCompletionOption until = HttpCompletionOption.ResponseContentRead, CancellationToken stop = default(CancellationToken))
        {
            for (int turn = 0; ; turn++)
            {
                string token = await Rocka.ContaGoogle.TokenAsync();
                if (token == null) throw new InvalidOperationException(T("A entrada na Google acabou. Entra outra vez.", "The Google sign-in ended. Sign in again."));
                HttpRequestMessage ask = make();
                ask.Headers.Authorization = new HttpCredentialsHeaderValue("Bearer", token);
                HttpResponseMessage r;
                using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop)) { limit.CancelAfter(90000); r = await http.SendRequestAsync(ask, until).AsTask(limit.Token); }
                if (r.StatusCode == HttpStatusCode.Unauthorized && turn == 0) { r.Dispose(); Rocka.ContaGoogle.Stale(); continue; }
                return r;
            }
        }

        private static async Task<Exception> WhyAsync(HttpResponseMessage r)
        {
            string body = string.Empty;
            try { body = (await r.Content.ReadAsStringAsync()).ToLowerInvariant(); } catch (Exception) { }
            if (body.Contains("accessnotconfigured") || body.Contains("has not been used") || body.Contains("service_disabled"))
                return new InvalidOperationException(T("Falta ativar a \"Google Drive API\" no teu projeto, em console.cloud.google.com > APIs e serviços > Biblioteca.", "The \"Google Drive API\" is not enabled in your project, at console.cloud.google.com > APIs & services > Library."));
            if (body.Contains("storagequotaexceeded")) return new InvalidOperationException(T("O teu Drive está cheio.", "Your Drive is full."));
            if (body.Contains("exportsizelimitexceeded")) return new InvalidOperationException(T("Este documento é grande demais para a Google o dar em PDF. Abre-o no site.", "This document is too large for Google to give as a PDF. Open it on the site."));
            if (body.Contains("insufficientfilepermissions") || body.Contains("cannotdownload") || body.Contains("insufficientparentpermissions")) return new InvalidOperationException(T("Quem partilhou isto não te deixa fazer essa mudança.", "Whoever shared this does not let you do that."));
            if (body.Contains("insufficient")) return new InvalidOperationException(T("Falta a permissão do Drive. Entra outra vez com a Google e deixa-a marcada.", "The Drive permission is missing. Sign in with Google again and leave it ticked."));
            if (r.StatusCode == HttpStatusCode.NotFound) return new InvalidOperationException(T("Este ficheiro já não está no Drive.", "This file is no longer in the Drive."));
            return new InvalidOperationException(T("A Google recusou o pedido (", "Google refused the request (") + (int)r.StatusCode + ").");
        }

        private static async Task<JsonObject> JsonAsync(HttpMethod method, string path, JsonObject body = null)
        {
            using (HttpResponseMessage r = await SendAsync(Get, () =>
            {
                HttpRequestMessage m = new HttpRequestMessage(method, new Uri(Root + path));
                if (body != null) m.Content = new HttpStringContent(body.Stringify(), UnicodeEncoding.Utf8, "application/json");
                return m;
            }))
            {
                if (!r.IsSuccessStatusCode) throw await WhyAsync(r);
                JsonObject o;
                return JsonObject.TryParse(await r.Content.ReadAsStringAsync(), out o) ? o : new JsonObject();
            }
        }

        private static string S(JsonObject o, string k) { return o.ContainsKey(k) && o[k].ValueType == JsonValueType.String ? o[k].GetString() : string.Empty; }

        private const string Fields = "id,name,mimeType,size,modifiedTime,ownedByMe,webViewLink,shortcutDetails(targetId,targetMimeType),capabilities(canTrash,canAddChildren)";
        private static string Quoted(string s) { return "'" + s.Replace("\\", "\\\\").Replace("'", "\\'") + "'"; }

        /// <summary>One screenful (100) of a place; the last row brings the next ones. With only our own files allowed, they all come in one list.</summary>
        public static async Task<List<Ficheiro>> ListAsync(Lugar place, bool all, string page)
        {
            string q = "trashed = false", order = "folder,name_natural";
            if (place.Kind == Onde.Procura) { q += " and fullText contains " + Quoted(place.Words); order = null; }   // Google orders these by itself, and refuses another order
            else if (!all) { q += " and mimeType != '" + FolderType + "'"; order = "modifiedTime desc"; }
            else if (place.Kind == Onde.Pasta) q += " and " + Quoted(place.Id) + " in parents";
            else if (place.Kind == Onde.Partilhados) { q += " and sharedWithMe = true"; order = "sharedWithMeTime desc"; }
            else { q += " and mimeType != '" + FolderType + "'"; order = "modifiedTime desc"; }
            JsonObject root = await JsonAsync(HttpMethod.Get, "files?spaces=drive&supportsAllDrives=true&includeItemsFromAllDrives=true&pageSize=100&q=" + Uri.EscapeDataString(q) + (order == null ? string.Empty : "&orderBy=" + Uri.EscapeDataString(order))
                + "&fields=" + Uri.EscapeDataString("nextPageToken,files(" + Fields + ")") + (string.IsNullOrEmpty(page) ? string.Empty : "&pageToken=" + Uri.EscapeDataString(page)));
            List<Ficheiro> list = new List<Ficheiro>();
            foreach (IJsonValue v in root.GetNamedArray("files", new JsonArray())) if (v.ValueType == JsonValueType.Object) list.Add(Read(v.GetObject()));
            string next = S(root, "nextPageToken");
            if (next.Length > 0) list.Add(new Ficheiro { Name = T("mostrar mais", "show more"), Next = next });
            return list;
        }

        private static bool B(JsonObject o, string k, bool other) { return o != null && o.ContainsKey(k) && o[k].ValueType == JsonValueType.Boolean ? o[k].GetBoolean() : other; }
        private static JsonObject O(JsonObject o, string k) { return o.ContainsKey(k) && o[k].ValueType == JsonValueType.Object ? o[k].GetObject() : null; }

        private static Ficheiro Read(JsonObject o)
        {
            long size;
            DateTimeOffset when;
            long.TryParse(S(o, "size"), out size);
            DateTimeOffset.TryParse(S(o, "modifiedTime"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out when);
            JsonObject to = O(o, "shortcutDetails"), may = O(o, "capabilities");
            Ficheiro f = new Ficheiro { Id = S(o, "id"), Target = S(o, "id"), Name = S(o, "name"), Type = S(o, "mimeType"), Link = S(o, "webViewLink"), Size = size, When = when, Mine = B(o, "ownedByMe", true), CanBin = B(may, "canTrash", true), CanAdd = B(may, "canAddChildren", true) };
            if (to != null && S(to, "targetId").Length > 0) { f.Target = S(to, "targetId"); f.Type = S(to, "targetMimeType"); f.Link = string.Empty; f.CanAdd = true; }   // the shortcut's size and page are its own, not the file's
            return f;
        }

        // the folder for what other apps share here: the one used before while it is there, else one of the person's own with that name. Never one somebody
        // else shared under the same name. It is asked each time, as the person may have thrown it away
        public static async Task<string> FolderAsync(string folderName = FolderName, CancellationToken stop = default(CancellationToken))
        {
            var kept = ApplicationData.Current.LocalSettings.Values;
            string key = "pasta-" + folderName.ToLowerInvariant(), who = Rocka.ContaGoogle.Which, was = kept.ContainsKey(key) ? kept[key] as string : null;
            if (was != null && was.StartsWith(who + "|", StringComparison.Ordinal))
            {
                string id = was.Substring(who.Length + 1);
                using (HttpResponseMessage r = await SendAsync(Get, () => new HttpRequestMessage(HttpMethod.Get, new Uri(Root + "files/" + Uri.EscapeDataString(id) + "?fields=trashed")), HttpCompletionOption.ResponseContentRead, stop))
                {
                    if (r.StatusCode != HttpStatusCode.NotFound)
                    {
                        if (!r.IsSuccessStatusCode) throw await WhyAsync(r);
                        JsonObject o;
                        if (JsonObject.TryParse(await r.Content.ReadAsStringAsync(), out o) && !B(o, "trashed", false)) return id;
                    }
                }
            }
            stop.ThrowIfCancellationRequested();
            JsonObject root = await JsonAsync(HttpMethod.Get, "files?spaces=drive&pageSize=1&orderBy=createdTime&fields=" + Uri.EscapeDataString("files(id)") + "&q=" + Uri.EscapeDataString("trashed = false and 'me' in owners and mimeType = '" + FolderType + "' and name = " + Quoted(folderName)));
            JsonArray found = root.GetNamedArray("files", new JsonArray());
            string got;
            if (found.Count > 0) got = S(found.GetObjectAt(0), "id");
            else
            {
                JsonObject o = new JsonObject();
                o["name"] = JsonValue.CreateStringValue(folderName);
                o["mimeType"] = JsonValue.CreateStringValue(FolderType);
                got = S(await JsonAsync(HttpMethod.Post, "files?fields=id", o), "id");
            }
            kept[key] = who + "|" + got;
            return got;
        }

        /// <summary>Sends a file in pieces: a line that falls goes on from the last piece Google has, not from the start.</summary>
        /// <param name="name">Another name than the file has here.</param>
        /// <param name="marks">Words only our own client sees on it (appProperties).</param>
        /// <returns>What Google says it has now: id, size, md5Checksum.</returns>
        public static async Task<JsonObject> SendAsync(StorageFile file, string folder, IProgress<double> progress, CancellationToken stop, string name = null, JsonObject marks = null)
        {
            if (folder == null) folder = await FolderAsync(FolderName, stop);
            using (IRandomAccessStreamWithContentType source = await file.OpenReadAsync())
            {
                ulong size = source.Size;
                string type = string.IsNullOrEmpty(file.ContentType) ? "application/octet-stream" : file.ContentType;
                JsonObject meta = new JsonObject();
                meta["name"] = JsonValue.CreateStringValue(name ?? file.Name);
                JsonArray parents = new JsonArray();
                parents.Add(JsonValue.CreateStringValue(folder));
                meta["parents"] = parents;
                if (marks != null) meta["appProperties"] = marks;
                Uri place;
                using (HttpResponseMessage r = await SendAsync(Http, () =>
                {
                    HttpRequestMessage m = new HttpRequestMessage(HttpMethod.Post, new Uri("https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&supportsAllDrives=true&fields=id,size,md5Checksum"));
                    m.Headers["X-Upload-Content-Type"] = type;
                    m.Headers["X-Upload-Content-Length"] = size.ToString();
                    m.Content = new HttpStringContent(meta.Stringify(), UnicodeEncoding.Utf8, "application/json");
                    return m;
                }, HttpCompletionOption.ResponseContentRead, stop))
                {
                    if (!r.IsSuccessStatusCode) throw await WhyAsync(r);
                    place = r.Headers.Location;
                    if (place == null) throw new InvalidOperationException(T("A Google não disse para onde enviar.", "Google did not say where to send it."));
                }
                ulong at = 0, best = 0;
                int failed = 0;
                bool ask = false;   // after a failure: ask Google how much it has before going on
                while (true)
                {
                    stop.ThrowIfCancellationRequested();
                    try
                    {
                        IBuffer bytes = null;
                        if (!ask && size > 0)
                        {
                            source.Seek(at);
                            bytes = await source.ReadAsync(new Windows.Storage.Streams.Buffer(Piece), (uint)Math.Min(Piece, size - at), InputStreamOptions.None);
                            if (bytes.Length == 0) throw new InvalidOperationException(T("O ficheiro mudou enquanto era enviado.", "The file changed while it was being sent."));
                        }
                        ulong first = at;
                        bool asking = ask;
                        using (HttpResponseMessage r = await SendAsync(Http, () =>
                        {
                            HttpRequestMessage m = new HttpRequestMessage(HttpMethod.Put, place) { Content = new HttpBufferContent(bytes ?? new Windows.Storage.Streams.Buffer(0)) };
                            if (asking) m.Content.Headers.ContentRange = new HttpContentRangeHeaderValue(size);
                            else if (bytes != null) m.Content.Headers.ContentRange = new HttpContentRangeHeaderValue(first, first + bytes.Length - 1, size);
                            return m;
                        }, HttpCompletionOption.ResponseContentRead, stop))
                        {
                            int code = (int)r.StatusCode;
                            if (r.IsSuccessStatusCode)
                            {
                                progress?.Report(1);
                                JsonObject o;
                                return JsonObject.TryParse(await r.Content.ReadAsStringAsync(), out o) ? o : new JsonObject();
                            }
                            if (code == 308)
                            {
                                at = Have(r);
                                ask = false;
                                if (at > best) { best = at; failed = 0; }   // going forward; standing still counts as failing
                                else if (!asking && ++failed > 5) throw new InvalidOperationException(T("A Google não está a aceitar o ficheiro. Tenta mais tarde.", "Google is not taking the file. Try later."));
                                progress?.Report(size == 0 ? 0 : (double)at / size);
                                continue;
                            }
                            if (code < 500 && code != 429) throw await WhyAsync(r);
                        }
                        if (++failed > 5) throw new InvalidOperationException(T("A Google não está a aceitar o ficheiro. Tenta mais tarde.", "Google is not taking the file. Try later."));
                    }
                    catch (InvalidOperationException) { throw; }
                    catch (Exception) when (!stop.IsCancellationRequested && ++failed <= 5) { }
                    ask = true;
                    await Task.Delay(1500 * failed, stop);
                }
            }
        }

        /// <summary>Everything of ours that carries this mark, in whatever folder it is: id, name, size, createdTime, appProperties.</summary>
        public static async Task<List<JsonObject>> MarkedAsync(string mark)
        {
            List<JsonObject> all = new List<JsonObject>();
            string page = string.Empty;
            do
            {
                JsonObject root = await JsonAsync(HttpMethod.Get, "files?spaces=drive&pageSize=200&orderBy=createdTime%20desc&q=" + Uri.EscapeDataString("trashed = false and appProperties has { key=" + Quoted(mark) + " and value='1' }")
                    + "&fields=" + Uri.EscapeDataString("nextPageToken,files(id,name,size,createdTime,appProperties,mimeType)") + (page.Length == 0 ? string.Empty : "&pageToken=" + Uri.EscapeDataString(page)));
                foreach (IJsonValue v in root.GetNamedArray("files", new JsonArray())) if (v.ValueType == JsonValueType.Object) all.Add(v.GetObject());
                page = S(root, "nextPageToken");
            }
            while (page.Length > 0 && all.Count < 2000);
            return all;
        }

        // "Range: bytes=0-1048575": the last byte Google has; no header means none yet
        private static ulong Have(HttpResponseMessage r)
        {
            string range;
            ulong last;
            if (!r.Headers.TryGetValue("Range", out range)) return 0;
            int dash = range.LastIndexOf('-');
            return dash >= 0 && ulong.TryParse(range.Substring(dash + 1), out last) ? last + 1 : 0;
        }

        /// <summary>Brings a file to the app's own temporary folder, whole or not at all.</summary>
        public static async Task<StorageFile> BringAsync(Ficheiro f, IProgress<double> progress, CancellationToken stop)
        {
            string name = f.FileName;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim().TrimEnd('.');
            if (name.Length == 0) name = "ficheiro";
            if (name.Length > 100) name = name.Substring(0, 60) + Path.GetExtension(name);
            StorageFolder box = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("abertos", CreationCollisionOption.OpenIfExists);
            StorageFile to = await box.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName);
            bool whole = false;
            try
            {
                using (HttpResponseMessage r = await SendAsync(Get, () => new HttpRequestMessage(HttpMethod.Get, new Uri(Root + "files/" + Uri.EscapeDataString(f.Target) + (f.AsPdf ? "/export?mimeType=application%2Fpdf" : "?alt=media&supportsAllDrives=true"))), HttpCompletionOption.ResponseHeadersRead, stop))
                {
                    if (!r.IsSuccessStatusCode) throw await WhyAsync(r);
                    long done = 0;
                    using (Stream from = (await r.Content.ReadAsInputStreamAsync()).AsStreamForRead())
                    using (Stream into = await to.OpenStreamForWriteAsync())
                    {
                        byte[] some = new byte[64 * 1024];
                        while (true)
                        {
                            stop.ThrowIfCancellationRequested();
                            Task<int> read = from.ReadAsync(some, 0, some.Length);
                            if (await Task.WhenAny(read, Task.Delay(60000, stop)) != read) { stop.ThrowIfCancellationRequested(); throw new TimeoutException(); }
                            int n = await read;
                            if (n == 0) break;
                            await into.WriteAsync(some, 0, n);
                            done += n;
                            if (f.Size > 0 && !f.AsPdf) progress?.Report((double)done / f.Size);
                        }
                        await into.FlushAsync();
                    }
                    if (f.Size > 0 && !f.AsPdf && done != f.Size) throw new InvalidOperationException(T("O ficheiro não veio inteiro. Tenta outra vez.", "The file did not come whole. Try again."));
                }
                whole = true;
                return to;
            }
            finally { if (!whole) try { await to.DeleteAsync(); } catch (Exception) { } }
        }

        /// <summary>What was opened before goes from the temporary folder (a photo or a film may be large).</summary>
        public static async Task TidyAsync()
        {
            try
            {
                StorageFolder box = await ApplicationData.Current.TemporaryFolder.TryGetItemAsync("abertos") as StorageFolder;
                if (box != null) await box.DeleteAsync(StorageDeleteOption.PermanentDelete);
            }
            catch (Exception) { }
        }

        /// <summary>To the Drive's bin, where it can be had back for 30 days.</summary>
        public static Task BinAsync(Ficheiro f)
        {
            JsonObject o = new JsonObject();
            o["trashed"] = JsonValue.CreateBooleanValue(true);
            return JsonAsync(HttpMethod.Patch, "files/" + Uri.EscapeDataString(f.Id) + "?supportsAllDrives=true&fields=id", o);
        }
    }
}

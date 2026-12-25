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
    /// <summary>One file in the Drive, as the list shows it.</summary>
    public sealed class Ficheiro
    {
        public string Id, Type;
        public long Size;
        public DateTimeOffset When;
        public string Name { get; set; }

        public string Glyph
        {
            get
            {
                string t = Type ?? string.Empty;
                return t.StartsWith("image/", StringComparison.Ordinal) ? "\uEB9F" : t.StartsWith("video/", StringComparison.Ordinal) ? "\uE714"
                    : t.StartsWith("audio/", StringComparison.Ordinal) ? "\uE8D6" : t == "application/pdf" ? "\uEA90" : "\uE8A5";
            }
        }

        public string Meta { get { return SizeOf(Size) + " · " + When.ToLocalTime().ToString("d MMM yyyy, HH:mm", Rocka.Lingua.Culture); } }

        public static string SizeOf(long n)
        {
            return n < 1024 ? n + " B" : n < 1024 * 1024 ? (n / 1024.0).ToString("0") + " KB" : n < 1024L * 1024 * 1024 ? (n / 1048576.0).ToString("0.0") + " MB" : (n / 1073741824.0).ToString("0.00") + " GB";
        }
    }

    /// <summary>
    /// The person's Google Drive, through its official API (v3) and the account all our apps share. The permission is "drive.file": the app
    /// sees and changes only the files our own apps put there, never the rest of the Drive. They go in a folder named "Lumia".
    /// </summary>
    internal static class Drive
    {
        private const string Root = "https://www.googleapis.com/drive/v3/", FolderName = "Lumia", FolderType = "application/vnd.google-apps.folder";
        private const uint Piece = 4 * 256 * 1024;   // pieces must be whole multiples of 256 KB
        // a piece taken is answered with 308, which here means "go on", not "go elsewhere"
        private static readonly HttpClient Http = new HttpClient(new HttpBaseProtocolFilter { AllowAutoRedirect = false });
        private static readonly HttpClient Get = new HttpClient();   // reading may be sent elsewhere for the bytes
        private static string _folder;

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

        /// <summary>What our apps keep there, newest first (300 at most).</summary>
        public static async Task<List<Ficheiro>> ListAsync()
        {
            List<Ficheiro> list = new List<Ficheiro>();
            string page = string.Empty;
            for (int i = 0; i < 3; i++)
            {
                JsonObject root = await JsonAsync(HttpMethod.Get, "files?spaces=drive&pageSize=100&orderBy=" + Uri.EscapeDataString("modifiedTime desc")
                    + "&q=" + Uri.EscapeDataString("trashed = false and mimeType != '" + FolderType + "'") + "&fields=" + Uri.EscapeDataString("nextPageToken,files(id,name,mimeType,size,modifiedTime)")
                    + (page.Length > 0 ? "&pageToken=" + Uri.EscapeDataString(page) : string.Empty));
                foreach (IJsonValue v in root.GetNamedArray("files", new JsonArray()))
                {
                    if (v.ValueType != JsonValueType.Object) continue;
                    JsonObject o = v.GetObject();
                    long size;
                    DateTimeOffset when;
                    long.TryParse(S(o, "size"), out size);
                    DateTimeOffset.TryParse(S(o, "modifiedTime"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out when);
                    list.Add(new Ficheiro { Id = S(o, "id"), Name = S(o, "name"), Type = S(o, "mimeType"), Size = size, When = when });
                }
                page = S(root, "nextPageToken");
                if (page.Length == 0) break;
            }
            return list;
        }

        // the folder our files go in; asked for by name, as the person may have thrown the old one away
        private static async Task<string> FolderAsync()
        {
            if (_folder != null) return _folder;
            JsonObject root = await JsonAsync(HttpMethod.Get, "files?spaces=drive&pageSize=1&fields=" + Uri.EscapeDataString("files(id)") + "&q=" + Uri.EscapeDataString("trashed = false and mimeType = '" + FolderType + "' and name = '" + FolderName + "'"));
            JsonArray found = root.GetNamedArray("files", new JsonArray());
            if (found.Count > 0) return _folder = S(found.GetObjectAt(0), "id");
            JsonObject o = new JsonObject();
            o["name"] = JsonValue.CreateStringValue(FolderName);
            o["mimeType"] = JsonValue.CreateStringValue(FolderType);
            return _folder = S(await JsonAsync(HttpMethod.Post, "files?fields=id", o), "id");
        }

        /// <summary>Sends a file in pieces: a line that falls goes on from the last piece Google has, not from the start.</summary>
        public static async Task SendAsync(StorageFile file, IProgress<double> progress, CancellationToken stop)
        {
            _folder = null;
            string folder = await FolderAsync();
            using (IRandomAccessStreamWithContentType source = await file.OpenReadAsync())
            {
                ulong size = source.Size;
                string type = string.IsNullOrEmpty(file.ContentType) ? "application/octet-stream" : file.ContentType;
                JsonObject meta = new JsonObject();
                meta["name"] = JsonValue.CreateStringValue(file.Name);
                JsonArray parents = new JsonArray();
                parents.Add(JsonValue.CreateStringValue(folder));
                meta["parents"] = parents;
                Uri place;
                using (HttpResponseMessage r = await SendAsync(Http, () =>
                {
                    HttpRequestMessage m = new HttpRequestMessage(HttpMethod.Post, new Uri("https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&fields=id"));
                    m.Headers["X-Upload-Content-Type"] = type;
                    m.Headers["X-Upload-Content-Length"] = size.ToString();
                    m.Content = new HttpStringContent(meta.Stringify(), UnicodeEncoding.Utf8, "application/json");
                    return m;
                }))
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
                            if (r.IsSuccessStatusCode) { progress?.Report(1); return; }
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
            string name = f.Name;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim().TrimEnd('.');
            if (name.Length == 0) name = "ficheiro";
            if (name.Length > 100) name = name.Substring(0, 60) + Path.GetExtension(name);
            StorageFolder box = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("abertos", CreationCollisionOption.OpenIfExists);
            StorageFile to = await box.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName);
            bool whole = false;
            try
            {
                using (HttpResponseMessage r = await SendAsync(Get, () => new HttpRequestMessage(HttpMethod.Get, new Uri(Root + "files/" + Uri.EscapeDataString(f.Id) + "?alt=media")), HttpCompletionOption.ResponseHeadersRead, stop))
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
                            if (f.Size > 0) progress?.Report((double)done / f.Size);
                        }
                        await into.FlushAsync();
                    }
                    if (f.Size > 0 && done != f.Size) throw new InvalidOperationException(T("O ficheiro não veio inteiro. Tenta outra vez.", "The file did not come whole. Try again."));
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
            return JsonAsync(HttpMethod.Patch, "files/" + Uri.EscapeDataString(f.Id) + "?fields=id", o);
        }
    }
}

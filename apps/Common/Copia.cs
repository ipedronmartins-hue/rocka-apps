using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Windows.Security.Cryptography.DataProtection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.Background;
using Windows.Data.Json;
using Windows.Foundation.Collections;
using Windows.Storage;

namespace Rocka
{
    /// <summary>One list an app keeps and puts in the backup: how it is read, what makes two items the same, and how it is changed.</summary>
    internal sealed class CopiaSeccao
    {
        public string Name;
        /// <summary>Every item. Throws when it cannot be read: an empty list means there is nothing.</summary>
        public Func<Task<List<JsonObject>>> Read;
        public Func<JsonObject, string> Key;
        /// <summary>Items to add or write over (by key), and keys to take out, in one go. The app sees them at once.</summary>
        public Func<List<JsonObject>, List<string>, Task> Change;
        /// <summary>The second (the backup's) is newer than the first (the phone's). Null: the phone's stays.</summary>
        public Func<JsonObject, JsonObject, bool> Newer;
        /// <summary>The phone's stays unless the person says to swap (the name, the city, the look): what differs is counted apart.</summary>
        public bool Ask;
        /// <summary>The bare name of the file an item points to, or null.</summary>
        public Func<JsonObject, string> FileOf;
    }

    internal sealed class CopiaApp
    {
        /// <summary>The version of what this app writes: a backup with a higher one is refused, with "update first".</summary>
        public int Version = 1;
        public string Name;
        public List<CopiaSeccao> Sections = new List<CopiaSeccao>();
        /// <summary>Where the files of FileOf are.</summary>
        public Func<Task<StorageFolder>> Files;
        /// <summary>What it keeps must never be written in the clear: the record for "undo" goes encrypted for this phone's user.</summary>
        public bool Secret;
        /// <summary>Why it does not hand its things over now (closed with the PIN), in words for the person; null: it does.</summary>
        public Func<string> Closed;
    }

    /// <summary>
    /// An app's part in the backup. The Cortana asks through the app service "rocka.copia" (or calls directly for its own part), one small
    /// request at a time, because a service has only about half a minute. What passes between the two apps is in the shared folder,
    /// sealed with a key that lives only for this backup and comes in the request.
    /// </summary>
    internal static class Copia
    {
        public const string Service = "rocka.copia";
        public const string Folder = "copia";
        private const string Cortana = "Rocka.Cortana_dq4cmwdyh1fdt";
        private const string UndoFile = "antes-da-reposicao.json";
        public const string Data = "dados";
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        // ---- the service ----

        /// <summary>First line of an app's OnBackgroundActivated: true when it was the backup's service and it is being answered.</summary>
        public static bool Serve(BackgroundActivatedEventArgs args, Func<CopiaApp> app)
        {
            AppServiceTriggerDetails details = args.TaskInstance.TriggerDetails as AppServiceTriggerDetails;
            if (details == null || details.Name != Service) return false;
            BackgroundTaskDeferral deferral = args.TaskInstance.GetDeferral();
            int done = 0;
            Action finish = () => { if (Interlocked.Exchange(ref done, 1) == 0) try { deferral.Complete(); } catch (Exception) { } };
            args.TaskInstance.Canceled += (s, r) => finish();
            bool cortana = details.CallerPackageFamilyName == Cortana;
            details.AppServiceConnection.ServiceClosed += (s, e) => finish();
            details.AppServiceConnection.RequestReceived += async (c, e) =>
            {
                AppServiceDeferral d = e.GetDeferral();
                try { await e.Request.SendResponseAsync(cortana ? await AnswerAsync(app(), e.Request.Message) : new ValueSet { ["ok"] = false, ["erro"] = "caller" }); }
                catch (Exception) { }
                finally { d.Complete(); }
            };
            return true;
        }

        /// <summary>Answers one request. Never throws: what went wrong is in "erro", in words for the person.</summary>
        public static async Task<ValueSet> AnswerAsync(CopiaApp app, ValueSet m)
        {
            ValueSet r = new ValueSet();
            await Gate.WaitAsync();
            try
            {
                object v;
                string what = m.TryGetValue("do", out v) ? v as string : null;
                byte[] key = m.TryGetValue("chave", out v) ? v as byte[] : null;
                string file = m.TryGetValue("ficheiro", out v) ? v as string : null;
                string place = m.TryGetValue("lugar", out v) ? v as string : null;
                string closed = app.Closed != null && (what == "guardar" || what == "guardar-ficheiro") ? app.Closed() : null;
                if (closed != null) { r["ok"] = false; r["fechada"] = true; r["erro"] = closed; return r; }
                switch (what)
                {
                    case "guardar": await ExportAsync(app, key, r); break;
                    case "guardar-ficheiro": r["tamanho"] = await SealFileAsync(app, key, file, place); break;
                    case "ver": await ImportAsync(app, key, true, false, r); break;
                    case "repor-ficheiro": await OpenFileAsync(app, key, file, place); break;
                    case "repor": await ImportAsync(app, key, false, m.TryGetValue("trocar", out v) && v is bool && (bool)v, r); break;
                    case "desfazer": await UndoAsync(app); break;
                    case "esquecer": await ForgetAsync(app); break;
                    default: throw new InvalidOperationException("pedido");
                }
                r["ok"] = true;
            }
            catch (Exception ex)
            {
                try { Falhas.Write("copia de " + app.Name, ex, null); } catch (Exception) { }
                r["ok"] = false;
                r["erro"] = Falhas.Say(ex);
            }
            finally { Gate.Release(); }
            return r;
        }

        // ---- the shared folder ----

        public static async Task<StorageFolder> PlaceAsync()
        {
            return await ApplicationData.Current.GetPublisherCacheFolder("resumos").CreateFolderAsync(Folder, CreationCollisionOption.OpenIfExists);
        }

        /// <summary>A name that is only a name: the ones in a backup come from outside this app.</summary>
        public static bool IsBare(string name)
        {
            return !string.IsNullOrEmpty(name) && name.Length <= 120 && name != "." && !name.Contains("..") && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        private static async Task<StorageFile> PartAsync(string place)
        {
            if (!IsBare(place)) throw CopiaCifra.Damaged();
            StorageFile f = await (await PlaceAsync()).TryGetItemAsync(place) as StorageFile;
            if (f == null) throw CopiaCifra.Damaged();
            return f;
        }

        // ---- keeping ----

        private static async Task ExportAsync(CopiaApp app, byte[] key, ValueSet r)
        {
            JsonObject root = new JsonObject(), lists = new JsonObject(), counts = new JsonObject(), sizes = new JsonObject();
            List<string> files = new List<string>();
            StorageFolder dir = app.Files == null ? null : await app.Files();
            int missing = 0;   // a picture the app points to that is no longer there
            foreach (CopiaSeccao s in app.Sections)
            {
                JsonArray a = new JsonArray();
                foreach (JsonObject o in await s.Read())
                {
                    a.Add(o);
                    string f = s.FileOf == null ? null : s.FileOf(o);
                    if (!IsBare(f) || files.Contains(f)) continue;
                    long size = await SizeAsync(dir, f);
                    if (size < 0) { missing++; continue; }
                    files.Add(f);
                    sizes[f] = JsonValue.CreateNumberValue(size);
                }
                lists[s.Name] = a;
                counts[s.Name] = JsonValue.CreateNumberValue(a.Count(v => !v.GetObject().ContainsKey("falta")));   // one that could not be read is missing, not kept
            }
            root["v"] = JsonValue.CreateNumberValue(app.Version);
            root["listas"] = lists;
            root["tamanhos"] = sizes;   // a picture that is another one with the same name is told by this
            byte[] plain = Encoding.UTF8.GetBytes(root.Stringify());
            using (Stream to = await (await PlaceAsync()).OpenStreamForWriteAsync(app.Name + "-" + Data, CreationCollisionOption.ReplaceExisting))
                await Task.Run(() => CopiaCifra.SealStream(key, new MemoryStream(plain), plain.Length, to, app.Name, Data));
            r["tamanho"] = CopiaCifra.SealedSize(plain.Length);
            r["contas"] = counts.Stringify();
            r["ficheiros"] = string.Join("\n", files);   // bare names: none has a line break
            r["faltam"] = missing + Guarda.Damaged;   // and the lists that are damaged on this phone: never "nothing to keep"
        }

        // -1: it is not there
        private static async Task<long> SizeAsync(StorageFolder dir, string file)
        {
            StorageFile f = dir == null ? null : await dir.TryGetItemAsync(file) as StorageFile;
            return f == null ? -1 : (long)(await f.GetBasicPropertiesAsync()).Size;
        }

        private static async Task<long> SealFileAsync(CopiaApp app, byte[] key, string file, string place)
        {
            if (!IsBare(file) || !IsBare(place) || app.Files == null) throw CopiaCifra.Damaged();
            StorageFile f = await (await app.Files()).GetFileAsync(file);
            StorageFolder dir = await PlaceAsync();
            using (Stream from = await f.OpenStreamForReadAsync())
            using (Stream to = await dir.OpenStreamForWriteAsync(place, CreationCollisionOption.ReplaceExisting))
            {
                long length = from.Length;
                await Task.Run(() => CopiaCifra.SealStream(key, from, length, to, app.Name, file));
                return CopiaCifra.SealedSize(length);
            }
        }

        // ---- putting back ----

        private static async Task ImportAsync(CopiaApp app, byte[] key, bool onlyLook, bool swap, ValueSet r)
        {
            StorageFile part = await PartAsync(app.Name + "-" + Data);
            MemoryStream plain = new MemoryStream();
            using (Stream from = await part.OpenStreamForReadAsync())
                await Task.Run(() => CopiaCifra.OpenStream(key, from, from.Length, plain, app.Name, Data));
            JsonObject root;
            if (!JsonObject.TryParse(Encoding.UTF8.GetString(plain.ToArray()), out root)) throw CopiaCifra.Damaged();
            if (root.GetNamedNumber("v", 0) > app.Version) throw new CopiaErro(Falhas.T("Isto foi guardado por uma versão mais nova desta app. Atualiza-a primeiro.", "This was kept by a newer version of this app. Update it first."));
            JsonObject lists = root.GetNamedObject("listas", new JsonObject());
            JsonObject sizes = root.GetNamedObject("tamanhos", new JsonObject());
            StorageFolder files = app.Files == null ? null : await app.Files();

            int total = 0, added = 0, replaced = 0, different = 0;
            List<string> need = new List<string>(), needSwap = new List<string>();
            List<KeyValuePair<CopiaSeccao, CopiaJuncao>> work = new List<KeyValuePair<CopiaSeccao, CopiaJuncao>>();
            foreach (CopiaSeccao s in app.Sections)
            {
                List<JsonObject> theirs = lists.GetNamedArray(s.Name, new JsonArray()).Where(x => x.ValueType == JsonValueType.Object).Select(x => x.GetObject()).ToList();
                if (theirs.Count == 0) continue;
                List<JsonObject> mine = await s.Read();
                Func<JsonObject, JsonObject, bool> theirsWin = (a, b) => true;
                CopiaJuncao j = CopiaJuntar.Plan(mine, theirs, s.Key, swap && s.Ask ? theirsWin : s.Newer);
                if (s.Ask && !swap) different += CopiaJuntar.Plan(mine, theirs, s.Key, theirsWin).After.Count;
                total += j.Add.Count + j.After.Count + j.Same;
                added += j.Add.Count;
                replaced += j.After.Count;
                work.Add(new KeyValuePair<CopiaSeccao, CopiaJuncao>(s, j));
                if (s.FileOf != null && files != null)
                {
                    // the pictures that are missing here, also those of items already here: a restore before this one may have failed on them.
                    // One that comes in an "ask" section (the look) goes over the phone's, which is kept for the undo
                    HashSet<string> here = new HashSet<string>(mine.Select(o => s.Key(o) + "\n" + s.FileOf(o)));
                    foreach (JsonObject o in theirs)
                    {
                        string f = s.FileOf(o);
                        if (!IsBare(f)) continue;
                        bool comes = j.Add.Contains(o) || j.After.Contains(o);
                        bool wanted = comes || here.Contains(s.Key(o) + "\n" + f);
                        long size = await SizeAsync(files, f);
                        if (size < 0 && wanted) { if (!need.Contains(f)) need.Add(f); }
                        else if (s.Ask && size != (long)sizes.GetNamedNumber(f, 0))
                        {
                            if (comes) { if (!need.Contains(f)) need.Add(f); continue; }
                            if (!needSwap.Contains(f)) needSwap.Add(f);
                            // the same choices with another picture is a difference too
                            if (!swap && mine.Any(x => s.Key(x) == s.Key(o) && CopiaJuntar.Canon(x) == CopiaJuntar.Canon(o))) different++;
                        }
                    }
                }
            }
            r["total"] = total;
            r["novos"] = added;
            r["trocados"] = replaced;
            r["diferentes"] = different;
            r["ficheiros"] = string.Join("\n", need);
            r["ficheiros-troca"] = string.Join("\n", needSwap);
            if (onlyLook || added + replaced == 0) return;

            // what is about to change is written down before anything changes: an app closed halfway can still be taken back
            JsonArray log = await LogAsync(app);
            foreach (var w in work)
            {
                if (w.Value.Add.Count + w.Value.After.Count == 0) continue;
                JsonObject step = Step(w.Key.Name, w.Value.Add, w.Value.Before, w.Value.After);
                log.Add(step);
                await KeepLogAsync(app, log);
                await w.Key.Change(w.Value.Add.Concat(w.Value.After).ToList(), new List<string>());
                // the items as the app kept them (it may tidy one up): what "undo" compares with
                Dictionary<string, JsonObject> now = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
                foreach (JsonObject o in await w.Key.Read()) now[w.Key.Key(o) ?? string.Empty] = o;
                Func<JsonObject, JsonObject> kept = o => { JsonObject k; return now.TryGetValue(w.Key.Key(o), out k) ? k : o; };
                log[log.Count - 1] = Step(w.Key.Name, w.Value.Add.Select(kept), w.Value.Before, w.Value.After.Select(kept));
                await KeepLogAsync(app, log);
            }
        }

        private static JsonObject Step(string section, IEnumerable<JsonObject> added, IEnumerable<JsonObject> before, IEnumerable<JsonObject> after)
        {
            JsonObject o = new JsonObject();
            o["s"] = JsonValue.CreateStringValue(section);
            o["novos"] = Pack(added);
            o["antes"] = Pack(before);
            o["depois"] = Pack(after);
            return o;
        }

        // each item as text: a JsonObject can be in one tree only, and these are in the app's too
        private static JsonArray Pack(IEnumerable<JsonObject> list)
        {
            JsonArray a = new JsonArray();
            foreach (JsonObject o in list) a.Add(JsonValue.CreateStringValue(o.Stringify()));
            return a;
        }

        private static List<JsonObject> Unpack(JsonObject step, string name) { return step.GetNamedArray(name, new JsonArray()).Select(x => JsonObject.Parse(x.GetString())).ToList(); }

        private static async Task KeepLogAsync(CopiaApp app, JsonArray log)
        {
            string text = log.Stringify();
            if (app.Secret) text = Convert.ToBase64String((await new DataProtectionProvider("LOCAL=user").ProtectAsync(Encoding.UTF8.GetBytes(text).AsBuffer())).ToArray());
            await Guarda.WriteAsync(UndoFile, text);
        }

        private static async Task<JsonArray> LogAsync(CopiaApp app)
        {
            JsonArray a;
            string text = await Guarda.ReadAsync(UndoFile);
            if (app.Secret && !string.IsNullOrEmpty(text))
                try { text = Encoding.UTF8.GetString((await new DataProtectionProvider().UnprotectAsync(Convert.FromBase64String(text).AsBuffer())).ToArray()); } catch (Exception) { text = "?"; }   // said below, as damaged
            if (string.IsNullOrEmpty(text)) return new JsonArray();
            if (!JsonArray.TryParse(text, out a)) throw new CopiaErro(Falhas.T("O registo da reposição anterior está estragado, por isso já não a consigo desfazer. Escolhe \"está bem assim\" para continuar.", "The record of the restore before is damaged, so it can no longer be undone. Choose \"it is fine\" to go on."));
            return a;
        }

        private static async Task OpenFileAsync(CopiaApp app, byte[] key, string file, string place)
        {
            if (!IsBare(file) || app.Files == null) throw CopiaCifra.Damaged();
            StorageFolder dir = await app.Files();
            StorageFile old = await dir.TryGetItemAsync(file) as StorageFile;
            bool over = app.Sections.Any(s => s.Ask && s.FileOf != null);
            if (old != null && !over) return;   // the phone's own stays
            StorageFile part = await PartAsync(place);
            string half = file + ".meio";
            using (Stream from = await part.OpenStreamForReadAsync())
            using (Stream to = await dir.OpenStreamForWriteAsync(half, CreationCollisionOption.ReplaceExisting))
                await Task.Run(() => CopiaCifra.OpenStream(key, from, from.Length, to, app.Name, file));
            StorageFile come = await dir.GetFileAsync(half);
            if (old != null)
            {
                // the phone's is kept for "undo", its name with the size of each one that took its place since the first restore:
                // one of another size was chosen by the person after, and is theirs
                string size = (await come.GetBasicPropertiesAsync()).Size.ToString(), now = (await old.GetBasicPropertiesAsync()).Size.ToString();
                StorageFile kept = null;
                List<string> since = new List<string>();
                foreach (StorageFile f in await dir.GetFilesAsync())
                    if (f.Name.EndsWith(Before, StringComparison.OrdinalIgnoreCase) && string.Equals(Replaced(f.Name, since), file, StringComparison.OrdinalIgnoreCase)) { kept = f; break; }
                if (kept != null && since.Contains(now))
                {
                    if (!since.Contains(size)) await kept.RenameAsync(file + "." + string.Join(".", since) + "." + size + Before, NameCollisionOption.ReplaceExisting);
                }
                else
                {
                    await old.CopyAsync(dir, file + "." + size + Before, NameCollisionOption.ReplaceExisting);
                    if (kept != null && !string.Equals(kept.Name, file + "." + size + Before, StringComparison.OrdinalIgnoreCase)) await kept.DeleteAsync(StorageDeleteOption.PermanentDelete);
                }
            }
            await come.RenameAsync(file, NameCollisionOption.ReplaceExisting);
        }

        /// <summary>Takes back every restore since the last "it is fine", the last one first; what was touched since stays as it is.</summary>
        private static async Task UndoAsync(CopiaApp app)
        {
            JsonArray log = await LogAsync(app);
            await SettleFilesAsync(app, true);   // before the lists: what shows the picture reads it when the list changes
            bool unknown = false;
            for (int i = log.Count - 1; i >= 0; i--)
            {
                JsonObject step = log[i].GetObject();
                CopiaSeccao s = app.Sections.FirstOrDefault(x => x.Name == step.GetNamedString("s", string.Empty));
                if (s == null) { unknown = true; continue; }
                {
                    List<JsonObject> put = new List<JsonObject>();
                    List<string> gone = new List<string>();
                    CopiaJuntar.Undo(await s.Read(), Unpack(step, "novos"), Unpack(step, "antes"), Unpack(step, "depois"), s.Key, put, gone);
                    if (put.Count + gone.Count > 0) await s.Change(put, gone);
                }
                log.RemoveAt(i);
                await KeepLogAsync(app, log);
            }
            if (unknown) throw new CopiaErro(Falhas.T("Uma parte foi reposta por outra versão desta app. Atualiza-a e tenta outra vez.", "One part was put back by another version of this app. Update it and try again."));
            await ForgetAsync(app);
        }

        private const string Before = ".antes";

        // "fundo.jpg.1200.3400.antes": the file it was, and the sizes of the ones that took its place
        private static string Replaced(string name, List<string> since)
        {
            since.Clear();
            name = name.Substring(0, name.Length - Before.Length);
            for (int dot = name.LastIndexOf('.'); dot > 0; dot = name.LastIndexOf('.'))
            {
                string size = name.Substring(dot + 1);
                if (size.Length == 0 || !size.All(c => c >= '0' && c <= '9')) break;
                since.Insert(0, size);
                name = name.Substring(0, dot);
            }
            return name;
        }

        // the phone's own files that a restore replaced: back in their place, or gone for good
        private static async Task SettleFilesAsync(CopiaApp app, bool back)
        {
            if (app.Files == null) return;
            StorageFolder dir = await app.Files();
            foreach (StorageFile kept in await dir.GetFilesAsync())
            {
                if (!kept.Name.EndsWith(Before, StringComparison.OrdinalIgnoreCase)) continue;
                List<string> since = new List<string>();
                string name = Replaced(kept.Name, since);
                if (since.Count == 0) continue;
                long now = await SizeAsync(dir, name);
                if (back && (now < 0 || since.Contains(now.ToString()))) await kept.RenameAsync(name, NameCollisionOption.ReplaceExisting);
                else await kept.DeleteAsync(StorageDeleteOption.PermanentDelete);
            }
        }

        private static async Task ForgetAsync(CopiaApp app)
        {
            await SettleFilesAsync(app, false);
            foreach (string k in Values.Keys.Where(k => k.StartsWith(Unset, StringComparison.Ordinal)).ToList()) Values.Remove(k);
            foreach (string name in new[] { UndoFile, UndoFile + ".tmp" })
            {
                StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(name) as StorageFile;
                if (f != null) await f.DeleteAsync(StorageDeleteOption.PermanentDelete);
            }
        }

        // ---- the usual kinds of list ----

        public static CopiaSeccao Asked(CopiaSeccao s) { s.Ask = true; return s; }

        private static IPropertySet Values { get { return ApplicationData.Current.LocalSettings.Values; } }

        // a list the app never wrote shows the ones it comes with: when "undo" empties it again it goes back to not written, not to empty
        private const string Unset = "copia.sem.";
        private static void Put(string setting, string text, bool empty)
        {
            if (!Values.ContainsKey(setting)) { if (empty) return; Values[Unset + setting] = true; }
            if (empty && Values.ContainsKey(Unset + setting)) { Values.Remove(setting); Values.Remove(Unset + setting); }
            else Values[setting] = text;
        }

        // takes the keys out, writes over the ones that are there, in their place, and adds the rest at the end
        private static List<JsonObject> Changed(IEnumerable<JsonObject> now, List<JsonObject> put, List<string> gone, Func<JsonObject, string> key)
        {
            List<JsonObject> list = now.Where(o => !gone.Contains(key(o))).ToList();
            foreach (JsonObject o in put)
            {
                int at = list.FindIndex(x => key(x) == key(o));
                if (at >= 0) list[at] = o; else list.Add(o);
            }
            return list;
        }

        private static string Text(IEnumerable<JsonObject> list)
        {
            JsonArray a = new JsonArray();
            foreach (JsonObject o in list) a.Add(JsonObject.Parse(o.Stringify()));
            return a.Stringify();
        }

        /// <summary>A file that is a list of objects (Guarda). "After" makes the app read it again.</summary>
        public static CopiaSeccao FileList(string name, string file, Func<JsonObject, string> key, Func<Task> after = null)
        {
            Func<Task<List<JsonObject>>> read = () => Guarda.ListAsync(file, o => o);
            return new CopiaSeccao
            {
                Name = name, Key = key, Read = read,
                Change = async (put, gone) =>
                {
                    await Guarda.WriteAsync(file, Text(Changed(await read(), put, gone, key)));
                    if (after != null) await after();
                }
            };
        }

        /// <summary>A setting that is a list of objects.</summary>
        public static CopiaSeccao SettingObjects(string name, string setting, Func<JsonObject, string> key, Action after = null)
        {
            Func<List<JsonObject>> read = () =>
            {
                object v;
                JsonArray a;
                string s = Values.TryGetValue(setting, out v) ? v as string : null;
                bool bad = !JsonArray.TryParse(string.IsNullOrEmpty(s) ? "[]" : s, out a);
                Guarda.Mark(setting, bad);
                if (bad) return new List<JsonObject>();
                return a.Where(x => x.ValueType == JsonValueType.Object).Select(x => x.GetObject()).ToList();
            };
            return new CopiaSeccao
            {
                Name = name, Key = key, Read = () => Task.FromResult(read()),
                Change = async (put, gone) =>
                {
                    List<JsonObject> now = read();
                    object old;
                    JsonArray a;
                    // a damaged text is not lost: it goes to a file of its own first
                    if (Values.TryGetValue(setting, out old) && old is string && ((string)old).Length > 0 && !JsonArray.TryParse((string)old, out a)) await Guarda.WriteAsync(setting + "-estragado.txt", (string)old);
                    List<JsonObject> list = Changed(now, put, gone, key);
                    Put(setting, Text(list), list.Count == 0);
                    if (after != null) after();
                }
            };
        }

        /// <summary>A setting that is words with a mark between them.</summary>
        public static CopiaSeccao SettingWords(string name, string setting, char mark, Action after = null, bool anyCase = false)
        {
            Func<JsonObject, string> key = o => anyCase ? Word(o).ToLowerInvariant() : Word(o);
            Func<List<JsonObject>> read = () =>
            {
                object v;
                string s = Values.TryGetValue(setting, out v) ? v as string : null;
                return (s ?? string.Empty).Split(new[] { mark }, StringSplitOptions.RemoveEmptyEntries).Select(Word).ToList();
            };
            return new CopiaSeccao
            {
                Name = name, Key = key, Read = () => Task.FromResult(read()),
                Change = (put, gone) =>
                {
                    string text = string.Join(mark.ToString(), Changed(read(), put, gone, key).Select(o => Word(o)).Where(w => w.IndexOf(mark) < 0));
                    Put(setting, text, text.Length == 0);
                    if (after != null) after();
                    return Task.FromResult(0);
                }
            };
        }

        public static JsonObject Word(string w) { JsonObject o = new JsonObject(); o["k"] = JsonValue.CreateStringValue(w); return o; }
        public static string Word(JsonObject o) { return o.GetNamedString("k", string.Empty); }

        /// <summary>Settings by name, and only these: one that is not set is not in the backup, and one the phone has stays.</summary>
        public static CopiaSeccao Settings(params string[] names)
        {
            return new CopiaSeccao
            {
                Name = "definicoes", Key = Word,
                Read = () =>
                {
                    List<JsonObject> list = new List<JsonObject>();
                    foreach (string n in names)
                    {
                        object v;
                        if (!Values.TryGetValue(n, out v) || v == null) continue;
                        string t = v is string ? "s" : v is bool ? "b" : v is int ? "i" : v is long ? "l" : v is double ? "d" : null;
                        if (t == null) continue;
                        JsonObject o = Word(n);
                        o["t"] = JsonValue.CreateStringValue(t);
                        o["v"] = JsonValue.CreateStringValue(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture));
                        list.Add(o);
                    }
                    return Task.FromResult(list);
                },
                Change = (put, gone) =>
                {
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    foreach (string n in gone) if (names.Contains(n)) Values.Remove(n);
                    foreach (JsonObject o in put)
                    {
                        string n = Word(o), v = o.GetNamedString("v", string.Empty);
                        if (!names.Contains(n)) continue;
                        switch (o.GetNamedString("t", string.Empty))
                        {
                            case "s": Values[n] = v; break;
                            case "b": Values[n] = v == "True"; break;
                            case "i": Values[n] = int.Parse(v, inv); break;
                            case "l": Values[n] = long.Parse(v, inv); break;
                            case "d": Values[n] = double.Parse(v, inv); break;
                        }
                    }
                    return Task.FromResult(0);
                }
            };
        }
    }
}

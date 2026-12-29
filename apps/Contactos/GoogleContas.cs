using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Contacts;
using Windows.Data.Json;
using Windows.Foundation.Collections;
using Windows.Storage;
using Windows.Web.Http;
using Windows.Web.Http.Headers;

namespace Contactos
{
    /// <summary>
    /// The person's Google contacts, in a list of their own that the whole phone sees and nobody but this app writes. It is a mirror: what
    /// changes at Google changes here, and never the other way (the permission asked for is only to read). The list of the .vcf files is
    /// another one and is not touched. What was written is noted in google.txt: Google's name for each, the version, a mark of the picture.
    /// </summary>
    internal static class GoogleContas
    {
        public const string ListName = "Contactos Google";
        private const string Notes = "google.txt", OnKey = "google-pessoa", AllKey = "google-todos", PhotosKey = "google-fotos", LastKey = "google-ultima";
        private const string Fields = "names,nicknames,emailAddresses,phoneNumbers,addresses,organizations,birthdays,urls,biographies,photos,metadata";
        private static readonly HttpClient Http = new HttpClient();
        private static IPropertySet Set { get { return ApplicationData.Current.LocalSettings.Values; } }
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        public sealed class Feito { public int Novos, Mudados, Tirados, Falhados, SemFoto; public bool Parado; public string Erro; }

        // ---- what the person chose ----

        /// <summary>Whose contacts are here; empty: none.</summary>
        public static string Dono { get { return Set[OnKey] as string ?? string.Empty; } }
        public static bool Todos { get { return Set[AllKey] is bool && (bool)Set[AllKey]; } }
        public static bool Fotos { get { return Set[PhotosKey] is bool && (bool)Set[PhotosKey]; } }
        public static DateTimeOffset Ultima { get { object v = Set[LastKey]; return v is long ? new DateTimeOffset((long)v, TimeSpan.Zero) : DateTimeOffset.MinValue; } }
        public static void Escolher(string person, bool all, bool photos) { Set[OnKey] = person; Set[AllKey] = all; Set[PhotosKey] = photos; }

        // ---- Google ----

        /// <summary>As many came as Google says there are. If not, nobody is taken out of the phone.</summary>
        public static bool Inteira;

        /// <summary>Everybody, or an error: half a list is never given, as who is missing in it would leave the phone.</summary>
        public static async Task<List<Vindo>> LerAsync(IProgress<int> progress, CancellationToken stop)
        {
            List<Vindo> all = new List<Vindo>();
            HashSet<string> pages = new HashSet<string>(StringComparer.Ordinal);
            string page = string.Empty;
            int read = 0, total = 0;
            do
            {
                JsonObject o = await AskAsync("https://people.googleapis.com/v1/people/me/connections?pageSize=500&personFields=" + Uri.EscapeDataString(Fields) + (page.Length == 0 ? string.Empty : "&pageToken=" + Uri.EscapeDataString(page)), stop);
                JsonArray people = o.GetNamedArray("connections", new JsonArray());
                read += people.Count;
                total = Math.Max(total, (int)o.GetNamedNumber("totalItems", o.GetNamedNumber("totalPeople", 0)));
                await Task.Run(() => { foreach (IJsonValue v in people) if (v.ValueType == JsonValueType.Object) { Vindo one = GooglePessoas.De(v.GetObject()); if (one != null) all.Add(one); } });
                progress?.Report(all.Count);
                page = o.GetNamedString("nextPageToken", string.Empty);
                if (page.Length > 0 && !pages.Add(page)) throw Incompleto();
            }
            while (page.Length > 0);
            Inteira = read >= total;
            return all;
        }

        private static Exception Incompleto() { return new InvalidOperationException(T("A Google não deu a lista inteira. Não mudei nada; tenta outra vez.", "Google did not give the whole list. Nothing was changed; try again.")); }

        private static async Task<JsonObject> AskAsync(string url, CancellationToken stop)
        {
            for (int turn = 0; ; turn++)
            {
                string token = await Rocka.ContaGoogle.TokenAsync();
                if (token == null) throw new InvalidOperationException(T("A entrada na Google acabou. Entra outra vez.", "The Google sign-in ended. Sign in again."));
                using (HttpRequestMessage m = new HttpRequestMessage(HttpMethod.Get, new Uri(url)))
                using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    limit.CancelAfter(60000);
                    m.Headers.Authorization = new HttpCredentialsHeaderValue("Bearer", token);
                    HttpResponseMessage r;
                    try { r = await Http.SendRequestAsync(m).AsTask(limit.Token); }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new TimeoutException(); }
                    using (r)
                    {
                        if (r.StatusCode == HttpStatusCode.Unauthorized && turn == 0) { Rocka.ContaGoogle.Stale(); continue; }
                        string text = await r.Content.ReadAsStringAsync();
                        if (!r.IsSuccessStatusCode) throw new InvalidOperationException(Why(text.ToLowerInvariant(), (int)r.StatusCode));
                        JsonObject o = null;
                        if (!await Task.Run(() => JsonObject.TryParse(text, out o))) throw new InvalidOperationException(T("A resposta da Google veio estragada. Tenta outra vez.", "Google's answer came damaged. Try again."));
                        return o;
                    }
                }
            }
        }

        private static string Why(string body, int code)
        {
            if (body.Contains("accessnotconfigured") || body.Contains("has not been used") || body.Contains("service_disabled"))
                return T("Falta ativar no teu projeto, em console.cloud.google.com > APIs e serviços > Biblioteca, a", "Still to enable in your project, at console.cloud.google.com > APIs & services > Library: the") + " People API.";
            if (body.Contains("insufficient")) return T("Falta a permissão. Entra outra vez com a Google e deixa tudo marcado.", "The permission is missing. Sign in with Google again and leave everything ticked.");
            if (code == 429 || body.Contains("resource_exhausted")) return T("A Google pede uma pausa. Tenta daqui a uns minutos.", "Google asks for a pause. Try again in a few minutes.");
            return T("A Google recusou o pedido (", "Google refused the request (") + code + ").";
        }

        // the address is Google's picture server; no token goes with it
        private static async Task<byte[]> FotoAsync(Vindo v, CancellationToken stop)
        {
            try
            {
                using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    limit.CancelAfter(20000);
                    var b = await Http.GetBufferAsync(new Uri(GooglePessoas.FotoDe(v, 256))).AsTask(limit.Token);
                    return b.Length == 0 || b.Length > 2 * 1024 * 1024 ? null : b.ToArray();
                }
            }
            catch (Exception) { stop.ThrowIfCancellationRequested(); return null; }
        }

        // ---- the phone ----

        private static async Task<ContactList> ListAsync(bool make)
        {
            ContactStore store = await Pessoas.StoreAsync(ContactStoreAccessType.AppContactsReadWrite);
            ContactList list = (await store.FindContactListsAsync()).FirstOrDefault(l => l.DisplayName == ListName);
            if (list == null && make)
            {
                list = await store.CreateContactListAsync(ListName);
                list.OtherAppReadAccess = ContactListOtherAppReadAccess.Full;
                list.OtherAppWriteAccess = ContactListOtherAppWriteAccess.None;   // a change made in People would be lost at the next update
                await list.SaveAsync();
            }
            return list;
        }

        public static async Task<int> QuantosAsync()
        {
            ContactList list = await ListAsync(false);
            return list == null ? 0 : (await Pessoas.AllAsync(list.GetContactReader())).Count;
        }

        /// <summary>Who is in the list now: Google's name for each, and the contact's own id.</summary>
        public static async Task<Dictionary<string, string>> AquiAsync()
        {
            Dictionary<string, string> here = new Dictionary<string, string>(StringComparer.Ordinal);
            ContactList list = await ListAsync(false);
            if (list == null) return here;
            foreach (Contact c in await Pessoas.AllAsync(list.GetContactReader())) here[string.IsNullOrEmpty(c.RemoteId) ? "?" + c.Id : c.RemoteId] = c.Id;
            return here;
        }

        public static async Task<GooglePessoas.Mudancas> VerAsync(List<Vindo> google, Dictionary<string, string> here, HashSet<Cartao> elsewhere, bool photos)
        {
            Dictionary<string, Nota> notes = await NotesAsync();
            GooglePessoas.Mudancas m = await Task.Run(() => GooglePessoas.Comparar(google, notes, new HashSet<string>(here.Keys), elsewhere, photos));
            if (!Inteira) m.Saem.Clear();
            return m;
        }

        /// <summary>Writes the changes, one person at a time. What stops halfway goes on the next time from what is there.</summary>
        public static async Task<Feito> AplicarAsync(GooglePessoas.Mudancas m, Dictionary<string, string> here, bool photos, IProgress<int> progress, CancellationToken stop)
        {
            Feito done = new Feito();
            ContactList list = await ListAsync(true);
            Dictionary<string, Nota> notes = await NotesAsync();
            int n = 0, unsaved = 0;
            try
            {
                foreach (Vindo v in m.Novos.Concat(m.Mudados))
                {
                    if (stop.IsCancellationRequested) { done.Parado = true; break; }
                    if (++n % 5 == 0) progress?.Report(n);
                    string id = v.Cartao.Uid, was;
                    Nota note, old;
                    if (!notes.TryGetValue(id, out old) || !here.ContainsKey(id)) old = null;   // an old note of somebody no longer here says nothing about the picture
                    note = new Nota { Etag = v.Etag, Foto = old == null ? string.Empty : old.Foto };
                    try
                    {
                        string mark = GooglePessoas.MarcaFoto(v);
                        byte[] picture = null;
                        bool wants = photos && mark.Length > 0 && (old == null || old.Foto != mark);
                        if (wants)
                        {
                            try { picture = await FotoAsync(v, stop); } catch (OperationCanceledException) { done.Parado = true; break; }
                            if (picture == null) done.SemFoto++;   // not noted: asked for again next time
                        }
                        Contact c = here.TryGetValue(id, out was) ? await list.GetContactAsync(was) : null;
                        bool fresh = c == null;
                        if (fresh) c = new Contact { RemoteId = id }; else Vazio(c);
                        Pessoas.Somar(v.Cartao, c, true);
                        if (mark.Length == 0) { c.SourceDisplayPicture = null; note.Foto = string.Empty; }
                        else if (picture != null) c.SourceDisplayPicture = await Pessoas.FotoAsync(picture);
                        try { await list.SaveContactAsync(c); if (picture != null) note.Foto = mark; }
                        catch (Exception) when (picture != null)
                        {
                            c.SourceDisplayPicture = null;   // what the phone refuses is mostly the picture: noted, as it would refuse it every day
                            await list.SaveContactAsync(c);
                            note.Foto = mark; done.SemFoto++;
                        }
                        notes[id] = note; unsaved++;
                        if (fresh) done.Novos++; else done.Mudados++;
                    }
                    catch (Exception ex) { if (done.Falhados++ == 0) Rocka.Falhas.Write("contactos google", ex, "write"); }
                    if (unsaved >= 25) { await KeepAsync(notes); unsaved = 0; }
                }
                if (!done.Parado)
                    foreach (string id in m.Saem)
                    {
                        if (stop.IsCancellationRequested) { done.Parado = true; break; }
                        try
                        {
                            Contact c = await list.GetContactAsync(here[id]);
                            if (c != null) await list.DeleteContactAsync(c);
                            notes.Remove(id); unsaved++; done.Tirados++;
                        }
                        catch (Exception ex) { if (done.Falhados++ == 0) Rocka.Falhas.Write("contactos google", ex, "remove"); }
                    }
            }
            finally { if (unsaved > 0) await KeepAsync(notes); }
            if (!done.Parado) Set[LastKey] = DateTimeOffset.UtcNow.UtcTicks;
            return done;
        }

        private static void Vazio(Contact c)
        {
            c.FirstName = c.MiddleName = c.LastName = c.HonorificNamePrefix = c.HonorificNameSuffix = c.Nickname = c.Notes = string.Empty;
            c.Phones.Clear(); c.Emails.Clear(); c.Addresses.Clear(); c.Websites.Clear(); c.JobInfo.Clear(); c.ImportantDates.Clear();
        }

        /// <summary>Takes Google's people out of the phone. At Google all stays.</summary>
        public static async Task TirarAsync()
        {
            foreach (string k in new[] { OnKey, AllKey, PhotosKey, LastKey }) Set.Remove(k);
            StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(Notes) as StorageFile;
            if (f != null) await f.DeleteAsync();
            ContactList list = await ListAsync(false);
            if (list != null) await list.DeleteAsync();
        }

        // ---- the notes ----

        private static async Task<Dictionary<string, Nota>> NotesAsync()
        {
            Dictionary<string, Nota> d = new Dictionary<string, Nota>(StringComparer.Ordinal);
            try
            {
                StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(Notes) as StorageFile;
                if (f != null) foreach (string line in await FileIO.ReadLinesAsync(f)) { string[] p = line.Split('\t'); if (p.Length == 3) d[p[0]] = new Nota { Etag = p[1], Foto = p[2] }; }
            }
            catch (Exception) { }   // without them everybody is written again, and nobody twice
            return d;
        }

        private static async Task KeepAsync(Dictionary<string, Nota> d)
        {
            StorageFile f = await ApplicationData.Current.LocalFolder.CreateFileAsync(Notes + ".novo", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteLinesAsync(f, d.Select(x => x.Key + "\t" + x.Value.Etag + "\t" + x.Value.Foto));
            await f.RenameAsync(Notes, NameCollisionOption.ReplaceExisting);
        }
    }
}

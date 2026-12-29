using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Contacts;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Contactos
{
    /// <summary>
    /// The phone's address book: a list of this app, seen by the whole system (People, calls, messages). Only that list is ever written.
    /// What was brought is kept in copiados.txt (marks to compare, no names nor numbers), so that a second copy does not undo what the
    /// person changed or took away in People since.
    /// </summary>
    internal static class Pessoas
    {
        private const string ListName = "Contactos", Notes = "copiados.txt";

        public sealed class Feito { public int Novos, Mudados, Simples, SemFoto; public List<string> Falhados = new List<string>(), PorMudar = new List<string>(); public bool Parado; }

        internal static async Task<ContactStore> StoreAsync(ContactStoreAccessType access)
        {
            ContactStore store = await ContactManager.RequestStoreAsync(access);
            if (store == null) throw new InvalidOperationException(Rocka.Lingua.T("O telemóvel não deixou esta app chegar aos contactos. Vê em Definições > Privacidade > Contactos.", "The phone did not let this app reach the contacts. See Settings > Privacy > Contacts."));
            return store;
        }

        private static async Task<ContactList> ListAsync(bool make)
        {
            ContactStore store = await StoreAsync(ContactStoreAccessType.AppContactsReadWrite);
            ContactList list = (await store.FindContactListsAsync()).FirstOrDefault(l => l.DisplayName == ListName);
            if (list == null && make)
            {
                list = await store.CreateContactListAsync(ListName);
                list.OtherAppReadAccess = ContactListOtherAppReadAccess.Full;
                list.OtherAppWriteAccess = ContactListOtherAppWriteAccess.SystemOnly;   // so People can edit them
                await list.SaveAsync();
            }
            return list;
        }

        internal static async Task<List<Contact>> AllAsync(ContactReader reader)
        {
            List<Contact> all = new List<Contact>();
            for (ContactBatch b = await reader.ReadBatchAsync(); b.Contacts.Count > 0; b = await reader.ReadBatchAsync()) all.AddRange(b.Contacts);
            return all;
        }

        private static Dictionary<string, Contact> _system = new Dictionary<string, Contact>(StringComparer.Ordinal);

        /// <summary>The people this app wrote before.</summary>
        public static async Task<List<Guardado>> MeusAsync()
        {
            _system = new Dictionary<string, Contact>(StringComparer.Ordinal);
            ContactList list = await ListAsync(false);
            List<Guardado> own = new List<Guardado>();
            if (list == null) return own;
            Dictionary<string, string[]> notes = await NotesAsync();
            foreach (Contact c in await AllAsync(list.GetContactReader()))
            {
                string id = string.IsNullOrEmpty(c.RemoteId) ? "s:" + c.Id : c.RemoteId;
                if (_system.ContainsKey(id)) continue;
                _system[id] = c;
                own.Add(Conhecido(id, De(c), TemFoto(c), notes));
            }
            // noted and no longer there: taken away in People. With nobody left at all it is the list that is gone, and all is new again
            if (own.Count > 0) own.AddRange(notes.Keys.Where(k => !_system.ContainsKey(k)).ToList().Select(k => Conhecido(k, null, false, notes)));
            return own;
        }

        private static Guardado Conhecido(string id, Cartao now, bool photo, Dictionary<string, string[]> notes)
        {
            string[] n;
            notes.TryGetValue(id, out n);
            return new Guardado { Id = id, Agora = now, TemFoto = photo, DoCartao = n?[1], DaFoto = n?[2], Pecas = n == null ? null : new HashSet<string>(n[3].Split(','), StringComparer.Ordinal), Ultimas = n == null ? null : new HashSet<string>(n[4].Split(','), StringComparer.Ordinal) };
        }

        private static bool TemFoto(Contact c) { return c.SourceDisplayPicture != null || c.LargeDisplayPicture != null || c.SmallDisplayPicture != null; }

        public static async Task<int> QuantosAsync()
        {
            ContactList list = await ListAsync(false);
            return list == null ? 0 : (await AllAsync(list.GetContactReader())).Count;
        }

        /// <summary>The people of the phone's accounts, without this app's nor the WhatsApp list the Relay writes.</summary>
        public static async Task<List<Cartao>> OutrosAsync(string google = null)
        {
            List<Cartao> all = new List<Cartao>();
            try
            {
                ContactList mine = await ListAsync(false);
                ContactStore store = await StoreAsync(ContactStoreAccessType.AllContactsReadOnly);
                foreach (ContactList l in await store.FindContactListsAsync())
                {
                    // asked for Google's sake, the list of the files is another one and Google's own is not
                    if ((google == null ? mine != null && l.Id == mine.Id : l.DisplayName == google) || l.DisplayName == "WhatsApp") continue;
                    try { all.AddRange((await AllAsync(l.GetContactReader())).Select(De)); } catch (Exception) when (google == null) { }   // a list that does not open: the others still count
                }
            }
            catch (Exception) when (google == null) { }   // only used to leave out who is already there; Google's goes by itself every day, so there it stops instead of doubling people
            return all;
        }

        public static async Task<Feito> CopiarAsync(List<Linha> plan, bool photos, IProgress<int> progress, CancellationToken stop)
        {
            Feito done = new Feito();
            ContactList list = await ListAsync(true);
            Dictionary<string, string[]> notes = await NotesAsync();
            // an empty list and old notes: they are of another time, and would make the next ones look as if taken away in People
            if (notes.Count > 0 && (await AllAsync(list.GetContactReader())).Count == 0) { notes.Clear(); await KeepAsync(notes); }
            int n = 0, unsaved = 0;
            try
            {
                foreach (Linha l in plan)
                {
                    if (stop.IsCancellationRequested) { done.Parado = true; break; }
                    if (++n % 5 == 0) progress.Report(n);
                    Cartao c = l.Cartao;
                    if (l.Passo == Passo.Igual) { if (l.Alvo.DoCartao != c.Resumo()) { Anotar(notes, l.Alvo.Id, c, null); unsaved++; } }
                    else if (l.Passo == Passo.Novo || l.Passo == Passo.Mudar)
                    {
                        bool fresh = l.Passo == Passo.Novo;
                        string id = l.Alvo != null ? l.Alvo.Id : c.Uid.Length > 0 && !notes.ContainsKey(Plano.Id(c)) && !_system.ContainsKey(Plano.Id(c)) ? Plano.Id(c) : "g:" + Guid.NewGuid().ToString("N");
                        bool put = photos && c.Foto != null && (fresh || l.PoeFoto);
                        int way = await EscreverAsync(list, l, id, fresh, put);
                        if (way < 0) { (fresh ? done.Falhados : done.PorMudar).Add(c.Completo); continue; }
                        if (way == 1) done.SemFoto++; else if (way == 2) done.Simples++;
                        if (fresh) done.Novos++; else done.Mudados++;
                        // what the phone refused is not noted, and is tried again next time
                        Anotar(notes, id, way == 2 ? new Cartao { Nome = c.Nome, Meio = c.Meio, Apelido = c.Apelido, Telefones = c.Telefones, Correios = c.Correios } : c, put ? c.ResumoFoto() : null);
                        unsaved++;
                    }
                    // often: the system may close the app at any moment, and who has no note would be known only by the name and the number
                    if (unsaved >= 25) { await KeepAsync(notes); unsaved = 0; }
                }
            }
            finally { if (unsaved > 0) await KeepAsync(notes); }
            Rocka.Falhas.Write("contagem", null, "contactos: " + done.Novos + " novos, " + done.Mudados + " mudados, " + done.Simples + " simples, " + done.SemFoto + " sem foto, " + (done.Falhados.Count + done.PorMudar.Count) + " falhados");
            return done;
        }

        // 0 all of it, 1 without the picture, 2 only name, numbers and mail (new ones), -1 the phone refused it. What it refuses is mostly the picture
        private static async Task<int> EscreverAsync(ContactList list, Linha l, string id, bool fresh, bool put)
        {
            for (int way = put ? 0 : 1; way <= (fresh ? 2 : 1); way++)
            {
                if (way == 1 && put && !fresh && l.Falta == null) return -1;   // only the picture was new
                try
                {
                    Contact to = fresh ? new Contact { RemoteId = id } : await list.GetContactAsync(_system[id].Id);
                    if (to == null) return -1;
                    Cartao what = fresh ? l.Cartao : l.Falta;
                    if (what != null) Somar(what, to, way < 2);
                    if (way == 0) to.SourceDisplayPicture = await FotoAsync(l.Cartao.Foto);
                    await list.SaveContactAsync(to);
                    return way == 1 && !put ? 0 : way;
                }
                catch (Exception) { }   // again with less; counted at the end
            }
            return -1;
        }

        private static void Anotar(Dictionary<string, string[]> notes, string id, Cartao c, string photo)
        {
            string[] old;
            notes.TryGetValue(id, out old);
            List<string> last = Plano.Pecas(c).Distinct().ToList();
            IEnumerable<string> all = last;
            if (old != null) all = old[3].Split(',').Concat(all);
            notes[id] = new[] { id, c.Resumo(), photo ?? (old != null ? old[2] : string.Empty), string.Join(",", all.Distinct()), string.Join(",", last) };
        }

        /// <summary>Takes away the people this app brought, and nobody else.</summary>
        public static async Task TirarAsync()
        {
            // the notes first: if the app is closed halfway, those who are gone must not look as if taken away one by one in People
            try { await (await ApplicationData.Current.LocalFolder.GetFileAsync(Notes)).DeleteAsync(); } catch (FileNotFoundException) { }
            _system.Clear();
            ContactList list = await ListAsync(false);
            if (list != null) await list.DeleteAsync();
        }

        /// <summary>Everybody in the phone, each one once (as People joins them), in one file. Gives how many.</summary>
        public static async Task<int> GuardarAsync(StorageFile file, IProgress<int> progress, bool mine = false)
        {
            List<Contact> all = await AllAsync(mine ? (await ListAsync(true)).GetContactReader() : (await StoreAsync(ContactStoreAccessType.AllContactsReadOnly)).GetContactReader());
            int n = 0;
            using (StorageStreamTransaction t = await file.OpenTransactedWriteAsync())
            {
                using (DataWriter w = new DataWriter(t.Stream))
                {
                    foreach (Contact c in all)
                    {
                        Cartao card = De(c);
                        if (card.Completo.Length == 0 && card.Telefones.Count == 0 && card.Correios.Count == 0) continue;
                        if (card.Completo.Length == 0) card.Nome = c.DisplayName ?? string.Empty;
                        card.Foto = await FotoDeAsync(c);
                        using (MemoryStream m = new MemoryStream()) { Vcard.Escrever(card, m); w.WriteBytes(m.ToArray()); }
                        if (++n % 20 == 0) { await w.StoreAsync(); progress.Report(n); }
                    }
                    await w.StoreAsync();
                    t.Stream.Size = t.Stream.Position;   // the file may have been a longer one
                    await t.CommitAsync();
                    w.DetachStream();
                }
            }
            return n;
        }

        // ---- a card and a contact ----

        private static string S(string s) { return s ?? string.Empty; }
        private static string Cut(string s, int most) { return s.Length > most ? s.Substring(0, char.IsHighSurrogate(s[most - 1]) ? most - 1 : most) : s; }

        private static Cartao De(Contact c)
        {
            Cartao k = new Cartao { Nome = S(c.FirstName), Meio = S(c.MiddleName), Apelido = S(c.LastName), Antes = S(c.HonorificNamePrefix), Depois = S(c.HonorificNameSuffix), Alcunha = S(c.Nickname), Nota = S(c.Notes) };
            foreach (ContactPhone p in c.Phones) k.Telefones.Add(new Valor { Texto = S(p.Number), Onde = p.Kind == ContactPhoneKind.Mobile ? Onde.Movel : p.Kind == ContactPhoneKind.Home ? Onde.Casa : p.Kind == ContactPhoneKind.Work || p.Kind == ContactPhoneKind.Company ? Onde.Trabalho : p.Kind == ContactPhoneKind.BusinessFax ? Onde.Fax : p.Kind == ContactPhoneKind.HomeFax ? Onde.FaxCasa : p.Kind == ContactPhoneKind.Pager ? Onde.Pager : Onde.Outro });
            foreach (ContactEmail m in c.Emails) k.Correios.Add(new Valor { Texto = S(m.Address), Onde = m.Kind == ContactEmailKind.Personal ? Onde.Casa : m.Kind == ContactEmailKind.Work ? Onde.Trabalho : Onde.Outro });
            foreach (ContactAddress a in c.Addresses) k.Moradas.Add(new Morada { Rua = S(a.StreetAddress), Cidade = S(a.Locality), Regiao = S(a.Region), Codigo = S(a.PostalCode), Pais = S(a.Country), Onde = a.Kind == ContactAddressKind.Home ? Onde.Casa : a.Kind == ContactAddressKind.Work ? Onde.Trabalho : Onde.Outro });
            foreach (ContactWebsite w in c.Websites) { string u = w.Uri != null ? w.Uri.OriginalString : S(w.RawValue); if (u.Length > 0) k.Sites.Add(u); }
            ContactJobInfo job = c.JobInfo.FirstOrDefault();
            if (job != null) { k.Empresa = S(job.CompanyName); k.Seccao = S(job.Department); k.Cargo = S(job.Title); }
            ContactDate born = c.ImportantDates.FirstOrDefault(d => d.Kind == ContactDateKind.Birthday);
            if (born != null && born.Day.HasValue && born.Month.HasValue) { k.Dia = (int)born.Day.Value; k.Mes = (int)born.Month.Value; k.Ano = born.Year.HasValue ? born.Year.Value : 0; }
            return k;
        }

        /// <summary>Puts in a contact what the card says, and leaves the rest of it as it is.</summary>
        internal static void Somar(Cartao k, Contact c, bool everything)
        {
            if (k.Completo.Length > 0)
            {
                c.FirstName = Cut(k.Nome, 64); c.MiddleName = Cut(k.Meio, 64); c.LastName = Cut(k.Apelido, 64);
                if (everything) { c.HonorificNamePrefix = Cut(k.Antes, 32); c.HonorificNameSuffix = Cut(k.Depois, 32); }
            }
            foreach (Valor v in k.Telefones) c.Phones.Add(new ContactPhone { Number = Cut(v.Texto, 50), Kind = v.Onde == Onde.Movel ? ContactPhoneKind.Mobile : v.Onde == Onde.Casa ? ContactPhoneKind.Home : v.Onde == Onde.Trabalho ? ContactPhoneKind.Work : v.Onde == Onde.Fax ? ContactPhoneKind.BusinessFax : v.Onde == Onde.FaxCasa ? ContactPhoneKind.HomeFax : v.Onde == Onde.Pager ? ContactPhoneKind.Pager : ContactPhoneKind.Other });
            foreach (Valor v in k.Correios) c.Emails.Add(new ContactEmail { Address = Cut(v.Texto, 320), Kind = v.Onde == Onde.Casa ? ContactEmailKind.Personal : v.Onde == Onde.Trabalho ? ContactEmailKind.Work : ContactEmailKind.Other });
            if (!everything) return;
            if (k.Alcunha.Length > 0) c.Nickname = Cut(k.Alcunha, 64);
            if (k.Nota.Length > 0) c.Notes = Cut(k.Nota, 4000);
            foreach (Morada m in k.Moradas) c.Addresses.Add(new ContactAddress { StreetAddress = Cut(m.Rua, 1000), Locality = Cut(m.Cidade, 1000), Region = Cut(m.Regiao, 1000), PostalCode = Cut(m.Codigo, 1000), Country = Cut(m.Pais, 1000), Kind = m.Onde == Onde.Casa ? ContactAddressKind.Home : m.Onde == Onde.Trabalho ? ContactAddressKind.Work : ContactAddressKind.Other });
            foreach (string s in k.Sites) { Uri u; if (Uri.TryCreate(s.Contains("://") ? s : "http://" + s, UriKind.Absolute, out u)) c.Websites.Add(new ContactWebsite { Uri = u }); }
            if (k.Empresa.Length + k.Seccao.Length + k.Cargo.Length > 0)
            {
                ContactJobInfo job = c.JobInfo.FirstOrDefault();
                if (job == null) c.JobInfo.Add(job = new ContactJobInfo());
                job.CompanyName = Cut(k.Empresa, 64); job.Department = Cut(k.Seccao, 100); job.Title = Cut(k.Cargo, 100);
            }
            if (k.Dia > 0)
            {
                foreach (ContactDate d in c.ImportantDates.Where(d => d.Kind == ContactDateKind.Birthday).ToList()) c.ImportantDates.Remove(d);
                c.ImportantDates.Add(new ContactDate { Kind = ContactDateKind.Birthday, Day = (uint)k.Dia, Month = (uint)k.Mes, Year = k.Ano > 0 ? (int?)k.Ano : null });
            }
        }

        internal static async Task<RandomAccessStreamReference> FotoAsync(byte[] b)
        {
            InMemoryRandomAccessStream m = new InMemoryRandomAccessStream();
            await m.WriteAsync(b.AsBuffer());
            m.Seek(0);
            return RandomAccessStreamReference.CreateFromStream(m);
        }

        private static async Task<byte[]> FotoDeAsync(Contact c)
        {
            foreach (IRandomAccessStreamReference r in new[] { c.SourceDisplayPicture, c.LargeDisplayPicture, c.SmallDisplayPicture })
            {
                if (r == null) continue;
                try
                {
                    using (var s = await r.OpenReadAsync())
                    {
                        if (s.Size == 0 || s.Size > 4 * 1024 * 1024) continue;
                        byte[] b = new byte[s.Size];
                        IBuffer got = await s.ReadAsync(b.AsBuffer(), (uint)b.Length, InputStreamOptions.None);
                        if (got.Length == b.Length) return b;
                    }
                }
                catch (Exception) { }   // a picture that does not come does not stop the file
            }
            return null;
        }

        // ---- what was brought: id, card, picture, every value ever, those of the last card ----

        private static async Task<Dictionary<string, string[]>> NotesAsync()
        {
            Dictionary<string, string[]> d = new Dictionary<string, string[]>(StringComparer.Ordinal);
            try
            {
                foreach (string line in await FileIO.ReadLinesAsync(await ApplicationData.Current.LocalFolder.GetFileAsync(Notes)))
                {
                    string[] p = line.Split('\t');
                    if (p.Length == 5) d[p[0]] = p;
                }
            }
            catch (Exception) { }   // without it they are known by what the phone has: a copy only adds
            return d;
        }

        private static async Task KeepAsync(Dictionary<string, string[]> d)
        {
            StorageFile f = await ApplicationData.Current.LocalFolder.CreateFileAsync(Notes + ".novo", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteLinesAsync(f, d.Values.Select(p => string.Join("\t", p)));
            await f.RenameAsync(Notes, NameCollisionOption.ReplaceExisting);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Contacts;
using Windows.Storage.Streams;
using Zap.Host;

namespace Zap
{
    /// <summary>
    /// The WhatsApp address book in the phone's People app: a contact list of this app ("WhatsApp"), readable by every app, with the
    /// name from the main phone's address book, the number and the profile photo when there is one. People joins it to the contacts
    /// already there, as it did with the accounts on Windows Phone. Done when asked (settings), never behind; run again, it updates
    /// the people it wrote before instead of doubling them.
    /// </summary>
    internal static class ContactsSync
    {
        private const string ListName = "WhatsApp";

        public static async Task<string> RunAsync(ZapClient client)
        {
            if (client == null) return "Sem conta ligada.";
            List<string[]> book = client.Chats.AddressBook();
            if (book.Count == 0) return "Ainda não chegaram os nomes da agenda. Abre o Zap com ligação e tenta daqui a pouco.";

            ContactStore store = await ContactManager.RequestStoreAsync(ContactStoreAccessType.AppContactsReadWrite);
            if (store == null) return "O telemóvel não deu acesso aos contactos.";
            ContactList list = (await store.FindContactListsAsync()).FirstOrDefault(l => l.DisplayName == ListName)
                ?? await store.CreateContactListAsync(ListName);
            if (list.OtherAppReadAccess != ContactListOtherAppReadAccess.Full)
            {
                list.OtherAppReadAccess = ContactListOtherAppReadAccess.Full;   // so People (and every app) shows them
                await list.SaveAsync();
            }

            // the people written before, by their WhatsApp number
            var had = new Dictionary<string, Contact>(StringComparer.Ordinal);
            ContactReader reader = list.GetContactReader();
            for (ContactBatch batch = await reader.ReadBatchAsync(); batch.Contacts.Count > 0; batch = await reader.ReadBatchAsync())
                foreach (Contact c in batch.Contacts) if (!string.IsNullOrEmpty(c.RemoteId)) had[c.RemoteId] = c;

            int added = 0, changed = 0;
            // a card in People shows its picture large: the whole one takes the thumbnail's place once it has arrived
            object at;
            long since = Windows.Storage.ApplicationData.Current.LocalSettings.Values.TryGetValue("contactsAt", out at) && at is long ? (long)at : 0, began = DateTime.UtcNow.Ticks;
            foreach (string[] p in book)
            {
                string jid = p[0], name = p[1], lid = p[2];
                string number = "+" + jid.Substring(0, jid.IndexOf('@'));
                Contact c;
                bool isNew = !had.TryGetValue(jid, out c);
                if (isNew) c = new Contact { RemoteId = jid };
                bool dirty = isNew;
                if (c.FirstName != name) { c.FirstName = name; c.LastName = string.Empty; dirty = true; }
                if (!c.Phones.Any(x => x.Number == number)) { c.Phones.Clear(); c.Phones.Add(new ContactPhone { Number = number, Kind = ContactPhoneKind.Mobile, Description = "WhatsApp" }); dirty = true; }
                string photo = AvatarCache.LargePathFor(jid) ?? AvatarCache.LargePathFor(lid);
                if (photo != null && (c.SourceDisplayPicture == null || AvatarCache.LargeSince(jid, since) || AvatarCache.LargeSince(lid, since))) { c.SourceDisplayPicture = RandomAccessStreamReference.CreateFromUri(new Uri(photo)); dirty = true; }
                if (!dirty) continue;
                try { await list.SaveContactAsync(c); if (isNew) added++; else changed++; }
                catch (Exception ex) { AppCore.Log.Warn("contactos: " + number + " falhou", ex); }
            }
            Windows.Storage.ApplicationData.Current.LocalSettings.Values["contactsAt"] = began;
            AvatarCache.RequestLarge(book.Select(p => AvatarCache.PathFor(p[0]) != null ? p[0] : p[2] != null && AvatarCache.PathFor(p[2]) != null ? p[2] : null).Where(j => j != null).ToList(), client, false);
            int linked = await AnnotateAsync(list);
            await WritePeopleAsync(book);
            AppCore.Log.Info("contactos: " + added + " novos, " + changed + " atualizados, " + linked + " com botao, " + book.Count + " na agenda");
            return string.Format(Rocka.Lingua.T("{0} contactos do WhatsApp na app Pessoas ({1} novos, {2} atualizados). Na ficha de cada um há \"mensagem\" pelo Zap.", "{0} WhatsApp contacts in the People app ({1} new, {2} updated). Each contact card has \"message\" via Relay."), book.Count, added, changed);
        }

        /// <summary>
        /// The WhatsApp people in the shared folder (pessoas-zap.json, written only by Zap), for the Cortana to join with the other
        /// networks. The phone number is the strongest key to join on. Also called when the app leaves, so it stays fresh.
        /// </summary>
        public static Task WritePeopleAsync(List<string[]> book)
        {
            var people = book.Select(p => new Rocka.PessoaRede
            {
                Id = p[0],
                Name = p[1],
                Phone = "+" + p[0].Substring(0, p[0].IndexOf('@')),
                Photo = AvatarCache.PathFor(p[0]) ?? (p[2] != null ? AvatarCache.PathFor(p[2]) : null),
                Open = "rocka-zap:?chat=" + Uri.EscapeDataString(p[0])
            });
            return Rocka.PessoaRede.WriteAsync("zap", people);
        }

        // the "message" action on each card in People, pointing at this app (it is opened by ms-ipmessaging with the person's number)
        private static async Task<int> AnnotateAsync(ContactList list)
        {
            try
            {
                ContactAnnotationStore store = await ContactManager.RequestAnnotationStoreAsync(ContactAnnotationStoreAccessType.AppAnnotationsReadWrite);
                if (store == null) return 0;
                var lists = await store.FindAnnotationListsAsync();
                ContactAnnotationList notes = lists.Count > 0 ? lists[0] : await store.CreateAnnotationListAsync();
                int n = 0;
                ContactReader reader = list.GetContactReader();
                for (ContactBatch batch = await reader.ReadBatchAsync(); batch.Contacts.Count > 0; batch = await reader.ReadBatchAsync())
                    foreach (Contact c in batch.Contacts)
                    {
                        if (string.IsNullOrEmpty(c.RemoteId)) continue;
                        var had = await notes.FindAnnotationsByRemoteIdAsync(c.RemoteId);
                        if (had.Count > 0) continue;
                        var a = new ContactAnnotation { ContactId = c.Id, RemoteId = c.RemoteId, SupportedOperations = ContactAnnotationOperations.Message };
                        if (await notes.TrySaveAnnotationAsync(a)) n++;
                    }
                return n;
            }
            catch (Exception ex) { AppCore.Log.Warn("contactos: botao na ficha falhou", ex); return 0; }
        }
    }
}

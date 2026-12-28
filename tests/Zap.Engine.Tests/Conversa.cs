using Unison.Socket.Messages;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Google.Protobuf;
using Unison.Baileys.Client;
using Unison.Socket.Models;
using Zap.Host;
using Zap.Host.Models;
using Zap.Host.Storage;

// The open conversation: stickers, places, contacts, mentions, disappearing messages, who is writing.
internal static class Conversa
{
    private const string Person = "351900000001@s.whatsapp.net", Lid = "77777777777777@lid", Group = "120363000000000002@g.us";
    private static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }

    public static async Task Run(Action<string, bool> check)
    {
        Stickers(check);
        WhatAMessageHolds(check);
        await Names(check);
        await Disappearing(check);
        await Presence(check);
    }

    // against libwebp: the file's name ends in the hash of the pixels it gave (colour under full transparency left out)
    private static void Stickers(Action<string, bool> check)
    {
        string[] files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "webp"), "*.webp");
        int same = 0;
        foreach (string f in files)
        {
            byte[] px = WebP.Decode(File.ReadAllBytes(f)).Pixels;
            for (int i = 0; i < px.Length; i += 4) if (px[i + 3] == 0) px[i] = px[i + 1] = px[i + 2] = 0;
            string hash = BitConverter.ToString(System.Security.Cryptography.SHA256.HashData(px)).Replace("-", "").ToLowerInvariant();
            if (Path.GetFileNameWithoutExtension(f).EndsWith(hash.Substring(0, 16), StringComparison.Ordinal)) same++; else Console.WriteLine("  differs: " + Path.GetFileName(f));
        }
        check("WebP: all " + files.Length + " pictures as libwebp draws them", files.Length > 30 && same == files.Length);
        Random dice = new Random(11);
        bool polite = true;
        foreach (string f in files)
            for (int n = 0; n < 40; n++)
            {
                byte[] d = File.ReadAllBytes(f);
                if (n % 3 == 0) Array.Resize(ref d, dice.Next(d.Length));
                for (int k = 0; k < 1 + n % 5 && d.Length > 0; k++) d[dice.Next(d.Length)] = (byte)dice.Next(256);
                try { WebP.Decode(d); } catch (InvalidDataException) { } catch (Exception ex) { polite = false; Console.WriteLine("  " + ex.GetType().Name + " " + Path.GetFileName(f)); }
            }
        check("WebP: a damaged file is refused, never worse", polite);
    }

    private static void WhatAMessageHolds(Action<string, bool> check)
    {
        Proto.Message place = new Proto.Message { LocationMessage = new Proto.Message.Types.LocationMessage { DegreesLatitude = 38.7139, DegreesLongitude = -9.1226, Name = "Santa Apolónia" } };
        ZapPlace p = MessageText.ExtractPlace(new Proto.Message { EphemeralMessage = new Proto.Message.Types.FutureProofMessage { Message = place } });
        check("a place is read, also inside a disappearing message", p != null && p.Name == "Santa Apolónia" && Math.Abs(p.Longitude + 9.1226) < 1e-6);
        check("a place out of this world is not", MessageText.ExtractPlace(new Proto.Message { LocationMessage = new Proto.Message.Types.LocationMessage { DegreesLatitude = double.NaN } }) == null);

        Proto.Message card = new Proto.Message { ContactMessage = new Proto.Message.Types.ContactMessage { DisplayName = "Inês", Vcard = "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:Inês\r\nitem1.TEL;waid=351900000001:+351 900\r\n  000 001\r\nitem1.X-ABLabel:Telemóvel\r\nTEL;TYPE=home:210 000 000\r\nEND:VCARD" } };
        List<ZapPerson> people = MessageText.ExtractPeople(card);
        check("a contact: numbers, a folded line, the one on WhatsApp", people != null && people.Count == 1 && people[0].WhatsApp == "351900000001" && people[0].Phones.SequenceEqual(new[] { "+351 900 000 001", "210 000 000" }));
        check("a contact with no card does not break", MessageText.ExtractPeople(new Proto.Message { ContactMessage = new Proto.Message.Types.ContactMessage { DisplayName = "X" } })[0].Phones.Count == 0);

        Proto.Message timed = new Proto.Message { ExtendedTextMessage = new Proto.Message.Types.ExtendedTextMessage { Text = "olá", ContextInfo = new Proto.ContextInfo { Expiration = 86400 } } };
        check("how long a message lives", MessageText.Lifetime(timed) == 86400 && MessageText.Lifetime(new Proto.Message { Conversation = "olá" }) == 0);
    }

    private static async Task Names(Action<string, bool> check)
    {
        ChatStore store = new ChatStore(new MemoryStorage());
        await store.LoadAsync();
        store.SetName(Person, "Marta Reis");
        store.SetAlias(Lid, Person);
        check("a mention shows the name, by number and by inner identifier", store.WithNames("olá @351900000001 e @77777777777777!", null) == "olá @Marta Reis e @Marta Reis!");
        check("this person is said as such, with marks", store.WithNames("@351900000001", new[] { Person }, "tu", "<", ">") == "<@tu>");
        check("an unknown number, an address and an email stay", store.WithNames("@351999999999 a@351900000001 x@y.pt", null) == "@351999999999 a@351900000001 x@y.pt");
        check("both addresses are the same conversation", store.Same(Lid, Person) && !store.Same(Person, Group));
    }

    private static async Task Disappearing(Action<string, bool> check)
    {
        MemoryStorage disk = new MemoryStorage();
        ChatStore store = new ChatStore(disk);
        await store.LoadAsync();
        IList<string> told = null;
        ChatStore.Expired = ids => told = ids;
        try
        {
            store.AddMessage(new ZapMessage { Id = "stay", ChatJid = Person, Text = "fica", Timestamp = Now - 100 }, false);
            store.AddMessage(new ZapMessage { Id = "later", ChatJid = Person, Text = "ainda não", Timestamp = Now - 90, Expires = Now + 1000 }, false);
            store.AddMessage(new ZapMessage { Id = "gone", ChatJid = Person, Text = "segredo", Timestamp = Now - 80, Expires = Now - 1 }, false);
            check("an expired message is in no search", store.Peek(Person).All(m => m.Id != "gone"));
            check("nor in the conversation; the others stay", store.GetMessages(Person).Select(m => m.Id).SequenceEqual(new[] { "stay", "later" }));
            check("and it is said, so its files go too", told != null && told.SequenceEqual(new[] { "gone" }));
            check("the list no longer shows its words", store.GetChat(Person).LastText == "ainda não");
            store.SetTimer(Person, 604800);
            await store.FlushAsync();
            ChatStore again = new ChatStore(disk);
            await again.LoadAsync();
            check("the timer and what is left survive a restart", again.TimerOf(Person) == 604800 && again.GetMessages(Person).Count == 2 && again.GetChat(Person).NextExpiry > Now);
            store.SetTimer(Person, 0);
            check("the timer can be turned off", store.TimerOf(Person) == 0);
            store.SetTimer(Person, 86400, Now - 500);
            check("a late message from before does not turn it on again", store.TimerOf(Person) == 0);
            store.AddMessage(new ZapMessage { Id = "due", ChatJid = Group, Text = "x", Timestamp = Now - 50, Expires = Now - 1 }, false);
            told = null;
            store.Sweep();
            check("the sweep finds what is due, with the timer off too", told != null && told.SequenceEqual(new[] { "due" }) && store.GetChat(Group).NextExpiry == 0);
            SendQueue queue = new SendQueue(disk);
            await queue.AddAsync(new OutboxEntry { Id = "m1", ChatJid = Group, Text = "@77777777777777 olá", Mentions = new List<string> { Lid }, Created = Now });
            SendQueue later = new SendQueue(disk);
            await later.LoadAsync();
            check("a mention survives waiting and a restart", later.Find("m1") != null && later.Find("m1").Mentions != null && later.Find("m1").Mentions.SequenceEqual(new[] { Lid }));
        }
        finally { ChatStore.Expired = null; }

        // as they come from the network
        ZapClient client = new ZapClient(new MemoryStorage(), () => null);
        Action<MessageEnvelope> arrive = e => { MessagesUpsert u = new MessagesUpsert(MessageUpsertReason.Notify); u.Messages.Add(e); Call(client, "ApplyMessages", u); };
        Func<string, Proto.Message, long, MessageEnvelope> made = (id, m, at) => new MessageEnvelope { Key = new MessageEnvelopeKey { Id = id, RemoteJid = Person }, Message = m, MessageTimestamp = at };
        Proto.Message timed = new Proto.Message { ExtendedTextMessage = new Proto.Message.Types.ExtendedTextMessage { Text = "olá", ContextInfo = new Proto.ContextInfo { Expiration = 86400 } } };
        arrive(made("a", timed, Now));
        ZapMessage a = client.Chats.GetMessages(Person).FirstOrDefault(m => m.Id == "a");
        check("a timed message arrives with its end, and the conversation learns the timer", a != null && a.Expires == a.Timestamp + 86400 && client.Chats.TimerOf(Person) == 86400);
        arrive(made("old", timed, Now - 90000));
        check("one that ran out on the way is not shown", client.Chats.GetMessages(Person).All(m => m.Id != "old"));
        arrive(made("keep", new Proto.Message { KeepInChatMessage = new Proto.Message.Types.KeepInChatMessage { Key = new Proto.MessageKey { Id = "a" }, KeepType = Proto.KeepType.KeepForAll } }, Now));
        check("\"keep in chat\" keeps it", client.Chats.GetMessages(Person).First(m => m.Id == "a").Expires == 0);
        arrive(made("off", new Proto.Message { ProtocolMessage = new Proto.Message.Types.ProtocolMessage { Type = Proto.Message.Types.ProtocolMessage.Types.Type.EphemeralSetting, EphemeralExpiration = 0 } }, Now));
        check("the other side turns the timer off", client.Chats.TimerOf(Person) == 0);
    }

    private static async Task Presence(Action<string, bool> check)
    {
        ZapClient client = new ZapClient(new MemoryStorage(), () => null);
        client.Chats.SetAlias(Lid, Person);
        List<string> told = new List<string>();
        client.PresenceChanged += told.Add;
        PresenceUpdate u = new PresenceUpdate { Id = Lid };
        u.Presences[Lid] = new PresenceData { LastKnownPresence = WaPresence.Composing };
        Call(client, "ApplyPresence", u);
        check("writing is shown, though it came under the inner identifier", told.Count == 1 && client.PresenceOf(Person) != null && client.PresenceOf(Person).Doing == "typing");
        Call(client, "StoppedTyping", Person, Person);
        check("the message arrived: the writing is over", client.PresenceOf(Person).Doing == "online");
        PresenceUpdate g = new PresenceUpdate { Id = Group };
        g.Presences[Person] = new PresenceData { LastKnownPresence = WaPresence.Recording };
        Call(client, "ApplyPresence", g);
        check("in a group: who is recording", client.PresenceOf(Group).Doing == "recording" && client.PresenceOf(Group).Who == Person);
        await client.WatchAsync(Person);
        await client.TypingAsync(Person, true);
        await client.WatchAsync(null);
        check("with no connection, opening and writing say nothing and break nothing", true);
    }

    private static void Call(ZapClient client, string name, params object[] with)
    {
        typeof(ZapClient).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(client, with);
    }
}

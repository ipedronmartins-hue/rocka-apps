using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Google.Protobuf;
using Unison.Baileys.Client;
using Unison.Socket.Signal;
using Unison.Socket.UseCases.Messages;
using Unison.Socket.Utils;

// Plain console test runner (no framework), like Rocka.Core.Tests: exit code 0 = all passed.
// What a member's phone does with our group messages, checked here instead of on the phone.
internal static class Program
{
    private const string Group = "120363000000000001@g.us";
    private const string Me = "111111111111111:55@lid";
    private static int _failed;

    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + name);
        if (!ok) _failed++;
    }

    private static int Main()
    {
        GroupMessagesOpenOnTheOtherSide();
        NewKeyAfterForgetting();
        OnlySealedDevicesCountAsKeyed().GetAwaiter().GetResult();
        LtHashAddsUp();
        NewKeySurvivesARestart().GetAwaiter().GetResult();
        UnverifiedTotalIsNeverWrittenTo().GetAwaiter().GetResult();
        AnUnreadableConversationIsNeverOverwritten().GetAwaiter().GetResult();
        AFailedSaveIsTriedAgain().GetAwaiter().GetResult();
        WhatWaitsToBeSentSurvives().GetAwaiter().GetResult();
        OnlyAlertRepliesAreSentAgainByThemselves().GetAwaiter().GetResult();
        WhatWasSentInAConversationGoesAgain().GetAwaiter().GetResult();
        StatusUpdatesLastADay().GetAwaiter().GetResult();
        SecretsDoNotReachTheLog();
        ALateTickAsksBeforeGivingUp().GetAwaiter().GetResult();
        ASocketThatNeverOpensIsGivenUp().GetAwaiter().GetResult();
        Conversa.Run(Check).GetAwaiter().GetResult();
        Grupos.Run(Check).GetAwaiter().GetResult();
        Console.WriteLine(_failed == 0 ? "ALL PASSED" : _failed + " FAILED");
        return _failed == 0 ? 0 : 1;
    }

    // An ordinary text message, as the Zap builds it: it ends in DeviceListMetadataVersion = 2, so its last byte is 0x02.
    // Unpadded, a member's phone takes that 0x02 for padding, cuts two bytes and throws the message away (the November bug).
    private static byte[] TextMessage(string text)
    {
        return new Proto.Message
        {
            Conversation = text,
            MessageContextInfo = new Proto.MessageContextInfo { DeviceListMetadata = new Proto.DeviceListMetadata(), DeviceListMetadataVersion = 2 }
        }.ToByteArray();
    }

    private static Proto.Message.Types.SenderKeyDistributionMessage Distribution(SignalHandler.GroupEncryptResult sent)
    {
        return new Proto.Message.Types.SenderKeyDistributionMessage { GroupId = Group, AxolotlSenderKeyDistributionMessage = ByteString.CopyFrom(sent.SenderKeyDistributionMessage) };
    }

    private static string Open(SignalHandler member, SignalHandler.GroupEncryptResult sent)
    {
        byte[] plain = member.DecryptMessage(sent.Ciphertext, Me, "skmsg", Group);
        if (plain == null) return null;
        return Proto.Message.Parser.ParseFrom(WaPadding.UnpadRandomMax16(plain)).Conversation;
    }

    private static void GroupMessagesOpenOnTheOtherSide()
    {
        SignalHandler me = new SignalHandler(AuthState.Create());
        SignalHandler member = new SignalHandler(AuthState.Create());

        byte[] first = TextMessage("Amanha tento sacar o video");
        Check("the test message ends in 0x02 (the case that broke)", first[first.Length - 1] == 0x02);

        SignalHandler.GroupEncryptResult a = me.EncryptGroupMessage(Group, Me, first);
        member.ProcessSenderKeyDistribution(Me, Distribution(a));
        byte[] raw = member.DecryptMessage(a.Ciphertext, Me, "skmsg", Group);
        Check("group message is padded (1..16 bytes, last byte = count)", raw != null && raw.Length > first.Length && raw.Length - first.Length == raw[raw.Length - 1] && raw[raw.Length - 1] <= 16);
        Check("member reads the text once the padding is cut", raw != null && Proto.Message.Parser.ParseFrom(WaPadding.UnpadRandomMax16(raw)).Conversation == "Amanha tento sacar o video");

        // fresh pair, so the order of iterations is the real one
        SignalHandler me2 = new SignalHandler(AuthState.Create());
        SignalHandler member2 = new SignalHandler(AuthState.Create());
        SignalHandler.GroupEncryptResult m1 = me2.EncryptGroupMessage(Group, Me, TextMessage("primeira"));
        member2.ProcessSenderKeyDistribution(Me, Distribution(m1));
        Check("member opens message 1", Open(member2, m1) == "primeira");
        SignalHandler.GroupEncryptResult m2 = me2.EncryptGroupMessage(Group, Me, TextMessage("segunda"));
        Check("member opens message 2 (chain moved on)", Open(member2, m2) == "segunda");
        Check("same key for both messages", m1.KeyId == m2.KeyId && !m2.CreatedNewSenderKey);
    }

    private static void NewKeyAfterForgetting()
    {
        SignalHandler me = new SignalHandler(AuthState.Create());
        SignalHandler member = new SignalHandler(AuthState.Create());
        SignalHandler.GroupEncryptResult before = me.EncryptGroupMessage(Group, Me, TextMessage("antes"));
        member.ProcessSenderKeyDistribution(Me, Distribution(before));

        Check("renewing touches only an identity that had a key", me.RenewOwnSenderKey(Group, Me, "351900000000:55@s.whatsapp.net") == 1);
        SignalHandler.GroupEncryptResult after = me.EncryptGroupMessage(Group, Me, TextMessage("depois"));
        Check("renewing our key gives a new key id", after.KeyId != before.KeyId);

        member.ProcessSenderKeyDistribution(Me, Distribution(after));
        Check("member opens a message under the new key", Open(member, after) == "depois");
    }

    private static async Task OnlySealedDevicesCountAsKeyed()
    {
        CreateParticipantNodesUseCase create = new CreateParticipantNodesUseCase(new FailsFor("222:3@lid"), () => "351900000000:55@s.whatsapp.net", () => Me);
        Proto.Message key = new Proto.Message { SenderKeyDistributionMessage = new Proto.Message.Types.SenderKeyDistributionMessage { GroupId = Group } };
        ParticipantNodesResult result = await create.ExecuteAsync(new List<string> { "222:0@lid", "222:3@lid", "333:0@lid" }, key);
        Check("a copy for every device that could be sealed", result.Nodes.Count == 2);
        Check("the device that failed is not counted as holding the key", result.EncryptedFor.Count == 2 && !result.EncryptedFor.Contains("222:3@lid"));
    }

    // The pins/archive sync total: adding then removing a value leaves nothing, and overwriting an index counts only the last value.
    private static void LtHashAddsUp()
    {
        byte[] i1 = Enumerable.Repeat((byte)1, 32).ToArray(), i2 = Enumerable.Repeat((byte)2, 32).ToArray();
        byte[] v1 = Enumerable.Repeat((byte)7, 32).ToArray(), v2 = Enumerable.Repeat((byte)9, 32).ToArray(), v3 = Enumerable.Repeat((byte)11, 32).ToArray();

        var added = new Unison.Socket.AppState.LtHashGenerator("regular", null);
        added.Mix(i1, v1, false);
        Unison.Socket.AppState.LtHashState one = added.Finish("regular", 1);
        var removed = new Unison.Socket.AppState.LtHashGenerator("regular", one);
        removed.Mix(i1, v1, true);
        Check("add then remove leaves an empty total", removed.Finish("regular", 2).Hash.All(b => b == 0));

        var overwritten = new Unison.Socket.AppState.LtHashGenerator("regular", null);
        overwritten.Mix(i2, v2, false);
        overwritten.Mix(i2, v3, false);
        var single = new Unison.Socket.AppState.LtHashGenerator("regular", null);
        single.Mix(i2, v3, false);
        Check("an overwritten index counts only its last value", overwritten.Finish("regular", 1).Hash.SequenceEqual(single.Finish("regular", 1).Hash));
    }

    // The renewal (someone left the group) is on disk at once: a restart before the next message must not bring the old key back.
    private static async Task NewKeySurvivesARestart()
    {
        var disk = new Zap.Host.Persistence.JsonKeyStore(new Zap.Host.Storage.MemoryStorage());
        SignalHandler before = new SignalHandler(AuthState.Create(), disk);
        SignalHandler.GroupEncryptResult old = before.EncryptGroupMessage(Group, Me, TextMessage("antes"));
        before.RenewOwnSenderKey(Group, Me);
        await disk.FlushAsync();

        SignalHandler afterRestart = new SignalHandler(AuthState.Create(), disk);
        await afterRestart.LoadSessionsFromStoreAsync();
        SignalHandler.GroupEncryptResult next = afterRestart.EncryptGroupMessage(Group, Me, TextMessage("depois"));
        Check("after a restart the renewed key is used, not the old one", next.KeyId != old.KeyId && !next.CreatedNewSenderKey);
    }

    // A pins/archive total kept although it did not match the phone's stays marked, and nothing is written on top of it.
    private static async Task UnverifiedTotalIsNeverWrittenTo()
    {
        var kept = new Unison.Socket.AppState.LtHashState("regular_low") { Unverified = true };
        var next = new Unison.Socket.AppState.LtHashGenerator("regular_low", kept);
        next.Mix(Enumerable.Repeat((byte)3, 32).ToArray(), Enumerable.Repeat((byte)4, 32).ToArray(), false);
        Check("the mark survives a patch", next.Finish("regular_low", 2).Unverified && kept.Clone().Unverified);

        var keys = new OneKey();
        var encoder = new Unison.Socket.AppState.SyncdPatchEncoder(keys);
        var create = new Unison.Socket.AppState.AppPatchCreate { Collection = "regular_low", SyncAction = new Proto.SyncActionValue(), ApiVersion = 3 };
        create.Index.Add("archive");
        create.Index.Add("351900000000@s.whatsapp.net");
        bool refused = false;
        try { await encoder.EncodeAsync(create, OneKey.Id, kept); }
        catch (InvalidOperationException) { refused = true; }
        Check("no patch is built on an unverified total", refused);

        bool built = true;
        try { await encoder.EncodeAsync(create, OneKey.Id, new Unison.Socket.AppState.LtHashState("regular_low")); }
        catch (Exception) { built = false; }
        Check("a verified total still takes patches", built);
    }

    private sealed class OneKey : Unison.Socket.Abstractions.IAppStateKeyStore
    {
        public static readonly string Id = Convert.ToBase64String(new byte[] { 0, 0, 0, 1 });
        public Task<byte[]> GetAsync(string keyId) { return Task.FromResult(keyId == Id ? Enumerable.Repeat((byte)5, 32).ToArray() : null); }
        public Task SetAsync(string keyId, byte[] keyData) { return Task.CompletedTask; }
    }

    private const string Person = "351900000000@s.whatsapp.net";

    private static Zap.Host.Models.ZapMessage Msg(string id, long at)
    {
        return new Zap.Host.Models.ZapMessage { Id = id, ChatJid = Person, Text = id, Timestamp = at };
    }

    // A read that fails must leave the file as it is; what arrives meanwhile is kept aside and joined when it reads again.
    private static async Task AnUnreadableConversationIsNeverOverwritten()
    {
        var disk = new Flaky();
        var first = new Zap.Host.Models.ChatStore(disk);
        first.AddMessage(Msg("antiga", 100), false);
        await first.FlushAsync();
        string name = disk.Inner.ListAsync("msgs.").Result.Single();
        string kept = disk.Inner.Peek(name);

        var broken = new Zap.Host.Models.ChatStore(disk);
        await broken.LoadAsync();
        disk.FailReads = "msgs.";
        broken.AddMessage(Msg("nova", 200), false);
        await broken.FlushAsync();
        Check("an unreadable conversation file is not written over", disk.Inner.Peek(name) == kept);
        Check("what arrived meanwhile is shown", broken.GetMessages(Person).Any(m => m.Id == "nova"));

        disk.FailReads = null;
        var again = new Zap.Host.Models.ChatStore(disk);
        await again.LoadAsync();
        var all = again.GetMessages(Person);
        Check("old and new are joined once it reads again", all.Count == 2 && all[0].Id == "antiga" && all[1].Id == "nova");
        await again.FlushAsync();
        Check("the side file goes after joining", disk.Inner.ListAsync("extra.").Result.Count == 0);
    }

    private static async Task AFailedSaveIsTriedAgain()
    {
        var disk = new Flaky();
        var store = new Zap.Host.Models.ChatStore(disk);
        store.AddMessage(Msg("a", 100), false);
        disk.FailWrites = true;
        bool threw = false;
        try { await store.FlushAsync(); } catch (Exception) { threw = true; }
        disk.FailWrites = false;
        await store.FlushAsync();
        var reread = new Zap.Host.Models.ChatStore(disk);
        await reread.LoadAsync();
        Check("a save that fails is reported and written at the next one", threw && reread.GetMessages(Person).Count == 1);
    }

    private static async Task WhatWaitsToBeSentSurvives()
    {
        var disk = new Zap.Host.Storage.MemoryStorage();
        var queue = new Zap.Host.Models.SendQueue(disk);
        await queue.AddAsync(new Zap.Host.Models.OutboxEntry { Id = "X1", ChatJid = Person, Text = "ate ja", Created = 1 });
        await queue.SetDraftAsync(Person, "meio escrito");

        var after = new Zap.Host.Models.SendQueue(disk);
        await after.LoadAsync();
        var waiting = after.For(Person);
        Check("an unsent message comes back after closing, as failed, with the same id", waiting.Count == 1 && waiting[0].Failed && waiting[0].Id == "X1");
        Check("the draft comes back", after.Draft(Person) == "meio escrito");
        await after.RemoveAsync("X1");
        await after.SetDraftAsync(Person, "");
        Check("sent and cleared leave nothing", after.For(Person).Count == 0 && after.Draft(Person) == null);
    }

    private static async Task OnlyAlertRepliesAreSentAgainByThemselves()
    {
        var disk = new Zap.Host.Storage.MemoryStorage();
        var queue = new Zap.Host.Models.SendQueue(disk);
        await queue.AddAsync(new Zap.Host.Models.OutboxEntry { Id = "A1", ChatJid = Person, Text = "do aviso", Created = 1000, Auto = true });
        await queue.AddAsync(new Zap.Host.Models.OutboxEntry { Id = "A2", ChatJid = Person, Text = "da conversa", Created = 1000 });
        await queue.AddAsync(new Zap.Host.Models.OutboxEntry { Id = "A3", ChatJid = Person, Text = "aviso antigo", Created = 10, Auto = true });
        Check("a reply on its way is not sent a second time", queue.Due(1100, 600).Count == 0);
        await queue.MarkAsync("A1", true);
        await queue.MarkAsync("A2", true);
        await queue.MarkAsync("A3", true);
        var due = queue.Due(1100, 600);
        Check("only a recent reply from an alert goes by itself", due.Count == 1 && due[0].Id == "A1");
        var after = new Zap.Host.Models.SendQueue(disk);
        await after.LoadAsync();
        due = after.Due(1100, 600);
        Check("it still goes after the app was closed, with the same id", due.Count == 1 && due[0].Id == "A1" && due[0].Text == "do aviso");
    }

    private static async Task WhatWasSentInAConversationGoesAgain()
    {
        var disk = new Flaky();
        var queue = new Zap.Host.Models.SendQueue(disk);
        await queue.LoadAsync();
        byte[] photo = new byte[1000000];
        new Random(7).NextBytes(photo);
        int pieces = Zap.Host.Models.SendQueue.PiecesOf(photo);
        await queue.AddAsync(new Zap.Host.Models.OutboxEntry { Id = "3EB0/+x", ChatJid = Person, Text = "[foto]", Created = 1000, Typed = true, MediaType = "image", Mime = "image/jpeg", Pieces = pieces });
        await queue.KeepBytesAsync("3EB0/+x", photo);
        await queue.AddAsync(new Zap.Host.Models.OutboxEntry { Id = "T2", ChatJid = Person, Text = "recusada", Created = 1001, Typed = true });
        await queue.StopAsync("T2");

        var after = new Zap.Host.Models.SendQueue(disk);
        await after.LoadAsync();
        var due = after.Due(1000 + 3 * 3600, 7200);
        Check("a photo sent with no network goes by itself after a restart; a refused text does not", due.Count == 1 && due[0].Id == "3EB0/+x" && due[0].MediaType == "image");
        byte[] back = await after.BytesAsync(due[0]);
        Check("its bytes come back whole, from several pieces", pieces == 3 && back != null && back.SequenceEqual(photo));
        Check("after a day it waits for a touch", after.Due(1000 + 25 * 3600, 7200).Count == 0);
        await after.AgainAsync("T2", 500000);
        await after.MarkAsync("T2", true);
        Check("touched days later, the refused one is tried as a new one", after.Due(500100, 7200).Any(e => e.Id == "T2") && after.WillGo("T2", 500100));
        for (int i = 0; i < 8; i++) await after.BeginAsync("3EB0/+x");
        var crashed = new Zap.Host.Models.SendQueue(disk);
        await crashed.LoadAsync();
        Check("a photo that took the app down eight times is not tried again by itself", !crashed.Due(1100, 7200).Any(e => e.Id == "3EB0/+x") && !crashed.WillGo("3EB0/+x", 1100));
        disk.FailWrites = true;
        await after.MarkAsync("T2", true);
        bool promised = after.Safe;
        disk.FailWrites = false;
        await after.MarkAsync("T2", true);
        Check("with a full phone nothing is promised for later", !promised && after.Safe);
        Check("a try of a discarded message does not begin", !await after.BeginAsync("nada"));
        await disk.WriteTextAsync("fila-b3JwaGFu.0", "AAAA");
        await new Zap.Host.Models.SendQueue(disk).LoadAsync();
        Check("pieces of no message are swept, the others stay", disk.Inner.Peek("fila-b3JwaGFu.0") == null && await after.BytesAsync(due[0]) != null);
        await after.RemoveAsync("3EB0/+x");
        Check("sent, it leaves no bytes behind", (await disk.ListAsync("fila-")).Count == 0);
        await after.AddAsync(new Zap.Host.Models.OutboxEntry { Id = "P", ChatJid = Person, Typed = true, MediaType = "image", Pieces = 2 });
        await disk.WriteTextAsync("fila-UA.0", "AAAA");
        Check("half-written bytes are not sent", await after.BytesAsync(after.Find("P")) == null);
    }

    private static async Task StatusUpdatesLastADay()
    {
        var disk = new Zap.Host.Storage.MemoryStorage();
        var store = new Zap.Host.Models.StatusStore(disk);
        await store.LoadAsync();
        const long Now = 1000000;
        Func<string, string, long, Zap.Host.Models.ZapMessage> made = (id, who, at) => new Zap.Host.Models.ZapMessage { Id = id, SenderJid = who, ChatJid = Zap.Host.Models.StatusStore.Jid, Text = id, Timestamp = at };
        Check("a status older than a day is not kept", !store.Add(made("old", "a@s.whatsapp.net", Now - 90000), Now));
        Check("a new one is kept, once", store.Add(made("s1", "a@s.whatsapp.net", Now - 100), Now) && !store.Add(made("s1", "a@s.whatsapp.net", Now - 100), Now));
        store.Add(made("s2", "a@s.whatsapp.net", Now - 50), Now);
        store.Add(made("s3", "b@s.whatsapp.net", Now - 70), Now);
        store.MarkSeen("s1"); store.MarkSeen("s2");
        var people = store.ByPerson(Now);
        Check("who has something unseen comes first, each person's oldest first", people.Count == 2 && people[0][0].Id == "s3" && people[1][0].Id == "s1" && people[1][1].Id == "s2");
        store.Remove("s3", "a@s.whatsapp.net");
        Check("nobody takes back another person's status", store.ByPerson(Now).Count == 2);
        store.Remove("s3", "b@s.whatsapp.net");
        Check("its owner does", store.ByPerson(Now).Count == 1);
        await store.FlushAsync();
        var after = new Zap.Host.Models.StatusStore(disk);
        await after.LoadAsync();
        Check("they and what was seen survive a restart", after.ByPerson(Now).Count == 1 && after.IsSeen("s1"));
        Check("a day later they are gone", after.ByPerson(Now + 86400).Count == 0);
    }

    private static void SecretsDoNotReachTheLog()
    {
        string body = "{\"ig-set-authorization\": \"Bearer IGT:2:abcDEF123\", \"nested\":\"{\\\"sessionid\\\": \\\"999SEGREDO\\\"}\", \"password\":\"palavra\"}";
        string clean = Insta10.ProtocolProbe.Diagnostics.Redactor.SafePreview(body);
        Check("session tokens, nested keys and passwords are hidden", !clean.Contains("abcDEF123") && !clean.Contains("999SEGREDO") && !clean.Contains("palavra"));
    }

    private sealed class Flaky : Zap.Host.Storage.IStorage
    {
        public readonly Zap.Host.Storage.MemoryStorage Inner = new Zap.Host.Storage.MemoryStorage();
        public string FailReads;
        public bool FailWrites;
        public Task<string> ReadTextAsync(string name)
        {
            if (FailReads != null && name.StartsWith(FailReads, StringComparison.Ordinal)) throw new System.IO.IOException("busy");
            return Inner.ReadTextAsync(name);
        }
        public Task WriteTextAsync(string name, string text)
        {
            if (FailWrites) throw new System.IO.IOException("full");
            return Inner.WriteTextAsync(name, text);
        }
        public Task DeleteAsync(string name) { return Inner.DeleteAsync(name); }
        public Task<IList<string>> ListAsync(string prefix) { return Inner.ListAsync(prefix); }
    }

    // With its screen off the phone holds timers back. The silence of that time is not the server's: only a ping without an answer is.
    private static async Task ALateTickAsksBeforeGivingUp()
    {
        TimeSpan second = TimeSpan.FromMilliseconds(200), grace = TimeSpan.FromMilliseconds(80);
        Func<bool, bool, Task<KeyValuePair<int, int>>> run = async (late, answers) =>
        {
            DateTimeOffset last = DateTimeOffset.UtcNow;
            int lost = 0, pings = 0;
            var keep = new Unison.Socket.Session.KeepAlive(second, grace, () => true, () => last,
                () => { pings++; if (answers) last = DateTimeOffset.UtcNow; return Task.FromResult(true); },
                e => { lost++; return Task.FromResult(true); }, null);
            var tick = typeof(Unison.Socket.Session.KeepAlive).GetMethod("RunTickAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var before = typeof(Unison.Socket.Session.KeepAlive).GetField("_lastTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            last = DateTimeOffset.UtcNow.AddSeconds(-5);
            before.SetValue(keep, late ? last : DateTimeOffset.UtcNow - second);
            await (Task)tick.Invoke(keep, null);
            return new KeyValuePair<int, int>(lost, pings);
        };
        KeyValuePair<int, int> alive = await run(true, true), dead = await run(true, false), silent = await run(false, true);
        Check("late tick, server answers: the connection is kept", alive.Key == 0 && alive.Value == 1);
        Check("late tick, no answer: the connection is given up", dead.Key == 1);
        Check("tick on time after a silence: given up at once, as before", silent.Key == 1 && silent.Value == 0);
    }

    // A socket that hangs while opening held everything up: the state stayed "connecting" and nothing tried again.
    private static async Task ASocketThatNeverOpensIsGivenUp()
    {
        var made = new List<Hangs>();
        var config = new Unison.Socket.Session.SocketConfig { ConnectTimeout = TimeSpan.FromMilliseconds(300) };
        var client = new Zap.Host.ZapClient(new Zap.Host.Storage.MemoryStorage(), () => { var t = new Hangs(); lock (made) made.Add(t); return t; }, null, config);
        await client.InitializeAsync();
        var states = new List<Zap.Host.ZapState>();
        client.StatusChanged += () => { lock (states) states.Add(client.State); };
        Task start = client.StartQrPairingAsync();
        bool ended = await Task.WhenAny(start, Task.Delay(5000)) == start;
        Check("a socket that never opens does not hold the client for ever", ended && states.Contains(Zap.Host.ZapState.Disconnected));
        await Task.Delay(7000);
        int tries; lock (made) tries = made.Count;
        Check("and another is tried by itself, the hung one thrown away", tries >= 2 && made[0].Disposed);
        // 0.3 s each, with 1, 3 and 6 s between them: at most the first and two more in 7 s. Two retries for each failure made many more
        Check("one retry at a time, further and further apart (" + tries + " in 7 s)", tries <= 3);
        await client.DisconnectAsync();
        lock (made) tries = made.Count;
        await Task.Delay(7000);
        Check("closed on purpose, nothing is opened again", made.Count == tries && !client.WantConnected);
    }

    private sealed class Hangs : Unison.Socket.Abstractions.IWaTransport
    {
        public bool Disposed;
        public string Name { get { return "hangs"; } }
        public bool IsConnected { get { return false; } }
        public bool IsOwnedByBroker { get { return false; } }
        public string SocketId { get { return string.Empty; } }
        public event Func<object, Unison.Socket.Abstractions.WaTransportMessageEventArgs, Task> MessageReceived { add { } remove { } }
        public event EventHandler<Unison.Socket.Abstractions.WaTransportClosedEventArgs> Closed { add { } remove { } }
        public Task ConnectAsync(Uri uri, IDictionary<string, string> headers) { return new TaskCompletionSource<bool>().Task; }
        public Task SendAsync(byte[] data) { return Task.FromResult(true); }
        public Task CloseAsync(ushort code, string reason) { return Task.FromResult(true); }
        public Task<bool> TransferToBrokerAsync(string reason, Func<string, Task> beforeTransfer) { return Task.FromResult(false); }
        public Task<bool> ReclaimFromBrokerAsync() { return Task.FromResult(false); }
        public void Dispose() { Disposed = true; }
    }

    // Seals by copying, except for one device, which fails as a device without a session does.
    private sealed class FailsFor : ISignalRepository
    {
        private readonly string _bad;
        public FailsFor(string bad) { _bad = bad; }
        public LidMappingStore LidMapping { get { return null; } }
        public Task<EncryptedPayload> EncryptMessageAsync(string jid, byte[] plaintext)
        {
            if (jid == _bad) throw new InvalidOperationException("no session");
            return Task.FromResult(new EncryptedPayload { Type = "msg", Ciphertext = plaintext });
        }
        public Task<GroupEncryptedPayload> EncryptGroupMessageAsync(string groupJid, string senderJid, byte[] plaintext) { throw new NotSupportedException(); }
        public Task<byte[]> DecryptMessageAsync(string senderJid, string type, byte[] ciphertext, string groupJid = null, string alternateSenderJid = null) { throw new NotSupportedException(); }
        public Task<byte[]> GetSenderKeyDistributionMessageAsync(string groupJid, string senderJid) { throw new NotSupportedException(); }
        public Task<bool> HasSenderKeyAsync(string groupJid, string senderJid) { throw new NotSupportedException(); }
        public Task ProcessSenderKeyDistributionMessageAsync(string authorJid, Proto.Message.Types.SenderKeyDistributionMessage distribution) { throw new NotSupportedException(); }
        public Task InjectE2ESessionAsync(string jid, PreKeyBundle bundle) { throw new NotSupportedException(); }
        public Task<SessionValidation> ValidateSessionAsync(string jid) { throw new NotSupportedException(); }
        public Task DeleteSessionsAsync(IEnumerable<string> jids) { throw new NotSupportedException(); }
    }
}

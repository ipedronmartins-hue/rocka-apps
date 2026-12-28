using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Unison.Baileys.Protocol;
using Unison.Socket.Messages;
using Unison.Socket.Messages.Content;
using Unison.Socket.UseCases.Groups;
using Zap.Host;
using Zap.Host.Models;
using Zap.Host.Storage;

// Polls made here, who gets a status, what is said when WhatsApp refuses.
internal static class Grupos
{
    private const string Ana = "351900000001@s.whatsapp.net", Rui = "351900000002@s.whatsapp.net", Eva = "351900000003@s.whatsapp.net", Me = "351900000009@s.whatsapp.net", RuiLid = "222222222222@lid";
    private static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }

    public static async Task Run(Action<string, bool> check)
    {
        await Polls(check);
        await Status(check);
        Words(check);
    }

    private static bool Fails(Action what) { try { what(); return false; } catch (ArgumentException) { return true; } catch (InvalidOperationException) { return true; } }

    private static async Task Polls(Action<string, bool> check)
    {
        byte[] secret = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        Proto.Message one = ZapClient.PollMessage(" Jantar? ", new[] { "Sexta", " Sábado ", "", "Sexta" }, false, secret, 86400);
        check("a poll of one choice: its form, its options once each, its secret and the timer",
            one.PollCreationMessageV3 != null && one.PollCreationMessageV3.Name == "Jantar?" && one.PollCreationMessageV3.Options.Select(o => o.OptionName).SequenceEqual(new[] { "Sexta", "Sábado" })
            && one.PollCreationMessageV3.SelectableOptionsCount == 1 && one.MessageContextInfo.MessageSecret.ToByteArray().SequenceEqual(secret) && one.PollCreationMessageV3.ContextInfo.Expiration == 86400);
        Proto.Message many = ZapClient.PollMessage("Quando?", new[] { "a", "b" }, true, secret, 0);
        check("a poll of several choices", many.PollCreationMessage != null && many.PollCreationMessage.SelectableOptionsCount == 0 && many.PollCreationMessage.ContextInfo == null);
        check("no question, one option or thirteen are refused", Fails(() => ZapClient.PollMessage(" ", new[] { "a", "b" }, false, secret, 0))
            && Fails(() => ZapClient.PollMessage("x", new[] { "a", " a" }, false, secret, 0)) && Fails(() => ZapClient.PollMessage("x", Enumerable.Range(0, 13).Select(i => "o" + i).ToList(), false, secret, 0)));
        List<BinaryNode> nodes = new List<BinaryNode> { new BinaryNode("meta") };
        BuiltMessage built = await new MessageFactory(null).BuildAsync(new RawContent(one) { Nodes = nodes });
        check("what goes beside the message is kept", built.Nodes == nodes && built.Content == one && MessageContent.GetMessageType(one) == "poll");

        ChatStore store = new ChatStore(new MemoryStorage());
        store.AddMessage(new ZapMessage { Id = "stay", ChatJid = Ana, Text = "fica", Timestamp = Now - 5 }, false);
        store.AddMessage(new ZapMessage { Id = "p", ChatJid = Ana, Text = "sondagem", Timestamp = Now }, false);
        store.Forget(Ana, "p");
        check("a poll that did not go leaves no trace", store.GetMessages(Ana).Select(m => m.Id).SequenceEqual(new[] { "stay" }) && store.GetChat(Ana).LastText == "fica");
    }

    private static BinaryNode Rule(string type, bool chosen, params string[] people)
    {
        Dictionary<string, string> attrs = new Dictionary<string, string> { { "type", type } };
        if (chosen) attrs["default"] = "true";
        return new BinaryNode("list", attrs, people.Select(p => new BinaryNode("user", new Dictionary<string, string> { { "jid", p } })).ToList());
    }

    private static BinaryNode Answer(params BinaryNode[] rules) { return new BinaryNode("iq", null, new List<BinaryNode> { new BinaryNode("privacy", null, rules.ToList()) }); }

    private static async Task Status(Action<string, bool> check)
    {
        MemoryStorage disk = new MemoryStorage();
        ChatStore store = new ChatStore(disk);
        store.SetAlias(RuiLid, Rui);
        store.SetName(Ana, "Ana"); store.SetName(Rui, "Rui"); store.SetName(RuiLid, "Rui"); store.SetName(Eva, "Eva"); store.SetName(Me, "Eu"); store.SetName("1203@g.us", "Família");
        store.SetNotify("351900000007@s.whatsapp.net", "desconhecido");
        List<string[]> contacts = store.Contacts();
        check("the contacts: each person once, by name, no groups and no strangers", contacts.Select(c => c[1]).SequenceEqual(new[] { "Ana", "Eu", "Eva", "Rui" }) && contacts[3][0] == Rui);
        List<string> all = contacts.Select(c => c[0]).ToList(), none = new List<string>();
        Func<string, bool> both = j => true, neither = j => false;

        ZapAudience some = ZapClient.ReadAudience(Answer(Rule("contacts", false), Rule("blacklist", true, RuiLid)));
        check("the rule in force is the one marked", some.Kind == "blacklist" && some.People.SequenceEqual(new[] { RuiLid }));
        check("who is hidden from never gets it, even named by the inner identifier", ZapClient.Recipients(some, all, none, Me, store.Same, both).SequenceEqual(new[] { Ana, Eva }));
        ZapAudience few = ZapClient.ReadAudience(Answer(Rule("whitelist", true, Eva)));
        check("only those chosen", ZapClient.Recipients(few, all, none, Me, store.Same, both).SequenceEqual(new[] { Eva }));
        ZapAudience open = ZapClient.ReadAudience(Answer());
        check("no rule: the contacts, without whoever is blocked", open.Kind == "contacts" && ZapClient.Recipients(open, all, new[] { RuiLid }, Me, store.Same, both).SequenceEqual(new[] { Ana, Eva }));
        // someone left out whose number is not known here: nobody who might be them gets it
        ZapAudience dark = ZapClient.ReadAudience(Answer(Rule("blacklist", true, "777@lid")));
        check("one left out and not identified: only who is surely someone else gets it", ZapClient.Recipients(dark, all, none, Me, store.Same, neither).Count == 0
            && ZapClient.Recipients(dark, all, none, Me, store.Same, j => j == Eva).SequenceEqual(new[] { Eva })
            && ZapClient.Recipients(open, all.Concat(new[] { "888@lid" }).ToList(), new[] { "351999999999@s.whatsapp.net" }, Me, store.Same, neither).SequenceEqual(new[] { Ana, Eva, Rui }));
        BinaryNode never = new BinaryNode("iq", null, new List<BinaryNode> { new BinaryNode("error", new Dictionary<string, string> { { "code", "404" } }) });
        BinaryNode down = new BinaryNode("iq", null, new List<BinaryNode> { new BinaryNode("error", new Dictionary<string, string> { { "code", "500" } }) });
        check("a rule never made is the contacts; any other error or rule publishes nothing", ZapClient.ReadAudience(never).Kind == "contacts" && Fails(() => ZapClient.ReadAudience(down)) && Fails(() => ZapClient.ReadAudience(null)) && Fails(() => ZapClient.ReadAudience(Answer(Rule("friends", true)))));

        Proto.Message words = ZapClient.WrittenStatus("olá", 0xFF1F6F5Cu);
        check("a written status has its colour", words.ExtendedTextMessage.BackgroundArgb == 0xFF1F6F5Cu && words.ExtendedTextMessage.TextArgb == 0xFFFFFFFFu);
        ZapClient client = new ZapClient(new MemoryStorage(), () => null);
        MessagesUpsert u = new MessagesUpsert(MessageUpsertReason.Notify);
        u.Messages.Add(new MessageEnvelope { Key = new MessageEnvelopeKey { Id = "s1", RemoteJid = StatusStore.Jid, Participant = Ana }, Message = words, MessageTimestamp = Now });
        typeof(ZapClient).GetMethod("ApplyMessages", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(client, new object[] { u });
        check("and it is kept when one arrives", client.Statuses.ByPerson(Now).Single().Single().Back == 0xFF1F6F5Cu);

        StatusStore mine = new StatusStore(disk);
        await mine.LoadAsync();
        mine.SentTo("m", new[] { Ana, Eva });
        mine.Add(new ZapMessage { Id = "m", ChatJid = StatusStore.Jid, FromMe = true, SenderJid = Me, Text = "x", Timestamp = Now }, Now);
        mine.SeenBy("m", Ana); mine.SeenBy("m", Ana); mine.SeenBy("other", Ana);
        await mine.FlushAsync();
        StatusStore again = new StatusStore(disk);
        await again.LoadAsync();
        check("to whom it went and who saw it survive a restart", again.ReachedBy("m").SequenceEqual(new[] { Ana, Eva }) && again.Viewers("m").SequenceEqual(new[] { Ana }) && again.Viewers("other").Count == 0);
        again.Remove("m", Me);
        check("taken back: nothing of it is kept", again.ReachedBy("m") == null && again.ByPerson(Now).Count == 0);
    }

    private static void Words(Action<string, bool> check)
    {
        string said = ZapClient.Refusals(new List<GroupParticipantResult> { new GroupParticipantResult { Jid = Ana, Status = "200" }, new GroupParticipantResult { Jid = Rui, Status = "403" } }, j => j == Rui ? "Rui" : "Ana");
        check("only whoever could not be added is named, and why", said != null && said.StartsWith("Rui: ") && !said.Contains("Ana") && said.Contains("convite"));
        check("all well: nothing to say", ZapClient.Refusals(new List<GroupParticipantResult> { new GroupParticipantResult { Jid = Ana, Status = "200" } }, j => j) == null);
        check("a refusal is told in plain words", ZapClient.Plain("not-authorized (code 401) answering <iq>", "Falhou").Contains("permissão") && ZapClient.Plain("Timed out after 60s", "Falhou").Contains("não respondeu"));
    }
}

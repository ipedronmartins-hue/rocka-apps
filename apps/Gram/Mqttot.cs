using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Gram
{
    /// <summary>
    /// The bytes of Instagram's live connection: MQTT 3.1 with its own first packet ("MQTToT": a Thrift record, deflated).
    /// Nothing of Windows or of the network in here, so the tests run it on the PC (tests/Gram.Tests).
    /// </summary>
    internal static class Mqttot
    {
        public const string Pubsub = "88", MessageSync = "146", RealtimeSub = "149", IrisSub = "134", IrisAnswer = "135", RegionHint = "150", SendAnswer = "133";
        private const int MostPacket = 4 * 1024 * 1024, MostText = 8 * 1024 * 1024;

        public sealed class Keys { public long UserId; public string Agent, Device, Authorization, AppVersion, Capabilities, Language; }
        public sealed class Packet { public int Type, Flags; public byte[] Body; }
        public sealed class Message { public string Topic, Text; public int Id; public bool Answer; }
        public sealed class News { public string Thread; public bool Seen; }                         // Seen: only a "seen", no new message
        public sealed class Writing { public string Thread, User; public bool On; public int Milliseconds; }

        // ---- what is sent ----

        public static byte[] Connect(Keys k, long session, int keepAlive)
        {
            Thrift info = new Thrift();
            info.Long(1, k.UserId); info.Text(2, k.Agent); info.Long(3, 183); info.Long(4, 0); info.Int(5, 1); info.Bool(6, false); info.Bool(7, true);
            info.Text(8, k.Device); info.Bool(9, true); info.Int(10, 1); info.Int(11, 0); info.Long(12, session);
            info.Ints(14, new[] { 88, 135, 149, 150, 133, 146 });
            info.Text(15, "cookie_auth"); info.Long(16, 567067343352427); info.Text(20, string.Empty); info.Byte(21, 3);

            Thrift all = new Thrift();
            all.Text(1, k.Device.Length > 20 ? k.Device.Substring(0, 20) : k.Device);
            all.Struct(4, info);
            all.Text(5, "authorization=" + k.Authorization);
            all.Map(10, new[]
            {
                "app_version", k.AppVersion, "X-IG-Capabilities", k.Capabilities, "everclear_subscriptions", "{}", "User-Agent", k.Agent, "Accept-Language", k.Language,
                "platform", "android", "ig_mqtt_route", "django", "pubsub_msg_type_blacklist", "direct, typing_type", "auth_cache_enabled", "0"
            });

            MemoryStream b = new MemoryStream();
            Text(b, "MQTToT");
            b.WriteByte(3); b.WriteByte(0xC2);                                                        // version 3; user, password, a clean session
            b.WriteByte((byte)(keepAlive >> 8)); b.WriteByte((byte)keepAlive);
            byte[] body = Deflate(all.Done());
            b.Write(body, 0, body.Length);
            return Frame(1, 0, b.ToArray());
        }

        /// <summary>A message to a topic, asking the server to say it has it.</summary>
        public static byte[] Publish(string topic, string text, int id)
        {
            MemoryStream b = new MemoryStream();
            Text(b, topic);
            b.WriteByte((byte)(id >> 8)); b.WriteByte((byte)id);
            byte[] body = Deflate(Encoding.UTF8.GetBytes(text));
            b.Write(body, 0, body.Length);
            return Frame(3, 2, b.ToArray());
        }

        public static byte[] Received(int id) { return Frame(4, 0, new[] { (byte)(id >> 8), (byte)id }); }
        public static byte[] Ping() { return Frame(12, 0, new byte[0]); }
        public static byte[] Bye() { return Frame(14, 0, new byte[0]); }

        /// <summary>"Tell me what changed in the inbox after this point."</summary>
        public static string IrisText(long seq, long at, string version)
        {
            return "{\"seq_id\":" + seq + ",\"snapshot_at_ms\":" + at + ",\"snapshot_app_version\":\"" + version + "\",\"subscription_type\":\"message\"}";
        }

        public static string TypingText(long user) { return "{\"sub\":[\"1/graphqlsubscriptions/17867973967082385/{\\\"input_data\\\":{\\\"user_id\\\":\\\"" + user + "\\\"}}\"]}"; }
        public static string PeopleText(long user) { return "{\"sub\":[\"ig/u/v1/" + user + "\"]}"; }

        // ---- what comes ----

        /// <summary>The next packet, or null when the server closed.</summary>
        public static async Task<Packet> ReadAsync(Stream s)
        {
            byte[] one = new byte[1];
            if (!await FillAsync(s, one)) return null;
            int head = one[0], size = 0, shift = 0;
            do
            {
                if (shift > 21) throw new InvalidDataException("tamanho");
                if (!await FillAsync(s, one)) return null;
                size |= (one[0] & 0x7F) << shift;
                shift += 7;
            }
            while ((one[0] & 0x80) != 0);
            if (size > MostPacket) throw new InvalidDataException("pacote grande: " + size);
            byte[] body = new byte[size];
            if (!await FillAsync(s, body)) return null;
            return new Packet { Type = head >> 4, Flags = head & 15, Body = body };
        }

        private static async Task<bool> FillAsync(Stream s, byte[] to)
        {
            int have = 0;
            while (have < to.Length)
            {
                int n = await s.ReadAsync(to, have, to.Length - have).ConfigureAwait(false);
                if (n <= 0) return false;
                have += n;
            }
            return true;
        }

        public static Message Read(Packet p)
        {
            byte[] b = p.Body;
            if (b.Length < 2) return null;
            int n = (b[0] << 8) | b[1], at = 2 + n;
            if (at > b.Length) return null;
            Message m = new Message { Topic = Encoding.UTF8.GetString(b, 2, n), Answer = ((p.Flags >> 1) & 3) == 1 };
            if ((p.Flags & 6) != 0)
            {
                if (at + 2 > b.Length) return null;
                m.Id = (b[at] << 8) | b[at + 1];
                at += 2;
            }
            byte[] rest = new byte[b.Length - at];
            Buffer.BlockCopy(b, at, rest, 0, rest.Length);
            byte[] plain = Inflate(rest);
            m.Text = Encoding.UTF8.GetString(plain, 0, plain.Length);
            return m;
        }

        // only the outer names: the ones inside a value have a \ before the quote
        private static readonly Regex Path = new Regex("(?<!\\\\)\"path\"\\s*:\\s*\"([^\"]*)\"");
        private static readonly Regex Seq = new Regex("(?<!\\\\)\"seq_id\"\\s*:\\s*\"?(\\d{1,18})");
        private static readonly Regex Of = new Regex("/threads/(\\d+)/");

        /// <summary>The newest point of the inbox a text speaks of; 0 when it does not.</summary>
        public static long SeqOf(string text)
        {
            long most = 0, n;
            foreach (Match m in Seq.Matches(text ?? string.Empty)) if (long.TryParse(m.Groups[1].Value, out n) && n > most) most = n;
            return most;
        }

        /// <summary>The conversations a text says have something new.</summary>
        public static List<News> NewsOf(string text, string me = null)
        {
            List<News> list = new List<News>();
            foreach (Match m in Path.Matches(text ?? string.Empty))
            {
                string path = m.Groups[1].Value.Replace("\\/", "/");
                if (path.IndexOf("activity_indicator", StringComparison.Ordinal) >= 0) continue;
                Match t = Of.Match(path + "/");
                if (!t.Success) continue;
                bool seen = path.IndexOf("has_seen", StringComparison.Ordinal) >= 0;
                if (seen && me != null && path.IndexOf("/participants/" + me + "/", StringComparison.Ordinal) >= 0) continue;   // our own "seen" coming back
                News old = list.Find(x => x.Thread == t.Groups[1].Value);
                if (old == null) list.Add(new News { Thread = t.Groups[1].Value, Seen = seen });
                else if (!seen) old.Seen = false;
            }
            return list;
        }

        /// <summary>Someone started or stopped writing; null when the text is not about that.</summary>
        public static Writing WritingOf(string text)
        {
            if (text == null || text.IndexOf("activity_indicator", StringComparison.Ordinal) < 0) return null;
            string s = text.Replace("\\", string.Empty);
            Match t = Of.Match(s), u = Regex.Match(s, "\"sender_id\"\\s*:\\s*\"?(\\d+)"), on = Regex.Match(s, "\"activity_status\"\\s*:\\s*\"?(\\d+)"), ttl = Regex.Match(s, "\"ttl\"\\s*:\\s*\"?(\\d{1,6})");
            if (!t.Success || !u.Success) return null;
            return new Writing
            {
                Thread = t.Groups[1].Value, User = u.Groups[1].Value, On = !on.Success || on.Groups[1].Value != "0",
                Milliseconds = ttl.Success ? Math.Max(2000, Math.Min(22000, int.Parse(ttl.Groups[1].Value))) : 12000
            };
        }

        public static bool Refused(string irisAnswer) { return Regex.IsMatch(irisAnswer ?? string.Empty, "\"succeeded\"\\s*:\\s*false"); }

        // ---- the pieces ----

        private static byte[] Frame(int type, int flags, byte[] body)
        {
            MemoryStream f = new MemoryStream();
            f.WriteByte((byte)((type << 4) | flags));
            int n = body.Length;
            do { int d = n & 0x7F; n >>= 7; f.WriteByte((byte)(n > 0 ? d | 0x80 : d)); } while (n > 0);
            f.Write(body, 0, body.Length);
            return f.ToArray();
        }

        private static void Text(Stream to, string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            to.WriteByte((byte)(b.Length >> 8)); to.WriteByte((byte)b.Length);
            to.Write(b, 0, b.Length);
        }

        public static byte[] Deflate(byte[] plain)
        {
            MemoryStream z = new MemoryStream();
            z.WriteByte(0x78); z.WriteByte(0x9C);
            using (DeflateStream d = new DeflateStream(z, CompressionLevel.Optimal, true)) d.Write(plain, 0, plain.Length);
            uint a = 1, b = 0;
            foreach (byte x in plain) { a = (a + x) % 65521; b = (b + a) % 65521; }
            z.WriteByte((byte)(b >> 8)); z.WriteByte((byte)b); z.WriteByte((byte)(a >> 8)); z.WriteByte((byte)a);
            return z.ToArray();
        }

        /// <summary>What was deflated, or the bytes as they are when they were not.</summary>
        public static byte[] Inflate(byte[] z)
        {
            if (z.Length < 6 || (z[0] & 15) != 8 || ((z[0] << 8) | z[1]) % 31 != 0) return z;
            using (DeflateStream d = new DeflateStream(new MemoryStream(z, 2, z.Length - 2), CompressionMode.Decompress))
            {
                MemoryStream plain = new MemoryStream();
                byte[] part = new byte[8192];
                int n;
                while ((n = d.Read(part, 0, part.Length)) > 0)
                {
                    plain.Write(part, 0, n);
                    if (plain.Length > MostText) throw new InvalidDataException("texto grande");
                }
                return plain.ToArray();
            }
        }

        /// <summary>Thrift's compact writing, only what the first packet uses.</summary>
        private sealed class Thrift
        {
            private readonly MemoryStream _b = new MemoryStream();
            private int _last;

            private void Head(int field, int type)
            {
                int step = field - _last;
                if (step > 0 && step < 16) _b.WriteByte((byte)((step << 4) | type));
                else { _b.WriteByte((byte)type); Zig(field); }
                _last = field;
            }

            private void Var(ulong n) { while (n > 0x7F) { _b.WriteByte((byte)(n & 0x7F | 0x80)); n >>= 7; } _b.WriteByte((byte)n); }
            private void Zig(long n) { Var((ulong)((n << 1) ^ (n >> 63))); }
            private void Raw(string s) { byte[] b = Encoding.UTF8.GetBytes(s ?? string.Empty); Var((ulong)b.Length); _b.Write(b, 0, b.Length); }

            public void Bool(int f, bool v) { Head(f, v ? 1 : 2); }
            public void Byte(int f, byte v) { Head(f, 3); _b.WriteByte(v); }
            public void Int(int f, int v) { Head(f, 5); Zig(v); }
            public void Long(int f, long v) { Head(f, 6); Zig(v); }
            public void Text(int f, string v) { Head(f, 8); Raw(v); }
            public void Struct(int f, Thrift v) { Head(f, 12); byte[] b = v.Done(); _b.Write(b, 0, b.Length); }

            public void Ints(int f, int[] v)
            {
                Head(f, 9);
                if (v.Length < 15) _b.WriteByte((byte)((v.Length << 4) | 5)); else { _b.WriteByte(0xF5); Var((ulong)v.Length); }
                foreach (int n in v) Zig(n);
            }

            // names and values, one after the other
            public void Map(int f, string[] v)
            {
                Head(f, 11);
                Var((ulong)(v.Length / 2));
                _b.WriteByte(0x88);
                foreach (string s in v) Raw(s);
            }

            public byte[] Done() { _b.WriteByte(0); byte[] all = _b.ToArray(); _b.SetLength(_b.Length - 1); return all; }
        }
    }
}

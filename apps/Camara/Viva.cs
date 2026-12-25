using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Camara
{
    /// <summary>
    /// The living picture: an ordinary JPEG with a short MP4 after its end and a note (XMP) that says how long the MP4 is, the way of
    /// Android's motion photos. Any viewer shows the photograph; one that knows the way plays the moment before it. No UWP: tests/Camara.Tests.
    /// </summary>
    public static class Viva
    {
        private const string XmpHead = "http://ns.adobe.com/xap/1.0/\0";

        /// <summary>One file out of the photograph and the video. "still" is the moment of the photograph inside the video.</summary>
        public static byte[] Join(byte[] jpeg, byte[] mp4, TimeSpan still)
        {
            if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) throw new InvalidDataException("not a JPEG");
            string us = ((long)(still.TotalMilliseconds * 1000)).ToString(CultureInfo.InvariantCulture), n = mp4.Length.ToString(CultureInfo.InvariantCulture);
            string xmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\"" +
                " xmlns:GCamera=\"http://ns.google.com/photos/1.0/camera/\" xmlns:Container=\"http://ns.google.com/photos/1.0/container/\" xmlns:Item=\"http://ns.google.com/photos/1.0/container/item/\"" +
                " GCamera:MotionPhoto=\"1\" GCamera:MotionPhotoVersion=\"1\" GCamera:MotionPhotoPresentationTimestampUs=\"" + us + "\"" +
                " GCamera:MicroVideo=\"1\" GCamera:MicroVideoVersion=\"1\" GCamera:MicroVideoOffset=\"" + n + "\" GCamera:MicroVideoPresentationTimestampUs=\"" + us + "\">" +
                "<Container:Directory><rdf:Seq>" +
                "<rdf:li rdf:parseType=\"Resource\"><Container:Item Item:Mime=\"image/jpeg\" Item:Semantic=\"Primary\" Item:Length=\"0\" Item:Padding=\"0\"/></rdf:li>" +
                "<rdf:li rdf:parseType=\"Resource\"><Container:Item Item:Mime=\"video/mp4\" Item:Semantic=\"MotionPhoto\" Item:Length=\"" + n + "\" Item:Padding=\"0\"/></rdf:li>" +
                "</rdf:Seq></Container:Directory></rdf:Description></rdf:RDF></x:xmpmeta>";
            byte[] body = Encoding.UTF8.GetBytes(XmpHead + xmp);
            MemoryStream o = new MemoryStream(jpeg.Length + mp4.Length + body.Length + 4);
            o.Write(jpeg, 0, 2);
            // the note goes after what the file says about itself (JFIF, Exif); an older note of the same kind is left out
            int at = 2; bool put = false;
            while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF && jpeg[at + 1] != 0xDA)
            {
                int len = 2 + (jpeg[at + 2] << 8 | jpeg[at + 3]);
                if (at + len > jpeg.Length) break;
                bool about = jpeg[at + 1] == 0xE0 || jpeg[at + 1] == 0xE1;
                if (!about && !put) { Put(o, body); put = true; }
                if (jpeg[at + 1] != 0xE1 || !Is(jpeg, at + 4, XmpHead)) o.Write(jpeg, at, len);
                at += len;
            }
            if (!put) Put(o, body);
            o.Write(jpeg, at, jpeg.Length - at);
            o.Write(mp4, 0, mp4.Length);
            return o.ToArray();
        }

        private static void Put(Stream o, byte[] body)
        {
            int n = body.Length + 2;
            o.WriteByte(0xFF); o.WriteByte(0xE1); o.WriteByte((byte)(n >> 8)); o.WriteByte((byte)n);
            o.Write(body, 0, body.Length);
        }

        private static bool Is(byte[] s, int at, string what)
        {
            if (at + what.Length > s.Length) return false;
            for (int i = 0; i < what.Length; i++) if (s[at + i] != what[i]) return false;
            return true;
        }

        private static readonly Regex Length1 = new Regex("MicroVideoOffset(?:=\"|>)(\\d{1,10})"), Length2 = new Regex("<Container:Item[^>]*Item:Semantic=\"MotionPhoto\"[^>]*>"), Length3 = new Regex("Item:Length=\"(\\d{1,10})\"");

        /// <summary>How long the video at the end is, read from the start of the file (the first 128 KB are enough); 0 when there is none.</summary>
        public static long VideoLength(byte[] head, int n)
        {
            string s = Encoding.GetEncoding("iso-8859-1").GetString(head, 0, n);
            long v;
            Match m = Length2.Match(s);
            if (m.Success) { m = Length3.Match(m.Value); if (m.Success && long.TryParse(m.Groups[1].Value, out v) && v > 0) return v; }
            m = Length1.Match(s);
            return m.Success && long.TryParse(m.Groups[1].Value, out v) ? v : 0;
        }

        /// <summary>The start of an MP4: its first box is "ftyp".</summary>
        public static bool IsMp4(byte[] s) { return s.Length > 8 && s[4] == 'f' && s[5] == 't' && s[6] == 'y' && s[7] == 'p'; }

        // ---- small pictures ----

        /// <summary>The same picture at another, smaller size: each point is the mean of four spread over what it stands for.</summary>
        public static Quadro Shrink(Quadro q, int w, int h)
        {
            Quadro o = new Quadro(w, h);
            for (int y = 0; y < h; y++)
            {
                int a = (int)((y + 0.25) * q.H / h) * q.W, b = (int)((y + 0.75) * q.H / h) * q.W;
                for (int x = 0; x < w; x++)
                {
                    int l = (int)((x + 0.25) * q.W / w), r = (int)((x + 0.75) * q.W / w);
                    o.Y[y * w + x] = (byte)((q.Y[a + l] + q.Y[a + r] + q.Y[b + l] + q.Y[b + r] + 2) >> 2);
                }
            }
            for (int y = 0; y < h / 2; y++)
            {
                int a = (int)((y + 0.5) * (q.H / 2) / (h / 2)) * q.W;
                for (int x = 0; x < w / 2; x++) { int c = (int)((x + 0.5) * (q.W / 2) / (w / 2)) * 2; o.UV[y * w + x * 2] = q.UV[a + c]; o.UV[y * w + x * 2 + 1] = q.UV[a + c + 1]; }
            }
            return o;
        }

        /// <summary>Turned clockwise by 0, 90, 180 or 270 degrees.</summary>
        public static Quadro Turn(Quadro q, int cw)
        {
            if (cw == 0) return q;
            int w = q.W, h = q.H; bool side = cw != 180;
            Quadro o = new Quadro(side ? h : w, side ? w : h);
            for (int y = 0; y < o.H; y++)
                for (int x = 0; x < o.W; x++)
                {
                    int sx = cw == 90 ? y : cw == 180 ? w - 1 - x : w - 1 - y, sy = cw == 90 ? h - 1 - x : cw == 180 ? h - 1 - y : x;
                    o.Y[y * o.W + x] = q.Y[sy * w + sx];
                }
            int w2 = w / 2, h2 = h / 2;
            for (int y = 0; y < o.H / 2; y++)
                for (int x = 0; x < o.W / 2; x++)
                {
                    int sx = cw == 90 ? y : cw == 180 ? w2 - 1 - x : w2 - 1 - y, sy = cw == 90 ? h2 - 1 - x : cw == 180 ? h2 - 1 - y : x;
                    int a = y * o.W + x * 2, b = sy * w + sx * 2;
                    o.UV[a] = q.UV[b]; o.UV[a + 1] = q.UV[b + 1];
                }
            return o;
        }

        /// <summary>From light of 0 to 255 to the 16 to 235 of a video, and the colours to match.</summary>
        public static Quadro ToVideo(Quadro q)
        {
            Quadro o = new Quadro(q.W, q.H);
            for (int i = 0; i < q.Y.Length; i++) o.Y[i] = (byte)(16 + (q.Y[i] * 219 + 127) / 255);
            for (int i = 0; i < q.UV.Length; i++) o.UV[i] = (byte)(128 + (q.UV[i] - 128) * 224 / 255);
            return o;
        }

        /// <summary>What a file's orientation tag (EXIF) says for a picture that has to be turned clockwise by this much to be seen upright.</summary>
        public static ushort Tag(int cw) { return (ushort)(cw == 90 ? 6 : cw == 180 ? 3 : cw == 270 ? 8 : 1); }
    }
}

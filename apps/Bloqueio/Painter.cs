using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI;

namespace Bloqueio
{
    // Draws the lock screen, Windows Phone style: under the system's clock, Cortana's greeting in large light type; then Metro cards,
    // each with its app's coloured square and icon, over the feed photo (blurred and darkened). The top ~40% stays clear for the clock,
    // the bottom ~15% for the apps' badges. Drawn smaller than the screen (memory), as JPEG.
    internal static class Painter
    {
        private static Windows.Foundation.Collections.IPropertySet S { get { return ApplicationData.Current.LocalSettings.Values; } }
        public static bool Flag(string k, bool d) { object v = S[k]; return v is bool ? (bool)v : d; }
        public static void SetFlag(string k, bool v) { S[k] = v; }

        // the settings the page shows (and their defaults: the lock screen is public, so message texts are off)
        public static bool On { get { return Flag("on", true); } set { SetFlag("on", value); } }
        public static bool ShowText { get { return Flag("text", false); } set { SetFlag("text", value); } }
        public static bool Photo { get { return Flag("photo2", false); } set { SetFlag("photo2", value); } }   // black by default
        public static bool Weather { get { return Flag("cWeather", true); } set { SetFlag("cWeather", value); } }
        public static bool Agenda { get { return Flag("cAgenda", true); } set { SetFlag("cAgenda", value); } }
        public static bool Messages { get { return Flag("cMessages", true); } set { SetFlag("cMessages", value); } }
        public static bool Club { get { return Flag("cClub2", false); } set { SetFlag("cClub2", value); } }

        public static void RememberScreen()
        {
            try
            {
                Windows.Graphics.Display.DisplayInformation d = Windows.Graphics.Display.DisplayInformation.GetForCurrentView();
                S["screenW"] = (int)d.ScreenWidthInRawPixels; S["screenH"] = (int)d.ScreenHeightInRawPixels;
            }
            catch (Exception) { }
        }

        // drawn at 720 pixels wide at most, in the screen's proportions (the system stretches it): ~3.7 MB instead of ~15
        private static Size Target()
        {
            int w = S["screenW"] is int ? (int)S["screenW"] : 720, h = S["screenH"] is int ? (int)S["screenH"] : 1280;
#if DEBUG
            if (w > h) { w = 1080; h = 1920; }   // the screen of the PC: drawn as on the phone
#endif
            if (w <= 0 || h <= 0) { w = 720; h = 1280; }
            double scale = Math.Min(1, 720.0 / w);
            return new Size(Math.Round(w * scale), Math.Round(h * scale));
        }

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        // one card: its colour and icon (a Segoe MDL2 glyph, or text such as "X"), a title, a first line in white and the rest muted
        private sealed class Card
        {
            public Color Accent; public string Glyph; public bool GlyphIsText; public string Title;
            public List<string> Lines = new List<string>();
            public bool Short;   // little room: "who: what" on a single line
            public string Now, Days;   // the full weather card: "temp|icon|condition|min|max|rain" and "name|icon|max|min;…"
        }

        // the app colours, as their own tiles have them
        private static readonly Color Blue = Color.FromArgb(255, 0x00, 0x78, 0xD7), Amber = Color.FromArgb(255, 0xE3, 0x8F, 0x00),
            Green = Color.FromArgb(255, 0x25, 0xD3, 0x66), Pink = Color.FromArgb(255, 0xC1, 0x35, 0x84), Sky = Color.FromArgb(255, 0x1D, 0x9B, 0xF0), Navy = Color.FromArgb(255, 0x1B, 0x3A, 0x8C);

        // how old a summary may be before it is not shown (Gram has no background task: its numbers age while it is closed)
        private static readonly Dictionary<string, double> MaxAgeHours = new Dictionary<string, double> { { "zap", 3 }, { "x", 3 }, { "gram", 8 }, { "cortana", 4 } };

        private static async Task<Tuple<string, List<Card>>> CardsAsync()
        {
            List<Rocka.Resumo> all = (await Rocka.Resumo.ReadAllAsync())
                .Where(r => { double h; return !MaxAgeHours.TryGetValue(r.App, out h) || (DateTimeOffset.UtcNow - r.Updated).TotalHours < h; }).ToList();
#if DEBUG
            if (S["demo"] is int)
            {
                int many = (int)S["demo"]; DateTimeOffset n = DateTimeOffset.UtcNow;
                Rocka.Resumo au = new Rocka.Resumo { App = "cortana", Title = "Boa noite", Updated = n };
                string days = "sáb|\u2600|17|9;dom|\u2601|16|8;seg|\u2614|14|7;ter|\u2601|15|8;qua|\u2600|18|9";
                foreach (List<string> t in new[] { au.Lines, au.Private }) { t.Add("Leva o guarda-chuva\n14°, chuva fraca"); t.Add(t == au.Lines ? "Amanhã às 10:30: Reunião com a Inês" : "Tens um compromisso às 10:30"); t.Add("O nosso clube: Porto vence em casa e sobe ao primeiro lugar da tabela"); t.Add("14|\u2614|chuva fraca|9|16|70"); t.Add(days); }
                all = new List<Rocka.Resumo> { au };
                if (many > 0) all.Add(new Rocka.Resumo { App = "zap", Title = "WhatsApp", Count = 5, Updated = n, Lines = { "Inês: Chegamos às oito, levo a sobremesa.", "Família: Quem traz o pão?", "Rui: Combinado" }, Private = { "Inês, 2", "Família, 2", "Rui, 1" } });
                if (many > 1) all.Add(new Rocka.Resumo { App = "gram", Title = "Instagram", Count = 2, Updated = n, Lines = { "Marta: gostei da fotografia", "Tomás: até amanhã" }, Private = { "Marta", "Tomás" } });
                if (many > 1) all.Add(new Rocka.Resumo { App = "x", Title = "X", Count = 4, Updated = n, Lines = { "Rui respondeu à tua publicação" }, Private = { "3 notificações, 1 mensagem" } });
            }
#endif
            Func<string, Rocka.Resumo> of = app => all.FirstOrDefault(r => r.App == app);
            List<Card> cards = new List<Card>();
            Rocka.Resumo cortana = of("cortana");
            List<string> c = cortana == null ? new List<string>() : (ShowText ? cortana.Lines : cortana.Private);
            string greeting = cortana != null ? cortana.Title : null;
            NoAura = cortana == null;
            if (Weather && c.Count > 3 && c[3].Length > 0)   // the full card: now, her word, the next days
                cards.Add(new Card { Accent = Blue, Title = T("Tempo", "Weather"), Now = c[3], Days = c.Count > 4 ? c[4] : string.Empty, Lines = { c[0].Split('\n')[0] } });
            else if (Weather && c.Count > 0 && c[0].Length > 0)
                cards.Add(new Card { Accent = Blue, Glyph = "", Title = T("Tempo", "Weather"), Lines = c[0].Split('\n').Where(x => x.Trim().Length > 0).ToList() });
            if (Agenda && c.Count > 1 && c[1].Length > 0) cards.Add(new Card { Accent = Amber, Glyph = "", Title = T("Agenda", "Calendar"), Lines = { c[1] } });
            if (Messages)
            {
                foreach (var app in new[] { Tuple.Create("zap", Green, "", false), Tuple.Create("gram", Pink, "", false), Tuple.Create("x", Sky, "X", true) })
                {
                    Rocka.Resumo r = of(app.Item1);
                    if (r == null || r.Count <= 0) continue;
                    List<string> l = (ShowText ? r.Lines : r.Private).Where(x => !string.IsNullOrWhiteSpace(x)).Take(3).ToList();
                    if (l.Count == 0) l.Add(string.Format(T("{0} por ler", "{0} unread"), r.Count));
                    cards.Add(new Card { Accent = app.Item2, Glyph = app.Item3, GlyphIsText = app.Item4, Title = r.Title + "  " + r.Count, Lines = l });
                }
            }
            if (Club && c.Count > 2 && c[2].Length > 0) cards.Add(new Card { Accent = Navy, Glyph = "", Title = T("O nosso clube", "Our club"), Lines = { c[2].Substring(c[2].IndexOf(": ", StringComparison.Ordinal) is int cut && cut > 0 && cut < 40 ? cut + 2 : 0) } });
            // the same, as short lines for the tile text the lock screen shows as its "detailed status"
            List<string> tile = new List<string>();
            if (Weather && c.Count > 3 && c[3].Length > 0) { string[] n = c[3].Split('|'); if (n.Length > 2) tile.Add(n[0] + "° " + n[2]); }
            else if (Weather && c.Count > 0 && c[0].Length > 0) tile.Add(c[0].Split('\n').Last());
            if (Agenda && c.Count > 1 && c[1].Length > 0) tile.Add(c[1]);
            foreach (Card m in cards.Where(x => x.Accent == Green || x.Accent == Pink || x.Accent == Sky)) tile.Add(m.Title.Replace("  ", " ") + (m.Lines.Count > 0 ? " · " + m.Lines[0] : string.Empty));
            TileLines = tile;
            return Tuple.Create(greeting, cards);
        }

        private static CanvasDevice Device()
        {
            try { return CanvasDevice.GetSharedDevice(); }
            catch (Exception) { return new CanvasDevice(true); }   // the graphics chip refused: drawn in software
        }

        /// <summary>Draws the panel; null when nothing changed since the last one (same cards, same photo).</summary>
        public static async Task<StorageFile> PaintAsync(bool force)
        {
            Tuple<string, List<Card>> got = await CardsAsync();
            string greeting = got.Item1;
            List<Card> cards = got.Item2;
            StorageFile photo = Photo ? await Rocka.Resumo.PhotoAsync() : null;
            string photoStamp = photo == null ? "-" : (await photo.GetBasicPropertiesAsync()).DateModified.ToUnixTimeSeconds().ToString();
            LastError = string.Empty;
            string hash = "v10|" + photoStamp + "|" + greeting + "|" + string.Join("|", cards.Select(x => x.Title + ":" + string.Join("/", x.Lines) + "/" + x.Now + "/" + x.Days));
            if (!force && S["lastHash"] as string == hash) return null;

            Size size = Target();
            float W = (float)size.Width, H = (float)size.Height, k = W / 720f;   // everything below is laid out for 720 wide
            CanvasDevice device = Device();
            using (CanvasRenderTarget target = new CanvasRenderTarget(device, W, H, 96))
            {
                using (CanvasDrawingSession ds = target.CreateDrawingSession())
                {
                    // the background: the photo blurred, or a deep blue with a soft light in the top corner
                    // black, as the phone's own dark theme (a photo only if asked for in the settings)
                    ds.Clear(Colors.Black);
                    if (photo != null)
                    {
                        await DrawPhotoAsync(ds, device, photo, W, H);
                        Shade(ds, W, H);
                    }

                    // on Windows 10 Mobile the clock, the date and the badges sit in the lower part: Cortana and the cards take the upper half
                    float x = 24 * k, width = W - 48 * k, y = H * 0.06f, bottom = H * 0.6f, big140; bool showGreeting;

                    // Cortana's greeting, large and light, just under the clock
                    Fit(device, cards, !string.IsNullOrEmpty(greeting), y, bottom, width, k, out showGreeting, out big140);
                    if (showGreeting)
                    {
                        // Cortana on top, as in her own app: her blue ring in the middle (outer soft, inner strong), the greeting under it
                        float r = 40 * k, cx = W / 2, cy = y + r + 6 * k;
                        ds.DrawCircle(cx, cy, r, Color.FromArgb(150, 0x5A, 0xB4, 0xF5), 13 * k);
                        ds.DrawCircle(cx, cy, r - 12 * k, Color.FromArgb(255, 0x0F, 0x6F, 0xC6), 7 * k);
                        CanvasTextFormat big = new CanvasTextFormat { FontFamily = "Segoe UI Light", FontSize = 38 * k, WordWrapping = CanvasWordWrapping.NoWrap, HorizontalAlignment = CanvasHorizontalAlignment.Center };
                        ds.DrawText(greeting, new Rect(0, cy + r + 12 * k, W, 60 * k), Color.FromArgb(255, 0x5A, 0xB4, 0xF5), big);
                        y = cy + r + 86 * k;
                    }

                    CanvasTextFormat titleFmt = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 17 * k, FontWeight = Windows.UI.Text.FontWeights.SemiBold, WordWrapping = CanvasWordWrapping.NoWrap };
                    CanvasTextFormat firstFmt = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 24 * k, WordWrapping = CanvasWordWrapping.Wrap };
                    CanvasTextFormat restFmt = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 20 * k, WordWrapping = CanvasWordWrapping.Wrap };
                    CanvasTextFormat iconFmt = new CanvasTextFormat { FontFamily = "Segoe MDL2 Assets", FontSize = 26 * k, HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center };
                    CanvasTextFormat letterFmt = new CanvasTextFormat { FontFamily = "Segoe UI Black", FontSize = 26 * k, HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center };

                    float tile = 58 * k, gap = 16 * k, textX = x + tile + gap, textW = width - tile - gap - 18 * k;
                    foreach (Card card in cards)
                    {
                        if (card.Now != null)
                        {
                            float wh = WeatherHeight(card, k);
                            if (y + wh > bottom) continue;
                            try { DrawWeather(ds, device, card, x, y, width, k, true); }
                            catch (Exception ex)
                            {
                                // colour emoji refused by this phone's text engine: the same card with plain glyphs
                                LastError = "tempo a cores: " + ex.HResult.ToString("X");
                                ds.FillRectangle(x, y, width, wh, Colors.Black);
                                DrawWeather(ds, device, card, x, y, width, k, false);
                            }
                            y += wh + 12 * k;
                            continue;
                        }
                        // a compact card: a small header (the app's round mark, its name, how many) and one row per message
                        // drawn 40% larger when there is room: the lines read at the size of the phone's own date under the clock
                        float kc = k * big140;
                        float h = CardHeight(device, card, width, kc);
                        if (y + h > bottom) continue;
                        DrawCard(ds, device, card, x, y, width, h, kc);
                        y += h + 10 * k;
                    }
                }
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync("painel" + (DateTime.UtcNow.Minute % 2) + ".jpg", CreationCollisionOption.ReplaceExisting);
                using (Windows.Storage.Streams.IRandomAccessStream s = await file.OpenAsync(FileAccessMode.ReadWrite))
                    await target.SaveAsync(s, CanvasBitmapFileFormat.Jpeg, 0.9f);
                Drawn = hash;   // kept only when the system took the picture: a refused one is tried again
                S["lastAt"] = DateTimeOffset.Now.ToString("HH:mm");
                return file;
            }
        }

        // ---- the full weather card, as in Cortana's app: the temperature large with its icon, the condition, her word, five days ----

        // laid out as Cortana's own weather card: her word large in blue, "perto de ti", the icon and the temperature big, then the days
        // ---- the compact cards: messages, agenda, club ----
        // Each row is "who: what" (a message) or a sentence. A message gets two short lines, the name bright and the words grey, each cut
        // with "…" at the card's edge; a sentence gets up to two lines. Nothing stretches across the screen in long small print.

        /// <summary>
        /// Makes the cards fit in the upper part: first everything, then without the days of the weather, then one row in each card, then
        /// smaller, without the greeting, and at last each message on one line. The first that fits is used, so a card is not left out
        /// because the one before it was large.
        /// </summary>
        private static void Fit(CanvasDevice device, List<Card> cards, bool greeting, float top, float bottom, float width, float k, out bool showGreeting, out float scale)
        {
            showGreeting = greeting; scale = 1.4f; string who, what;
            for (int step = 0; step <= 12; step++)
            {
                if (step == 1) foreach (Card c in cards) c.Days = null;
                if (step == 2) foreach (Card c in cards.Where(q => q.Now == null && q.Lines.Count > 1)) c.Lines = new List<string> { c.Accent == Blue ? string.Join(", ", c.Lines) : IsMessage(c.Lines[0], out who, out what) ? c.Lines[0] : string.Join(" · ", c.Lines) };
                if (step == 3) scale = 1.2f;
                if (step == 4) showGreeting = false;
                if (step == 5) foreach (Card c in cards) c.Short = true;
                if (step == 6) scale = 0.95f;
                if (step > 6) scale *= 0.93f;   // a short screen with everything on
                float y = top + (showGreeting ? 172 * k : 0), end = y;
                foreach (Card c in cards)
                {
                    end = y + (c.Now != null ? WeatherHeight(c, k) : CardHeight(device, c, width, k * scale));
                    y = end + (c.Now != null ? 12 : 10) * k;
                }
                if (end <= bottom - 1) return;   // the same sums as the drawing, and one pixel for the rounding
            }
        }

        private const float HeadH = 40, RowMsg = 58, RowLine = 34;

        private static bool IsMessage(string line, out string who, out string what)
        {
            int at = line.IndexOf(": ", StringComparison.Ordinal);
            who = at > 0 && at < 40 ? line.Substring(0, at) : null;
            what = who != null ? line.Substring(at + 2) : line;
            return who != null;
        }

        private static int SentenceLines(CanvasDevice device, string text, float w, float k)
        {
            using (CanvasTextLayout l = new CanvasTextLayout(device, text, new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 22 * k, WordWrapping = CanvasWordWrapping.Wrap }, w, 1000))
                return Math.Min(2, Math.Max(1, l.LineCount));
        }

        private static float CardHeight(CanvasDevice device, Card card, float width, float k)
        {
            float h = HeadH * k + 6 * k, textW = width - 32 * k;
            foreach (string line in card.Lines)
            {
                string who, what;
                h += card.Short ? RowLine * k : IsMessage(line, out who, out what) ? RowMsg * k : SentenceLines(device, line, textW, k) * RowLine * k;
            }
            return h + 10 * k;
        }

        private static void DrawCard(CanvasDrawingSession ds, CanvasDevice device, Card card, float x, float y, float width, float h, float k)
        {
            Color accent = card.Accent == Navy ? Color.FromArgb(255, 0x8F, 0xB0, 0xFF) : card.Accent;
            ds.FillRectangle(x, y, width, h, Color.FromArgb(255, 0x1A, 0x1A, 0x1C));
            ds.FillRectangle(x, y, 4 * k, h, card.Accent);   // the app's colour as a line on the left, as the settings cards

            // header: the round mark with the icon, the name in capitals, the count on the right
            float pad = 16 * k, cy = y + HeadH * k / 2 + 4 * k, r = 14 * k;
            ds.FillCircle(x + pad + r, cy, r, card.Accent);
            CanvasTextFormat mark = new CanvasTextFormat { FontFamily = card.GlyphIsText ? "Segoe UI Black" : "Segoe MDL2 Assets", FontSize = 15 * k, HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center };
            ds.DrawText(card.Glyph ?? string.Empty, new Rect(x + pad, cy - r, 2 * r, 2 * r), Colors.White, mark);
            string title = card.Title ?? string.Empty, count = null;
            int sp = title.LastIndexOf("  ", StringComparison.Ordinal);
            if (sp > 0) { count = title.Substring(sp).Trim(); title = title.Substring(0, sp); }
            CanvasTextFormat head = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 17 * k, FontWeight = Windows.UI.Text.FontWeights.SemiBold, WordWrapping = CanvasWordWrapping.NoWrap, VerticalAlignment = CanvasVerticalAlignment.Center };
            ds.DrawText(title.ToUpperInvariant(), new Rect(x + pad + 2 * r + 12 * k, cy - 14 * k, width - 160 * k, 28 * k), accent, head);
            if (!string.IsNullOrEmpty(count))
            {
                CanvasTextFormat num = new CanvasTextFormat { FontFamily = "Segoe UI Light", FontSize = 30 * k, HorizontalAlignment = CanvasHorizontalAlignment.Right, VerticalAlignment = CanvasVerticalAlignment.Center, WordWrapping = CanvasWordWrapping.NoWrap };
                ds.DrawText(count, new Rect(x + width - 120 * k, cy - 20 * k, 104 * k, 40 * k), Colors.White, num);
            }

            // the rows
            float tx = x + pad, tw = width - 32 * k, ry = y + HeadH * k + 6 * k;
            CanvasTextFormat name = new CanvasTextFormat { Options = CanvasDrawTextOptions.Clip, FontFamily = "Segoe UI", FontSize = 22 * k, FontWeight = Windows.UI.Text.FontWeights.SemiBold, WordWrapping = CanvasWordWrapping.NoWrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Character };
            CanvasTextFormat words = new CanvasTextFormat { Options = CanvasDrawTextOptions.Clip, FontFamily = "Segoe UI", FontSize = 20 * k, WordWrapping = CanvasWordWrapping.NoWrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Character };
            CanvasTextFormat sentence = new CanvasTextFormat { Options = CanvasDrawTextOptions.Clip, FontFamily = "Segoe UI", FontSize = 22 * k, WordWrapping = CanvasWordWrapping.Wrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Word };
            Color grey = Color.FromArgb(255, 0xB4, 0xB8, 0xC2);
            foreach (string line in card.Lines)
            {
                string who, what;
                if (!card.Short && IsMessage(line, out who, out what))
                {
                    ds.DrawText(who, new Rect(tx, ry, tw, 30 * k), Colors.White, name);
                    ds.DrawText(what, new Rect(tx, ry + 28 * k, tw, 28 * k), grey, words);
                    ry += RowMsg * k;
                }
                else
                {
                    int n = card.Short ? 1 : SentenceLines(device, line, tw, k);
                    ds.DrawText(line, new Rect(tx, ry, tw, n * RowLine * k), Colors.White, sentence);
                    ry += n * RowLine * k;
                }
            }
        }
        private static float WeatherHeight(Card card, float k) { return (string.IsNullOrEmpty(card.Days) ? 200 : 392) * k; }

        public static string LastError = string.Empty;
        public static bool NoAura;
        public static string Drawn;
        public static void Taken() { S["lastHash"] = Drawn; }
        public static List<string> TileLines = new List<string>();

        private static void DrawWeather(CanvasDrawingSession ds, CanvasDevice device, Card card, float x, float y, float width, float k, bool inColour)
        {
            string[] now = card.Now.Split('|');
            Func<int, string> at = i => i < now.Length ? now[i] : string.Empty;
            float h = WeatherHeight(card, k), pad = 22 * k;
            Color grey = Color.FromArgb(255, 0xC8, 0xCC, 0xD6), blue = Color.FromArgb(255, 0x5A, 0xB4, 0xF5);
            ds.FillRectangle(x, y, width, h, Color.FromArgb(255, 0x26, 0x26, 0x28));
            CanvasDrawTextOptions colour = inColour ? CanvasDrawTextOptions.EnableColorFont : CanvasDrawTextOptions.Default;

            // her word, then where
            CanvasTextFormat word = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 31 * k, WordWrapping = CanvasWordWrapping.NoWrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Character };
            CanvasTextFormat where = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 21 * k, WordWrapping = CanvasWordWrapping.NoWrap };
            ds.DrawText(card.Lines.Count > 0 ? card.Lines[0] : string.Empty, new Rect(x + pad, y + 14 * k, width - 2 * pad, 44 * k), blue, word);
            ds.DrawText(T("perto de ti", "near you"), new Rect(x + pad, y + 56 * k, width - 2 * pad, 30 * k), grey, where);

            // now: the icon, the temperature very large and light, the condition and range beside it
            CanvasTextFormat icon = new CanvasTextFormat { FontFamily = "Segoe UI Emoji", FontSize = 62 * k, Options = colour };
            CanvasTextFormat temp = new CanvasTextFormat { FontFamily = "Segoe UI Light", FontSize = 96 * k, WordWrapping = CanvasWordWrapping.NoWrap };
            CanvasTextFormat cond = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 26 * k, WordWrapping = CanvasWordWrapping.NoWrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Character };
            CanvasTextFormat rain = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 23 * k, WordWrapping = CanvasWordWrapping.NoWrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Character };
            ds.DrawText(at(1), x + pad, y + 96 * k, Colors.White, icon);
            ds.DrawText(at(0) + "°", x + 112 * k, y + 70 * k, Colors.White, temp);
            float right = x + 300 * k, rw = width - 300 * k - pad;
            ds.DrawText(at(2) + " · " + at(3) + "°/" + at(4) + "°", new Rect(right, y + 108 * k, rw, 36 * k), Colors.White, cond);
            string r = at(5);
            ds.DrawText(r.Length > 0 && r != "0" ? string.Format(T("{0}% de chuva", "{0}% rain"), r) : T("sem chuva prevista", "no rain expected"), new Rect(right, y + 144 * k, rw, 32 * k), grey, rain);

            // the next five days, each in its own tile
            if (string.IsNullOrEmpty(card.Days)) return;
            string[] days = card.Days.Split(';');
            int n = Math.Min(5, days.Length);
            float gap = 8 * k, bw = (width - 2 * pad - gap * (n - 1)) / n, by = y + 204 * k, bh = 170 * k;
            CanvasTextFormat dayName = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 23 * k, HorizontalAlignment = CanvasHorizontalAlignment.Center, WordWrapping = CanvasWordWrapping.NoWrap };
            CanvasTextFormat dayIcon = new CanvasTextFormat { FontFamily = "Segoe UI Emoji", FontSize = 36 * k, HorizontalAlignment = CanvasHorizontalAlignment.Center, Options = colour };
            CanvasTextFormat dayNum = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 26 * k, HorizontalAlignment = CanvasHorizontalAlignment.Center };
            for (int i = 0; i < n; i++)
            {
                string[] d = days[i].Split('|');
                Func<int, string> dd = j => j < d.Length ? d[j] : string.Empty;
                float bx = x + pad + i * (bw + gap);
                ds.FillRectangle(bx, by, bw, bh, Color.FromArgb(255, 0x3A, 0x3A, 0x3E));
                ds.DrawText(dd(0), new Rect(bx, by + 10 * k, bw, 32 * k), Colors.White, dayName);
                ds.DrawText(dd(1), new Rect(bx, by + 44 * k, bw, 48 * k), Colors.White, dayIcon);
                ds.DrawText(dd(2) + "°", new Rect(bx, by + 94 * k, bw, 34 * k), Colors.White, dayNum);
                ds.DrawText(dd(3) + "°", new Rect(bx, by + 128 * k, bw, 34 * k), grey, dayNum);
            }
        }
        // darker towards the bottom, so the clock reads over any photo
        private static void Shade(CanvasDrawingSession ds, float W, float H)
        {
            Microsoft.Graphics.Canvas.Brushes.CanvasLinearGradientBrush shade = new Microsoft.Graphics.Canvas.Brushes.CanvasLinearGradientBrush(ds, Color.FromArgb(90, 0, 0, 0), Color.FromArgb(200, 0, 0, 0)) { StartPoint = new System.Numerics.Vector2(0, H * 0.3f), EndPoint = new System.Numerics.Vector2(0, H) };
            ds.FillRectangle(0, 0, W, H, shade);
        }

        // the photo fills the screen, blurred the cheap way: drawn at 1/8 and stretched back up (one small surface, not three big ones)
        private static async Task DrawPhotoAsync(CanvasDrawingSession ds, CanvasDevice device, StorageFile photo, float W, float H)
        {
            try
            {
                using (Windows.Storage.Streams.IRandomAccessStream s = await photo.OpenReadAsync())
                using (CanvasBitmap bmp = await CanvasBitmap.LoadAsync(device, s))
                using (CanvasRenderTarget small = new CanvasRenderTarget(device, W / 8, H / 8, 96))
                {
                    double ratio = Math.Max(W / bmp.Size.Width, H / bmp.Size.Height);
                    double sw = W / ratio, sh = H / ratio;
                    Rect source = new Rect((bmp.Size.Width - sw) / 2, (bmp.Size.Height - sh) / 2, sw, sh);
                    using (CanvasDrawingSession sd = small.CreateDrawingSession()) sd.DrawImage(bmp, new Rect(0, 0, W / 8, H / 8), source, 1, CanvasImageInterpolation.Linear);
                    ds.DrawImage(small, new Rect(0, 0, W, H), new Rect(0, 0, W / 8, H / 8), 1, CanvasImageInterpolation.HighQualityCubic);
                }
            }
            catch (Exception) { }
        }
    }
}

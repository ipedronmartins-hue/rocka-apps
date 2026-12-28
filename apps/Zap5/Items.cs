using System;
using System.ComponentModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Zap.Host.Models;

namespace Zap
{
    // a conversation in the list
    public sealed class ChatRow : IKeyed
    {
        public string Jid { get; set; }
        public string Name { get; set; }
        public string Preview { get; set; }
        public string Time { get; set; }
        public bool Pinned { get; set; }
        public bool Archived { get; set; }
        public bool IsGroup { get; set; }
        public int Unread { get; set; }
        /// <summary>When the last message came (0 on the kept list): the faces of a group are worked out again when it moves.</summary>
        public long At { get; set; }
        public string Key { get; set; }
        /// <summary>The photo's address for the shared PersonRow (null: the initial shows); the pin goes as "📌 " before the line.</summary>
        public string PhotoUrl { get; set; }
        /// <summary>The whole picture, for the large tiles; the thumbnail until it has arrived.</summary>
        public string LargeUrl { get; set; }
        public string Line { get { return (Pinned ? "📌 " : string.Empty) + Preview; } }
    }

    // a message, or the day line between messages
    public sealed class Bubble : IKeyed, INotifyPropertyChanged
    {
        private ImageSource _image;
        private string _note;

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        public ZapMessage Source { get; set; }
        public string Key { get; set; }
        public bool IsDay { get; set; }
        public string DayText { get; set; }
        public bool Mine { get; set; }
        public string Sender { get; set; }
        public Brush SenderBrush { get; set; }
        public string Text { get; set; }
        public string Time { get; set; }
        public string Ticks { get; set; }
        public bool Read { get; set; }
        public bool Failed { get; set; }
        public string QuoteWho { get; set; }
        public string QuoteText { get; set; }
        public string Reactions { get; set; }
        public double TextSize { get; set; }

        /// <summary>First and last message of a run from the same person (minutes apart, same day): the tail, the name and the wider gap
        /// go only at the edges of a run, as in Windows Phone's Messaging. Both true until the page works the runs out.</summary>
        public bool RunStart { get; private set; } = true;
        public bool RunEnd { get; private set; } = true;

        /// <summary>A short message made only of emoji: shown large, without a bubble.</summary>
        public bool Jumbo { get; set; }

        /// <summary>Shown without a bubble: large emoji and stickers.</summary>
        public bool Bare { get { return Jumbo || (Kind == "sticker" && string.IsNullOrEmpty(QuoteText)); } }

        public void SetRun(bool start, bool end)
        {
            RunStart = start;
            RunEnd = end;
            Key = Key + "|" + (start ? "s" : "-") + (end ? "e" : "-");
        }

        /// <summary>What the bubble holds beside its text: "image", "video", "sticker", "voice", "document", "place", "people" or null.</summary>
        public string Kind { get; set; }
        /// <summary>Deleted: said in the soft colour, slanted.</summary>
        public bool Quiet { get; set; }
        /// <summary>How long a film or a voice note is ("0:12").</summary>
        public string Length { get; set; }
        /// <summary>The tile of a document, a place or a contact: what is written in it, and the two lines beside it.</summary>
        public string CardMark { get; set; }
        public string CardTitle { get; set; }
        public string CardLine { get; set; }
        public double PictureWidth { get; private set; }
        public double PictureHeight { get; private set; }

        /// <summary>The picture of the message, set once decoded.</summary>
        public ImageSource Image
        {
            get { return _image; }
            set { _image = value; Changed("Image"); Changed("PictureGlyphVisibility"); }
        }

        public bool HasPicture { get { return Kind == "image" || Kind == "video" || Kind == "sticker" || (Kind == "place" && HasThumb); } }
        /// <summary>The time goes over the picture, for want of any text under it.</summary>
        public bool FootOver { get { return (Kind == "image" || Kind == "video" || Kind == "sticker") && string.IsNullOrEmpty(Text) && string.IsNullOrEmpty(_note); } }

        /// <summary>The size a picture is shown at, from the one the message says it has: known before the file is.</summary>
        public void Measure(int width, int height)
        {
            if (Kind == "sticker") { PictureWidth = PictureHeight = 150; return; }
            if (Kind == "place") { PictureWidth = 250; PictureHeight = 120; return; }
            double shape = width > 0 && height > 0 ? (double)height / width : 0.75;
            PictureWidth = 250;
            PictureHeight = Math.Round(Math.Max(110, Math.Min(310, 250 * shape)));
            if (shape > 1.24) PictureWidth = Math.Round(Math.Max(190, 310 / shape));
        }

        // ---- a voice note ----

        private const int Bars = 40;
        private bool _playing;
        private double _played;

        public bool Playing { get { return _playing; } set { _playing = value; if (!value) _played = 0; Changed("PlayGlyph"); Changed("WavePlayed"); } }
        /// <summary>How much of it was heard, 0 to 1.</summary>
        public double Played { get { return _played; } set { int was = (int)(_played * Bars); _played = value; if ((int)(value * Bars) != was) Changed("WavePlayed"); } }
        public string PlayGlyph { get { return _playing ? "\uE71A" : "\uE768"; } }
        // made anew each time: a geometry belongs to one element only
        public Geometry Wave { get { return Kind == "voice" ? Draw(Bars) : null; } }
        public Geometry WavePlayed { get { return Kind == "voice" && _playing ? Draw((int)Math.Ceiling(_played * Bars)) : null; } }

        private Geometry Draw(int bars)
        {
            byte[] loud = null;
            try { if (Source != null && Source.Media != null && !string.IsNullOrEmpty(Source.Media.Wave)) loud = Convert.FromBase64String(Source.Media.Wave); }
            catch (FormatException) { }
            PathGeometry all = new PathGeometry();
            for (int i = 0; i < bars && i < Bars; i++)
            {
                double v = loud == null || loud.Length == 0 ? 0 : Math.Min(100, (int)loud[i * loud.Length / Bars]) / 100.0, half = 1.5 + 12 * v, x = 1.5 + i * 4.5;
                PathFigure bar = new PathFigure { StartPoint = new Windows.Foundation.Point(x, 14 - half) };
                bar.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(x, 14 + half) });
                all.Figures.Add(bar);
            }
            return all;
        }

        /// <summary>What is happening to the attachment ("a descarregar..."), under the file line.</summary>
        public string Note
        {
            get { return _note; }
            set { _note = value; Changed("Note"); Changed("NoteVisibility"); Changed("NoteBrush"); }
        }

        public bool HasThumb { get { return Thumb != null; } }
        /// <summary>The small picture that came inside the message, base64.</summary>
        public string Thumb { get { string t = Source == null || Source.Deleted ? null : Source.Media != null ? Source.Media.Thumb : Source.Place != null ? Source.Place.Thumb : null; return string.IsNullOrEmpty(t) ? null : t; } }

        public Visibility DayVisibility { get { return IsDay ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility BubbleVisibility { get { return IsDay ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility SenderVisibility { get { return string.IsNullOrEmpty(Sender) || !RunStart ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility TopTailVisibility { get { return !IsDay && !Mine && RunStart && !Bare ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility BottomTailVisibility { get { return !IsDay && Mine && RunEnd && !Bare ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility QuoteVisibility { get { return string.IsNullOrEmpty(QuoteText) ? Visibility.Collapsed : Visibility.Visible; } }
        private static Visibility When(bool yes) { return yes ? Visibility.Visible : Visibility.Collapsed; }
        public Visibility PictureVisibility { get { return When(HasPicture); } }
        public Visibility PictureGlyphVisibility { get { return When(_image == null); } }
        public Visibility FilmVisibility { get { return When(Kind == "video"); } }
        public Visibility VoiceVisibility { get { return When(Kind == "voice"); } }
        public Visibility CardVisibility { get { return When(Kind == "document" || Kind == "place" || Kind == "people"); } }
        public Visibility TicksVisibility { get { return When(!string.IsNullOrEmpty(Ticks)); } }
        public string PictureGlyph { get { return Kind == "sticker" ? "\uE76E" : Kind == "place" ? "\uE707" : Kind == "video" ? string.Empty : "\uEB9F"; } }
        public Stretch PictureStretch { get { return Kind == "sticker" ? Stretch.Uniform : Stretch.UniformToFill; } }
        public Thickness PictureMargin { get { return new Thickness(Kind == "sticker" ? 0 : 3); } }
        public Brush PictureFill { get { return Kind == "sticker" ? Ui.Clear : Ui.Shade; } }
        public Brush TileFill { get { return Mine ? Ui.TileMine : Ui.GreenDark; } }
        public Brush WaveBrush { get { return Mine ? Ui.WaveMine : Ui.WaveOther; } }
        public Brush LinkBrush { get { return Mine ? Ui.LinkMine : Ui.LinkOther; } }
        public FontFamily CardFont { get { return CardMark != null && CardMark.Length == 1 && CardMark[0] >= '\uE000' ? _icons : _words; } }
        public double CardMarkSize { get { return CardMark != null && CardMark.Length > 2 ? 12 : 18; } }
        private static readonly FontFamily _icons = new FontFamily("Segoe MDL2 Assets"), _words = new FontFamily("Segoe UI");
        /// <summary>Words under a picture are as wide as it is.</summary>
        public double TextMax { get { return HasPicture ? PictureWidth - 16 : double.PositiveInfinity; } }
        public Brush FootFill { get { return FootOver ? Ui.Veil : Ui.Clear; } }
        public Brush FootInk { get { return FootOver ? Ui.White : Faint; } }
        public Thickness FootMargin { get { return FootOver && Kind != "sticker" ? new Thickness(0, 0, 8, 8) : new Thickness(0, 0, 6, 5); } }
        public Brush NoteBrush { get { return Failed ? Ui.RedMine : Faint; } }
        /// <summary>The line between what was read and what is new.</summary>
        public bool IsNews { get; set; }
        public Brush DayFill { get { return IsNews ? Ui.GreenDark : Ui.OtherFill; } }
        public Brush DayInk { get { return IsNews ? Ui.White : Ui.Faint; } }
        public Visibility ReactionsVisibility { get { return string.IsNullOrEmpty(Reactions) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility NoteVisibility { get { return string.IsNullOrEmpty(_note) ? Visibility.Collapsed : Visibility.Visible; } }

        public HorizontalAlignment Side { get { return Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left; } }
        // square bubbles with a tail, as the phone's own Messaging (26/12/2026)
        public CornerRadius Corners { get { return new CornerRadius(0); } }
        // 1 px inside a run, 8 px between runs; the side away from the speaker keeps 56 px free
        public Thickness Gap
        {
            get
            {
                if (IsDay) return new Thickness(0);
                double top = RunStart ? 8 : 1, bottom = RunEnd ? 1 : 0;
                return Mine ? new Thickness(48, top, 0, bottom) : new Thickness(0, top, 48, bottom);
            }
        }
        public Brush Fill { get { return Bare ? Ui.Clear : Mine ? Ui.MineFill : Ui.OtherFill; } }
        /// <summary>The line on the left of a quoted message: the quoted person's colour in groups, the app's green otherwise.</summary>
        public Brush QuoteBar { get { return Mine ? Ui.MineFaint : (SenderBrush ?? Ui.GreenDark); } }
        public Brush Ink { get { return Mine && !Jumbo ? Ui.MineInk : Ui.Ink; } }
        public Brush Faint { get { return Mine && !Bare ? Ui.MineFaint : Ui.Faint; } }
        public Brush TicksBrush { get { return Failed ? Ui.RedMine : (Read ? Ui.TickBlue : FootInk); } }
        public Brush QuoteFill { get { return Ui.Shade; } }

        public static Bubble Day(DateTime day)
        {
            string text = Ui.Day(day);
            return new Bubble { IsDay = true, DayText = text, Key = "day|" + text };
        }

        public static Bubble News()
        {
            return new Bubble { IsDay = true, IsNews = true, DayText = Rocka.Lang.L("mensagens novas"), Key = "news" };
        }

        public static Bubble From(ZapMessage m, string sender, Brush senderBrush, string quoteWho, int textSize)
        {
            ZapMedia media = m.Deleted ? null : m.Media;
            Zap.Host.ZapClient client = AppCore.Client;
            Bubble b = new Bubble { Source = m, Mine = m.FromMe, Sender = sender, SenderBrush = senderBrush, QuoteWho = quoteWho, Read = m.Status == "lida", Failed = m.Status == "falhou" };
            string text = m.Text;
            if (m.Deleted) { text = Rocka.Lang.L("mensagem apagada"); b.Quiet = true; }
            else if (media != null)
            {
                text = media.Caption;
                b.Kind = media.Kind == "audio" ? "voice" : media.Kind;
                b.Length = Ui.Length(media.Seconds);
                if (b.Kind != "image" && b.Kind != "video" && b.Kind != "sticker" && b.Kind != "voice")
                {
                    b.Kind = "document";
                    string name = string.IsNullOrEmpty(media.FileName) ? Rocka.Lang.L("documento") : media.FileName;
                    int dot = name.LastIndexOf('.');
                    string ext = dot > 0 ? name.Substring(dot + 1).ToUpperInvariant() : string.Empty;
                    b.CardMark = ext.Length > 0 && ext.Length <= 4 ? ext : "\uE8A5";
                    b.CardTitle = name;
                    b.CardLine = Ui.Size(media.Length);
                }
                b.Measure(media.Width, media.Height);
            }
            else if (m.Place != null)
            {
                b.Kind = "place";
                b.CardMark = "\uE707";
                b.CardTitle = !string.IsNullOrWhiteSpace(m.Place.Name) ? m.Place.Name : Rocka.Lang.L(m.Place.Live ? "localização em direto" : "localização");
                b.CardLine = !string.IsNullOrWhiteSpace(m.Place.Address) ? m.Place.Address : Rocka.Lang.L("toca para ver no mapa");
                b.Measure(0, 0);
                text = null;
            }
            else if (m.People != null && m.People.Count > 0)
            {
                b.Kind = "people";
                ZapPerson first = m.People[0];
                b.CardMark = m.People.Count > 1 ? "\uE716" : Ui.Initials(first.Name);
                b.CardTitle = m.People.Count > 1 ? string.Join(", ", System.Linq.Enumerable.Select(m.People, p => p.Name ?? string.Empty)) : first.Name;
                b.CardLine = m.People.Count > 1 ? string.Format(Rocka.Lang.L("{0} contactos"), m.People.Count) : first.Phones != null && first.Phones.Count > 0 ? first.Phones[0] : Rocka.Lang.L("contacto");
                text = null;
            }
            else if (text != null && text.StartsWith("[", StringComparison.Ordinal)) text = Ui.Brief(text);   // from before this version, or a kind the app does not draw

            if (m.FromMe) b.Ticks = b.Failed ? "!" : m.Status == "enviando" ? "\u2026" : m.Status == "entregue" || m.Status == "lida" ? "\u2713\u2713" : "\u2713";
            if (b.Failed) b._note = Rocka.Lang.L("não enviada · toca para repetir");

            b.Jumbo = b.Kind == null && !m.Deleted && string.IsNullOrEmpty(m.QuotedId) && Ui.IsEmojiOnly(text, 3);
            b.TextSize = b.Jumbo ? Math.Max(textSize * 5 / 2, 40) : textSize;
            b.Text = client != null && !m.Deleted ? client.Readable(text, Rocka.Lang.L("tu"), Rico.Open, Rico.Close) : text;
            b.QuoteText = string.IsNullOrEmpty(m.QuotedId) || m.Deleted ? null : string.IsNullOrEmpty(m.QuotedText) ? Rocka.Lang.L("mensagem") : Ui.Brief(m.QuotedText);
            b.Reactions = m.Deleted ? null : m.ReactionSummary();
            b.Time = (m.Edited && !m.Deleted ? Rocka.Lang.L("editada") + "  " : string.Empty) + Ui.Clock(m.Timestamp);
            // the names too: one that becomes known later is put in
            b.Key = m.Id + "|" + m.Status + "|" + m.Reactions + "|" + (m.Edited || m.Deleted || m.Poll != null || (b.Text != null && b.Text.IndexOf('@') >= 0) ? b.Text : string.Empty) + "|" + sender + "|" + quoteWho + "|" + textSize;
            return b;
        }
    }
}

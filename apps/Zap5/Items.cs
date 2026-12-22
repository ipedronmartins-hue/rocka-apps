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

        public void SetRun(bool start, bool end)
        {
            RunStart = start;
            RunEnd = end;
            Key = Key + "|" + (start ? "s" : "-") + (end ? "e" : "-");
        }

        /// <summary>An attachment that is not shown as a picture: the glyph and the line that describe it.</summary>
        public string FileGlyph { get; set; }
        public string FileLine { get; set; }

        /// <summary>The picture of the message (its thumbnail), set once decoded.</summary>
        public ImageSource Image
        {
            get { return _image; }
            set { _image = value; Changed("Image"); Changed("ImageVisibility"); }
        }

        /// <summary>What is happening to the attachment ("a descarregar..."), under the file line.</summary>
        public string Note
        {
            get { return _note; }
            set { _note = value; Changed("Note"); Changed("NoteVisibility"); }
        }

        public bool HasThumb { get { return Source != null && Source.Media != null && !string.IsNullOrEmpty(Source.Media.Thumb); } }

        public Visibility DayVisibility { get { return IsDay ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility BubbleVisibility { get { return IsDay ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility SenderVisibility { get { return string.IsNullOrEmpty(Sender) || !RunStart ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility TopTailVisibility { get { return !IsDay && !Mine && RunStart && !Jumbo ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility BottomTailVisibility { get { return !IsDay && Mine && RunEnd && !Jumbo ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility QuoteVisibility { get { return string.IsNullOrEmpty(QuoteText) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ImageVisibility { get { return _image != null ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility FileVisibility { get { return string.IsNullOrEmpty(FileLine) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility TextVisibility { get { return string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ReactionsVisibility { get { return string.IsNullOrEmpty(Reactions) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility NoteVisibility { get { return string.IsNullOrEmpty(_note) ? Visibility.Collapsed : Visibility.Visible; } }

        public HorizontalAlignment Side { get { return Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left; } }
        // Metro: square bubbles; the tail (a triangle drawn by Rocka.Ui.MessageBubble) says who speaks
        // slightly rounded (decided 14/12/2026); the corner where the tail sits stays square so the tail joins it
        public CornerRadius Corners { get { return new CornerRadius(TopTailVisibility == Visibility.Visible ? 0 : 8, 8, BottomTailVisibility == Visibility.Visible ? 0 : 8, 8); } }
        // 1 px inside a run, 8 px between runs; the side away from the speaker keeps 56 px free
        public Thickness Gap
        {
            get
            {
                if (IsDay) return new Thickness(0);
                double top = RunStart ? 8 : 1, bottom = RunEnd ? 1 : 0;
                return Mine ? new Thickness(56, top, 0, bottom) : new Thickness(0, top, 56, bottom);
            }
        }
        public Brush Fill { get { return Jumbo ? Ui.Clear : Mine ? Ui.MineFill : Ui.OtherFill; } }
        /// <summary>The line on the left of a quoted message: the quoted person's colour in groups, the app's green otherwise.</summary>
        public Brush QuoteBar { get { return Mine ? Ui.MineFaint : (SenderBrush ?? Ui.GreenDark); } }
        public Brush Ink { get { return Mine ? Ui.MineInk : Ui.Ink; } }
        public Brush Faint { get { return Mine ? Ui.MineFaint : Ui.Faint; } }
        public Brush TicksBrush { get { return Failed ? Ui.Red : (Mine ? (Read ? Ui.TickBlue : Ui.MineFaint) : Ui.Faint); } }
        public Brush QuoteFill { get { return new SolidColorBrush(Windows.UI.Color.FromArgb(40, 0, 0, 0)); } }
        public double TimeSize { get { return 11; } }

        public static Bubble Day(DateTime day)
        {
            string text = Ui.Day(day);
            return new Bubble { IsDay = true, DayText = text, Key = "day|" + text };
        }

        public static Bubble From(ZapMessage m, string sender, Brush senderBrush, string quoteWho, int textSize)
        {
            ZapMedia media = m.Media;
            string text = m.Text, glyph = null, line = null;
            if (m.Deleted)
            {
                text = "mensagem apagada";
                media = null;
            }
            else if (media != null)
            {
                text = media.Caption;
                bool picture = !string.IsNullOrEmpty(media.Thumb) && (media.Kind == "image" || media.Kind == "video");
                if (media.Kind == "audio") { glyph = ""; line = (media.MediaType == "ptt" ? "mensagem de voz" : "áudio") + Tail(media); }
                else if (media.Kind == "video") { glyph = ""; line = "vídeo" + Tail(media); }
                else if (media.Kind == "document") { glyph = ""; line = (string.IsNullOrEmpty(media.FileName) ? "documento" : media.FileName) + Tail(media); }
                else if (!picture) { glyph = ""; line = "foto" + Tail(media); }
            }

            // a sticker comes from the library as "[sticker]" (its WebP picture can't be drawn on this phone): said in words
            if (media == null && !m.Deleted && text != null && text.Trim() == "[sticker]") { text = null; glyph = ""; line = Rocka.Lang.L("autocolante"); }

            string ticks = string.Empty;
            if (m.FromMe)
            {
                if (m.Status == "falhou") ticks = "não enviada · toca para repetir";
                else if (m.Status == "enviando") ticks = "…";
                else if (m.Status == "entregue" || m.Status == "lida") ticks = "✓✓";
                else ticks = "✓";
            }

            bool jumbo = media == null && !m.Deleted && string.IsNullOrEmpty(m.QuotedId) && Ui.IsEmojiOnly(text, 3);
            if (jumbo) textSize = Math.Max(textSize * 5 / 2, 40);

            return new Bubble
            {
                Source = m,
                Jumbo = jumbo,
                Mine = m.FromMe,
                Sender = sender,
                SenderBrush = senderBrush,
                Text = text,
                FileGlyph = glyph,
                FileLine = line,
                TextSize = textSize,
                QuoteWho = quoteWho,
                QuoteText = string.IsNullOrEmpty(m.QuotedId) || m.Deleted ? null : (string.IsNullOrEmpty(m.QuotedText) ? "mensagem" : m.QuotedText),
                Reactions = m.Deleted ? null : m.ReactionSummary(),
                Time = (m.Edited && !m.Deleted ? "editada  " : string.Empty) + Ui.Clock(m.Timestamp),
                Ticks = ticks,
                Read = m.Status == "lida",
                Failed = m.Status == "falhou",
                Key = m.Id + "|" + m.Status + "|" + m.Reactions + "|" + (m.Edited || m.Deleted ? text : string.Empty) + "|" + textSize
            };
        }

        private static string Tail(ZapMedia media)
        {
            string size = Ui.Size(media.Length);
            return size.Length == 0 ? string.Empty : "  ·  " + size;
        }
    }
}

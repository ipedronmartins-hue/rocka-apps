using System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Zap.Host.Models;

namespace Zap
{
    internal static class TimeFormat
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static DateTime FromUnix(long seconds)
        {
            return Epoch.AddSeconds(seconds).ToLocalTime();
        }

        /// <summary>Hoje: hora. Outro dia: dia e mes.</summary>
        public static string Short(long seconds)
        {
            if (seconds <= 0) return string.Empty;
            DateTime t = FromUnix(seconds);
            return t.Date == DateTime.Today
                ? t.ToString("HH:mm")
                : t.ToString("d MMM", new System.Globalization.CultureInfo("pt-PT"));
        }
    }

    // Bloco colorido com as iniciais (o numero da cor e estavel por conversa e vem do ChatStore).
    internal static class Avatar
    {
        private static readonly uint[] Palette =
        {
            0xE53935, 0x1E88E5, 0x43A047, 0xFB8C00, 0x8E24AA, 0x00ACC1, 0xD81B60, 0x6D4C41, 0x3949AB, 0x7CB342,
            0xF4511E, 0x00897B, 0x5E35B1, 0x039BE5, 0xFFA000, 0xAD1457, 0x546E7A, 0x9E9D24, 0x00695C, 0xC62828
        };

        private static Brush[] _brushes;

        // so na thread da UI (os pinceis sao objetos XAML); chamada pelo binding
        public static Brush BrushFor(int slot)
        {
            if (_brushes == null) _brushes = new Brush[Palette.Length];
            int i = (int)((uint)slot % (uint)Palette.Length);
            if (_brushes[i] == null)
            {
                uint c = Palette[i];
                _brushes[i] = new SolidColorBrush(Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c));
            }
            return _brushes[i];
        }

        public static string Initials(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            string result = string.Empty;
            foreach (string word in name.Split(new[] { ' ', '\t', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (char ch in word)
                {
                    if (char.IsLetter(ch))
                    {
                        result += char.ToUpperInvariant(ch);
                        break;
                    }
                }
                if (result.Length == 2) break;
            }
            return result.Length == 0 ? "#" : result;
        }
    }

    // Uma linha da lista de conversas.
    public sealed class ChatItem
    {
        public string Jid { get; set; }
        public string Name { get; set; }
        public int ColorSlot { get; set; }

        /// <summary>Endereco da foto de perfil guardada (ms-appdata:///...), ou nulo.</summary>
        public string PhotoPath { get; set; }

        public Visibility PhotoVisibility
        {
            get { return string.IsNullOrEmpty(PhotoPath) ? Visibility.Collapsed : Visibility.Visible; }
        }

        public string Initials
        {
            get { return Avatar.Initials(Name); }
        }

        public Brush AvatarBrush
        {
            get { return IsArchiveRow ? Avatar.BrushFor(16) : Avatar.BrushFor(ColorSlot); }
        }

        // one brush per photo file, kept: a list that is rebuilt reuses the picture already decoded, and nothing blinks
        private static readonly System.Collections.Generic.Dictionary<string, Brush> PhotoBrushes = new System.Collections.Generic.Dictionary<string, Brush>();

        // the fill of the round avatar: the stored photo when there is one, else the colour
        public Brush AvatarFill
        {
            get
            {
                if (!string.IsNullOrEmpty(PhotoPath))
                {
                    try
                    {
                        Brush brush;
                        if (!PhotoBrushes.TryGetValue(PhotoPath, out brush))
                        {
                            BitmapImage bmp = new BitmapImage();
                            bmp.DecodePixelWidth = 96;
                            bmp.UriSource = new Uri(PhotoPath);
                            brush = new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill };
                            if (PhotoBrushes.Count > 150) PhotoBrushes.Clear();
                            PhotoBrushes[PhotoPath] = brush;
                        }
                        return brush;
                    }
                    catch (Exception) { }
                }
                return AvatarBrush;
            }
        }

        // everything the row shows: two rows with the same key look the same, so the second changes nothing on screen
        public string Key
        {
            get { return Jid + "|" + Name + "|" + Preview + "|" + TimeText + "|" + Unread + "|" + Pinned + "|" + Archived + "|" + PhotoPath + "|" + IsArchiveRow; }
        }

        public Visibility InitialsVisibility
        {
            get { return string.IsNullOrEmpty(PhotoPath) && !IsArchiveRow ? Visibility.Visible : Visibility.Collapsed; }
        }

        public string Preview { get; set; }
        public string TimeText { get; set; }
        public int Unread { get; set; }
        public bool Pinned { get; set; }
        public bool Archived { get; set; }

        /// <summary>A linha especial "Arquivadas (n)" no topo da lista.</summary>
        public bool IsArchiveRow { get; set; }

        public Visibility PinVisibility
        {
            get { return Pinned ? Visibility.Visible : Visibility.Collapsed; }
        }

        // quem tem mensagens por ler destaca-se: nome a negrito e hora na cor de destaque
        public Windows.UI.Text.FontWeight NameWeight
        {
            get { return Unread > 0 ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal; }
        }

        private static Brush _accent, _muted, _previewMuted, _previewUnread;

        public Brush TimeBrush
        {
            get
            {
                if (Unread > 0) return _accent ?? (_accent = new SolidColorBrush(Color.FromArgb(255, 37, 211, 102)));
                return _muted ?? (_muted = new SolidColorBrush(Color.FromArgb(255, 134, 150, 160)));
            }
        }

        public Brush PreviewBrush
        {
            get
            {
                if (Unread > 0) return _previewUnread ?? (_previewUnread = new SolidColorBrush(Color.FromArgb(255, 233, 237, 239)));
                return _previewMuted ?? (_previewMuted = new SolidColorBrush(Color.FromArgb(255, 134, 150, 160)));
            }
        }

        public static ChatItem ArchiveRow(int chats, int unread)
        {
            return new ChatItem
            {
                Jid = "\u0001arquivadas",
                Name = "Arquivadas",
                Preview = chats == 1 ? "1 conversa" : chats + " conversas",
                TimeText = string.Empty,
                Unread = unread,
                IsArchiveRow = true
            };
        }

        public Visibility AvatarTextVisibility
        {
            get { return IsArchiveRow ? Visibility.Collapsed : Visibility.Visible; }
        }

        public Visibility ArchiveGlyphVisibility
        {
            get { return IsArchiveRow ? Visibility.Visible : Visibility.Collapsed; }
        }

        public string UnreadText
        {
            get { return Unread > 99 ? "99+" : Unread.ToString(); }
        }

        public Visibility UnreadVisibility
        {
            get { return Unread > 0 ? Visibility.Visible : Visibility.Collapsed; }
        }

        public static ChatItem From(ZapChat chat, string displayName, int colorSlot)
        {
            return new ChatItem
            {
                Jid = chat.Jid,
                Name = displayName,
                ColorSlot = colorSlot,
                Preview = chat.LastText ?? string.Empty,
                TimeText = TimeFormat.Short(chat.LastTimestamp),
                Unread = chat.Unread,
                Pinned = chat.Pinned,
                Archived = chat.Archived
            };
        }
    }

    // Uma bolha de mensagem.
    public sealed class MessageItem : System.ComponentModel.INotifyPropertyChanged
    {
        private Windows.UI.Xaml.Media.ImageSource _image;

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        public ZapMedia Media { get; set; }

        /// <summary>A mensagem de origem (para responder-lhe). Nulo nos separadores.</summary>
        public ZapMessage Source { get; set; }

        public string QuoteSender { get; set; }
        public string QuoteText { get; set; }

        public Visibility QuoteVisibility
        {
            get { return string.IsNullOrEmpty(QuoteText) ? Visibility.Collapsed : Visibility.Visible; }
        }

        // so na thread da UI (e criada de forma assincrona pela pagina)
        public Windows.UI.Xaml.Media.ImageSource Image
        {
            get { return _image; }
            set
            {
                _image = value;
                System.ComponentModel.PropertyChangedEventHandler handler = PropertyChanged;
                if (handler != null)
                {
                    handler(this, new System.ComponentModel.PropertyChangedEventArgs("Image"));
                    handler(this, new System.ComponentModel.PropertyChangedEventArgs("ImageVisibility"));
                }
            }
        }

        public Visibility ImageVisibility
        {
            get { return _image != null ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility TextVisibility
        {
            get { return string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible; }
        }

        public bool HasThumb
        {
            get { return Media != null && !string.IsNullOrEmpty(Media.Thumb); }
        }

        // criados so quando a interface os pede (objetos XAML nao se criam fora da thread da UI)
        private static Brush _mine;
        private static Brush _theirs;
        private static Brush Mine { get { return _mine ?? (_mine = new SolidColorBrush(Color.FromArgb(255, 0, 92, 75))); } }
        private static Brush Theirs { get { return _theirs ?? (_theirs = new SolidColorBrush(Color.FromArgb(255, 32, 44, 51))); } }

        public string Text { get; set; }
        public string TimeText { get; set; }

        /// <summary>The reactions to the message ("👍 2  ❤"), or null.</summary>
        public string ReactionsText { get; set; }

        public Visibility ReactionsVisibility
        {
            get { return string.IsNullOrEmpty(ReactionsText) ? Visibility.Collapsed : Visibility.Visible; }
        }

        public string SenderName { get; set; }
        public bool ShowSender { get; set; }
        public bool FromMe { get; set; }

        public bool IsSeparator { get; set; }
        public string SeparatorText { get; set; }

        /// <summary>Identifica a mensagem e o seu estado: se nao mudou, a lista nao a mexe (nem a volta a animar).</summary>
        public string Key { get; set; }

        /// <summary>Vistos nas mensagens enviadas: um (enviada), dois (entregue), dois azuis (lida).</summary>
        public string Ticks { get; set; }
        public bool TicksRead { get; set; }
        public bool TicksFailed { get; set; }

        private static Brush _tickBlue, _tickGray, _tickRed;

        public Brush TicksBrush
        {
            get
            {
                if (TicksFailed) return _tickRed ?? (_tickRed = new SolidColorBrush(Color.FromArgb(255, 255, 107, 107)));
                if (TicksRead) return _tickBlue ?? (_tickBlue = new SolidColorBrush(Color.FromArgb(255, 83, 189, 235)));
                return _tickGray ?? (_tickGray = new SolidColorBrush(Color.FromArgb(255, 134, 150, 160)));
            }
        }

        // separador de dia ("HOJE", "ONTEM", "12 OUT") entre mensagens de dias diferentes
        public static MessageItem Separator(string text)
        {
            return new MessageItem { IsSeparator = true, SeparatorText = text, Text = string.Empty, TimeText = string.Empty, Ticks = string.Empty, Key = "sep|" + text };
        }

        public Visibility BubbleVisibility
        {
            get { return IsSeparator ? Visibility.Collapsed : Visibility.Visible; }
        }

        public Visibility SeparatorVisibility
        {
            get { return IsSeparator ? Visibility.Visible : Visibility.Collapsed; }
        }

        // o canto junto a quem fala fica quase reto (a "cauda" da bolha)
        public CornerRadius Corner
        {
            get { return new CornerRadius(0); }   // Metro: bolhas quadradas, sem cantos redondos
        }

        // a bubble takes at most three quarters of the screen width
        public double BubbleMaxWidth
        {
            get { return Math.Max(180, Window.Current.Bounds.Width * 0.78); }
        }

        public HorizontalAlignment Alignment
        {
            get { return IsSeparator ? HorizontalAlignment.Center : (FromMe ? HorizontalAlignment.Right : HorizontalAlignment.Left); }
        }

        public Brush Bubble
        {
            get { return FromMe ? Mine : Theirs; }
        }

        public Visibility SenderVisibility
        {
            get { return ShowSender ? Visibility.Visible : Visibility.Collapsed; }
        }

        public static MessageItem From(ZapMessage message, string senderName, bool isGroup, string quoteSender = null)
        {
            // com miniatura, o texto da bolha e so a legenda (a etiqueta "[foto]" fica a mais)
            string text = message.Text;
            ZapMedia media = message.Media;
            if (media != null && !string.IsNullOrEmpty(media.Thumb)) text = media.Caption;
            else if (media != null && media.Kind == "document" && !string.IsNullOrEmpty(media.FileName)) text = "[documento] " + media.FileName + (string.IsNullOrEmpty(media.Caption) ? string.Empty : "\n" + media.Caption);

            return new MessageItem
            {
                Media = media,
                Source = message,
                QuoteSender = quoteSender,
                QuoteText = string.IsNullOrEmpty(message.QuotedId) ? null : message.QuotedText,
                Text = text,
                ReactionsText = message.ReactionSummary(),
                // what the bubble shows is part of the key, so a reaction, an edit or a deletion redraws it
                Key = message.Id + "|" + message.Status + "|" + message.FromMe + "|" + message.Reactions + "|" + (message.Edited || message.Deleted ? text : string.Empty),
                TimeText = (message.Edited && !message.Deleted ? "editada  " : string.Empty) + TimeFormat.Short(message.Timestamp),
                Ticks = !message.FromMe ? string.Empty
                    : (message.Status == "falhou" ? "falhou" : (message.Status == "entregue" || message.Status == "lida" ? "✓✓" : "✓")),
                TicksRead = message.FromMe && message.Status == "lida",
                TicksFailed = message.FromMe && message.Status == "falhou",
                SenderName = senderName,
                ShowSender = isGroup && !message.FromMe,
                FromMe = message.FromMe
            };
        }
    }
}

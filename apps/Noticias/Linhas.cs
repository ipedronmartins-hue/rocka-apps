using System;
using System.Globalization;
using Rocka;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Noticias
{
    /// <summary>
    /// One row of the lists, already worded and coloured for x:Bind: a heading (a club, a competition), a match, or a headline.
    /// </summary>
    public sealed class Linha
    {
        public enum Kind { Head, Game, News, Empty }

        public Kind Type { get; set; }
        public string Link { get; set; }

        // heading
        public string Head { get; set; }

        // match: the time column (hour, minute of play, "fim"), the two teams and their goals
        public string Time { get; set; }
        public Brush TimeBrush { get; set; }
        public string Home { get; set; }
        public string Away { get; set; }
        public string HomeScore { get; set; }
        public string AwayScore { get; set; }
        public FontWeight HomeWeight { get; set; }
        public FontWeight AwayWeight { get; set; }
        public string GameNote { get; set; }

        // headline
        public Noticia Story { get; set; }
        public string Title { get; set; }
        public string Meta { get; set; }
        public string Thumb { get; set; }

        public Visibility HeadVisibility { get { return Type == Kind.Head ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility GameVisibility { get { return Type == Kind.Game ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NewsVisibility { get { return Type == Kind.News ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility EmptyVisibility { get { return Type == Kind.Empty ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NoteVisibility { get { return string.IsNullOrEmpty(GameNote) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ThumbVisibility { get { return string.IsNullOrEmpty(Thumb) ? Visibility.Collapsed : Visibility.Visible; } }

        // decoded small (the row shows it at 72): a phone with 1 GB cannot keep thirty full-size pictures
        public ImageSource ThumbImage
        {
            get
            {
                if (string.IsNullOrEmpty(Thumb)) return null;
                try { return new BitmapImage(new Uri(Thumb)) { DecodePixelWidth = 160, DecodePixelType = DecodePixelType.Logical }; }
                catch (Exception) { return null; }
            }
        }

        private static readonly Brush Live = new SolidColorBrush(Color.FromArgb(255, 255, 82, 82));
        private static Brush Brand { get { return (Brush)Application.Current.Resources["Brand"]; } }
        private static Brush Muted { get { return (Brush)Application.Current.Resources["RkMuted"]; } }

        public static Linha Heading(string text) { return new Linha { Type = Kind.Head, Head = text }; }

        public static Linha Nothing(string text) { return new Linha { Type = Kind.Empty, Title = Lang.L(text) }; }

        public static Linha FromGame(Jogo j, DateTime now, Clube club)
        {
            string time;
            if (j.Note.Length > 0 && j.State != "in") time = j.Note;
            else if (j.State == "in") time = j.Note.Length > 0 ? j.Note : j.Clock;
            else if (j.State == "post") time = j.Start.LocalDateTime.Date == now.Date ? Lang.L("fim") : j.Start.LocalDateTime.ToString("d/M", CultureInfo.InvariantCulture);
            else time = j.Start.LocalDateTime.Date == now.Date ? j.Start.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture) : j.Start.LocalDateTime.ToString("d/M", CultureInfo.InvariantCulture);
            bool teams = j.Home.Length > 0 && j.Away.Length > 0;
            string note = j.State == "pre" && j.Start.LocalDateTime.Date != now.Date ? j.When(now) : string.Empty;
            if (!teams && j.Where.Length > 0) note = (note.Length > 0 ? note + " · " : string.Empty) + j.Where;
            if (club != null && j.Competition != club.Name) note = (note.Length > 0 ? note + " · " : string.Empty) + j.Competition;
            return new Linha
            {
                Type = Kind.Game, Link = j.Link, Time = time,
                TimeBrush = j.State == "in" ? Live : j.State == "post" ? Muted : Brand,
                Home = teams ? j.Home : j.Title, Away = teams ? j.Away : string.Empty,
                HomeScore = j.State == "pre" ? string.Empty : j.HomeScore, AwayScore = j.State == "pre" ? string.Empty : j.AwayScore,
                HomeWeight = club != null && (club.Plays(j.Home) || Mentions(club, j.Home)) ? FontWeights.SemiBold : FontWeights.Normal,
                AwayWeight = club != null && (club.Plays(j.Away) || Mentions(club, j.Away)) ? FontWeights.SemiBold : FontWeights.Normal,
                GameNote = note,
            };
        }

        private static bool Mentions(Clube club, string team)
        {
            string first = club.Name.Split(' ')[0].ToLowerInvariant();
            return first.Length > 3 && (team ?? string.Empty).ToLowerInvariant().Contains(first);
        }

        public static Linha FromNews(Noticia n, DateTime now)
        {
            return new Linha { Type = Kind.News, Story = n, Link = n.Link, Title = n.Title, Thumb = n.Thumb, Meta = n.Source + " · " + Ago(n.Date, now) + (n.Outside ? " · " + Lang.L("abre no browser") : string.Empty) };
        }

        // "agora", "12 min", "3 h", "ontem", "27 nov" (docs/design.md 10)
        public static string Ago(DateTimeOffset when, DateTime now)
        {
            DateTime t = when.LocalDateTime;
            TimeSpan d = now - t;
            if (d.TotalMinutes < 1) return Lang.L("agora");
            if (d.TotalHours < 1) return (int)d.TotalMinutes + " min";
            if (t.Date == now.Date) return (int)d.TotalHours + " h";
            if (t.Date == now.Date.AddDays(-1)) return Lang.L("ontem");
            return t.ToString("d MMM", Lang.Dates).Replace(".", string.Empty).ToLowerInvariant();
        }
    }
}

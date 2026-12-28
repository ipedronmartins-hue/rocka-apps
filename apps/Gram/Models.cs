using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Gram
{
    internal static class Ui
    {
        private static readonly System.Globalization.CultureInfo InPt = new System.Globalization.CultureInfo("pt-PT");
        /// <summary>Dates and decimals as the app speaks: English on a phone that is not in Portuguese (list rows are bound, so Lang never reaches them).</summary>
        private static System.Globalization.CultureInfo Pt { get { return Rocka.Lang.English ? System.Globalization.CultureInfo.InvariantCulture : InPt; } }

        /// <summary>The width of the window, set at launch: pictures are sized from it before they arrive.</summary>
        public static double Width = 360;

        // a few words kept on disk at once: they are still there after the phone closes the app without warning
        public static void Keep(string key, string value)
        {
            try
            {
                if (value == null) Windows.Storage.ApplicationData.Current.LocalSettings.Values.Remove(key);
                else Windows.Storage.ApplicationData.Current.LocalSettings.Values[key] = value;
            }
            catch (Exception) { }
        }

        public static string Kept(string key)
        {
            try { object v; return Windows.Storage.ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out v) ? v as string : null; }
            catch (Exception) { return null; }
        }

        /// <summary>Marks the step a page is in; null when the page is up and well.</summary>
        public static void Crumb(string step)
        {
            Keep("crumb", step);
            if (step != null) Trace("passo: " + step);
        }

        // One line at a time into the app's own folder (Gram.log), each written before the next step runs, so that when the phone
        // closes the app without a word the last line says where it was. No passwords and no message text are ever written. It
        // leaves the app only when asked (ExportLogAsync, from the settings).
        private static readonly object TraceGate = new object();
        private static Task _traceChain = Task.FromResult(0);
        private static int _imageFailures;
        private const string LogName = "Gram.log";

        public static void Trace(string line)
        {
            string text = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line + "\r\n";
            lock (TraceGate)
            {
                _traceChain = _traceChain.ContinueWith(async prior =>
                {
                    try
                    {
                        StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(LogName, CreationCollisionOption.OpenIfExists);
                        await FileIO.AppendTextAsync(file, text);
                    }
                    catch (Exception) { }
                }).Unwrap();
            }
        }

        /// <summary>At each start: a fresh file when the old one has grown, then the line that says which run this is.</summary>
        public static async void TraceStart(string version)
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(LogName) as StorageFile;
                if (file != null && (await file.GetBasicPropertiesAsync()).Size > 80000) await file.DeleteAsync();
            }
            catch (Exception) { }
            try
            {
                // the log earlier versions left among the pictures, where any app or a computer could read it
                IStorageItem folder = await KnownFolders.PicturesLibrary.TryGetItemAsync("Navegador logs");
                StorageFolder dir = folder as StorageFolder;
                object cleaned = ApplicationData.Current.LocalSettings.Values["oldLogGone"];
                if (dir != null && !(cleaned is bool))
                {
                    IStorageItem old = await dir.TryGetItemAsync(LogName);
                    if (old != null) await old.DeleteAsync(StorageDeleteOption.PermanentDelete);
                }
                ApplicationData.Current.LocalSettings.Values["oldLogGone"] = true;
            }
            catch (Exception) { }
            Trace("=== arranque " + version);
        }

        /// <summary>A copy of the log among the pictures (folder "Navegador logs"), for the computer to take. Only when asked.</summary>
        public static async Task<string> ExportLogAsync()
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(LogName) as StorageFile;
                if (file == null) return "Ainda não há registo.";
                StorageFolder dir = await KnownFolders.PicturesLibrary.CreateFolderAsync("Navegador logs", CreationCollisionOption.OpenIfExists);
                await file.CopyAsync(dir, LogName, NameCollisionOption.ReplaceExisting);
                return "Guardado em Imagens > Navegador logs > Gram.log. Apaga-o de lá quando já não for preciso.";
            }
            catch (Exception ex) { return "Não consegui guardar: " + Rocka.Falhas.Say(ex); }
        }

        public static void ImageFailed(string url, string why)
        {
            if (++_imageFailures <= 4) Trace("imagem falhou: " + why + " | " + (url == null ? "?" : url.Substring(0, Math.Min(110, url.Length))));
        }

        public static Brush Res(string key)
        {
            try
            {
                object found;
                if (Application.Current.Resources.TryGetValue(key, out found) && found is Brush) return (Brush)found;
            }
            catch (Exception) { }
            return new SolidColorBrush(Color.FromArgb(255, 118, 118, 118));
        }

        public static Brush Accent { get { return Res("Brand"); } }
        public static Brush Ink { get { return Res("SystemControlForegroundBaseHighBrush"); } }
        public static Brush Faint { get { return Res("SystemControlForegroundBaseMediumBrush"); } }
        public static Brush Card { get { return Res("SystemControlBackgroundChromeMediumBrush"); } }

        private static Brush _red, _white;
        public static Brush Red { get { return _red ?? (_red = new SolidColorBrush(Color.FromArgb(255, 237, 73, 86))); } }
        public static Brush White { get { return _white ?? (_white = new SolidColorBrush(Colors.White)); } }

        /// <summary>Real pixels per layout pixel (set at start, on the UI thread); 2 until then.</summary>
        public static double Scale = 2;

        /// <summary>A phone with 1 GB (the 830): the app may use well under 400 MB.</summary>
        public static bool LowMemory
        {
            get { try { return Windows.System.MemoryManager.AppMemoryUsageLimit < 400UL * 1024 * 1024; } catch (Exception) { return false; } }
        }

        public static BitmapImage Image(string url, int decodeWidth) { return Image(url, decodeWidth, 0); }

        /// <param name="maxPixels">A lower ceiling than the usual one (0: the usual 720, or 480 on a 1 GB phone).</param>
        public static BitmapImage Image(string url, int decodeWidth, int maxPixels)
        {
            Uri uri;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri)) return null;
            // decoded at the size it is shown, in real pixels, and never wider than the phone needs: 720 on the 950, 480 on a 1 GB phone
            // (a 1440-wide photo decoded whole costs 8 MB and a visible stutter; at 720 it is a quarter of that)
            int physical = (int)Math.Round(decodeWidth * Scale);
            int cap = maxPixels > 0 ? maxPixels : (LowMemory ? 480 : 720);
            return new BitmapImage(uri) { DecodePixelWidth = Math.Max(1, Math.Min(physical, cap)), DecodePixelType = DecodePixelType.Physical };
        }

        public static string Count(long n)
        {
            if (n < 10000) return n.ToString("N0", Pt);
            if (n < 1000000) return (n / 1000.0).ToString(n < 100000 ? "0.#" : "0", Pt) + Rocka.Lang.L(" mil");
            return (n / 1000000.0).ToString("0.#", Pt) + " M";
        }

        public static string Ago(long seconds)
        {
            if (seconds <= 0) return string.Empty;
            if (seconds > 100000000000L) seconds /= 1000000;
            TimeSpan t = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (t.TotalMinutes < 1) return Rocka.Lang.L("agora");
            if (t.TotalMinutes < 60) return (int)t.TotalMinutes + " min";
            if (t.TotalHours < 24) return (int)t.TotalHours + " h";
            if (t.TotalDays < 7) return (int)t.TotalDays + " d";
            return DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString(t.TotalDays < 300 ? "d MMM" : "d MMM yyyy", Pt);
        }
    }

    public sealed class User
    {
        private ImageSource _face;

        public string Pk { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string Pic { get; set; }
        public bool Verified { get; set; }
        public bool Private { get; set; }
        public Visibility VerifiedVisibility { get { return Verified ? Visibility.Visible : Visibility.Collapsed; } }

        // made when a row asks for it, which is when the row is on screen
        public ImageSource Face { get { return Ui.Image(Pic, 48); } }   // made when a row asks, not kept: the system cache makes it cheap
        public string Line { get { return string.IsNullOrEmpty(FullName) ? string.Empty : FullName; } }
    }

    // one picture or video of a post or of a story
    public sealed class Slide : INotifyPropertyChanged
    {
        private double _ratio;

        public event PropertyChangedEventHandler PropertyChanged;

        public string ImageUrl { get; set; }
        public string VideoUrl { get; set; }
        /// <summary>The shape known from Instagram (height over width), so the frame is right before the picture arrives.</summary>
        public double KnownRatio { set { if (value > 0) _ratio = value; } }
        /// <summary>The engine's own object of a story item, so that "seen" can be told later (null for pictures of a post).</summary>
        public object Raw { get; set; }
        public long TakenAt { get; set; }

        public bool IsVideo { get { return !string.IsNullOrEmpty(VideoUrl); } }

        private bool _shaped;

        /// <summary>The picture's true size, once known.</summary>
        internal void Shape(int width, int height)
        {
            if (width <= 0 || _shaped) return;
            _shaped = true;
            double ratio = (double)height / width;
            if (Math.Abs(ratio - Ratio) < 0.02) return;
            _ratio = ratio;
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) { h(this, new PropertyChangedEventArgs("Height")); h(this, new PropertyChangedEventArgs("FeedHeight")); }
        }

        // The engine does not pass on a picture's shape, so it is square until it arrives and takes its own shape then.
        // A new BitmapImage each time a row asks: kept in the model, every picture ever scrolled past stayed decoded in memory, which on a
        // phone with 1 GB grows until the system ends the app. The system's own cache makes the second fetch of one instant.
        public ImageSource Image
        {
            get
            {
                BitmapImage image = Ui.Image(ImageUrl, (int)Ui.Width);
                if (image == null) return null;
                image.ImageFailed += (s, e) => Ui.ImageFailed(ImageUrl, e.ErrorMessage);
                if (!_shaped)
                {
                    image.ImageOpened += (s, e) => Shape(image.PixelWidth, image.PixelHeight);
                }
                return image;
            }
        }

        public ImageSource Thumb { get { return Ui.Image(ImageUrl, 120); } }   // a third of the screen: the tile's own size
        public double Ratio { get { return _ratio > 0 ? _ratio : 1; } }   // height over width
        public double Height { get { return Math.Round(Ui.Width * Math.Max(0.5, Math.Min(1.25, Ratio))); } }
        public double FullWidth { get { return Ui.Width; } }

        // the feed, as wide as its panel of the hub (14 on the left, the next panel showing 36 on the right), up to 4:5 tall as Instagram frames it, decoded at that smaller size
        // (about 30% fewer pixels to fetch, decode and keep than edge to edge at up to 1.25 tall)
        public double FeedWidth { get { return Ui.Width - 50; } }
        // the whole picture, as Instagram frames it: from 1.91:1 wide to 4:5 tall (taller ones are cropped to 4:5 from the middle, as there)
        public double FeedHeight { get { return Math.Round(FeedWidth * Math.Max(0.52, Math.Min(1.25, Ratio))); } }
        public ImageSource FeedImage
        {
            get
            {
                BitmapImage ready = FeedAhead.Get(ImageUrl);
                if (ready != null) return ready;   // fetched before the row came
                if (!string.IsNullOrEmpty(ImageUrl)) FeedAhead.Asked(ImageUrl);
                BitmapImage image = Ui.Image(ImageUrl, (int)FeedWidth, Ui.LowMemory ? 480 : 720);   // sharp at the width shown   // a preview, as the 8.1 Gram: small, the whole picture in the post   // a preview: smaller than the post page's picture
                if (image == null) return null;
                image.ImageFailed += (s, e) => Ui.ImageFailed(ImageUrl, e.ErrorMessage);
                if (!_shaped)
                {
                    image.ImageOpened += (s, e) => Shape(image.PixelWidth, image.PixelHeight);
                }
                return image;
            }
        }
        public Visibility VideoVisibility { get { return IsVideo ? Visibility.Visible : Visibility.Collapsed; } }
    }

    public sealed class Post : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(params string[] names)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) foreach (string n in names) h(this, new PropertyChangedEventArgs(n));
        }

        /// <summary>The engine's own object for this post, which liking, saving and commenting ask for.</summary>
        public object Raw { get; set; }
        public string Pk { get; set; }
        public string Code { get; set; }
        public User User { get; set; }
        public string Caption { get; set; }
        public long TakenAt { get; set; }
        public long Likes { get; set; }
        public long Comments { get; set; }
        public bool Liked { get; set; }
        public bool Saved { get; set; }
        public List<Slide> Slides { get; set; }

        public Slide First { get { return Slides[0]; } }
        /// <summary>The side of a square in a grid of three.</summary>
        public double Cell { get { return Math.Floor((Ui.Width - 2) / 3) - 2; } }
        public string When { get { return Ui.Ago(TakenAt); } }
        public string LikeCountText { get { return Likes <= 0 ? string.Empty : Ui.Count(Likes); } }
        public string CommentCountText { get { return Comments <= 0 ? string.Empty : Ui.Count(Comments); } }
        public string LikesText { get { return Likes <= 0 ? string.Empty : Ui.Count(Likes) + Rocka.Lang.L(Likes == 1 ? " gosto" : " gostos"); } }
        public string CommentsText { get { return Comments <= 0 ? "comentar" : (Comments == 1 ? "ver 1 comentário" : "ver os " + Ui.Count(Comments) + " comentários"); } }
        public string LikeGlyph { get { return Liked ? "" : ""; } }
        public Brush LikeBrush { get { return Liked ? Ui.Accent : Ui.Ink; } }
        public string SaveGlyph { get { return Saved ? "" : ""; } }
        public string Badge { get { return Slides.Count > 1 ? "1/" + Slides.Count : (First.IsVideo ? "vídeo" : string.Empty); } }
        public Visibility BadgeVisibility { get { return Slides.Count > 1 || First.IsVideo ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility CaptionVisibility { get { return string.IsNullOrEmpty(Caption) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility LikesVisibility { get { return Likes > 0 ? Visibility.Visible : Visibility.Collapsed; } }
        public string Link { get { return "https://www.instagram.com/p/" + Code + "/"; } }

        public void SetLiked(bool liked)
        {
            if (liked == Liked) return;
            Liked = liked;
            Likes = Math.Max(0, Likes + (liked ? 1 : -1));
            Changed("LikeGlyph", "LikeBrush", "LikesText", "LikesVisibility", "LikeCountText");
        }

        public void SetSaved(bool saved)
        {
            Saved = saved;
            Changed("SaveGlyph");
        }
    }

    public sealed class Story
    {
        public string Id { get; set; }
        public User User { get; set; }
        public bool Seen { get; set; }
        /// <summary>The engine's own object, which already holds the pictures when Instagram sent them with the list.</summary>
        public object Tray { get; set; }
        /// <summary>Set when this is a highlight of a profile: its pictures are asked for by this id.</summary>
        public string HighlightId { get; set; }
        public Brush Ring { get { return Seen ? Ui.Card : Ui.Res("BrandRing"); } }
        public string Name { get { return User.Username; } }
        public ImageSource Face { get { return User.Face; } }
    }

    public sealed class Comment
    {
        public User User { get; set; }
        public string Text { get; set; }
        public string When { get; set; }
        public int Likes { get; set; }
        public string Meta { get { return When + (Likes > 0 ? "  ·  " + Ui.Count(Likes) + Rocka.Lang.L(Likes == 1 ? " gosto" : " gostos") : string.Empty); } }
    }

    public sealed class Profile
    {
        public User User;
        public string Bio, Link;
        public long Posts, Followers, Following;
        public bool IFollow, Requested, FollowsMe;
    }

    public sealed class Thread
    {
        private ImageSource _face;

        public string Id { get; set; }
        public string UserId { get; set; }
        public string Title { get; set; }
        public string Pic { get; set; }
        public string Preview { get; set; }
        public string When { get; set; }
        public bool Unread { get; set; }
        public int Folder { get; set; }   // 0 primary, 1 general, 2 a request
        public bool Group { get; set; }
        public bool Muted { get; set; }   // silenced on the account: listed, never an alert
        public ImageSource Face { get { return Ui.Image(Pic, 48); } }   // made when a row asks, not kept: the system cache makes it cheap
        public Windows.UI.Text.FontWeight Weight { get { return Unread ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal; } }
        public Brush PreviewBrush { get { return Unread ? Ui.Ink : Ui.Faint; } }
        public Visibility DotVisibility { get { return Unread ? Visibility.Visible : Visibility.Collapsed; } }
        /// <summary>For the shared PersonRow: -1 is "new, no count" (Instagram does not say how many), drawn as a dot.</summary>
        public int UnreadMark { get { return Unread ? -1 : 0; } }
        public string Photo { get { return string.IsNullOrEmpty(Pic) ? null : Pic; } }

        // the picture's address changes each time it is asked for: a row is not drawn again only for that
        internal bool Same(Thread o) { return Id == o.Id && Title == o.Title && Preview == o.Preview && When == o.When && Unread == o.Unread && Muted == o.Muted && Folder == o.Folder && (Pic == null) == (o.Pic == null); }

        /// <summary>The list on screen becomes the wanted one, touching only the rows that changed: nothing blinks when a message comes.</summary>
        public static void Sync(System.Collections.ObjectModel.ObservableCollection<Thread> shown, System.Collections.Generic.IList<Thread> wanted)
        {
            for (int i = 0; i < wanted.Count; i++)
            {
                int at = -1;
                for (int j = i; j < shown.Count && at < 0; j++) if (shown[j].Id == wanted[i].Id) at = j;
                if (at < 0) { shown.Insert(i, wanted[i]); continue; }
                if (at != i) shown.Move(at, i);
                if (!ReferenceEquals(shown[i], wanted[i]) && !shown[i].Same(wanted[i])) shown[i] = wanted[i];
            }
            while (shown.Count > wanted.Count) shown.RemoveAt(shown.Count - 1);
        }
    }

    public sealed class DirectItem : INotifyPropertyChanged
    {
        private ImageSource _image;
        private bool _runStart = true, _runEnd = true;

        public event PropertyChangedEventHandler PropertyChanged;

        public string Id { get; set; }
        public bool Mine { get; set; }
        /// <summary>Who sent it (Instagram's user id): in a group, a new person starts a new run.</summary>
        public string From { get; set; }
        public string Text { get; set; }
        public string PicUrl { get; set; }
        /// <summary>Where a shared reel, post or link leads: a touch on the bubble opens it.</summary>
        public string Link { get; set; }
        /// <summary>The engine's object of a shared reel or post, when the answer carried it.</summary>
        public object Shared { get; set; }
        public long Seconds { get; set; }
        public string ClientContext { get; set; }
        public string VideoUrl { get; set; }
        public bool IsVideo { get { return !string.IsNullOrEmpty(VideoUrl); } }
        /// <summary>A voice message: its m4a and its length; a touch plays it.</summary>
        public string AudioUrl { get; set; }
        public int AudioMs { get; set; }
        public bool IsAudio { get { return !string.IsNullOrEmpty(AudioUrl); } }
        private bool _playing;
        public void SetPlaying(bool on) { if (_playing == on) return; _playing = on; Changed("FileGlyph"); Changed("FileLine"); }
        private string _reactions, _myReaction, _note;
        public string MyReaction { get { return _myReaction; } }
        public string ReplyText { get; set; }
        public bool ReplyMine { get; set; }
        /// <summary>The reactions shown under the bubble; set again when the owner reacts.</summary>
        /// <summary>Sets the owner's reaction on this (temporary) item, for ReactAsync to know whether a touch takes it back.</summary>
        public DirectItem WithMine(string mine) { _myReaction = mine; return this; }

        public void SetReactions(string all, string mine)
        {
            _reactions = all; _myReaction = mine;
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) { h(this, new PropertyChangedEventArgs("Reactions")); h(this, new PropertyChangedEventArgs("ReactionsVisibility")); }
        }
        /// <summary>"Visto" under the newest of the owner's messages the other person has seen.</summary>
        public void SetNote(string note)
        {
            if (_note == note) return;
            _note = note;
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) { h(this, new PropertyChangedEventArgs("Note")); h(this, new PropertyChangedEventArgs("NoteVisibility")); }
        }

        /// <summary>A day line between messages of different days, not a message ("hoje", "ontem", "terça-feira, 9 de dezembro").</summary>
        public bool IsDay { get; set; }
        public string Day { get; set; }

        public static DirectItem DayLine(long seconds)
        {
            DateTime day = DateTimeOffset.FromUnixTimeSeconds(Unix(seconds)).LocalDateTime.Date;
            return new DirectItem { Id = "day:" + day.ToString("yyyyMMdd"), IsDay = true, Day = Rocka.Ui.Conversa.DayLine(day, DateTime.Today), Seconds = seconds };
        }

        /// <summary>Instagram gives some times in microseconds: seconds, always.</summary>
        public static long Unix(long t) { return t > 100000000000L ? t / 1000000 : t; }

        // ---- the run (docs/design.md, regra 17): one tail and the wider gap only at the edges of a run of the same person ----
        public bool RunStart { get { return _runStart; } }
        public bool RunEnd { get { return _runEnd; } }

        /// <summary>Sets where this message sits in its run; the bubble redraws its tail and its gap when that changes.</summary>
        public void SetRun(bool start, bool end)
        {
            if (start == _runStart && end == _runEnd) return;
            _runStart = start;
            _runEnd = end;
            Changed("Gap"); Changed("TopTailVisibility"); Changed("BottomTailVisibility"); Changed("Corners");
        }

        private void Changed(string name) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }

        /// <summary>Only emoji (up to three) and nothing else: shown large, with no bubble.</summary>
        public bool Jumbo { get { return !IsDay && string.IsNullOrEmpty(PicUrl) && string.IsNullOrEmpty(Link) && Rocka.Ui.Conversa.IsEmojiOnly(Text, 3); } }

        public ImageSource Image { get { return _image ?? (_image = Ui.Image(PicUrl, 220)); } }
        public Visibility ImageVisibility { get { return string.IsNullOrEmpty(PicUrl) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility TextVisibility { get { return string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible; } }
        public HorizontalAlignment Side { get { return Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left; } }
        // square, as Windows Phone's Messaging: the tail says whose it is
        public CornerRadius Corners { get { return new CornerRadius(0); } }
        public Thickness Gap
        {
            get
            {
                if (IsDay) return new Thickness(0);
                double top = _runStart ? 8 : 1, bottom = _runEnd ? 1 : 0;
                return Mine ? new Thickness(56, top, 0, bottom) : new Thickness(0, top, 56, bottom);
            }
        }
        public Brush Fill { get { return Jumbo ? Clear : Mine ? Ui.Accent : Ui.Card; } }
        public Brush Ink { get { return Mine && !Jumbo ? Ui.White : Ui.Ink; } }
        public Visibility TopTailVisibility { get { return !IsDay && !Mine && _runStart && !Jumbo ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility BottomTailVisibility { get { return !IsDay && Mine && _runEnd && !Jumbo ? Visibility.Visible : Visibility.Collapsed; } }
        public Brush QuoteBar { get { return Mine ? Faint : Ui.Accent; } }
        private static Brush _clear;
        private static Brush Clear { get { return _clear ?? (_clear = new SolidColorBrush(Colors.Transparent)); } }

        // ---- what the shared bubble (Rocka.Ui.MessageBubble) reads, the same names as the Zap's messages ----
        public Brush Faint { get { return Mine && !Jumbo ? new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)) : Ui.Faint; } }
        public Brush QuoteFill { get { return new SolidColorBrush(Windows.UI.Color.FromArgb(40, 0, 0, 0)); } }
        public double TextSize { get { return Jumbo ? 40 : 16; } }
        public Visibility DayVisibility { get { return IsDay ? Visibility.Visible : Visibility.Collapsed; } }
        public string DayText { get { return Day; } }
        public Visibility BubbleVisibility { get { return IsDay ? Visibility.Collapsed : Visibility.Visible; } }
        public string Sender { get { return null; } }
        public Brush SenderBrush { get { return null; } }
        public Visibility SenderVisibility { get { return Visibility.Collapsed; } }
        public string QuoteWho { get { return ReplyMine ? Rocka.Lang.L("tu") : Rocka.Lang.L("respondeu a"); } }
        public string QuoteText { get { return ReplyText; } }
        public Visibility QuoteVisibility { get { return string.IsNullOrEmpty(ReplyText) || IsDay ? Visibility.Collapsed : Visibility.Visible; } }
        public string FileGlyph { get { return IsAudio ? (_playing ? "\uE71A" : "\uE768") : IsVideo ? "" : null; } }
        /// <summary>A shared reel, post or link: a line under the words saying a touch opens it.</summary>
        public string FileLine
        {
            get
            {
                if (IsAudio) return Rocka.Lang.L("nota de voz") + (AudioMs > 0 ? " · " + (AudioMs / 60000) + ":" + (AudioMs / 1000 % 60).ToString("00") : string.Empty) + (_playing ? " · " + Rocka.Lang.L("a tocar") : string.Empty);
                return IsVideo ? Rocka.Lang.L("vídeo · toca para ver") : string.IsNullOrEmpty(Link) ? null : "abrir";
            }
        }
        public Visibility FileVisibility { get { return string.IsNullOrEmpty(Link) && !IsVideo && !IsAudio ? Visibility.Collapsed : Visibility.Visible; } }
        public string Note { get { return _note; } }
        public Visibility NoteVisibility { get { return string.IsNullOrEmpty(_note) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Reactions { get { return _reactions; } }
        public Visibility ReactionsVisibility { get { return string.IsNullOrEmpty(_reactions) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Time { get { return Seconds <= 0 || IsDay ? string.Empty : DateTimeOffset.FromUnixTimeSeconds(Unix(Seconds)).ToLocalTime().ToString("HH:mm"); } }
        public string Ticks { get { return string.Empty; } }
        public Brush TicksBrush { get { return Faint; } }
    }

    /// <summary>What a conversation page opens with (also used by Gram Direct).</summary>
    public sealed class ThreadArgs
    {
        public string ThreadId, UserId, Title;
        /// <summary>A message request not yet accepted: read without telling the sender it was seen.</summary>
        public bool Pending;
    }
}

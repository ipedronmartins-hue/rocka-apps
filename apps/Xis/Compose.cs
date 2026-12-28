using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Xis
{
    // a new post, a reply or a quote, in a small window over the page; up to four photos, or one video, or one GIF can go with it
    internal static class Compose
    {
        private const int MaxPhotos = 4;
        private static readonly string[] Photos = { ".jpg", ".jpeg", ".png", ".bmp" }, Videos = { ".mp4", ".m4v", ".mov" };

        /// <summary>Another account comes in: the words left by the last one are not for it.</summary>
        public static void DropDraft() { _draft = _draftFor = null; }

        public static bool Busy { get { return _open; } }

        private static bool _open;           // one at a time: a second window over one still sending would lose it
        private static string _draft, _draftFor;   // words that could not go because the session ended: there again after signing in

        // one file chosen. What was made ready of it, or already went up, is kept: a second try does not start over
        private sealed class Piece
        {
            public StorageFile File;
            public Upload Ready;
            private string Kind { get { return (File.FileType ?? string.Empty).ToLowerInvariant(); } }
            public bool IsVideo { get { return Videos.Contains(Kind); } }
            public bool IsGif { get { return Kind == ".gif"; } }
            public bool IsPhoto { get { return Photos.Contains(Kind); } }
        }

        // what X takes together: photos up to four, or a single video or GIF. True when something had to stay out
        private static bool Take(List<Piece> pieces, IEnumerable<StorageFile> files)
        {
            bool left = false;
            foreach (StorageFile f in files)
            {
                Piece p = new Piece { File = f };
                bool goes = p.IsPhoto ? pieces.Count < MaxPhotos && pieces.All(x => x.IsPhoto) : (p.IsVideo || p.IsGif) && pieces.Count == 0;
                if (goes) pieces.Add(p); else left = true;
            }
            return left;
        }

        public static async Task<bool> ShowAsync(Tweet replyTo, Action<string> say, string text = null, Tweet quote = null, IEnumerable<StorageFile> files = null, Group community = null)
        {
            if (_open) { say(Rocka.Lang.L("Ainda está a sair a publicação anterior.")); return false; }
            string about = (replyTo == null ? string.Empty : replyTo.Id) + "/" + (quote == null ? string.Empty : quote.Id) + "/" + (community == null ? string.Empty : community.Id);
            if (string.IsNullOrEmpty(text) && _draftFor == about) text = _draft;
            _draft = _draftFor = null;
            _open = true;
            List<Piece> pieces = new List<Piece>();
#if DEBUG
            if (XApi.Fake && files == null && community == null)   // the pictures of the app on the PC: something chosen to look at
            {
                List<StorageFile> some = new List<StorageFile>();
                foreach (string n in new[] { "1", "2", "3" }) { StorageFile f = await ApplicationData.Current.LocalFolder.TryGetItemAsync("demo\\" + n + ".jpg") as StorageFile; if (f != null) some.Add(f); }
                files = some;
            }
#endif
            PollEditor poll = null;
            string together = Rocka.Lang.L("Vão até 4 fotografias, ou um só vídeo ou GIF.");
            try
            {
                string note = files != null && Take(pieces, files) ? together : null;
                while (true)
                {
                    TextBox box = new TextBox { Name = "ComposeBox", Text = text ?? string.Empty, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 280, MinHeight = 100, MaxHeight = 200, PlaceholderText = Rocka.Lang.L(replyTo != null ? "Responder a @" : quote != null ? "O que dizes disto?" : "O que está a acontecer?") + (replyTo != null ? replyTo.Handle : string.Empty), InputScope = Scope() };
                    TextBlock left = new TextBlock { Text = (280 - box.Text.Length).ToString(), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                    box.TextChanged += (s, a) => left.Text = (280 - box.Text.Length).ToString();

                    TextBlock why = new TextBlock { Text = note ?? string.Empty, FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["RkError"], Margin = new Thickness(0, 0, 0, 8), Visibility = note == null ? Visibility.Collapsed : Visibility.Visible };
                    StackPanel strip = new StackPanel { Orientation = Orientation.Horizontal };
                    ScrollViewer strips = new ScrollViewer { Content = strip, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 8, 0, 0) };
                    Button add = new Button { Content = Rocka.Lang.L("juntar fotografias ou vídeo") };
                    // a poll goes in the place of the files, and only in a post of its own
                    Button ask = new Button { Content = Rocka.Lang.L("criar sondagem"), Margin = new Thickness(0, 8, 0, 0) };
                    Border asked = new Border { Margin = new Thickness(0, 8, 0, 0) };
                    Action draw = null;
                    draw = () =>
                    {
                        asked.Child = null;
                        if (poll != null) asked.Child = poll.Build(() => { poll = null; draw(); });
                        ask.Visibility = poll == null && pieces.Count == 0 && replyTo == null && quote == null ? Visibility.Visible : Visibility.Collapsed;
                        strip.Children.Clear();
                        foreach (Piece p in pieces) { Piece one = p; strip.Children.Add(Cell(one, async () => { pieces.Remove(one); draw(); await DropAsync(one); })); }
                        strips.Visibility = pieces.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                        add.Visibility = poll != null || pieces.Count >= MaxPhotos || pieces.Any(p => !p.IsPhoto) ? Visibility.Collapsed : Visibility.Visible;
                    };
                    add.Click += async (s, a) =>
                    {
                        FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                        foreach (string kind in Photos) picker.FileTypeFilter.Add(kind);
                        if (pieces.Count == 0) { picker.FileTypeFilter.Add(".gif"); foreach (string kind in Videos) picker.FileTypeFilter.Add(kind); }
                        bool out_ = false;
                        try { out_ = Take(pieces, await picker.PickMultipleFilesAsync()); } catch (Exception) { }
                        why.Text = out_ ? together : string.Empty;
                        why.Visibility = out_ ? Visibility.Visible : Visibility.Collapsed;
                        draw();
                    };
                    ask.Click += (s, a) => { poll = new PollEditor(); draw(); };
                    draw();

                    Grid foot = new Grid { Margin = new Thickness(0, 8, 0, 0), MinHeight = 32 };
                    foot.Children.Add(add);
                    foot.Children.Add(left);
                    StackPanel panel = new StackPanel();
                    panel.Children.Add(why);
                    panel.Children.Add(box);
                    if (quote != null)
                        panel.Children.Add(new TextBlock { Text = "@" + quote.Handle + ": " + quote.Text, FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)Application.Current.Resources["RkMuted"], Margin = new Thickness(0, 8, 0, 0) });
                    panel.Children.Add(strips);
                    panel.Children.Add(asked);
                    panel.Children.Add(foot);
                    panel.Children.Add(ask);
                    ContentDialog d = new ContentDialog
                    {
                        Title = community != null ? Rocka.Lang.L("Publicar em ") + community.Name : Rocka.Lang.L(replyTo != null ? "Responder" : quote != null ? "Citar" : "Publicar"), Content = panel,
                        PrimaryButtonText = Rocka.Lang.L(replyTo == null ? "publicar" : "responder"), SecondaryButtonText = Rocka.Lang.L("cancelar")
                    };
                    if (await ShowWhenFreeAsync(d) != ContentDialogResult.Primary) return false;
                    text = box.Text;
                    if (poll != null)
                    {
                        note = text.Trim().Length == 0 ? Rocka.Lang.L("Escreve a pergunta da sondagem.") : poll.Wrong();
                        if (note != null) continue;
                    }
                    if (text.Trim().Length == 0 && pieces.Count == 0) return false;
                    int session = XApi.Session;   // whose post this is
                    Windows.System.Display.DisplayRequest awake = null;
                    try
                    {
                        say(Rocka.Lang.L("a enviar..."));
                        // a video takes its time: with the screen off the phone would stop the app half way
                        if (pieces.Any(p => p.IsVideo)) try { awake = new Windows.System.Display.DisplayRequest(); awake.RequestActive(); } catch (Exception) { awake = null; }
                        foreach (Piece p in pieces) if (p.Ready == null) p.Ready = await ReadyAsync(p, say);
                        await XApi.PostAsync(text.Trim(), replyTo == null ? null : replyTo.Id, quote, pieces.Select(p => p.Ready).ToList(), say, community, poll == null ? null : await poll.CardAsync(), session);
                        say(Rocka.Lang.L(replyTo == null ? "Publicado." : "Resposta enviada."));
                        return true;
                    }
                    catch (XException ex) { say(string.Empty); if (ex.NeedsLogin) { _draft = text; _draftFor = about; if (Window.Current.Content is Frame) App.ToLogin(); else say(Rocka.Lang.L(ex.Message)); return false; } note = ex.Unsure ? ex.Message : Rocka.Lang.L("Não seguiu: ") + ex.Message; }
                    catch (Exception ex) { say(string.Empty); note = Rocka.Lang.L("Não seguiu: ") + Rocka.Falhas.Say(ex); }
                    finally { if (awake != null) try { awake.RequestRelease(); } catch (Exception) { } }
                    // it did not go: the window opens again with the same words and files, and why
                }
            }
            finally { _open = false; foreach (Piece p in pieces) await DropAsync(p); }
        }

        // the system shows one window of these at a time: this one waits for a question still open on the page
        private static async Task<ContentDialogResult> ShowWhenFreeAsync(ContentDialog d)
        {
            for (int tries = 0; ; tries++)
            {
                try { return await d.ShowAsync(); }
                catch (Exception) { if (tries >= 600) throw; }
                await Task.Delay(500);
            }
        }

        private static async Task<Upload> ReadyAsync(Piece p, Action<string> say)
        {
            if (p.IsPhoto) return new Upload { Bytes = await JpegAsync(p.File), Mime = "image/jpeg", Category = "tweet_image" };
            if (p.IsGif)
            {
                if ((await p.File.GetBasicPropertiesAsync()).Size > 15 * 1024 * 1024) throw new XException(Rocka.Lang.L("O X só aceita GIF até 15 MB."));
                return new Upload { File = p.File, Mime = "image/gif", Category = "tweet_gif" };
            }
            string doing = Rocka.Lang.L("a preparar o vídeo...");
            say(doing);
            StorageFile f = await VideoPrep.PrepareAsync(p.File, n => say(doing + " " + n + "%"));
            return new Upload { File = f, Mime = "video/mp4", Category = "tweet_video", Temporary = f != p.File };
        }

        private static async Task DropAsync(Piece p)
        {
            Upload u = p.Ready;
            p.Ready = null;
            if (u != null && u.Temporary) await VideoPrep.DropAsync(u.File);
        }

        // a file chosen, small, with the way to take it out
        private static FrameworkElement Cell(Piece p, Action remove)
        {
            Grid cell = new Grid { Width = 96, Height = 96, Margin = new Thickness(0, 0, 6, 0), Background = (Brush)Application.Current.Resources["CortanaLineBrush"] };
            Image shown = new Image { Stretch = Stretch.UniformToFill };
            cell.Children.Add(shown);
            if (!p.IsPhoto) cell.Children.Add(new Border
            {
                Background = (Brush)Application.Current.Resources["Brand"], Padding = new Thickness(6, 1, 6, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Child = new TextBlock { Text = p.IsGif ? "GIF" : Rocka.Lang.L("vídeo"), FontSize = 12, Foreground = new SolidColorBrush(Windows.UI.Colors.White) }
            });
            Button off = new Button { Content = "\uE711", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Width = 36, Height = 36, MinWidth = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Windows.UI.Color.FromArgb(170, 0, 0, 0)), Foreground = new SolidColorBrush(Windows.UI.Colors.White) };
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(off, Rocka.Lang.L("tirar"));
            off.Click += (s, e) => remove();
            cell.Children.Add(off);
            Task draw = ThumbAsync(p.File, shown, p.IsVideo);
            return cell;
        }

        private static async Task ThumbAsync(StorageFile file, Image into, bool video)
        {
            try
            {
                using (var thumb = await file.GetThumbnailAsync(video ? Windows.Storage.FileProperties.ThumbnailMode.VideosView : Windows.Storage.FileProperties.ThumbnailMode.PicturesView, 200))
                {
                    if (thumb == null) return;
                    BitmapImage small = new BitmapImage();
                    await small.SetSourceAsync(thumb);
                    into.Source = small;
                }
            }
            catch (Exception) { }   // no small picture to show: the file still goes
        }

        // turned the right way up, at most 2048 on the long side: what X shows, and a photo of the camera does not take minutes to go.
        // A new file is written, so where it was taken and with what phone do not go with it.
        private static async Task<Windows.Storage.Streams.IBuffer> JpegAsync(StorageFile file)
        {
            using (var input = await file.OpenReadAsync())
            {
                BitmapDecoder from = await BitmapDecoder.CreateAsync(input);
                double scale = Math.Min(1.0, 2048.0 / Math.Max(from.PixelWidth, from.PixelHeight));
                BitmapTransform to = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, Math.Round(from.PixelWidth * scale)), ScaledHeight = (uint)Math.Max(1, Math.Round(from.PixelHeight * scale)), InterpolationMode = BitmapInterpolationMode.Fant };
                SoftwareBitmap read;
                try { read = await from.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, to, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb); }
                // a picture whose colour profile cannot be applied (a screenshot, a PNG from an app): read as it is
                catch (Exception) { read = await from.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, to, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage); }
                using (SoftwareBitmap pixels = read)
                using (var output = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                {
                    BitmapPropertySet quality = new BitmapPropertySet();
                    quality.Add("ImageQuality", new BitmapTypedValue(0.88, Windows.Foundation.PropertyType.Single));
                    BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, quality);
                    enc.SetSoftwareBitmap(pixels);
                    await enc.FlushAsync();
                    output.Seek(0);
                    Windows.Storage.Streams.Buffer bytes = new Windows.Storage.Streams.Buffer((uint)output.Size);
                    return await output.ReadAsync(bytes, (uint)output.Size, Windows.Storage.Streams.InputStreamOptions.None);
                }
            }
        }

        private static InputScope Scope()
        {
            InputScope s = new InputScope();
            s.Names.Add(new InputScopeName { NameValue = InputScopeNameValue.Chat });
            return s;
        }
    }
}

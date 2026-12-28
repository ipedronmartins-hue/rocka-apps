using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;

namespace Xis
{
    // One post, the same in every list. What it does goes straight to X; a like or a repost shows at once and is taken back if X refuses.
    public sealed partial class TweetView : UserControl
    {
        /// <summary>Where a failure is told (set by the page that shows the list).</summary>
        public static Action<string> Say = s => { };

        public TweetView()
        {
            this.InitializeComponent();
            DataContextChanged += (s, e) => { DrawText(); BuildGallery(); BuildPoll(); };
            Loaded += (s, e) => { DrawText(); BuildPoll(); };   // back from its own page, where a long post was opened out
        }

        private DateTime _linkAt = DateTime.MinValue;

        private void DrawText()
        {
            Words.Inlines.Clear();
            Tweet t = Post;
            if (t == null) return;
            foreach (KeyValuePair<string, Uri> p in t.Shown())
            {
                Run run = new Run { Text = p.Key };
                if (p.Value == null) { Words.Inlines.Add(run); continue; }
                Uri to = p.Value;
                Hyperlink link = new Hyperlink { UnderlineStyle = UnderlineStyle.None, Foreground = (Brush)Application.Current.Resources["Brand"] };
                link.Inlines.Add(run);
                link.Click += async (s, e) => { _linkAt = DateTime.UtcNow; await OpenLinkAsync(to); };
                Words.Inlines.Add(link);
            }
        }

        // a post of X's opens here; the rest in our browser
        private static async Task OpenLinkAsync(Uri to)
        {
            string host = to.Host.ToLowerInvariant();
            if (host.StartsWith("www.")) host = host.Substring(4);
            Match post = host == "x.com" || host == "twitter.com" ? Regex.Match(to.AbsolutePath, "^/[^/]+/status/([0-9]+)") : Match.Empty;
            if (post.Success) { Root.Navigate(typeof(TweetPage), new TweetArgs { Id = post.Groups[1].Value }); return; }
            try { await Rocka.Links.OpenAsync(to); } catch (Exception ex) { Failed(ex); }
        }

        /// <summary>What the page keeps on both sides of a post: the pictures' height follows the width that is left.</summary>
        public double Inset { get; set; } = 28;

        // 2 to 4 pictures in X's grid: two side by side, one tall + two, or 2x2; one picture stays in PhotoBox
        private void BuildGallery()
        {
            Gallery.Children.Clear();
            Gallery.RowDefinitions.Clear();
            Gallery.ColumnDefinitions.Clear();
            Tweet t = Post;
            int n = t == null ? 0 : t.Media.Count;
            double w = Math.Max(200, Window.Current.Bounds.Width - Inset);
            if (t != null) PhotoBox.Height = t.PhotoRatio > 0 ? Math.Min(w * 1.25, Math.Round(w * t.PhotoRatio)) : Math.Round(w * 9 / 16);
            if (n < 2) { Gallery.Visibility = Visibility.Collapsed; PhotoBox.Visibility = t != null ? t.PhotoVisibility : Visibility.Collapsed; return; }
            PhotoBox.Visibility = Visibility.Collapsed;
            Gallery.Visibility = Visibility.Visible;
            Gallery.Height = Math.Round(w * 9 / 16);
            Gallery.ColumnDefinitions.Add(new ColumnDefinition());
            Gallery.ColumnDefinitions.Add(new ColumnDefinition());
            Gallery.RowDefinitions.Add(new RowDefinition());
            if (n > 2) Gallery.RowDefinitions.Add(new RowDefinition());
            for (int i = 0; i < n; i++)
            {
                MediaItem m = t.Media[i];
                Grid cell = new Grid { Margin = new Thickness(1), Background = (Brush)Application.Current.Resources["CortanaLineBrush"] };
                Uri u;
                if (Uri.TryCreate(m.Url, UriKind.Absolute, out u))
                    cell.Children.Add(new Image { Source = new Windows.UI.Xaml.Media.Imaging.BitmapImage(u) { DecodePixelWidth = n == 2 ? 240 : 200, DecodePixelType = Windows.UI.Xaml.Media.Imaging.DecodePixelType.Logical }, Stretch = Stretch.UniformToFill });
                if (m.IsVideo) cell.Children.Add(PlayGlyph());
                int col = i % 2, row = n == 2 ? 0 : i / 2;
                if (n == 3) { col = i == 0 ? 0 : 1; row = i == 2 ? 1 : 0; if (i == 0) Grid.SetRowSpan(cell, 2); }
                Grid.SetColumn(cell, col);
                Grid.SetRow(cell, row);
                int index = i;
                cell.Tapped += (s, e) => { e.Handled = true; OpenMedia(index); };
                cell.DoubleTapped += (s, e) => { e.Handled = true; };
                Gallery.Children.Add(cell);
            }
        }

        // ---- a poll: its answers to touch, or, once voted or over, how many chose each ----

        private void BuildPoll()
        {
            PollBox.Children.Clear();
            Tweet t = Post;
            Poll p = t == null ? null : t.Poll;
            PollBox.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
            if (p == null) return;
            bool open = p.Mine == 0 && !p.Over && !XApi.IsMine(t);   // one's own shows the votes, as on X
            long most = 0;
            foreach (Poll.Choice c in p.Choices) most = Math.Max(most, c.Votes);
            for (int i = 0; i < p.Choices.Count; i++)
            {
                int choice = i + 1;
                Poll.Choice c = p.Choices[i];
                TextBlock label = new TextBlock { Text = c.Label, FontFamily = new FontFamily("Segoe UI"), FontSize = 15, TextWrapping = TextWrapping.Wrap };
                if (open)
                {
                    Button b = new Button { Content = label, Style = (Style)Application.Current.Resources["W11Button"], HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40, BorderBrush = (Brush)Application.Current.Resources["Brand"], BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6), IsEnabled = !p.Voting };
                    Windows.UI.Xaml.Automation.AutomationProperties.SetName(b, c.Label);
                    b.Click += async (s, e) => await VoteAsync(t, choice);
                    PollBox.Children.Add(b);
                    continue;
                }
                int part = p.Percent(c);
                Grid row = new Grid { Margin = new Thickness(0, 0, 0, 6), MinHeight = 34 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(part, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - part, GridUnitType.Star) });
                bool ahead = c.Votes == most && most > 0;
                row.Children.Add(new Border { Background = (Brush)Application.Current.Resources[ahead ? "Brand" : "Muted"], Opacity = ahead ? 0.4 : 0.25, MinWidth = 4 });
                if (ahead) label.FontWeight = Windows.UI.Text.FontWeights.SemiBold;
                if (choice == p.Mine) label.Inlines.Add(new Run { Text = "  \uE73E", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13 });
                Grid words = new Grid { Padding = new Thickness(10, 6, 10, 7) };
                words.ColumnDefinitions.Add(new ColumnDefinition());
                words.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                words.Children.Add(label);
                TextBlock number = new TextBlock { Text = part + "%", FontFamily = new FontFamily("Segoe UI"), FontSize = 15, FontWeight = label.FontWeight, Margin = new Thickness(10, 0, 0, 0) };
                Grid.SetColumn(number, 1);
                words.Children.Add(number);
                Grid.SetColumnSpan(words, 2);
                row.Children.Add(words);
                PollBox.Children.Add(row);
            }
            PollBox.Children.Add(new TextBlock { Text = p.Foot, FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Foreground = (Brush)Application.Current.Resources["Muted"], TextWrapping = TextWrapping.Wrap });
        }

        private async Task VoteAsync(Tweet t, int choice)
        {
            Poll p = t.Poll;
            if (p == null || p.Voting) return;
            p.Voting = true;
            BuildPoll();
            try { await XApi.VoteAsync(t, choice); }
            catch (Exception ex) { Failed(ex); }
            p.Voting = false;
            if (Post == t) BuildPoll();   // the row may show another post by now
        }

        private static Border PlayGlyph()
        {
            return new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = (Brush)Application.Current.Resources["Brand"],
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18, Foreground = new SolidColorBrush(Windows.UI.Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) }
            };
        }

        private void OpenMedia(int index)
        {
            Tweet t = Post;
            if (t == null || t.Media.Count == 0) return;
            Root.Navigate(typeof(MediaPage), new MediaArgs { Post = t, Index = index });
        }

        private void Quote_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
            if (Post != null && !string.IsNullOrEmpty(Post.QuoteId)) Root.Navigate(typeof(TweetPage), new TweetArgs { Id = Post.QuoteId });
        }

        private Tweet Post { get { return DataContext as Tweet; } }

        private static Frame Root { get { return Window.Current.Content as Frame; } }

        private static void Failed(Exception ex)
        {
            XException x = ex as XException;
            if (x != null && x.NeedsLogin) { App.ToLogin(); return; }
            Say(Rocka.Falhas.Say(ex));
        }

        private void Open_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (Post != null && !(Root.Content is TweetPage && ((TweetPage)Root.Content).ShowsId == Post.Id)) Root.Navigate(typeof(TweetPage), Post);
        }

        // a long post opens out where it is; a short one (or one already open) opens on its own page
        private async void Text_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Tweet t = Post;
            if (t == null) return;
            // a touch on a link is the link's, whichever of the two events comes first
            await Task.Delay(60);
            if ((DateTime.UtcNow - _linkAt).TotalMilliseconds < 700 || Post != t) return;
            if (t.IsLong && !t.Expanded) { t.Expand(); DrawText(); e.Handled = true; return; }
            Open_Tapped(sender, e);
        }

        // the person's own page
        private void Author_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Tweet t = Post;
            if (t == null || string.IsNullOrEmpty(t.Handle)) return;
            ProfilePage here = Root.Content as ProfilePage;
            if (here != null && string.Equals(here.Handle, t.Handle, StringComparison.OrdinalIgnoreCase)) return;   // already there
            Root.Navigate(typeof(ProfilePage), t.Handle);
        }

        private void Reply_Click(object sender, RoutedEventArgs e)
        {
            // the number beside it is of replies: it opens them. On the post's own page there is nothing more to open, and it writes one
            TweetPage here = Root.Content as TweetPage;
            if (Post == null) return;
            if (here != null && here.ShowsId == Post.Id) here.Write();
            else Root.Navigate(typeof(TweetPage), Post);
        }

        private async void Like_Click(object sender, RoutedEventArgs e) { await LikeAsync(Post, !(Post != null && Post.Liked)); }

        private static async Task LikeAsync(Tweet t, bool on)
        {
            if (t == null) return;
            t.SetLiked(on);
            try { await XApi.LikeAsync(t, on); }
            catch (Exception ex) { t.SetLiked(!on); Failed(ex); }
        }

        private async void Repost_Click(object sender, RoutedEventArgs e)
        {
            Tweet t = Post;
            if (t == null) return;
            if (t.Reposted) { await RepostAsync(t, false); return; }
            // as on X: once as it is, or with words of one's own
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem same = new MenuFlyoutItem { Text = Rocka.Lang.L("republicar") };
            same.Click += async (s, a) => await RepostAsync(t, true);
            menu.Items.Add(same);
            MenuFlyoutItem quote = new MenuFlyoutItem { Text = Rocka.Lang.L("citar...") };
            quote.Click += async (s, a) => { try { await Compose.ShowAsync(null, m => Say(m), null, t); } catch (Exception ex) { Failed(ex); } };
            menu.Items.Add(quote);
            try { menu.ShowAt(sender as FrameworkElement); } catch (Exception) { }
        }

        private static async Task RepostAsync(Tweet t, bool on)
        {
            t.SetReposted(on);
            try { await XApi.RepostAsync(t, on); }
            catch (Exception ex) { t.SetReposted(!on); Failed(ex); }
        }

        private void Share_Click(object sender, RoutedEventArgs e)
        {
            Tweet t = Post;
            if (t == null) return;
            string url = "https://x.com/" + t.Handle + "/status/" + t.Id;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem save = new MenuFlyoutItem { Text = Rocka.Lang.L(t.Bookmarked ? "tirar dos guardados" : "guardar") };
            save.Click += async (s, a) =>
            {
                bool on = !t.Bookmarked;
                try { await XApi.BookmarkAsync(t, on); Say(Rocka.Lang.L(on ? "Guardado." : "Tirado dos guardados.")); }
                catch (Exception ex) { Failed(ex); }
            };
            menu.Items.Add(save);
            MenuFlyoutItem share = new MenuFlyoutItem { Text = Rocka.Lang.L("partilhar noutra app...") };
            share.Click += (s, a) => Rocka.Share.Link("@" + t.Handle + " no X", url);
            menu.Items.Add(share);
            MenuFlyoutItem copy = new MenuFlyoutItem { Text = Rocka.Lang.L("copiar a ligação") };
            copy.Click += (s, a) =>
            {
                DataPackage package = new DataPackage();
                package.SetText(url);
                Clipboard.SetContent(package);
                Say(Rocka.Lang.L("Ligação copiada."));
            };
            menu.Items.Add(copy);
            MenuFlyoutItem who = new MenuFlyoutItem { Text = Rocka.Lang.L("perfil de @") + t.Handle };
            who.Click += (s, a) => Root.Navigate(typeof(ProfilePage), t.Handle);
            menu.Items.Add(who);
            menu.Items.Add(new MenuFlyoutSeparator());
            if (XApi.IsMine(t))
            {
                MenuFlyoutItem drop = new MenuFlyoutItem { Text = Rocka.Lang.L("apagar") };
                drop.Click += async (s, a) => await DeleteAsync(t);
                menu.Items.Add(drop);
            }
            else AddPerson(menu, t.AuthorId, t.Handle);
            try { menu.ShowAt(sender as FrameworkElement); } catch (Exception) { }
        }

        private static async Task DeleteAsync(Tweet t)
        {
            try
            {
                if (!await AskAsync(Rocka.Lang.L("Apagar a publicação?"), Rocka.Lang.L("Desaparece do X e não se pode recuperar."), Rocka.Lang.L("apagar"))) return;
                await XApi.DeleteAsync(t);
                Say(Rocka.Lang.L("Publicação apagada."));
            }
            catch (Exception ex) { Failed(ex); }
        }

        /// <summary>Silence and block, or their opposites, for one person: in a post's menu and in their page's.</summary>
        internal static void AddPerson(MenuFlyout menu, string id, string handle)
        {
            bool muted = XApi.IsMuted(handle), blocked = XApi.IsBlocked(handle);
            MenuFlyoutItem lists = new MenuFlyoutItem { Text = Rocka.Lang.L("pôr numa lista...") };
            lists.Click += async (s, a) => await GroupsPage.ShowPersonAsync(id, handle);
            menu.Items.Add(lists);
            MenuFlyoutItem mute = new MenuFlyoutItem { Text = Rocka.Lang.L(muted ? "deixar de silenciar @" : "silenciar @") + handle };
            mute.Click += async (s, a) =>
            {
                try { await XApi.MuteAsync(id, handle, !muted); Say(Rocka.Lang.L(muted ? "Volta a aparecer nas tuas listas." : "Silenciado: deixa de aparecer nas tuas listas, e não fica a saber.")); }
                catch (Exception ex) { Failed(ex); }
            };
            menu.Items.Add(mute);
            MenuFlyoutItem block = new MenuFlyoutItem { Text = Rocka.Lang.L(blocked ? "desbloquear @" : "bloquear @") + handle };
            block.Click += async (s, a) => await BlockAsync(id, handle, !blocked);
            menu.Items.Add(block);
        }

        internal static async Task BlockAsync(string id, string handle, bool on)
        {
            try
            {
                if (on && !await AskAsync(Rocka.Lang.L("Bloquear @") + handle + "?", Rocka.Lang.L("Deixam de se seguir um ao outro, e as publicações desta conta saem das tuas listas."), Rocka.Lang.L("bloquear"))) return;
                await XApi.BlockAsync(id, handle, on);
                Say(Rocka.Lang.L(on ? "Conta bloqueada." : "Conta desbloqueada."));
            }
            catch (Exception ex) { Failed(ex); }
        }

        internal static async Task<bool> AskAsync(string title, string what, string yes)
        {
            ContentDialog d = new ContentDialog { Title = title, Content = new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap }, PrimaryButtonText = yes, SecondaryButtonText = Rocka.Lang.L("cancelar") };
            return await d.ShowAsync() == ContentDialogResult.Primary;
        }

        // one touch on the picture opens the post (a video plays there); two touches like it, with the heart, as in the app
        private int _tapSerial;

        private async void Photo_Tapped(object sender, TappedRoutedEventArgs e)
        {
            int serial = ++_tapSerial;
            await Task.Delay(260);
            if (serial == _tapSerial && Post != null) OpenMedia(0);   // the picture whole, or the video playing, full screen
        }

        private async void Photo_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            _tapSerial++;
            Heart(PhotoBox);
            if (Post != null && !Post.Liked) await LikeAsync(Post, true);
        }

        private static void Heart(Grid box)
        {
            TextBlock heart = new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 88, Foreground = new SolidColorBrush(Windows.UI.Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Opacity = 0,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5)
            };
            ScaleTransform scale = new ScaleTransform { ScaleX = 0.4, ScaleY = 0.4 };
            heart.RenderTransform = scale;
            box.Children.Add(heart);
            Storyboard story = new Storyboard();
            BackEase pop = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 };
            foreach (string axis in new[] { "ScaleX", "ScaleY" })
            {
                DoubleAnimation grow = new DoubleAnimation { To = 1, Duration = TimeSpan.FromMilliseconds(300), EasingFunction = pop };
                Storyboard.SetTarget(grow, scale);
                Storyboard.SetTargetProperty(grow, axis);
                story.Children.Add(grow);
            }
            DoubleAnimationUsingKeyFrames fade = new DoubleAnimationUsingKeyFrames();
            fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(120), Value = 0.95 });
            fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(650), Value = 0.95 });
            fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(900), Value = 0 });
            Storyboard.SetTarget(fade, heart);
            Storyboard.SetTargetProperty(fade, "Opacity");
            story.Children.Add(fade);
            story.Completed += (s, e) => box.Children.Remove(heart);
            story.Begin();
        }
    }

    public sealed class TweetArgs
    {
        public Tweet Post;
        public string Id;
    }
}

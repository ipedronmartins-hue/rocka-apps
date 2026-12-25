using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.UI.Composition;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Hosting;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;

namespace Rocka.Ui
{
    /// <summary>
    /// The panorama of Windows Phone (docs/design.md 19): panels side by side in a ScrollViewer, a picture behind that moves slower than
    /// they do, and one great title that moves a little faster than the picture and goes away while a list is read. The page owns the
    /// elements, written in its XAML; this moves them. It asks for nothing: the page hears which panel was reached (Arrived) and loads it.
    /// </summary>
    public sealed class Panorama
    {
        /// <summary>How much of the next panel shows at the edge.</summary>
        public const double Peek = 36;
#if DEBUG
        /// <summary>The last one made, for the pictures taken on the PC (Retratos).</summary>
        internal static WeakReference Last;
        internal ScrollViewer Host { get { return _pano; } }
#endif

        private readonly ScrollViewer _pano;
        private readonly Image _sky;
        private readonly TextBlock _title;
        private readonly FrameworkElement _titleRow;
        private readonly FrameworkElement[] _panels;
        private readonly string _picture;
        private int _wanted = -1;

        /// <summary>The panel in sight, and the one the Back button returns to before it leaves the app.</summary>
        public int Panel { get; private set; }
        public int Home { get; private set; }

        /// <summary>The panels have another width (the app opened with the phone on its side): tiles cut for the old one are drawn again.</summary>
        public Action Resized = () => { };
        /// <summary>A panel was reached: the first time, again on coming back to the page, and at each swipe.</summary>
        public Action<int> Arrived = p => { };
        /// <summary>The title row went away (false) or came back (true): a page with bars of its own moves them along.</summary>
        public Action<bool> TitleShown = s => { };
        public Action<string> Trace = s => { };

        /// <summary>The width inside a panel: the window, less the next panel's edge and the 14 px of the left margin.</summary>
        public static double ColumnWidth { get { return Math.Max(200, WindowWidth - Peek - 14); } }
        private static double WindowWidth
        {
            get
            {
#if DEBUG
                FrameworkElement all = Window.Current.Content as FrameworkElement;   // the photo tours make a phone's width inside a larger window
                if (all != null && !double.IsNaN(all.Width)) return all.Width;
#endif
                return Window.Current.Bounds.Width;
            }
        }

        /// <param name="pano">A ScrollViewer with a horizontal StackPanel of the panels; its snap points are set here.</param>
        /// <param name="sky">The picture, in a Canvas behind everything.</param>
        /// <param name="title">The great title, in a Canvas inside titleRow.</param>
        /// <param name="picture">The picture's ms-appx address, its dark veil already painted in.</param>
        public Panorama(ScrollViewer pano, Image sky, TextBlock title, FrameworkElement titleRow, string picture, params FrameworkElement[] panels)
        {
#if DEBUG
            Last = new WeakReference(this);
#endif
            _pano = pano; _sky = sky; _title = title; _titleRow = titleRow; _picture = picture; _panels = panels;
            pano.HorizontalSnapPointsType = SnapPointsType.MandatorySingle;
            pano.HorizontalSnapPointsAlignment = SnapPointsAlignment.Near;
            pano.RenderTransform = _move;
            double cut = ColumnWidth;   // the width the first tiles are made for
            pano.SizeChanged += (s, e) =>
            {
                double w = e.NewSize.Width;
                if (w <= 0 || Math.Abs(w - e.PreviousSize.Width) < 0.5) return;   // only the height changed: the title row went away or came back
                for (int i = 0; i < _panels.Length; i++) _panels[i].Width = i < _panels.Length - 1 ? w - Peek : w;
                PlaceSky(w);
                Restore(_wanted >= 0 ? _wanted : Panel);
                if (Math.Abs(ColumnWidth - cut) > 0.5) { cut = ColumnWidth; Resized(); }
            };
            pano.ViewChanged += (s, e) =>
            {
                if (e.IsIntermediate) return;
                if (_pano.HorizontalSnapPointsType != SnapPointsType.MandatorySingle) _pano.HorizontalSnapPointsType = SnapPointsType.MandatorySingle;
                if (_wanted < 0) Arrive(Nearest(_pano.HorizontalOffset));   // where the swipe stopped
            };
            // the page comes back into the tree: the parallax is tied again, and the panel is the one that was left
            // a hub stands upright: its tiles are cut for the width of the phone held that way. The other pages turn as before
            pano.Loaded += (s, e) => { Upright(true); Aparencia.Mudou += Changed; };
            pano.Unloaded += (s, e) => { Upright(false); Aparencia.Mudou -= Changed; };
            pano.Loaded += (s, e) => { if (_pano.ActualWidth > 0) { PlaceSky(_pano.ActualWidth); Restore(_wanted >= 0 ? _wanted : Panel); } };
        }

        private static void Upright(bool only)
        {
            try { Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = only ? Windows.Graphics.Display.DisplayOrientations.Portrait : Windows.Graphics.Display.DisplayOrientations.None; }
            catch (Exception) { }
        }

        // ---- the picture and the title behind the panels ----

        private void PlaceSky(double w)
        {
            _sky.Width = w * 1.9;
            _sky.Height = Math.Max(Window.Current.Bounds.Height, 400);
            if (_sky.Source == null) Paint();
            try
            {
                double travel = (_panels.Length - 1) * (w - Peek);   // from the first panel to the last
                if (travel <= 0) return;
                CompositionPropertySet scroll = ElementCompositionPreview.GetScrollViewerManipulationPropertySet(_pano);
                Follow(scroll, _sky, travel, (_sky.Width - w) / travel);
                Follow(scroll, _title, travel, Math.Max(120, _title.ActualWidth - w * 0.6) / travel);
            }
            catch (Exception ex) { Trace("paralaxe: " + ex.Message); }   // without it the hub is the same, only still
        }

        /// <summary>
        /// The picture behind the hub. In an app on the 1709 look it follows the person's choice (Aparencia): none, the app's own, or
        /// their photo, made fainter by letting the opaque page show through (the veil); otherwise the app's own, as before.
        /// </summary>
        private void Paint()
        {
            if (!Aparencia.Ativa) { _sky.Source = new BitmapImage(new Uri(_picture)) { DecodePixelHeight = Small ? 700 : 900 }; return; }
            _sky.Opacity = Aparencia.OpacidadeDoCeu;
            if (Aparencia.Fundo == Aparencia.FundoNenhum || _sky.Opacity <= 0) { _sky.Source = null; _sky.Visibility = Visibility.Collapsed; return; }
            _sky.Visibility = Visibility.Visible;
            if (Aparencia.Fundo == Aparencia.FundoApp) _sky.Source = new BitmapImage(new Uri(_picture)) { DecodePixelHeight = Small ? 700 : 900 };
            else _sky.Source = Aparencia.Imagem();
        }

        // heard only while the hub is on screen, so a page that is left is never held by the shared event
        private void Changed() { _sky.Source = null; Paint(); }

        // The compositor follows the panels' scrolling and moves the layer itself: nothing runs on the app's thread while the finger drags.
        // "Translation" and not "Offset": the layout writes Offset itself and would undo the move. Held at the two ends, so a pull past the
        // first or the last panel never shows the edge of the picture.
        private static void Follow(CompositionPropertySet scroll, UIElement element, double travel, double share)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            Visual visual = ElementCompositionPreview.GetElementVisual(element);
            // the vector is written in the expression: the app's own Vector3 type is not the one the system expects
            ExpressionAnimation move = visual.Compositor.CreateExpressionAnimation("Vector3(Clamp(scroll.Translation.X, -travel, 0) * share, 0, 0)");
            move.SetReferenceParameter("scroll", scroll);
            move.SetScalarParameter("travel", (float)travel);
            move.SetScalarParameter("share", (float)share);
            visual.StartAnimation("Translation", move);
        }

        /// <summary>A 1 GB phone: pictures are decoded smaller.</summary>
        public static bool Small
        {
            get { try { return Windows.System.MemoryManager.AppMemoryUsageLimit < 400UL * 1024 * 1024; } catch (Exception) { return false; } }
        }

        // ---- going from panel to panel ----

        private double OffsetOf(int panel) { return panel * Math.Max(0, _pano.ActualWidth - Peek); }

        private int Nearest(double offset)
        {
            double step = Math.Max(1, _pano.ActualWidth - Peek);
            return Math.Max(0, Math.Min(_panels.Length - 1, (int)Math.Round(offset / step)));
        }

        // put straight at a panel, once the new widths have been laid out
        private void Restore(int panel)
        {
            _wanted = panel;
            Task later = _pano.Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
            {
                if (_wanted < 0 || _pano.ActualWidth <= 0) return;
                int to = _wanted;
                _wanted = -1;
                _pano.UpdateLayout();
                _pano.ChangeView(OffsetOf(to), null, null, true);
                Arrive(to);
            }).AsTask();
        }

        /// <summary>Goes to a panel. asHome: a tile or a notice opened the app there, and Back leaves from there.</summary>
        public void Show(int panel, bool asHome = false)
        {
            if (panel < 0 || panel >= _panels.Length) return;
            if (asHome) Home = panel;
            if (_pano.ActualWidth <= 0) { _wanted = panel; return; }   // not laid out yet: SizeChanged goes there
            // "one panel for each swipe" would also stop this jump at the next panel: lifted until it has arrived
            if (Math.Abs(OffsetOf(panel) - _pano.HorizontalOffset) > 1) _pano.HorizontalSnapPointsType = SnapPointsType.Mandatory;
            _pano.ChangeView(OffsetOf(panel), null, null, false);
            Arrive(panel);
        }

        /// <summary>Where the next opening lands, without moving now (the page is not in sight, or not laid out yet).</summary>
        public void StartAt(int panel, bool asHome)
        {
            if (panel < 0 || panel >= _panels.Length) return;
            if (asHome) Home = panel;
            if (_pano.ActualWidth <= 0) Panel = panel;
            _wanted = panel;
        }

        /// <summary>The Back button: to the home panel. False when already there, and the app is left.</summary>
        public bool Back()
        {
            if (Panel == Home) return false;
            Show(Home);
            return true;
        }

        private void Arrive(int panel)
        {
            if (panel != Panel) { ShowTitle(true); _run = 0; }   // another panel: the great title is in sight again
            Panel = panel;
            Arrived(panel);
        }

        // ---- more screen: the great title goes away while scrolling down, and comes back scrolling up ----

        private readonly HashSet<DependencyObject> _hooked = new HashSet<DependencyObject>();
        private readonly TranslateTransform _move = new TranslateTransform();
        private bool _hidden;
        private double _run;

        /// <summary>A list (once loaded) or a ScrollViewer whose reading hides the title.</summary>
        public void Watch(FrameworkElement list)
        {
            Action hook = () =>
            {
                ScrollViewer viewer = list as ScrollViewer ?? Find<ScrollViewer>(list);
                if (viewer == null || !_hooked.Add(viewer)) return;
                double last = viewer.VerticalOffset;   // each list keeps its own place
                viewer.ViewChanged += (s, e) =>
                {
                    double offset = viewer.VerticalOffset, delta = offset - last;
                    last = offset;
                    if (Math.Abs(delta) < 0.5) return;
                    if ((delta > 0) != (_run > 0)) _run = 0;   // the direction changed: counting starts again
                    _run += delta;
                    // not near the end of a short list: the room the title leaves would push it back and the title would blink
                    if (!_hidden && _run > 48 && offset > 90 && viewer.ScrollableHeight - offset > _titleRow.ActualHeight + 48) ShowTitle(false);
                    else if (_hidden && (_run < -28 || offset < 24)) ShowTitle(true);
                };
            };
            list.Loaded += (s, e) => hook();
            hook();
        }

        public void ShowTitle(bool shown)
        {
            if (_hidden == !shown) return;
            _hidden = !shown;
            _run = 0;
            double h = _titleRow.ActualHeight > 0 ? _titleRow.ActualHeight : 64;
            // the panels grow below the page edge and slide up over the title row (a move of the picture, not of the layout: it is smooth)
            if (!shown) _pano.Margin = new Thickness(0, 0, 0, -h);
            _titleRow.IsHitTestVisible = shown;
            Duration length = new Duration(TimeSpan.FromMilliseconds(260));
            DoubleAnimation move = new DoubleAnimation { To = shown ? 0 : -h, Duration = length, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Storyboard.SetTarget(move, _move);
            Storyboard.SetTargetProperty(move, "Y");
            DoubleAnimation fade = new DoubleAnimation { To = shown ? 1 : 0, Duration = length };
            Storyboard.SetTarget(fade, _titleRow);
            Storyboard.SetTargetProperty(fade, "Opacity");
            Storyboard story = new Storyboard();
            story.Children.Add(move);
            story.Children.Add(fade);
            // back in place: the extra room below the page edge is given back only when the slide has ended
            story.Completed += (s, e) => { if (!_hidden) _pano.Margin = new Thickness(0); };
            story.Begin();
            TitleShown(shown);
        }

        public static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(root, i);
                T t = c as T ?? Find<T>(c);
                if (t != null) return t;
            }
            return null;
        }
    }

    /// <summary>The squares of a panel: a picture with its words at the foot, or a flat colour with a sign or a phrase.</summary>
    public static class HubTiles
    {
        private static readonly FontFamily Segoe = new FontFamily("Segoe UI");
        private static readonly Brush White = new SolidColorBrush(Windows.UI.Colors.White);
        private static object Res(string key) { return Application.Current.Resources[key]; }

        /// <summary>A picture (or, until it comes, the initial on the colour), the name and a line at its foot, the mark in the corner.</summary>
        public static Button Picture(ImageSource picture, double width, double height, string head, string line, bool isNew, Brush back, Brush accent)
        {
            head = head ?? string.Empty;
            double side = Math.Min(width, height);
            bool large = side > 110;
            Grid box = new Grid { Width = width, Height = height, Background = back };
            box.Children.Add(new TextBlock
            {
                Text = head.Length == 0 ? string.Empty : head.Substring(0, char.IsHighSurrogate(head[0]) && head.Length > 1 ? 2 : 1).ToUpperInvariant(),
                FontFamily = Segoe, FontWeight = Windows.UI.Text.FontWeights.Light, FontSize = side * 0.45, Foreground = White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, side * 0.15)
            });
            if (picture != null) box.Children.Add(new Image { Source = picture, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            if (head.Length > 0 || !string.IsNullOrEmpty(line))
            {
                StackPanel words = new StackPanel();
                words.Children.Add(new TextBlock
                {
                    Text = head, FontFamily = Segoe, FontWeight = line != null ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal, FontSize = large ? 16 : 13,
                    Foreground = White, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (!string.IsNullOrEmpty(line))
                    words.Children.Add(new TextBlock { Text = line, FontFamily = Segoe, FontSize = 14, LineHeight = 18, Foreground = White, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
                box.Children.Add(new Border { Background = (Brush)Res("HubShade"), VerticalAlignment = VerticalAlignment.Bottom, Padding = large ? new Thickness(10, 34, 10, 7) : new Thickness(6, 18, 6, 4), Child = words });
            }
            if (isNew) Mark(box, null, accent);
            return Touchable(box, head + (string.IsNullOrEmpty(line) ? string.Empty : ", " + line));
        }

        /// <summary>A person: a round picture (the initial on the colour until it comes) inside a ring when there is one, the words under it, a dot when something is new.</summary>
        public static Button Round(ImageSource picture, double size, string head, string line, Brush ring, double thick, Brush back, Brush dot)
        {
            head = head ?? string.Empty;
            bool large = size > 110;
            double gap = ring == null ? 0 : large ? 7 : 5;
            Grid face = new Grid { Width = size, Height = size };
            if (ring != null) face.Children.Add(new Ellipse { Stroke = ring, StrokeThickness = thick });
            face.Children.Add(new Ellipse { Fill = back, Margin = new Thickness(gap) });
            face.Children.Add(new TextBlock
            {
                Text = head.Length == 0 ? string.Empty : head.Substring(0, char.IsHighSurrogate(head[0]) && head.Length > 1 ? 2 : 1).ToUpperInvariant(),
                FontFamily = Segoe, FontWeight = Windows.UI.Text.FontWeights.Light, FontSize = size * 0.38, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });
            if (picture != null) face.Children.Add(new Ellipse { Fill = new ImageBrush { ImageSource = picture, Stretch = Stretch.UniformToFill }, Margin = new Thickness(gap) });
            if (dot != null) face.Children.Add(new Ellipse { Fill = dot, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, size * 0.07, size * 0.07, 0) });
            return Under(face, size, head, line, head + (string.IsNullOrEmpty(line) ? string.Empty : ", " + line), dot != null);
        }

        /// <summary>A sign on a round colour, with a word under it.</summary>
        public static Button RoundSign(double size, string text, double letters, Brush back, string word, string name)
        {
            Grid face = new Grid { Width = size, Height = size };
            face.Children.Add(new Ellipse { Fill = back, Margin = new Thickness(5) });
            face.Children.Add(new TextBlock { Text = text, FontFamily = Segoe, FontWeight = Windows.UI.Text.FontWeights.Light, FontSize = letters, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
            return Under(face, size, word, null, name, false);
        }

        private static Button Under(Grid face, double size, string head, string line, string name, bool strong)
        {
            StackPanel all = new StackPanel { Children = { face } };
            all.Children.Add(new TextBlock
            {
                Text = head, FontFamily = Segoe, FontSize = size > 110 ? 16 : 13, FontWeight = strong ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal,
                MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 1, 0, 0)
            });
            if (!string.IsNullOrEmpty(line)) all.Children.Add(new TextBlock { Text = line, FontFamily = Segoe, FontSize = 14, Opacity = 0.75, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center });
            return Touchable(new Grid { Width = size, Children = { all } }, name);
        }

        /// <summary>The accent in the corner: a plain square, or the count when there is one.</summary>
        public static void Mark(Grid box, string count, Brush accent)
        {
            bool large = Math.Min(box.Width, box.Height) > 110;
            if (string.IsNullOrEmpty(count))
            {
                double size = large ? 22 : 12;
                box.Children.Add(new Rectangle { Fill = accent, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top });
                return;
            }
            box.Children.Add(new Border
            {
                Background = accent, MinWidth = 28, Height = 28, Padding = new Thickness(6, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = count, FontFamily = Segoe, FontSize = 14, FontWeight = Windows.UI.Text.FontWeights.SemiBold, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
        }

        /// <summary>A phrase in large thin letters with a small line under it; over a picture when there is one.</summary>
        public static Button Words(ImageSource picture, double width, double height, string head, string line, double size, Brush back, int lines = 2)
        {
            Grid box = new Grid { Width = width, Height = height, Background = back };
            if (picture != null)
            {
                box.Children.Add(new Image { Source = picture, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                box.Children.Add(new Rectangle { Fill = (Brush)Res("HubShade") });
            }
            StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 8) };
            words.Children.Add(new TextBlock
            {
                Text = head ?? string.Empty, FontFamily = Segoe, FontWeight = Windows.UI.Text.FontWeights.Light, FontSize = size, LineHeight = Math.Round(size * 1.18), LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Foreground = White, TextWrapping = TextWrapping.Wrap, MaxLines = lines, TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrEmpty(line)) words.Children.Add(new TextBlock { Text = line, FontFamily = Segoe, FontSize = 14, Foreground = White, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
            box.Children.Add(words);
            return Touchable(box, (head ?? string.Empty) + (string.IsNullOrEmpty(line) ? string.Empty : ", " + line));
        }

        /// <summary>A flat tile with one sign in the middle.</summary>
        public static Button Sign(double side, string text, double size, Brush back, string name)
        {
            Grid box = new Grid { Width = side, Height = side, Background = back };
            box.Children.Add(new TextBlock
            {
                Text = text, FontFamily = Segoe, FontWeight = Windows.UI.Text.FontWeights.Light, FontSize = size, Foreground = White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4)
            });
            return Touchable(box, name);
        }

        /// <summary>A button that gives under the finger as on Start, 6 px from its neighbours, with its spoken name.</summary>
        public static Button Touchable(Grid box, string name)
        {
            Button tile = new Button { Style = (Style)Res("HubTile"), Content = box, Margin = new Thickness(0, 0, 6, 6) };
            AutomationProperties.SetName(tile, name ?? string.Empty);
            return tile;
        }

        public static void Span(Button tile, int columns, int rows)
        {
            VariableSizedWrapGrid.SetColumnSpan(tile, columns);
            VariableSizedWrapGrid.SetRowSpan(tile, rows);
        }
    }

    /// <summary>
    /// The page turn of Windows Phone: a page swings in from its left edge, from one side when going on and from the other when coming back.
    /// One projection on the whole page, run by the compositor and taken off as soon as it ends. Not done where the person turned the
    /// system's animations off, nor on the pages named (one with a web page inside does not turn).
    /// </summary>
    public static class Turnstile
    {
        public static void Attach(Frame frame, params Type[] still)
        {
            bool wanted = true;
            try { wanted = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled; } catch (Exception) { }
            if (!wanted) return;
            frame.Navigated += (s, e) =>
            {
                FrameworkElement page = e.Content as FrameworkElement;
                if (page == null || Array.IndexOf(still, page.GetType()) >= 0) return;
                PlaneProjection turn = new PlaneProjection { CenterOfRotationX = 0, RotationY = e.NavigationMode == NavigationMode.Back ? 50 : -80 };
                page.Projection = turn;
                DoubleAnimation swing = new DoubleAnimation { To = 0, Duration = new Duration(TimeSpan.FromMilliseconds(330)), EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 } };
                Storyboard.SetTarget(swing, turn);
                Storyboard.SetTargetProperty(swing, "RotationY");
                Storyboard story = new Storyboard();
                story.Children.Add(swing);
                story.Completed += (a, b) => { if (page.Projection == turn) page.Projection = null; };
                story.Begin();
            };
        }
    }
}

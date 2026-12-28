#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Automation.Provider;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Rocka.Ui
{
    /// <summary>
    /// Pictures of the app on the PC, only in Debug builds: with LocalState\demo.txt there (tools\shots.py writes it) the app takes the
    /// theme and the language asked for, follows the script one line at a time and leaves PNG files in LocalState\shots. Lines:
    /// theme=1 dark, 2 light | lang=en | wait=ms | shot=name | panel=n | tap=name or text | slide=name,value | page=Type or Type,text | back | scroll=px | size=width,height.
    /// The words of the invented rows are swapped with LocalState\demo-words.txt ("português TAB English") just before each picture.
    /// </summary>
    public static class Retratos
    {
        private static string[] _script;
        private static readonly Dictionary<string, string> _words = new Dictionary<string, string>(StringComparer.Ordinal);

        private static string Dir { get { return ApplicationData.Current.LocalFolder.Path; } }
        public static bool On { get { return _script != null; } }

        /// <summary>The theme asked for, or -1.</summary>
        public static int Read()
        {
            int theme = -1;
            try
            {
                ApplicationData.Current.LocalSettings.Values.Remove("demo-lang");
                string path = Path.Combine(Dir, "demo.txt");
                if (!File.Exists(path)) return theme;
                _script = File.ReadAllLines(path);
                foreach (string line in _script)
                {
                    if (line.StartsWith("theme=", StringComparison.Ordinal)) theme = int.Parse(line.Substring(6));
                    if (line.StartsWith("lang=", StringComparison.Ordinal)) ApplicationData.Current.LocalSettings.Values["demo-lang"] = line.Substring(5);
                }
                path = Path.Combine(Dir, "demo-words.txt");
                if (File.Exists(path))
                    foreach (string line in File.ReadAllLines(path))
                    {
                        int tab = line.IndexOf('\t');
                        if (tab > 0) _words[line.Substring(0, tab)] = line.Substring(tab + 1);
                    }
            }
            catch (Exception) { }
            return theme;
        }

        public static async void Run(Frame frame)
        {
            if (_script == null) return;
            var view = Windows.UI.ViewManagement.ApplicationView.GetForCurrentView();
            view.SetPreferredMinSize(new Windows.Foundation.Size(320, 500));
            await Task.Delay(700);
            view.TryResizeView(new Windows.Foundation.Size(360, 640));
            foreach (string line in _script)
            {
                int at = line.IndexOf('=');
                string verb = at < 0 ? line.Trim() : line.Substring(0, at), what = at < 0 ? string.Empty : line.Substring(at + 1);
                try
                {
                    if (verb == "wait") await Task.Delay(int.Parse(what));
                    else if (verb == "shot") await ShotAsync(what);
                    else if (verb == "panel") Panel(frame, int.Parse(what));
                    else if (verb == "tap") Tap(what);
                    else if (verb == "slide") { string[] s = what.Split(','); All(Window.Current.Content).OfType<Slider>().First(x => x.Name == s[0]).Value = double.Parse(s[1]); }
                    else if (verb == "size") { string[] s = what.Split(','); view.TryResizeView(new Windows.Foundation.Size(double.Parse(s[0]), 600)); frame.HorizontalAlignment = HorizontalAlignment.Left; frame.VerticalAlignment = VerticalAlignment.Top; frame.Width = double.Parse(s[0]); frame.Height = double.Parse(s[1]); }
                    else if (verb == "row") Row(what);
                    else if (verb == "type") { string[] s = what.Split(new[] { ',' }, 2); All(Window.Current.Content).OfType<TextBox>().First(x => x.Name == s[0]).Text = s[1]; }
                    else if (verb == "file") { string[] s = what.Split(new[] { ',' }, 2); File.WriteAllText(Path.Combine(Dir, s[0]), s[1]); }
                    // item=ListName,2 : a touch on the third row of that list, as the system's own accessibility does it
                    else if (verb == "item")
                    {
                        string[] s = what.Split(new[] { ',' }, 2);
                        ListView list = All(Window.Current.Content).OfType<ListView>().First(x => x.Name == s[0]);
                        var peer = Windows.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(list).GetChildren().OfType<Windows.UI.Xaml.Automation.Peers.ListViewItemDataAutomationPeer>().Skip(int.Parse(s[1])).First();
                        ((Windows.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Windows.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
                    }
                    else if (verb == "open") await Windows.System.Launcher.LaunchUriAsync(new Uri(what));   // as another app would ask
                    else if (verb == "back") { if (frame.CanGoBack) frame.GoBack(); }
                    else if (verb == "scroll") VisualTreeHelper.GetOpenPopups(Window.Current).Select(p => p.Child).OfType<Grid>().Cast<UIElement>().Concat(new[] { Window.Current.Content }).SelectMany(All).OfType<ScrollViewer>().Where(s => s.ScrollableHeight > 0).OrderByDescending(s => s.ActualHeight).FirstOrDefault()?.ChangeView(null, double.Parse(what), null, true);
                    else if (verb == "page")
                    {
                        string[] p = what.Split(new[] { ',' }, 2);
                        frame.Navigate(Application.Current.GetType().GetTypeInfoAssembly().GetType(p[0]), p.Length > 1 ? p[1] : null);
                    }
                }
                catch (Exception ex) { Note(line + ": " + ex.GetType().Name + " " + ex.Message); }
            }
            try { File.WriteAllText(Path.Combine(Dir, "shots-done.txt"), Window.Current.Bounds.Width + "x" + Window.Current.Bounds.Height); } catch (Exception) { }
        }

        private static System.Reflection.Assembly GetTypeInfoAssembly(this Type t) { return System.Reflection.IntrospectionExtensions.GetTypeInfo(t).Assembly; }

        private static void Note(string text) { try { File.AppendAllText(Path.Combine(Dir, "shots-error.txt"), text + "\r\n"); } catch (Exception) { } }

        private static IEnumerable<DependencyObject> All(DependencyObject root)
        {
            if (root == null) yield break;
            yield return root;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++) foreach (DependencyObject d in All(VisualTreeHelper.GetChild(root, i))) yield return d;
        }

        // the panorama by its panel, or the pivot by its page
        private static void Panel(Frame frame, int n)
        {
            if (Panorama.Last != null && Panorama.Last.IsAlive && frame.Content == PageOf(((Panorama)Panorama.Last.Target).Host)) { ((Panorama)Panorama.Last.Target).Show(n); return; }
            Pivot pivot = All(frame).OfType<Pivot>().FirstOrDefault();
            if (pivot != null) { pivot.SelectedIndex = n; return; }
            FlipView flip = All(frame).OfType<FlipView>().FirstOrDefault(); if (flip != null) flip.SelectedIndex = n;
        }

        // the first row of a list that is a story or a post, touched
        private static void Row(string list)
        {
            ListView l = All(Window.Current.Content).OfType<ListView>().First(x => x.Name == list);
            ListViewItem row = All(l).OfType<ListViewItem>().First();
            IInvokeProvider invoke = FrameworkElementAutomationPeer.CreatePeerForElement(l).GetPattern(PatternInterface.Invoke) as IInvokeProvider;
            AutomationPeer data = new ListViewItemDataAutomationPeer(l.ItemFromContainer(row), (ListViewBaseAutomationPeer)FrameworkElementAutomationPeer.CreatePeerForElement(l));
            invoke = data.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
            if (invoke != null) invoke.Invoke(); else Note("row: " + list + " cannot be touched");
        }

        private static object PageOf(DependencyObject d)
        {
            while (d != null && !(d is Page)) d = VisualTreeHelper.GetParent(d);
            return d;
        }

        private static void Tap(string what)
        {
            IEnumerable<DependencyObject> all = All(Window.Current.Content);
            foreach (var p in VisualTreeHelper.GetOpenPopups(Window.Current)) all = all.Concat(All(p.Child));
            Page bar = all.OfType<Page>().LastOrDefault();   // the bar at the bottom hangs outside the page
            if (bar != null && bar.BottomAppBar != null) all = all.Concat(All(bar.BottomAppBar));
            foreach (ButtonBaseLike b in all.OfType<Windows.UI.Xaml.Controls.Primitives.ButtonBase>().Select(x => new ButtonBaseLike { It = x }))
                if (b.It.Name == what || (b.It.Content as string) == what || (b.It is AppBarButton && ((AppBarButton)b.It).Label == what) || Windows.UI.Xaml.Automation.AutomationProperties.GetName(b.It).StartsWith(what, StringComparison.Ordinal))
                {
                    AutomationPeer peer = FrameworkElementAutomationPeer.CreatePeerForElement(b.It);
                    IInvokeProvider invoke = peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
                    if (invoke != null) { invoke.Invoke(); return; }
                }
            // a row of a list
            foreach (Windows.UI.Xaml.Controls.Primitives.SelectorItem row in all.OfType<Windows.UI.Xaml.Controls.Primitives.SelectorItem>())
                if (All(row).OfType<TextBlock>().Any(t => t.Text.StartsWith(what, StringComparison.Ordinal)))
                {
                    AutomationPeer peer = FrameworkElementAutomationPeer.CreatePeerForElement(row);
                    IInvokeProvider invoke = peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
                    if (invoke != null) { invoke.Invoke(); return; }
                }
            Note("tap: " + what + " not found");
        }

        private sealed class ButtonBaseLike { public Windows.UI.Xaml.Controls.Primitives.ButtonBase It; }

        private static void Swap()
        {
            if (_words.Count == 0) return;
            foreach (TextBlock t in All(Window.Current.Content).OfType<TextBlock>())
            {
                string to;
                if (t.Inlines.Count <= 1) { if (_words.TryGetValue(t.Text, out to)) t.Text = to; }
                else foreach (var run in t.Inlines.OfType<Windows.UI.Xaml.Documents.Run>()) if (_words.TryGetValue(run.Text, out to)) run.Text = to;
            }
        }

        private static async Task ShotAsync(string name)
        {
            Swap();
            // no keyboard rectangles: on the phone nobody sees them
            foreach (Control c in All(Window.Current.Content).OfType<Control>()) c.UseSystemFocusVisuals = false;
            Frame frame = Window.Current.Content as Frame;
            // painted from edge to edge, or the picture is cut to what the page draws
            if (frame != null && frame.Background == null) frame.Background = new SolidColorBrush(Aparencia.Escuro ? Windows.UI.Colors.Black : Windows.UI.Colors.White);
            // cut at the window's edge: a hub draws past it on both sides
            Page page = frame != null ? frame.Content as Page : null;
            if (page != null) page.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, frame.ActualWidth, frame.ActualHeight) };
            await Task.Delay(250);
            RenderTargetBitmap rtb = new RenderTargetBitmap();
            // a sheet is a popup over the page: the picture is of the sheet
            UIElement sheet = VisualTreeHelper.GetOpenPopups(Window.Current).Select(p => p.Child).OfType<Grid>().Where(g => g.ActualHeight > 300).FirstOrDefault();
            // the bar at the foot lives in a popup too
            if (page != null && page.BottomAppBar != null) sheet = null;
            // a question on the page: the picture is of the question
            UIElement question = VisualTreeHelper.GetOpenPopups(Window.Current).Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();
            if (question != null) sheet = question;
            if (sheet != null) page = null;
            await rtb.RenderAsync(sheet ?? Window.Current.Content, 720, 0);
            byte[] shot = (await rtb.GetPixelsAsync()).ToArray();
            // the bar at the foot is drawn in a layer of its own, which the picture of the page leaves out
            if (page != null && page.BottomAppBar != null && page.BottomAppBar.Visibility == Visibility.Visible && page.BottomAppBar.ActualHeight > 0)
            {
                RenderTargetBitmap foot = new RenderTargetBitmap();
                await foot.RenderAsync(page.BottomAppBar, 720, 0);
                byte[] bar = (await foot.GetPixelsAsync()).ToArray();
                int w = Math.Min(rtb.PixelWidth, foot.PixelWidth), top = rtb.PixelHeight - foot.PixelHeight;
                for (int y = Math.Max(0, -top); y < foot.PixelHeight; y++) System.Buffer.BlockCopy(bar, y * foot.PixelWidth * 4, shot, (top + y) * rtb.PixelWidth * 4, w * 4);
            }
            StorageFolder dir = await ApplicationData.Current.LocalFolder.CreateFolderAsync("shots", CreationCollisionOption.OpenIfExists);
            StorageFile file = await dir.CreateFileAsync(name + ".png", CreationCollisionOption.ReplaceExisting);
            using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, shot);
                await enc.FlushAsync();
            }
        }
    }
}
#endif

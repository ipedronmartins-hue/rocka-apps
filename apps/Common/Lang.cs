using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media;

namespace Rocka
{
    /// <summary>
    /// The apps are written in Portuguese. On a phone whose first language is not Portuguese, the texts a person sees are
    /// swapped for English from the app's "en.txt" (one "português = English" per line, UTF-8). A text missing from the
    /// table stays in Portuguese. On a Portuguese phone this does nothing: every entry point returns on a cached bool.
    ///
    /// What is swapped: texts written in XAML or set by code on page elements (and watched, so later changes are caught),
    /// command bars, button menus, and open dialogs/menus/popups. What is never touched: anything bound with {Binding}
    /// (it would cut the binding), and the rows of lists - chats, feeds and comments are people's own words, and a
    /// message "Sim" must not become "Yes". Code that puts app texts into a list or a dialog calls L() itself.
    /// </summary>
    public static class Lang
    {
        private static Dictionary<string, string> _table;
        private static HashSet<string> _english;
        private static List<KeyValuePair<string, string>> _prefixes;
        private static bool? _isEnglish;
        private static string _phone;
        private static Dictionary<string, string> _own;

        // an app without its own language setting: the English of the table goes on to the phone's language when the app has
        // "lang\<code>.txt" (one "English TAB translation" per line, as the Aura's); otherwise English stays
        private static string Own(string en)
        {
            if (FromEnglish != null) return FromEnglish(en);
            if (_phone == null || _phone == "en" || _phone == "pt") return en;
            if (_own == null)
            {
                Dictionary<string, string> own = new Dictionary<string, string>(StringComparer.Ordinal);
                try
                {
                    string path = System.IO.Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "lang", _phone + ".txt");
                    if (System.IO.File.Exists(path))
                        foreach (string raw in System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8))
                        {
                            int tab = raw.IndexOf('\t');
                            if (tab > 0) own[raw.Substring(0, tab).Replace("\\n", "\n")] = raw.Substring(tab + 1).Replace("\\n", "\n");
                        }
                }
                catch (Exception) { }
                _own = own;
            }
            string mine;
            if (_own.TryGetValue(en, out mine)) return mine;
            // a piece the code builds around (" characters", "Not sent: "): the spaces stay where they were
            string core = en.Trim();
            if (core.Length > 0 && core != en && _own.TryGetValue(core, out mine)) return en.Substring(0, en.IndexOf(core, StringComparison.Ordinal)) + mine + en.Substring(en.IndexOf(core, StringComparison.Ordinal) + core.Length);
            return en;
        }
        private static bool _setting;
        private static DispatcherTimer _popups;
        private static readonly List<WeakReference<UIElement>> _seenPopups = new List<WeakReference<UIElement>>();

        /// <summary>Marks an element whose texts are people's content: never translated, nor anything under it.</summary>
        public static readonly DependencyProperty SkipProperty =
            DependencyProperty.RegisterAttached("Skip", typeof(bool), typeof(Lang), new PropertyMetadata(false));
        public static bool GetSkip(DependencyObject d) { return (bool)d.GetValue(SkipProperty); }
        public static void SetSkip(DependencyObject d, bool value) { d.SetValue(SkipProperty, value); }

        // a flag kept on the element itself (holds nothing alive): its watches are registered
        private static readonly DependencyProperty WatchedProperty =
            DependencyProperty.RegisterAttached("RockaLangWatched", typeof(bool), typeof(Lang), new PropertyMetadata(false));

        /// <summary>An app with its own language setting says here whether it is not Portuguese (Aura: the language chosen in its profile).</summary>
        public static Func<bool> Foreign;
        /// <summary>An app with more languages than two turns the English of the table into its own language here.</summary>
        public static Func<string, string> FromEnglish;

        /// <summary>For the names of days and months. The app itself only declares Portuguese, so the system's "current culture" is always that.</summary>
        public static System.Globalization.CultureInfo Dates
        {
            get
            {
                if (!English) return new System.Globalization.CultureInfo("pt-PT");
                bool ours = _phone == "de" || _phone == "es" || _phone == "fr" || _phone == "it" || _phone == "uk";
                if (_phone == "tr") { Own("x"); ours = _own != null && _own.Count > 0; }   // only some apps speak Turkish
                try { return new System.Globalization.CultureInfo(ours ? _phone : "en-GB"); } catch (Exception) { return System.Globalization.CultureInfo.InvariantCulture; }
            }
        }

        /// <summary>True when the phone's first language is not Portuguese.</summary>
        public static bool English
        {
            get
            {
                if (Foreign != null) return Foreign();
                if (_isEnglish == null)
                {
                    string first = "pt";
                    try
                    {
                        IReadOnlyList<string> langs = Windows.System.UserProfile.GlobalizationPreferences.Languages;
                        if (langs != null && langs.Count > 0) first = langs[0];
                    }
                    catch (Exception) { }
#if DEBUG
                    object asked = null;
                    try { asked = Windows.Storage.ApplicationData.Current.LocalSettings.Values["demo-lang"]; } catch (Exception) { }   // the pictures made on the PC (Retratos)
                    if (asked is string) first = (string)asked;
#endif
                    _phone = first.Length >= 2 ? first.Substring(0, 2).ToLowerInvariant() : "en";
                    _isEnglish = !first.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
                }
                return _isEnglish.Value;
            }
        }

        /// <summary>The English text for a Portuguese one (or the text itself, on a Portuguese phone or when it is not in the table).</summary>
        public static string L(string pt)
        {
            if (string.IsNullOrEmpty(pt) || !English) return pt;
            Load();
            string en;
            if (_table.TryGetValue(pt, out en)) return Own(en);
            if (_english.Contains(pt)) return pt;   // already English: never translated twice
            // a heading in capitals: the same words in small letters, and the capitals back
            string low;
            if (pt.Length > 3 && pt == pt.ToUpperInvariant() && (low = pt.ToLowerInvariant()) != pt && _table.TryGetValue(low, out en)) return Own(en).ToUpperInvariant();
            // "Foto não enviada. " + reason: a known start, then whatever the code added
            foreach (KeyValuePair<string, string> p in _prefixes)
                if (pt.Length > p.Key.Length && pt[0] == p.Key[0] && pt.StartsWith(p.Key, StringComparison.Ordinal))
                    return Own(p.Value) + pt.Substring(p.Key.Length);
            return pt;
        }

        /// <summary>Call once, right after the app's Frame is made (and for any Frame inside a page).</summary>
        public static void Attach(Frame frame)
        {
            if (frame == null || !English || (bool)frame.GetValue(WatchedProperty)) return;
            frame.SetValue(WatchedProperty, true);
            Load();
            frame.Navigated += (s, e) => OnPage(e.Content as FrameworkElement);
            OnPage(frame.Content as FrameworkElement);   // the first page may already be there
            if (_popups == null)
            {
                _popups = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _popups.Tick += (s, e) => CheckPopups();
                _popups.Start();
                Window.Current.VisibilityChanged += (s, e) => { if (e.Visible) _popups.Start(); else _popups.Stop(); };
            }
        }

        private static void OnPage(FrameworkElement page)
        {
            if (page == null) return;
            Apply(page);
            if ((bool)page.GetValue(WatchedProperty)) return;
            // once per page, even when the page is cached and visited again
            page.SetValue(WatchedProperty, true);
            page.Loaded += (ps, pe) => Apply(page);
        }

        /// <summary>Swaps every text under an element (a page, a dialog before ShowAsync), and keeps watching them.</summary>
        public static void Apply(DependencyObject root)
        {
            if (root == null || !English) return;
            Load();
            Walk(root, 0);
        }

        private static void CheckPopups()
        {
            IReadOnlyList<Popup> open;
            try { open = VisualTreeHelper.GetOpenPopups(Window.Current); } catch (Exception) { return; }
            if (open.Count == 0) { _seenPopups.Clear(); return; }
            foreach (Popup popup in open)
            {
                UIElement child = popup.Child;
                if (child == null || Seen(child)) continue;
                _seenPopups.Add(new WeakReference<UIElement>(child));
                Walk(child, 0);
            }
        }

        private static bool Seen(UIElement child)
        {
            foreach (WeakReference<UIElement> w in _seenPopups)
            {
                UIElement e;
                if (w.TryGetTarget(out e) && ReferenceEquals(e, child)) return true;
            }
            return false;
        }

        private static void Walk(DependencyObject d, int depth)
        {
            if (depth > 120 || d == null) return;
            if (d is SelectorItem) return;   // a row of a list: people's content
            if ((bool)d.GetValue(SkipProperty)) return;
            Swap(d);
            // the header and the foot of a list are not in the tree until the list is drawn
            ListViewBase list = d as ListViewBase;
            if (list != null) { Walk(list.Header as DependencyObject, depth + 1); Walk(list.Footer as DependencyObject, depth + 1); }
            int n;
            try { n = VisualTreeHelper.GetChildrenCount(d); } catch (Exception) { return; }
            if (n == 0)
            {
                // not yet in the visual tree (a page still loading): its logical content
                ContentControl cc = d as ContentControl;
                if (cc != null && cc.Content is DependencyObject) Walk((DependencyObject)cc.Content, depth + 1);
                Panel panel = d as Panel;
                if (panel != null) foreach (UIElement child in panel.Children) Walk(child, depth + 1);
                Border border = d as Border;
                if (border != null) Walk(border.Child, depth + 1);
                Pivot pivot = d as Pivot;
                if (pivot != null) foreach (object item in pivot.Items) Walk(item as DependencyObject, depth + 1);
                return;
            }
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i), depth + 1);
        }

        private static void Swap(DependencyObject d)
        {
            TextBlock tb = d as TextBlock;
            if (tb != null)
            {
                if (tb.Inlines.Count > 1)
                {
                    // formatted text: each run on its own, so bold parts and links stay
                    foreach (Inline inline in tb.Inlines) SwapInline(inline);
                }
                else
                {
                    SwapLocal(tb, TextBlock.TextProperty);
                    Watch(tb, TextBlock.TextProperty);
                }
            }
            ContentControl cc = d as ContentControl;
            if (cc != null)
            {
                SwapLocal(cc, ContentControl.ContentProperty);
                Watch(cc, ContentControl.ContentProperty);
                SwapTip(cc);
            }
            TextBox box = d as TextBox;
            if (box != null) { SwapLocal(box, TextBox.PlaceholderTextProperty); SwapLocal(box, TextBox.HeaderProperty); }
            PasswordBox pb = d as PasswordBox;
            if (pb != null) { SwapLocal(pb, PasswordBox.PlaceholderTextProperty); SwapLocal(pb, PasswordBox.HeaderProperty); }
            ComboBox combo = d as ComboBox;
            if (combo != null)
            {
                SwapLocal(combo, ComboBox.PlaceholderTextProperty);
                SwapLocal(combo, ComboBox.HeaderProperty);
                for (int i = 0; i < combo.Items.Count; i++)
                    if (combo.Items[i] is string) { string en = L((string)combo.Items[i]); if (en != (string)combo.Items[i]) combo.Items[i] = en; }
            }
            ToggleSwitch ts = d as ToggleSwitch;
            if (ts != null)
            {
                SwapLocal(ts, ToggleSwitch.HeaderProperty);
                SwapLocal(ts, ToggleSwitch.OnContentProperty);
                SwapLocal(ts, ToggleSwitch.OffContentProperty);
            }
            Slider slider = d as Slider;
            if (slider != null) SwapLocal(slider, Slider.HeaderProperty);
            Pivot pivot = d as Pivot;
            if (pivot != null) SwapLocal(pivot, Pivot.TitleProperty);
            PivotItem pi = d as PivotItem;
            if (pi != null) SwapLocal(pi, PivotItem.HeaderProperty);
            AppBarButton ab = d as AppBarButton;
            if (ab != null) { SwapLocal(ab, AppBarButton.LabelProperty); Watch(ab, AppBarButton.LabelProperty); }
            AppBarToggleButton atb = d as AppBarToggleButton;
            if (atb != null) SwapLocal(atb, AppBarToggleButton.LabelProperty);
            CommandBar bar = d as CommandBar;
            if (bar != null)
            {
                // the "..." commands are only in the tree while open
                foreach (ICommandBarElement c in bar.PrimaryCommands) Walk(c as DependencyObject, 0);
                foreach (ICommandBarElement c in bar.SecondaryCommands) Walk(c as DependencyObject, 0);
            }
            Page page = d as Page;
            if (page != null) { Walk(page.BottomAppBar, 0); Walk(page.TopAppBar, 0); }
            ContentDialog cd = d as ContentDialog;
            if (cd != null)
            {
                SwapLocal(cd, ContentDialog.TitleProperty);
                SwapLocal(cd, ContentDialog.PrimaryButtonTextProperty);
                SwapLocal(cd, ContentDialog.SecondaryButtonTextProperty);
                SwapLocal(cd, ContentDialog.CloseButtonTextProperty);
            }
            Button button = d as Button;
            if (button != null) SwapFlyout(button.Flyout);
            FrameworkElement fe = d as FrameworkElement;
            if (fe != null)
            {
                SwapFlyout(FlyoutBase.GetAttachedFlyout(fe));
                if (fe.ReadLocalValue(AutomationProperties.NameProperty) is string)
                    SwapLocal(fe, AutomationProperties.NameProperty);
            }
        }

        private static void SwapInline(Inline inline)
        {
            Run run = inline as Run;
            if (run != null)
            {
                // Run has no TextProperty on 15063: its text is read and set directly
                string en = L(run.Text);
                if (!string.IsNullOrEmpty(en) && en != run.Text) run.Text = en;
                return;
            }
            Span span = inline as Span;
            if (span != null) foreach (Inline child in span.Inlines) SwapInline(child);
        }

        private static void SwapTip(DependencyObject d)
        {
            object tip = ToolTipService.GetToolTip(d);
            if (tip is string) { string en = L((string)tip); if (en != (string)tip) ToolTipService.SetToolTip(d, en); }
        }

        private static void SwapFlyout(FlyoutBase flyout)
        {
            MenuFlyout menu = flyout as MenuFlyout;
            if (menu != null) foreach (MenuFlyoutItemBase item in menu.Items) SwapMenuItem(item);
            Flyout plain = flyout as Flyout;
            if (plain != null && plain.Content != null) Walk(plain.Content, 0);
        }

        private static void SwapMenuItem(MenuFlyoutItemBase item)
        {
            MenuFlyoutItem mi = item as MenuFlyoutItem;
            if (mi != null) SwapLocal(mi, MenuFlyoutItem.TextProperty);
            MenuFlyoutSubItem sub = item as MenuFlyoutSubItem;
            if (sub != null)
            {
                SwapLocal(sub, MenuFlyoutSubItem.TextProperty);
                foreach (MenuFlyoutItemBase child in sub.Items) SwapMenuItem(child);
            }
        }

        /// <summary>Only a plain text set on the element itself: a binding, a template binding or a style is left alone.</summary>
        private static void SwapLocal(DependencyObject d, DependencyProperty p)
        {
            if (_setting || GetSkip(d)) return;
            string text = d.ReadLocalValue(p) as string;
            if (string.IsNullOrEmpty(text)) return;
            string en = L(text);
            if (en == text) return;
            _setting = true;
            try { d.SetValue(p, en); } catch (Exception) { }
            finally { _setting = false; }
        }

        private static void Watch(DependencyObject d, DependencyProperty p)
        {
            // one flag per element: an element watched for one property is watched for its others in the same pass
            if ((bool)d.GetValue(WatchedProperty)) return;
            d.SetValue(WatchedProperty, true);
            try
            {
                if (d is TextBlock) d.RegisterPropertyChangedCallback(TextBlock.TextProperty, (s, dp) => SwapLocal(s, dp));
                if (d is ContentControl) d.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (s, dp) => SwapLocal(s, dp));
                if (d is AppBarButton) d.RegisterPropertyChangedCallback(AppBarButton.LabelProperty, (s, dp) => SwapLocal(s, dp));
                if (d is TextBox)
                {
                    d.RegisterPropertyChangedCallback(TextBox.PlaceholderTextProperty, (s, dp) => SwapLocal(s, dp));
                    d.RegisterPropertyChangedCallback(TextBox.HeaderProperty, (s, dp) => SwapLocal(s, dp));
                }
            }
            catch (Exception) { }
        }

        private static void Load()
        {
            if (_table != null) return;
            // filled first and shown last: a background task may ask while the page is still reading it
            Dictionary<string, string> table = new Dictionary<string, string>(StringComparer.Ordinal);
            HashSet<string> english = new HashSet<string>(StringComparer.Ordinal);
            List<KeyValuePair<string, string>> prefixes = new List<KeyValuePair<string, string>>();
            try
            {
                string path = System.IO.Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "en.txt");
                if (!System.IO.File.Exists(path)) return;
                foreach (string raw in System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8))
                {
                    if (raw.Length == 0 || raw[0] == '#') continue;
                    // the last " = " splits: a Portuguese text may hold one, the English never does
                    int at = raw.LastIndexOf(" = ", StringComparison.Ordinal);
                    if (at <= 0) continue;
                    string pt = raw.Substring(0, at).Replace("\\n", "\n").Replace("\\\"", "\"");
                    string en = raw.Substring(at + 3).Replace("\\n", "\n").Replace("\\\"", "\"");
                    if (en.Length == 0 || en == pt) continue;
                    table[pt] = en;
                    english.Add(en);
                    // a text that ends in a space, a colon or an open bracket is the start of a longer one the code builds
                    char last = pt[pt.Length - 1];
                    if (pt.Length >= 6 && (last == ' ' || last == ':' || last == '('))
                        prefixes.Add(new KeyValuePair<string, string>(pt, en));
                }
                foreach (string en in english) table.Remove(en);   // never a cycle: an English text is not a key
                prefixes.RemoveAll(p => !table.ContainsKey(p.Key));
                prefixes.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));
            }
            catch (Exception) { }
            finally { _english = english; _prefixes = prefixes; _table = table; }
        }
    }
}

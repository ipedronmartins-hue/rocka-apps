using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Cortana
{
    /// <summary>
    /// A person's page, as the People hub of Windows Phone (docs/ecossistema.md 6): the face and the name, one line per network with
    /// the way to talk to them there, their latest posts from every network, and the owner's corrections (it is the same person / it
    /// is not). Built in code from the shared pieces; shown over the hub like the other pages.
    /// </summary>
    internal static class PersonPage
    {
        public static async Task<UIElement> BuildAsync(Human p, Action changed)
        {
            Style meta = (Style)Application.Current.Resources["RkMeta"];
            StackPanel page = new StackPanel { Padding = new Thickness(0, 4, 0, 24) };

            // who: the face large, the name, where they are
            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 14, 12) };
            head.Children.Add(new Rocka.Ui.Face { Size = 72, PersonName = p.Name, PhotoUrl = string.IsNullOrEmpty(p.Photo) ? null : p.Photo });
            StackPanel who = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            who.Children.Add(new TextBlock { Text = p.Name, Style = (Style)Application.Current.Resources["RkTitle"], TextWrapping = TextWrapping.Wrap });
            who.Children.Add(new TextBlock { Text = p.Line, Style = meta });
            head.Children.Add(who);
            page.Children.Add(head);

            // joined only by the name: the question, once, with the two answers
            if (p.ByNameOnly && p.Networks.Count > 1)
            {
                Border ask = new Border { Background = (Brush)Application.Current.Resources["RkCard"], Padding = new Thickness(14, 10, 14, 6), Margin = new Thickness(0, 0, 0, 10) };
                StackPanel a = new StackPanel();
                a.Children.Add(new TextBlock { Text = L.T("Juntei estas contas por terem o mesmo nome. É a mesma pessoa?", "I joined these accounts because they have the same name. Is it the same person?"), Style = (Style)Application.Current.Resources["RkBody"] });
                StackPanel answers = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-10, 4, 0, 0) };
                Button yes = Action(L.T("sim, é a mesma", "yes, same person"), null);
                yes.Click += (s, e) => { Corrections.Confirm(p.Id); ask.Visibility = Visibility.Collapsed; changed(); };
                Button no = Action(L.T("não, separar", "no, keep apart"), null);
                no.Click += (s, e) => SplitMenu(p, no, changed);
                answers.Children.Add(yes);
                answers.Children.Add(no);
                a.Children.Add(answers);
                ask.Child = a;
                page.Children.Add(ask);
            }

            // one line per network: where, and the way to talk or look
            foreach (var n in p.Networks)
            {
                string open = n.Value.Open;
                Grid row = new Grid { Padding = new Thickness(14, 6, 6, 6), MinHeight = 52 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                StackPanel w = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                w.Children.Add(new TextBlock { Text = Human.NetName(n.Key), Style = (Style)Application.Current.Resources["RkName"] });
                string detail = !string.IsNullOrEmpty(n.Value.Phone) ? n.Value.Phone : !string.IsNullOrEmpty(n.Value.Handle) ? n.Value.Handle : n.Value.Name;
                w.Children.Add(new TextBlock { Text = detail ?? string.Empty, Style = meta });
                row.Children.Add(w);
                if (!string.IsNullOrEmpty(open))
                {
                    Button go = Action(n.Key == "x" ? L.T("ver posts", "see posts") : L.T("mensagem", "message"), n.Key == "x" ? "" : "");
                    go.Click += async (s, e) => { try { await Windows.System.Launcher.LaunchUriAsync(new Uri(open)); } catch (Exception) { } };
                    Grid.SetColumn(go, 1);
                    row.Children.Add(go);
                }
                page.Children.Add(row);
            }

            // their latest posts, from every network the social tab knows
            List<Rocka.SocialPost> posts = new List<Rocka.SocialPost>();
            try
            {
                var names = new HashSet<string>(p.Networks.Select(n => (n.Value.Name ?? string.Empty).Trim().ToLowerInvariant()).Where(x => x.Length > 0));
                var handles = new HashSet<string>(p.Networks.Select(n => (n.Value.Handle ?? string.Empty).TrimStart('@').ToLowerInvariant()).Where(x => x.Length > 0));
                foreach (var post in await Rocka.SocialPost.ReadAllAsync())
                {
                    string h = (post.Handle ?? string.Empty).TrimStart('@').ToLowerInvariant();
                    string nm = (post.Who ?? string.Empty).Trim().ToLowerInvariant();
                    if ((h.Length > 0 && handles.Contains(h)) || (nm.Length > 0 && names.Contains(nm))) posts.Add(post);
                    if (posts.Count >= 10) break;
                }
            }
            catch (Exception) { }
            if (posts.Count > 0)
            {
                page.Children.Add(new TextBlock { Text = L.T("PUBLICAÇÕES", "POSTS"), Style = (Style)Application.Current.Resources["RkAppName"], Foreground = (Brush)Application.Current.Resources["Brand"], Margin = new Thickness(14, 14, 14, 8) });
                foreach (var post in posts)
                {
                    SocialItem item = new SocialItem(post);
                    Rocka.Ui.PostCard card = new Rocka.Ui.PostCard { Who = item.Who, Meta = item.Meta, Body = item.Body, PhotoUrl = item.PhotoUrl, PictureUrl = item.PictureUrl, Accent = item.Accent, Badge = item.Badge };
                    card.Tapped += async (s, e) => await item.OpenAsync();
                    page.Children.Add(card);
                }
            }

            // a wrong join, even one made by the number: undone here
            if (p.Networks.Count > 1 && !p.ByNameOnly)
            {
                Button split = Action(L.T("não é a mesma pessoa", "not the same person"), "");
                split.Margin = new Thickness(4, 14, 0, 0);
                split.Click += (s, e) => SplitMenu(p, split, changed);
                page.Children.Add(split);
            }

            return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        }

        // which account is someone else: it leaves this person and stands alone from now on
        private static void SplitMenu(Human p, FrameworkElement at, Action changed)
        {
            MenuFlyout menu = new MenuFlyout();
            foreach (var n in p.Networks.Skip(1))
            {
                var net = n;
                MenuFlyoutItem one = new MenuFlyoutItem { Text = "separar " + Human.NetName(net.Key) + (string.IsNullOrEmpty(net.Value.Name) ? string.Empty : " (" + net.Value.Name + ")") };
                one.Click += (s, e) => { Corrections.SplitOff(net.Key, net.Value.Id); changed(); };
                menu.Items.Add(one);
            }
            if (menu.Items.Count > 0) menu.ShowAt(at);
        }

        private static Button Action(string text, string glyph)
        {
            StackPanel inside = new StackPanel { Orientation = Orientation.Horizontal };
            if (glyph != null) inside.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            inside.Children.Add(new TextBlock { Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
            return new Button { Content = inside, Style = (Style)Application.Current.Resources["RkAction"], Foreground = (Brush)Application.Current.Resources["Brand"] };
        }
    }
}

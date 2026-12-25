using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    /// <summary>
    /// The hub (docs/design.md 19, docs/maquetes/hubs-zap-x-cortana.html): conversas · grupos · mais, moved by Rocka.Ui.Panorama.
    /// What is shown comes from the rows HomePage.xaml.cs builds; here they become tiles.
    /// </summary>
    public sealed partial class HomePage
    {
        private const int Chats = 0, Groups = 1, More = 2;

        private Rocka.Ui.Panorama _hub;

        private static Brush TileBack { get { return Zap.Ui.Res("HubTileBack"); } }
        private static Brush Deep { get { return Zap.Ui.Res("BrandDeep"); } }

        private void MakeHub()
        {
            _hub = new Rocka.Ui.Panorama(Pano, Sky, BigTitle, TitleBar, "ms-appx:///Assets/Hub.jpg", ChatsPanel, GroupsPanel, MorePanel) { Arrived = Arrive, Resized = Redraw, Trace = s => Notify.Note(s) };
            foreach (FrameworkElement list in new FrameworkElement[] { List, GroupsPanel, MorePanel }) _hub.Watch(list);
        }

        private void Arrive(int panel)
        {
            if (panel == Groups) { DrawGroups(); LoadFaces(true); }
            else if (panel == More) ShowStatus();
        }

        private List<ChatRow> _last;   // what was drawn last

        // the panels have another width: the tiles are cut again
        private void Redraw()
        {
            _bigKey = string.Empty;
            BigTiles.Children.Clear();
            GroupTiles.Children.Clear();
            _groupTiles.Clear();
            if (_last != null) Draw(_last);
            Arrive(_hub.Panel);
        }

        // nothing of the last account stays on the page
        private void Forget()
        {
            _faces.Clear();
            _groups = new List<ChatRow>();
            GroupTiles.Children.Clear();
            _groupTiles.Clear();
            _allGroups = false;
            _last = null;
            _filter = All;
            ChatsHead.Text = Rocka.Lang.L("conversas");
            SearchBox.Visibility = Visibility.Collapsed;
            SearchBox.Text = string.Empty;
        }

        private void Title_Tapped(object sender, TappedRoutedEventArgs e) { Rocka.Ui.PassosView.ShowSheet(); }   // the steps of every app (docs/design.md 14)

        // Back: the search, the filtered list, the first panel, and only then out of the app
        private bool GoBack()
        {
            if (CloseSearch()) return true;
            if (_filter != All) { SetFilter(All); return true; }
            return _hub.Back();
        }

        private void SetFilter(int filter)
        {
            CloseSearch();
            _filter = filter;
            ChatsHead.Text = Rocka.Lang.L(filter == Unread ? "por ler" : filter == Archived ? "arquivadas" : "conversas");
            Rebuild();
            _hub.Show(Chats);
        }

        private void Statuses_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(StatusPage)); }
        private void Unread_Click(object sender, RoutedEventArgs e) { SetFilter(Unread); }
        private void Archived_Click(object sender, RoutedEventArgs e) { SetFilter(Archived); }
        private void GroupsLine_Click(object sender, RoutedEventArgs e) { _hub.Show(Groups); }

        private void Open(string jid)
        {
            if (jid != null && AppCore.Client != null) Frame.Navigate(typeof(ChatPage), jid);   // the kept list opens nothing until the app has loaded (a second)
        }

        // the list says the same in two shapes: the first two large, the others in rows. A line points at the groups when they have something new
        private void Draw(List<ChatRow> all)
        {
            _last = all;
            bool plain = _filter == All && !Searching;
            List<ChatRow> rows = plain ? all.Where(r => !r.IsGroup).ToList() : all;
            DrawBig(plain ? rows.Take(2).ToList() : new List<ChatRow>());
            Zap.Ui.Sync(_rows, plain ? rows.Skip(2).ToList() : rows);

            List<ChatRow> groups = plain ? all.Where(r => r.IsGroup).ToList() : _groups;
            if (plain)
            {
                _groups = groups;
                // while messages pour in, the panel out of sight is left for when it is reached
                if (_hub.Panel == Groups || GroupTiles.Children.Count == 0) DrawGroups();
                if (_hub.Panel == Groups) LoadFaces();
            }
            int waiting = plain ? groups.Sum(g => g.Unread) : 0;
            GroupsLine.Visibility = waiting > 0 ? Visibility.Visible : Visibility.Collapsed;
            GroupsLine.Content = string.Format(Rocka.Lang.L("{0} por ler em grupos"), waiting);
        }

        // ---- conversas: the two on top (the pinned ones, or the latest) ----

        private string _bigKey = string.Empty;

        private void DrawBig(List<ChatRow> two)
        {
            AvatarCache.RequestLarge(two.Select(r => r.Jid).ToList(), AppCore.Client);   // also when nothing is redrawn: the first time there may have been no connection
            string key = string.Join("\n", two.Select(r => r.Key + "|" + r.LargeUrl));
            if (key == _bigKey && BigTiles.Children.Count == two.Count) return;   // nothing that shows has changed: no blink
            _bigKey = key;
            BigTiles.Children.Clear();
            double cell = Math.Floor((Rocka.Ui.Panorama.ColumnWidth + 6) / 2), side = cell - 6;
            BigTiles.ItemWidth = cell; BigTiles.ItemHeight = side + 60;
            foreach (ChatRow r in two)
            {
                ChatRow row = r;
                // a large round picture with the words under it, not over it
                StackPanel box = new StackPanel { Width = side };
                Grid face = Round(row.LargeUrl, row.Name, side - 8, TileBack);
                face.HorizontalAlignment = HorizontalAlignment.Center;
                if (row.Unread > 0) face.Children.Add(Count(row.Unread, side * 0.06));
                box.Children.Add(face);
                box.Children.Add(Line(row.Name, 16, Windows.UI.Text.FontWeights.SemiBold, 1, true));
                box.Children.Add(Line(row.Preview, 14, Windows.UI.Text.FontWeights.Normal, 1, true));
                Button tile = Rocka.Ui.HubTiles.Touchable(new Grid { Width = side, Children = { box } }, row.Name + ", " + row.Preview);
                Touch(tile, row);
                BigTiles.Children.Add(tile);
            }
        }

        private static ImageSource Picture(string url, double width)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return null;
            // as many pixels as the screen shows, and never more than the 640 the picture has
            double scale = Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel;
            return new BitmapImage(u) { DecodePixelWidth = (int)Math.Min(640, Math.Ceiling(width * scale)), DecodePixelType = DecodePixelType.Physical };
        }

        /// <summary>A round picture; without one, the letters of the name on a colour.</summary>
        private static Grid Round(string url, string name, double size, Brush back)
        {
            Grid g = new Grid { Width = size, Height = size };
            ImageSource photo = Picture(url, size);
            g.Children.Add(new Windows.UI.Xaml.Shapes.Ellipse { Fill = back });   // also what shows until the picture is read
            if (photo != null) g.Children.Add(new Windows.UI.Xaml.Shapes.Ellipse { Fill = new ImageBrush { ImageSource = photo, Stretch = Stretch.UniformToFill } });
            else g.Children.Add(new TextBlock
            {
                Text = Zap.Ui.Initials(name), FontFamily = new FontFamily("Segoe UI"), FontWeight = Windows.UI.Text.FontWeights.Light, FontSize = Math.Round(size * 0.38), Foreground = Zap.Ui.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });
            return g;
        }

        private static Border Count(int unread, double inset)
        {
            return new Border
            {
                Background = Deep, MinWidth = 28, Height = 28, CornerRadius = new CornerRadius(14), Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, inset, inset, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = unread > 99 ? "99+" : unread.ToString(), FontFamily = new FontFamily("Segoe UI"), FontSize = 14, FontWeight = Windows.UI.Text.FontWeights.SemiBold, Foreground = Zap.Ui.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
        }

        // a touch opens the conversation, a long one its menu (letting go of it is not a touch)
        private void Touch(Button tile, ChatRow row)
        {
            bool held = false;
            tile.DataContext = row;   // RowMenu reads it from here, as on a row
            tile.PointerEntered += (s, e) => held = false;
            tile.Holding += (s, e) => { if (e.HoldingState == Windows.UI.Input.HoldingState.Started) { held = true; RowMenu(tile); } e.Handled = true; };
            tile.RightTapped += Row_RightTapped;
            tile.Click += (s, e) => { if (held) { held = false; return; } Open(row.Jid); };
        }

        // ---- grupos: the round faces of who wrote last, and the words beside them ----

        private const int FirstGroups = 12;
        private List<ChatRow> _groups = new List<ChatRow>();
        private sealed class Faces { public string[] Who; public long At; public DateTime Read; }
        private readonly Dictionary<string, Faces> _faces = new Dictionary<string, Faces>();   // a group → who wrote last in it, three at most
        private readonly Dictionary<string, KeyValuePair<string, Button>> _groupTiles = new Dictionary<string, KeyValuePair<string, Button>>();   // each group's tile and what it shows
        private bool _facesAgain;
        private bool _facesBusy, _allGroups;

        private void DrawGroups()
        {
            List<ChatRow> shown = _allGroups ? _groups : _groups.Take(FirstGroups).ToList();
            double width = Rocka.Ui.Panorama.ColumnWidth;
            List<Button> tiles = new List<Button>();
            foreach (ChatRow g in shown)
            {
                string key = g.Key + "|" + g.LargeUrl + "|" + string.Join(",", FacesOf(g).Select(f => f + PhotoOf(f)));
                KeyValuePair<string, Button> have;
                if (!_groupTiles.TryGetValue(g.Jid, out have) || have.Key != key)
                {
                    Button tile = GroupTile(g, width);
                    Touch(tile, g);
                    _groupTiles[g.Jid] = have = new KeyValuePair<string, Button>(key, tile);
                }
                tiles.Add(have.Value);
            }
            // only what changed is touched: the other tiles keep their pictures, and the finger its target
            for (int i = 0; i < tiles.Count; i++)
            {
                if (i < GroupTiles.Children.Count && GroupTiles.Children[i] == tiles[i]) continue;
                GroupTiles.Children.Remove(tiles[i]);
                if (i < GroupTiles.Children.Count && !tiles.Contains(GroupTiles.Children[i] as Button)) GroupTiles.Children.RemoveAt(i);
                GroupTiles.Children.Insert(i, tiles[i]);
            }
            while (GroupTiles.Children.Count > tiles.Count) GroupTiles.Children.RemoveAt(GroupTiles.Children.Count - 1);
            GroupsMore.Visibility = shown.Count < _groups.Count ? Visibility.Visible : Visibility.Collapsed;
            GroupsEmpty.Visibility = _groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_hub.Panel == Groups) AvatarCache.RequestLarge(shown.SelectMany(ShownIn).Distinct().ToList(), AppCore.Client);
        }

        // the pictures on a group's tile: of who wrote last in it, and its own when too few have
        private string[] ShownIn(ChatRow g)
        {
            string[] faces = FacesOf(g);
            return faces.Length == 0 || g.PhotoUrl != null && faces.Length < 3 ? new[] { g.Jid }.Concat(faces).ToArray() : faces;
        }

        private void GroupsMore_Click(object sender, RoutedEventArgs e) { _allGroups = true; DrawGroups(); LoadFaces(); }

        private string[] FacesOf(ChatRow group)
        {
            Faces f;
            return _faces.TryGetValue(group.Jid, out f) ? f.Who : new string[0];
        }

        private static string PhotoOf(string jid)
        {
#if DEBUG
            if (jid.StartsWith("fake", StringComparison.Ordinal)) return jid.EndsWith("0", StringComparison.Ordinal) ? "ms-appdata:///local/demo/2.jpg" : null;
#endif
            return AvatarCache.LargePathFor(jid);
        }

        // where the round faces stand in the 92 px of a group, and how large they are: one, two across, three in a triangle
        private static readonly double[][] Places = { new double[] { 84, 4, 4 }, new double[] { 56, 0, 4, 36, 32 }, new double[] { 48, 22, 0, 0, 42, 44, 42 } };

        private Button GroupTile(ChatRow g, double width)
        {
            Grid box = new Grid { Width = width, Height = 104, Background = new SolidColorBrush(Windows.UI.Colors.Transparent) };
            box.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
            box.ColumnDefinitions.Add(new ColumnDefinition());
            box.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            string[] faces = ShownIn(g).Take(3).ToArray();
            double[] at = Places[faces.Length - 1];
            Canvas cluster = new Canvas { Width = 92, Height = 92, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            ZapClient client = AppCore.Client;
            for (int i = 0; i < faces.Length; i++)
            {
                string jid = faces[i], photo = jid == g.Jid ? g.LargeUrl : PhotoOf(jid);
                string name = jid == g.Jid ? g.Name : client != null ? client.Chats.DisplayName(jid) : jid.Replace("fake", string.Empty);
                Grid face = Round(photo, name, at[0], faces.Length == 1 ? TileBack : Zap.Ui.Slot(client != null ? client.Chats.ColorSlot(jid) : i * 3 + g.Name.Length));
                Canvas.SetLeft(face, at[1 + i * 2]);
                Canvas.SetTop(face, at[2 + i * 2]);
                cluster.Children.Add(face);
            }
            box.Children.Add(cluster);
            StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Line(g.Name, 20, Windows.UI.Text.FontWeights.SemiLight, 1, false));
            words.Children.Add(Line(g.Preview, 14, Windows.UI.Text.FontWeights.Normal, 2, false));
            Grid.SetColumn(words, 1);
            box.Children.Add(words);
            if (g.Unread > 0)
            {
                Border count = Count(g.Unread, 0);
                count.VerticalAlignment = VerticalAlignment.Center;
                count.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(count, 2);
                box.Children.Add(count);
            }
            return Rocka.Ui.HubTiles.Touchable(box, g.Name + ", " + g.Preview);
        }

        // no colour of its own: it takes the one of the theme the page is in
        private static TextBlock Line(string text, double size, Windows.UI.Text.FontWeight weight, int lines, bool middle)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty, FontFamily = new FontFamily("Segoe UI"), FontSize = size, FontWeight = weight, Opacity = size < 16 ? 0.7 : 1,
                MaxLines = lines, TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = middle ? TextAlignment.Center : TextAlignment.Left, Margin = new Thickness(0, middle && size >= 16 ? 6 : 0, 0, 0)
            };
        }

        // who wrote last in each group: read from the messages kept on the phone (nothing is asked of WhatsApp), away from the screen's thread
        private async void LoadFaces(bool arrived = false)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            if (_facesBusy) { _facesAgain = true; return; }
            List<ChatRow> wanted = (_allGroups ? _groups : _groups.Take(FirstGroups)).Where(g =>
            {
                Faces f;
                if (g.At <= 0) return false;
                return !_faces.TryGetValue(g.Jid, out f) || f.At != g.At || arrived && f.Who.Length < 3 && Old(f.Read);
            }).ToList();
            if (wanted.Count == 0) return;
            _facesBusy = true;
            try
            {
                Dictionary<string, Faces> found = await Task.Run(async () =>
                {
                    Dictionary<string, Faces> d = new Dictionary<string, Faces>();
                    foreach (ChatRow g in wanted)
                    {
                        if (!_visible) break;
                        IList<ZapMessage> m = client.Chats.GetMessages(g.Jid);
                        d[g.Jid] = new Faces { At = g.At, Read = DateTime.UtcNow, Who = m.Reverse().Where(x => !x.FromMe && !string.IsNullOrEmpty(x.SenderJid) && x.SenderJid != g.Jid).Select(x => x.SenderJid).Distinct().Take(3).ToArray() };
                        await RestAsync(client, d.Count);
                    }
                    await RestAsync(client, 0);
                    return d;
                });
                foreach (KeyValuePair<string, Faces> p in found) _faces[p.Key] = p.Value;
                DrawGroups();
                // the pictures of the first few, through the same slow and limited queue as the conversations' (AvatarCache)
                AvatarCache.Request(found.Values.SelectMany(f => f.Who).Distinct().Where(j => AvatarCache.PathFor(j) == null).Take(12).ToList(), client);
            }
            catch (Exception ex) { AppCore.Log.Warn("grupos: as caras falharam", ex); }
            finally { _facesBusy = false; }
            if (!_facesAgain) return;
            _facesAgain = false;   // asked for while it was busy: once more, for what was not in that round
            if (_visible && _hub.Panel == Groups) LoadFaces();
        }

        // the first sync brings older messages after the newest ones: a short result is looked at again, on arriving and not before this
        private static bool Old(DateTime read) { return (DateTime.UtcNow - read).TotalMinutes >= 2; }

        // reading a conversation keeps its messages in memory and holds the store meanwhile: every few of them the store is asked to let go
        // of what it does not need (it does so when it saves), and the others get their turn
        private static async Task RestAsync(ZapClient client, int count)
        {
            if (count % 4 == 0) try { await client.Chats.FlushAsync().ConfigureAwait(false); } catch (Exception) { }   // what could not be saved stays marked in the store
            await Task.Delay(30).ConfigureAwait(false);
        }

        // ---- mais ----

        // asked to be always connected and not being so is said here, or messages would just be late with nobody knowing why
        private string StatusLine(ZapClient c)
        {
            string line = LinkLine(c);
            return AlwaysOn.Wanted && !AlwaysOn.Active && AlwaysOn.State.Length > 0 ? line + "\n" + Rocka.Lang.L("Sempre ligado: ") + Rocka.Lang.L(AlwaysOn.State) : line;
        }

        private string LinkLine(ZapClient c)
        {
            if (c.State != ZapState.Connected) return string.IsNullOrEmpty(c.StatusText) ? Rocka.Lang.L("Sem ligação.") : c.StatusText;
            ZapChat last = c.Chats.GetChats(true).OrderByDescending(x => x.LastTimestamp).FirstOrDefault();
            return last == null || last.LastTimestamp <= 0 ? Rocka.Lang.L("Ligado.") : string.Format(Rocka.Lang.L("Ligado. Última mensagem: {0}."), Zap.Ui.When(last.LastTimestamp));
        }

#if DEBUG
        // on the PC, with no account: invented conversations, so the hub can be seen and walked through. Never in a Release build.
        private void ShowFakes()
        {
            string[,] rows =
            {
                { "Marta", "Então, sábado sempre vais? O comboio das nove tem lugares", "18:40", "2", "" }, { "Tiago", "nota de voz, 0:12", "17:52", "1", "" },
                { "Inês", "Mandei-te as fotos", "17:05", "3", "" }, { "Família", "Joana: quem leva a sobremesa?", "16:58", "5", "g" }, { "Rui", "Tu: combinado", "16:20", "0", "" },
                { "Futebol de quinta", "Tiago: falta um para as 20 h", "15:02", "1", "g" }, { "Joana", "Obrigada!", "ontem", "0", "" }, { "Trabalho", "Tu: envio amanhã de manhã", "ontem", "0", "g" },
                { "Vítor", "Até já", "ontem", "0", "" }, { "Beatriz", "Chegou bem, obrigada pela ajuda", "segunda", "0", "" }, { "Dona Alice", "Boa noite", "segunda", "0", "" }, { "Nuno", "Ok", "domingo", "0", "" }, { "Carla", "Vemo-nos lá", "domingo", "0", "" }
            };
            List<ChatRow> all = new List<ChatRow>();
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                string jid = "c" + i;
                all.Add(new ChatRow { Jid = jid, Name = rows[i, 0], Preview = rows[i, 1], Time = rows[i, 2], Unread = int.Parse(rows[i, 3]), IsGroup = rows[i, 4] == "g", Pinned = i == 0, PhotoUrl = i % 3 == 0 ? "ms-appdata:///local/demo/" + (i % 6 + 1) + ".jpg" : null, LargeUrl = i % 3 == 0 ? "ms-appdata:///local/demo/" + (i % 6 + 1) + ".jpg" : null, Key = jid });
                if (rows[i, 4] == "g") _faces[jid] = new Faces { Who = i == 7 ? new[] { "fakeMarta" } : new[] { "fakeJoana0", "fakeRui", "fakeInês" } };
            }
            Draw(_filter == Unread ? all.Where(r => r.Unread > 0).ToList() : _filter == Archived ? all.Skip(11).ToList() : all);
            StatusDot.Fill = Zap.Ui.Green;
            StatusText.Text = "Ligado. Última mensagem: 18:40.";
        }
#endif
    }
}

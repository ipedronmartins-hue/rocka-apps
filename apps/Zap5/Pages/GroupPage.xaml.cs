using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    public sealed partial class GroupPage : Page
    {
        private string _jid;
        private ZapGroup _group;
        private bool _working;

        public GroupPage() { this.InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _jid = e.Parameter as string;
            ZapClient client = AppCore.Client;
#if DEBUG
            if (client == null)
            {
                GroupName.Text = "Família";
                Show(new ZapGroup
                {
                    Name = "Família", Description = "Almoços de domingo e tudo o resto.", Timer = 7 * 86400, IAmIn = true, IAmAdmin = true,
                    Members = new[] { "Tu", "Marta", "Inês", "Rui" }.Select((n, i) => new ZapMember { Jid = "x" + i, ChatJid = i + "@s.whatsapp.net", Name = n, IsMe = i == 0, IsAdmin = i == 1 }).ToList()
                });
                return;
            }
#endif
            if (client == null || _jid == null) return;
            GroupName.Text = client.Chats.DisplayName(_jid);
            await ReadAsync(client, false);
        }

        private async Task ReadAsync(ZapClient client, bool again)
        {
            Busy.IsActive = true;
            try
            {
                string jid = _jid;
                Task<ZapGroup> asked = Task.Run(() => again ? client.GroupAgainAsync(jid) : client.GroupAsync(jid));
                if (await Task.WhenAny(asked, Task.Delay(20000)) != asked)
                {
                    Task seen = asked.ContinueWith(t => t.Exception);
                    Facts.Text = Rocka.Lang.L("O WhatsApp não respondeu. Vê se há ligação e tenta outra vez.");
                    return;
                }
                Show(await asked);
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("grupo: nao li os membros", ex);
                Facts.Text = Rocka.Lang.L("Não consegui ver os membros: ") + Dialogos.Why(ex);
            }
            finally { Busy.IsActive = false; }
        }

        private void Show(ZapGroup g)
        {
            _group = g;
            if (!string.IsNullOrEmpty(g.Name)) GroupName.Text = g.Name;
            Bar.Visibility = See(g.IAmIn);
            AddButton.Visibility = See(g.IAmAdmin || g.AllAdd);
            LinkButton.Visibility = WriteButton.Visibility = EditButton.Visibility = See(g.IAmAdmin);
            NameButton.Visibility = AboutButton.Visibility = TimerButton.Visibility = See(g.IAmAdmin || !g.Locked);
            string facts = string.Format(Rocka.Lang.L("{0} membros"), g.Members.Count);
            if (g.OnlyAdmins) facts += "  ·  " + Rocka.Lang.L("só os administradores escrevem");
            if (g.Timer > 0) facts += "\n" + string.Format(Rocka.Lang.L("As mensagens desaparecem ao fim de {0}"), Zap.Ui.Span(g.Timer));
            Facts.Text = facts;
            About.Text = g.Description ?? string.Empty;
            About.Visibility = string.IsNullOrWhiteSpace(g.Description) ? Visibility.Collapsed : Visibility.Visible;
            People.ItemsSource = g.Members.Select(m => new ChatRow
            {
                Jid = m.IsMe ? null : m.ChatJid, Key = m.Jid,
                Name = m.Name,
                Preview = m.IsMe ? Rocka.Lang.L("tu") : ChatStore.FormatJid(m.ChatJid) == m.Name ? string.Empty : ChatStore.FormatJid(m.ChatJid),
                Time = m.IsAdmin ? Rocka.Lang.L("administrador") : string.Empty,
                PhotoUrl = AvatarCache.PathFor(m.ChatJid)
            }).ToList();
        }

        private static Visibility See(bool yes) { return yes ? Visibility.Visible : Visibility.Collapsed; }

        private void People_ItemClick(object sender, ItemClickEventArgs e)
        {
            ChatRow row = e.ClickedItem as ChatRow;
            ZapMember who = row != null && _group != null ? _group.Members.FirstOrDefault(m => m.Jid == row.Key) : null;
            if (who == null || who.IsMe) return;
            if (!_group.IAmAdmin) { Frame.Navigate(typeof(ChatPage), row.Jid); return; }
            MenuFlyout menu = new MenuFlyout();
            Put(menu, "abrir a conversa", () => Frame.Navigate(typeof(ChatPage), row.Jid));
            if (!who.IsOwner)
            {
                if (who.IsAdmin) Put(menu, "deixa de ser administrador", () => People_Do(who, GroupDo.Demote, "a mudar..."));
                else Put(menu, "tornar administrador", () => People_Do(who, GroupDo.Promote, "a mudar..."));
                Put(menu, "tirar do grupo", async () =>
                {
                    if (await Zap.Ui.ConfirmAsync("Tirar do grupo?", string.Format(Rocka.Lang.L("{0} deixa de receber as mensagens deste grupo, e o grupo fica a saber."), who.Name), "tirar")) People_Do(who, GroupDo.Remove, "a tirar...");
                });
            }
            FrameworkElement at = People.ContainerFromItem(row) as FrameworkElement ?? People;
            menu.ShowAt(at);
        }

        private static void Put(MenuFlyout menu, string text, Action act)
        {
            MenuFlyoutItem item = new MenuFlyoutItem { Text = text };
            item.Click += (s, a) => act();
            menu.Items.Add(item);
        }

        private void People_Do(ZapMember who, GroupDo what, string doing)
        {
            string jid = _jid;
            Change(doing, async c =>
            {
                string not = await c.GroupPeopleAsync(jid, new[] { who.Jid }, what);
                if (not != null) throw new InvalidOperationException(Dialogos.Said(not));
            });
        }

        // asks WhatsApp and then reads the group again: what is shown is what it has, also when the asking failed half way
        private async void Change(string doing, Func<ZapClient, Task> act, bool leaving = false)
        {
            ZapClient client = AppCore.Client;
            if (client == null || _working) return;
            Work(true);
            Facts.Text = Rocka.Lang.L(doing);
            string failed = null;
            try { await Task.Run(() => act(client)); }
            catch (Exception ex)
            {
                AppCore.Log.Warn("grupo: " + doing, ex);
                failed = Dialogos.Why(ex);
            }
            ChatPage.ForgetMembers(_jid);
            if (failed != null) await Dialogos.TellAsync("Não ficou feito", failed);
            if (leaving && failed == null)
            {
                // the group no longer answers to who left it
                Bar.Visibility = Visibility.Collapsed;
                People.ItemsSource = null;
                _group = null;
                Facts.Text = Rocka.Lang.L("Saíste do grupo.");
                Work(false);
                return;
            }
            await ReadAsync(client, true);
            Work(false);
        }

        // while something is being asked nothing else can be: a touch that did nothing would look done
        private void Work(bool on)
        {
            _working = on;
            Bar.IsEnabled = People.IsEnabled = !on;
            Busy.IsActive = on;
        }

        private void Add_Click(object sender, RoutedEventArgs e) { if (_jid != null) Frame.Navigate(typeof(PeoplePage), _jid); }

        private void Link_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout menu = new MenuFlyout();
            Put(menu, "copiar a ligação do grupo", () => Link(false));
            Put(menu, "anular a ligação e fazer outra", async () =>
            {
                if (await Zap.Ui.ConfirmAsync("Anular a ligação?", "Quem tiver a ligação antiga deixa de poder entrar com ela.", "anular")) Link(true);
            });
            menu.ShowAt(sender as FrameworkElement);
        }

        private async void Link(bool renew)
        {
            ZapClient client = AppCore.Client;
            if (client == null || _working) return;
            string jid = _jid;
            Work(true);
            try
            {
                string link = await Task.Run(() => client.GroupLinkAsync(jid, renew));
                if (link == null) { await Dialogos.TellAsync("Não ficou feito", "O WhatsApp não deu a ligação."); return; }
                Windows.ApplicationModel.DataTransfer.DataPackage package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(link);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                await Dialogos.TellAsync("Ligação copiada", Rocka.Lang.L("Quem a tiver pode entrar no grupo. Cola-a numa conversa.") + "\n\n" + link);
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("grupo: ligacao", ex);
                await Dialogos.TellAsync("Não ficou feito", Dialogos.Why(ex));
            }
            finally { Work(false); }
        }

        private async void Name_Click(object sender, RoutedEventArgs e)
        {
            string jid = _jid, name = await Dialogos.AskAsync("Nome do grupo", GroupName.Text, "nome do grupo", 100);
            if (string.IsNullOrEmpty(name) || name == GroupName.Text) return;
            Change("a mudar...", c => c.RenameGroupAsync(jid, name));
        }

        private async void About_Click(object sender, RoutedEventArgs e)
        {
            string jid = _jid, before = _group != null ? _group.Description ?? string.Empty : string.Empty, text = await Dialogos.AskAsync("Descrição do grupo", before, "descrição", 2048, "guardar", true);
            if (text == null || text == before.Trim()) return;
            Change("a mudar...", c => c.DescribeGroupAsync(jid, text));
        }

        private static readonly int[] Lives = { 0, 86400, 7 * 86400, 90 * 86400 };

        private async void Timer_Click(object sender, RoutedEventArgs e)
        {
            if (_group == null) return;
            string jid = _jid;
            int now = Array.IndexOf(Lives, _group.Timer);
            int pick = await Dialogos.ChooseAsync("Mensagens temporárias", "As mensagens novas desaparecem para todos ao fim de:", Lives.Select(s => s == 0 ? Rocka.Lang.L("nunca") : Zap.Ui.Span(s)).ToList(), now);
            if (pick < 0 || pick == now) return;
            Change("a mudar...", c => c.GroupTimerAsync(jid, Lives[pick]));
        }

        private static readonly string[] Who = { "todos", "só os administradores" };

        private async void Write_Click(object sender, RoutedEventArgs e)
        {
            if (_group == null) return;
            string jid = _jid;
            int now = _group.OnlyAdmins ? 1 : 0, pick = await Dialogos.ChooseAsync("Quem pode escrever", null, Who, now);
            if (pick >= 0 && pick != now) Change("a mudar...", c => c.OnlyAdminsWriteAsync(jid, pick == 1));
        }

        private async void Edit_Click(object sender, RoutedEventArgs e)
        {
            if (_group == null) return;
            string jid = _jid;
            int now = _group.Locked ? 1 : 0, pick = await Dialogos.ChooseAsync("Quem pode mudar o grupo", "O nome, a descrição e as mensagens temporárias.", Who, now);
            if (pick >= 0 && pick != now) Change("a mudar...", c => c.OnlyAdminsEditAsync(jid, pick == 1));
        }

        private async void Leave_Click(object sender, RoutedEventArgs e)
        {
            string jid = _jid;
            if (!await Zap.Ui.ConfirmAsync("Sair do grupo?", "Deixas de receber as mensagens, e o grupo fica a saber. Para voltar, alguém tem de te adicionar. A conversa fica guardada aqui.", "sair")) return;
            Change("a sair...", c => c.LeaveGroupAsync(jid), true);
        }
    }
}

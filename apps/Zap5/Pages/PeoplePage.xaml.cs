using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    // The parameter is the group to put them in; none: a new group.
    public sealed partial class PeoplePage : Page
    {
        private string _group;
        private List<ChatRow> _all = new List<ChatRow>();
        private readonly Dictionary<string, string> _chosen = new Dictionary<string, string>();   // the list forgets what is filtered away: this does not
        private bool _filling, _working;

        public PeoplePage() { this.InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _group = e.Parameter as string;
            if (_group != null)
            {
                Heading.Text = Rocka.Lang.L("adicionar pessoas");
                NameBox.Visibility = Visibility.Collapsed;
                DoneButton.Label = Rocka.Lang.L("adicionar");
            }
            ZapClient client = AppCore.Client;
#if DEBUG
            if (client == null)
            {
                if (_group == "poll") { Task a = Dialogos.PollAsync(new Dialogos.Poll { Question = "Que dia dá mais jeito?", Options = new List<string> { "sexta", "sábado" } }); }
                if (_group == "write") { foreach (Windows.UI.Xaml.Controls.Primitives.Popup p in Windows.UI.Xaml.Media.VisualTreeHelper.GetOpenPopups(Window.Current)) { ContentDialog old = p.Child as ContentDialog; if (old != null) old.Hide(); } await Task.Delay(400); Task a = Dialogos.WriteStatusAsync(new Dialogos.Written { Text = "Fim de semana na serra" }, "Para os teus contactos: 42. Desaparece ao fim de 24 horas."); }
                _all = new[] { "Ana", "Inês", "Joana", "Marta", "Rui", "Tiago" }.Select((n, i) => new ChatRow { Jid = i + "@s.whatsapp.net", Name = n, Preview = "+35191234567" + i }).ToList();
                _chosen["1@s.whatsapp.net"] = "Inês";
                Fill();
                Tell();
                return;
            }
#endif
            if (client == null) return;
            string group = _group, me = client.MyJid;
            Busy.IsActive = true;
            try
            {
                _all = await Task.Run(async () =>
                {
                    List<ZapMember> there = group == null ? new List<ZapMember>() : (await client.GroupAsync(group)).Members;
                    HashSet<string> inside = new HashSet<string>(there.Select(m => m.ChatJid));
                    if (me != null) { int at = me.IndexOf('@'), colon = me.IndexOf(':'); inside.Add(colon > 0 && colon < at ? me.Substring(0, colon) + me.Substring(at) : me); }
                    return client.Chats.Contacts().Where(c => !inside.Contains(c[0]) && !client.IsBlocked(c[0]))
                        .Select(c => new ChatRow { Jid = c[0], Name = c[1], Preview = c[0].EndsWith("@lid", StringComparison.Ordinal) ? string.Empty : ChatStore.FormatJid(c[0]), PhotoUrl = AvatarCache.PathFor(c[0]) }).ToList();
                });
                Fill();
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("escolher pessoas: falhou", ex);
                Facts.Text = Rocka.Lang.L("Não consegui ver os membros: ") + Dialogos.Why(ex);
            }
            finally { Busy.IsActive = false; }
        }

        private void Fill()
        {
            string word = Find.Text.Trim();
            List<ChatRow> shown = word.Length == 0 ? _all : _all.Where(r => r.Name.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0 || (r.Preview ?? string.Empty).Contains(word)).ToList();
            _filling = true;
            try
            {
                People.ItemsSource = shown;
                foreach (ChatRow r in shown) if (_chosen.ContainsKey(r.Jid)) People.SelectedItems.Add(r);
            }
            finally { _filling = false; }
            Empty.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Find_TextChanged(object sender, TextChangedEventArgs e) { Fill(); }
        private void Name_TextChanged(object sender, TextChangedEventArgs e) { Tell(); }

        private void People_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling) return;
            foreach (object o in e.AddedItems) { ChatRow r = o as ChatRow; if (r != null) _chosen[r.Jid] = r.Name; }
            foreach (object o in e.RemovedItems) { ChatRow r = o as ChatRow; if (r != null) _chosen.Remove(r.Jid); }
            Tell();
        }

        private void Tell()
        {
            Facts.Text = _chosen.Count == 0 ? Rocka.Lang.L("Escolhe quem entra.") : _chosen.Count + ": " + string.Join(", ", _chosen.Values);
            DoneButton.IsEnabled = !_working && _chosen.Count > 0 && (_group != null || NameBox.Text.Trim().Length > 0);
        }

        // someone who is not in the contacts
        private async void Number_Click(object sender, RoutedEventArgs e)
        {
            string typed = await Dialogos.AskAsync("Escrever um número", null, "número, com indicativo", 30, "adicionar", false, Windows.UI.Xaml.Input.InputScopeNameValue.TelephoneNumber);
            if (string.IsNullOrEmpty(typed)) return;
            string jid = Zap.Ui.JidFromNumber(typed);
            if (jid == null) { await Dialogos.TellAsync("Número incompleto", "Escreve o número com o indicativo do país, por exemplo 351 912 345 678."); return; }
            ZapClient client = AppCore.Client;
            string name = client != null ? client.Chats.DisplayName(jid) : ChatStore.FormatJid(jid);
            if (_all.All(r => r.Jid != jid)) _all.Insert(0, new ChatRow { Jid = jid, Name = name, Preview = ChatStore.FormatJid(jid), PhotoUrl = AvatarCache.PathFor(jid) });
            _chosen[jid] = name;
            Find.Text = string.Empty;
            Fill();
            Tell();
        }

        private async void Done_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null || _working || _chosen.Count == 0) return;
            List<string> people = _chosen.Keys.ToList();
            string name = NameBox.Text.Trim(), group = _group;
            _working = true;
            Tell();
            Busy.IsActive = true;
            Facts.Text = Rocka.Lang.L(group == null ? "a criar o grupo..." : "a adicionar...");
            try
            {
                if (group != null)
                {
                    string not = await Task.Run(() => client.GroupPeopleAsync(group, people, GroupDo.Add));
                    ChatPage.ForgetMembers(group);
                    if (not != null) await Dialogos.TellAsync("Nem todos entraram", Dialogos.Said(not));
                    if (Frame != null && ReferenceEquals(Frame.Content, this) && Frame.CanGoBack) Frame.GoBack();
                    return;
                }
                ZapNewGroup made = await Task.Run(() => client.CreateGroupAsync(name, people));
                if (made.Missing != null) await Dialogos.TellAsync("Grupo criado", Rocka.Lang.L("Não entraram, talvez por só aceitarem convites: ") + made.Missing + ". " + Rocka.Lang.L("Podes mandar-lhes a ligação do grupo."));
                if (Frame == null || !ReferenceEquals(Frame.Content, this)) return;   // left meanwhile: the group is in the list
                Frame.Navigate(typeof(ChatPage), made.Jid);
                PageStackEntry here = Frame.BackStack.LastOrDefault();
                if (here != null && here.SourcePageType == typeof(PeoplePage)) Frame.BackStack.Remove(here);   // back goes to the list, not to a form already used
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("grupo: nao ficou feito", ex);
                await Dialogos.TellAsync("Não ficou feito", Dialogos.Why(ex));
            }
            finally
            {
                _working = false;
                Busy.IsActive = false;
                Tell();
            }
        }
    }
}

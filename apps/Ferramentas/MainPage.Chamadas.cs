using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Windows.ApplicationModel.Calls;
using Windows.Foundation.Metadata;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;

namespace Ferramentas
{
    /// <summary>One call of the last ones, to choose who is blocked.</summary>
    public sealed class Chamada { internal string Numero; public string Nome { get; internal set; } public string Quando { get; internal set; } public override string ToString() { return Nome + ", " + Quando; } }

    /// <summary>
    /// The system's own blocking, asked for by the app: Windows refuses the call, with the app closed too. There is no way to read the list the system has,
    /// only to give it a whole one, so the app keeps its own and says so. No number is ever written to the log.
    /// </summary>
    public sealed partial class MainPage
    {
        private List<string> _blocked = new List<string>(); private bool _lost, _calls, _loadingCalls, _callsBusy; private string _home;
        private static string BlockedFile { get { return Path.Combine(ApplicationData.Current.LocalFolder.Path, "bloqueados.txt"); } }
        private string Elsewhere { get { return T("Podes bloquear na app Telefone: nas chamadas, segura o número e escolhe bloquear.", "You can block in the Phone app: in the calls, hold the number and choose block."); } }

        private void StartCalls()
        {
            PrivateSwitch.Header = T("bloquear números privados", "block private numbers"); UnknownSwitch.Header = T("bloquear números desconhecidos", "block unknown numbers"); foreach (ToggleSwitch s in new[] { PrivateSwitch, UnknownSwitch }) { s.OnContent = T("ligado", "on"); s.OffContent = T("desligado", "off"); }
            UnknownNote.Text = T("Podes perder chamadas de quem não tens guardado: o hospital, a escola, uma entrega.", "You may miss calls from people you have not saved: the hospital, the school, a delivery."); NumberBox.PlaceholderText = T("número", "number"); BlockButton.Content = T("bloquear este número", "block this number"); RecentButton.Content = T("escolher das chamadas recentes", "choose from recent calls");
            try { _home = Windows.Globalization.PhoneNumberFormatting.PhoneNumberFormatter.GetCountryCodeForRegion(new Windows.Globalization.GeographicRegion().CodeTwoLetter).ToString(); if (_home == "0") _home = null; } catch (Exception) { }
            try { string from = File.Exists(BlockedFile) ? BlockedFile : BlockedFile + ".novo"; if (File.Exists(from)) _blocked = File.ReadAllLines(from).Where(l => l.Length > 0).Distinct().ToList(); }   // it stopped between the two
            catch (Exception ex) { _lost = true; Rocka.Falhas.Write("chamadas", ex, "own list"); }   // not taken for an empty one: the next number would throw the others away
            _calls = ApiInformation.IsTypePresent("Windows.ApplicationModel.Calls.PhoneCallBlocking");
#if DEBUG
            if (Demo) { _calls = true; _blocked = new List<string> { "210000001", "912000002", "+44700000003" }; }
#endif
        }

        private void ShowCalls()
        {
            Blocked.ItemsSource = _blocked.ToList(); bool can = _calls;
            if (_calls && !Demo) { _loadingCalls = true; try { ReadSwitches(); } catch (Exception ex) { Rocka.Falhas.Write("chamadas", ex, "read"); can = false; } finally { _loadingCalls = false; } }
            PrivateSwitch.IsEnabled = UnknownSwitch.IsEnabled = can; BlockButton.IsEnabled = RecentButton.IsEnabled = NumberBox.IsEnabled = can && !_lost;
            CallsNote.Text = can && _lost ? T("Não consegui ler a lista guardada, por isso não lhe mexo. Fecha a app e abre-a outra vez.", "I could not read the saved list, so I leave it alone. Close the app and open it again.") : can ? T("É o próprio Windows que recusa a chamada, mesmo com esta app fechada. A lista daqui substitui a que já tenhas na app Telefone.", "Windows itself refuses the call, even with this app closed. The list here replaces the one you may have in the Phone app.") : T("Este telemóvel não deixa as apps bloquear chamadas. ", "This phone does not let apps block calls. ") + Elsewhere;
        }

        // apart, so that a system without these calls never has to load them
        [MethodImpl(MethodImplOptions.NoInlining)] private void ReadSwitches() { PrivateSwitch.IsOn = PhoneCallBlocking.BlockPrivateNumbers; UnknownSwitch.IsOn = PhoneCallBlocking.BlockUnknownNumbers; }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool Switch(bool unknown, bool on) { if (unknown) { PhoneCallBlocking.BlockUnknownNumbers = on; return PhoneCallBlocking.BlockUnknownNumbers == on; } PhoneCallBlocking.BlockPrivateNumbers = on; return PhoneCallBlocking.BlockPrivateNumbers == on; }
        [MethodImpl(MethodImplOptions.NoInlining)] private static async Task<bool> GiveAsync(List<string> all) { return await PhoneCallBlocking.SetCallBlockingListAsync(all); }

        private void Private_Toggled(object sender, RoutedEventArgs e) { Toggle(PrivateSwitch, false); }
        private void Unknown_Toggled(object sender, RoutedEventArgs e) { Toggle(UnknownSwitch, true); }

        private async void Toggle(ToggleSwitch s, bool unknown)
        {
            if (_loadingCalls || Demo) return; bool ok = false; try { ok = Switch(unknown, s.IsOn); } catch (Exception ex) { Rocka.Falhas.Write("chamadas", ex, "switch"); }
            if (ok) return; _loadingCalls = true; s.IsOn = !s.IsOn; _loadingCalls = false; await SayAsync(T("O telemóvel não aceitou a mudança. ", "The phone did not accept the change. ") + Elsewhere);
        }

        // the list only changes here when the phone took it
        private async Task<bool> ChangeAsync(List<string> next)
        {
            if (_callsBusy) return false; _callsBusy = true; bool ok = false;
            bool kept = true;
            try
            {
                if (!Demo) File.WriteAllLines(BlockedFile + ".novo", next);   // first here: with no space left nothing is asked of the system
                ok = Demo || await GiveAsync(next.SelectMany(n => Contas.Formas(n, _home)).Distinct().ToList());
                if (ok) { _blocked = next; if (!Demo) try { if (File.Exists(BlockedFile)) File.Delete(BlockedFile); File.Move(BlockedFile + ".novo", BlockedFile); } catch (Exception ex) { kept = false; Rocka.Falhas.Write("chamadas", ex, "keep"); } }
                else if (File.Exists(BlockedFile)) File.Delete(BlockedFile + ".novo");
            }
            catch (Exception ex) { Rocka.Falhas.Write("chamadas", ex, "list"); }
            finally { _callsBusy = false; }
            Blocked.ItemsSource = _blocked.ToList(); if (!ok) await SayAsync(T("O telemóvel não aceitou a lista. ", "The phone did not accept the list. ") + Elsewhere); else if (!kept) await SayAsync(T("O telemóvel aceitou, mas não consegui guardar a lista aqui. Vê se há espaço livre e muda-a outra vez.", "The phone accepted it, but I could not save the list here. Check the free space and change it again.")); return ok;
        }

        private async Task BlockAsync(string raw)
        {
            string n = Contas.Numero(raw, _home); if (n == null) { await SayAsync(T("Isto não parece um número de telefone.", "This does not look like a phone number.")); return; }
            if (await ChangeAsync(new[] { n }.Concat(_blocked.Where(x => x != n)).ToList())) NumberBox.Text = string.Empty;
        }

        private async void Block_Click(object sender, RoutedEventArgs e) { await BlockAsync(NumberBox.Text); }
        private void Free_Loaded(object sender, RoutedEventArgs e) { AutomationProperties.SetName((Button)sender, T("desbloquear", "unblock")); }
        private async void Free_Click(object sender, RoutedEventArgs e) { string n = ((Button)sender).DataContext as string; if (n != null) await ChangeAsync(_blocked.Where(x => x != n).ToList()); }

        private async void Recent_Click(object sender, RoutedEventArgs e)
        {
            if (_callsBusy) return; _callsBusy = true; RecentButton.IsEnabled = false; string pick = null;
            try
            {
                List<Chamada> all = await RecentAsync(); if (all == null) { await SayAsync(T("O telemóvel não deixou ver as chamadas. Escreve o número.", "The phone did not let me see the calls. Type the number.")); return; }
                if (all.Count == 0) { await SayAsync(T("Não há chamadas com número.", "There are no calls with a number.")); return; }
                ListView l = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 380 }; foreach (Chamada c in all) { StackPanel p = new StackPanel { Margin = new Thickness(0, 6, 0, 6), Tag = c }; p.Children.Add(new TextBlock { Text = c.Nome, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis }); p.Children.Add(new TextBlock { Text = c.Quando, FontSize = 13, Opacity = .6 }); l.Items.Add(p); }
                ContentDialog d = new ContentDialog { Title = T("quem não te liga mais?", "who stops calling?"), Content = l, PrimaryButtonText = T("bloquear", "block"), SecondaryButtonText = T("cancelar", "cancel"), IsPrimaryButtonEnabled = false }; l.SelectionChanged += (s, a) => d.IsPrimaryButtonEnabled = l.SelectedItem != null;
                if (await d.ShowAsync() == ContentDialogResult.Primary && l.SelectedItem != null) pick = ((Chamada)((StackPanel)l.SelectedItem).Tag).Numero;
            }
            catch (Exception ex) { Rocka.Falhas.Write("chamadas", ex, "recent"); await SayAsync(T("O telemóvel não deixou ver as chamadas. Escreve o número.", "The phone did not let me see the calls. Type the number.")); }
            finally { _callsBusy = false; RecentButton.IsEnabled = true; }
            if (pick != null) await BlockAsync(pick);
        }

        private async Task<List<Chamada>> RecentAsync()
        {
            PhoneCallHistoryStore s = await PhoneCallHistoryManager.RequestStoreAsync(PhoneCallHistoryStoreAccessType.AllEntriesLimitedReadWrite); if (s == null) return null;
            List<Chamada> all = new List<Chamada>(); HashSet<string> seen = new HashSet<string>(_blocked); PhoneCallHistoryEntryReader r = s.GetEntryReader();
            for (int turn = 0; turn < 10 && all.Count < 30; turn++)
            {
                IReadOnlyList<PhoneCallHistoryEntry> some = await r.ReadBatchAsync(); if (some.Count == 0) break;
                foreach (PhoneCallHistoryEntry x in some) { if (x.Address == null || x.IsCallerIdBlocked) continue; string n = Contas.Numero(x.Address.RawAddress, _home); if (n == null || !seen.Add(n) || all.Count >= 30) continue; all.Add(new Chamada { Numero = x.Address.RawAddress, Nome = string.IsNullOrEmpty(x.Address.DisplayName) ? n : x.Address.DisplayName, Quando = n + " · " + x.StartTime.LocalDateTime.ToString("g", Cult) }); }
            }
            return all;
        }
    }
}

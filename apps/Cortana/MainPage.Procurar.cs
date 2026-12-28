using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Cortana
{
    // the one search on the sheet (docs/pesquisa-resposta-video.md): lines come in, app by app, as each one answers
    public sealed partial class MainPage
    {
        private readonly ObservableCollection<FindRow> _found = new ObservableCollection<FindRow>();
        private int _turn;   // each question; closing the sheet or asking something else ends the one before

        private bool Mine(int turn) { return turn == _turn && Sheet.Visibility == Visibility.Visible; }
        private void EndSearch() { _turn++; _found.Clear(); FindList.Visibility = Visibility.Collapsed; }

        private static Task WebAsync(string asked) { return Web.OpenAsync(new Uri("https://www.google.com/search?q=" + Uri.EscapeDataString(asked))); }

        private async Task FindAsync(string asked)
        {
            int turn = ++_turn;
            string[] words = Rocka.Achar.Palavras(asked);
            _found.Clear();
            if (FindList.ItemsSource == null) FindList.ItemsSource = _found;
            FindList.MaxHeight = Math.Max(200, ActualHeight - 210);
            FindList.Visibility = Visibility.Visible;
            Sheet.Visibility = Visibility.Visible;
            AnswerText.Text = L.T("A procurar no telemóvel…", "Looking in the phone…");
            _found.Add(new FindRow { Place = -1, Title = L.T("procurar na Internet", "search the Internet"), Go = () => WebAsync(asked) });

            Stopwatch clock = Stopwatch.StartNew();
            List<string> mute = new List<string>(), old = new List<string>();
            Action<Procurar.Fim, string> told = (end, name) => { if (end == Procurar.Fim.Mute) mute.Add(name); else if (end == Procurar.Fim.Old) old.Add(name); };
            Func<Task<Procurar.Part>, int, string, Task> own = async (work, place, name) => { Procurar.Part p = await work; if (!Mine(turn)) return; Put(place, name, p.Rows); told(p.End, name); };
            Func<string, int, string, int, Task> app = async (package, place, name, wait) => { Procurar.Fim end = await Procurar.AskAsync(package, asked, wait, rows => { if (!Mine(turn)) return false; Put(place, name, rows); return true; }); if (Mine(turn)) told(end, name); };
            await Task.WhenAll(
                own(Procurar.PeopleAsync(words, asked), 0, L.T("Contactos", "Contacts")),
                own(Procurar.CalendarAsync(words), 1, L.T("Agenda", "Calendar")),
                app("Notas", 2, Rocka.Nomes.De("Notas", Profile.Lang), 8000),
                app("Zap5", 3, "Relay", 20000),   // it has to wake up and open what is encrypted; the others do not wait for it
                app("Tubo", 4, "Short", 8000),
                own(Procurar.LaterAsync(words, h => Frame.Navigate(typeof(ReadPage), Data.Pack(new List<Headline> { h }))), 5, L.T("Ler mais tarde", "Read later")));
            if (!Mine(turn)) return;

            int n = _found.Count(r => !r.Head && r.Place >= 0);
            string say = n == 0 ? L.T("Não encontrei nada no telemóvel.", "I found nothing in the phone.") : n == 1 ? L.T("Encontrei 1 coisa.", "I found 1 thing.") : L.F("Encontrei {0} coisas.", "I found {0} things.", n);
            // who did not answer is said: it is not the same as having nothing
            foreach (string s in mute) say += "\n" + L.F("{0}: não respondeu.", "{0}: did not answer.", s);
            foreach (string s in old) say += "\n" + L.F("{0}: atualiza a app para eu procurar lá.", "{0}: update the app so I can look there.", s);
            AnswerText.Text = say;
            // nothing here, everyone answered and it was quick: the Internet, as always. Later than that the person decides
            if (n == 0 && mute.Count == 0 && old.Count == 0 && clock.Elapsed.TotalSeconds < 6 && Window.Current.Visible)
            {
                CloseSheet();
                await WebAsync(asked);
            }
        }

        // under the name of its app, in the order of the apps whatever the order they answer in
        private void Put(int place, string name, List<FindRow> rows)
        {
            if (rows.Count == 0) return;
            int at = _found.TakeWhile(r => r.Place <= place).Count();
            if (!_found.Any(r => r.Place == place)) _found.Insert(at++, new FindRow { Place = place, Head = true, Title = name });
            foreach (FindRow r in rows) { r.Place = place; _found.Insert(at++, r); }
        }

        private async void Find_Click(object sender, ItemClickEventArgs e)
        {
            FindRow r = e.ClickedItem as FindRow;
            if (r == null || r.Go == null) return;
            try { await r.Go(); }   // the sheet stays: coming back, the other lines are still there
            catch (Exception) { AnswerText.Text = L.T("Não abriu. Tenta outra vez.", "It did not open. Try again."); }
        }
    }
}

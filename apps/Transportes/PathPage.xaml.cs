using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Transportes
{
    /// <summary>What the page of a way is asked for: one trip (kept or online), or a whole line.</summary>
    internal sealed class Caminho { public Rede Rede; public int Viagem = -1, Linha = -1; public string ViagemId, Aqui, Titulo; public Horario Horario; }   // the timetable the numbers belong to: there may be a newer one by now

    public sealed partial class PathPage : Page
    {
        private Caminho _c; private List<KeyValuePair<string, List<Passo>>> _ways; private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        public PathPage() { this.InitializeComponent(); }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _c = (Caminho)e.Parameter; Head.AppName = _c.Rede.Nome; NameText.Text = _c.Titulo; NoteText.Text = T("a ver o percurso…", "looking at the way…"); Horario h = _c.Horario;
            try
            {
                List<Parada> l = null;
                if (_c.Linha >= 0 && h != null)
                {
                    _ways = await Task.Run(() => h.Sentidos(_c.Linha, DateTime.Today)); foreach (var w in _ways) Ways.Items.Add(T("para ", "to ") + w.Key + "  (" + w.Value.Count + T(" paragens)", " stops)")); if (_ways.Count == 0) { NoteText.Text = T("Esta linha não tem viagens nos próximos dias.", "This line has no trips in the next days."); return; }
                    NoteText.Text = T("As horas são as de uma viagem de exemplo. Toca numa paragem para veres as partidas.", "The hours are those of one trip, as an example. Touch a stop to see its departures."); Ways.Visibility = Visibility.Visible; Ways.SelectedIndex = 0; return;
                }
                if (_c.Viagem >= 0 && h != null) { List<Passo> p = await Task.Run(() => h.Percurso(_c.Viagem)); l = Make(h, p); } else if (_c.ViagemId != null) l = await Online.ViagemAsync(_c.ViagemId);
                if (l == null || l.Count == 0) { NoteText.Text = T("Não há percurso para esta viagem.", "There is no way for this trip."); return; }
                NoteText.Text = T("Horas do horário, não ao vivo.", "Hours of the timetable, not live."); Stops.ItemsSource = l; Parada at = l.FirstOrDefault(x => x.Aqui = x.Id == _c.Aqui); if (at != null) Stops.ScrollIntoView(at, ScrollIntoViewAlignment.Leading);
            }
            catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, "way"); NoteText.Text = T("Não consegui ver o percurso.", "I could not see the way."); }
        }

        private static List<Parada> Make(Horario h, List<Passo> p) { return p.Select(x => new Parada { Id = h.Paragens[x.Paragem].Id, Nome = h.Paragens[x.Paragem].Nome, Hora = Parada.Escrever(x.Segundos) }).ToList(); }
        private void Ways_Changed(object sender, SelectionChangedEventArgs e) { Horario h = _c.Horario; if (Ways.SelectedIndex >= 0 && h != null) Stops.ItemsSource = Make(h, _ways[Ways.SelectedIndex].Value); }
        private void Stop_Click(object sender, ItemClickEventArgs e)
        {
            Parada x = (Parada)e.ClickedItem; Horario h = _c.Horario; Paragem p = h == null ? null : h.Paragens.FirstOrDefault(k => k.Id == x.Id); Frame.Navigate(typeof(StopPage), p != null ? Sitio.De(_c.Rede, h, p) : new Sitio { Rede = _c.Rede.Id, Id = x.Id, Nome = x.Nome, Linhas = "" });
        }
    }
}

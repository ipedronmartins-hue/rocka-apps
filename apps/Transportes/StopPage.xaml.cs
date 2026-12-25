using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Transportes
{
    /// <summary>What leaves one stop next. The kept timetable shows at once; what really runs takes its place if it comes in a few seconds.</summary>
    public sealed partial class StopPage : Page
    {
        private const int Many = 30; private Sitio _at; private Rede _net; private List<Partida> _all; private string _from = ""; private int _turn; private readonly DispatcherTimer _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) }; private int _ticks; private bool _loading, _failed, _expired;
        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        internal static readonly TimeZoneInfo Zone = Lisbon();
        private static TimeZoneInfo Lisbon() { foreach (string n in new[] { "GMT Standard Time", "Europe/Lisbon" }) try { return TimeZoneInfo.FindSystemTimeZoneById(n); } catch (Exception) { } return TimeZoneInfo.Local; }

        public StopPage() { this.InitializeComponent(); StarButton.Label = T("guardar", "save"); AgainButton.Label = T("atualizar", "refresh"); _clock.Tick += (s, e) => { if (++_ticks % 2 == 0) Load(false); else Show(); }; }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _at = (Sitio)e.Parameter; _net = Redes.De(_at.Rede); Head.AppName = _net.Nome; NameText.Text = _at.Nome; StarButton.IsChecked = Guardadas.Tem(_at); Window.Current.VisibilityChanged += Seen; _clock.Start(); Load(true);
        }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { _turn++; _clock.Stop(); Window.Current.VisibilityChanged -= Seen; }
        private void Seen(object sender, Windows.UI.Core.VisibilityChangedEventArgs e) { if (e.Visible) { _clock.Start(); Load(true); } else _clock.Stop(); }

        private async void Load(bool asked)
        {
            if (_loading && !asked) return; _loading = true; int turn = ++_turn; bool failed = false;
            try
            {
                await Redes.AbrirAsync(); Horario h = _net.Horario; Paragem p = h == null ? null : h.Paragens.FirstOrDefault(x => x.Id == _at.Id); _expired = h != null && !_net.Boa; bool here = p != null && (_net.Boa || DateTime.Today == h.Ate.AddDays(1) && (await Task.Run(() => h.Proximas(p, DateTime.UtcNow, Zone, 1))).Count > 0);   // last night's trips still run after the last day
                if (here) { List<Partida> l = await Task.Run(() => h.Proximas(p, DateTime.UtcNow, Zone, Many)); if (turn != _turn) return; if (_all == null || !_all.Any(x => x.AoVivo)) { _all = l; _from = T("Horário guardado, serve até ", "Kept timetable, good until ") + h.Ate.ToString("d", Rocka.Lingua.Culture) + (_net.Falta <= 7 ? T(". Está a acabar: vê em horários se já há outro", ". It ends soon: see in timetables if there is another") : ""); Show(); } }
#if DEBUG
                if (Redes.Demo) { Provas.AoVivo(_all); Show(); return; }
#endif
                if (_net.Otp != null && (!here || _net.AoVivo))
                {
                    if (_all == null) NoteText.Text = T("a perguntar ao Porto Digital…", "asking Porto Digital…");
                    try { List<Partida> l = await Online.PartidasAsync(_net, _at.Id, Many); if (turn != _turn) return; if (l.Count > 0 || !here) { _all = l; _from = _net.AoVivo ? T("Porto Digital, às ", "Porto Digital, at ") + DateTime.Now.ToString("t", Rocka.Lingua.Culture) : T("Horário, pelo Porto Digital", "Timetable, from Porto Digital"); } }
                    catch (Exception ex)
                    {
                        if (turn != _turn) return; failed = true; Rocka.Falhas.Write("transportes", ex, "board");
                        if (here) { List<Partida> l = await Task.Run(() => h.Proximas(p, DateTime.UtcNow, Zone, Many)); if (turn != _turn) return; _all = l; _from = T("Sem tempo real agora: horário guardado", "No live times now: kept timetable"); }   // an old "live" is worse than the timetable
                        else { _all = null; _from = ""; }
                    }
                }
                if (turn == _turn) { _failed = failed; Show(); }
            }
            catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, "stop"); if (turn == _turn) NoteText.Text = Rocka.Falhas.Say(ex); }
            finally { if (turn == _turn) _loading = false; }
        }

        private void Show()
        {
            if (_all == null) { Board.ItemsSource = null; NoteText.Text = _expired ? T("O horário guardado já acabou. Atualiza-o em horários.", "The kept timetable has ended. Update it in timetables.") : _failed ? T("Não consegui saber as partidas pela internet. Se guardares esta rede em horários, funciona sem ela.", "I could not get the departures over the internet. If you keep this network in timetables, it works without it.") : _net.Otp == null ? T("Esta paragem não está nos horários guardados. Vê em horários se a rede está lá.", "This stop is not in the kept timetables. See in timetables if the network is there.") : NoteText.Text; return; }
            DateTime now = DateTime.UtcNow; List<Quadro> l = _all.Where(p => p.Hora > now.AddSeconds(-30)).OrderBy(p => p.Hora).Select(p => Make(p, now)).ToList(); Board.ItemsSource = l; NoteText.Text = l.Count > 0 ? _from : T("Sem partidas nas próximas horas. ", "No departures in the next hours. ") + _from;
        }

        private static Quadro Make(Partida p, DateTime now)
        {
            DateTime t = TimeZoneInfo.ConvertTime(p.Hora, TimeZoneInfo.Utc, Zone), today = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Utc, Zone).Date; int min = (int)Math.Floor((p.Hora - now).TotalMinutes); string hour = t.ToString("HH:mm"), day = t.Date == today ? "" : t.Date == today.AddDays(1) ? T(" · amanhã", " · tomorrow") : " · " + t.ToString("ddd", Rocka.Lingua.Culture), note = T("horário", "timetable");
            if (p.Suprimida) note = T("não se realiza", "cancelled"); else if (p.AoVivo) { int late = (int)Math.Round((p.Hora - p.Prevista).TotalMinutes); note = T("ao vivo", "live") + (min < 60 ? " · " + hour : "") + (late > 1 ? " · " + late + T(" min atrasado", " min late") : late < -1 ? " · " + -late + T(" min adiantado", " min early") : ""); } else if (min < 60) note += " · " + hour;
            return new Quadro { P = p, Quando = p.Suprimida || min >= 60 ? hour : min < 1 ? T("agora", "now") : min + " min", Nota = note + day };
        }

        private void Again_Click(object sender, RoutedEventArgs e) { Load(true); }
        private async void Star_Click(object sender, RoutedEventArgs e) { if (string.IsNullOrEmpty(_at.Linhas) && _all != null) _at.Linhas = Sitio.Juntar(_all.Select(p => p.Linha.Nome), _all.Select(p => p.Destino)); bool ok = Guardadas.Mudar(_at); StarButton.IsChecked = Guardadas.Tem(_at); if (!ok) await MainPage.SayAsync(T("Não consegui guardar. Vê se há espaço livre.", "I could not save it. Check the free space.")); }
        private void Trip_Click(object sender, ItemClickEventArgs e) { Partida p = ((Quadro)e.ClickedItem).P; Frame.Navigate(typeof(PathPage), new Caminho { Rede = _net, Viagem = p.Viagem, ViagemId = p.ViagemId, Horario = p.Origem, Aqui = _at.Id, Titulo = p.Linha.Nome + "  " + p.Destino }); }
    }
}

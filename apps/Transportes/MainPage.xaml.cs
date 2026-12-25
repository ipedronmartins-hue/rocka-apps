using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Geolocation;
using Windows.Networking.Connectivity;
using Windows.System.Display;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Transportes
{
    public sealed partial class MainPage : Page
    {
        private const int Around = 800; private int _turn; private bool _started, _dialog, _filling; private CancellationTokenSource _work; private static DateTime _checked;
        internal static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        public MainPage()
        {
            this.InitializeComponent(); Head.AppName = T("Transportes", "Transport"); NearTab.Header = T("perto", "nearby"); KeptTab.Header = T("guardadas", "saved"); LinesTab.Header = T("linhas", "lines"); NetsTab.Header = T("horários", "timetables");
            NearButton.Label = T("perto de mim", "near me"); LookButton.Label = T("aspeto e agradecimentos", "look and thanks"); FindBox.PlaceholderText = T("nome da paragem", "name of the stop"); StopButton.Content = T("parar", "stop"); LineNets.PlaceholderText = T("rede", "network");
            Window.Current.VisibilityChanged += async (s, e) => { if (e.Visible && _started && !Redes.Demo) { ShowKept(); await CheckAsync(); } };
            NearNote.Text = T("Toca em perto de mim, ou procura uma paragem pelo nome.", "Touch near me, or look for a stop by its name."); KeptNote.Text = T("As paragens que marcares com a estrela ficam aqui.", "The stops you mark with the star stay here.");
            NetsNote.Text = T("Sem isto, a app pergunta pela internet e só conhece a STCP, o Metro e a CP. Guarda aqui os horários das redes que usas: funcionam sem rede. A UNIR só aparece se a guardares.", "Without this the app asks over the internet and only knows STCP, Metro and CP. Keep here the timetables of the networks you use: they work offline. UNIR only shows if you keep it.");
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = Windows.Graphics.Display.DisplayOrientations.Portrait;
            try
            {
#if DEBUG
                if (Redes.Demo) await Provas.FazerAsync(); else await Provas.RealAsync();
#endif
                await Redes.AbrirAsync(); ShowKept(); ShowNets(); ShowLines();
                if (_started) return; _started = true; if (Guardadas.Todas.Count > 0) Tabs.SelectedItem = KeptTab;
#if DEBUG
                if (Redes.Demo) { await ShowNearAsync(41.1523, -8.6093); return; }
#endif
                await CheckAsync();
            }
            catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, "start"); }
        }

        private void Tabs_Changed(object sender, SelectionChangedEventArgs e) { if (Tabs.SelectedItem == KeptTab) ShowKept(); }
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
        private void Stop_Click(object sender, ItemClickEventArgs e) { Frame.Navigate(typeof(StopPage), e.ClickedItem); }
        private void ShowKept() { List<Sitio> all = Guardadas.Todas.ToList(); Kept.ItemsSource = all; List<Rede> ends = Redes.Todas.Where(r => r.Falta <= 7 || r.Nova).ToList(); string s = all.Count == 0 ? T("As paragens que marcares com a estrela ficam aqui.", "The stops you mark with the star stay here.") : "";
            if (ends.Count > 0) s += (s.Length > 0 ? "\n" : "") + T("Vê em horários: ", "See in timetables: ") + string.Join(", ", ends.Select(r => r.Nome + (r.Falta < 0 ? T(" já acabou", " has ended") : r.Nova ? T(" tem horário novo", " has a new timetable") : T(" acaba a ", " ends on ") + r.Horario.Ate.ToString("d", Rocka.Lingua.Culture)))) + "."; KeptNote.Text = s; KeptNote.Visibility = s.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

        // ---- nearby and by name ----

        private async void Near_Click(object sender, RoutedEventArgs e)
        {
            Tabs.SelectedItem = NearTab; int turn = ++_turn; Note(T("a ver onde estás…", "finding where you are…"));
            try
            {
                if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed) { if (turn == _turn) Note(T("A localização está desligada para esta app. Podes ligá-la nas definições do telemóvel, em Privacidade, ou procurar a paragem pelo nome.", "Location is off for this app. You can turn it on in the phone's settings, under Privacy, or look for the stop by its name.")); return; }
                Geoposition p; try { p = await new Geolocator { DesiredAccuracyInMeters = 50 }.GetGeopositionAsync(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(20)); } catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, "near"); if (turn == _turn) Note(T("Não consegui saber onde estás. Procura a paragem pelo nome.", "I could not find where you are. Look for the stop by its name.")); return; }
                if (turn == _turn) await ShowNearAsync(p.Coordinate.Point.Position.Latitude, p.Coordinate.Point.Position.Longitude);
            }
            catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, "near list"); if (turn == _turn) Note(Rocka.Falhas.Say(ex)); }
        }

        private void Note(string s) { NearNote.Text = s; NearNote.Visibility = s.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

        private Task ShowNearAsync(double lat, double lon)
        {
            return SearchAsync(true, (r, h) => { List<Sitio> l = new List<Sitio>(); foreach (Paragem p in h.Paragens) { double m = Horario.Metros(lat, lon, p.Lat, p.Lon); if (m <= Around) { Sitio s = Sitio.De(r, h, p); s.Longe = m; l.Add(s); } } return l; },
                async () => { List<Sitio> l = await Online.PertoAsync(lat, lon, Around); foreach (Sitio s in l) s.Longe = Horario.Metros(lat, lon, s.Lat, s.Lon); return l.Where(s => s.Longe <= Around).ToList(); }, l => l.OrderBy(s => s.Longe), T("Não há paragens a menos de 800 metros.", "There are no stops within 800 metres."));
        }

        private async void Find_Submitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs e)
        {
            string[] words = Horario.Palavras(e.QueryText); if (string.Concat(words).Length < 3) { Note(T("Escreve pelo menos três letras.", "Write at least three letters.")); return; } int turn = ++_turn; Note(T("a procurar…", "looking…"));
            Near.Focus(FocusState.Programmatic);
            try { await SearchAsync(false, (r, h) => h.Paragens.Where(p => Horario.Tem(p.Nome, words) || Horario.Simples(p.Codigo) == words[0] && words.Length == 1).Take(80).Select(p => Sitio.De(r, h, p)).ToList(), () => Online.NomeAsync(e.QueryText.Trim()), l => l.OrderBy(s => s.Nome, StringComparer.CurrentCultureIgnoreCase), T("Não encontrei nenhuma paragem com esse nome.", "I found no stop with that name.")); }
            catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, "find"); if (turn == _turn) Note(Rocka.Falhas.Say(ex)); }
        }

        /// <summary>First what the phone has; the internet is only asked about the networks that are not in it. Where the person is only goes out when the phone has no timetable at all.</summary>
        private async Task SearchAsync(bool place, Func<Rede, Horario, List<Sitio>> here, Func<Task<List<Sitio>>> there, Func<List<Sitio>, IEnumerable<Sitio>> order, string none)
        {
            int turn = _turn; await Redes.AbrirAsync(); List<Rede> kept = Redes.Todas.Where(r => r.Boa).ToList(); List<Sitio> all = await Task.Run(() => kept.SelectMany(r => { Horario h = r.Horario; return h == null ? new List<Sitio>() : here(r, h); }).ToList()); if (turn != _turn) return; Near.ItemsSource = order(all).Take(100).ToList();
            List<Rede> lack = Redes.Todas.Where(r => r.Otp != null && !r.Boa).ToList(); bool ask = lack.Count > 0 && !Redes.Demo && (!place || kept.Count == 0), failed = false;
            if (ask) { if (all.Count == 0) Note(T("a perguntar ao Porto Digital…", "asking Porto Digital…")); try { List<Sitio> more = await there(); if (turn != _turn) return; all.AddRange(more.Where(s => !Redes.De(s.Rede).Boa)); } catch (Exception ex) { failed = true; Rocka.Falhas.Write("transportes", ex, "online"); if (turn != _turn) return; } }
            Near.ItemsSource = order(all).Take(100).ToList(); List<string> note = new List<string>(); if (all.Count == 0) note.Add(failed ? T("Não consegui perguntar pela internet, e o telemóvel não tem paragens que sirvam.", "I could not ask over the internet, and the phone has no stops that fit.") : none); else if (failed) note.Add(T("Sem internet: só as redes guardadas no telemóvel.", "No internet: only the networks kept on the phone."));
            List<string> gone = ask ? new List<string>() : lack.Select(r => r.Nome).ToList(); if (!Redes.Todas.Any(r => r.Otp == null && r.Boa)) gone.Add("UNIR"); if (gone.Count > 0) note.Add(T("Aqui não estão: ", "Not here: ") + string.Join(", ", gone) + T(". Guarda em horários o que usas.", ". Keep in timetables what you use.")); Note(string.Join(" ", note));
        }

        // ---- the lines ----

        private void ShowLines()
        {
            List<Rede> have = Redes.Todas.Where(r => r.Boa).ToList(); Rede at = LineNets.SelectedItem == null ? null : ((RedeLista)((ComboBoxItem)LineNets.SelectedItem).Tag).R; _filling = true; LineNets.Items.Clear(); foreach (Rede r in have) LineNets.Items.Add(new ComboBoxItem { Content = r.Otp == null ? r.Nome + ": " + r.Onde : r.Nome, Tag = new RedeLista { R = r } });
            LineNets.Visibility = have.Count > 0 ? Visibility.Visible : Visibility.Collapsed; LinesNote.Visibility = have.Count > 0 ? Visibility.Collapsed : Visibility.Visible; LinesNote.Text = T("Guarda primeiro uma rede em horários. As linhas e os percursos vêm de lá.", "Keep a network in timetables first. The lines and their stops come from there."); if (have.Count > 0) LineNets.SelectedIndex = Math.Max(0, have.IndexOf(at)); _filling = false; FillLines();
        }
        private void LineNets_Changed(object sender, SelectionChangedEventArgs e) { if (!_filling) FillLines(); }
        private void FillLines()
        {
            ComboBoxItem i = LineNets.SelectedItem as ComboBoxItem; if (i == null) { Lines.ItemsSource = null; return; } Horario h = ((RedeLista)i.Tag).R.Horario; if (h == null) { Lines.ItemsSource = null; return; } List<Linha> l = h.Linhas; Dictionary<string, List<LinhaLista>> by = l.Select((x, n) => new LinhaLista { Numero = n, L = x, H = h }).GroupBy(x => x.Nome).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Longo).ToList()); Lines.ItemsSource = Sitio.Ordem(by.Keys).SelectMany(k => by[k]).ToList();
        }
        private void Line_Click(object sender, ItemClickEventArgs e) { LinhaLista l = (LinhaLista)e.ClickedItem; ComboBoxItem i = LineNets.SelectedItem as ComboBoxItem; if (i != null) Frame.Navigate(typeof(PathPage), new Caminho { Rede = ((RedeLista)i.Tag).R, Linha = l.Numero, Horario = l.H, Titulo = l.Nome + (l.Longo.Length > 0 ? "  " + l.Longo : "") }); }

        // ---- the timetables ----

        private void ShowNets()
        {
            Nets.ItemsSource = Redes.Todas.Select(r =>
            {
                string s; Horario h = r.Horario; int left = h == null ? 0 : (int)(h.Ate - DateTime.Today).TotalDays;
                if (h == null) s = r.Otp != null ? T("pela internet", "over the internet") + (r.AoVivo ? T(", ao vivo", ", live") : "") + T(" · toca para guardar", " · touch to keep") : T("por guardar · toca para guardar", "not kept · touch to keep");
                else if (left < 0) s = T("acabou a ", "ended on ") + h.Ate.ToString("d", Rocka.Lingua.Culture) + T(" · toca para atualizar", " · touch to update"); else s = T("no telemóvel, serve até ", "on the phone, good until ") + h.Ate.ToString("d", Rocka.Lingua.Culture) + (left <= 7 || r.Nova ? T(" · toca para atualizar", " · touch to update") : "");
                return new RedeLista { R = r, Estado = s };
            }).ToList();
        }

        // once a day, and only without paying for it: is there a newer one? nothing is fetched without being asked for
        private async Task CheckAsync()
        {
            if (DateTime.UtcNow - _checked < TimeSpan.FromHours(20) || Pays()) return; _checked = DateTime.UtcNow; bool any = false;
            foreach (Rede r in Redes.Todas.Where(r => r.Horario != null).ToList()) try { using (CancellationTokenSource c = new CancellationTokenSource(15000)) { Versao v = await Redes.ProcurarAsync(r, c.Token); if (v != null && v.Marca != r.Marca && r.Horario != null) r.Nova = any = true; } } catch (Exception) { }
            if (any) { ShowNets(); ShowKept(); }
        }
        private static bool Pays() { try { ConnectionProfile p = NetworkInformation.GetInternetConnectionProfile(); return p == null || p.GetConnectionCost().NetworkCostType != NetworkCostType.Unrestricted; } catch (Exception) { return true; } }

        private async void Net_Click(object sender, ItemClickEventArgs e)
        {
            Rede r = ((RedeLista)e.ClickedItem).R; if (_work != null || _dialog || Redes.Demo) return; _dialog = true; string full = r.Otp == null ? r.Nome + " (" + r.Onde + ")" : r.Nome;
            CancellationTokenSource stop = _work = new CancellationTokenSource(); DisplayRequest awake = null;
            try
            {
                if (r.Horario != null)
                {
                    MessageDialog d = new MessageDialog(T("Os horários de ", "The timetable of ") + full + T(" servem até ", " is good until ") + r.Horario.Ate.ToString("d", Rocka.Lingua.Culture) + "."); d.Commands.Add(new UICommand(T("atualizar", "update"), null, 1)); d.Commands.Add(new UICommand(T("tirar", "remove"), null, 2)); d.CancelCommandIndex = uint.MaxValue; IUICommand c = await d.ShowAsync();
                    if (c == null || c.Id == null) return; if ((int)c.Id == 2) { if (!Redes.Tirar(r)) await SayAsync(T("Não consegui tirar os horários agora. Fecha a app e tenta outra vez.", "I could not remove the timetable now. Close the app and try again.")); return; }
                }
                WorkPanel.Visibility = Visibility.Visible; WorkText.Text = full + T(": a ver a versão…", ": checking the version…"); WorkBar.IsIndeterminate = true; Versao v = await Redes.ProcurarAsync(r, stop.Token);
                if (v == null) { await SayAsync(T("O operador não tem agora um horário em vigor publicado.", "The operator has no timetable in force published now.")); return; }
                if (r.Horario != null && v.Marca == r.Marca && r.Boa) { r.Nova = false; await SayAsync(T("Já tens o mais novo.", "You already have the newest.")); return; }
                if (Pays() || v.Bytes > 1000000) { MessageDialog d = new MessageDialog(full + ": " + (v.Bytes > 0 ? (v.Bytes / 1048576.0).ToString("0.0", Rocka.Lingua.Culture) + " MB. " : "") + (Pays() ? T("Estás fora do Wi-Fi: gasta dos teus dados.", "You are not on Wi-Fi: this uses your data.") : T("Demora um pouco; deixa a app aberta.", "It takes a little; keep the app open."))); d.Commands.Add(new UICommand(T("guardar", "keep"), null, 1)); d.Commands.Add(new UICommand(T("agora não", "not now"), null, 0)); d.CancelCommandIndex = 1; if ((int)(await d.ShowAsync()).Id != 1) return; }
                try { awake = new DisplayRequest(); awake.RequestActive(); } catch (Exception) { awake = null; }
                WorkBar.IsIndeterminate = false; WorkBar.Value = 0; WorkText.Text = full + T(": a guardar…", ": keeping…"); await Redes.BuscarAsync(r, v, new Progress<double>(x => WorkBar.Value = x), stop.Token);
            }
            catch (OperationCanceledException) { if (!stop.IsCancellationRequested) await SayAsync(T("O operador demorou demais a responder. Tenta daqui a pouco.", "The operator took too long to answer. Try again in a while.")); }
            catch (Acabou ex) { await SayAsync(T("O horário que o operador publica já acabou, a ", "The timetable the operator publishes already ended, on ") + ex.Dia.ToString("d", Rocka.Lingua.Culture) + "."); }
            catch (AindaNao ex) { await SayAsync(T("O horário novo só começa a ", "The new timetable only starts on ") + ex.Dia.ToString("d", Rocka.Lingua.Culture) + T(". O que já tinhas ficou como estava.", ". What you had stayed as it was.")); }
            catch (InvalidDataException ex) { Rocka.Falhas.Write("transportes", ex, r.Id); await SayAsync(T("O ficheiro do operador veio estragado ou num formato que não conheço. O que já tinhas ficou como estava.", "The operator's file came broken or in a form I do not know. What you had stayed as it was.")); }
            catch (Exception ex) { Rocka.Falhas.Write("transportes", ex, r.Id); await SayAsync(T("Não consegui guardar os horários. Vê se há internet e espaço livre. O que já tinhas ficou como estava.", "I could not keep the timetable. Check the internet and the free space. What you had stayed as it was.")); }
            finally { if (awake != null) try { awake.RequestRelease(); } catch (Exception) { } _work = null; _dialog = false; stop.Dispose(); WorkPanel.Visibility = Visibility.Collapsed; ShowNets(); ShowLines(); ShowKept(); }
        }
        private void StopWork_Click(object sender, RoutedEventArgs e) { if (_work != null) _work.Cancel(); }
        internal static async Task SayAsync(string what) { try { await new MessageDialog(what).ShowAsync(); } catch (Exception) { } }
    }
}

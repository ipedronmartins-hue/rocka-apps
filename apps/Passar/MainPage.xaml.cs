using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Core;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Passar
{
    /// <summary>A file on the list, with where it is.</summary>
    public sealed class Linha : INotifyPropertyChanged
    {
        internal Passagem P;
        private string _nota;
        public string Nome { get; set; }
        public string Nota { get { return _nota; } set { if (_nota == value) return; _nota = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Nota")); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>
    /// Files from this phone to another device on the same Wi-Fi, and from it to here: with the LocalSend apps, with this same app on another
    /// phone, or with a browser. Only while it is on the screen, and nothing comes in without a yes.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        /// <summary>The page that has the door open now: a shared file opens a window of its own, and there is only one door.</summary>
        internal static MainPage Dona;

        private readonly ObservableCollection<Aparelho> _near = new ObservableCollection<Aparelho>();
        private List<StorageFile> _files = new List<StorageFile>();
        private Servidor _server;
        private Procura _search;
        private Sessao _session;
        private bool _out, _busy, _web, _ready;
        private static readonly SemaphoreSlim Door = new SemaphoreSlim(1, 1);   // opening and closing, one at a time
        private readonly HashSet<string> _seen = new HashSet<string>();
        private int _round;
        private Partilha _share;
        private string _down;     // why the door is not open
        private TaskCompletionSource<bool> _answer;
        private readonly Windows.System.Display.DisplayRequest _awake = new Windows.System.Display.DisplayRequest();
        private bool _held;

        private static IDictionary<string, object> Set { get { return ApplicationData.Current.LocalSettings.Values; } }
        private static string Kept(string key) { object o; return Set.TryGetValue(key, out o) ? o as string ?? string.Empty : string.Empty; }

        public MainPage()
        {
            this.InitializeComponent();
            StartPanel.ItemsSource = _near;
            SearchButton.Label = T("procurar", "search"); AddressButton.Label = T("endereço", "address");
            NameButton.Label = T("mudar o nome deste telemóvel", "change this phone's name"); LookButton.Label = T("aspeto e agradecimentos", "look and thanks");
            NearText.Text = T("Perto de ti", "Near you");
            PickButton.Content = T("escolher ficheiros", "choose files"); WebButton.Content = T("usar o browser do PC", "use the PC's browser");
            WarnText.Text = T("Só funciona com a app aberta. O que recebes vai pela tua rede sem cifra: usa-a em casa, não num Wi-Fi público.", "It only works while the app is open. What you receive goes through your network without encryption: use it at home, not on public Wi-Fi.");
            YesButton.Content = T("aceitar", "accept"); NoButton.Content = T("recusar", "decline");
            WebTitle.Text = T("Pelo browser do PC", "With the PC's browser");
            WebText.Text = T("No PC, na mesma rede, abre este endereço. Não é preciso instalar nada.", "On the PC, on the same network, open this address. Nothing to install.");
            WebNote.Text = T("Para mandar do PC para aqui, escolhe os ficheiros na página e aceita neste ecrã.", "To send from the PC to here, choose the files on the page and accept on this screen.");
            WebEnd.Content = T("acabar", "finish");
            AutomationProperties.SetName(ClearButton, T("tirar os ficheiros escolhidos", "clear the chosen files"));
            Window.Current.Closed += (s, e) => { var go = StopAsync(); };
            // back in front, after a shared file had the door: opens again
            Window.Current.Activated += async (s, e) => { if (e.WindowActivationState != CoreWindowActivationState.Deactivated && _ready && _server == null) await StartAsync(); };
        }

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }
        private void On(Action a) { var go = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => a()); }
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        private static bool Demo
        {
            get
            {
#if DEBUG
                return Rocka.Ui.Retratos.On;
#else
                return false;
#endif
            }
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _share = e.Parameter as Partilha;
            if (_share != null) { _files = _share.Ficheiros; if (_share.Erro != null) await TellAsync(_share.Erro); }
            Show(StartPanel);
            _ready = true;
            await StartAsync();
        }

        private void Show(FrameworkElement what)
        {
            foreach (FrameworkElement p in new FrameworkElement[] { StartPanel, AskPanel, WorkPanel, WebPanel }) p.Visibility = p == what ? Visibility.Visible : Visibility.Collapsed;
            Bar.Visibility = what == StartPanel ? Visibility.Visible : Visibility.Collapsed;
            Awake(what == WebPanel || (what == WorkPanel && !_over));   // a dark screen stops the app, and what is on its way
            Say();
        }

        private void Say()
        {
            string pin = Kept("pin");
            MeText.Text = T("Este telemóvel: ", "This phone: ") + Name() + (pin.Length > 0 ? "\n" + T("Código para mandar para aqui: ", "Code to send here: ") + pin : string.Empty);
            CodeButton.Label = pin.Length > 0 ? T("deixar de pedir código", "stop asking for a code") : T("pedir um código a quem manda", "ask senders for a code");
            ChosenBox.Visibility = _files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_files.Count > 0) ChosenText.Text = (_files.Count == 1 ? _files[0].Name : _files.Count + T(" ficheiros", " files")) + "\n" + T("Toca no aparelho para onde vai.", "Touch the device it goes to.");
            HintText.Text = _down ?? (_near.Count > 0 ? (_files.Count > 0 ? string.Empty : T("Toca num para lhe mandar ficheiros.", "Touch one to send it files."))
                : T("Ainda não vejo nenhum. Abre a LocalSend no outro aparelho, ou esta app noutro telemóvel, na mesma rede. Se não tiveres, usa o browser do PC.", "I see none yet. Open LocalSend on the other device, or this app on another phone, on the same network. If you have neither, use the PC's browser."));
            HintText.Visibility = HintText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string Name()
        {
            string n = Kept("nome");
            if (n.Length > 0) return n;
            try { var d = new Windows.Security.ExchangeActiveSyncProvisioning.EasClientDeviceInformation(); if (!string.IsNullOrWhiteSpace(d.FriendlyName)) return d.FriendlyName.Trim(); } catch (Exception) { }
            return "Windows Phone";
        }

        private static Eu Me()
        {
            string id = Kept("impressao"), model = string.Empty;
            if (id.Length == 0) Set["impressao"] = id = Json.Novo(32);
            try { model = new Windows.Security.ExchangeActiveSyncProvisioning.EasClientDeviceInformation().SystemProductName ?? string.Empty; } catch (Exception) { }
            return new Eu { Nome = Name(), Modelo = model, Impressao = id };
        }

        // ---- the door ----

        public async Task StartAsync()
        {
            await Door.WaitAsync();
            try
            {
                if (_server != null) return;
                MainPage other = Dona;
                if (other != null && other != this) other.Close();
                Dona = this;
                if (Demo) { Pretend(); return; }
                Eu me = Me();
                Servidor s = new Servidor { Eu = me, Pin = Kept("pin"), Livre = FreeAsync, Perguntar = AskAsync };
                s.Criar = n => DownloadsFolder.CreateFileAsync(n, CreationCollisionOption.GenerateUniqueName).AsTask();
                s.Visto += Seen;
                s.Mudou += x => On(() => Coming(x));
                s.Caiu += no => On(async () => await TellAsync(T("Não cabe: o telemóvel não tem espaço para estes ficheiros.", "It does not fit: the phone has no room for these files.")));
                try { await s.AbrirAsync(); }
                catch (Exception ex) { s.Dispose(); _down = T("Não consegui abrir a porta para receber: ", "I could not open the door to receive: ") + Rocka.Falhas.Say(ex); Say(); return; }
                _server = s; _down = null;
                Procura p = new Procura { Eu = me };
                p.Visto += Seen;
                try { await p.AbrirAsync(); } catch (Exception) { }   // without it, the search goes address by address
                _search = p;
                NetworkInformation.NetworkStatusChanged += Moved;
            }
            finally { Door.Release(); }
            if (_web) Offer();
            await LookAsync();
        }

        /// <summary>Closes the door. Can be called from the window of another page.</summary>
        internal async Task StopAsync() { await Door.WaitAsync(); try { Close(); } finally { Door.Release(); } }

        private void Close()
        {
            NetworkInformation.NetworkStatusChanged -= Moved;
            Servidor s = _server; Procura p = _search; _server = null; _search = null;
            if (Dona == this) Dona = null;
            if (p != null) p.Dispose();
            if (s != null) s.Dispose();
        }

        /// <summary>The app leaves the screen: the door closes, and what was on its way is told as stopped when it comes back.</summary>
        internal async Task HoldAsync()
        {
            Sessao x = _session;
            if (x != null && !x.Fim) x.Parar.Cancel();
            await StopAsync();
            Dona = this;   // so that it is this one that opens again
            await Task.Delay(200);
        }

        private void Moved(object sender) { On(async () => { if (_server != null) await LookAsync(); }); }

        private static async Task<ulong> FreeAsync()
        {
            try { var p = await ApplicationData.Current.LocalFolder.Properties.RetrievePropertiesAsync(new[] { "System.FreeSpace" }); object o; if (p.TryGetValue("System.FreeSpace", out o) && o is ulong) return (ulong)o; } catch (Exception) { }
            return ulong.MaxValue;
        }

        // ---- who is near ----

        private void Seen(Aparelho a) { On(() => Add(a)); }
        private void Add(Aparelho a)
        {
            // the same device again: with another address, or by the announcement and by the search
            // one that speaks with a cipher is never swapped for one without: anybody on the network can say its name
            if (!a.Cifra && _near.Any(x => x.Cifra && (x.Endereco == a.Endereco && x.Porta == a.Porta || (a.Impressao.Length > 0 && x.Impressao == a.Impressao)))) return;
            for (int i = 0; i < _near.Count; i++) if (_near[i].Endereco == a.Endereco && _near[i].Porta == a.Porta || (a.Impressao.Length > 0 && _near[i].Impressao == a.Impressao)) { _near[i] = a; Say(); return; }
            if (_near.Count < 50) _near.Add(a);
            Say();
        }

        private async Task LookAsync()
        {
            Procura p = _search;
            if (p == null) return;
            int me = ++_round;
            _near.Clear();
            _down = Procura.Meus().Count == 0 ? T("Este telemóvel não está em nenhuma rede Wi-Fi. Liga-o à mesma rede do outro aparelho.", "This phone is not on a Wi-Fi network. Connect it to the same network as the other device.") : null;
            Say();
            if (_down != null) { Searching(false); return; }
            Searching(true);
            try
            {
                await p.AnunciarAsync();
                await Task.Delay(1500);
                if (me == _round && _near.Count == 0) await p.VarrerAsync();   // networks that do not carry the announcement
            }
            catch (Exception) { }
            finally { if (me == _round) { Searching(false); Say(); } }
        }

        private void Searching(bool on) { Looking.IsIndeterminate = on; Looking.Opacity = on ? 1 : 0; }

        private async void Search_Click(object sender, RoutedEventArgs e)
        {
#if DEBUG
            if (Demo) { PretendAsk(); return; }
#endif
            if (_server == null) await StartAsync(); else await LookAsync();
        }

        private async void Address_Click(object sender, RoutedEventArgs e)
        {
            string text = await TypeAsync(T("Endereço do outro aparelho", "Address of the other device"), string.Empty, "192.168.1.20", true);
            if (text == null) return;
            string[] p = text.Trim().Split(':'); Windows.Networking.HostName h = null; int port = Json.PortaNormal;
            try { h = new Windows.Networking.HostName(p[0]); } catch (Exception) { }
            if (h == null || h.Type != Windows.Networking.HostNameType.Ipv4 || p.Length > 2 || (p.Length == 2 && (!int.TryParse(p[1], out port) || port < 1 || port > 65535))) { await TellAsync(T("Isto não é um endereço. É assim: 192.168.1.20", "That is not an address. It looks like this: 192.168.1.20")); return; }
            Searching(true);
            Aparelho a = await Procura.QuemAsync(h.CanonicalName, port, Me(), CancellationToken.None);
            Searching(false);
            if (a == null) await TellAsync(T("Ninguém respondeu nesse endereço. Vê se a app está aberta no outro aparelho.", "Nobody answered at that address. Check that the app is open on the other device.")); else Add(a);
        }

        // ---- sending ----

        private async Task<bool> PickAsync()
        {
            try
            {
                if (Demo) { _files = (await (await ApplicationData.Current.LocalFolder.GetFolderAsync("demo")).GetFilesAsync()).ToList(); return true; }
                FileOpenPicker pick = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
                pick.FileTypeFilter.Add("*");
                IReadOnlyList<StorageFile> f = await pick.PickMultipleFilesAsync();
                if (f == null || f.Count == 0) return false;
                _files = f.ToList();
                return true;
            }
            catch (Exception ex) { await TellAsync(Rocka.Falhas.Say(ex)); return false; }
        }

        private async void Pick_Click(object sender, RoutedEventArgs e) { await PickAsync(); Say(); }
        private void Clear_Click(object sender, RoutedEventArgs e) { _files = new List<StorageFile>(); Say(); }

        private async void Peer_Click(object sender, ItemClickEventArgs e)
        {
            Aparelho to = e.ClickedItem as Aparelho;
            if (to == null || _busy) return;
            _busy = true;
            string wrong = null;
            try
            {
                if (_files.Count == 0) { bool some = await PickAsync(); Say(); if (!some) return; }
                await SendAsync(to);
            }
            catch (Exception ex) { wrong = Rocka.Falhas.Say(ex); }
            finally { _busy = false; Awake(false); }
            if (wrong != null) { Home(); await TellAsync(wrong); }
        }

        private static async Task<List<Passagem>> ListAsync(IEnumerable<StorageFile> files)
        {
            List<Passagem> all = new List<Passagem>();
            foreach (StorageFile f in files) all.Add(new Passagem { Ficheiro = f, Item = new Item { Id = "f" + all.Count, Nome = f.Name, Tipo = f.ContentType, Tamanho = (long)(await f.GetBasicPropertiesAsync()).Size } });
            return all;
        }

        private async Task SendAsync(Aparelho to)
        {
            string pin = string.Empty;
            for (; ; )
            {
                Sessao s = new Sessao { Com = to, Todas = await ListAsync(_files) };
                Begin(s, true, T("À espera de ", "Waiting for ") + to.Nome);
                WorkCount.Text = T("Aceita no outro aparelho.", "Accept on the other device.");
                WorkBar.IsIndeterminate = true;
                int no = 0; bool stopped = false; Exception wrong = null;
                try
                {
                    if (Demo) await PretendSendAsync(s);
                    else using (Fala f = new Fala(to.Cifra ? to.Impressao ?? string.Empty : null)) await f.EnviarAsync(s, Me(), pin, () => On(() => Draw(s)));
                }
                catch (RecusaException ex) { no = ex.Codigo; }
                catch (OperationCanceledException) { stopped = true; }
                catch (Exception ex) { wrong = ex; }
                s.Fim = true;
                if (no == 401)
                {
                    pin = await TypeAsync(pin.Length == 0 ? T("O outro aparelho pede um código", "The other device asks for a code") : T("Esse código não serve. Tenta outra vez", "That code is wrong. Try again"), string.Empty, "123456", true);
                    if (!string.IsNullOrWhiteSpace(pin)) { pin = pin.Trim(); continue; }
                    Home(); return;
                }
                foreach (Passagem p in s.Todas) if (p.Estado != Estado.Feito) p.Estado = Estado.Falhou;
                string said = stopped ? T("Parado.", "Stopped.")
                    : no == 403 ? to.Nome + T(" recusou.", " declined.")
                    : no == 409 ? to.Nome + T(" está ocupado com outro envio. Tenta daqui a pouco.", " is busy with another transfer. Try in a moment.")
                    : no == 429 ? T("Demasiadas tentativas. Abre a app outra vez no outro aparelho.", "Too many tries. Open the app again on the other device.")
                    : no == 507 ? T("Não cabe no outro aparelho.", "It does not fit on the other device.")
                    : no != 0 ? T("O outro aparelho respondeu com um erro (", "The other device answered with an error (") + no + ")."
                    : wrong != null ? T("Não consegui falar com ", "I could not reach ") + to.Nome + T(". Vê se a app continua aberta nele e se estão na mesma rede.", ". Check that the app is still open there and that both are on the same network.") + " (0x" + wrong.HResult.ToString("X8") + ")" : null;
                Finish(s, said);
                if (said == null && s.Todas.All(p => p.Estado == Estado.Feito)) _files = new List<StorageFile>();
                return;
            }
        }

        // ---- receiving ----

        // called by the door, out of the screen's thread
        private async Task<ICollection<string>> AskAsync(Aparelho who, List<Item> files, CancellationToken stop)
        {
            TaskCompletionSource<bool> answer = new TaskCompletionSource<bool>();
            using (stop.Register(() => answer.TrySetResult(false)))
            {
                bool asked = false;
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (_busy || _answer != null || (_session != null && !_session.Fim) || stop.IsCancellationRequested) return;
                    asked = true; _answer = answer;
                    AskText.Text = "\"" + who.Nome + "\" " + (files.Count == 1 ? T("quer mandar-te um ficheiro", "wants to send you a file") : T("quer mandar-te ", "wants to send you ") + files.Count + T(" ficheiros", " files"));
                    AskSize.Text = Json.Quanto(files.Sum(f => f.Tamanho)) + " · " + who.Endereco + "\n" + T("Ficam em Transferências.", "They go to Downloads.");
                    AskList.ItemsSource = files.Select(f => new Linha { Nome = f.Nome, Nota = Json.Quanto(f.Tamanho) }).ToList();
                    Show(AskPanel);
                });
                if (!asked) return null;
                bool yes = await answer.Task;
                On(() => { if (_answer == answer) _answer = null; if (AskPanel.Visibility == Visibility.Visible) Home(); });
                return yes ? files.Select(f => f.Id).ToList() : null;
            }
        }

        private void Yes_Click(object sender, RoutedEventArgs e) { Answer(true); }
        private void No_Click(object sender, RoutedEventArgs e) { Answer(false); }
        private void Answer(bool yes) { if (Demo && _answer == null) { Home(); return; } _answer?.TrySetResult(yes); }

        private void Coming(Sessao s)
        {
            if (_session != s)
            {
                if (!_seen.Add(s.Id)) return;   // the last word of one already told
                Begin(s, false, T("A receber de ", "Receiving from ") + s.Com.Nome);
            }
            if (!s.Fim) { Draw(s); return; }
            if (_over) { Lines(); return; }
            int ok = s.Todas.Count(p => p.Estado == Estado.Feito);
            Finish(s, ok == s.Todas.Count ? null : s.Todas.Any(p => p.Porque == "cheio") ? T("O telemóvel ficou sem espaço.", "The phone ran out of space.") : T("Chegaram ", "Arrived: ") + ok + T(" de ", " of ") + s.Todas.Count + T(". O resto parou a meio e foi apagado.", ". The rest stopped halfway and was deleted."));
        }

        // ---- the list, going and gone ----

        private bool _over;

        private void Begin(Sessao s, bool sending, string title)
        {
            _session = s; _out = sending; _over = false;
            WorkText.Text = title; WorkCount.Text = string.Empty;
            WorkBar.Visibility = Visibility.Visible; WorkBar.IsIndeterminate = false; WorkBar.Value = 0;
            WorkList.ItemsSource = s.Todas.Select(p => new Linha { P = p, Nome = p.Item.Nome, Nota = Json.Quanto(p.Item.Tamanho) }).ToList();
            WorkButton.Content = T("parar", "stop"); WorkButton.IsEnabled = true;
            Awake(true);
            Show(WorkPanel);
        }

        private void Draw(Sessao s)
        {
            if (_session != s || _over) return;
            long all = s.Total, done = s.Feito;
            if (_out && s.Todas.Any(p => p.Estado != Estado.Espera)) { WorkText.Text = T("A mandar para ", "Sending to ") + s.Com.Nome; WorkBar.IsIndeterminate = false; }
            WorkBar.Value = all > 0 ? (double)done / all : 1;
            WorkCount.Text = Json.Quanto(done) + T(" de ", " of ") + Json.Quanto(all);
            Lines();
        }

        private void Lines()
        {
            foreach (Linha l in (IEnumerable<Linha>)WorkList.ItemsSource)
            {
                Passagem p = l.P; string size = Json.Quanto(p.Item.Tamanho);
                l.Nota = p.Estado == Estado.Corre ? (p.Item.Tamanho > 0 ? 100 * Interlocked.Read(ref p.Feito) / p.Item.Tamanho : 0) + "% · " + size
                    : p.Estado == Estado.Feito ? size + " · " + (_out ? T("chegou lá", "arrived there") : T("toca para abrir", "touch to open"))
                    : p.Estado == Estado.Falhou ? size + " · " + (p.Porque == "sha256" ? T("chegou estragado, foi apagado", "arrived damaged, deleted") : T("não passou", "did not go")) : size;
            }
        }

        private void Finish(Sessao s, string trouble)
        {
            if (_session != s || _over) return;
            Lines();
            _over = true;
            int ok = s.Todas.Count(p => p.Estado == Estado.Feito);
            WorkBar.Visibility = Visibility.Collapsed; WorkBar.IsIndeterminate = false;
            WorkText.Text = trouble == null && ok == s.Todas.Count ? T("Feito", "Done") : ok > 0 ? T("Só passou uma parte", "Only part of it went") : T("Não passou", "It did not go");
            WorkCount.Text = trouble ?? (ok < s.Todas.Count ? ok + T(" de ", " of ") + s.Todas.Count + T(" chegaram.", " arrived.") : _out ? (ok == 1 ? T("O ficheiro já está em ", "The file is on ") : ok + T(" ficheiros já estão em ", " files are on ")) + s.Com.Nome + "." : T("Está em Transferências, na pasta Passar.", "It is in Downloads, in the Passar folder."));
            WorkButton.Content = _share != null && _out ? T("fechar", "close") : T("voltar", "back");
            WorkButton.IsEnabled = true;
            Awake(false);
        }

        private void Work_Click(object sender, RoutedEventArgs e)
        {
            if (_over) { Leave(); return; }
            WorkButton.IsEnabled = false;
            if (_out) _session?.Parar.Cancel(); else _server?.Cancelar();
        }

        private void Leave()
        {
            if (_share != null && _out && _session != null && _session.Todas.All(p => p.Estado == Estado.Feito)) { var go = StopAsync(); try { _share.Operacao.ReportCompleted(); return; } catch (Exception) { } }
            Home();
        }

        private void Home() { Show(_web ? (FrameworkElement)WebPanel : StartPanel); }

        private async void File_Click(object sender, ItemClickEventArgs e)
        {
            Passagem p = (e.ClickedItem as Linha)?.P;
            if (p == null || _out || p.Estado != Estado.Feito || p.Ficheiro == null) return;
            bool ok = false;
            try { ok = await Windows.System.Launcher.LaunchFileAsync(p.Ficheiro); } catch (Exception) { }
            if (!ok) await TellAsync(T("Nenhuma app deste telemóvel abre este ficheiro. Está guardado em Transferências.", "No app on this phone opens this file. It is kept in Downloads."));
        }

        private void Awake(bool on) { if (on == _held) return; try { if (on) _awake.RequestActive(); else _awake.RequestRelease(); _held = on; } catch (Exception) { } }

        /// <summary>The back key. While files are on their way it does nothing: there is a button to stop.</summary>
        public bool Back()
        {
            if (AskPanel.Visibility == Visibility.Visible) { Answer(false); return true; }
            if (WorkPanel.Visibility == Visibility.Visible) { if (_over) Leave(); return true; }
            if (WebPanel.Visibility == Visibility.Visible) { EndWeb(); return true; }
            return false;
        }

        // ---- a browser ----

        private List<Passagem> _offered;

        private async void Web_Click(object sender, RoutedEventArgs e)
        {
            if (_server == null && !Demo) { await TellAsync(_down ?? T("A porta para receber ainda não está aberta. Toca em \"procurar\".", "The door to receive is not open yet. Touch \"search\".")); return; }
            _web = true;
            try { _offered = _files.Count > 0 ? await ListAsync(_files) : null; } catch (Exception ex) { _offered = null; await TellAsync(Rocka.Falhas.Say(ex)); }
            Offer();
            Show(WebPanel);
        }

        private void Offer()
        {
            List<string> mine = Demo ? new List<string> { "192.168.1.23" } : Procura.Meus();
            WebAddress.Text = mine.Count == 0 ? T("(sem rede Wi-Fi)", "(no Wi-Fi network)") : string.Join("\n", mine.Select(ip => "http://" + ip + ":" + Json.PortaNormal));
            bool some = _offered != null && _offered.Count > 0;
            if (_server != null && !some) _server.Nada();
            WebCode.Text = some ? (Demo ? "482 913" : Spaced(_server.Oferecer(_offered))) : string.Empty;
            WebFiles.Text = some ? (_offered.Count == 1 ? _offered[0].Item.Nome : _offered.Count + T(" ficheiros", " files")) + T(" à espera de quem escrever este código na página:", " waiting for whoever types this code on the page:") : T("Para o PC vir buscar ficheiros aqui, escolhe-os primeiro.", "For the PC to fetch files from here, choose them first.");
            WebPick.Content = some ? T("escolher outros ficheiros", "choose other files") : T("escolher ficheiros", "choose files");
        }
        private static string Spaced(string code) { return code.Substring(0, 3) + " " + code.Substring(3); }

        private async void WebPick_Click(object sender, RoutedEventArgs e)
        {
            if (!await PickAsync()) return;
            try { _offered = await ListAsync(_files); } catch (Exception ex) { await TellAsync(Rocka.Falhas.Say(ex)); return; }
            Offer();
        }
        private void WebEnd_Click(object sender, RoutedEventArgs e) { EndWeb(); }
        private void EndWeb() { _web = false; _offered = null; _server?.Nada(); Show(StartPanel); }

        // ---- choices ----

        private void Code_Click(object sender, RoutedEventArgs e)
        {
            Set["pin"] = Kept("pin").Length > 0 ? string.Empty : Json.Codigo();
            if (_server != null) _server.Pin = Kept("pin");
            Say();
        }

        private async void Name_Click(object sender, RoutedEventArgs e)
        {
            string n = await TypeAsync(T("Nome que os outros veem", "Name the others see"), Name(), string.Empty, false);
            if (n == null) return;
            n = n.Trim();
            Set["nome"] = n.Length > 40 ? n.Substring(0, 40) : n;
            await StopAsync();
            await StartAsync();
        }

        private bool _asking;
        private async Task<string> TypeAsync(string title, string now, string like, bool numbers)
        {
            if (_asking) return null;
            _asking = true;
            try
            {
                TextBox box = new TextBox { Text = now, PlaceholderText = like, Margin = new Thickness(0, 12, 0, 0) };
                if (numbers) { box.InputScope = new InputScope(); box.InputScope.Names.Add(new InputScopeName(InputScopeNameValue.Url)); }
                AutomationProperties.SetName(box, title);
                ContentDialog d = new ContentDialog { Title = title, Content = box, PrimaryButtonText = "ok", SecondaryButtonText = T("cancelar", "cancel"), RequestedTheme = Rocka.Ui.Aparencia.TemaDoElemento };
                return await d.ShowAsync() == ContentDialogResult.Primary ? box.Text : null;
            }
            catch (Exception) { return null; }
            finally { _asking = false; }
        }

        private static async Task TellAsync(string text) { try { await new MessageDialog(text, "Passar").ShowAsync(); } catch (Exception) { } }

        // ---- invented devices, for the pictures made on the PC ----

        private int _step;
        private void Pretend()
        {
            Add(new Aparelho { Nome = "PC da sala", Modelo = "Windows", Tipo = "desktop", Endereco = "192.168.1.10", Porta = 53317, Impressao = "a", Cifra = true });
            Add(new Aparelho { Nome = "Lumia 950", Modelo = "RM-1104", Tipo = "mobile", Endereco = "192.168.1.31", Porta = 53317, Impressao = "b" });
        }
        private async Task PretendSendAsync(Sessao s)
        {
            await Task.Delay(1500);
            foreach (Passagem p in s.Todas)
            {
                p.Estado = Estado.Corre;
                for (int i = 1; i <= 10; i++) { p.Feito = p.Item.Tamanho * i / 10; Draw(s); await Task.Delay(60); if (_step == 0 && i == 6 && p == s.Todas[2]) { _step = 1; await Task.Delay(2500); } }
                p.Estado = Estado.Feito;
            }
        }
#if DEBUG
        // reached by the search button, which has nothing to look for there
        internal void PretendAsk() { var go = AskAsync(new Aparelho { Nome = "PC da sala", Endereco = "192.168.1.10" }, new List<Item> { new Item { Id = "1", Nome = "Mapas_1.1.16.appx", Tamanho = 21400000 }, new Item { Id = "2", Nome = "IMG_0412.jpg", Tamanho = 4100000 } }, CancellationToken.None); }
#endif
    }
}

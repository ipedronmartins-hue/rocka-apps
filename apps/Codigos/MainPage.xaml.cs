using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Display;
using Windows.Graphics.Imaging;
using Windows.Security.Credentials.UI;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Codigos
{
    public sealed class LinhaConta : INotifyPropertyChanged
    {
        internal Conta C; private long _step = -1; private string _code = string.Empty, _left = string.Empty;
        public string Titulo { get { return C.Titulo; } }
        public string Nota { get { return C.Servico.Length > 0 ? C.Nome : string.Empty; } }
        public Visibility NotaVe { get { return Nota.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } }
        public string Codigo { get { return _code; } }
        public string Resta { get { return _left; } }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Passa(long unix)
        {
            long step = unix / C.Periodo;
            if (step != _step) { _step = step; string c = C.Codigo(unix); _code = c.Substring(0, c.Length / 2) + " " + c.Substring(c.Length / 2); Said("Codigo"); }
            string left = C.Resta(unix) + " s"; if (left != _left) { _left = left; Said("Resta"); }
        }
        private void Said(string what) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(what)); }
        public override string ToString() { return Titulo + " " + Nota; }   // for the narrator
    }

    public sealed class LinhaCartao
    {
        internal Cartao C;
        public string Titulo { get { return C.Nome; } }
        public string Nota { get { return C.Escrito; } }
        public string Letra { get { return C.Nome.Substring(0, 1).ToUpperInvariant(); } }
        public Brush Pincel { get { return MainPage.Cor(C.Cor); } }
        public override string ToString() { return Titulo; }
    }

    /// <summary>Two-step codes, shop cards and a reader of codes. Everything stays on the phone.</summary>
    public sealed partial class MainPage : Page
    {
        private static readonly uint[] Cores = { 0xFF0063B1, 0xFF107C10, 0xFFC50F1F, 0xFF744DA9, 0xFFCA5010, 0xFF038387, 0xFF5D5A58, 0xFFBF0077 };
        private readonly ObservableCollection<LinhaConta> _codes = new ObservableCollection<LinhaConta>();
        private readonly ObservableCollection<LinhaCartao> _cards = new ObservableCollection<LinhaCartao>();
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly DispatcherTimer _said = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        private Cofre _safe;
        private Task _ready;
        private ContentDialog _box;   // the one on the screen: it may show a key
        private string _late, _shown;     // an account that arrived in the middle of something; the code as its box shows it
        private bool _pin, _saving;
        private readonly AppBarButton _again = new AppBarButton();
        private bool _open, _asking, _busy, _writes, _turn, _account;
        private Cartao _card;      // on the screen, or being changed
        private uint _color;
        private Lido _read;
        private BrightnessOverride _bright;
        private readonly Windows.System.Display.DisplayRequest _awake = new Windows.System.Display.DisplayRequest();
        private bool _held;

        private static IDictionary<string, object> Set { get { return ApplicationData.Current.LocalSettings.Values; } }
        private static bool Locks { get { return Set.ContainsKey("fecho"); } }
        private static string T(string pt, string en) { return Textos.T(pt, en); }
        internal static Brush Cor(uint c) { return new SolidColorBrush(Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c)); }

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

        public MainPage()
        {
            this.InitializeComponent();
            CodeList.ItemsSource = _codes; CardList.ItemsSource = _cards;
            CodesTab.Header = T("dois passos", "two-step"); CardsTab.Header = T("cartões", "cards"); ReadTab.Header = T("ler", "read");
            AddButton.Label = T("juntar", "add"); CameraButton.Label = T("câmara", "camera");
            BringButton.Label = T("trazer de outra app", "bring from another app"); CopyButton.Label = T("guardar uma cópia", "save a copy"); RestoreButton.Label = T("repor uma cópia", "restore a copy"); LookButton.Label = T("aspeto e agradecimentos", "look and thanks");
            _again.Label = T("começar de novo", "start again"); _again.Click += Again_Click; Bar.SecondaryCommands.Add(_again);
            OpenButton.Content = T("abrir", "open");
            ReadButton.Content = T("ler com a câmara", "read with the camera"); PictureButton.Content = T("escolher uma imagem", "choose a picture");
            TurnButton.Content = T("rodar", "turn"); EditButton.Content = T("mudar", "change"); DeleteButton.Content = T("apagar", "delete");
            SaveButton.Content = T("guardar", "save"); CancelButton.Content = T("cancelar", "cancel"); ColorButton.Content = T("mudar a cor", "change the colour");
            UserBox.Header = T("conta (o teu nome ou email)", "account (your name or email)"); KeyBox.Header = T("chave que o site mostra", "key the site shows");
            NumberBox.Header = T("número do código", "number of the code"); FormatBox.Header = T("tipo de código", "kind of code"); NoteBox.Header = T("nota", "note");
            FormatBox.Items.Add(T("sem código, só o número", "no code, just the number"));
            foreach (var f in Desenho.Formatos) FormatBox.Items.Add(f.Value);
            _tick.Tick += (s, e) => Tick();
            _said.Tick += (s, e) => { _said.Stop(); Notice.Visibility = Visibility.Collapsed; };
            Window.Current.VisibilityChanged += (s, e) =>
            {
                if (!e.Visible) { _tick.Stop(); Bright(false); Hora.Esquecer(); if (Locks && !_pin) { _open = false; if (_account && !_saving) CloseForm(); if (_box != null) try { _box.Hide(); } catch (Exception) { } } }
                else { if (_card != null && CardPanel.Visibility == Visibility.Visible) Bright(true); var go = ClockAsync(); }
                Show();
            };
            _ready = StartAsync();
        }

        private async Task StartAsync()
        {
            // the same one the backup's service uses: two would write over each other
            _safe = Demo ? MinhaCopia.Novo() : MinhaCopia.Cofre;
#if DEBUG
            if (Demo) Pretend(); else
#endif
            await Task.Run(() => _safe.Abrir());
            MinhaCopia.Mudou = () => { var run = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { Fill(); Show(); }); };
            try { bool can = await UserConsentVerifier.CheckAvailabilityAsync() == UserConsentVerifierAvailability.Available; LockButton.Visibility = can || Locks ? Visibility.Visible : Visibility.Collapsed; } catch (Exception) { }
            Fill(); Show();
            if (_safe.Antigo) Say(T("O último ficheiro não abriu: isto é o que havia antes da última mudança.", "The last file did not open: this is what there was before the last change."));
            if (!Demo) { var go = ClockAsync(); }   // on a bad network it takes its time, and nothing waits for it
        }
        private async Task ClockAsync() { await Hora.VerAsync(); Show(); }

        protected override void OnNavigatedTo(NavigationEventArgs e) { Show(); }
        protected override void OnNavigatedFrom(NavigationEventArgs e) { _tick.Stop(); }

        // ---- what is on the screen ----

        private void Fill()
        {
            _codes.Clear(); foreach (Conta c in _safe.Contas.OrderBy(c => c.Titulo, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase)) _codes.Add(new LinhaConta { C = c });
            _cards.Clear(); foreach (Cartao c in _safe.Cartoes.OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase)) _cards.Add(new LinhaCartao { C = c });
        }

        private void Show()
        {
            if (_safe == null) return;
            bool closed = Locks && !_open;
            LockButton.Label = Locks ? T("deixar de pedir o PIN", "stop asking for the PIN") : T("pedir o PIN para ver os códigos", "ask for the PIN to see the codes");
            InButton.Visibility = Locks ? Visibility.Visible : Visibility.Collapsed; InButton.Label = MinhaCopia.Entra ? T("sair da cópia da Aura", "leave Aura's backup") : T("entrar na cópia da Aura", "join Aura's backup");
            LockPanel.Visibility = closed ? Visibility.Visible : Visibility.Collapsed; CodeList.Visibility = closed ? Visibility.Collapsed : Visibility.Visible;
            if (closed && !_asking) LockText.Text = T("Os códigos estão fechados.", "The codes are locked.");
            string wrong = _safe.Problema;
            CodeFoot.Text = wrong ?? (_codes.Count == 0 ? T("Ainda não tens contas.\n\nNo site, liga a verificação em dois passos com uma app de autenticação. Depois carrega na câmara e aponta para o código que ele mostra.", "You have no accounts yet.\n\nOn the site, turn on two-step verification with an authenticator app. Then press the camera and point at the code it shows.")
                : (Hora.Desvio != null && Math.Abs(Hora.Desvio.Value) > 20 ? T("O relógio do telemóvel está errado (", "The phone's clock is wrong (") + Math.Abs(Hora.Desvio.Value).ToString("0") + T(" s). Os códigos já usam a hora certa.\n\n", " s). The codes already use the right time.\n\n") : string.Empty)
                + (Hora.SemResposta ? T("Não consegui confirmar a hora na internet. Se um site recusar o código, vê o relógio do telemóvel.\n\n", "I could not check the time on the internet. If a site refuses a code, look at the phone's clock.\n\n") : string.Empty)
                + T("Toca num código para o copiar.\n\nDesinstalar a app apaga estas contas. Guarda uma cópia aqui ou na Aura, e guarda também os códigos de recuperação de cada site.", "Touch a code to copy it.\n\nUninstalling the app deletes these accounts. Save a copy here or in Aura, and keep each site's recovery codes too."));
            CardFoot.Text = wrong ?? (_cards.Count == 0 ? T("Ainda não tens cartões.\n\nCarrega na câmara e aponta para o código de barras do cartão da loja.", "You have no cards yet.\n\nPress the camera and point at the barcode of the shop's card.") : T("Experimenta cada cartão uma vez na loja antes de o deixares em casa.", "Try each card once at the shop before leaving it at home."));
            bool panel = CardPanel.Visibility == Visibility.Visible || FormPanel.Visibility == Visibility.Visible;
            Main.Visibility = panel ? Visibility.Collapsed : Visibility.Visible; Bar.Visibility = panel ? Visibility.Collapsed : Visibility.Visible;
            _again.Visibility = wrong != null && !_safe.Passageiro ? Visibility.Visible : Visibility.Collapsed;
            AddButton.Visibility = Tabs.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible;
            if (!closed && !panel && Tabs.SelectedIndex == 0 && _codes.Count > 0 && Window.Current.Visible && Frame != null && Frame.Content == this) { Tick(); _tick.Start(); } else _tick.Stop();
        }

        private void Tick() { long now = Demo ? 1798113610 : (long)Hora.Agora; foreach (LinhaConta l in _codes) l.Passa(now); }
        private void Tabs_Changed(object sender, SelectionChangedEventArgs e) { Show(); }
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }
        private void Say(string text) { Notice.Text = text; Notice.Visibility = Visibility.Visible; _said.Stop(); _said.Start(); }

        internal bool Back()
        {
            if (_saving) return true;
            if (FormPanel.Visibility == Visibility.Visible) { CloseForm(); return true; }
            if (CardPanel.Visibility == Visibility.Visible) { CloseCard(); return true; }
            return false;
        }

        // ---- small questions ----

        private static async Task TellAsync(string text) { try { await new MessageDialog(text, T("Códigos", "Codes")).ShowAsync(); } catch (Exception) { } }
        private async Task<bool> AskAsync(string title, string text, string yes)
        {
            if (_asking) return false;
            _asking = true;
            try
            {
                ContentDialog d = new ContentDialog { Title = title, Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 15 } }, PrimaryButtonText = yes, SecondaryButtonText = T("cancelar", "cancel"), RequestedTheme = Rocka.Ui.Aparencia.TemaDoElemento };
                _box = d; return await d.ShowAsync() == ContentDialogResult.Primary;
            }
            catch (Exception) { return false; }
            finally { _asking = false; _box = null; }
        }

        private static string Why(Exception ex) { return ex is Aviso || ex is Rocka.CopiaErro ? ex.Message : Rocka.Falhas.Say(ex); }

        // one thing at a time, and what goes wrong is said
        private async Task DoAsync(Func<Task> work)
        {
            if (_busy) return;
            _busy = true;
            try { await _ready; await work(); }
            catch (Exception ex) { await TellAsync(Why(ex)); }
            finally { _busy = false; Show(); Late(); }
        }
        private void Late() { string t = _late; _late = null; if (t != null) Chegou(t); }

        private async Task KeepAsync(Action<List<Conta>, List<Cartao>> change)
        {
            await Task.Run(() => _safe.Mudar(change));
            Fill(); Show();
        }

        // ---- the PIN ----

        private async Task<bool> UnlockAsync()
        {
            if (!Locks || _open) return true;
            _asking = true;
            try
            {
                var can = await UserConsentVerifier.CheckAvailabilityAsync();
                if (can == UserConsentVerifierAvailability.NotConfiguredForUser || can == UserConsentVerifierAvailability.DeviceNotPresent)
                { await TellAsync(T("O telemóvel já não tem PIN. Põe outra vez um em Definições > Contas > Opções de início de sessão para abrir os códigos.", "The phone has no PIN any more. Set one again in Settings > Accounts > Sign-in options to open the codes.")); return false; }
                _pin = true;
                _open = await UserConsentVerifier.RequestVerificationAsync(T("Ver os códigos de dois passos", "See the two-step codes")) == UserConsentVerificationResult.Verified;
                return _open;
            }
            catch (Exception ex) { await TellAsync(Why(ex)); return false; }
            finally { _asking = _pin = false; Show(); }
        }
        private async void Open_Click(object sender, RoutedEventArgs e) { await DoAsync(async () => await UnlockAsync()); }
        private async void Lock_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                if (Locks) { if (await UnlockAsync()) Set.Remove("fecho"); return; }
                _asking = _pin = true;
                try { if (await UserConsentVerifier.RequestVerificationAsync(T("Passar a pedir o PIN", "Start asking for the PIN")) == UserConsentVerificationResult.Verified) { Set["fecho"] = true; MinhaCopia.Entra = false; _open = true; } }
                finally { _asking = _pin = false; }
            });
        }

        // with the PIN on, the codes only go in Aura's backup after it was given here once: whoever holds the open phone cannot take them out that way
        private async void In_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                if (MinhaCopia.Entra) { MinhaCopia.Entra = false; Say(T("Os códigos deixam de ir na cópia da Aura.", "The codes no longer go in Aura's backup.")); return; }
                if (!await UnlockAsync() || !await AskAsync(T("Entrar na cópia da Aura?", "Join Aura's backup?"), T("As contas e os cartões passam a ir na cópia de segurança da Aura, fechada com a palavra-passe que escolheste lá. Para a fazer ninguém volta a pedir o PIN.", "The accounts and cards go in Aura's backup, closed with the password you chose there. The PIN is not asked again to make it."), T("entrar", "join"))) return;
                MinhaCopia.Entra = true; Say(T("Os códigos passam a ir na cópia da Aura.", "The codes go in Aura's backup from now on."));
            });
        }

        // ---- accounts ----

        private void Code_Click(object sender, ItemClickEventArgs e)
        {
            LinhaConta l = (LinhaConta)e.ClickedItem;
            try
            {
                DataPackage p = new DataPackage(); p.SetText(l.Codigo.Replace(" ", string.Empty)); Clipboard.SetContent(p); Clipboard.Flush();
                Say(T("Código copiado: ", "Code copied: ") + l.Titulo);
            }
            catch (Exception) { Say(T("Não consegui copiar.", "I could not copy it.")); }
        }

        private void More_Click(object sender, RoutedEventArgs e)
        {
            LinhaConta l = (sender as FrameworkElement).DataContext as LinhaConta;
            if (l == null) return;
            MenuFlyout m = new MenuFlyout();
            Action<string, Func<Task>> add = (text, act) => { MenuFlyoutItem i = new MenuFlyoutItem { Text = text, MinHeight = 44 }; i.Click += async (s, a) => await DoAsync(act); m.Items.Add(i); };
            add(T("mudar o nome", "rename"), async () => { if (await UnlockAsync()) Form(l.C); });
            add(T("mostrar o QR para outro telemóvel", "show the QR for another phone"), () => QrAsync(l.C));
            add(T("apagar", "delete"), async () =>
            {
                if (!await UnlockAsync() || !await AskAsync(T("Apagar ", "Delete ") + l.Titulo + "?", T("Sem esta conta podes ficar sem conseguir entrar no site. Desliga primeiro os dois passos no site, ou garante que tens os códigos de recuperação.", "Without this account you may be unable to sign in to the site. Turn off two-step on the site first, or make sure you have the recovery codes."), T("apagar", "delete"))) return;
                await KeepAsync((a, k) => a.RemoveAll(c => c.Id == l.C.Id));
            });
            m.ShowAt((FrameworkElement)sender);
        }

        private async Task QrAsync(Conta c)
        {
            if (!await UnlockAsync() || !await AskAsync(T("Mostrar o QR?", "Show the QR?"), T("Quem o fotografar fica com os teus códigos para sempre. Mostra-o só ao teu outro telemóvel.", "Whoever photographs it has your codes for ever. Show it only to your other phone."), T("mostrar", "show")) || _asking || (Locks && !_open)) return;
            _asking = true;
            try { double w; Image i = Draw(Desenho.Fazer(c.Endereco(), "QR_CODE"), 260, 260, false, false, out w); _box = new ContentDialog { Title = c.Titulo, Content = i, PrimaryButtonText = "ok", RequestedTheme = Rocka.Ui.Aparencia.TemaDoElemento }; await _box.ShowAsync(); }
            finally { _asking = false; _box = null; }
        }

        /// <summary>An account from a code, a file or a site: it is shown first, and comes in only with a yes.</summary>
        private async Task BringAsync(string text)
        {
            if (!await UnlockAsync()) return;
            Trazidas t = await Task.Run(() => Trazer.Ler(text));
            if (t.Contas.Count > 1000) throw new Aviso("São contas a mais para um ficheiro destes.", "Too many accounts for such a file.");
            int had = t.Contas.Count(c => _safe.Contas.Any(m => m.Marca == c.Marca));
            string list = string.Join("\n", t.Contas.Take(30).Select(c => "• " + c.Titulo + (c.Servico.Length > 0 && c.Nome.Length > 0 ? " (" + c.Nome + ")" : string.Empty))) + More(t.Contas.Count);
            if (had > 0) list += "\n\n" + T("Já cá estão: ", "Already here: ") + had;
            if (t.Fora.Count > 0) list += "\n\n" + T("Não podem vir:\n", "Cannot come:\n") + string.Join("\n", t.Fora.Take(30)) + More(t.Fora.Count);
            if (t.Contas.Count == had) { await TellAsync(list); return; }
            if (!await AskAsync(t.Contas.Count == 1 ? T("Juntar esta conta?", "Add this account?") : T("Juntar estas contas?", "Add these accounts?"), list, T("juntar", "add"))) return;
            int n = 0;
            await KeepAsync((a, k) => n = Cofre.Juntar(a, t.Contas, c => c.Marca));
            Tabs.SelectedIndex = 0;
            Say(T("Contas novas: ", "New accounts: ") + n + "." + (t.Partes > 1 ? T(" Este era o código ", " This was code ") + t.Parte + T(" de ", " of ") + t.Partes + T(": lê também os outros.", ": read the others too.") : string.Empty));
        }

        private static string More(int all) { return all > 30 ? "\n" + T("e mais ", "and ") + (all - 30) + T("", " more") : string.Empty; }

        // in the middle of something else it waits its turn: it is never lost
        internal async void Chegou(string text) { if (_busy) { _late = text; return; } await DoAsync(() => BringAsync(text)); }

        // ---- reading ----

        private async void Camera_Click(object sender, RoutedEventArgs e) { await ScanAsync(); }
        private async void Read_Click(object sender, RoutedEventArgs e) { await ScanAsync(); }
        private async Task ScanAsync() { int tab = Tabs.SelectedIndex; await DoAsync(async () => { Lido l = await LerPage.PedirAsync(Frame); if (l != null) await GotAsync(l, tab); }); }

        private async void Picture_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                FileOpenPicker p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
                foreach (string x in new[] { ".jpg", ".jpeg", ".png", ".bmp" }) p.FileTypeFilter.Add(x);
                StorageFile f = await p.PickSingleFileAsync();
                if (f == null) return;
                Lido l = await PictureAsync(f);
                if (l == null) await TellAsync(T("Não encontrei nenhum código nesta imagem.", "I found no code in this picture.")); else await GotAsync(l, 2);
            });
        }

        private static async Task<Lido> PictureAsync(StorageFile f)
        {
            byte[] px; int w, h;
            using (var s = await f.OpenReadAsync())
            {
                BitmapDecoder d = await BitmapDecoder.CreateAsync(s);
                double k = Math.Min(1, 2000.0 / Math.Max(d.PixelWidth, d.PixelHeight));
                BitmapTransform t = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, d.PixelWidth * k), ScaledHeight = (uint)Math.Max(1, d.PixelHeight * k), InterpolationMode = BitmapInterpolationMode.Fant };
                w = (int)t.ScaledWidth; h = (int)t.ScaledHeight;
                px = (await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, t, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
            }
            return await Task.Run(() =>
            {
                byte[] light = new byte[w * h];
                for (int i = 0; i < light.Length; i++) { int a = px[i * 4 + 3]; light[i] = (byte)(((px[i * 4] * 29 + px[i * 4 + 1] * 150 + px[i * 4 + 2] * 77) >> 8) * a / 255 + 255 - a); }   // what is see-through counts as white
                Lido l = Desenho.Ler(light, w, w, h, true);
                if (l != null) return l;
                byte[] turned = new byte[w * h]; LerPage.Virar(light, turned, w, h);
                return Desenho.Ler(turned, h, h, w, true);
            });
        }

        private async Task GotAsync(Lido l, int tab)
        {
            if (l.Tipo == Tipo.Conta) { Clear(); await BringAsync(l.Texto); return; }
            if (tab == 1) { Form(new Cartao { Codigo = l.Texto, Formato = l.Formato, Cor = Cores[_safe.Cartoes.Count % Cores.Length] }, true); return; }
            _read = l; Tabs.SelectedIndex = 2; Result();
        }
        private void Clear() { _read = null; ReadKind.Text = ReadText.Text = string.Empty; ReadActions.Children.Clear(); }

        private void Result()
        {
            Lido l = _read; string text = l.Texto.Replace(Desenho.Fnc1.ToString(), string.Empty); if (l.Formato != "CODE_128") text = l.Texto;
            ReadActions.Children.Clear();
            Action<string, Func<Task>> add = (label, act) =>
            {
                Button b = new Button { Content = label, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0), Style = (Style)Application.Current.Resources["W11Button"] };
                b.Click += async (s, e) => await DoAsync(act); ReadActions.Children.Add(b);
            };
            Func<string, Func<Task>> copy = what => () => { DataPackage p = new DataPackage(); p.SetText(what); Clipboard.SetContent(p); Clipboard.Flush(); Say(T("Copiado.", "Copied.")); return Task.FromResult(0); };
            ReadText.Text = text;
            switch (l.Tipo)
            {
                case Tipo.Ligacao:
                    Uri u = l.Endereco(); ReadKind.Text = T("Ligação para ", "Link to ") + u.IdnHost;
                    if (u.UserInfo.Length > 0) ReadText.Text += "\n\n" + T("Cuidado: o que vem antes do @ não é o site. O site é ", "Careful: what comes before the @ is not the site. The site is ") + u.IdnHost + ".";
                    add(T("abrir no Metro", "open in Metro"), async () => { if (!await Rocka.Links.OpenAsync(u)) throw new Aviso("Não consegui abrir.", "I could not open it."); });
                    break;
                case Tipo.Wifi:
                    Dictionary<string, string> n = l.Rede(); string name, pass; n.TryGetValue("S", out name); n.TryGetValue("P", out pass);
                    ReadKind.Text = T("Rede Wi-Fi ", "Wi-Fi network ") + name; ReadText.Text = string.IsNullOrEmpty(pass) ? T("Sem palavra-passe.", "No password.") : T("Palavra-passe: ", "Password: ") + pass;
                    if (!string.IsNullOrEmpty(pass)) add(T("copiar a palavra-passe", "copy the password"), copy(pass));
                    add(T("abrir as definições de Wi-Fi", "open the Wi-Fi settings"), async () => await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:network-wifi")));
                    return;
                case Tipo.Contacto: ReadKind.Text = T("Contacto", "Contact"); add(T("abrir nos Contactos", "open in Contacts"), async () =>
                    {
                        StorageFile f = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("contacto.vcf", CreationCollisionOption.ReplaceExisting);
                        await FileIO.WriteTextAsync(f, l.Texto); if (!await Windows.System.Launcher.LaunchFileAsync(f)) throw new Aviso("Nenhuma app abriu o contacto.", "No app opened the contact.");
                    }); break;
                case Tipo.Artigo: ReadKind.Text = T("Número de artigo", "Article number"); add(T("procurar na internet", "search the web"), async () => await Rocka.Links.OpenAsync("https://www.google.com/search?q=" + Uri.EscapeDataString(l.Texto))); break;
                default: ReadKind.Text = T("Texto", "Text"); break;
            }
            add(T("copiar", "copy"), copy(text));
            add(T("guardar como cartão", "save as a card"), () => { Form(new Cartao { Codigo = l.Texto, Formato = l.Formato, Cor = Cores[_safe.Cartoes.Count % Cores.Length] }, true); return Task.FromResult(0); });
        }

        // ---- a card on the screen ----

        private void Card_Click(object sender, ItemClickEventArgs e) { _card = ((LinhaCartao)e.ClickedItem).C; _turn = false; OpenCard(true); }

        private void OpenCard(bool first)
        {
            CardName.Text = _card.Nome; CardNote.Text = _card.Nota; CardNumber.Text = _card.Escrito;
            CardPanel.Visibility = Visibility.Visible; Show();
            CardPanel.UpdateLayout();
            DrawCard(first); Bright(true);
        }

        private void DrawCard(bool first)
        {
            if (_card == null || CardPanel.ActualWidth < 50) return;
            CardImage.Source = null; TurnButton.Visibility = Visibility.Collapsed;
            if (_card.Formato.Length == 0) return;
            try
            {
                CardPanel.UpdateLayout();
                double w = CardPanel.ActualWidth, h = Math.Max(160, CardPanel.RowDefinitions[1].ActualHeight), mm;
                bool bars = Desenho.Barras(_card.Formato), wide = bars || _card.Formato == "PDF_417";
                bool[,] dots = Desenho.Fazer(_card.Codigo, _card.Formato);
                Image i = Draw(dots, w, wide && !_turn ? Math.Min(h, 200) : h, bars, _turn, out mm);
                // bars too thin for a till: along the tall side they are wider
                if (first && wide && mm < 0.25) { double lying; Image other = Draw(dots, w, h, bars, true, out lying); if (lying > mm) { _turn = true; i = other; } }
                CardImage.Source = i.Source; CardImage.Width = i.Width; CardImage.Height = i.Height;
                TurnButton.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { CardNumber.Text = _card.Escrito + "\n" + Why(ex); }
        }

        /// <summary>The dots as a picture with whole device pixels, so that nothing is blurred. mm: how wide the thinnest bar is on this screen.</summary>
        private static Image Draw(bool[,] dots, double w, double h, bool bars, bool turned, out double mm)
        {
            DisplayInformation d = DisplayInformation.GetForCurrentView(); double raw = d.RawPixelsPerViewPixel;
            int across = (int)((turned ? h : w) * raw), down = (int)((turned ? w : h) * raw), rows = dots.GetLength(0), cols = dots.GetLength(1), margin = bars ? 11 : 4;
            int each = across / (cols + 2 * margin), tall;
            if (bars) { each = Math.Max(1, each); tall = Math.Max(1, Math.Min(down - 2 * margin * each, across / 2)) / rows; }
            else { each = Math.Max(1, Math.Min(each, down / (rows + 2 * margin))); tall = each; }
            int pw, ph; byte[] g = Desenho.Pontos(dots, each, Math.Max(1, tall), margin, out pw, out ph);
            if (turned) { byte[] t = new byte[g.Length]; LerPage.Virar(g, t, pw, ph); g = t; int x = pw; pw = ph; ph = x; }
            byte[] px = new byte[g.Length * 4];
            for (int i = 0; i < g.Length; i++) { px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = g[i]; px[i * 4 + 3] = 255; }
            WriteableBitmap b = new WriteableBitmap(pw, ph);
            using (Stream s = b.PixelBuffer.AsStream()) s.Write(px, 0, px.Length);
            b.Invalidate();
            mm = d.RawDpiX > 0 ? each * 25.4 / d.RawDpiX : 1;
            return new Image { Source = b, Width = pw / raw, Height = ph / raw, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center };
        }

        private void CardPanel_SizeChanged(object sender, SizeChangedEventArgs e) { if (CardPanel.Visibility == Visibility.Visible) DrawCard(false); }
        private void Turn_Click(object sender, RoutedEventArgs e) { _turn = !_turn; DrawCard(false); }
        private void CloseCard() { CardPanel.Visibility = Visibility.Collapsed; CardImage.Source = null; _card = null; Bright(false); Show(); }
        private void Edit_Click(object sender, RoutedEventArgs e) { Cartao c = _card; CloseCard(); Form(c, false); }
        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                Cartao c = _card;
                if (c == null || !await AskAsync(T("Apagar ", "Delete ") + c.Nome + "?", T("O cartão sai do telemóvel.", "The card leaves the phone."), T("apagar", "delete"))) return;
                await KeepAsync((a, k) => k.RemoveAll(x => x.Id == c.Id)); CloseCard();
            });
        }

        // as bright as it goes while a card is on the screen, and it does not go dark
        private void Bright(bool on)
        {
            try
            {
                if (on) { if (_bright == null) _bright = BrightnessOverride.GetForCurrentView(); if (_bright.IsSupported) { _bright.SetBrightnessLevel(1, DisplayBrightnessOverrideOptions.None); _bright.StartOverride(); } }
                else if (_bright != null) _bright.StopOverride();
            }
            catch (Exception) { }
            try { if (on && !_held) { _awake.RequestActive(); _held = true; } else if (!on && _held) { _held = false; _awake.RequestRelease(); } } catch (Exception) { }
        }

        // ---- writing ----

        private Conta _change;     // the account being renamed
        private bool _new;

        private async void Add_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                if (Tabs.SelectedIndex == 1) Form(new Cartao { Cor = Cores[_safe.Cartoes.Count % Cores.Length], Formato = "EAN_13" }, true);
                else if (await UnlockAsync()) Form(null);
            });
        }

        private void Form(Conta c)
        {
            _account = true; _change = c; _writes = true;
            FormTitle.Text = c == null ? T("Conta nova", "New account") : T("Mudar o nome", "Rename");
            NameBox.Header = T("site ou serviço", "site or service"); NameBox.Text = c == null ? string.Empty : c.Servico.Length > 0 ? c.Servico : c.Nome; UserBox.Text = c == null || c.Servico.Length == 0 ? string.Empty : c.Nome;
            KeyBox.Text = string.Empty; KeyBox.Visibility = c == null ? Visibility.Visible : Visibility.Collapsed;
            OpenForm();
        }
        private void Form(Cartao c, bool isNew)
        {
            _account = false; _card = c; _new = isNew; _color = c.Cor; _writes = true;
            FormTitle.Text = isNew ? T("Cartão novo", "New card") : T("Mudar o cartão", "Change the card");
            NameBox.Header = T("loja", "shop"); NameBox.Text = c.Nome; NumberBox.Text = c.Codigo.Replace(Desenho.Fnc1, '|'); _shown = NumberBox.Text; NoteBox.Text = c.Nota; ColorButton.Background = Cor(_color);
            FormatBox.SelectedIndex = Array.FindIndex(Desenho.Formatos, f => f.Key == c.Formato) + 1;
            OpenForm();
            if (isNew && c.Codigo.Length > 0) FormSay.Text = T("Confirma o número com o que está no cartão.", "Check the number against the one on the card.");
        }
        private void OpenForm()
        {
            AccountFields.Visibility = _account ? Visibility.Visible : Visibility.Collapsed; CardFields.Visibility = _account ? Visibility.Collapsed : Visibility.Visible;
            FormSay.Text = string.Empty; FormPanel.Visibility = Visibility.Visible; Show();
        }
        private void CloseForm() { if (!_writes) return; _writes = false; FormPanel.Visibility = Visibility.Collapsed; KeyBox.Text = string.Empty; _change = null; _card = null; _account = false; Show(); }
        private void Cancel_Click(object sender, RoutedEventArgs e) { CloseForm(); }
        private void Color_Click(object sender, RoutedEventArgs e) { _color = Cores[(Array.IndexOf(Cores, _color) + 1) % Cores.Length]; ColorButton.Background = Cor(_color); }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            _busy = _saving = true; SaveButton.IsEnabled = CancelButton.IsEnabled = false;
            try { if (_account) await SaveAccountAsync(); else await SaveCardAsync(); }
            catch (Exception ex) { FormSay.Text = Why(ex); }
            finally { _busy = _saving = false; SaveButton.IsEnabled = CancelButton.IsEnabled = true; Show(); Late(); }
        }

        private async Task SaveAccountAsync()
        {
            string name = Conta.Limpa(NameBox.Text);
            if (name.Length == 0) throw new Aviso("Escreve o nome do site.", "Write the name of the site.");
            Conta c; bool change = _change != null;
            if (_change != null)
            {
                c = Conta.De(_change.Json()); c.Servico = name; c.Nome = UserBox.Text; c.Certa();
            }
            else
            {
                string key = KeyBox.Text.Trim();
                c = Trazer.Serve(key) ? Trazer.Ler(key).Contas.FirstOrDefault() : new Conta { Segredo = Base32.Ler(key) };
                if (c == null) throw new Aviso("Este endereço não traz uma conta que a app saiba fazer.", "This address brings no account the app can make.");
                c.Servico = name; if (UserBox.Text.Trim().Length > 0) c.Nome = UserBox.Text; c.Certa();
                if (_safe.Contas.Any(x => x.Marca == c.Marca)) throw new Aviso("Esta conta já cá está.", "This account is already here.");
            }
            await KeepAsync((a, k) => { int at = change ? a.FindIndex(x => x.Id == c.Id) : -1; if (at >= 0) a[at] = c; else if (!change) Cofre.Juntar(a, new[] { c }, x => x.Marca); }); CloseForm();
        }

        private async Task SaveCardAsync()
        {
            string name = Conta.Limpa(NameBox.Text), format = FormatBox.SelectedIndex <= 0 ? string.Empty : Desenho.Formatos[FormatBox.SelectedIndex - 1].Key, code = NumberBox.Text;
            if (name.Length == 0) throw new Aviso("Escreve o nome da loja.", "Write the name of the shop.");
            Cartao was = _card; uint color = _color; string note = NoteBox.Text.Trim();
            // compared with what the box shows: one with several lines never comes back from it as it went in
            if (code != _shown) { if (Desenho.Barras(format) || format.Length == 0) code = code.Trim(); if (was.Codigo.IndexOf(Desenho.Fnc1) >= 0) code = code.Replace('|', Desenho.Fnc1); } else code = was.Codigo;
            // people type the number as it is printed, in groups
            if (format == "EAN_13" || format == "EAN_8" || format == "UPC_A" || format == "UPC_E" || format == "ITF") code = code.Replace(" ", string.Empty);
            if (code.Length == 0) throw new Aviso("Falta o número.", "The number is missing.");
            if (format.Length > 0)
            {
                string wrong = Desenho.Problema(code, format); if (wrong != null) throw new Aviso(wrong, wrong);
                if (!await Task.Run(() => Desenho.Confere(code, format))) throw new Aviso("Desenhei este código e ele não se lê igual. Confirma o número e o tipo.", "I drew this code and it does not read the same. Check the number and the kind.");
            }
            Cartao c = new Cartao { Id = was.Id, Nome = name, Codigo = code, Formato = format, Nota = note, Numero = code == was.Codigo ? was.Numero : string.Empty, Cor = color };
            await KeepAsync((a, k) => { int at = k.FindIndex(x => x.Id == c.Id); if (at >= 0) k[at] = c; else k.Add(c); });
            CloseForm(); Tabs.SelectedIndex = 1;
        }

        // ---- files ----

        private static async Task<StorageFile> PickAsync(params string[] types)
        {
            FileOpenPicker p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            foreach (string x in types) p.FileTypeFilter.Add(x);
            StorageFile f = await p.PickSingleFileAsync();
            if (f != null && (await f.GetBasicPropertiesAsync()).Size > 8 * 1024 * 1024) throw new Aviso("Este ficheiro é grande demais.", "This file is too large.");
            return f;
        }
        private static async Task<byte[]> BytesAsync(StorageFile f) { return (await FileIO.ReadBufferAsync(f)).ToArray(); }

        private async void Bring_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                if (!await AskAsync(T("Trazer de outra app", "Bring from another app"), T("Google Authenticator: na app do Android, escolhe \"Transferir contas\" e aponta a câmara daqui para os códigos.\n\nAegis: exporta em JSON, sem cifrar.\n\nCatima (cartões): exporta e escolhe aqui o ficheiro.\n\nPara o Aegis e o Catima, escolhe agora o ficheiro.", "Google Authenticator: in the Android app, choose \"Transfer accounts\" and point this camera at the codes.\n\nAegis: export as JSON, without encryption.\n\nCatima (cards): export and choose the file here.\n\nFor Aegis and Catima, choose the file now."), T("escolher ficheiro", "choose file"))) return;
                StorageFile f = await PickAsync(".json", ".txt", ".csv", ".zip");
                if (f == null) return;
                string text = Text(await BytesAsync(f));
                if (text.IndexOf("cardid", StringComparison.Ordinal) >= 0 && !text.TrimStart('\uFEFF', ' ').StartsWith("{"))
                {
                    int left = 0; List<Cartao> cards = await Task.Run(() => Desenho.Catima(text, out left));
                    if (cards.Count > 1000) throw new Aviso("São cartões a mais para um ficheiro destes.", "Too many cards for such a file.");
                    if (!await AskAsync(T("Juntar estes cartões?", "Add these cards?"), string.Join("\n", cards.Take(30).Select(c => "• " + c.Nome)) + More(cards.Count) + (left > 0 ? "\n\n" + T("Sem código que se possa desenhar: ", "Without a code that can be drawn: ") + left : string.Empty), T("juntar", "add"))) return;
                    int n = 0;
                    await KeepAsync((a, k) => n = Cofre.Juntar(k, cards, c => c.Marca)); Tabs.SelectedIndex = 1; Say(T("Cartões novos: ", "New cards: ") + n);
                    return;
                }
                int before = _safe.Contas.Count;
                await BringAsync(text);
                if (_safe.Contas.Count > before) await TellAsync(T("Apaga agora o ficheiro que escolheste: tem as chaves à vista.", "Delete the file you chose now: it has the keys in plain sight."));
            });
        }

        private static string Text(byte[] all)
        {
            if (all.Length < 4 || all[0] != 'P' || all[1] != 'K') return Encoding.UTF8.GetString(all, 0, all.Length);
            try
            {
                using (ZipArchive z = new ZipArchive(new MemoryStream(all), ZipArchiveMode.Read))
                {
                    ZipArchiveEntry e = z.Entries.FirstOrDefault(x => x.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase));
                    if (e == null || e.Length > 8 * 1024 * 1024) throw new Aviso("Não encontrei cartões neste ficheiro.", "I found no cards in this file.");
                    using (StreamReader r = new StreamReader(e.Open(), Encoding.UTF8)) { char[] b = new char[8 * 1024 * 1024]; int n = r.ReadBlock(b, 0, b.Length); return new string(b, 0, n); }
                }
            }
            catch (Aviso) { throw; }
            catch (Exception) { throw new Aviso("Não consigo abrir este ficheiro. Se o fizeste com palavra-passe, exporta outra vez sem ela.", "I cannot open this file. If you made it with a password, export again without one."); }
        }

        private async Task<string> PasswordAsync(string title, string text, bool twice)
        {
            if (_asking) return null;
            _asking = true;
            try
            {
                PasswordBox a = new PasswordBox { Header = T("palavra-passe", "password"), Margin = new Thickness(0, 12, 0, 0) }, b = new PasswordBox { Header = T("outra vez", "again"), Margin = new Thickness(0, 12, 0, 0), Visibility = twice ? Visibility.Visible : Visibility.Collapsed };
                TextBlock say = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 15 };
                StackPanel all = new StackPanel(); all.Children.Add(say); all.Children.Add(a); all.Children.Add(b);
                ContentDialog d = new ContentDialog { Title = title, Content = new ScrollViewer { Content = all }, PrimaryButtonText = "ok", SecondaryButtonText = T("cancelar", "cancel"), RequestedTheme = Rocka.Ui.Aparencia.TemaDoElemento };
                d.PrimaryButtonClick += (s, e) =>
                {
                    if (twice && a.Password.Length < 8) { say.Text = T("Tem de ter pelo menos 8 letras ou algarismos.", "It needs at least 8 letters or digits."); e.Cancel = true; }
                    else if (twice && a.Password != b.Password) { say.Text = T("As duas não são iguais.", "The two are not the same."); e.Cancel = true; }
                    else if (a.Password.Length == 0) e.Cancel = true;
                };
                _box = d; return await d.ShowAsync() == ContentDialogResult.Primary ? a.Password : null;
            }
            finally { _asking = false; _box = null; }
        }

        private async void Copy_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                if (_safe.Problema != null) throw new Aviso(_safe.Problema, _safe.Problema);
                if (_safe.Contas.Count + _safe.Cartoes.Count == 0) throw new Aviso("Ainda não há nada para guardar.", "There is nothing to save yet.");
                if (!await UnlockAsync()) return;
                string pass = await PasswordAsync(T("Guardar uma cópia", "Save a copy"), T("A cópia fica fechada com esta palavra-passe. Sem ela, ninguém a abre, nem tu: guarda-a bem.", "The copy is closed with this password. Without it nobody opens it, not even you: keep it safe."), true);
                if (pass == null) return;
                Say(T("A fechar a cópia…", "Closing the copy…"));
                List<Conta> a = _safe.Contas; List<Cartao> c = _safe.Cartoes;
                byte[] all = await Task.Run(() => Cofre.Copia(pass, a, c));
                FileSavePicker p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = "codigos-" + DateTime.Now.ToString("yyyy-MM-dd") };
                p.FileTypeChoices.Add(T("Cópia dos Códigos", "Codes copy"), new List<string> { ".rockacodigos" });
                StorageFile f = await p.PickSaveFileAsync();
                if (f == null) return;
                await FileIO.WriteBytesAsync(f, all);
                if (!(await BytesAsync(f)).SequenceEqual(all)) throw new Aviso("A cópia não ficou bem guardada. Tenta outro sítio.", "The copy was not saved well. Try another place.");
                await TellAsync(T("Cópia guardada: ", "Copy saved: ") + a.Count + T(" contas e ", " accounts and ") + c.Count + T(" cartões. Passa-a também para o PC: se perderes o telemóvel, perdes o que está nele.", " cards. Move it to the PC too: if you lose the phone, you lose what is on it."));
            });
        }

        private async void Restore_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                if (!await UnlockAsync()) return;
                StorageFile f = await PickAsync(".rockacodigos");
                if (f == null) return;
                byte[] all = await BytesAsync(f);
                string pass = await PasswordAsync(T("Repor uma cópia", "Restore a copy"), T("Só junta o que falta. O que já cá está fica como está.", "It only adds what is missing. What is already here stays as it is."), false);
                if (pass == null) return;
                List<Conta> a = null; List<Cartao> c = null;
                await Task.Run(() => Cofre.Repor(all, pass, out a, out c));
                if (_safe.Problema != null) { await Task.Run(() => _safe.Abrir()); Fill(); Show(); }   // it may only have been a passing fault
                if (_safe.Passageiro) throw new Aviso(_safe.Problema, _safe.Problema);
                bool lost = _safe.Problema != null;
                if (lost)
                {
                    // the only way out of a file that does not open: it is put aside, never deleted, and the copy takes its place
                    if (!await AskAsync(T("Começar pela cópia?", "Start from the copy?"), _safe.Problema + "\n\n" + T("O ficheiro que não abre fica guardado à parte.", "The file that does not open is kept aside."), T("começar", "start"))) return;
                    await Task.Run(() => _safe.Recomecar(a, c)); Fill(); Show();
                    await TellAsync(T("Contas: ", "Accounts: ") + a.Count + "\n" + T("Cartões: ", "Cards: ") + c.Count);
                    return;
                }
                int n = 0, k = 0;
                await KeepAsync((mine, cards) => { n = Cofre.Juntar(mine, a, x => x.Marca); k = Cofre.Juntar(cards, c, x => x.Marca); });
                await TellAsync(T("Contas novas: ", "New accounts: ") + n + "\n" + T("Cartões novos: ", "New cards: ") + k);
            });
        }

        // no copy, and a file that will not open: the app can still be used
        private async void Again_Click(object sender, RoutedEventArgs e)
        {
            await DoAsync(async () =>
            {
                await Task.Run(() => _safe.Abrir()); Fill(); Show();
                if (_safe.Problema == null) return;
                if (_safe.Passageiro) throw new Aviso(_safe.Problema, _safe.Problema);
                if (!await AskAsync(T("Começar sem nada?", "Start with nothing?"), T("As contas e os cartões que estavam aqui não abrem. Se tens uma cópia, repõe-na em vez disto. O ficheiro fica guardado à parte.", "The accounts and cards that were here do not open. If you have a copy, restore it instead. The file is kept aside."), T("começar", "start"))) return;
                await Task.Run(() => _safe.Recomecar(new List<Conta>(), new List<Cartao>())); Fill();
            });
        }

#if DEBUG
        // invented, for the pictures made on the PC
        private void Pretend()
        {
            foreach (string s in new[] { "Google|ana@exemplo.pt", "GitHub|ana-moreira", "Banco Um|", "Loja do Bairro|cliente 204" }) _safe.Contas.Add(new Conta { Servico = s.Split('|')[0], Nome = s.Split('|')[1], Segredo = Encoding.UTF8.GetBytes("invented " + s) });
            string[] c = { "Supermercado|5601234567892|EAN_13", "Ginásio|SOCIO-0042|CODE_128", "Biblioteca|https://exemplo.pt/leitor/118|QR_CODE", "Livraria|7781|" };
            for (int i = 0; i < c.Length; i++) { string[] p = c[i].Split('|'); _safe.Cartoes.Add(new Cartao { Nome = p[0], Codigo = p[1], Formato = p[2], Cor = Cores[i] }); }
            _read = new Lido { Texto = "https://loja.exemplo.pt@outro.exemplo/x", Formato = "QR_CODE" }; Result();
        }
#endif
    }
}

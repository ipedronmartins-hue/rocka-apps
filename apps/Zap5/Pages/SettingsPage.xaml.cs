using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Navigation;
using Zap.Host;
using Zap.Host.Models;

namespace Zap
{
    // The Zap's settings: its own part (always on, the conversations) and the ecosystem's shared sections (Rocka.Ui.Definicoes,
    // docs/ecossistema.md 12). Every change and the unlink are done by the Zap's own code, as before; the piece only shows them.
    public sealed partial class SettingsPage : Page
    {
        // true until the page has read what is kept: while the XAML is loaded the slider jumps to its minimum and says it changed,
        // which used to be written down as the person's choice (the text went back to 13 each time this page was opened)
        private bool _loading = true;
        private bool _built;

        public SettingsPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _loading = true;
            EnterSwitch.IsOn = Prefs.EnterSends;
            TileSwitch.IsOn = Tile.Private;
            OnlineSwitch.IsOn = Prefs.ShowOnline;
            SizeSlider.Value = Prefs.TextSize;
            Sample.FontSize = Prefs.TextSize;
            AlwaysSwitch.IsOn = AlwaysOn.Wanted;
            _loading = false;
            AlwaysState.Text = AlwaysOn.Wanted ? (AlwaysOn.Active ? "ativo: as mensagens chegam na hora" : AlwaysOn.State) : string.Empty;
            if (_built) return;
            _built = true;
            Host.Children.Remove(Own);
            Host.Children.Add(new Rocka.Ui.Definicoes(Options()));
        }

        private Rocka.Ui.DefinicoesOpcoes Options()
        {
            Windows.ApplicationModel.PackageVersion v = Windows.ApplicationModel.Package.Current.Id.Version;
            Rocka.Ui.DefinicoesOpcoes o = new Rocka.Ui.DefinicoesOpcoes
            {
                Proprio = Own,
                ProprioTitulo = "receber e conversas",
                AvisosLigados = () => Notify.Mode != Notify.Off,
                MudarAvisos = async on =>
                {
                    Notify.Mode = on ? Notify.Every15 : Notify.Off;
                    string problem = await Notify.RegisterAsync();
                    return problem ?? (Notify.On ? "A app procura mensagens de 15 em 15 minutos." : "A app já não se liga quando está fechada.");
                },
                AvisosExplica = "De 15 em 15 minutos, e quando a internet volta, a app liga-se por instantes e avisa do que chegou; um aviso responde-se sem a abrir. Para as mensagens na hora, usa o \"sempre ligado\" acima.",
                TestarAviso = Notify.Test,
                VerAgora = async () => "Pedido: " + await Notify.RunNowAsync() + ". Daqui a 30 s vê o registo.",
                MostraTema = true,
                Conta = () =>
                {
                    ZapClient client = AppCore.Client;
                    return Task.FromResult(client != null && client.MyJid != null ? "Ligado como " + ChatStore.FormatJid(client.MyJid) + "." : null);
                },
                SairTexto = "desligar este telemóvel do WhatsApp",
                SairTitulo = "Desligar este telemóvel?",
                SairAviso = "A sessão termina e as conversas guardadas aqui são apagadas. Para voltar, lê outra vez o código no telemóvel principal.",
                SairBotao = "desligar",
                Sair = async () =>
                {
                    ZapClient client = AppCore.Client;
                    if (client == null) return "Sem conta ligada.";
                    try { await Task.Run(() => client.UnlinkAsync()); await Rocka.Formatos.ForgetAsync("zap"); await Rocka.Passos.MarkAsync("zap", "zap.conta", false); Windows.Storage.ApplicationData.Current.LocalSettings.Values["paired"] = false; Tile.Clear(); return null; }
                    catch (Exception ex) { return "Não desliguei: " + Rocka.Falhas.Say(ex); }
                },
                DepoisDeSair = () => { Frame.Navigate(typeof(StartPage)); Frame.BackStack.Clear(); },
                RegistoVer = async () =>
                {
                    string log = Notify.NoteText();
                    if (log.Length > 1800) log = log.Substring(log.Length - 1800);
                    string[] app = AppCore.Log.Dump().Split('\n');
                    return (await Notify.StateAsync()) + "\n" + (log.Length == 0 ? "(registo vazio: o segundo plano nunca correu)" : log)
                        + "\n\n--- app (últimas linhas) ---\n" + string.Join("\n", app.Skip(Math.Max(0, app.Length - 25)));
                },
                // the file, so earlier runs come too; read off the screen's thread, the file can be a few hundred KB
                RegistoCopiar = async () =>
                {
                    string saved = await Task.Run(() => AppCore.Log.FromFile(60000));
                    return (saved.Length > 0 ? saved : AppCore.Log.Dump()) + "\n--- segundo plano ---\n" + Notify.NoteText();
                },
                NotaPrivacidade = "Também das últimas vezes que o Zap esteve aberto. Não tem o texto das mensagens; tem números e identificadores de conversas, por isso partilha-o só comigo.",
                Sobre = "WhatsApp (Zap) " + v.Major + "." + v.Minor + "." + v.Build + " · cliente não oficial, sem ligação à WhatsApp ou à Meta."
            };
            o.Acoes.Add(new KeyValuePair<string, Func<Task<string>>>("contactos do WhatsApp na app Pessoas", async () =>
            {
                try { return await ContactsSync.RunAsync(AppCore.Client); }
                catch (Exception ex) { AppCore.Log.Warn("contactos: falhou", ex); return "Não consegui: " + ex.Message; }
            }));
            o.Acoes.Add(new KeyValuePair<string, Func<Task<string>>>("pessoas bloqueadas", async () =>
            {
                ZapClient client = AppCore.Client;
                if (client == null) return "Sem conta ligada.";
                await Task.Run(() => client.ReadBlockedAsync());
                List<string> all = client.Blocked;
                if (all == null) return "Sem ligação ao WhatsApp: não consegui ver a lista.";
                if (all.Count == 0) return "Não tens ninguém bloqueado. Bloqueia-se no menu de uma conversa.";
                List<string> names = all.Select(j => client.Chats.DisplayName(j)).ToList();
                int pick = await Dialogos.ChooseAsync("Pessoas bloqueadas", null, names, -1, "desbloquear");
                if (pick < 0) return string.Empty;
                try { await Task.Run(() => client.BlockAsync(all[pick], false)); return Rocka.Lang.L("Desbloqueado: ") + names[pick]; }
                catch (Exception ex) { return "Não consegui: " + Dialogos.Why(ex); }
            }));
            // pins, archive and mute as on the main phone, asked for again from scratch, with what the sync said
            o.Acoes.Add(new KeyValuePair<string, Func<Task<string>>>("trazer as afixadas e arquivadas", async () =>
            {
                ZapClient client = AppCore.Client;
                if (client == null) return "Sem conta ligada.";
                string result;
                try { result = await Task.Run(() => client.RefetchChatSettingsAsync()); }
                catch (Exception ex) { result = "Não consegui: " + Rocka.Falhas.Say(ex); }
                string[] lines = AppCore.Log.Dump().Split('\n');
                string sync = string.Join("\n", lines.Where(l => l.Contains("[AppState]") || l.Contains("estado da aplica") || l.Contains("chave")).Reverse().Take(14).Reverse());
                return result + (sync.Length > 0 ? "\n\n" + sync : "\n\n(a sincronização não escreveu nada no registo)");
            }));
            o.Acoes.Add(new KeyValuePair<string, Func<Task<string>>>("apagar media guardada", async () =>
            {
                if (!await Rocka.Ui.Definicoes.ConfirmAsync("Apagar media guardada?", "As fotos, áudios e ficheiros já abertos são apagados deste telemóvel. Enquanto o WhatsApp os tiver, voltam a descarregar-se quando os abrires.", "apagar")) return string.Empty;
                try
                {
                    StorageFolder folder = await ApplicationData.Current.LocalFolder.TryGetItemAsync("media") as StorageFolder;
                    if (folder != null) await folder.DeleteAsync(StorageDeleteOption.PermanentDelete);
                    return "Media apagada.";
                }
                catch (Exception ex) { return "Não apaguei: " + Rocka.Falhas.Say(ex); }
            }));
            return o;
        }

        private async void Always_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            AlwaysOn.Wanted = AlwaysSwitch.IsOn;
            AlwaysState.Text = AlwaysSwitch.IsOn ? "a pedir..." : string.Empty;
            if (AlwaysSwitch.IsOn) AlwaysState.Text = await AlwaysOn.StartAsync();
            else AlwaysOn.Stop();
        }

        private void Tile_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Tile.Private = TileSwitch.IsOn;
            Tile.Update(AppCore.Client);
        }

        private void Online_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_loading) Prefs.ShowOnline = OnlineSwitch.IsOn;
        }

        private void Enter_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_loading) Prefs.EnterSends = EnterSwitch.IsOn;
        }

        private void Size_Changed(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (Sample != null) Sample.FontSize = e.NewValue;
            if (!_loading) Prefs.TextSize = (int)e.NewValue;
        }
    }
}

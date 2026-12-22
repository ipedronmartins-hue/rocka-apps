using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Gram
{
    // The Gram's settings: its own part (the lock screen photo) and the ecosystem's shared sections (Rocka.Ui.Definicoes,
    // docs/ecossistema.md 12). The Gram is dark only, so the theme row is not shown.
    public sealed partial class SettingsPage : Page
    {
        private bool _loading;
        private bool _built;

        public SettingsPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _loading = true;
            LockSwitch.IsOn = LockScreenPhotos.On;
            _loading = false;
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
                ProprioTitulo = "ecrã de bloqueio",
                // off by default (the owner's choice); on only when switched on here
                AvisosLigados = () => GramNotify.On,
                MudarAvisos = async on =>
                {
                    GramNotify.On = on;
                    await GramNotify.RegisterAsync();
                    return GramNotify.On ? "Ligados: a primeira verificação é daqui a até 15 minutos." : "Desligados: o Instagram não te avisa de nada.";
                },
                AvisosExplica = "Desligados de origem. Ligados, de 15 em 15 minutos com a app fechada, uma mensagem nova do Direct chega como aviso.",
                Conta = () => Task.FromResult(string.IsNullOrEmpty(Core.Username) ? null : "Ligado como @" + Core.Username + "."),
                SairAviso = "Para voltar, tens de entrar outra vez, e o Instagram pode pedir uma verificação.",
                Sair = async () => { await Core.SignOutAsync(); await Rocka.Formatos.ForgetAsync("gram"); return null; },
                DepoisDeSair = App.ToLogin,
                RegistoVer = () => Task.FromResult(Perf.Report() + "\n\nÚltimos pedidos:\n" + (Ig.LastLog.Length > 600 ? Ig.LastLog.Substring(Ig.LastLog.Length - 600) : Ig.LastLog)),
                RegistoCopiar = () => Task.FromResult(Perf.Report() + "\n\n" + Ig.LastLog),
                Sobre = "Gram " + v.Major + "." + v.Minor + "." + v.Build + " · cliente não oficial, sem ligação ao Instagram ou à Meta."
            };
            o.Acoes.Add(new KeyValuePair<string, Func<Task<string>>>("guardar o registo nas Imagens (para o computador)", Ui.ExportLogAsync));
            o.Acoes.Add(new KeyValuePair<string, Func<Task<string>>>("afixar o tile Direct", async () =>
            {
                try
                {
                    return await MainPage.PinDirectAsync() ? "Tile \"Direct\" criado no ecrã inicial." : "O tile não foi criado.";
                }
                catch (Exception ex) { return "Não consegui criar o tile: " + Rocka.Falhas.Say(ex); }
            }));
            return o;
        }

        private void Lock_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            LockScreenPhotos.On = LockSwitch.IsOn;
        }
    }
}

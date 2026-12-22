using System.Threading.Tasks;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Reddit
{
    // The Reddit's settings: the ecosystem's shared sections (Rocka.Ui.Definicoes, docs/ecossistema.md 12). The Reddit has no
    // alerts and nothing of its own to set, and it is dark only: the account and diagnostics are what show.
    public sealed partial class SettingsPage : Page
    {
        private bool _built;

        public SettingsPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            if (_built) return;
            _built = true;
            Windows.ApplicationModel.PackageVersion v = Windows.ApplicationModel.Package.Current.Id.Version;
            Host.Children.Add(new Rocka.Ui.Definicoes(new Rocka.Ui.DefinicoesOpcoes
            {
                Conta = async () =>
                {
                    if (!RApi.SignedIn) return null;
                    RApi.Me me = await RApi.MeAsync();
                    return "u/" + me.Name + " · " + RApi.Count(me.Karma) + " karma";
                },
                SairAviso = "A sessão do Reddit é apagada deste telemóvel.",
                Sair = async () => { RApi.SignOut(); await Rocka.Formatos.ForgetAsync("reddit"); return null; },
                DepoisDeSair = App.ToLogin,
                RegistoVer = () => Task.FromResult(RApi.LogText.Length == 0 ? "(vazio)" : RApi.LogText),
                RegistoCopiar = () => Task.FromResult(RApi.LogText),
                Sobre = "Reddit " + v.Major + "." + v.Minor + "." + v.Build + " · cliente não oficial, sem ligação ao Reddit."
            }));
        }
    }
}

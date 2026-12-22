using System;
using System.Threading.Tasks;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Xis
{
    // The X's settings: the ecosystem's shared sections (Rocka.Ui.Definicoes, docs/ecossistema.md 12). The X has nothing of its
    // own to set, and it is dark only, so neither the app section nor the theme row is shown.
    public sealed partial class SettingsPage : Page
    {
        private bool _built;

        public SettingsPage() { this.InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            if (_built) return;
            _built = true;
            ToggleSwitch tile = new ToggleSwitch { Header = Rocka.Lang.L("Mosaico privado (sem nomes nem publicações)"), OnContent = Rocka.Lang.L("ligado"), OffContent = Rocka.Lang.L("desligado"), IsOn = XNotify.Private, Margin = new Windows.UI.Xaml.Thickness(12, 4, 12, 8) };
            tile.Toggled += async (s, a) =>
            {
                XNotify.Private = tile.IsOn;
                XNotify.UpdateTile(await XApi.KeptAsync("following-v2"));
            };
            Host.Children.Add(tile);
            Windows.ApplicationModel.PackageVersion v = Windows.ApplicationModel.Package.Current.Id.Version;
            Host.Children.Add(new Rocka.Ui.Definicoes(new Rocka.Ui.DefinicoesOpcoes
            {
                AvisosLigados = () => XNotify.On,
                MudarAvisos = async on =>
                {
                    XNotify.On = on;
                    await XNotify.RegisterAsync();
                    return XNotify.On ? "Ligados: o X é visto de 15 em 15 minutos." : "Sem avisos.";
                },
                AvisosExplica = "Com a app fechada, o X é visto de 15 em 15 minutos; uma resposta ou menção chega como aviso, e responde-se ou dá-se gosto dali.",
                VerAgora = () => XNotify.CheckAsync(true),
                Conta = () => Task.FromResult(XApi.SignedIn ? "A sessão é a tua, guardada só neste telemóvel." : null),
                SairAviso = "A sessão do X é apagada deste telemóvel.",
                Sair = async () =>
                {
                    XApi.SignOut();
                    await Rocka.Formatos.ForgetAsync("x");
                    foreach (string f in new[] { "following.json", "foryou.json", "following-v2.json", "foryou-v2.json" })
                    {
                        try { Windows.Storage.IStorageItem item = await Windows.Storage.ApplicationData.Current.LocalFolder.TryGetItemAsync(f); if (item != null) await item.DeleteAsync(); }
                        catch (Exception) { }
                    }
                    return null;
                },
                DepoisDeSair = App.ToLogin,
                RegistoVer = () => Task.FromResult(XApi.LogText.Length == 0 ? "(vazio)" : XApi.LogText),
                RegistoCopiar = () => Task.FromResult(XApi.LogText),
                Sobre = "X " + v.Major + "." + v.Minor + "." + v.Build + " · cliente não oficial, sem ligação ao X."
            }));
        }
    }
}

using System;
using System.Threading.Tasks;
using Insta10.ProtocolProbe.Protocol;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Insta
{
    // one screen for the whole sign-in: credentials, then at most one of code / approval, never a maze of panels
    public sealed partial class LoginPage : Page
    {
        private enum CodeMode { TwoFactor, Checkpoint, AuthPlatform }

        private CodeMode _mode;
        private bool _busy;
        private string _user, _pass;
        private bool _webTried;

        public LoginPage()
        {
            this.InitializeComponent();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            await Core.EnsureIdentityAsync();
        }

        private void Pass_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) Login_Click(sender, e);
        }

        private void Code_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) Code_Click(sender, e);
        }

        private async Task RunAsync(Func<Task> work)
        {
            if (_busy) return;
            _busy = true;
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;
            StatusText.Text = string.Empty;
            try { await work(); }
            catch (Exception ex) { StatusText.Text = "Não foi possível concluir: " + ex.GetBaseException().Message; }
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            _busy = false;
        }

        private void Show(StackPanel panel)
        {
            CredPanel.Visibility = panel == CredPanel ? Visibility.Visible : Visibility.Collapsed;
            CodePanel.Visibility = panel == CodePanel ? Visibility.Visible : Visibility.Collapsed;
            ApprovePanel.Visibility = panel == ApprovePanel ? Visibility.Visible : Visibility.Collapsed;
            BackButton.Visibility = panel == CredPanel ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Restart_Click(object sender, RoutedEventArgs e)
        {
            StatusText.Text = string.Empty;
            _pass = null;
            Show(CredPanel);
        }

        private async void Login_Click(object sender, RoutedEventArgs e)
        {
            string user = (UserBox.Text ?? string.Empty).Trim();
            string pass = PassBox.Password;
            if (user.Length == 0 || pass.Length == 0)
            {
                StatusText.Text = "Preencha o utilizador e a palavra-passe.";
                return;
            }
            _user = user;
            _pass = pass;
            _webTried = false;
            await RunAsync(async () =>
            {
                await Core.EnsureIdentityAsync();
                InstagramLoginResult result = await Core.Client.LoginAsync(user, pass, false);
                PassBox.Password = string.Empty;
                await HandleAsync(result);
            });
        }

        // the mobile login cannot take a code in these two cases; one automatic attempt through the website login asks for the code instead
        private async Task<bool> TryCodeViaWebAsync()
        {
            if (_webTried || string.IsNullOrEmpty(_pass)) return false;
            _webTried = true;
            InstagramLoginResult web = await Core.Client.LoginViaWebForTwoFactorAsync(_user, _pass);
            if (web.State == InstagramLoginState.TwoFactorRequired || web.State == InstagramLoginState.Success)
            {
                await HandleAsync(web);
                return true;
            }
            return false;
        }

        private async void Kept_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async () => { await HandleAsync(await Core.Client.RetryKeptWebSessionAsync()); });
        }

        private async Task HandleAsync(InstagramLoginResult result)
        {
            KeptButton.Visibility = Core.Client != null && Core.Client.HasKeptWebSession ? Visibility.Visible : Visibility.Collapsed;
            switch (result.State)
            {
                case InstagramLoginState.Success:
                    _pass = null;
                    await Core.SignedInAsync(result);
                    Frame.Navigate(typeof(MainPage));
                    Frame.BackStack.Clear();
                    break;
                case InstagramLoginState.TwoFactorRequired:
                    ShowTwoFactor(result);
                    break;
                case InstagramLoginState.BloksTwoFactorRequired:
                    Core.Client.ForgetChallenge();
                    if (await TryCodeViaWebAsync()) break;
                    ShowApprove("O Instagram pede a verificação em dois passos e não aceita o código por este caminho. Se já recebeste um código (WhatsApp ou SMS), toca em \"tenho um código\" para o escreveres aqui. Se foi um aviso para outro aparelho, aprova lá e toca em \"já confirmei\".", false, true);
                    break;
                case InstagramLoginState.ChallengeRequired:
                    await StartCheckpointAsync(result);
                    break;
                case InstagramLoginState.BadPassword:
                    StatusText.Text = result.CredentialsExplicitlyRejected
                        ? "Palavra-passe incorreta."
                        : "O Instagram não aceitou o início de sessão desta conta por aqui. Não quer dizer que a palavra-passe esteja errada; não repitas as tentativas seguidas.";
                    Show(CredPanel);
                    break;
                case InstagramLoginState.InvalidUser:
                    StatusText.Text = "Conta não encontrada. Confirma o utilizador ou usa o e-mail da conta.";
                    Show(CredPanel);
                    break;
                case InstagramLoginState.RateLimited:
                    StatusText.Text = "Limite temporário. Espera um pouco antes de tentar outra vez.";
                    Show(CredPanel);
                    break;
                case InstagramLoginState.AccountSuspended:
                    StatusText.Text = "A conta está suspensa pelo Instagram.";
                    Show(CredPanel);
                    break;
                default:
                    StatusText.Text = string.IsNullOrWhiteSpace(result.Message) ? "Não foi possível entrar." : result.Message;
                    Show(CredPanel);
                    break;
            }
        }

        // ---- two-factor ----

        private void ShowTwoFactor(InstagramLoginResult r)
        {
            _mode = CodeMode.TwoFactor;
            ResendButton.Visibility = Visibility.Visible;
            MethodPanel.Visibility = Visibility.Visible;
            ChoosePanel.Visibility = Visibility.Collapsed;
            CodeButton.Visibility = Visibility.Visible;
            bool none = !r.TotpEnabled && !r.SmsEnabled && !r.WhatsappEnabled && !r.BackupCodesAvailable;
            AuthButton.Visibility = r.TotpEnabled || none ? Visibility.Visible : Visibility.Collapsed;
            SmsButton.Visibility = r.SmsEnabled ? Visibility.Visible : Visibility.Collapsed;
            WhatsButton.Visibility = r.WhatsappEnabled ? Visibility.Visible : Visibility.Collapsed;
            BackupButton.Visibility = r.BackupCodesAvailable ? Visibility.Visible : Visibility.Collapsed;
            InstagramTwoFactorMethod method = r.TotpEnabled ? InstagramTwoFactorMethod.Authenticator
                : r.SmsEnabled ? InstagramTwoFactorMethod.Sms
                : r.WhatsappEnabled ? InstagramTwoFactorMethod.Whatsapp
                : r.BackupCodesAvailable ? InstagramTwoFactorMethod.BackupCode
                : InstagramTwoFactorMethod.Authenticator;
            _phoneHint = r.ObfuscatedPhoneNumber;
            SelectMethod(method);
            CodeBox.Text = string.Empty;
            Show(CodePanel);
        }

        private string _phoneHint;

        private void SelectMethod(InstagramTwoFactorMethod method)
        {
            Core.Client.SetTwoFactorVerificationMethod(method);
            switch (method)
            {
                case InstagramTwoFactorMethod.Sms:
                    CodeInfo.Text = "Escreve o código enviado por SMS" + (string.IsNullOrWhiteSpace(_phoneHint) ? "." : " para " + _phoneHint + ".");
                    break;
                case InstagramTwoFactorMethod.Whatsapp:
                    CodeInfo.Text = "Escreve o código enviado por WhatsApp" + (string.IsNullOrWhiteSpace(_phoneHint) ? "." : " para " + _phoneHint + ".") + " Se chegaram várias mensagens, usa a mais recente.";
                    break;
                case InstagramTwoFactorMethod.BackupCode:
                    CodeInfo.Text = "Escreve um dos códigos de backup da conta.";
                    break;
                default:
                    CodeInfo.Text = "Escreve o código atual da aplicação de autenticação.";
                    break;
            }
        }

        private async void Method_Click(object sender, RoutedEventArgs e)
        {
            InstagramTwoFactorMethod method;
            if (!Enum.TryParse((string)((Button)sender).Tag, out method)) return;
            SelectMethod(method);
            if (method == InstagramTwoFactorMethod.Sms)
                await RequestCodeAsync();
        }

        private async Task RequestCodeAsync()
        {
            await RunAsync(async () =>
            {
                string error = await Core.Client.RequestNewTwoFactorCodeAsync();
                StatusText.Text = error == null
                    ? "Novo código pedido. Usa a mensagem mais recente."
                    : "O Instagram não enviou um novo código (" + error + "). Caminho: " + Core.Client.TwoFactorPath + ".";
            });
        }

        private async void Resend_Click(object sender, RoutedEventArgs e)
        {
            ResendButton.IsEnabled = false;
            await RequestCodeAsync();
            await Task.Delay(30000);
            ResendButton.IsEnabled = true;
        }

        // ---- checkpoint ----

        private async Task StartCheckpointAsync(InstagramLoginResult login)
        {
            if (login == null || string.IsNullOrWhiteSpace(login.ChallengePath) || login.RequiresExternalFlow)
            {
                if (login != null && !string.IsNullOrWhiteSpace(login.ChallengePath)) Core.Client.RememberChallengePath(login.ChallengePath);
                else Core.Client.ForgetChallenge();

                if (login != null && login.AprovacaoDeDispositivoPendente)
                {
                    Core.Client.ForgetAuthPlatform();
                    if (await TryCodeViaWebAsync()) return;
                    ShowApprove("O Instagram enviou um aviso \"és tu a tentar entrar?\" para os teus outros aparelhos ou para instagram.com. Aprova lá primeiro e só depois toca em \"já confirmei\". Se em vez disso recebeste um código (WhatsApp ou SMS), toca em \"tenho um código\".", false, true);
                    return;
                }
                bool native = login != null && Core.Client.RememberAuthPlatformContext(login.ChallengePath);
                if (native)
                {
                    _mode = CodeMode.AuthPlatform;
                    ShowCode("O Instagram enviou um código para o teu e-mail. Escreve-o aqui.");
                }
                else
                {
                    ShowApprove("O Instagram pediu uma confirmação que tem de ser feita na página dele. Conclui lá, volta aqui e toca em \"já confirmei\".", true);
                }
                return;
            }

            Core.Client.ForgetAuthPlatform();
            Core.Client.RememberChallengePath(login.ChallengePath);
            InstagramChallengeState state = await Core.Client.LoadChallengeAsync();
            await ApplyStateAsync(state, false);
        }

        private void ShowCode(string info)
        {
            ResendButton.Visibility = Visibility.Collapsed;
            MethodPanel.Visibility = Visibility.Collapsed;
            ChoosePanel.Visibility = Visibility.Collapsed;
            CodeButton.Visibility = Visibility.Visible;
            CodeInfo.Text = info;
            CodeBox.Text = string.Empty;
            Show(CodePanel);
        }

        private void ShowApprove(string info, bool withPage, bool withCode = false)
        {
            WebCodeButton.Visibility = withCode && !string.IsNullOrEmpty(_pass) ? Visibility.Visible : Visibility.Collapsed;
            ApproveInfo.Text = info;
            OpenPageButton.Visibility = withPage ? Visibility.Visible : Visibility.Collapsed;
            Show(ApprovePanel);
        }

        private async Task ApplyStateAsync(InstagramChallengeState state, bool canResume)
        {
            if (state == null) return;
            switch (state.Step)
            {
                case InstagramChallengeStep.ChooseMethod:
                    MethodPanel.Visibility = Visibility.Collapsed;
                    CodeButton.Visibility = Visibility.Collapsed;
                    ChoosePanel.Visibility = Visibility.Visible;
                    EmailButton.IsEnabled = state.EmailAvailable;
                    PhoneButton.IsEnabled = state.SmsAvailable;
                    CodeInfo.Text = "O Instagram quer confirmar que és tu. Escolhe como receber o código"
                        + (state.EmailAvailable && !string.IsNullOrWhiteSpace(state.EmailHint) ? " · e-mail " + state.EmailHint : string.Empty)
                        + (state.SmsAvailable && !string.IsNullOrWhiteSpace(state.PhoneHint) ? " · SMS " + state.PhoneHint : string.Empty) + ".";
                    CodeBox.Visibility = Visibility.Collapsed;
                    Show(CodePanel);
                    break;
                case InstagramChallengeStep.AwaitingCode:
                case InstagramChallengeStep.WrongCode:
                    _mode = CodeMode.Checkpoint;
                    CodeBox.Visibility = Visibility.Visible;
                    ShowCode(state.Step == InstagramChallengeStep.WrongCode
                        ? (string.IsNullOrWhiteSpace(state.Message) ? "Código incorreto. Confirma e tenta outra vez." : state.Message)
                        : "Escreve o código que o Instagram enviou.");
                    break;
                case InstagramChallengeStep.Completed:
                    if (canResume && Core.Client.HasPendingChallengeLogin)
                    {
                        InstagramLoginResult again = await Core.Client.RetryPendingLoginAfterChallengeAsync(false);
                        await HandleAsync(again);
                    }
                    else
                    {
                        ShowApprove("Se já concluíste a verificação, toca em \"já confirmei\" para continuar.", false);
                    }
                    break;
                default:
                    ShowApprove(string.IsNullOrWhiteSpace(state.Message)
                        ? "Este passo tem de ser concluído na página do Instagram. Conclui lá, volta aqui e toca em \"já confirmei\"."
                        : state.Message, true);
                    break;
            }
        }

        private async void Choose_Click(object sender, RoutedEventArgs e)
        {
            bool sms = (string)((Button)sender).Tag == "sms";
            await RunAsync(async () =>
            {
                CodeInfo.Text = "A pedir o código...";
                InstagramChallengeState state = await Core.Client.RequestChallengeCodeAsync(sms);
                await ApplyStateAsync(state, false);
            });
        }

        private async void Code_Click(object sender, RoutedEventArgs e)
        {
            string code = (CodeBox.Text ?? string.Empty).Trim();
            if (code.Length < 4)
            {
                StatusText.Text = "Escreve o código completo.";
                return;
            }
            await RunAsync(async () =>
            {
                switch (_mode)
                {
                    case CodeMode.TwoFactor:
                        InstagramLoginResult r = await Core.Client.CompleteTwoFactorAsync(code, true);
                        if (r.State == InstagramLoginState.Success || r.State == InstagramLoginState.ChallengeRequired || r.State == InstagramLoginState.BloksTwoFactorRequired)
                        {
                            await HandleAsync(r);
                            break;
                        }
                        CodeBox.Text = string.Empty;
                        StatusText.Text = (string.IsNullOrWhiteSpace(r.Message) ? "O código não foi aceite." : r.Message)
                            + " Toca em \"pedir novo código\" e usa só o que chegar a seguir. (caminho: " + Core.Client.TwoFactorPath + ")";
                        break;
                    case CodeMode.AuthPlatform:
                        await HandleAsync(await Core.Client.SubmitAuthPlatformCodeAsync(code));
                        break;
                    default:
                        await ApplyStateAsync(await Core.Client.SubmitChallengeCodeAsync(code), true);
                        break;
                }
            });
        }

        // a second, deliberate attempt through the website login, which hands back a two-step identifier a typed code can finish
        private async void WebCode_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_pass))
            {
                StatusText.Text = "Entra outra vez com o utilizador e a palavra-passe.";
                Show(CredPanel);
                return;
            }
            await RunAsync(async () =>
            {
                InstagramLoginResult result = await Core.Client.LoginViaWebForTwoFactorAsync(_user, _pass);
                if (result.State != InstagramLoginState.TwoFactorRequired && result.State != InstagramLoginState.Success)
                    StatusText.Text = string.IsNullOrWhiteSpace(result.Message) ? "O Instagram não aceitou este caminho." : result.Message;
                await HandleAsync(result);
            });
        }

        private async void OpenPage_Click(object sender, RoutedEventArgs e)
        {
            Uri uri = Core.Client.GetAuthPlatformBrowserUri() ?? Core.Client.GetPendingChallengeBrowserUri();
            if (uri == null)
            {
                StatusText.Text = "Não foi possível montar a ligação para a página do Instagram.";
                return;
            }
            await Launcher.LaunchUriAsync(uri);
        }

        private async void Resume_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async () =>
            {
                if (!Core.Client.HasPendingChallengeLogin)
                {
                    StatusText.Text = "A tentativa original já não está disponível. Entra outra vez com o utilizador e a palavra-passe.";
                    Show(CredPanel);
                    return;
                }
                await HandleAsync(await Core.Client.RetryPendingLoginAfterChallengeAsync());
            });
        }
    }
}

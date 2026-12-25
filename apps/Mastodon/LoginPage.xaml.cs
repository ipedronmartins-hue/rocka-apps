using System;
using System.Threading.Tasks;
using Windows.Security.Authentication.Web;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Mastodon
{
    public sealed partial class LoginPage : Page
    {
        private const string Oob = "urn:ietf:wg:oauth:2.0:oob";
        private string _redirect = Oob;
        private bool _busy;

        /// <summary>The theme, the picture and the thanks, the same sheet in every app.</summary>
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public LoginPage()
        {
            this.InitializeComponent();
        }

        private void Pick_Click(object sender, RoutedEventArgs e) { ServerBox.Text = (string)((Button)sender).Content; }

        private void Server_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) Go_Click(sender, e);
        }

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string server = Api.CleanInstance(ServerBox.Text);
            if (server.Length == 0 || server.IndexOf('.') < 0) { StatusText.Text = "Escreve o servidor, por exemplo mastodon.social."; return; }
            _busy = true;
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;
            StatusText.Text = string.Empty;
            try
            {
                // the page of the server in Metro, with the usual email and password; it comes back here by itself
                if (await Rocka.Links.MetroAsync((await Api.BeginSignInAsync(server, Api.Return)).AbsoluteUri))
                {
                    StatusText.Text = Rocka.Lingua.T("Entra na página do servidor, no Metro, e autoriza. Voltas aqui sozinho.", "Sign in on the server's page, in Metro, and allow it. You come back here by yourself.");
                    Done(); return;
                }
                // without Metro, the page of the server inside the app: it hands the code back by itself
                Uri callback = WebAuthenticationBroker.GetCurrentApplicationCallbackUri();
                _redirect = callback.AbsoluteUri;
                Uri auth = await Api.BeginSignInAsync(server, _redirect);
                string code = null;
                try
                {
                    WebAuthenticationResult r = await WebAuthenticationBroker.AuthenticateAsync(WebAuthenticationOptions.None, auth, callback);
                    if (r.ResponseStatus == WebAuthenticationStatus.Success)
                    {
                        Uri back = new Uri(r.ResponseData);
                        foreach (string part in back.Query.TrimStart('?').Split('&'))
                            if (part.StartsWith("code=", StringComparison.Ordinal)) code = Uri.UnescapeDataString(part.Substring(5));
                    }
                    else if (r.ResponseStatus == WebAuthenticationStatus.UserCancel) { Done(); return; }
                }
                catch (Exception) { code = null; }

                if (code != null) { await Api.FinishSignInAsync(code, _redirect); Enter(); return; }

                // the other way: the server's page in the browser, and the code pasted back here
                _redirect = Oob;
                auth = await Api.BeginSignInAsync(server, Oob);
                if (!await Rocka.Links.OpenAsync(auth, false)) { StatusText.Text = "Não consegui abrir o browser. Instala o Metro e tenta outra vez."; Done(); return; }
                ServerBox.IsEnabled = false;
                GoButton.Visibility = Visibility.Collapsed;
                CodePanel.Visibility = Visibility.Visible;
                StatusText.Text = "Entra no servidor, autoriza, copia o código e volta aqui.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Não foi possível: " + Rocka.Falhas.Say(ex);
            }
            Done();
        }

        private async void Code_Click(object sender, RoutedEventArgs e)
        {
            string code = (CodeBox.Text ?? string.Empty).Trim();
            if (code.Length == 0 || _busy) return;
            _busy = true;
            Progress.Visibility = Visibility.Visible;
            Progress.IsIndeterminate = true;
            try
            {
                await Api.FinishSignInAsync(code, Oob);
                Enter();
                return;
            }
            catch (Exception ex) { StatusText.Text = "O código não foi aceite: " + Rocka.Falhas.Say(ex); }
            Done();
        }

        private void Done()
        {
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            _busy = false;
        }

        /// <summary>Back from Metro.</summary>
        internal async void Voltou(Uri answer)
        {
            if (_busy) return;
            _busy = true; Progress.Visibility = Visibility.Visible; Progress.IsIndeterminate = true; StatusText.Text = string.Empty;
            try { if (await Api.AnswerAsync(answer)) { Enter(); return; } }
            catch (Exception ex) { StatusText.Text = Rocka.Lingua.T("Não foi possível: ", "It was not possible: ") + Rocka.Falhas.Say(ex); }
            Done();
        }

        private void Enter()
        {
            Frame.Navigate(typeof(MainPage));
            Frame.BackStack.Clear();
        }
    }
}

using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Bluesky
{
    public sealed partial class LoginPage : Page
    {
        private bool _busy, _back;   // _back: the page's answer is being taken, and it goes before anything else

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        public LoginPage()
        {
            this.InitializeComponent();
            TitleText.Text = T("entrar", "sign in");
            WhyText.Text = T("Entras na página do Bluesky, no Metro, com o teu email e palavra-passe. No fim voltas aqui sozinho. A app nunca vê a palavra-passe.", "You sign in on Bluesky's page, in Metro, with your email and password. At the end you come back here by yourself. The app never sees the password.");
            PageButton.Content = T("entrar com o Bluesky", "sign in with Bluesky");
            OtherButton.Content = T("usar uma palavra-passe de aplicação", "use an app password");
            OtherText.Text = T("É outra coisa, não é a palavra-passe da tua conta: cria-se nas definições do Bluesky, e apagá-la lá termina a sessão aqui. Serve se a página não funcionar no teu telemóvel.", "This is something else, not your account's password: you create it in Bluesky's settings, and deleting it there ends the session here. Use it if the page does not work on your phone.");
            UserBox.PlaceholderText = T("utilizador (por exemplo nome.bsky.social)", "user name (for example name.bsky.social)");
            PassBox.PlaceholderText = T("palavra-passe de aplicação", "app password");
            LoginButton.Content = T("entrar com a palavra-passe de aplicação", "sign in with the app password");
            AppPasswordsButton.Content = T("criar uma no Bluesky", "create one on Bluesky");
            CreateButton.Content = T("criar conta no Bluesky", "create a Bluesky account");
        }

        private void Wait(bool on)
        {
            _busy = on;
            Busy.IsIndeterminate = on;
            Busy.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            PageButton.IsEnabled = LoginButton.IsEnabled = !on;
            if (on) StatusText.Text = string.Empty;
        }

        private async void Page_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            Wait(true);
            string say;
            try
            {
                Uri page = await Bsky.AskAsync();
                say = await Rocka.Links.OpenAsync(page, false)
                    ? T("Entra na página do Bluesky e autoriza. Voltas aqui sozinho.", "Sign in on Bluesky's page and allow it. You come back here by yourself.")
                    : T("Não consegui abrir o browser. Instala o Metro e tenta outra vez.", "I could not open the browser. Install Metro and try again.");
            }
            catch (Exception ex) { say = Why(ex); }
            if (_back) return;   // the answer got here first
            Wait(false);
            StatusText.Text = say;
        }

        /// <summary>Back from Bluesky's page.</summary>
        internal async void Voltou(Uri answer)
        {
            if (_back) return;
            _back = true;
            Wait(true);
            string say;
            try
            {
                if (await Bsky.AnswerAsync(answer)) { In(); return; }
                say = T("Essa resposta já não serve. Toca outra vez em entrar.", "That answer is no longer good. Touch sign in again.");
            }
            catch (Exception ex) { say = Why(ex); }
            _back = false;
            Wait(false);
            StatusText.Text = say;
        }

        private static string Why(Exception ex)
        {
            OauthException no = ex as OauthException;
            if (no != null && no.Code == "access_denied") return T("Não autorizaste a entrada. Nada mudou.", "You did not allow the sign-in. Nothing changed.");
            if (no != null) return T("O Bluesky não aceitou a entrada (", "Bluesky did not accept the sign-in (") + no.Message + T("). Tenta outra vez, ou usa uma palavra-passe de aplicação.", "). Try again, or use an app password.");
            return T("Não consegui entrar: ", "I could not sign in: ") + Rocka.Falhas.Say(ex);
        }

        private void In()
        {
            _back = false;
            Wait(false);
            Bsky.HomeDirty = true;
            if (Frame == null || Frame.Content != this) { Action changed = Bsky.Changed; if (changed != null) changed(); return; }   // the person went back meanwhile
            Rocka.Falhas.Leave(this);
        }

        // ---- the second way ----

        private void Other_Click(object sender, RoutedEventArgs e) { Other.Visibility = Other.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; }

        private async void Login_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string user = UserBox.Text.Trim();
            string pass = PassBox.Password;
            if (user.Length == 0 || pass.Length == 0) { StatusText.Text = T("Escreve o utilizador e a palavra-passe de aplicação.", "Write the user name and the app password."); return; }
            Wait(true);
            string error = null;
            try { await Bsky.LoginAsync(user, pass); }
            catch (Exception ex) { error = Rocka.Falhas.Say(ex); }
            PassBox.Password = string.Empty;
            if (error == null) { In(); return; }
            Wait(false);
            StatusText.Text = T("Não consegui entrar: ", "I could not sign in: ") + error + "\n" + T("Confirma que usas uma palavra-passe de aplicação (não a normal).", "Check that it is an app password (not the usual one).");
        }

        private async void Create_Click(object sender, RoutedEventArgs e) { await Rocka.Links.OpenAsync("https://bsky.app/"); }
        private async void AppPasswords_Click(object sender, RoutedEventArgs e) { await Rocka.Links.OpenAsync("https://bsky.app/settings/app-passwords"); }
    }
}

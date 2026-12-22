using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Bluesky
{
    public sealed partial class LoginPage : Page
    {
        public LoginPage()
        {
            this.InitializeComponent();
        }

        private async void Login_Click(object sender, RoutedEventArgs e)
        {
            string user = UserBox.Text.Trim();
            string pass = PassBox.Password;
            if (user.Length == 0 || pass.Length == 0) { StatusText.Text = "Escreve o utilizador e a palavra-passe de aplicação."; return; }

            LoginButton.IsEnabled = false;
            StatusText.Text = "a entrar...";
            string error = null;
            try { await Bsky.LoginAsync(user, pass); }
            catch (Exception ex) { error = Rocka.Falhas.Say(ex); }
            PassBox.Password = string.Empty;
            LoginButton.IsEnabled = true;

            if (error != null)
            {
                StatusText.Text = "Não consegui entrar: " + error + "\nConfirma que usas uma palavra-passe de aplicação (não a normal).";
                return;
            }
            Bsky.HomeDirty = true;
            Rocka.Falhas.Leave(this);
        }

        private async void Create_Click(object sender, RoutedEventArgs e)
        {
            await Rocka.Links.OpenAsync("https://bsky.app/");
        }

        private async void AppPasswords_Click(object sender, RoutedEventArgs e)
        {
            await Rocka.Links.OpenAsync("https://bsky.app/settings/app-passwords");
        }
    }
}

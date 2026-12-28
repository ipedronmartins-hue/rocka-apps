using System;
using System.Text.RegularExpressions;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Xis
{
    // The phone's own web view is too old for X's sign-in page, so the session comes from a browser where the owner already signed in:
    // the two cookies, in a text file put on the phone (read, kept in the vault, and the file deleted) or typed. No password is involved.
    public sealed partial class LoginPage : Page
    {
        /// <summary>Parameter that keeps the account in use and signs in another one besides it.</summary>
        public const string Add = "add";
        private bool _adding;

        public LoginPage() { this.InitializeComponent(); }

        // the session in use ended or was closed: the other accounts kept here are one touch away
        protected override void OnNavigatedTo(Windows.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            _adding = (e.Parameter as string) == Add;
            KeptPanel.Children.Clear();
            if (!_adding)
                foreach (OtherAccount a in XApi.OtherAccounts())
                {
                    OtherAccount to = a;
                    Button b = new Button { Content = Rocka.Lang.L("mudar para ") + to.Label, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
                    b.Click += (s, x) => { try { XApi.SwitchTo(to); } catch (Exception ex) { Hint.Text = Rocka.Falhas.Say(ex); return; } Enter(); };
                    KeptPanel.Children.Add(b);
                }
            KeptPanel.Visibility = KeptPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // the steps as plain text, so they can be sent to the PC (mail, OneDrive, notes...); shown only when the user taps the button
        private void ShareSteps_Click(object sender, RoutedEventArgs e)
        {
            Windows.ApplicationModel.DataTransfer.DataTransferManager dtm = Windows.ApplicationModel.DataTransfer.DataTransferManager.GetForCurrentView();
            Windows.Foundation.TypedEventHandler<Windows.ApplicationModel.DataTransfer.DataTransferManager, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs> h = null;
            h = (s, a) =>
            {
                a.Request.Data.Properties.Title = "Flock: como entrar";
                a.Request.Data.SetText("Passos para entrar no Flock (faz isto num PC):\n1. Abre x.com no Chrome ou no Edge e entra na tua conta.\n2. Carrega na tecla F12. Abre o separador Aplicação (em inglês: Application).\n3. À esquerda: Cookies › https://x.com.\n4. Procura auth_token e ct0 e copia o valor de cada um (duplo clique no valor, Ctrl+C).\n5. Abre o Bloco de Notas e escreve duas linhas: auth_token=VALOR e ct0=VALOR. Grava como x_sessao.txt.\n6. Passa o ficheiro para os Documentos do telemóvel (cabo, OneDrive ou email) e no Flock carrega em abrir o ficheiro da sessão.");
                dtm.DataRequested -= h;
            };
            dtm.DataRequested += h;
            Windows.ApplicationModel.DataTransfer.DataTransferManager.ShowShareUI();
        }

        private async void File_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FileOpenPicker picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add(".txt");
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null) return;
                string text = await FileIO.ReadTextAsync(file);
                string auth, ct0;
                if (!Read(text, out auth, out ct0))
                {
                    Hint.Text = "Não encontrei auth_token e ct0 nesse ficheiro. Cada um numa linha: auth_token=... e ct0=...";
                    return;
                }
                Keep(auth, ct0);
                Enter();   // at once: nothing of the last account has time to come back
                try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }   // the session does not stay lying around
            }
            catch (Exception ex) { Hint.Text = "Não consegui ler o ficheiro: " + Rocka.Falhas.Say(ex); }
        }

        // accepts "auth_token=..." lines, a whole Cookie header, or the values with ":" or tabs as DevTools copies them
        private static bool Read(string text, out string auth, out string ct0)
        {
            Match a = Regex.Match(text ?? string.Empty, @"auth_token[\s=:""]+([0-9a-fA-F]{20,})");
            Match c = Regex.Match(text ?? string.Empty, @"ct0[\s=:""]+([0-9a-fA-F]{20,})");
            auth = a.Success ? a.Groups[1].Value : null;
            ct0 = c.Success ? c.Groups[1].Value : null;
            return auth != null && ct0 != null;
        }

        private void PasteGo_Click(object sender, RoutedEventArgs e)
        {
            string auth = AuthBox.Text.Trim().Trim('"'), ct0 = Ct0Box.Text.Trim().Trim('"');
            if (auth.Length < 20 || ct0.Length < 20) { Hint.Text = "Os dois valores são longos (dezenas de letras e números). Confirma que copiaste os certos."; return; }
            try { Keep(auth, ct0); } catch (Exception ex) { Hint.Text = Rocka.Falhas.Say(ex); return; }
            Enter();
        }

        private void Keep(string auth, string ct0)
        {
            XApi.AddSession(auth, ct0, _adding);
            XApi.Log("sessão guardada");
        }

        private void Enter()
        {
            Frame.Navigate(typeof(MainPage));
            Frame.BackStack.Clear();
        }
    }
}

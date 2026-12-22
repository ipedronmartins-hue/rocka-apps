using System;
using System.Text.RegularExpressions;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Reddit
{
    // The session comes from a browser where the owner signed in: the reddit_session cookie, from a text file (read, kept in the vault, the file
    // deleted) or pasted. It is checked straight away with Reddit, so a wrong value says so here and not later.
    public sealed partial class LoginPage : Page
    {
        public LoginPage() { this.InitializeComponent(); }

        private void Web_Click(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(WebLoginPage)); }

        private async void Metro_Click(object sender, RoutedEventArgs e) { if (!await Rocka.Links.OpenAsync("https://www.reddit.com/")) Hint.Text = "Não consegui abrir o browser."; }

        private static string Read(string text)
        {
            Match m = Regex.Match(text ?? string.Empty, @"reddit_session[\s=:""]+([^\s;""]{20,})");
            if (m.Success) return m.Groups[1].Value;
            string t = (text ?? string.Empty).Trim().Trim('"');
            return t.Length >= 20 && !t.Contains(" ") && !t.Contains("\n") ? t : null;
        }

        private async void File_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FileOpenPicker picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add(".txt");
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null) return;
                string value = Read(await FileIO.ReadTextAsync(file));
                if (value == null) { Hint.Text = "Não encontrei reddit_session nesse ficheiro. Uma linha: reddit_session=..."; return; }
                try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
                await FinishAsync(value);
            }
            catch (Exception ex) { Hint.Text = "Não consegui ler o ficheiro: " + Rocka.Falhas.Say(ex); }
        }

        private async void Paste_Click(object sender, RoutedEventArgs e)
        {
            string value = Read(Box.Text);
            if (value == null) { Hint.Text = "Esse valor é curto demais. É uma sequência longa de letras e números."; return; }
            await FinishAsync(value);
        }

        private async System.Threading.Tasks.Task FinishAsync(string value)
        {
            RApi.SaveSession(value);
            Hint.Text = "a confirmar com o Reddit...";
            try
            {
                RApi.Me me = await RApi.MeAsync(true);
                RApi.Log("sessão de u/" + me.Name);
                Frame.Navigate(typeof(MainPage));
                Frame.BackStack.Clear();
            }
            catch (Exception ex)
            {
                RApi.SignOut();
                Hint.Text = "O Reddit não aceitou esta sessão (" + Rocka.Falhas.Say(ex) + "). Confirma que copiaste o reddit_session de reddit.com, com a conta aberta.";
            }
        }
    }
}

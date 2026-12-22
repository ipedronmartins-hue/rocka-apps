using System;
using System.Text.RegularExpressions;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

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
            if (_busy) return;
            try
            {
                FileOpenPicker picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add(".txt");
                StorageFile file = await picker.PickSingleFileAsync();
                if (file == null || _busy) return;
                string value = Read(await FileIO.ReadTextAsync(file));
                if (value == null) { Hint.Text = "Não encontrei reddit_session nesse ficheiro. Uma linha: reddit_session=..."; return; }
                RApi.SaveSession(value);   // in the vault first, only then is the file gone
                try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch (Exception) { }
                await CheckAsync();
            }
            catch (Exception ex) { Hint.Text = "Não consegui ler o ficheiro: " + Rocka.Falhas.Say(ex); }
        }

        private async void Paste_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string value = Read(Box.Text);
            if (value == null) { Hint.Text = "Esse valor é curto demais. É uma sequência longa de letras e números."; return; }
            try { RApi.SaveSession(value); }
            catch (Exception ex) { Hint.Text = Rocka.Falhas.Say(ex); return; }
            await CheckAsync();
        }

        private async void Retry_Click(object sender, RoutedEventArgs e) { await CheckAsync(); }

        private bool _busy;

        private async System.Threading.Tasks.Task CheckAsync()
        {
            if (_busy) return;
            _busy = true;
            Retry.Visibility = Visibility.Collapsed;
            Hint.Text = "a confirmar com o Reddit...";
            try
            {
                Exception ex = await RApi.ConfirmAsync(string.Empty);
                if (ex == null) { App.ToHome(); return; }
                if (RApi.HasSession) ShowKept(Rocka.Falhas.Say(ex));
                else Hint.Text = Rocka.Lang.L("O Reddit não aceitou esta sessão (") + Rocka.Lang.L(Rocka.Falhas.Say(ex)).TrimEnd('.') + Rocka.Lang.L("). Confirma que copiaste o reddit_session de reddit.com, com a conta aberta.");
            }
            catch (Exception ex) { Hint.Text = Rocka.Falhas.Say(ex); }
            finally { _busy = false; }
        }

        // Reddit could not be asked: the session is in the vault, and one touch asks again
        internal void ShowKept(string why)
        {
            Hint.Text = Rocka.Lang.L("Não consegui confirmar com o Reddit: ") + Rocka.Lang.L(why) + Rocka.Lang.L(" A sessão ficou guardada, não precisas de a copiar outra vez.");
            Retry.Visibility = Visibility.Visible;
        }

        // from Reddit's own page, when its session could not be checked: why
        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            string why = e.Parameter as string;
            if (!string.IsNullOrEmpty(why) && RApi.HasSession) ShowKept(why);
        }
    }
}

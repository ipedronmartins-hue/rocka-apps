using System;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace Bloqueio
{
    // The panel as it is now (inside a phone, with the clock where the system puts it), the cards as tiles, and the settings.
    public sealed partial class MainPage : Page
    {
        private bool _loading;

        public MainPage() { this.InitializeComponent(); Words(); }

        private static string T(string pt, string en) { return Rocka.Lingua.T(pt, en); }

        private void Words()
        {
            AppNameText.Text = Rocka.Nomes.De("Bloqueio", Rocka.Lingua.Pt ? "pt" : Rocka.Lingua.Code).ToUpperInvariant();
            TitleText.Text = T("o teu ecrã", "your screen"); PaintButton.Content = T("atualizar agora", "update now");
            CardsText.Text = T("cartões", "cards"); WeatherName.Text = T("tempo", "weather"); AgendaName.Text = T("agenda", "calendar");
            MessagesName.Text = T("mensagens", "messages"); ClubName.Text = T("o teu clube", "your club"); SetText.Text = T("definições", "settings");
            OnSwitch.Header = T("painel no ecrã de bloqueio", "panel on the lock screen"); OnSwitch.OnContent = T("ligado", "on"); OnSwitch.OffContent = T("desligado", "off");
            TextSwitch.Header = T("texto das mensagens", "text of the messages"); TextSwitch.OffContent = T("escondido: só quem e quantas", "hidden: only who and how many");
            TextSwitch.OnContent = T("visível a quem pegar no telemóvel", "seen by anyone who picks up the phone");
            PhotoSwitch.Header = T("fundo", "background"); PhotoSwitch.OnContent = T("uma foto do teu Instagram", "a photo from your Instagram"); PhotoSwitch.OffContent = T("preto", "black");
            AboutText.Text = T("O painel muda quando as outras apps têm novidades, e vê de 15 em 15 minutos. O tempo e a agenda vêm da Aura; as mensagens, do Relay, do Shutter ou Ping, e do Flock. Os ícones com números escolhem-se em Definições › Personalização › Ecrã de bloqueio.",
                "The panel changes when the other apps have something new, and looks every 15 minutes. Weather and calendar come from Aura; messages from Relay, Shutter or Ping, and Flock. The icons with numbers are chosen in Settings › Personalization › Lock screen.");
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _loading = true;
            OnSwitch.IsOn = Painter.On; TextSwitch.IsOn = Painter.ShowText; PhotoSwitch.IsOn = Painter.Photo;
            _loading = false;
            PaintTiles();
            ShowClock();
            await ShowLastAsync();
            // opening the app redraws when something changed; a failure is shown, never hidden behind the old panel
            try { Status.Text = await LockTask.PaintAndSetAsync(false); }
            catch (Exception ex) { Status.Text = T("Falhou: ", "Failed: ") + Rocka.Falhas.Say(ex); Painter.LastError = ex.ToString(); }
            Status.Text += WhatCame();
#if DEBUG
            System.IO.File.WriteAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "estado.txt"), Status.Text + " / " + LockTask.LastNote + " / " + Painter.LastError);
#endif
            await ShowLastAsync();
        }

        // what the panel was given: whether Cortana's full weather and the club line arrived, and any drawing trouble
        private static string WhatCame()
        {
            return Painter.NoAura ? "\n" + T("A Aura ainda não deixou o tempo nem a agenda: abre-a uma vez.", "Aura has not left the weather or the calendar yet: open it once.") : string.Empty;
        }

        private void ShowClock()
        {
            ClockPreview.Text = DateTime.Now.ToString("HH:mm");
            DatePreview.Text = DateTime.Now.ToString(T("dddd, d 'de' MMMM", "dddd, d MMMM"), Rocka.Lingua.Culture);
        }

        // a card that is off: its tile dim
        private void PaintTiles()
        {
            WeatherTile.Opacity = Painter.Weather ? 1 : 0.3;
            AgendaTile.Opacity = Painter.Agenda ? 1 : 0.3;
            MessagesTile.Opacity = Painter.Messages ? 1 : 0.3;
            ClubTile.Opacity = Painter.Club ? 1 : 0.3;
        }

        private async System.Threading.Tasks.Task ShowLastAsync()
        {
            try
            {
                string at = ApplicationData.Current.LocalSettings.Values["lastAt"] as string;
                Updated.Text = at == null ? T("ainda sem painel", "no panel yet") : string.Format(T("atualizado às {0}", "updated at {0}"), at);
                string name = ApplicationData.Current.LocalSettings.Values["lastFile"] as string;
                StorageFile f = name == null ? null : await ApplicationData.Current.LocalFolder.TryGetItemAsync(name) as StorageFile;
                if (f == null) return;
                Windows.UI.Xaml.Media.Imaging.BitmapImage img = new Windows.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 432 };
                using (Windows.Storage.Streams.IRandomAccessStream s = await f.OpenReadAsync()) await img.SetSourceAsync(s);
                Preview.Source = img;
            }
            catch (Exception) { }
        }

        private async void Tile_Tapped(object sender, TappedRoutedEventArgs e)
        {
            switch ((sender as FrameworkElement)?.Tag as string)
            {
                case "weather": Painter.Weather = !Painter.Weather; break;
                case "agenda": Painter.Agenda = !Painter.Agenda; break;
                case "messages": Painter.Messages = !Painter.Messages; break;
                case "club": Painter.Club = !Painter.Club; break;
            }
            PaintTiles();
            await RedrawAsync();
        }

        private async void Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Painter.On = OnSwitch.IsOn; Painter.ShowText = TextSwitch.IsOn; Painter.Photo = PhotoSwitch.IsOn;
            await RedrawAsync();
        }

        private async void Paint_Click(object sender, RoutedEventArgs e) { await RedrawAsync(); }

        private async System.Threading.Tasks.Task RedrawAsync()
        {
            Status.Text = T("a desenhar...", "drawing...");
            ShowClock();
            try { Status.Text = await LockTask.PaintAndSetAsync(true); }
            catch (Exception ex) { Status.Text = T("Falhou: ", "Failed: ") + Rocka.Falhas.Say(ex); Painter.LastError = ex.ToString(); }
            Status.Text += WhatCame();
            await ShowLastAsync();
        }
    }
}

using System;
using System.Threading.Tasks;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Zap.Host;

namespace Zap
{
    public sealed partial class DiagPage : Page
    {
        private DispatcherTimer _timer;

        public DiagPage()
        {
            this.InitializeComponent();
        }

        private string _crash = string.Empty;

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _crash = await WpCommon.AppCrash.ReadTailAsync(2500);   // as ultimas falhas guardadas
            Refresh();
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(2);
            _timer.Tick += delegate { Refresh(); };
            _timer.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            if (_timer != null)
            {
                _timer.Stop();
                _timer = null;
            }
        }

        private void Refresh()
        {
            ZapClient client = AppCore.Client;
            if (client == null)
            {
                StateText.Text = "sem cliente. " + (AppCore.StartError ?? string.Empty);
            }
            else
            {
                StateText.Text = client.State + " | " + client.StatusText + " | emparelhado: " + client.IsPaired
                    + " | conversas: " + client.Chats.Count
                    + (AppCore.MasterKeyWasCreated ? " | chave mestra criada agora" : string.Empty);
            }
            StateText.Text += "\n" + ScreenInfo();
            LogText.Text = "AVISOS (as corridas em segundo plano):\n" + Notify.NoteText() + "\n---------------------\n"
                + (_crash.Length > 0 ? "FALHAS GUARDADAS (as mais recentes no fim):\n" + _crash + "\n---------------------\n" : string.Empty) + AppCore.Log.Dump();
        }

        // escala do ecra e area util: serve para perceber se a app esta a desenhar a resolucao certa
        private static string ScreenInfo()
        {
            try
            {
                Windows.Graphics.Display.DisplayInformation di = Windows.Graphics.Display.DisplayInformation.GetForCurrentView();
                Windows.Foundation.Rect b = Window.Current.Bounds;
                return "ecra: escala " + di.ResolutionScale + ", dpi " + di.RawDpiX.ToString("0") + "x" + di.RawDpiY.ToString("0")
                    + ", area " + b.Width.ToString("0") + "x" + b.Height.ToString("0")
                    + " => " + (b.Width * (int)di.ResolutionScale / 100.0).ToString("0") + "x" + (b.Height * (int)di.ResolutionScale / 100.0).ToString("0") + " px";
            }
            catch (Exception ex)
            {
                return "ecra: " + ex.Message;
            }
        }

        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            try { await client.ConnectAsync(); }
            catch (Exception ex) { AppCore.Log.Warn("ligar falhou", ex); }
        }

        private async void Disconnect_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            try { await client.DisconnectAsync(); }
            catch (Exception ex) { AppCore.Log.Warn("desligar falhou", ex); }
        }

        private async void Unlink_Click(object sender, RoutedEventArgs e)
        {
            ZapClient client = AppCore.Client;
            if (client == null) return;
            if (!await Confirm("Terminar a sessão neste aparelho? A conta fica intacta no telemóvel principal; terás de emparelhar de novo.")) return;

            try
            {
                await client.UnlinkAsync();
                Frame.Navigate(typeof(PairPage));
                Frame.BackStack.Clear();
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("terminar sessao falhou", ex);
            }
        }

        private async void Wipe_Click(object sender, RoutedEventArgs e)
        {
            if (!await Confirm("Apagar todos os dados guardados por esta app? Não termina a sessão no WhatsApp: se emparelhado, remove este aparelho em WhatsApp, Dispositivos ligados.")) return;

            try
            {
                if (AppCore.Client != null) await AppCore.Client.DisconnectAsync();
                await AppCore.Folder.DeleteAllAsync();
                AppCore.ResetStart();
                Frame.Navigate(typeof(StartPage));
                Frame.BackStack.Clear();
            }
            catch (Exception ex)
            {
                AppCore.Log.Warn("apagar falhou", ex);
            }
        }

        private static async Task<bool> Confirm(string text)
        {
            bool yes = false;
            MessageDialog dialog = new MessageDialog(text);
            dialog.Commands.Add(new UICommand("sim", cmd => { yes = true; }));
            dialog.Commands.Add(new UICommand("não"));
            await dialog.ShowAsync();
            return yes;
        }
    }
}

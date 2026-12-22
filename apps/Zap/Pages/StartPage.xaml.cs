using System;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Navigation;
using Zap.Host;

namespace Zap
{
    public sealed partial class StartPage : Page
    {
        public StartPage()
        {
            this.InitializeComponent();
        }

        // o balao cresce (com um pequeno ressalto) e o nome aparece logo a seguir
        private void PlayIntro()
        {
            Storyboard sb = new Storyboard();
            BackEase ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };
            DoubleAnimation sx = new DoubleAnimation { To = 1.0, Duration = new Duration(TimeSpan.FromMilliseconds(520)), EasingFunction = ease };
            DoubleAnimation sy = new DoubleAnimation { To = 1.0, Duration = new Duration(TimeSpan.FromMilliseconds(520)), EasingFunction = ease };
            Storyboard.SetTarget(sx, LogoScale);
            Storyboard.SetTargetProperty(sx, "ScaleX");
            Storyboard.SetTarget(sy, LogoScale);
            Storyboard.SetTargetProperty(sy, "ScaleY");
            DoubleAnimation fade = new DoubleAnimation { To = 1.0, BeginTime = TimeSpan.FromMilliseconds(260), Duration = new Duration(TimeSpan.FromMilliseconds(420)) };
            Storyboard.SetTarget(fade, AppName);
            Storyboard.SetTargetProperty(fade, "Opacity");
            sb.Children.Add(sx);
            sb.Children.Add(sy);
            sb.Children.Add(fade);
            sb.Begin();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            PlayIntro();
            await AppCore.StartAsync();

            if (AppCore.StartError != null)
            {
                Progress.IsIndeterminate = false;
                Progress.Visibility = Visibility.Collapsed;
                StatusText.Text = "Não consegui abrir.";
                ErrorText.Text = AppCore.StartError;
                DiagButton.Visibility = Visibility.Visible;
                return;
            }

            ZapClient client = AppCore.Client;
            if (client.IsPaired)
            {
                Task ignore = client.ConnectAsync();
                Frame.Navigate(typeof(ChatsPage));
                Frame.BackStack.Clear();
                // vindo do seletor de fotos com a app reiniciada: segue para a conversa onde a foto vai ser enviada
                if (Outbox.Ready && Outbox.Jid != null) Frame.Navigate(typeof(ChatPage), Outbox.Jid);
                else if (App.PendingChat != null)
                {
                    string jid = App.PendingChat;
                    App.PendingChat = null;
                    Frame.Navigate(typeof(ChatPage), jid);
                }
                return;
            }

            Frame.Navigate(typeof(PairPage));
            Frame.BackStack.Clear();
        }

        private void DiagButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(DiagPage));
        }
    }
}

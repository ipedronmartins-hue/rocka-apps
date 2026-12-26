using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Bloqueio
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
#if DEBUG
            // the pictures made on the PC: "demo=2 club text lang=en" draws invented cards
            if (!string.IsNullOrEmpty(e.Arguments))
            {
                var v = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(e.Arguments, @"demo=(\d)"), g = System.Text.RegularExpressions.Regex.Match(e.Arguments, @"lang=(\w\w)");
                if (m.Success) v["demo"] = int.Parse(m.Groups[1].Value);
                if (g.Success) v["demo-lang"] = g.Groups[1].Value; else v.Remove("demo-lang");
                Painter.Club = e.Arguments.Contains("club"); Painter.ShowText = e.Arguments.Contains("text"); v.Remove("lastHash");
            }
#endif
            if (root == null) { root = new Frame(); Window.Current.Content = root; }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate();
            Painter.RememberScreen();                                     // the size of the screen is only known with a window
            System.Threading.Tasks.Task register = LockTask.RegisterAsync();
        }

        // every 15 minutes, in this same process: draw the panel again (if anything changed) and put it on the lock screen
        protected override async void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            await LockTask.RunAsync(args.TaskInstance);
        }
    }
}

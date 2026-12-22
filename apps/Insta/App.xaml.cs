using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace Insta
{
    public sealed partial class App : Application
    {
        private bool _showingError;

        public App()
        {
            this.InitializeComponent();
            this.UnhandledException += OnUnhandled;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                root.ContentTransitions = new TransitionCollection { new NavigationThemeTransition() };
                Window.Current.Content = root;
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }
            if (root.Content == null) root.Navigate(typeof(MainPage), e.Arguments);
            Window.Current.Activate();
        }

        // the phone's back button goes back one page; only on the first page it leaves the app
        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root != null && root.CanGoBack)
            {
                root.GoBack();
                e.Handled = true;
            }
        }

        // an unhandled error must not close the app, but it must not be silent either: show it so it can be reported
        private async void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            if (_showingError) return;
            _showingError = true;
            try
            {
                string text = e.Exception != null ? e.Exception.ToString() : e.Message;
                if (text.Length > 700) text = text.Substring(0, 700);
                try
                {
                    Windows.Storage.StorageFile log = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync("error.log", Windows.Storage.CreationCollisionOption.OpenIfExists);
                    await Windows.Storage.FileIO.AppendTextAsync(log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + text + "\r\n\r\n");
                }
                catch (Exception) { }
                await new Windows.UI.Popups.MessageDialog(text, "Erro").ShowAsync();
            }
            catch (Exception) { }
            _showingError = false;
        }
    }
}

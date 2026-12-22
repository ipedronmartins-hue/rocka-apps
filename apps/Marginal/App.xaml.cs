using Windows.ApplicationModel.Activation;
using Windows.Graphics.Display;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;

namespace Marginal
{
    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
            // a game crash must not take the whole app down without a trace; the page shows what the web view reports
            Rocka.Falhas.Hook(this, null);
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            DisplayInformation.AutoRotationPreferences = DisplayOrientations.Landscape | DisplayOrientations.LandscapeFlipped;
            if (Window.Current.Content == null) Window.Current.Content = new MainPage();
            Window.Current.Activate();
            ApplicationView view = ApplicationView.GetForCurrentView();
            view.SetDesiredBoundsMode(ApplicationViewBoundsMode.UseCoreWindow);
            view.TryEnterFullScreenMode();
        }
    }
}

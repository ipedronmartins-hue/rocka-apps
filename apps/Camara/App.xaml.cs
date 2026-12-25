using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.ExtendedExecution;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Camara
{
    /// <summary>A page that holds the camera and lets it go when the app leaves the screen: another app may want it.</summary>
    internal interface ISai { Task LeaveAsync(); }

    public sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
#if DEBUG
            Rocka.Ui.Retratos.Read();
#endif
            EnteredBackground += async (o, e) =>
            {
                ISai page = (Window.Current.Content as Frame)?.Content as ISai;
                if (page == null) return;
                var wait = e.GetDeferral();
                try { await page.LeaveAsync(); } catch (Exception) { } finally { wait.Complete(); }
            };
            LeavingBackground += (o, e) => ((Window.Current.Content as Frame)?.Content as MainPage)?.Return();
            // pictures still being written ask for the time to end
            Suspending += async (o, e) =>
            {
                if (Guardar.Pending == 0) return;
                var wait = e.SuspendingOperation.GetDeferral();
                try
                {
                    using (ExtendedExecutionSession more = new ExtendedExecutionSession { Reason = ExtendedExecutionReason.SavingData, Description = "Mi Câmara" })
                    {
                        TaskCompletionSource<bool> stop = new TaskCompletionSource<bool>();
                        more.Revoked += (s, a) => stop.TrySetResult(true);
                        bool given = await more.RequestExtensionAsync() == ExtendedExecutionResult.Allowed;
                        await Task.WhenAny(Guardar.Tudo, stop.Task, Task.Delay(given ? 60000 : 3500));
                    }
                }
                catch (Exception) { }
                finally { wait.Complete(); }
            };
            Rocka.Falhas.Hook(this, () => typeof(MainPage));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
                Rocka.Lang.Attach(root);
                SystemNavigationManager.GetForCurrentView().BackRequested += (s, a) =>
                {
                    if (root.CanGoBack) { root.GoBack(); a.Handled = true; }
                };
            }
            if (root.Content == null) root.Navigate(typeof(MainPage));
            Window.Current.Activate();
#if DEBUG
            Rocka.Ui.Retratos.Run(root);
#endif
        }
    }
}

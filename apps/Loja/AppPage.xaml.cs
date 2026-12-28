using System;
using System.Globalization;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace Loja
{
    // The page of one app: what it is, how it looks, and the button that installs, updates or opens it.
    public sealed partial class AppPage : Page
    {
        private Entry _app;

        public AppPage() { this.InitializeComponent(); }

        internal static SolidColorBrush Paint(Entry e)
        {
            uint c = e.Page == null ? 0x44505C : uint.Parse(e.Page.Colour.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new SolidColorBrush(Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c));
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            string id = e.Parameter as string;
            _app = Store.Now.Find(x => x.Id == id);
            DataContext = _app;
            if (_app == null) { var later = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { if (Frame != null && Frame.CanGoBack) Frame.GoBack(); }); return; }
            Top.Background = Paint(_app);
            IconImage.Source = new BitmapImage(_app.Icon);
            LongText.Text = _app.Page == null ? string.Empty : Rocka.Lang.L(_app.Page.Long);
            Facts.Text = Rocka.Lang.L("versão ") + _app.Version + (_app.Megabytes.Length > 0 ? " \u00b7 " + _app.Megabytes : string.Empty)
                + (_app.Published.Length > 0 ? "\n" + Rocka.Lang.L("publicada a ") + _app.Published : string.Empty)
                + (_app.Here ? "\n" + Rocka.Lang.L("tens a ") + _app.Installed : string.Empty);
            AgainItem.Visibility = _app.Here && !_app.Outdated ? Visibility.Visible : Visibility.Collapsed;
            int shots = _app.Page == null ? 0 : _app.Page.Shots;
            ShotsTitle.Visibility = ShotsHost.Visibility = shots == 0 ? Visibility.Collapsed : Visibility.Visible;
            ShotsRow.Children.Clear();
            for (int i = 1; i <= shots; i++)
            {
                Uri at = new Uri("ms-appx:///Assets/shots/" + _app.Page.File + "_" + i + ".jpg");
                Button b = new Button { Style = (Style)Application.Current.Resources["HubTile"], Margin = new Thickness(0, 0, 8, 0), Content = new Image { Height = 280, Stretch = Stretch.Uniform, Source = new BitmapImage(at) } };
                AutomationProperties.SetName(b, _app.Name + " " + i);
                b.Click += (s, a) => { LargeImage.Source = new BitmapImage(at); Large.Visibility = Visibility.Visible; Bar.Visibility = Visibility.Collapsed; };
                ShotsRow.Children.Add(b);
            }
        }

        private void Large_Tapped(object sender, Windows.UI.Xaml.Input.TappedRoutedEventArgs e) { Shut(); }
        private void Shut() { Large.Visibility = Visibility.Collapsed; LargeImage.Source = null; Bar.Visibility = Visibility.Visible; }
        /// <summary>The back key closes the picture first; true when there was one.</summary>
        internal bool CloseLarge() { if (Large.Visibility != Visibility.Visible) return false; Shut(); return true; }

        private async void Act_Click(object sender, RoutedEventArgs e) { try { await Store.ActAsync(_app); } catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "botao"); } }
        private async void Again_Click(object sender, RoutedEventArgs e) { try { await Store.ActAsync(_app, true); } catch (Exception ex) { Rocka.Falhas.Write("loja", ex, "outra vez"); } }
        private async void Web_Click(object sender, RoutedEventArgs e) { try { await Rocka.Links.OpenAsync(new Uri("https://github.com/ipedronmartins-hue/rocka-apps/blob/main/APPS.md")); } catch (Exception) { } }
    }
}

using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace Rocka.Ui
{
    /// <summary>
    /// The header of every app (docs/design.md, rules 3 and 14): the name in capitals in the app's colour, the actions on the right,
    /// and under it the quiet line of the ecosystem's steps. A touch on the name opens the steps' sheet. The steps are read two seconds
    /// after the header appears, never on the way to the first screen.
    /// </summary>
    public sealed partial class AppHeader : UserControl
    {
        public AppHeader()
        {
            this.InitializeComponent();
            Brush brand = (Brush)Application.Current.Resources["Brand"];
            // Windows Phone 8 painted the name in the app's colour; 1709 writes it in the text's colour (Tema.xaml's RkAppName)
            if (!Aparencia.Ativa) NameText.Foreground = brand;
            StepsFill.Fill = brand;
            Loaded += async (s, e) => { await Task.Delay(2000); await ShowStepsAsync(); };
            SizeChanged += (s, e) => Paint();
        }

        public static readonly DependencyProperty AppNameProperty = DependencyProperty.Register("AppName", typeof(string), typeof(AppHeader), new PropertyMetadata(null, (d, e) => ((AppHeader)d).NameText.Text = Rocka.Nomes.De(e.NewValue as string ?? string.Empty, Rocka.Lingua.Pt ? "pt" : Rocka.Lingua.Code)));
        public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register("Actions", typeof(object), typeof(AppHeader), new PropertyMetadata(null, (d, e) => ((AppHeader)d).ActionsHost.Content = e.NewValue));

        public string AppName { get { return (string)GetValue(AppNameProperty); } set { SetValue(AppNameProperty, value); } }
        public object Actions { get { return GetValue(ActionsProperty); } set { SetValue(ActionsProperty, value); } }

        private double _share = -1;

        private async Task ShowStepsAsync()
        {
            try
            {
                var steps = await Rocka.Passos.ReadAsync();
                int done = steps.Count(p => p.Done);
                _share = steps.Count == 0 ? 1 : (double)done / steps.Count;
                Paint();
            }
            catch (Exception) { }
        }

        private void Paint()
        {
            if (_share < 0 || _share >= 1) { StepsLine.Visibility = Visibility.Collapsed; return; }
            StepsLine.Visibility = Visibility.Visible;
            StepsFill.Width = Math.Max(4, ActualWidth * _share);
        }

        private async void Name_Tapped(object sender, TappedRoutedEventArgs e)
        {
            PassosView.ShowSheet();
            await Task.Delay(500);
            await ShowStepsAsync();
        }
    }
}

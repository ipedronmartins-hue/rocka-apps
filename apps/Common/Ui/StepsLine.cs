using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace Rocka.Ui
{
    /// <summary>
    /// The 2 px line of the ecosystem's steps (docs/design.md 14) on its own, for an app whose header is its own design (the X, with its
    /// centred mark). The same as the one inside AppHeader: grey track, the app's colour filling as steps get done; when all are done it
    /// stays a plain hairline. Read two seconds after it appears.
    /// </summary>
    public sealed class StepsLine : Grid
    {
        private readonly Rectangle _fill;
        private double _share = -1;

        public StepsLine()
        {
            Height = 2;
            VerticalAlignment = VerticalAlignment.Bottom;
            Children.Add(new Rectangle { Fill = (Brush)Application.Current.Resources["RkLine"] });
            _fill = new Rectangle { Fill = (Brush)Application.Current.Resources["Brand"], HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            Children.Add(_fill);
            Loaded += async (s, e) => { await Task.Delay(2000); await RefreshAsync(); };
            SizeChanged += (s, e) => Paint();
        }

        public async Task RefreshAsync()
        {
            try
            {
                var steps = await Rocka.Passos.ReadAsync();
                _share = steps.Count == 0 ? 1 : (double)steps.Count(p => p.Done) / steps.Count;
                Paint();
            }
            catch (Exception) { }
        }

        private void Paint()
        {
            _fill.Width = _share < 0 || _share >= 1 ? 0 : Math.Max(4, ActualWidth * _share);
        }
    }
}

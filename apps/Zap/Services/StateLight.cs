using System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Shapes;
using Zap.Host;

namespace Zap
{
    // The connection as a traffic light: WhatsApp green when connected, amber while it connects, red when it is not.
    // The colour fades from one to the next, and the amber one breathes.
    internal sealed class StateLight
    {
        public static readonly Color Green = Color.FromArgb(255, 37, 211, 102);
        public static readonly Color Amber = Color.FromArgb(255, 255, 179, 0);
        public static readonly Color Red = Color.FromArgb(255, 229, 57, 53);

        private readonly Ellipse _dot;
        private readonly SolidColorBrush _brush = new SolidColorBrush(Red);
        private readonly Storyboard _pulse = new Storyboard();
        private Color _shown = Red;
        private bool _pulsing;

        public StateLight(Ellipse dot)
        {
            _dot = dot;
            _dot.Fill = _brush;
            DoubleAnimation breathe = new DoubleAnimation
            {
                From = 1.0,
                To = 0.3,
                Duration = new Duration(TimeSpan.FromMilliseconds(700)),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(breathe, _dot);
            Storyboard.SetTargetProperty(breathe, "Opacity");
            _pulse.Children.Add(breathe);
        }

        public static Color For(ZapClient c)
        {
            if (c == null) return Red;
            switch (c.State)
            {
                case ZapState.Connected: return Green;
                case ZapState.Connecting:
                case ZapState.WaitingForCode: return Amber;
                default: return Red;
            }
        }

        // what is still worth writing next to the light: everything except plain "on" and "off"
        public static string Words(ZapClient c)
        {
            if (c == null) return string.Empty;
            string t = c.StatusText ?? string.Empty;
            if (c.State == ZapState.Connected && t == "ligado") return string.Empty;
            if (c.State == ZapState.Disconnected && t.StartsWith("desligado", StringComparison.Ordinal)) return string.Empty;
            return t;
        }

        public void Show(Color color, bool pulse)
        {
            if (color != _shown)
            {
                _shown = color;
                ColorAnimation fade = new ColorAnimation { To = color, Duration = new Duration(TimeSpan.FromMilliseconds(320)), EnableDependentAnimation = true };
                Storyboard sb = new Storyboard();
                Storyboard.SetTarget(fade, _brush);
                Storyboard.SetTargetProperty(fade, "Color");
                sb.Children.Add(fade);
                sb.Begin();
            }
            if (pulse && !_pulsing) { _pulsing = true; _pulse.Begin(); }
            else if (!pulse && _pulsing) { _pulsing = false; _pulse.Stop(); _dot.Opacity = 1; }
        }

        public void Show(ZapClient c)
        {
            Color color = For(c);
            Show(color, color == Amber);
        }
    }
}

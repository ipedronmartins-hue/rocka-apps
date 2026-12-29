using System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Casa
{
    /// <summary>The land behind the hour (nextgen/documentation): sky, sun or moon and two hills, in the colours of the part of the day. Drawn once and changed only when the day does.</summary>
    public sealed partial class Paisagem : UserControl
    {
        private int _hour = -1;
        public Paisagem() { this.InitializeComponent(); }

        private static Color De(uint c) { return Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c); }

        /// <summary>The colour of the words over the sky.</summary>
        internal static Color Tinta(DateTime now) { return De(Nucleo.Cores[Nucleo.Parte(now.Hour)][5]); }

        internal void Mostrar(DateTime now)
        {
            if (now.Hour == _hour) return; _hour = now.Hour; int part = Nucleo.Parte(now.Hour); uint[] c = Nucleo.Cores[part];
            Alto.Color = De(c[0]); Baixo.Color = De(c[1]); Astro.Fill = new SolidColorBrush(De(c[2])); Longe.Fill = new SolidColorBrush(De(c[3])); Perto.Fill = new SolidColorBrush(De(c[4]));
            Estrelas.Visibility = part == 2 ? Visibility.Visible : Visibility.Collapsed; Astro.Width = Astro.Height = part == 2 ? 36 : 54; double[] at = Nucleo.Astro(now.Hour); Canvas.SetLeft(Astro, at[0] - Astro.Width / 2); Canvas.SetTop(Astro, at[1] - Astro.Width / 2);
        }
    }
}

using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Rocka.Ui
{
    /// <summary>
    /// The round face used by every app (docs/design.md, rule 7): 44 in feeds, 56 in conversation lists. The photo is decoded at the
    /// size it is drawn; until it is there, the initial of the name shows on grey. An optional mark of the network sits on its corner.
    /// Dependency properties, so lists fill it with x:Bind (compiled, nothing for .NET Native to strip).
    /// </summary>
    public sealed partial class Face : UserControl
    {
        public Face()
        {
            this.InitializeComponent();
            Apply();
        }

        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register("Size", typeof(double), typeof(Face), new PropertyMetadata(44.0, (d, e) => ((Face)d).Apply()));
        public static readonly DependencyProperty PersonNameProperty = DependencyProperty.Register("PersonName", typeof(string), typeof(Face), new PropertyMetadata(null, (d, e) => ((Face)d).Letter.Text = Initial(e.NewValue as string)));
        public static readonly DependencyProperty PhotoUrlProperty = DependencyProperty.Register("PhotoUrl", typeof(string), typeof(Face), new PropertyMetadata(null, (d, e) => ((Face)d).LoadPhoto()));
        public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register("Badge", typeof(string), typeof(Face), new PropertyMetadata(null, (d, e) => ((Face)d).ApplyBadge()));
        public static readonly DependencyProperty BadgeBrushProperty = DependencyProperty.Register("BadgeBrush", typeof(Brush), typeof(Face), new PropertyMetadata(null, (d, e) => ((Face)d).ApplyBadge()));
        public static readonly DependencyProperty BadgeIsLetterProperty = DependencyProperty.Register("BadgeIsLetter", typeof(bool), typeof(Face), new PropertyMetadata(false, (d, e) => ((Face)d).ApplyBadge()));

        /// <summary>Diameter in view pixels.</summary>
        public double Size { get { return (double)GetValue(SizeProperty); } set { SetValue(SizeProperty, value); } }

        /// <summary>The person's name: its first letter shows while there is no photo.</summary>
        public string PersonName { get { return (string)GetValue(PersonNameProperty); } set { SetValue(PersonNameProperty, value); } }

        /// <summary>The photo's address (http, ms-appdata or ms-appx); null or empty shows the initial.</summary>
        public string PhotoUrl { get { return (string)GetValue(PhotoUrlProperty); } set { SetValue(PhotoUrlProperty, value); } }

        /// <summary>The network's mark on the corner: an MDL2 glyph, or a letter with <see cref="BadgeIsLetter"/>; empty hides it.</summary>
        public string Badge { get { return (string)GetValue(BadgeProperty); } set { SetValue(BadgeProperty, value); } }
        public Brush BadgeBrush { get { return (Brush)GetValue(BadgeBrushProperty); } set { SetValue(BadgeBrushProperty, value); } }
        public bool BadgeIsLetter { get { return (bool)GetValue(BadgeIsLetterProperty); } set { SetValue(BadgeIsLetterProperty, value); } }

        private void Apply()
        {
            double size = Size;
            Box.Width = Box.Height = size;
            Letter.FontSize = Math.Round(size * 0.45);
            double b = Math.Max(16, Math.Round(size * 0.42));
            BadgeBox.Width = BadgeBox.Height = b;
            BadgeBox.Margin = new Thickness(0, 0, -b * 0.15, -b * 0.15);
            BadgeMark.FontSize = Math.Round(b * 0.5);
            LoadPhoto();
        }

        private void LoadPhoto()
        {
            Uri u;
            string url = PhotoUrl;
            if (!string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out u))
            {
                double scale = 2;
                try { scale = Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel; } catch (Exception) { }
                PhotoBrush.ImageSource = new BitmapImage(u) { DecodePixelWidth = (int)Math.Ceiling(Size * scale), DecodePixelType = DecodePixelType.Physical };
                Photo.Visibility = Visibility.Visible;
            }
            else { PhotoBrush.ImageSource = null; Photo.Visibility = Visibility.Collapsed; }
        }

        private void ApplyBadge()
        {
            string mark = Badge;
            if (string.IsNullOrEmpty(mark)) { BadgeBox.Visibility = Visibility.Collapsed; return; }
            BadgeMark.Text = mark;
            BadgeMark.FontFamily = new FontFamily(BadgeIsLetter ? "Segoe UI" : "Segoe MDL2 Assets");
            BadgeDot.Fill = BadgeBrush;
            BadgeBox.Visibility = Visibility.Visible;
        }

        private static string Initial(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            foreach (char c in name.Trim()) if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
            return name.Trim().Substring(0, 1);
        }
    }
}

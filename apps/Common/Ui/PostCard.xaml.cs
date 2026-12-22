using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace Rocka.Ui
{
    /// <summary>
    /// A post, drawn the same in X, Gram, Reddit, the Cortana's social tab and read-later (docs/design.md, rules 2, 4, 6, 7).
    /// The app fills who, meta, text and picture, and puts its own row of <c>RkAction</c> buttons in <see cref="Actions"/>.
    /// The picture is decoded at the width it is drawn.
    /// </summary>
    public sealed partial class PostCard : UserControl
    {
        public PostCard() { this.InitializeComponent(); }

        public static readonly DependencyProperty WhoProperty = DependencyProperty.Register("Who", typeof(string), typeof(PostCard), new PropertyMetadata(null, (d, e) => { var c = (PostCard)d; c.WhoText.Text = e.NewValue as string ?? string.Empty; c.FaceView.PersonName = e.NewValue as string; }));
        public static readonly DependencyProperty MetaProperty = DependencyProperty.Register("Meta", typeof(string), typeof(PostCard), new PropertyMetadata(null, (d, e) => ((PostCard)d).MetaText.Text = e.NewValue as string ?? string.Empty));
        public static readonly DependencyProperty BodyProperty = DependencyProperty.Register("Body", typeof(string), typeof(PostCard), new PropertyMetadata(null, (d, e) => { var c = (PostCard)d; string t = e.NewValue as string; c.BodyText.Text = t ?? string.Empty; c.BodyText.Visibility = string.IsNullOrWhiteSpace(t) ? Visibility.Collapsed : Visibility.Visible; }));
        public static readonly DependencyProperty PhotoUrlProperty = DependencyProperty.Register("PhotoUrl", typeof(string), typeof(PostCard), new PropertyMetadata(null, (d, e) => ((PostCard)d).FaceView.PhotoUrl = e.NewValue as string));
        public static readonly DependencyProperty PictureUrlProperty = DependencyProperty.Register("PictureUrl", typeof(string), typeof(PostCard), new PropertyMetadata(null, (d, e) => ((PostCard)d).LoadPicture()));
        public static readonly DependencyProperty AccentProperty = DependencyProperty.Register("Accent", typeof(Brush), typeof(PostCard), new PropertyMetadata(null, (d, e) => { var c = (PostCard)d; c.Strip.Fill = e.NewValue as Brush; c.FaceView.BadgeBrush = e.NewValue as Brush; }));
        public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register("Badge", typeof(string), typeof(PostCard), new PropertyMetadata(null, (d, e) => ((PostCard)d).FaceView.Badge = e.NewValue as string));
        public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register("Actions", typeof(object), typeof(PostCard), new PropertyMetadata(null, (d, e) => ((PostCard)d).ActionsHost.Content = e.NewValue));

        public string Who { get { return (string)GetValue(WhoProperty); } set { SetValue(WhoProperty, value); } }
        public string Meta { get { return (string)GetValue(MetaProperty); } set { SetValue(MetaProperty, value); } }
        public string Body { get { return (string)GetValue(BodyProperty); } set { SetValue(BodyProperty, value); } }
        public string PhotoUrl { get { return (string)GetValue(PhotoUrlProperty); } set { SetValue(PhotoUrlProperty, value); } }
        public string PictureUrl { get { return (string)GetValue(PictureUrlProperty); } set { SetValue(PictureUrlProperty, value); } }
        public Brush Accent { get { return (Brush)GetValue(AccentProperty); } set { SetValue(AccentProperty, value); } }
        public string Badge { get { return (string)GetValue(BadgeProperty); } set { SetValue(BadgeProperty, value); } }
        public object Actions { get { return GetValue(ActionsProperty); } set { SetValue(ActionsProperty, value); } }

        /// <summary>On a hub: no card around it and large thin words, straight on the picture behind (docs/design.md 19).</summary>
        public bool Plain
        {
            get { return Strip.Visibility == Visibility.Collapsed; }
            set
            {
                if (!value || Plain) return;
                Strip.Visibility = Visibility.Collapsed;
                StripColumn.Width = new GridLength(0);
                Box.Background = new SolidColorBrush(Windows.UI.Colors.Transparent);
                Box.Margin = new Thickness(0, 0, 0, 18);
                Inside.Padding = new Thickness(0);
                BodyText.FontWeight = Windows.UI.Text.FontWeights.Light;
                BodyText.FontSize = 22;
                BodyText.LineHeight = 28;
                Picture.Margin = new Thickness(0, 10, 0, 0);
                // pale words only on the old look, always dark: on the 1709 one the grey of the theme stays (it was lost on white)
                if (!Aparencia.Ativa) MetaText.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xB9, 0xC4, 0xD6));
            }
        }

        private void LoadPicture()
        {
            Uri u;
            string url = PictureUrl;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) { Picture.Source = null; Picture.Visibility = Visibility.Collapsed; return; }
            double scale = 2, width = 360;
            try { scale = Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel; width = Window.Current.Bounds.Width; } catch (Exception) { }
            Picture.Source = new BitmapImage(u) { DecodePixelWidth = (int)Math.Ceiling(width * scale), DecodePixelType = DecodePixelType.Physical };
            Picture.Visibility = Visibility.Visible;
        }
    }
}

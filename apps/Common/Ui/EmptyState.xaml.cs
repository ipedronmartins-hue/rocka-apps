using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Rocka.Ui
{
    /// <summary>
    /// An empty list, the same everywhere (docs/design.md, rules 11 and 13): the glyph, a sentence, and when something can be done about
    /// it, the button that does it (<see cref="ActionLink"/> opens the app at the exact step, e.g. rocka-zap:?fazer=contactos).
    /// </summary>
    public sealed partial class EmptyState : UserControl
    {
        public EmptyState()
        {
            this.InitializeComponent();
            Brush brand = (Brush)Application.Current.Resources["Brand"];
            GlyphText.Foreground = brand;
            PassosView.Suave(ActionButton);
            ActionButton.Background = brand;
        }

        public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register("Glyph", typeof(string), typeof(EmptyState), new PropertyMetadata("", (d, e) => ((EmptyState)d).GlyphText.Text = e.NewValue as string ?? string.Empty));
        public static readonly DependencyProperty TextProperty = DependencyProperty.Register("Text", typeof(string), typeof(EmptyState), new PropertyMetadata(null, (d, e) => ((EmptyState)d).SayText.Text = e.NewValue as string ?? string.Empty));
        public static readonly DependencyProperty ActionTextProperty = DependencyProperty.Register("ActionText", typeof(string), typeof(EmptyState), new PropertyMetadata(null, (d, e) => { var s = (EmptyState)d; s.ActionButton.Content = e.NewValue; s.ActionButton.Visibility = string.IsNullOrEmpty(e.NewValue as string) ? Visibility.Collapsed : Visibility.Visible; }));
        public static readonly DependencyProperty ActionLinkProperty = DependencyProperty.Register("ActionLink", typeof(string), typeof(EmptyState), new PropertyMetadata(null));

        public string Glyph { get { return (string)GetValue(GlyphProperty); } set { SetValue(GlyphProperty, value); } }
        public string Text { get { return (string)GetValue(TextProperty); } set { SetValue(TextProperty, value); } }
        public string ActionText { get { return (string)GetValue(ActionTextProperty); } set { SetValue(ActionTextProperty, value); } }
        public string ActionLink { get { return (string)GetValue(ActionLinkProperty); } set { SetValue(ActionLinkProperty, value); } }

        /// <summary>Raised when the button is touched and there is no link (the app does it itself).</summary>
        public event RoutedEventHandler ActionClick;

        private async void Action_Click(object sender, RoutedEventArgs e)
        {
            Uri u;
            if (!string.IsNullOrEmpty(ActionLink) && Uri.TryCreate(ActionLink, UriKind.Absolute, out u))
            {
                await Links.OpenAsync(u);   // a web page goes to our browser
                return;
            }
            ActionClick?.Invoke(this, e);
        }
    }
}

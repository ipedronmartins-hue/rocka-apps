using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Rocka.Ui
{
    /// <summary>
    /// A person or a conversation, the same in every app: face, name (bold while something is unread), one line, the time, and the
    /// number unread on the app's colour (docs/design.md, rule 9). Filled by x:Bind from the app's own row model.
    /// </summary>
    public sealed partial class PersonRow : UserControl
    {
        public PersonRow() { this.InitializeComponent(); NameText.FontWeight = FontWeights.Normal; }   // a row that is born with nothing unread is told of no change

        public static readonly DependencyProperty PersonNameProperty = DependencyProperty.Register("PersonName", typeof(string), typeof(PersonRow), new PropertyMetadata(null, (d, e) => { var r = (PersonRow)d; r.NameText.Text = e.NewValue as string ?? string.Empty; r.FaceView.PersonName = e.NewValue as string; }));
        public static readonly DependencyProperty PhotoUrlProperty = DependencyProperty.Register("PhotoUrl", typeof(string), typeof(PersonRow), new PropertyMetadata(null, (d, e) => ((PersonRow)d).FaceView.PhotoUrl = e.NewValue as string));
        public static readonly DependencyProperty LineProperty = DependencyProperty.Register("Line", typeof(string), typeof(PersonRow), new PropertyMetadata(null, (d, e) => ((PersonRow)d).LineText.Text = e.NewValue as string ?? string.Empty));
        public static readonly DependencyProperty TimeProperty = DependencyProperty.Register("Time", typeof(string), typeof(PersonRow), new PropertyMetadata(null, (d, e) => ((PersonRow)d).TimeText.Text = e.NewValue as string ?? string.Empty));
        public static readonly DependencyProperty UnreadProperty = DependencyProperty.Register("Unread", typeof(int), typeof(PersonRow), new PropertyMetadata(0, (d, e) => ((PersonRow)d).ApplyUnread()));
        public static readonly DependencyProperty AccentProperty = DependencyProperty.Register("Accent", typeof(Brush), typeof(PersonRow), new PropertyMetadata(null, (d, e) => ((PersonRow)d).ApplyUnread()));

        public static readonly DependencyProperty QuietProperty = DependencyProperty.Register("Quiet", typeof(bool), typeof(PersonRow), new PropertyMetadata(false, (d, e) => ((PersonRow)d).ApplyUnread()));

        /// <summary>Silenced: a crossed speaker, and what is unread is told in grey.</summary>
        public bool Quiet { get { return (bool)GetValue(QuietProperty); } set { SetValue(QuietProperty, value); } }
        public string PersonName { get { return (string)GetValue(PersonNameProperty); } set { SetValue(PersonNameProperty, value); } }
        public string PhotoUrl { get { return (string)GetValue(PhotoUrlProperty); } set { SetValue(PhotoUrlProperty, value); } }
        public string Line { get { return (string)GetValue(LineProperty); } set { SetValue(LineProperty, value); } }
        public string Time { get { return (string)GetValue(TimeProperty); } set { SetValue(TimeProperty, value); } }
        public int Unread { get { return (int)GetValue(UnreadProperty); } set { SetValue(UnreadProperty, value); } }
        public Brush Accent { get { return (Brush)GetValue(AccentProperty); } set { SetValue(AccentProperty, value); } }

        public Face FaceControl { get { return FaceView; } }

        private void ApplyUnread()
        {
            // a number: how many are unread; -1: something is new but the network does not say how much, a dot (docs/design.md 9)
            int n = Unread;
            bool any = n != 0;
            Brush accent = Quiet ? (Brush)Application.Current.Resources["RkMuted"] : Accent ?? (Brush)Application.Current.Resources["Brand"];
            QuietIcon.Visibility = Quiet ? Visibility.Visible : Visibility.Collapsed;
            QuietIcon.Margin = new Thickness(0, 2, any ? n < 0 ? 18 : 34 : 0, 0);
            CountBox.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            CountBox.Background = accent;
            bool dot = n < 0;
            CountBox.MinWidth = dot ? 10 : 20;
            CountBox.Width = dot ? 10 : double.NaN;
            CountBox.Height = dot ? 10 : 20;
            CountBox.Padding = dot ? new Thickness(0) : new Thickness(6, 0, 6, 0);
            CountText.Text = dot ? string.Empty : n > 99 ? "99+" : n.ToString();
            NameText.FontWeight = any ? FontWeights.SemiBold : FontWeights.Normal;
            LineText.Foreground = any ? (Brush)Application.Current.Resources["RkInk"] : (Brush)Application.Current.Resources["RkMuted"];
            TimeText.Foreground = any ? accent : (Brush)Application.Current.Resources["RkMuted"];
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;

namespace Som
{
    /// <summary>What plays, whole: where it goes, what comes next, shuffle and repeat, the speed of an episode and the sleep timer.</summary>
    public sealed partial class NowPage : Page
    {
        private readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private int _shown = -1, _at = -2;
        private Track _track;
        private bool _moving;          // the line is being set by the page, not by a finger
        private double? _wanted;       // where the finger left it: sent once it rests
        private DateTime _wantedAt;

        public NowPage()
        {
            this.InitializeComponent();
            EventHandler changed = async (s, e) => { try { await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, Show); } catch (Exception) { } };
            _tick.Tick += (s, e) => Tick();
            Loaded += (s, e) => { Player.Changed -= changed; Player.Changed += changed; _tick.Start(); Show(); };
            Unloaded += (s, e) => { Player.Changed -= changed; _tick.Stop(); };
        }

        private void Show()
        {
            Track t = Player.Current;
            if (t == null) { if (Frame != null && Frame.CanGoBack) Frame.GoBack(); return; }
            if (t != _track)
            {
                _track = t;
                _wanted = null;
                TitleText.Text = t.Title ?? string.Empty;
                CoverGlyph.Text = t.Glyph;
                Uri u;
                Cover.Source = !string.IsNullOrEmpty(t.Cover) && Uri.TryCreate(t.Cover, UriKind.Absolute, out u) ? new BitmapImage(u) { DecodePixelWidth = 200, DecodePixelType = DecodePixelType.Logical } : null;
            }
            bool episode = t.Kind == Kind.Episode, radio = t.Kind == Kind.Radio;
            SubText.Text = Player.Error != null ? Rocka.Lang.L("Não toca: ") + Player.Error : t.Artist ?? string.Empty;
            PlayButton.Content = Player.Playing ? "\uE769" : "\uE768";
            Where.Visibility = BackButton.Visibility = OnButton.Visibility = radio ? Visibility.Collapsed : Visibility.Visible;
            ShuffleButton.Visibility = episode ? Visibility.Collapsed : Visibility.Visible;
            RateButton.Visibility = episode ? Visibility.Visible : Visibility.Collapsed;
            ShuffleButton.IsEnabled = RepeatButton.IsEnabled = !radio;
            ShuffleButton.Content = Rocka.Lang.L(Player.Shuffle ? "aleatório: sim" : "aleatório: não");
            RateButton.Content = Rocka.Lang.L("velocidade") + " " + Player.Rate.ToString("0.##") + "×";
            RepeatButton.Content = Rocka.Lang.L(Player.Repeat == 0 ? "repetir: não" : Player.Repeat == 1 ? "repetir: tudo" : "repetir: esta");
            if (_shown != Player.QueueVersion || _at != Player.At)
            {
                _shown = Player.QueueVersion;
                _at = Player.At;
                List<Track> next = Player.Queue.Skip(_at + 1).ToList();
                Queue.ItemsSource = next;
                QueueTitle.Visibility = next.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            Tick();
        }

        private void Tick()
        {
            if (_wanted != null && (DateTime.UtcNow - _wantedAt).TotalMilliseconds > 350) { Player.Seek(_wanted.Value); _wanted = null; }
            double at = _wanted ?? Player.Position, all = Player.Length;
            _moving = true;
            Line.Maximum = Math.Max(1, all);
            if (_wanted == null) Line.Value = Math.Min(at, Line.Maximum);
            _moving = false;
            Line.IsEnabled = all > 0;
            AtText.Text = at >= 1 ? Podcasts.Clock(at) : "0:00";
            LeftText.Text = all > 0 ? Podcasts.Clock(all) : string.Empty;
            TimeSpan left = Player.SleepAt - DateTime.Now;
            SleepButton.Content = Player.SleepAtEnd ? Rocka.Lang.L("dormir: no fim") : Player.SleepAt == DateTime.MinValue ? Rocka.Lang.L("dormir: não") : Rocka.Lang.L("dormir:") + " " + Math.Max(1, (int)Math.Ceiling(left.TotalMinutes)) + " min";
        }

        private void Line_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_moving) return;
            _wanted = e.NewValue;
            _wantedAt = DateTime.UtcNow;
            AtText.Text = e.NewValue >= 1 ? Podcasts.Clock(e.NewValue) : "0:00";
        }

        private void Play_Click(object sender, RoutedEventArgs e) { Player.Toggle(); }
        private async void Next_Click(object sender, RoutedEventArgs e) { await Player.NextAsync(); }
        private async void Prev_Click(object sender, RoutedEventArgs e) { await Player.PreviousAsync(); }
        private void Back15_Click(object sender, RoutedEventArgs e) { Player.Seek(Player.Position - 15); }
        private void On30_Click(object sender, RoutedEventArgs e) { Player.Seek(Player.Position + 30); }
        private void Shuffle_Click(object sender, RoutedEventArgs e) { Player.SetShuffle(!Player.Shuffle); }
        private void Repeat_Click(object sender, RoutedEventArgs e) { Player.SetRepeat((Player.Repeat + 1) % 3); }

        private void Rate_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout m = new MenuFlyout();
            foreach (double r in new[] { 0.8, 1, 1.25, 1.5, 1.75, 2 })
            {
                double rate = r;
                MenuFlyoutItem i = new MenuFlyoutItem { Text = r.ToString("0.##") + "×" };
                i.Click += (s, a) => { Player.Rate = rate; };
                m.Items.Add(i);
            }
            m.ShowAt(RateButton);
        }

        private void Sleep_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout m = new MenuFlyout();
            Action<string, int> add = (text, minutes) =>
            {
                MenuFlyoutItem i = new MenuFlyoutItem { Text = text };
                i.Click += (s, a) => Player.SetSleep(minutes);
                m.Items.Add(i);
            };
            add(Rocka.Lang.L("não parar"), 0);
            foreach (int n in new[] { 15, 30, 45, 60 }) add(n + " min", n);
            if (Player.Current != null && Player.Current.Kind != Kind.Radio) add(Rocka.Lang.L("quando esta acabar"), -1);
            m.ShowAt(SleepButton);
        }

        private async void Queue_ItemClick(object sender, ItemClickEventArgs e) { await Player.JumpAsync(e.ClickedItem as Track); }

        private void Row_Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == Windows.UI.Input.HoldingState.Started) Menu(sender as FrameworkElement);
            e.Handled = true;
        }

        private void Row_RightTapped(object sender, RightTappedRoutedEventArgs e) { Menu(sender as FrameworkElement); e.Handled = true; }

        private void Menu(FrameworkElement row)
        {
            Track t = row?.DataContext as Track;
            if (t == null) return;
            MenuFlyout m = new MenuFlyout();
            MenuFlyoutItem next = new MenuFlyoutItem { Text = Rocka.Lang.L("tocar a seguir") }, gone = new MenuFlyoutItem { Text = Rocka.Lang.L("tirar da fila") };
            next.Click += async (s, e) => await Player.PlayNextAsync(t);
            gone.Click += (s, e) => Player.Remove(t);
            m.Items.Add(next);
            m.Items.Add(gone);
            m.ShowAt(row);
        }
    }
}

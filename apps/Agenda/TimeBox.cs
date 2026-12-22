using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Agenda
{
    // hours and minutes as two plain lists: the system TimePicker failed to load on the phone ("Failed to assign to property")
    public sealed class TimeBox : StackPanel
    {
        private readonly ComboBox _h = new ComboBox { MinWidth = 90 };
        private readonly ComboBox _m = new ComboBox { MinWidth = 90, Margin = new Thickness(12, 0, 0, 0) };
        private readonly TextBlock _header = new TextBlock { FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI"), FontSize = 15, Margin = new Thickness(0, 0, 0, 6) };
        private TimeSpan _time;
        private bool _setting;

        public event EventHandler<TimeSpan> TimeChanged;   // the argument is the time before the change

        public TimeBox()
        {
            for (int i = 0; i < 24; i++) _h.Items.Add(i.ToString("00"));
            for (int i = 0; i < 60; i += 5) _m.Items.Add(i.ToString("00"));
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_h);
            row.Children.Add(new TextBlock { Text = ":", FontSize = 20, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
            row.Children.Add(_m);
            Children.Add(_header);
            Children.Add(row);
            _h.SelectionChanged += Picked;
            _m.SelectionChanged += Picked;
            Time = new TimeSpan(9, 0, 0);
        }

        public string Header { get { return _header.Text; } set { _header.Text = value ?? string.Empty; } }

        public TimeSpan Time
        {
            get { return _time; }
            set
            {
                int h = Math.Max(0, Math.Min(23, value.Hours)), m = value.Minutes;
                string mm = m.ToString("00");
                _setting = true;
                if (!_m.Items.Contains(mm))
                {
                    // a minute off the 5-minute steps (an event made elsewhere): keep it, in order
                    int at = 0;
                    while (at < _m.Items.Count && string.CompareOrdinal((string)_m.Items[at], mm) < 0) at++;
                    _m.Items.Insert(at, mm);
                }
                _h.SelectedIndex = h;
                _m.SelectedItem = mm;
                _setting = false;
                _time = new TimeSpan(h, m, 0);
            }
        }

        private void Picked(object sender, SelectionChangedEventArgs e)
        {
            if (_setting || _h.SelectedIndex < 0 || _m.SelectedItem == null) return;
            TimeSpan old = _time;
            _time = new TimeSpan(_h.SelectedIndex, int.Parse((string)_m.SelectedItem), 0);
            if (_time != old) TimeChanged?.Invoke(this, old);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Xis
{
    // the answers of a new poll and how long it stays open: two to four of them, 25 characters each, as X takes them
    internal sealed class PollEditor
    {
        private static readonly int[] Hours = { 1, 6, 12, 24, 72, 168 };

        private readonly List<string> _answers = new List<string> { string.Empty, string.Empty };
        private int _hours = 24;
        private string _card, _cardOf;   // made at X already, and of what: a second try does not make another

        private List<string> Answers { get { return _answers.Select(a => a.Trim()).Where(a => a.Length > 0).ToList(); } }

        /// <summary>What keeps it from going; null when it can.</summary>
        public string Wrong()
        {
            List<string> all = Answers;
            if (all.Count < 2) return Rocka.Lang.L("A sondagem precisa de duas respostas, pelo menos.");
            return all.Distinct(StringComparer.OrdinalIgnoreCase).Count() < all.Count ? Rocka.Lang.L("Há duas respostas iguais.") : null;
        }

        public async Task<string> CardAsync()
        {
            List<string> all = Answers;
            string of = _hours + "\n" + string.Join("\n", all);
            if (_card == null || _cardOf != of) { _card = await XApi.CreatePollAsync(all, _hours * 60); _cardOf = of; }
            return _card;
        }

        public UIElement Build(Action remove)
        {
            StackPanel panel = new StackPanel();
            for (int i = 0; i < _answers.Count; i++)
            {
                int at = i;
                TextBox box = new TextBox { Text = _answers[at], MaxLength = 25, PlaceholderText = Rocka.Lang.L("resposta ") + (at + 1), Margin = new Thickness(0, 0, 0, 6) };
                box.TextChanged += (s, e) => _answers[at] = box.Text;
                panel.Children.Add(box);
            }
            Button more = new Button { Content = Rocka.Lang.L("mais uma resposta"), Margin = new Thickness(0, 0, 0, 6), Visibility = _answers.Count < 4 ? Visibility.Visible : Visibility.Collapsed };
            panel.Children.Add(more);
            ComboBox length = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Header = Rocka.Lang.L("aberta durante") };
            foreach (int h in Hours) length.Items.Add(h == 1 ? Rocka.Lang.L("1 hora") : h < 24 ? string.Format(Rocka.Lang.L("{0} horas"), h) : h == 24 ? Rocka.Lang.L("1 dia") : string.Format(Rocka.Lang.L("{0} dias"), h / 24));
            length.SelectedIndex = Array.IndexOf(Hours, _hours);
            length.SelectionChanged += (s, e) => { if (length.SelectedIndex >= 0) _hours = Hours[length.SelectedIndex]; };
            panel.Children.Add(length);
            Button off = new Button { Content = Rocka.Lang.L("tirar a sondagem"), Margin = new Thickness(0, 8, 0, 0) };
            off.Click += (s, e) => remove();
            panel.Children.Add(off);

            Border whole = new Border { Child = panel };
            more.Click += (s, e) =>
            {
                _answers.Add(string.Empty);
                whole.Child = null;
                whole.Child = Build(remove);
            };
            return whole;
        }
    }
}

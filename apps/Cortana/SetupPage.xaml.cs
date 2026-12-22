using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace Cortana
{
    // The first start (and "mudar o perfil" later): name, country, where the weather is, the club, and the country's sources.
    public sealed partial class SetupPage : Page
    {
        public SetupPage() { this.InitializeComponent(); }

        // the page's own words, in the language chosen at the top
        private void Relabel()
        {
            Hello.Text = L.T("Olá! Sou a Aura.", "Hi! I'm Aura.");
            Intro.Text = L.T("Para te ajudar melhor, diz-me como te chamo, onde estás e o que gostas de acompanhar. Fica tudo só neste telemóvel.",
                             "To help you better, tell me what to call you, where you are and what you like to follow. It all stays on this phone.");
            NameBox.Header = L.T("Como te chamo?", "What should I call you?");
            NameBox.PlaceholderText = L.T("o teu nome", "your name");
            CountryBox.Header = L.T("País", "Country");
            GpsSwitch.Header = L.T("O tempo usa", "Weather uses");
            GpsSwitch.OnContent = L.T("a minha localização", "my location");
            GpsSwitch.OffContent = L.T("a cidade que escrevo", "the city I type");
            CityBox.PlaceholderText = L.T("cidade", "city");
            ClubBox.Header = L.T("O teu clube (opcional)", "Your club (optional)");
            ClubBox.PlaceholderText = L.T("por exemplo FC Porto, Benfica, Real Madrid", "for example Arsenal, Real Madrid, Benfica");
            SourcesTitle.Text = L.T("Fontes de notícias", "News sources");
            SourcesHint.Text = L.T("As do teu país. Tira as que não queres; podes mudar depois.", "Your country's. Untick the ones you don't want; you can change this later.");
            StartButton.Content = L.T("começar", "let's go");
            Step2Title.Text = L.T("Onde estás?", "Where are you?");
            Step2Hint.Text = L.T("Para o tempo e os jogos do teu clube. A localização fica só no telemóvel.", "For the weather and your club's games. Your location stays on the phone.");
            Step3Title.Text = L.T("O que lês?", "What do you read?");
            BackButton.Content = L.T("voltar", "back");
            NextButton.Content = L.T("seguinte", "next");
            ShowStep();
            AddTitle.Text = L.T("Acrescentar uma fonte", "Add a source");
            FeedBox.PlaceholderText = L.T("endereço do feed RSS (https://...)", "RSS feed address (https://...)");
            AddButton.Content = L.T("verificar e acrescentar", "check and add");
            ShowSources();
        }

        private bool _ready;
        private bool _loaded;
        private bool _wizard;   // the first start goes step by step
        private int _step = 1;

        private void ShowStep()
        {
            if (!_wizard) return;
            Step1.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
            Step2.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
            Step3.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;
            StepNav.Visibility = _step < 3 ? Visibility.Visible : Visibility.Collapsed;
            StartButton.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;
            BackButton.Visibility = _step > 1 ? Visibility.Visible : Visibility.Collapsed;
            Dots.Children.Clear();
            for (int i = 1; i <= 3; i++)
                Dots.Children.Add(new Windows.UI.Xaml.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), Fill = new Windows.UI.Xaml.Media.SolidColorBrush(i == _step ? Windows.UI.Color.FromArgb(255, 90, 180, 245) : Windows.UI.Color.FromArgb(255, 70, 70, 76)) });
            Status.Text = string.Empty;
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_step == 1 && CountryBox.SelectedItem == null) { Status.Text = L.T("Escolhe o país.", "Choose your country."); return; }
            if (_step == 2 && !GpsSwitch.IsOn && CityBox.Text.Trim().Length == 0) { Status.Text = L.T("Escreve a tua cidade, ou liga a localização.", "Type your city, or turn location on."); return; }
            _step++;
            ShowStep();
        }

        private void Back_Click(object sender, RoutedEventArgs e) { if (_step > 1) { _step--; ShowStep(); } }

        // the country of the phone's region, when the app has it, so most people only press "next"
        private static Country Guess()
        {
            try
            {
                string r = new Windows.Globalization.GeographicRegion().CodeTwoLetter;
                return Profile.Countries.FirstOrDefault(c => c.Code == r);
            }
            catch (Exception) { return null; }
        }

        private void Lang_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ComboBoxItem item = LangBox.SelectedItem as ComboBoxItem;
            if (item == null) return;
            Profile.Lang = (string)item.Tag;
            if (_ready) Relabel();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            // one item per language, named in itself; built in code so the list grows with L.Languages
            LangBox.Items.Clear();
            foreach (string[] l in L.Languages)
            {
                ComboBoxItem li = new ComboBoxItem { Content = l[1], Tag = l[0] };
                LangBox.Items.Add(li);
                if (l[0] == Profile.Lang) LangBox.SelectedItem = li;
            }
            _wizard = !Profile.Done;
            if (_wizard) { Step2Title.Visibility = Step2Hint.Visibility = Step3Title.Visibility = Visibility.Visible; Dots.Visibility = Visibility.Visible; }
            _ready = true;
            Relabel();
            NameBox.Text = Profile.Name;
            ClubBox.Text = Profile.Club;
            // plain items with the name as text: DisplayMemberPath reads by reflection, which .NET Native strips (the list showed empty)
            CountryBox.Items.Clear();
            Country pick = Profile.Done ? Profile.Country : (Guess() ?? Profile.Country);
            foreach (Country one in Profile.Countries)
            {
                ComboBoxItem item = new ComboBoxItem { Content = one.Name, Tag = one };
                CountryBox.Items.Add(item);
                if (one == pick) CountryBox.SelectedItem = item;
            }
            GpsSwitch.IsOn = Data.Flag("useGps", true);
            CityBox.Text = Data.Flag("useGps", true) ? string.Empty : Data.Text("place", string.Empty);
            CityBox.Visibility = GpsSwitch.IsOn ? Visibility.Collapsed : Visibility.Visible;
            ShowSources();    _loaded = true;
        }

        // asking for the location right when it is switched on, so a "no" turns into the city box here and not into an empty weather card later
        private async void Gps_Toggled(object sender, RoutedEventArgs e)
        {
            CityBox.Visibility = GpsSwitch.IsOn ? Visibility.Collapsed : Visibility.Visible;
            if (!_loaded || !GpsSwitch.IsOn) return;
            try
            {
                if (await Windows.Devices.Geolocation.Geolocator.RequestAccessAsync() != Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed)
                {
                    GpsSwitch.IsOn = false;
                    Status.Text = L.T("Sem acesso à localização. Escreve a cidade.", "No access to location. Type your city.");
                }
            }
            catch (Exception) { }
        }

        private void Country_SelectionChanged(object sender, SelectionChangedEventArgs e) { ShowSources(); }

        // one tick per source of the chosen country, and Google News in its language
        private void ShowSources()
        {
            Country c = (CountryBox.SelectedItem as ComboBoxItem)?.Tag as Country;
            Sources.Children.Clear();
            if (c == null) return;
            HashSet<string> off = Profile.Off;
            foreach (string[] f in c.News)
                Sources.Children.Add(new CheckBox { Content = f[0], Tag = f[1], IsChecked = !off.Contains(f[1]) });
            foreach (string u in Profile.Custom)
                Sources.Children.Add(new CheckBox { Content = Profile.SiteOf(u), Tag = u, IsChecked = !off.Contains(u) });
            Sources.Children.Add(new CheckBox { Content = L.T("Google Notícias (todas as fontes do país)", "Google News (every source in the country)"), Tag = "google", IsChecked = !off.Contains("google") });
            foreach (string[] f in c.Sport)
                Sources.Children.Add(new CheckBox { Content = f[0] + L.T(" (desporto)", " (sport)"), Tag = f[1], IsChecked = !off.Contains(f[1]) });
        }

        // an address is kept only if it answers with a real feed, so a typo says so here and not as a silent empty list
        private async void AddFeed_Click(object sender, RoutedEventArgs e)
        {
            string u = FeedBox.Text.Trim();
            if (!u.StartsWith("http://") && !u.StartsWith("https://")) { if (u.Length > 0) u = "https://" + u; }
            Uri uri;
            if (!Uri.TryCreate(u, UriKind.Absolute, out uri)) { AddStatus.Text = L.T("Isso não parece um endereço.", "That does not look like an address."); return; }
            AddStatus.Text = L.T("a verificar...", "checking...");
            try
            {
                string body = await Data.GetAsync(u);
                if (body == null || !(body.Contains("<rss") || body.Contains("<feed") || body.Contains("<channel")))
                { AddStatus.Text = L.T("Esse endereço não é um feed RSS. Procura o link RSS ou Atom do site.", "That address is not an RSS feed. Look for the site's RSS or Atom link."); return; }
            }
            catch (Exception) { AddStatus.Text = L.T("Não consegui abrir esse endereço.", "I could not open that address."); return; }
            List<string> list = Profile.Custom;
            if (!list.Contains(u)) list.Add(u);
            Profile.Custom = list;
            FeedBox.Text = string.Empty;
            AddStatus.Text = L.T("Acrescentada: ", "Added: ") + Profile.SiteOf(u);
            ShowSources();
        }

        private async void Start_Click(object sender, RoutedEventArgs e)
        {
            Country c = (CountryBox.SelectedItem as ComboBoxItem)?.Tag as Country;
            if (c == null) { Status.Text = L.T("Escolhe o país.", "Choose your country."); return; }
            Profile.Name = NameBox.Text;
            Profile.Club = ClubBox.Text;
            bool newCountry = Profile.CountryCode != c.Code;
            Profile.CountryCode = c.Code;
            if (_wizard || newCountry) Topics.Reset();   // the old sections are kept as topics only for who used the app before topics
            Profile.Off = new HashSet<string>(Sources.Children.OfType<CheckBox>().Where(b => b.IsChecked != true).Select(b => (string)b.Tag));
            Data.SetFlag("useGps", GpsSwitch.IsOn);
            if (!GpsSwitch.IsOn && CityBox.Text.Trim().Length > 0)
            {
                Status.Text = L.T("a procurar a cidade...", "looking up the city...");
                try { if (await Data.FindCityAsync(CityBox.Text.Trim()) == null) { Status.Text = L.T("Não encontrei essa cidade. Escreve-a de outra forma.", "I couldn't find that city. Try writing it differently."); return; } }
                catch (Exception) { Status.Text = L.T("Sem ligação para procurar a cidade.", "No connection to look up the city."); return; }
            }
            // what was kept with the old sources is not shown again
            Data.Keep("news", string.Empty);
            Data.Keep("sport", string.Empty);
            Profile.Done = true;
            Frame.Navigate(typeof(MainPage));
            Frame.BackStack.Clear();
        }
    }
}

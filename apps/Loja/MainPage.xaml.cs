using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Loja
{
    // The apps of the set, from a catalogue kept in a repository: touch to download and install, touch again when a new version is there.
    public sealed partial class MainPage : Page
    {
        private bool _loading;

        // the theme, the picture and the thanks, the same sheet in every app
        private void Aspeto_Click(object sender, RoutedEventArgs e) { Rocka.Ui.Definicoes.MostrarAspeto(); }

        public MainPage()
        {
            this.InitializeComponent();
            Loaded += (s, e) => { if (List.ItemsSource == null) Load(); };
        }

        private async void Load()
        {
            if (_loading) return;
            _loading = true;
            Busy.Visibility = Visibility.Visible;
            Say(string.Empty);
            try
            {
                var list = await Store.LoadAsync();
                List.ItemsSource = list;
                if (Store.OldCopy != null) Say("Esta é a última lista guardada. " + Store.OldCopy);
                else if (list.Count == 0) Say("O catálogo está vazio.");
            }
            catch (Exception ex)
            {
                Say(Rocka.Falhas.Say(ex) + (Store.CatalogUrl.Length == 0 ? " Toca em \"endereço do catálogo\" no menu \"...\" em baixo." : string.Empty));
            }
            Busy.Visibility = Visibility.Collapsed;
            _loading = false;
        }

        // above the list, and no space taken when there is nothing to say
        private void Say(string text)
        {
            Status.Text = text;
            Status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) { Load(); }

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            Entry entry = (sender as FrameworkElement).DataContext as Entry;
            if (entry != null && !entry.Busy) await Store.InstallAsync(entry);
        }

        private async void Address_Click(object sender, RoutedEventArgs e)
        {
            TextBox repo = new TextBox { Text = Store.Repo, PlaceholderText = "dono/repositorio", IsSpellCheckEnabled = false, Header = "Repositório privado" };
            PasswordBox key = new PasswordBox { PlaceholderText = Store.Token.Length > 0 ? "(guardada; deixa vazio para manter)" : "chave de acesso (só leitura)", Header = "Chave de acesso", Margin = new Thickness(0, 8, 0, 0) };
            StackPanel panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = "A chave fica no cofre do telemóvel. Cria-a no GitHub só com leitura deste repositório.", TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 8) });
            panel.Children.Add(repo);
            panel.Children.Add(key);
            ContentDialog dialog = new ContentDialog { Title = "Catálogo", Content = panel, PrimaryButtonText = "guardar", SecondaryButtonText = "cancelar" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            Store.Repo = repo.Text.Trim();
            if (key.Password.Trim().Length > 0) Store.Token = key.Password.Trim();
            List.ItemsSource = null;
            Load();
        }
    }
}
